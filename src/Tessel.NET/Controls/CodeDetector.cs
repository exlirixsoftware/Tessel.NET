using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Tessel.NET.Controls;

/// <summary>The result of <see cref="CodeDetector.Detect"/>.</summary>
/// <param name="Language">The most likely language (null when nothing fits well enough).</param>
/// <param name="Confidence">0 to 1: how sure the detector is about <paramref name="Language"/> (high when its signs are strong and no other language comes close).</param>
/// <param name="CodeScore">0 to 1: how much the text looks like code at all rather than like sentences.</param>
public sealed record CodeDetection(CodeLanguage? Language, double Confidence, double CodeScore)
{
    /// <summary>True when the text most likely is source code.</summary>
    public bool IsCode => CodeScore >= CodeDetector.CodeThreshold;
}

public enum TextSegmentKind
{
    Prose,
    Code,
}

/// <summary>A part of a text: some prose, or a block of code with the language it was found to be in.</summary>
public sealed record TextSegment(TextSegmentKind Kind, string Text, CodeLanguage? Language = null, bool IsFenced = false);

/// <summary>
/// Finds out whether a text is source code and which programming language it is, and finds the code blocks in a text that mixes prose
/// and code (a chat message, an answer, a README). Detection looks at the telltale constructs of each language (<c>using System;</c>,
/// <c>def f(x):</c>, <c>fn main()</c>, <c>SELECT ... FROM</c> ...), at how code-like the characters are, and at whether the lines read like
/// sentences. It is a heuristic: short snippets of several C-like languages can be ambiguous, so check <see cref="CodeDetection.Confidence"/>.
/// </summary>
public static class CodeDetector
{
    /// <summary>The code score from which a text counts as code.</summary>
    public const double CodeThreshold = 0.55;

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(1);
    private static readonly Dictionary<(CodeLanguage, int), Regex> Patterns = [];

    /// <summary>A line that is a call (<c>print("x")</c>, <c>a.b(c);</c>), an assignment ending with a semicolon, or starts with a declaring keyword.</summary>
    private static readonly Regex Statement = new(
        @"^\s*(?:[\w.:>\-\[\]]+\s*\([^\r\n]*\)\s*;?|[\w.\[\]]+\s*(?:[-+*/%|&^]|<<|>>)?=\s*[^=\r\n][^\r\n]*;|[\w.\[\]]+\s*=\s*[\w.:>\-]+\s*\([^\r\n]*\)|(?:var|let|const|int|string|def|fn|func|function|public|private|import|using|return)\b[^\r\n]*)\s*$",
        RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "and", "is", "are", "to", "of", "a", "an", "in", "that", "it", "for", "with", "as", "on", "this", "was", "you", "be", "have", "not", "or", "but", "we", "can", "will", "your", "if", "then",
    };

    private static Regex PatternOf(CodeLanguage language, int index, string pattern)
    {
        lock (Patterns)
        {
            if (!Patterns.TryGetValue((language, index), out var regex))
            {
                var options = RegexOptions.Multiline | RegexOptions.CultureInvariant | (language.SignatureIgnoreCase ? RegexOptions.IgnoreCase : RegexOptions.None);
                regex = new Regex(pattern, options, Timeout);
                Patterns[(language, index)] = regex;
            }
            return regex;
        }
    }

    /// <summary>The evidence for each language: the weights of the signs found, each sign counting up to twice.</summary>
    public static IReadOnlyDictionary<CodeLanguage, double> Score(string text)
    {
        var scores = new Dictionary<CodeLanguage, double>();
        if (string.IsNullOrWhiteSpace(text)) return scores;

        var trimmed = text.Trim();
        foreach (var language in CodeLanguages.All)
        {
            double score = 0;
            for (var i = 0; i < language.Signatures.Length; i++)
            {
                var (pattern, weight) = language.Signatures[i];
                try
                {
                    var count = PatternOf(language, i, pattern).Matches(text).Count;
                    if (count > 0) score += weight * (count == 1 ? 1 : count == 2 ? 1.5 : 2);
                }
                catch (RegexMatchTimeoutException)
                {
                    // a sign that cannot be checked in time counts for nothing
                }
            }

            if (language == CodeLanguages.Json && (trimmed.StartsWith('{') || trimmed.StartsWith('[')) && IsValidJson(trimmed)) score += 12;
            scores[language] = score;
        }
        return scores;
    }

