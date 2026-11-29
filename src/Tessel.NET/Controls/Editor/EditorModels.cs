using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;

namespace Tessel.NET.Controls;

/// <summary>How serious a <see cref="EditorDiagnostic"/> is; it decides the color of the squiggle and the icon.</summary>
public enum DiagnosticSeverity
{
    Error,
    Warning,
    Info,
    Hint,
}

/// <summary>A problem in the text: a squiggle under the range, an icon in the gutter and a tooltip with the message.</summary>
public sealed class EditorDiagnostic
{
    public EditorDiagnostic(int offset, int length, DiagnosticSeverity severity, string message)
    {
        Offset = offset;
        Length = Math.Max(0, length);
        Severity = severity;
        Message = message;
    }

    /// <summary>Where the range starts; it follows the text when it is edited.</summary>
    public int Offset { get; internal set; }

    public int Length { get; internal set; }

    public DiagnosticSeverity Severity { get; }

    public string Message { get; }

    /// <summary>Who found the problem ("compiler", "lint").</summary>
    public string? Source { get; init; }

    /// <summary>The code of the problem ("CS0103").</summary>
    public string? Code { get; init; }

    public object? Tag { get; init; }
}

/// <summary>What a <see cref="GutterMarker"/> shows.</summary>
public enum GutterMarkerKind
{
    Breakpoint,
    Bookmark,
    /// <summary>The line the debugger stopped at: an arrow and a highlighted line.</summary>
    ExecutionPoint,
    /// <summary>An icon of your own: give <see cref="GutterMarker.Icon"/> or <see cref="GutterMarker.Brush"/>.</summary>
    Custom,
}

/// <summary>An icon in the gutter next to a line. It moves with its line when the text is edited.</summary>
public sealed class GutterMarker
{
    public GutterMarker(GutterMarkerKind kind, int line)
    {
        Kind = kind;
        Line = line;
    }

    public GutterMarkerKind Kind { get; }

    /// <summary>The line, from 1.</summary>
    public int Line { get; internal set; }

    public string? ToolTip { get; set; }

    /// <summary>The color of the icon; null uses the color of the kind.</summary>
    public Brush? Brush { get; set; }

    /// <summary>The shape of a <see cref="GutterMarkerKind.Custom"/> marker, drawn in a 16 by 16 box.</summary>
    public Geometry? Icon { get; set; }

    /// <summary>A disabled breakpoint is drawn as an outline.</summary>
    public bool IsEnabled { get; set; } = true;

    public object? Tag { get; set; }
}

/// <summary>The part of the gutter that was clicked.</summary>
public enum GutterArea
{
    Icons,
    LineNumbers,
    Folding,
}

public sealed class GutterClickedEventArgs : EventArgs
{
    public GutterClickedEventArgs(int line, GutterArea area, bool isRightButton)
    {
        Line = line;
        Area = area;
        IsRightButton = isRightButton;
    }

    public int Line { get; }

    public GutterArea Area { get; }

    public bool IsRightButton { get; }

    /// <summary>Set to true to stop the default action (toggling a breakpoint, selecting the line, folding).</summary>
    public bool Handled { get; set; }
}

/// <summary>A region of lines that can be folded: the lines after <see cref="StartLine"/> up to <see cref="EndLine"/> are hidden.</summary>
public sealed class FoldingRegion
{
    public FoldingRegion(int startLine, int endLine)
    {
        StartLine = startLine;
        EndLine = endLine;
    }

    /// <summary>The line that stays visible and shows the fold glyph.</summary>
    public int StartLine { get; internal set; }

    /// <summary>The last hidden line.</summary>
    public int EndLine { get; internal set; }

    public bool IsFolded { get; internal set; }

    /// <summary>How deep the region is nested; 0 is the outermost.</summary>
    public int Level { get; internal set; }
}

/// <summary>The state of a line since the text was loaded or saved.</summary>
public enum LineChangeState
{
    None,
    /// <summary>Changed and not saved yet.</summary>
    Unsaved,
    /// <summary>Changed and saved.</summary>
    Saved,
}

/// <summary>What a completion item stands for; it decides the little icon.</summary>
public enum CompletionKind
{
    Text,
    Keyword,
    Type,
    Function,
    Variable,
    Property,
    Constant,
    Snippet,
}

