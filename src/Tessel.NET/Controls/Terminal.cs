using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Tessel.NET.Controls;

/// <summary>The kind of a piece of text written to a <see cref="Terminal"/>; it decides the color.</summary>
public enum TerminalLineKind
{
    /// <summary>Normal output in the text color (and the ANSI colors, when the text has them).</summary>
    Output,

    Info,

    Success,

    Warning,

    Error,
}

/// <summary>The command a user typed in a <see cref="Terminal"/>.</summary>
public sealed class TerminalCommandEventArgs : EventArgs
{
    public TerminalCommandEventArgs(string command)
    {
        Command = command;
        var trimmed = command.Trim();
        var split = trimmed.IndexOfAny([' ', '\t']);
        Name = split < 0 ? trimmed : trimmed[..split];
        Arguments = split < 0 ? string.Empty : trimmed[(split + 1)..].Trim();
    }

    /// <summary>The whole line, as it was typed.</summary>
    public string Command { get; }

    /// <summary>The first word of the line ("git" in "git status").</summary>
    public string Name { get; }

    /// <summary>The rest of the line after the first word ("status" in "git status").</summary>
    public string Arguments { get; }
}

/// <summary>
/// A console-style control: a scrolling, selectable output and a prompt line to type commands. It does not run anything itself; the
/// application handles <see cref="CommandSubmitted"/> and answers with <see cref="WriteLine"/>, <see cref="WriteError"/> and the other
/// <c>Write</c> methods. The input keeps a history (Up and Down), Ctrl+L clears the screen, Ctrl+C (with no text selected) cancels the line
/// and raises <see cref="Interrupted"/>, and basic ANSI colors (<c>ESC[31m</c> ... <c>ESC[0m</c>) in the output are shown. The write methods
/// can be called from any thread. The colors follow the light and dark theme.
/// <code>&lt;tessel:Terminal Prompt="PS&gt; " CommandSubmitted="OnCommand" /&gt;</code>
/// </summary>
[TemplatePart(Name = "PART_Scroll", Type = typeof(ScrollViewer))]
[TemplatePart(Name = "PART_Output", Type = typeof(RichTextBox))]
[TemplatePart(Name = "PART_Input", Type = typeof(TextBox))]
public class Terminal : Control
{
    private static readonly Brush[] AnsiNormal = CreatePalette("#6E7681", "#D13438", "#13A10E", "#C19C00", "#3A96DD", "#B4009E", "#0E9AA7", "#8A8A8A");
    private static readonly Brush[] AnsiBright = CreatePalette("#767676", "#E74856", "#16C60C", "#F9A825", "#3B78FF", "#C678DD", "#2AA198", "#A0A0A0");

    private readonly FlowDocument _document = new() { PagePadding = new Thickness(0) };
    private readonly List<string> _history = [];
    private ScrollViewer? _scroll;
    private RichTextBox? _output;
    private TextBox? _input;
    private Paragraph? _line;
    private Brush? _ansiColor;
    private bool _ansiBold;
    private int _historyIndex;
    private string _draft = string.Empty;
    private bool _scrollPending;
    private bool _inputHadFocus;

