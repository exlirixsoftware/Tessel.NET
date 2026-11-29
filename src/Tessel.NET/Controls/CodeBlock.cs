using System;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using Tessel.NET.Theming;

namespace Tessel.NET.Controls;

/// <summary>The colors of the token kinds of a highlighted code. A null brush uses the text color of the control.</summary>
public sealed class CodeColors
{
    public Brush? Keyword { get; set; }

    public Brush? Type { get; set; }

    public Brush? Function { get; set; }

    public Brush? String { get; set; }

    public Brush? Number { get; set; }

    public Brush? Comment { get; set; }

    public Brush? Constant { get; set; }

    public Brush? Attribute { get; set; }

    public Brush? Tag { get; set; }

    public Brush? Property { get; set; }

    public Brush? Variable { get; set; }

    public Brush? Operator { get; set; }

    public Brush? Punctuation { get; set; }

    private static Brush Solid(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    /// <summary>A light palette (like the Light+ theme of Visual Studio Code).</summary>
    public static CodeColors Light { get; } = new()
    {
        Keyword = Solid("#0000FF"), Type = Solid("#267F99"), Function = Solid("#795E26"), String = Solid("#A31515"), Number = Solid("#098658"),
        Comment = Solid("#008000"), Constant = Solid("#0070C1"), Attribute = Solid("#AF00DB"), Tag = Solid("#800000"), Property = Solid("#E50000"), Variable = Solid("#001080"),
    };

    /// <summary>A dark palette (like the Dark+ theme of Visual Studio Code).</summary>
    public static CodeColors Dark { get; } = new()
    {
        Keyword = Solid("#569CD6"), Type = Solid("#4EC9B0"), Function = Solid("#DCDCAA"), String = Solid("#CE9178"), Number = Solid("#B5CEA8"),
        Comment = Solid("#6A9955"), Constant = Solid("#4FC1FF"), Attribute = Solid("#C586C0"), Tag = Solid("#569CD6"), Property = Solid("#9CDCFE"), Variable = Solid("#9CDCFE"),
    };

    /// <summary>The palette of a theme.</summary>
    public static CodeColors For(AppTheme theme) => theme == AppTheme.Dark ? Dark : Light;

    public Brush? For(CodeTokenKind kind) => kind switch
    {
        CodeTokenKind.Keyword => Keyword,
        CodeTokenKind.Type => Type,
        CodeTokenKind.Function => Function,
        CodeTokenKind.String => String,
        CodeTokenKind.Number => Number,
        CodeTokenKind.Comment => Comment,
        CodeTokenKind.Constant => Constant,
        CodeTokenKind.Attribute => Attribute,
        CodeTokenKind.Tag => Tag,
        CodeTokenKind.Property => Property,
        CodeTokenKind.Variable => Variable,
        CodeTokenKind.Operator => Operator,
        CodeTokenKind.Punctuation => Punctuation,
        _ => null,
    };
}

/// <summary>
/// Shows source code with syntax highlighting: keywords, types, strings, numbers, comments and more in 21 languages (see
/// <see cref="CodeLanguages"/>). Set <see cref="Syntax"/> to a name or file extension, or leave it on <c>auto</c> and the language is
/// detected from the code. The text can be selected, a button copies it, and the colors follow the light and dark theme.
/// <code>&lt;tessel:CodeBlock Syntax="csharp" Code="{Binding Snippet}" ShowLineNumbers="True" /&gt;</code>
/// </summary>
[TemplatePart(Name = "PART_Code", Type = typeof(RichTextBox))]
[TemplatePart(Name = "PART_Lines", Type = typeof(TextBlock))]
[TemplatePart(Name = "PART_Copy", Type = typeof(Button))]
public class CodeBlock : Control
{
    /// <summary>Code longer than this is shown without colors (a safety limit for very large texts).</summary>
    public const int MaxHighlightLength = 400_000;

    private RichTextBox? _code;
    private TextBlock? _lines;
    private Button? _copy;
    private readonly DispatcherTimer _copiedTimer = new() { Interval = TimeSpan.FromSeconds(1.6) };
    private bool _themeHooked;