/// <summary>One suggestion of the completion list.</summary>
public sealed class CompletionItem
{
    public CompletionItem(string text, CompletionKind kind = CompletionKind.Text)
    {
        Text = text;
        Kind = kind;
    }

    /// <summary>The label shown in the list and matched against what was typed.</summary>
    public string Text { get; }

    public CompletionKind Kind { get; }

    /// <summary>What is inserted when it differs from <see cref="Text"/>. A <c>$0</c> marks where the caret goes; <c>\n</c> breaks lines (indented like the line).</summary>
    public string? InsertText { get; init; }

    /// <summary>A short text on the right ("string", "(int a, int b)").</summary>
    public string? Detail { get; init; }

    /// <summary>A longer explanation shown under the list for the selected item.</summary>
    public string? Documentation { get; init; }

    /// <summary>Items are sorted by this, then by <see cref="Text"/>; null uses the text.</summary>
    public string? SortText { get; init; }

    public object? Tag { get; init; }
}

/// <summary>What a completion provider is asked about.</summary>
public sealed class CompletionContext
{
    internal CompletionContext(CodeEditor editor, int offset, int prefixStart, char? trigger, bool isManual)
    {
        Editor = editor;
        Offset = offset;
        PrefixStart = prefixStart;
        Trigger = trigger;
        IsManual = isManual;
    }

    public CodeEditor Editor { get; }

    public TextDocument Document => Editor.Document;

    /// <summary>The caret.</summary>
    public int Offset { get; }

    /// <summary>Where the word before the caret starts.</summary>
    public int PrefixStart { get; }

    /// <summary>The word before the caret (what the user has typed so far).</summary>
    public string Prefix => Document.GetText(PrefixStart, Offset - PrefixStart);

    /// <summary>The character that opened the list ("."), or null when a letter or Ctrl+Space did.</summary>
    public char? Trigger { get; }

    /// <summary>True when the user asked for the list (Ctrl+Space).</summary>
    public bool IsManual { get; }

    public CodeLanguage Language => Editor.ResolvedLanguage;
}

/// <summary>Gives the suggestions of the completion list. Keep it quick: it runs on the UI thread while the user types.</summary>
public interface ICompletionProvider
{
    /// <summary>The characters that open the list when typed (".", ":"). Letters open it anyway.</summary>
    IReadOnlyList<char> TriggerCharacters { get; }

    /// <summary>The suggestions for the position; the editor filters them by the prefix.</summary>
    IReadOnlyList<CompletionItem> GetCompletions(CompletionContext context);
}

/// <summary>The default provider: the keywords, types and constants of the language and the other words of the text.</summary>
public sealed class WordCompletionProvider : ICompletionProvider
{
    public IReadOnlyList<char> TriggerCharacters { get; } = [];

    /// <summary>The longest word that is suggested.</summary>
    public int MaxWordLength { get; set; } = 40;

    public IReadOnlyList<CompletionItem> GetCompletions(CompletionContext context)
    {
        var result = new Dictionary<string, CompletionItem>(StringComparer.Ordinal);
        var language = context.Language;
        void Add(string words, CompletionKind kind)
        {
            foreach (var word in words.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (!result.ContainsKey(word)) result[word] = new CompletionItem(word, kind);
            }
        }
        Add(language.Keywords, CompletionKind.Keyword);
        Add(language.Types, CompletionKind.Type);
        Add(language.Constants, CompletionKind.Constant);
        Add(language.Builtins, CompletionKind.Function);

        var document = context.Document;
        var text = document.Length <= 400_000 ? document.Text : document.GetText(Math.Max(0, context.Offset - 200_000), Math.Min(400_000, document.Length - Math.Max(0, context.Offset - 200_000)));
        var start = -1;
        for (var i = 0; i <= text.Length; i++)
        {
            var isWord = i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '_');
            if (isWord)
            {
                if (start < 0) start = i;
            }
            else if (start >= 0)
            {
                var length = i - start;
                if (length >= 3 && length <= MaxWordLength && !char.IsDigit(text[start]))
                {
                    var word = text.Substring(start, length);
                    if (!result.ContainsKey(word)) result[word] = new CompletionItem(word, CompletionKind.Text);
                }
                start = -1;
            }
        }
        return result.Values.ToList();
    }
}