    static Terminal()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(Terminal), new FrameworkPropertyMetadata(typeof(Terminal)));
        FocusableProperty.OverrideMetadata(typeof(Terminal), new FrameworkPropertyMetadata(false));
    }

    public Terminal()
    {
        _document.SetBinding(FlowDocument.FontFamilyProperty, new Binding(nameof(FontFamily)) { Source = this });
        _document.SetBinding(FlowDocument.FontSizeProperty, new Binding(nameof(FontSize)) { Source = this });
        _document.SetBinding(TextElement.ForegroundProperty, new Binding(nameof(Foreground)) { Source = this });
    }

    public static readonly DependencyProperty PromptProperty = DependencyProperty.Register(
        nameof(Prompt), typeof(string), typeof(Terminal), new PropertyMetadata("> "));

    public static readonly DependencyProperty PromptBrushProperty = DependencyProperty.Register(
        nameof(PromptBrush), typeof(Brush), typeof(Terminal), new PropertyMetadata(null));

    public static readonly DependencyProperty InfoBrushProperty = DependencyProperty.Register(
        nameof(InfoBrush), typeof(Brush), typeof(Terminal), new PropertyMetadata(null));

    public static readonly DependencyProperty SuccessBrushProperty = DependencyProperty.Register(
        nameof(SuccessBrush), typeof(Brush), typeof(Terminal), new PropertyMetadata(null));

    public static readonly DependencyProperty WarningBrushProperty = DependencyProperty.Register(
        nameof(WarningBrush), typeof(Brush), typeof(Terminal), new PropertyMetadata(null));

    public static readonly DependencyProperty ErrorBrushProperty = DependencyProperty.Register(
        nameof(ErrorBrush), typeof(Brush), typeof(Terminal), new PropertyMetadata(null));

    public static readonly DependencyProperty MaxLinesProperty = DependencyProperty.Register(
        nameof(MaxLines), typeof(int), typeof(Terminal), new PropertyMetadata(5000, (d, _) => ((Terminal)d).TrimLines(), (_, v) => Math.Max(10, (int)v)));

    public static readonly DependencyProperty MaxHistoryProperty = DependencyProperty.Register(
        nameof(MaxHistory), typeof(int), typeof(Terminal), new PropertyMetadata(200, (d, _) => ((Terminal)d).TrimHistory(), (_, v) => Math.Max(0, (int)v)));

    public static readonly DependencyProperty EchoCommandsProperty = DependencyProperty.Register(
        nameof(EchoCommands), typeof(bool), typeof(Terminal), new PropertyMetadata(true));

    public static readonly DependencyProperty AutoScrollProperty = DependencyProperty.Register(
        nameof(AutoScroll), typeof(bool), typeof(Terminal), new PropertyMetadata(true));

    public static readonly DependencyProperty IsInputEnabledProperty = DependencyProperty.Register(
        nameof(IsInputEnabled), typeof(bool), typeof(Terminal), new PropertyMetadata(true, (d, e) => ((Terminal)d).OnInputEnabledChanged((bool)e.NewValue)));

    /// <summary>The text before the input ("&gt; ", "PS C:\&gt; ", "$ ").</summary>
    public string Prompt
    {
        get => (string)GetValue(PromptProperty);
        set => SetValue(PromptProperty, value);
    }

    /// <summary>The color of the prompt.</summary>
    public Brush? PromptBrush
    {
        get => (Brush?)GetValue(PromptBrushProperty);
        set => SetValue(PromptBrushProperty, value);
    }

    /// <summary>The color of <see cref="TerminalLineKind.Info"/> text.</summary>
    public Brush? InfoBrush
    {
        get => (Brush?)GetValue(InfoBrushProperty);
        set => SetValue(InfoBrushProperty, value);
    }

    /// <summary>The color of <see cref="TerminalLineKind.Success"/> text.</summary>
    public Brush? SuccessBrush
    {
        get => (Brush?)GetValue(SuccessBrushProperty);
        set => SetValue(SuccessBrushProperty, value);
    }

    /// <summary>The color of <see cref="TerminalLineKind.Warning"/> text.</summary>
    public Brush? WarningBrush
    {
        get => (Brush?)GetValue(WarningBrushProperty);
        set => SetValue(WarningBrushProperty, value);
    }

    /// <summary>The color of <see cref="TerminalLineKind.Error"/> text.</summary>
    public Brush? ErrorBrush
    {
        get => (Brush?)GetValue(ErrorBrushProperty);
        set => SetValue(ErrorBrushProperty, value);
    }

    /// <summary>How many lines are kept; older lines are removed. At least 10.</summary>
    public int MaxLines
    {
        get => (int)GetValue(MaxLinesProperty);
        set => SetValue(MaxLinesProperty, value);
    }

    /// <summary>How many typed commands are remembered for the Up and Down keys; 0 turns the history off.</summary>
    public int MaxHistory
    {
        get => (int)GetValue(MaxHistoryProperty);
        set => SetValue(MaxHistoryProperty, value);
    }

    /// <summary>Writes the prompt and the typed command to the output when a command is submitted.</summary>
    public bool EchoCommands
    {
        get => (bool)GetValue(EchoCommandsProperty);
        set => SetValue(EchoCommandsProperty, value);
    }

    /// <summary>Scrolls to the end when text is written.</summary>
    public bool AutoScroll
    {
        get => (bool)GetValue(AutoScrollProperty);
        set => SetValue(AutoScrollProperty, value);
    }

    /// <summary>False hides the prompt line, for example while a long command runs; set it back to true to type again.</summary>
    public bool IsInputEnabled
    {
        get => (bool)GetValue(IsInputEnabledProperty);
        set => SetValue(IsInputEnabledProperty, value);
    }

    /// <summary>The commands that were typed, oldest first.</summary>
    public IReadOnlyList<string> History => _history;

    /// <summary>Raised when the user presses Enter on the prompt line, or when <see cref="Submit"/> is called.</summary>
    public event EventHandler<TerminalCommandEventArgs>? CommandSubmitted;

    /// <summary>Raised when the user presses Ctrl+C with no text selected in the input.</summary>
    public event EventHandler? Interrupted;

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (_input != null) _input.PreviewKeyDown -= OnInputKeyDown;
        if (_output != null)
        {
            _output.Loaded -= OnOutputLoaded;
            _output.PreviewMouseLeftButtonUp -= OnOutputMouseUp;
            _output.Document = new FlowDocument();
        }

        _scroll = GetTemplateChild("PART_Scroll") as ScrollViewer;
        _output = GetTemplateChild("PART_Output") as RichTextBox;
        _input = GetTemplateChild("PART_Input") as TextBox;

        if (_output != null)
        {
            _output.Document = _document;
            _output.Loaded += OnOutputLoaded;
            _output.PreviewMouseLeftButtonUp += OnOutputMouseUp;
        }
        if (_input != null) _input.PreviewKeyDown += OnInputKeyDown;
        RequestScroll();
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonUp(e);
        FocusInputUnlessSelecting();
    }

    // The RichTextBox puts its own 5px side padding on the document when it loads; the output should line up with the prompt.
    private void OnOutputLoaded(object sender, RoutedEventArgs e) => _document.PagePadding = new Thickness(0);

    private void OnOutputMouseUp(object sender, MouseButtonEventArgs e) => FocusInputUnlessSelecting();

    private void FocusInputUnlessSelecting() => Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
    {
        if (_input != null && _input.IsVisible && (_output == null || _output.Selection.IsEmpty)) _input.Focus();
    }));

    /// <summary>Moves the keyboard focus to the input line.</summary>
    public bool FocusInput()
    {
        ApplyTemplate();
        return _input != null && _input.Focus();
    }

    /// <summary>The input line, as it is typed now.</summary>
    public string InputText
    {
        get => _input?.Text ?? string.Empty;
        set
        {
            ApplyTemplate();
            if (_input == null) return;
            _input.Text = value ?? string.Empty;
            _input.CaretIndex = _input.Text.Length;
        }
    }

    /// <summary>Writes text without ending the line. A line break in the text starts a new line.</summary>
    public void Write(string? text, TerminalLineKind kind = TerminalLineKind.Output)
    {
        if (string.IsNullOrEmpty(text)) return;
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => Write(text, kind)));
            return;
        }

        var piece = new StringBuilder();
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (ch == '\u001b' && i + 1 < text.Length && text[i + 1] == '[')
            {
                var end = i + 2;
                while (end < text.Length && (text[end] < '@' || text[end] > '~')) end++;
                if (end >= text.Length) break;
                if (text[end] == 'm')
                {
                    FlushPiece(piece, kind);
                    ApplyGraphicRendition(text.AsSpan(i + 2, end - i - 2));
                }
                i = end;
            }
            else if (ch == '\n')
            {
                FlushPiece(piece, kind);
                _line ??= NewParagraph();
                _line = null;
            }
            else if (ch == '\t')
            {
                piece.Append("    ");
            }
            else if (!char.IsControl(ch))
            {
                piece.Append(ch);
            }
        }
        FlushPiece(piece, kind);
        TrimLines();
        RequestScroll();
    }

    /// <summary>Writes text and ends the line.</summary>
    public void WriteLine(string? text = "", TerminalLineKind kind = TerminalLineKind.Output) => Write((text ?? string.Empty) + "\n", kind);

    public void WriteInfo(string? text) => WriteLine(text, TerminalLineKind.Info);

    public void WriteSuccess(string? text) => WriteLine(text, TerminalLineKind.Success);

    public void WriteWarning(string? text) => WriteLine(text, TerminalLineKind.Warning);

    public void WriteError(string? text) => WriteLine(text, TerminalLineKind.Error);

    /// <summary>Removes all output and the colors set by ANSI codes. The input line and the history stay.</summary>
    public void Clear()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(Clear));
            return;
        }
        _document.Blocks.Clear();
        _line = null;
        _ansiColor = null;
        _ansiBold = false;
    }

    /// <summary>Forgets the typed commands.</summary>
    public void ClearHistory()
    {
        _history.Clear();
        _historyIndex = 0;
        _draft = string.Empty;
    }

    /// <summary>The output as plain text.</summary>
    public string GetText() => new TextRange(_document.ContentStart, _document.ContentEnd).Text;

    /// <summary>Runs a command as if it was typed: echoes it (see <see cref="EchoCommands"/>), remembers it and raises <see cref="CommandSubmitted"/>.</summary>
    public void Submit(string command)
    {
        command ??= string.Empty;
        if (EchoCommands)
        {
            _line = null;
            AddRun(Prompt, PromptBrushProperty, null, false);
            AddRun(command, null, null, false);
            _line = null;
            TrimLines();
            RequestScroll();
        }

        if (!string.IsNullOrWhiteSpace(command)) AddHistory(command);
        _historyIndex = _history.Count;
        _draft = string.Empty;
        CommandSubmitted?.Invoke(this, new TerminalCommandEventArgs(command));
    }

    private void OnInputKeyDown(object sender, KeyEventArgs e)
    {
        if (_input == null) return;
        var modifiers = Keyboard.Modifiers;
        switch (e.Key)
        {
            case Key.Enter when modifiers == ModifierKeys.None:
                var command = _input.Text;
                _input.Clear();
                Submit(command);
                e.Handled = true;
                break;
            case Key.Up when modifiers == ModifierKeys.None:
                Recall(-1);
                e.Handled = true;
                break;
            case Key.Down when modifiers == ModifierKeys.None:
                Recall(1);
                e.Handled = true;
                break;
            case Key.Escape when modifiers == ModifierKeys.None && _input.Text.Length > 0:
                _input.Clear();
                e.Handled = true;
                break;
            case Key.L when modifiers == ModifierKeys.Control:
                Clear();
                e.Handled = true;
                break;
            case Key.C when modifiers == ModifierKeys.Control && _input.SelectionLength == 0 && (_output == null || _output.Selection.IsEmpty):
                _line = null;
                AddRun(Prompt, PromptBrushProperty, null, false);
                AddRun(_input.Text + "^C", null, null, false);
                _line = null;
                _input.Clear();
                _historyIndex = _history.Count;
                RequestScroll();
                Interrupted?.Invoke(this, EventArgs.Empty);
                e.Handled = true;
                break;
        }
    }

    private void Recall(int step)
    {
        if (_input == null || _history.Count == 0) return;
        var target = Math.Clamp(_historyIndex + step, 0, _history.Count);
        if (target == _historyIndex) return;
        if (_historyIndex == _history.Count) _draft = _input.Text;
        _historyIndex = target;
        _input.Text = target == _history.Count ? _draft : _history[target];
        _input.CaretIndex = _input.Text.Length;
    }

    private void AddHistory(string command)
    {
        if (MaxHistory == 0) return;
        if (_history.Count == 0 || _history[^1] != command) _history.Add(command);
        TrimHistory();
    }

    private void TrimHistory()
    {
        var extra = _history.Count - MaxHistory;
        if (extra > 0) _history.RemoveRange(0, extra);
        _historyIndex = Math.Min(_historyIndex, _history.Count);
    }

    private void OnInputEnabledChanged(bool enabled)
    {
        if (!enabled)
        {
            _inputHadFocus = _input?.IsKeyboardFocusWithin == true;
            return;
        }
        if (_inputHadFocus) Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => _input?.Focus()));
        RequestScroll();
    }

    private DependencyProperty? BrushFor(TerminalLineKind kind) => kind switch
    {
        TerminalLineKind.Info => InfoBrushProperty,
        TerminalLineKind.Success => SuccessBrushProperty,
        TerminalLineKind.Warning => WarningBrushProperty,
        TerminalLineKind.Error => ErrorBrushProperty,
        _ => null,
    };

    private void FlushPiece(StringBuilder piece, TerminalLineKind kind)
    {
        if (piece.Length == 0) return;
        var property = BrushFor(kind);
        AddRun(piece.ToString(), property, kind == TerminalLineKind.Output ? _ansiColor : null, kind == TerminalLineKind.Output && _ansiBold);
        piece.Clear();
    }

    /// <summary>Adds a run to the open line. A themed brush is bound, so already written text follows a theme change.</summary>
    private void AddRun(string text, DependencyProperty? brushProperty, Brush? color, bool bold)
    {
        if (text.Length == 0) return;
        _line ??= NewParagraph();
        var run = new Run(text);
        if (brushProperty != null) run.SetBinding(TextElement.ForegroundProperty, new Binding(brushProperty.Name) { Source = this });
        else if (color != null) run.Foreground = color;
        if (bold) run.FontWeight = FontWeights.Bold;
        _line.Inlines.Add(run);
    }

    private Paragraph NewParagraph()
    {
        var paragraph = new Paragraph { Margin = new Thickness(0) };
        _document.Blocks.Add(paragraph);
        return paragraph;
    }

    private void TrimLines()
    {
        var extra = _document.Blocks.Count - MaxLines;
        if (extra <= 0) return;
        for (var i = 0; i < extra && _document.Blocks.FirstBlock is { } first; i++)
        {
            if (ReferenceEquals(first, _line)) _line = null;
            _document.Blocks.Remove(first);
        }
    }

    private void RequestScroll()
    {
        if (!AutoScroll || _scrollPending) return;
        _scrollPending = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            _scrollPending = false;
            _scroll?.ScrollToEnd();
        }));
    }

    private void ApplyGraphicRendition(ReadOnlySpan<char> parameters)
    {
        var values = new List<int>();
        foreach (var part in parameters.ToString().Split(';'))
        {
            values.Add(part.Length == 0 ? 0 : int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : -1);
        }
        if (values.Count == 0) values.Add(0);

        for (var i = 0; i < values.Count; i++)
        {
            var code = values[i];
            switch (code)
            {
                case 0:
                    _ansiColor = null;
                    _ansiBold = false;
                    break;
                case 1:
                    _ansiBold = true;
                    break;
                case 22:
                    _ansiBold = false;
                    break;
                case 39:
                    _ansiColor = null;
                    break;
                case >= 30 and <= 37:
                    _ansiColor = AnsiNormal[code - 30];
                    break;
                case >= 90 and <= 97:
                    _ansiColor = AnsiBright[code - 90];
                    break;
                case 38 when i + 4 < values.Count && values[i + 1] == 2:
                    _ansiColor = Solid((byte)Math.Clamp(values[i + 2], 0, 255), (byte)Math.Clamp(values[i + 3], 0, 255), (byte)Math.Clamp(values[i + 4], 0, 255));
                    i += 4;
                    break;
                case 38 when i + 2 < values.Count && values[i + 1] == 5:
                    i += 2;
                    break;
            }
        }
    }

    private static Brush Solid(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private static Brush[] CreatePalette(params string[] colors)
    {
        var palette = new Brush[colors.Length];
        for (var i = 0; i < colors.Length; i++)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colors[i]));
            brush.Freeze();
            palette[i] = brush;
        }
        return palette;
    }
}