    static CodeBlock()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(CodeBlock), new FrameworkPropertyMetadata(typeof(CodeBlock)));
        FocusableProperty.OverrideMetadata(typeof(CodeBlock), new FrameworkPropertyMetadata(false));
    }

    public CodeBlock()
    {
        _copiedTimer.Tick += (_, _) =>
        {
            _copiedTimer.Stop();
            if (_copy != null) _copy.Content = "Copy";
        };
        Loaded += (_, _) =>
        {
            if (_themeHooked) return;
            _themeHooked = true;
            ThemeManager.ThemeChanged += OnThemeChanged;
            Rebuild();
        };
        Unloaded += (_, _) =>
        {
            ThemeManager.ThemeChanged -= OnThemeChanged;
            _themeHooked = false;
        };
    }

    public static readonly DependencyProperty CodeProperty = DependencyProperty.Register(
        nameof(Code), typeof(string), typeof(CodeBlock), new PropertyMetadata(string.Empty, (d, _) => ((CodeBlock)d).Rebuild()));

    public static readonly DependencyProperty SyntaxProperty = DependencyProperty.Register(
        nameof(Syntax), typeof(string), typeof(CodeBlock), new PropertyMetadata("auto", (d, _) => ((CodeBlock)d).Rebuild()));

    public static readonly DependencyProperty ShowLineNumbersProperty = DependencyProperty.Register(
        nameof(ShowLineNumbers), typeof(bool), typeof(CodeBlock), new PropertyMetadata(false, (d, _) => ((CodeBlock)d).Rebuild()));

    public static readonly DependencyProperty ShowHeaderProperty = DependencyProperty.Register(
        nameof(ShowHeader), typeof(bool), typeof(CodeBlock), new PropertyMetadata(true));

    public static readonly DependencyProperty WordWrapProperty = DependencyProperty.Register(
        nameof(WordWrap), typeof(bool), typeof(CodeBlock), new PropertyMetadata(false, (d, _) => ((CodeBlock)d).Rebuild()));

    public static readonly DependencyProperty TabSizeProperty = DependencyProperty.Register(
        nameof(TabSize), typeof(int), typeof(CodeBlock), new PropertyMetadata(4, (d, _) => ((CodeBlock)d).Rebuild(), (_, v) => Math.Clamp((int)v, 1, 16)));

    public static readonly DependencyProperty FirstLineNumberProperty = DependencyProperty.Register(
        nameof(FirstLineNumber), typeof(int), typeof(CodeBlock), new PropertyMetadata(1, (d, _) => ((CodeBlock)d).Rebuild()));

    public static readonly DependencyProperty ColorsProperty = DependencyProperty.Register(
        nameof(Colors), typeof(CodeColors), typeof(CodeBlock), new PropertyMetadata(null, (d, _) => ((CodeBlock)d).Rebuild()));

    private static readonly DependencyPropertyKey ResolvedLanguagePropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(ResolvedLanguage), typeof(CodeLanguage), typeof(CodeBlock), new PropertyMetadata(CodeLanguages.Plain));

    public static readonly DependencyProperty ResolvedLanguageProperty = ResolvedLanguagePropertyKey.DependencyProperty;

    /// <summary>The source code to show.</summary>
    public string Code
    {
        get => (string)GetValue(CodeProperty);
        set => SetValue(CodeProperty, value);
    }

    /// <summary>A language name ("csharp", "C#", "js"), an alias or a file extension (".py"); <c>auto</c> (or empty) detects it from the code.</summary>
    public string Syntax
    {
        get => (string)GetValue(SyntaxProperty);
        set => SetValue(SyntaxProperty, value);
    }

    public bool ShowLineNumbers
    {
        get => (bool)GetValue(ShowLineNumbersProperty);
        set => SetValue(ShowLineNumbersProperty, value);
    }

    /// <summary>Shows the bar with the name of the language and the copy button.</summary>
    public bool ShowHeader
    {
        get => (bool)GetValue(ShowHeaderProperty);
        set => SetValue(ShowHeaderProperty, value);
    }

    /// <summary>Wraps long lines instead of scrolling sideways.</summary>
    public bool WordWrap
    {
        get => (bool)GetValue(WordWrapProperty);
        set => SetValue(WordWrapProperty, value);
    }

    /// <summary>The number of spaces a tab is shown as.</summary>
    public int TabSize
    {
        get => (int)GetValue(TabSizeProperty);
        set => SetValue(TabSizeProperty, value);
    }

    public int FirstLineNumber
    {
        get => (int)GetValue(FirstLineNumberProperty);
        set => SetValue(FirstLineNumberProperty, value);
    }

    /// <summary>The colors of the tokens; null uses a light or dark palette to match the theme.</summary>
    public CodeColors? Colors
    {
        get => (CodeColors?)GetValue(ColorsProperty);
        set => SetValue(ColorsProperty, value);
    }

    /// <summary>The language that is used: the one that <see cref="Syntax"/> names, or the detected one.</summary>
    public CodeLanguage ResolvedLanguage => (CodeLanguage)GetValue(ResolvedLanguageProperty);

    /// <summary>Raised after the code was copied to the clipboard.</summary>
    public event EventHandler? Copied;

    /// <summary>The code with tabs replaced by spaces, as it is shown.</summary>
    internal string DisplayCode => (Code ?? string.Empty).Replace("\r\n", "\n").Replace("\t", new string(' ', TabSize));

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (_copy != null) _copy.Click -= OnCopyClick;
        _code = GetTemplateChild("PART_Code") as RichTextBox;
        _lines = GetTemplateChild("PART_Lines") as TextBlock;
        _copy = GetTemplateChild("PART_Copy") as Button;
        if (_copy != null) _copy.Click += OnCopyClick;
        Rebuild();
    }

    private void OnThemeChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(Rebuild);

    private void OnCopyClick(object sender, RoutedEventArgs e) => CopyToClipboard();

    /// <summary>Puts the code on the clipboard.</summary>
    public bool CopyToClipboard()
    {
        try
        {
            Clipboard.SetText(Code ?? string.Empty);
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            return false;
        }
        if (_copy != null)
        {
            _copy.Content = "Copied";
            _copiedTimer.Stop();
            _copiedTimer.Start();
        }
        Copied?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private CodeLanguage Resolve()
    {
        var name = Syntax?.Trim();
        if (string.IsNullOrEmpty(name) || name.Equals("auto", StringComparison.OrdinalIgnoreCase)) return CodeDetector.Detect(Code).Language ?? CodeLanguages.Plain;
        return CodeLanguages.Find(name) ?? CodeLanguages.Plain;
    }

    private void Rebuild()
    {
        var language = Resolve();
        SetValue(ResolvedLanguagePropertyKey, language);
        if (_code == null) return;

        var text = DisplayCode;
        var colors = Colors ?? CodeColors.For(ThemeManager.ActualTheme);
        var tokens = text.Length <= MaxHighlightLength ? language.Tokenize(text) : [];

        var lineHeight = FontSize * 1.55;
        var paragraph = new Paragraph { Margin = new Thickness(0), LineHeight = lineHeight, LineStackingStrategy = LineStackingStrategy.BlockLineHeight };
        var position = 0;
        foreach (var token in tokens)
        {
            if (token.Start > position) Append(paragraph, text[position..token.Start], null);
            Append(paragraph, text.Substring(token.Start, token.Length), colors.For(token.Kind));
            position = token.Start + token.Length;
        }
        if (position < text.Length) Append(paragraph, text[position..], null);

        var document = new FlowDocument(paragraph)
        {
            PagePadding = new Thickness(0),
            FontFamily = FontFamily,
            FontSize = FontSize,
            Foreground = Foreground,
            PageWidth = WordWrap ? double.NaN : LongestLineWidth(text) + 24,
        };
        _code.Document = document;

        if (_lines != null)
        {
            _lines.Visibility = ShowLineNumbers ? Visibility.Visible : Visibility.Collapsed;
            if (ShowLineNumbers)
            {
                var count = text.Count(c => c == '\n') + 1;
                var builder = new StringBuilder();
                for (var i = 0; i < count; i++)
                {
                    if (i > 0) builder.Append('\n');
                    builder.Append(FirstLineNumber + i);
                }
                _lines.Text = builder.ToString();
                _lines.LineHeight = lineHeight;
                _lines.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            }
        }
    }

    /// <summary>The width of the longest line, so the document is as wide as the code and the scroll viewer can scroll sideways.</summary>
    private double LongestLineWidth(string text)
    {
        var longest = text.Split('\n').OrderByDescending(l => l.Length).FirstOrDefault() ?? string.Empty;
        if (longest.Length == 0) return 0;
        var typeface = new Typeface(FontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        return new FormattedText(longest, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, FontSize, Brushes.Black, VisualTreeHelper.GetDpi(this).PixelsPerDip).WidthIncludingTrailingWhitespace;
    }

    /// <summary>Adds a piece of text; line breaks become real line breaks so lines stay selectable and aligned.</summary>
    internal static void Append(Paragraph target, string text, Brush? brush)
    {
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0) target.Inlines.Add(new LineBreak());
            if (lines[i].Length == 0) continue;
            var run = new Run(lines[i]);
            if (brush != null) run.Foreground = brush;
            target.Inlines.Add(run);
        }
    }
}