    private static bool IsValidJson(string text)
    {
        try
        {
            using var document = JsonDocument.Parse(text, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            return document.RootElement.ValueKind is JsonValueKind.Object or JsonValueKind.Array;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Detects the language of the text and how much it looks like code.</summary>
    public static CodeDetection Detect(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return new CodeDetection(null, 0, 0);

        var ranked = Score(text).OrderByDescending(p => p.Value).ToList();
        var top = ranked[0].Value;
        var second = ranked.Count > 1 ? ranked[1].Value : 0;
        var language = top >= 3 ? ranked[0].Key : null;
        var confidence = language == null ? 0 : Math.Clamp((top - second * 0.6) / (top + 6), 0, 1);
        return new CodeDetection(language, confidence, CodeScore(text, top));
    }

    /// <summary>True when the text most likely is source code.</summary>
    public static bool LooksLikeCode(string? text) => Detect(text).IsCode;

    /// <summary>0 to 1: the characters, the line endings and the telltale signs against the sentences.</summary>
    private static double CodeScore(string text, double signature)
    {
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Trim().Length > 0).ToList();
        if (lines.Count == 0) return 0;

        var nonSpace = text.Count(c => !char.IsWhiteSpace(c));
        if (nonSpace == 0) return 0;
        var symbols = text.Count(c => "{}()[];=<>+*/&|!%^~\\".Contains(c));
        var symbolRatio = (double)symbols / nonSpace;

        var endsLikeCode = lines.Count(l =>
        {
            var t = l.TrimEnd();
            return t.EndsWith(';') || t.EndsWith('{') || t.EndsWith('}') || t.EndsWith(')') || t.EndsWith(',') || t.EndsWith(':') && !t.Contains(' ') || t.TrimStart().StartsWith("//") || t.TrimStart().StartsWith("#!");
        }) / (double)lines.Count;

        var indented = lines.Count > 1 ? lines.Count(l => l.StartsWith("  ") || l.StartsWith('\t')) / (double)lines.Count : 0;
        var prose = lines.Count(IsSentence) / (double)lines.Count;
        var statements = lines.Count(l => Statement.IsMatch(l)) / (double)lines.Count;

        var score = signature >= 8 ? 0.7 : signature >= 5 ? 0.55 : signature >= 3 ? 0.35 : 0;
        score += Math.Min(0.3, symbolRatio * 2.2);
        score += 0.2 * endsLikeCode;
        score += 0.1 * indented;
        score += 0.25 * statements;
        score -= 0.6 * prose;
        return Math.Clamp(score, 0, 1);
    }

    /// <summary>A line that reads like a sentence: several words, mostly letters, ending with a full stop, or full of common words.</summary>
    private static bool IsSentence(string line)
    {
        var words = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 4) return false;
        var letters = line.Count(c => char.IsLetter(c) || c == ' ' || c == ',' || c == '\'');
        if ((double)letters / line.Length < 0.8) return false;
        var stop = words.Count(w => StopWords.Contains(w.Trim('.', ',', '!', '?', ':', ';', '"')));
        var ends = line.TrimEnd().EndsWith('.') || line.TrimEnd().EndsWith('!') || line.TrimEnd().EndsWith('?') || line.TrimEnd().EndsWith(':');
        return stop >= 2 || (ends && stop >= 1);
    }

    #region Splitting a text

    private static readonly Regex Fence = new(
        @"^[ \t]*(?<mark>```|~~~)[ \t]*(?<info>[^\s`]*)[^\r\n]*\r?\n(?<code>[\s\S]*?)(?:\r?\n)?[ \t]*(?:\k<mark>[ \t]*\r?$|\z)",
        RegexOptions.Multiline | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));

