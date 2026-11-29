using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Tessel.NET.Controls;

/// <summary>The result of analyzing a text: its colored tokens and the regions that can be folded.</summary>
internal sealed class SyntaxResult
{
    public SyntaxResult(IReadOnlyList<CodeToken> tokens, List<(int Start, int End)> folds)
    {
        Tokens = tokens;
        Folds = folds;
    }

    public IReadOnlyList<CodeToken> Tokens { get; }

    /// <summary>Lines (from 1): the line that stays visible and the last hidden line.</summary>
    public List<(int Start, int End)> Folds { get; }

    public static SyntaxResult Empty { get; } = new([], []);
}

internal static class EditorSyntax
{
    private enum FoldStyle
    {
        None,
        Brace,
        Indent,
        Markup,
    }

    private const int MaxFolds = 50_000;

    private static readonly Regex RegionRegex = new(@"^[ \t]*(?://[ \t]*|#[ \t]*)#?(end)?region\b", RegexOptions.Compiled | RegexOptions.Multiline | RegexOptions.CultureInvariant);

    private static readonly Regex TagRegex = new(@"<!--[\s\S]*?-->|<(/?)([A-Za-z][\w:.\-]*)(?:""[^""]*""|'[^']*'|[^>""'])*?(/?)>", RegexOptions.Compiled | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));

    private static readonly HashSet<string> VoidTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "param", "source", "track", "wbr",
    };

    private static FoldStyle StyleOf(CodeLanguage language)
    {
        if (ReferenceEquals(language, CodeLanguages.Plain)) return FoldStyle.None;
        if (ReferenceEquals(language, CodeLanguages.Python) || ReferenceEquals(language, CodeLanguages.Yaml)) return FoldStyle.Indent;
        if (ReferenceEquals(language, CodeLanguages.Xml) || ReferenceEquals(language, CodeLanguages.Html)) return FoldStyle.Markup;
        return FoldStyle.Brace;
    }

    /// <summary>The comment prefix a line comment toggle uses, or null.</summary>
    public static string? LineComment(CodeLanguage language) => language.LineComments.Length > 0 ? language.LineComments[0] : null;

    public static SyntaxResult Analyze(string text, CodeLanguage language)
    {
        if (text.Length == 0) return SyntaxResult.Empty;
        var tokens = language.Tokenize(text);
        var folds = new List<(int Start, int End)>();
        try
        {
            var starts = LineStarts(text);
            switch (StyleOf(language))
            {
                case FoldStyle.Brace:
                    FoldBraces(text, tokens, starts, folds);
                    FoldBlockComments(text, tokens, starts, folds);
                    FoldRegions(text, starts, folds);
                    break;
                case FoldStyle.Indent:
                    FoldIndent(text, starts, folds);
                    FoldRegions(text, starts, folds);
                    break;
                case FoldStyle.Markup:
                    FoldMarkup(text, starts, folds, ReferenceEquals(language, CodeLanguages.Html));
                    break;
            }
        }
        catch (RegexMatchTimeoutException)
        {
        }
        return new SyntaxResult(tokens, Normalize(folds));
    }

    /// <summary>One region per start line (the longest), sorted by start line.</summary>
    private static List<(int Start, int End)> Normalize(List<(int Start, int End)> folds)
    {
        var best = new Dictionary<int, int>();
        foreach (var (start, end) in folds)
        {
            if (end <= start) continue;
            if (!best.TryGetValue(start, out var known) || end > known) best[start] = end;
        }
        return best.OrderBy(p => p.Key).Take(MaxFolds).Select(p => (p.Key, p.Value)).ToList();
    }

    private static List<int> LineStarts(string text)
    {
        var starts = new List<int> { 0 };
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n') starts.Add(i + 1);
        }
        return starts;
    }

    private static int LineOf(List<int> starts, int offset)
    {
        var index = starts.BinarySearch(offset);
        return (index >= 0 ? index : ~index - 1) + 1;
    }

    private static void FoldBraces(string text, IReadOnlyList<CodeToken> tokens, List<int> starts, List<(int, int)> folds)
    {
        var stack = new List<(char Char, int Offset)>();
        var t = 0;
        for (var i = 0; i < text.Length; i++)
        {
            while (t < tokens.Count && tokens[t].Start + tokens[t].Length <= i) t++;
            if (t < tokens.Count && tokens[t].Start <= i && (tokens[t].Kind == CodeTokenKind.String || tokens[t].Kind == CodeTokenKind.Comment))
            {
                i = tokens[t].Start + tokens[t].Length - 1;
                continue;
            }

            var ch = text[i];
            if (ch is '{' or '[' or '(')
            {
                stack.Add((ch, i));
            }
            else if (ch is '}' or ']' or ')')
            {
                var open = ch == '}' ? '{' : ch == ']' ? '[' : '(';
                var index = stack.Count - 1;
                while (index >= 0 && stack[index].Char != open) index--;
                if (index < 0) continue;
                var opener = stack[index].Offset;
                stack.RemoveRange(index, stack.Count - index);

                var startLine = LineOf(starts, opener);
                var endLine = LineOf(starts, i);
                if (endLine - startLine < 2) continue;
                var lineStart = starts[startLine - 1];
                var onlyBrace = startLine > 1 && string.IsNullOrWhiteSpace(text.Substring(lineStart, opener - lineStart));
                folds.Add((onlyBrace ? startLine - 1 : startLine, endLine - 1));
            }
        }
    }

    private static void FoldBlockComments(string text, IReadOnlyList<CodeToken> tokens, List<int> starts, List<(int, int)> folds)
    {
        foreach (var token in tokens)
        {
            if (token.Kind != CodeTokenKind.Comment || token.Length < 4) continue;
            var startLine = LineOf(starts, token.Start);
            var endLine = LineOf(starts, token.Start + token.Length - 1);
            if (endLine - startLine >= 1 && text[token.Start] != '\n') folds.Add((startLine, endLine));
        }
    }

    private static void FoldRegions(string text, List<int> starts, List<(int, int)> folds)
    {
        var stack = new Stack<int>();
        foreach (Match match in RegionRegex.Matches(text))
        {
            var line = LineOf(starts, match.Index);
            if (match.Groups[1].Success)
            {
                if (stack.Count > 0) folds.Add((stack.Pop(), line));
            }
            else
            {
                stack.Push(line);
            }
        }
    }

    private static void FoldIndent(string text, List<int> starts, List<(int, int)> folds)
    {
        var stack = new List<(int Indent, int Line)>();
        var previousLine = 0;
        var previousIndent = -1;
        for (var line = 1; line <= starts.Count; line++)
        {
            var start = starts[line - 1];
            var end = line < starts.Count ? starts[line] - 1 : text.Length;
            var indent = 0;
            var position = start;
            while (position < end && (text[position] == ' ' || text[position] == '\t'))
            {
                indent += text[position] == '\t' ? 4 : 1;
                position++;
            }
            if (position >= end) continue;

            if (previousLine > 0)
            {
                if (indent > previousIndent)
                {
                    stack.Add((previousIndent, previousLine));
                }
                else
                {
                    while (stack.Count > 0 && stack[^1].Indent >= indent)
                    {
                        var (_, open) = stack[^1];
                        stack.RemoveAt(stack.Count - 1);
                        if (previousLine > open) folds.Add((open, previousLine));
                    }
                }
            }
            previousLine = line;
            previousIndent = indent;
        }
        foreach (var (_, open) in stack)
        {
            if (previousLine > open) folds.Add((open, previousLine));
        }
    }

    private static void FoldMarkup(string text, List<int> starts, List<(int, int)> folds, bool isHtml)
    {
        var stack = new List<(string Name, int Line)>();
        foreach (Match match in TagRegex.Matches(text))
        {
            var line = LineOf(starts, match.Index);
            if (match.Value.StartsWith("<!--", StringComparison.Ordinal))
            {
                var endLine = LineOf(starts, match.Index + match.Length - 1);
                if (endLine > line) folds.Add((line, endLine));
                continue;
            }

            var name = match.Groups[2].Value;
            var closing = match.Groups[1].Length > 0;
            var selfClosing = match.Groups[3].Length > 0 || (isHtml && VoidTags.Contains(name));
            if (selfClosing) continue;
            if (!closing)
            {
                stack.Add((name, line));
                continue;
            }

            var index = stack.Count - 1;
            while (index >= 0 && !stack[index].Name.Equals(name, StringComparison.OrdinalIgnoreCase)) index--;
            if (index < 0) continue;
            var openLine = stack[index].Line;
            stack.RemoveRange(index, stack.Count - index);
            if (line - openLine >= 2) folds.Add((openLine, line - 1));
        }
    }
}