    /// <summary>
    /// Splits a text into prose and code. Fenced blocks (three backticks or tildes, with an optional language name) are code; with
    /// <paramref name="detectUnfenced"/> paragraphs that look like code (and blocks indented by four spaces) are found as well.
    /// Neighboring code paragraphs are joined; blank lines at the ends of segments are removed.
    /// </summary>
    public static IReadOnlyList<TextSegment> Split(string? text, bool detectUnfenced = true)
    {
        var segments = new List<TextSegment>();
        if (string.IsNullOrEmpty(text)) return segments;

        var position = 0;
        try
        {
            foreach (Match match in Fence.Matches(text))
            {
                AddProse(segments, text[position..match.Index], detectUnfenced);
                var info = match.Groups["info"].Value;
                var code = match.Groups["code"].Value;
                var language = CodeLanguages.Find(info) ?? (info.Length == 0 ? Detect(code).Language : null) ?? CodeLanguages.Plain;
                segments.Add(new TextSegment(TextSegmentKind.Code, code.TrimEnd('\r', '\n'), language, true));
                position = match.Index + match.Length;
            }
        }
        catch (RegexMatchTimeoutException)
        {
            segments.Clear();
            position = 0;
        }
        AddProse(segments, text[position..], detectUnfenced);
        return segments;
    }

    private static void AddProse(List<TextSegment> segments, string chunk, bool detect)
    {
        if (chunk.Trim().Length == 0) return;
        if (!detect)
        {
            segments.Add(new TextSegment(TextSegmentKind.Prose, chunk.Trim('\r', '\n')));
            return;
        }

        // paragraphs: runs of lines separated by blank lines (the blank lines stay with the paragraph before them)
        var paragraphs = new List<(string Text, string Separator)>();
        var current = new StringBuilder();
        var separator = new StringBuilder();
        foreach (var raw in chunk.Replace("\r\n", "\n").Split('\n'))
        {
            if (raw.Trim().Length == 0)
            {
                if (current.Length > 0) separator.Append('\n');
                continue;
            }
            if (separator.Length > 0)
            {
                paragraphs.Add((current.ToString().TrimEnd('\n'), separator.ToString()));
                current.Clear();
                separator.Clear();
            }
            current.Append(raw).Append('\n');
        }
        if (current.Length > 0) paragraphs.Add((current.ToString().TrimEnd('\n'), string.Empty));

        TextSegmentKind? kind = null;
        var buffer = new StringBuilder();
        void Flush()
        {
            if (kind == null || buffer.Length == 0) return;
            var body = buffer.ToString().Trim('\n');
            if (kind == TextSegmentKind.Code)
            {
                body = RemoveIndent(body);
                segments.Add(new TextSegment(TextSegmentKind.Code, body, Detect(body).Language ?? CodeLanguages.Plain));
            }
            else if (body.Trim().Length > 0)
            {
                segments.Add(new TextSegment(TextSegmentKind.Prose, body));
            }
            buffer.Clear();
        }

        foreach (var (paragraph, after) in paragraphs)
        {
            var paragraphKind = IsCodeParagraph(paragraph) ? TextSegmentKind.Code : TextSegmentKind.Prose;
            if (paragraphKind != kind)
            {
                Flush();
                kind = paragraphKind;
            }
            buffer.Append(paragraph).Append(after.Length > 0 ? after + "\n" : "\n");
        }
        Flush();
    }

    private static bool IsCodeParagraph(string paragraph)
    {
        var lines = paragraph.Split('\n');
        if (lines.All(l => l.StartsWith("    ") || l.StartsWith('\t')) && lines.Length >= 2) return true;

        var detection = Detect(paragraph);
        if (!detection.IsCode) return false;
        if (lines.Length >= 2) return true;

        // one line: needs a clear sign, so that a sentence with some parentheses stays prose
        var line = paragraph.TrimEnd();
        return detection.Confidence >= 0.4 || line.EndsWith(';') || line.EndsWith('{') || line.EndsWith('}');
    }

    private static string RemoveIndent(string code)
    {
        var lines = code.Split('\n');
        var indent = lines.Where(l => l.Trim().Length > 0).Select(l => l.Length - l.TrimStart(' ', '\t').Length).DefaultIfEmpty(0).Min();
        return indent > 0 && indent >= 4 ? string.Join('\n', lines.Select(l => l.Length >= indent ? l[indent..] : l.TrimStart())) : code;
    }

    #endregion
}
