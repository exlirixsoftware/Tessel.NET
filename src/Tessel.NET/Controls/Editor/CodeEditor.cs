using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using Tessel.NET.Theming;

namespace Tessel.NET.Controls;

/// <summary>
/// A code editor: syntax highlighting for 21 languages, a gutter with line numbers, icons (breakpoints, bookmarks, problems, the changes since
/// the last save) and fold buttons, a minimap, code folding, find and replace, go to line, bracket matching, auto indent and auto close,
/// comment toggling, line commands, undo and redo, word wrap, indent guides, rulers, diagnostics with squiggles and tooltips, and a
/// completion list. Everything is drawn by the control; there are no dependencies. Use a monospaced font.
/// <code>&lt;tessel:CodeEditor Syntax="csharp" Text="{Binding Source, Mode=TwoWay}" /&gt;</code>
/// Line numbers and columns are numbered from 1, offsets from 0.
/// </summary>
[TemplatePart(Name = "PART_Gutter", Type = typeof(Border))]
[TemplatePart(Name = "PART_View", Type = typeof(Border))]
[TemplatePart(Name = "PART_Minimap", Type = typeof(Border))]
[TemplatePart(Name = "PART_VScroll", Type = typeof(ScrollBar))]
[TemplatePart(Name = "PART_HScroll", Type = typeof(ScrollBar))]
public partial class CodeEditor : Control
{
    /// <summary>Text longer than this is shown without colors and folding.</summary>
    public const int MaxHighlightLength = 1_500_000;

    internal const double TextPadding = 8;

    private readonly EditorLayout _layout;
    private readonly DispatcherTimer _analysisTimer = new() { Interval = TimeSpan.FromMilliseconds(130) };
    private readonly LineMap<bool> _folded = new();
    private readonly LineMap<LineChangeState> _changes = new();
    private readonly List<FoldingRegion> _foldings = [];
    private List<CodeToken> _tokens = [];
    private EditorGutter? _gutter;
    private EditorTextView? _view;
    private EditorMinimap? _minimap;
    private EditorErrorStrip? _errorStrip;
    private ScrollBar? _vScroll;
    private ScrollBar? _hScroll;
    private int _anchor;
    private int _caret;
    private int _desiredColumn = -1;
    private double _verticalOffset;
    private double _horizontalOffset;
    private double _viewportWidth;
    private double _viewportHeight;
    private bool _syncingScroll;
    private bool _syncingText;
    private int _maxLineLengthVersion = -1;
    private int _maxLineLength;
    private int _analysisVersion;
    private (int Open, int Close)? _bracketPair;
    private Typeface _typeface = new("Consolas");
    private bool _themeHooked;

    static CodeEditor()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(CodeEditor), new FrameworkPropertyMetadata(typeof(CodeEditor)));
        FocusableProperty.OverrideMetadata(typeof(CodeEditor), new FrameworkPropertyMetadata(false));
    }

    public CodeEditor()
    {
        Document = new TextDocument();
        _layout = new EditorLayout(Document);
        Document.SelectionProvider = () => new TextSelection(_anchor, _caret);
        Document.Changed += OnDocumentChanged;
        Document.Reset += OnDocumentReset;
        Document.UndoRedoApplied += OnUndoRedoApplied;
        Diagnostics = new ObservableCollection<EditorDiagnostic>();
        Diagnostics.CollectionChanged += (_, _) => InvalidateAll();
        GutterMarkers = new ObservableCollection<GutterMarker>();
        GutterMarkers.CollectionChanged += OnMarkersChanged;
        CompletionProvider = new WordCompletionProvider();
        _analysisTimer.Tick += (_, _) =>
        {
            _analysisTimer.Stop();
            StartAnalysis(false);
        };
        InitializeFind();
        InitializeMenu();
        Loaded += (_, _) =>
        {
            if (_themeHooked) return;
            _themeHooked = true;
            ThemeManager.ThemeChanged += OnThemeChanged;
            UpdateMetrics();
            InvalidateAll();
        };
        Unloaded += (_, _) =>
        {
            ThemeManager.ThemeChanged -= OnThemeChanged;
            _themeHooked = false;
        };
    }

    // ---------------------------------------------------------------------------------------------------------------- properties

    private static DependencyProperty Register<T>(string name, T defaultValue, Action<CodeEditor, DependencyPropertyChangedEventArgs>? changed = null, FrameworkPropertyMetadataOptions options = FrameworkPropertyMetadataOptions.None, CoerceValueCallback? coerce = null) =>
        DependencyProperty.Register(name, typeof(T), typeof(CodeEditor), new FrameworkPropertyMetadata(defaultValue, options, changed == null ? null : (d, e) => changed((CodeEditor)d, e), coerce));

    private static DependencyPropertyKey RegisterReadOnly<T>(string name, T defaultValue) =>
        DependencyProperty.RegisterReadOnly(name, typeof(T), typeof(CodeEditor), new PropertyMetadata(defaultValue));

    private static void Redraw(CodeEditor editor, DependencyPropertyChangedEventArgs e) => editor.InvalidateAll();

    private static void Relayout(CodeEditor editor, DependencyPropertyChangedEventArgs e) => editor.RelayoutAndRedraw();

    public static readonly DependencyProperty TextProperty = Register(nameof(Text), "", (d, e) => d.OnTextPropertyChanged((string)e.NewValue), FrameworkPropertyMetadataOptions.BindsTwoWayByDefault);

    public static readonly DependencyProperty SyntaxProperty = Register(nameof(Syntax), "plain", (d, _) => d.OnSyntaxChanged());

    private static readonly DependencyPropertyKey ResolvedLanguagePropertyKey = RegisterReadOnly<CodeLanguage>(nameof(ResolvedLanguage), CodeLanguages.Plain);

    public static readonly DependencyProperty ResolvedLanguageProperty = ResolvedLanguagePropertyKey.DependencyProperty;

    public static readonly DependencyProperty IsReadOnlyProperty = Register(nameof(IsReadOnly), false, Redraw);

    public static readonly DependencyProperty ShowLineNumbersProperty = Register(nameof(ShowLineNumbers), true, Relayout);

    public static readonly DependencyProperty ShowFoldingProperty = Register(nameof(ShowFolding), true, Relayout);

    public static readonly DependencyProperty ShowGutterIconsProperty = Register(nameof(ShowGutterIcons), true, Relayout);

    public static readonly DependencyProperty ShowMinimapProperty = Register(nameof(ShowMinimap), true, Relayout);

    public static readonly DependencyProperty ShowErrorStripProperty = Register(nameof(ShowErrorStrip), true, Relayout);

    public static readonly DependencyProperty ShowStatusBarProperty = Register(nameof(ShowStatusBar), false);

    public static readonly DependencyProperty ShowIndentGuidesProperty = Register(nameof(ShowIndentGuides), true, Redraw);

    public static readonly DependencyProperty ShowWhitespaceProperty = Register(nameof(ShowWhitespace), false, Redraw);

    public static readonly DependencyProperty WordWrapProperty = Register(nameof(WordWrap), false, Relayout);

    public static readonly DependencyProperty HighlightCurrentLineProperty = Register(nameof(HighlightCurrentLine), true, Redraw);

    public static readonly DependencyProperty HighlightMatchingBracketsProperty = Register(nameof(HighlightMatchingBrackets), true, (d, _) => d.UpdateBracketMatch());

    public static readonly DependencyProperty AutoCloseBracketsProperty = Register(nameof(AutoCloseBrackets), true);

    public static readonly DependencyProperty AutoIndentProperty = Register(nameof(AutoIndent), true);

    public static readonly DependencyProperty AutoCompleteProperty = Register(nameof(AutoComplete), true);

    public static readonly DependencyProperty TabSizeProperty = Register(nameof(TabSize), 4, Relayout, FrameworkPropertyMetadataOptions.None, (_, v) => Math.Clamp((int)v, 1, 16));

    public static readonly DependencyProperty InsertSpacesProperty = Register(nameof(InsertSpaces), true);

    public static readonly DependencyProperty RulersProperty = Register(nameof(Rulers), "", Redraw);

    public static readonly DependencyProperty ScrollBeyondLastLineProperty = Register(nameof(ScrollBeyondLastLine), true, Relayout);

    public static readonly DependencyProperty MinimapWidthProperty = Register(nameof(MinimapWidth), 110.0, Relayout, FrameworkPropertyMetadataOptions.None, (_, v) => Math.Clamp((double)v, 40, 400));

    public static readonly DependencyProperty ColorsProperty = Register<CodeColors?>(nameof(Colors), null, Redraw);

    public static readonly DependencyProperty IsOverwriteModeProperty = Register(nameof(IsOverwriteMode), false, Redraw);

    private static readonly DependencyPropertyKey CaretLinePropertyKey = RegisterReadOnly(nameof(CaretLine), 1);

    public static readonly DependencyProperty CaretLineProperty = CaretLinePropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey CaretColumnPropertyKey = RegisterReadOnly(nameof(CaretColumn), 1);

    public static readonly DependencyProperty CaretColumnProperty = CaretColumnPropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey SelectionLengthPropertyKey = RegisterReadOnly(nameof(SelectionLength), 0);

    public static readonly DependencyProperty SelectionLengthProperty = SelectionLengthPropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey LineCountPropertyKey = RegisterReadOnly(nameof(LineCount), 1);

    public static readonly DependencyProperty LineCountProperty = LineCountPropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey IsModifiedPropertyKey = RegisterReadOnly(nameof(IsModified), false);

    public static readonly DependencyProperty IsModifiedProperty = IsModifiedPropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey LineEndingNamePropertyKey = RegisterReadOnly(nameof(LineEndingName), "CRLF");

    public static readonly DependencyProperty LineEndingNameProperty = LineEndingNamePropertyKey.DependencyProperty;

    public static readonly DependencyProperty SelectionBrushProperty = Register<Brush?>(nameof(SelectionBrush), null, Redraw);

    public static readonly DependencyProperty InactiveSelectionBrushProperty = Register<Brush?>(nameof(InactiveSelectionBrush), null, Redraw);

    public static readonly DependencyProperty CurrentLineBrushProperty = Register<Brush?>(nameof(CurrentLineBrush), null, Redraw);

    public static readonly DependencyProperty LineNumberBrushProperty = Register<Brush?>(nameof(LineNumberBrush), null, Redraw);

    public static readonly DependencyProperty CurrentLineNumberBrushProperty = Register<Brush?>(nameof(CurrentLineNumberBrush), null, Redraw);

    public static readonly DependencyProperty GutterBackgroundProperty = Register<Brush?>(nameof(GutterBackground), null, Redraw);

    public static readonly DependencyProperty IndentGuideBrushProperty = Register<Brush?>(nameof(IndentGuideBrush), null, Redraw);

    public static readonly DependencyProperty WhitespaceBrushProperty = Register<Brush?>(nameof(WhitespaceBrush), null, Redraw);

    public static readonly DependencyProperty MatchingBracketBrushProperty = Register<Brush?>(nameof(MatchingBracketBrush), null, Redraw);

    public static readonly DependencyProperty FindMatchBrushProperty = Register<Brush?>(nameof(FindMatchBrush), null, Redraw);

    public static readonly DependencyProperty CurrentFindMatchBrushProperty = Register<Brush?>(nameof(CurrentFindMatchBrush), null, Redraw);

    public static readonly DependencyProperty RulerBrushProperty = Register<Brush?>(nameof(RulerBrush), null, Redraw);

    public static readonly DependencyProperty CaretBrushProperty = Register<Brush?>(nameof(CaretBrush), null, Redraw);

    public static readonly DependencyProperty ErrorBrushProperty = Register<Brush?>(nameof(ErrorBrush), null, Redraw);

    public static readonly DependencyProperty WarningBrushProperty = Register<Brush?>(nameof(WarningBrush), null, Redraw);

    public static readonly DependencyProperty InfoBrushProperty = Register<Brush?>(nameof(InfoBrush), null, Redraw);

    public static readonly DependencyProperty HintBrushProperty = Register<Brush?>(nameof(HintBrush), null, Redraw);

    public static readonly DependencyProperty ExecutionLineBrushProperty = Register<Brush?>(nameof(ExecutionLineBrush), null, Redraw);

    public static readonly DependencyProperty BreakpointBrushProperty = Register<Brush?>(nameof(BreakpointBrush), null, Redraw);

    public static readonly DependencyProperty BookmarkBrushProperty = Register<Brush?>(nameof(BookmarkBrush), null, Redraw);

    public static readonly DependencyProperty ChangeUnsavedBrushProperty = Register<Brush?>(nameof(ChangeUnsavedBrush), null, Redraw);

    public static readonly DependencyProperty ChangeSavedBrushProperty = Register<Brush?>(nameof(ChangeSavedBrush), null, Redraw);

    public static readonly DependencyProperty MinimapSliderBrushProperty = Register<Brush?>(nameof(MinimapSliderBrush), null, Redraw);

    /// <summary>The text of the editor. Binds two-way; the binding is updated shortly after typing stops.</summary>
    public string Text
    {
        get => Document.Text;
        set
        {
            SetValue(TextProperty, value ?? string.Empty);
            if (!_syncingText && Document.Text != (value ?? string.Empty)) Document.Text = value ?? string.Empty;
        }
    }

    /// <summary>A language name ("csharp", "C#", "js"), an alias or a file extension (".py"); <c>auto</c> detects it from the text; <c>plain</c> turns highlighting off.</summary>
    public string Syntax
    {
        get => (string)GetValue(SyntaxProperty);
        set => SetValue(SyntaxProperty, value);
    }

    /// <summary>The language in use: the one <see cref="Syntax"/> names, or the detected one.</summary>
    public CodeLanguage ResolvedLanguage => (CodeLanguage)GetValue(ResolvedLanguageProperty);

    public bool IsReadOnly
    {
        get => (bool)GetValue(IsReadOnlyProperty);
        set => SetValue(IsReadOnlyProperty, value);
    }

    public bool ShowLineNumbers
    {
        get => (bool)GetValue(ShowLineNumbersProperty);
        set => SetValue(ShowLineNumbersProperty, value);
    }

    /// <summary>Shows the fold buttons in the gutter.</summary>
    public bool ShowFolding
    {
        get => (bool)GetValue(ShowFoldingProperty);
        set => SetValue(ShowFoldingProperty, value);
    }

    /// <summary>Shows the column for breakpoints, bookmarks and problem icons.</summary>
    public bool ShowGutterIcons
    {
        get => (bool)GetValue(ShowGutterIconsProperty);
        set => SetValue(ShowGutterIconsProperty, value);
    }

    public bool ShowMinimap
    {
        get => (bool)GetValue(ShowMinimapProperty);
        set => SetValue(ShowMinimapProperty, value);
    }

    /// <summary>Shows the strip at the right edge with a mark for each problem, breakpoint, bookmark, changed line and find match; clicking a mark goes there.</summary>
    public bool ShowErrorStrip
    {
        get => (bool)GetValue(ShowErrorStripProperty);
        set => SetValue(ShowErrorStripProperty, value);
    }

    /// <summary>Shows a bar with the line and column, the language, the indentation and the line ending.</summary>
    public bool ShowStatusBar
    {
        get => (bool)GetValue(ShowStatusBarProperty);
        set => SetValue(ShowStatusBarProperty, value);
    }

    public bool ShowIndentGuides
    {
        get => (bool)GetValue(ShowIndentGuidesProperty);
        set => SetValue(ShowIndentGuidesProperty, value);
    }

    /// <summary>Shows spaces as dots and tabs as arrows.</summary>
    public bool ShowWhitespace
    {
        get => (bool)GetValue(ShowWhitespaceProperty);
        set => SetValue(ShowWhitespaceProperty, value);
    }

    /// <summary>Wraps long lines at the width of the editor instead of scrolling sideways.</summary>
    public bool WordWrap
    {
        get => (bool)GetValue(WordWrapProperty);
        set => SetValue(WordWrapProperty, value);
    }

    public bool HighlightCurrentLine
    {
        get => (bool)GetValue(HighlightCurrentLineProperty);
        set => SetValue(HighlightCurrentLineProperty, value);
    }

    public bool HighlightMatchingBrackets
    {
        get => (bool)GetValue(HighlightMatchingBracketsProperty);
        set => SetValue(HighlightMatchingBracketsProperty, value);
    }

    /// <summary>Typing <c>(</c>, <c>[</c>, <c>{</c>, a quote or a backtick adds the closing one.</summary>
    public bool AutoCloseBrackets
    {
        get => (bool)GetValue(AutoCloseBracketsProperty);
        set => SetValue(AutoCloseBracketsProperty, value);
    }

    /// <summary>A new line starts with the indentation of the line before (one more after an opening bracket or a colon).</summary>
    public bool AutoIndent
    {
        get => (bool)GetValue(AutoIndentProperty);
        set => SetValue(AutoIndentProperty, value);
    }

    /// <summary>Opens the completion list while typing a word; Ctrl+Space opens it always.</summary>
    public bool AutoComplete
    {
        get => (bool)GetValue(AutoCompleteProperty);
        set => SetValue(AutoCompleteProperty, value);
    }

    public int TabSize
    {
        get => (int)GetValue(TabSizeProperty);
        set => SetValue(TabSizeProperty, value);
    }

    /// <summary>The Tab key inserts spaces (true) or a tab character (false).</summary>
    public bool InsertSpaces
    {
        get => (bool)GetValue(InsertSpacesProperty);
        set => SetValue(InsertSpacesProperty, value);
    }

    /// <summary>Columns for vertical rulers, separated by commas ("80,120").</summary>
    public string Rulers
    {
        get => (string)GetValue(RulersProperty);
        set => SetValue(RulersProperty, value);
    }

    /// <summary>Lets the last line scroll up to the top of the editor.</summary>
    public bool ScrollBeyondLastLine
    {
        get => (bool)GetValue(ScrollBeyondLastLineProperty);
        set => SetValue(ScrollBeyondLastLineProperty, value);
    }

    public double MinimapWidth
    {
        get => (double)GetValue(MinimapWidthProperty);
        set => SetValue(MinimapWidthProperty, value);
    }

    /// <summary>The colors of the tokens; null uses a light or dark palette to match the theme.</summary>
    public CodeColors? Colors
    {
        get => (CodeColors?)GetValue(ColorsProperty);
        set => SetValue(ColorsProperty, value);
    }

    /// <summary>Typing replaces the next character instead of pushing it (the Insert key switches it).</summary>
    public bool IsOverwriteMode
    {
        get => (bool)GetValue(IsOverwriteModeProperty);
        set => SetValue(IsOverwriteModeProperty, value);
    }

    public int CaretLine => (int)GetValue(CaretLineProperty);

    public int CaretColumn => (int)GetValue(CaretColumnProperty);

    public int SelectionLength => (int)GetValue(SelectionLengthProperty);

    public int LineCount => (int)GetValue(LineCountProperty);

    /// <summary>True when the text differs from the text at the last <see cref="MarkSaved"/> (or the loaded text).</summary>
    public bool IsModified => (bool)GetValue(IsModifiedProperty);

    /// <summary>"CRLF" or "LF": the line ending that is used when the text is saved.</summary>
    public string LineEndingName => (string)GetValue(LineEndingNameProperty);

    public Brush? SelectionBrush { get => (Brush?)GetValue(SelectionBrushProperty); set => SetValue(SelectionBrushProperty, value); }

    public Brush? InactiveSelectionBrush { get => (Brush?)GetValue(InactiveSelectionBrushProperty); set => SetValue(InactiveSelectionBrushProperty, value); }

    public Brush? CurrentLineBrush { get => (Brush?)GetValue(CurrentLineBrushProperty); set => SetValue(CurrentLineBrushProperty, value); }

    public Brush? LineNumberBrush { get => (Brush?)GetValue(LineNumberBrushProperty); set => SetValue(LineNumberBrushProperty, value); }

    public Brush? CurrentLineNumberBrush { get => (Brush?)GetValue(CurrentLineNumberBrushProperty); set => SetValue(CurrentLineNumberBrushProperty, value); }

    public Brush? GutterBackground { get => (Brush?)GetValue(GutterBackgroundProperty); set => SetValue(GutterBackgroundProperty, value); }

    public Brush? IndentGuideBrush { get => (Brush?)GetValue(IndentGuideBrushProperty); set => SetValue(IndentGuideBrushProperty, value); }

    public Brush? WhitespaceBrush { get => (Brush?)GetValue(WhitespaceBrushProperty); set => SetValue(WhitespaceBrushProperty, value); }

    public Brush? MatchingBracketBrush { get => (Brush?)GetValue(MatchingBracketBrushProperty); set => SetValue(MatchingBracketBrushProperty, value); }

    public Brush? FindMatchBrush { get => (Brush?)GetValue(FindMatchBrushProperty); set => SetValue(FindMatchBrushProperty, value); }

    public Brush? CurrentFindMatchBrush { get => (Brush?)GetValue(CurrentFindMatchBrushProperty); set => SetValue(CurrentFindMatchBrushProperty, value); }

    public Brush? RulerBrush { get => (Brush?)GetValue(RulerBrushProperty); set => SetValue(RulerBrushProperty, value); }

    public Brush? CaretBrush { get => (Brush?)GetValue(CaretBrushProperty); set => SetValue(CaretBrushProperty, value); }

    public Brush? ErrorBrush { get => (Brush?)GetValue(ErrorBrushProperty); set => SetValue(ErrorBrushProperty, value); }

    public Brush? WarningBrush { get => (Brush?)GetValue(WarningBrushProperty); set => SetValue(WarningBrushProperty, value); }

    public Brush? InfoBrush { get => (Brush?)GetValue(InfoBrushProperty); set => SetValue(InfoBrushProperty, value); }

    public Brush? HintBrush { get => (Brush?)GetValue(HintBrushProperty); set => SetValue(HintBrushProperty, value); }

    public Brush? ExecutionLineBrush { get => (Brush?)GetValue(ExecutionLineBrushProperty); set => SetValue(ExecutionLineBrushProperty, value); }

    public Brush? BreakpointBrush { get => (Brush?)GetValue(BreakpointBrushProperty); set => SetValue(BreakpointBrushProperty, value); }

    public Brush? BookmarkBrush { get => (Brush?)GetValue(BookmarkBrushProperty); set => SetValue(BookmarkBrushProperty, value); }

    public Brush? ChangeUnsavedBrush { get => (Brush?)GetValue(ChangeUnsavedBrushProperty); set => SetValue(ChangeUnsavedBrushProperty, value); }

    public Brush? ChangeSavedBrush { get => (Brush?)GetValue(ChangeSavedBrushProperty); set => SetValue(ChangeSavedBrushProperty, value); }

    public Brush? MinimapSliderBrush { get => (Brush?)GetValue(MinimapSliderBrushProperty); set => SetValue(MinimapSliderBrushProperty, value); }

    /// <summary>The text of the editor, with its undo history.</summary>
    public TextDocument Document { get; }

    /// <summary>The problems that are shown (squiggles, icons, tooltips). Add and remove items; they move with the text.</summary>
    public ObservableCollection<EditorDiagnostic> Diagnostics { get; }

    /// <summary>The icons of the gutter: breakpoints, bookmarks, the execution point and your own.</summary>
    public ObservableCollection<GutterMarker> GutterMarkers { get; }

    /// <summary>The regions that can be folded, as of the last analysis.</summary>
    public IReadOnlyList<FoldingRegion> Foldings => _foldings;

    /// <summary>Gives the suggestions of the completion list; set it to null to turn completion off.</summary>
    public ICompletionProvider? CompletionProvider { get; set; }

    public bool CanUndo => Document.CanUndo;

    public bool CanRedo => Document.CanRedo;

    public int CaretOffset
    {
        get => _caret;
        set => SetSelection(value, value);
    }

    public int SelectionStart => Math.Min(_anchor, _caret);

    public string SelectedText => Document.GetText(SelectionStart, Math.Abs(_caret - _anchor));

    public TextSelection Selection => new(_anchor, _caret);

    /// <summary>Raised when the text changes (also by undo and redo).</summary>
    public event EventHandler? TextChanged;

    /// <summary>Raised when the caret or the selection moves.</summary>
    public event EventHandler? CaretPositionChanged;

    /// <summary>Raised when the gutter is clicked. Set <see cref="GutterClickedEventArgs.Handled"/> to stop the default action.</summary>
    public event EventHandler<GutterClickedEventArgs>? GutterClicked;

    /// <summary>Raised when a breakpoint was added or removed.</summary>
    public event EventHandler? BreakpointsChanged;

    // ---------------------------------------------------------------------------------------------------------------- internals the views use

    internal EditorLayout Layout => _layout;

    internal IReadOnlyList<CodeToken> Tokens => _tokens;

    internal Typeface Typeface => _typeface;

    internal double CharWidth { get; private set; } = 8;

    internal double LineHeight { get; private set; } = 20;

    internal double VerticalOffset => _verticalOffset;

    internal double HorizontalOffset => _horizontalOffset;

    internal double ViewportWidth => _viewportWidth;

    internal double ViewportHeight => _viewportHeight;

    internal (int Open, int Close)? BracketPair => _bracketPair;

    internal bool IsEditorFocused => _view?.IsKeyboardFocused == true || (_view?.IsKeyboardFocusWithin ?? false);

    internal IReadOnlyList<FoldingRegion> FoldingList => _foldings;

    internal LineMap<LineChangeState> ChangeStates => _changes;

    internal double PixelsPerDip => VisualTreeHelper.GetDpi(this).PixelsPerDip;

    internal CodeColors ActualColors => Colors ?? CodeColors.For(ThemeManager.ActualTheme);

    internal Brush TextBrush => Foreground;

    internal Brush? BrushFor(DiagnosticSeverity severity) => severity switch
    {
        DiagnosticSeverity.Error => ErrorBrush,
        DiagnosticSeverity.Warning => WarningBrush,
        DiagnosticSeverity.Info => InfoBrush,
        _ => HintBrush,
    };

    internal void InvalidateAll()
    {
        _view?.InvalidateVisual();
        _gutter?.InvalidateVisual();
        _minimap?.InvalidateVisual();
        _errorStrip?.InvalidateVisual();
    }

    private void OnThemeChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(InvalidateAll);

    // ---------------------------------------------------------------------------------------------------------------- template

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (_vScroll != null) _vScroll.ValueChanged -= OnVScroll;
        if (_hScroll != null) _hScroll.ValueChanged -= OnHScroll;

        _vScroll = GetTemplateChild("PART_VScroll") as ScrollBar;
        _hScroll = GetTemplateChild("PART_HScroll") as ScrollBar;
        if (_vScroll != null) _vScroll.ValueChanged += OnVScroll;
        if (_hScroll != null) _hScroll.ValueChanged += OnHScroll;

        _gutter = new EditorGutter(this);
        _view = new EditorTextView(this);
        _minimap = new EditorMinimap(this);
        _errorStrip = new EditorErrorStrip(this);
        if (GetTemplateChild("PART_Gutter") is Border gutterHost) gutterHost.Child = _gutter;
        if (GetTemplateChild("PART_View") is Border viewHost) viewHost.Child = _view;
        if (GetTemplateChild("PART_Minimap") is Border minimapHost) minimapHost.Child = _minimap;
        if (GetTemplateChild("PART_ErrorStrip") is Border stripHost) stripHost.Child = _errorStrip;
        _view.SizeChanged += (_, e) => OnViewResized(e.NewSize);

        ApplyTemplateParts();
        UpdateMetrics();
        StartAnalysis(true);
        RelayoutAndRedraw();
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == FontFamilyProperty || e.Property == FontSizeProperty || e.Property == FontWeightProperty || e.Property == FontStyleProperty || e.Property == FontStretchProperty)
        {
            UpdateMetrics();
            RelayoutAndRedraw();
        }
        else if (e.Property == ForegroundProperty || e.Property == BackgroundProperty)
        {
            InvalidateAll();
        }
    }

    private void UpdateMetrics()
    {
        _typeface = new Typeface(FontFamily, FontStyle, FontWeight, FontStretch);
        var probe = new FormattedText(new string('M', 64), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _typeface, FontSize, Brushes.Black, PixelsPerDip);
        CharWidth = Math.Max(1, probe.WidthIncludingTrailingWhitespace / 64);
        LineHeight = Math.Round(Math.Max(probe.Height + 3, FontSize * 1.5));
    }

    private void OnViewResized(Size size)
    {
        _viewportWidth = size.Width;
        _viewportHeight = size.Height;
        ConfigureLayout();
        UpdateScrollBars();
        InvalidateAll();
    }

    private void RelayoutAndRedraw()
    {
        _gutter?.InvalidateMeasure();
        _minimap?.InvalidateMeasure();
        _errorStrip?.InvalidateMeasure();
        if (_minimap != null) _minimap.Visibility = ShowMinimap ? Visibility.Visible : Visibility.Collapsed;
        ConfigureLayout();
        UpdateScrollBars();
        InvalidateAll();
    }

    private void ConfigureLayout()
    {
        var columns = (int)Math.Max(4, Math.Floor((_viewportWidth - TextPadding * 2) / CharWidth));
        var before = _layout.TotalRows;
        _layout.Configure(WordWrap, columns, TabSize);
        if (_layout.TotalRows != before) UpdateScrollBars();
    }

    // ---------------------------------------------------------------------------------------------------------------- scrolling

    internal double ExtentHeight
    {
        get
        {
            var extent = _layout.TotalRows * LineHeight;
            if (ScrollBeyondLastLine) extent += Math.Max(0, _viewportHeight - LineHeight * 2);
            return extent;
        }
    }

    internal double ExtentWidth
    {
        get
        {
            if (WordWrap) return 0;
            if (_maxLineLengthVersion != Document.Version)
            {
                var max = 0;
                for (var line = 1; line <= Document.LineCount; line++) max = Math.Max(max, Document.GetLineLength(line));
                _maxLineLength = max;
                _maxLineLengthVersion = Document.Version;
            }
            return TextPadding * 2 + (_maxLineLength + 2) * CharWidth;
        }
    }

    internal void UpdateScrollBars()
    {
        if (_vScroll == null || _hScroll == null) return;
        _syncingScroll = true;
        try
        {
            var maxV = Math.Max(0, ExtentHeight - _viewportHeight);
            _verticalOffset = Math.Clamp(_verticalOffset, 0, maxV);
            _vScroll.Maximum = maxV;
            _vScroll.ViewportSize = _viewportHeight;
            _vScroll.SmallChange = LineHeight;
            _vScroll.LargeChange = Math.Max(LineHeight, _viewportHeight - LineHeight);
            _vScroll.Value = _verticalOffset;
            _vScroll.Visibility = maxV > 0 ? Visibility.Visible : Visibility.Collapsed;

            var maxH = Math.Max(0, ExtentWidth - _viewportWidth);
            _horizontalOffset = Math.Clamp(_horizontalOffset, 0, maxH);
            _hScroll.Maximum = maxH;
            _hScroll.ViewportSize = _viewportWidth;
            _hScroll.SmallChange = CharWidth * 4;
            _hScroll.LargeChange = Math.Max(CharWidth, _viewportWidth - CharWidth * 4);
            _hScroll.Value = _horizontalOffset;
            _hScroll.Visibility = maxH > 0 && !WordWrap ? Visibility.Visible : Visibility.Collapsed;
        }
        finally
        {
            _syncingScroll = false;
        }
    }

    private void OnVScroll(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncingScroll) return;
        _verticalOffset = e.NewValue;
        InvalidateAll();
    }

    private void OnHScroll(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncingScroll) return;
        _horizontalOffset = e.NewValue;
        InvalidateAll();
    }

    internal void ScrollTo(double vertical, double horizontal)
    {
        _verticalOffset = vertical;
        _horizontalOffset = horizontal;
        UpdateScrollBars();
        InvalidateAll();
    }

    /// <summary>Scrolls by a number of rows (negative is up).</summary>
    public void ScrollByRows(double rows) => ScrollTo(_verticalOffset + rows * LineHeight, _horizontalOffset);

    /// <summary>Scrolls so the line is visible; <paramref name="center"/> puts it in the middle.</summary>
    public void ScrollToLine(int line, bool center = false)
    {
        line = Math.Clamp(line, 1, Document.LineCount);
        RevealLine(line);
        var top = _layout.FirstRow(line) * LineHeight;
        if (center) ScrollTo(top - (_viewportHeight - LineHeight) / 2, _horizontalOffset);
        else if (top < _verticalOffset) ScrollTo(top, _horizontalOffset);
        else if (top + LineHeight > _verticalOffset + _viewportHeight) ScrollTo(top + LineHeight - _viewportHeight, _horizontalOffset);
    }

    /// <summary>Scrolls the caret into view.</summary>
    public void ScrollToCaret()
    {
        if (_viewportHeight <= 0) return;
        var (x, y) = ContentPoint(_caret);
        var vertical = _verticalOffset;
        var horizontal = _horizontalOffset;
        if (y < vertical) vertical = y;
        else if (y + LineHeight > vertical + _viewportHeight) vertical = y + LineHeight - _viewportHeight;
        if (!WordWrap)
        {
            var margin = CharWidth * 3;
            if (x - margin < horizontal) horizontal = Math.Max(0, x - margin - TextPadding);
            else if (x + CharWidth + margin > horizontal + _viewportWidth) horizontal = x + CharWidth + margin - _viewportWidth;
        }
        if (vertical != _verticalOffset || horizontal != _horizontalOffset) ScrollTo(vertical, horizontal);
    }

    // ---------------------------------------------------------------------------------------------------------------- positions

    /// <summary>The position of an offset in the scrolled content: x from the left edge of the text area, y from the top of the first row.</summary>
    internal (double X, double Y) ContentPoint(int offset)
    {
        offset = Math.Clamp(offset, 0, Document.Length);
        var line = Document.GetLineOfOffset(offset);
        var text = Document.GetLineText(line);
        var index = offset - Document.GetLineStart(line);
        var starts = _layout.RowStarts(line, text, out var continuationIndent);
        var sub = RowIndexOf(starts, index);
        var rowStart = starts[sub];
        var column = EditorText.VisualColumn(text.Substring(rowStart, Math.Min(text.Length, index) - rowStart), index - rowStart, TabSize);
        if (sub > 0) column += continuationIndent;
        return (TextPadding + column * CharWidth, (_layout.FirstRow(line) + sub) * LineHeight);
    }

    private static int RowIndexOf(int[] starts, int index)
    {
        var row = 0;
        for (var i = 1; i < starts.Length; i++)
        {
            if (starts[i] <= index) row = i;
            else break;
        }
        return row;
    }

    /// <summary>The offset at a point of the scrolled content (as <see cref="ContentPoint"/> gives them).</summary>
    internal int OffsetFromContentPoint(double x, double y)
    {
        var row = (int)Math.Floor(Math.Max(0, y) / LineHeight);
        var line = _layout.LineAtRow(row, out var sub);
        return OffsetFromRowColumn(line, sub, (x - TextPadding) / CharWidth);
    }

    /// <summary>The offset in a row of a line at a visual column (fractional columns round to the nearest edge).</summary>
    internal int OffsetFromRowColumn(int line, int sub, double visualColumn)
    {
        var text = Document.GetLineText(line);
        var starts = _layout.RowStarts(line, text, out var continuationIndent);
        sub = Math.Clamp(sub, 0, starts.Length - 1);
        var rowStart = starts[sub];
        var rowEnd = sub + 1 < starts.Length ? starts[sub + 1] : text.Length;
        var rowText = text.Substring(rowStart, rowEnd - rowStart);
        var column = visualColumn - (sub > 0 ? continuationIndent : 0);
        var index = EditorText.IndexAtColumn(rowText, (int)Math.Round(column), TabSize);
        if (sub + 1 < starts.Length && index >= rowText.Length && rowText.Length > 0) index = rowText.Length - 1;
        return Document.GetLineStart(line) + rowStart + Math.Max(0, index);
    }

    /// <summary>The row of the line and its visual column at an offset.</summary>
    internal (int Row, int Sub, int Column) RowOf(int offset)
    {
        var line = Document.GetLineOfOffset(offset);
        var text = Document.GetLineText(line);
        var index = offset - Document.GetLineStart(line);
        var starts = _layout.RowStarts(line, text, out var continuationIndent);
        var sub = RowIndexOf(starts, index);
        var rowStart = starts[sub];
        var column = EditorText.VisualColumn(text.Substring(rowStart), index - rowStart, TabSize) + (sub > 0 ? continuationIndent : 0);
        return (_layout.FirstRow(line) + sub, sub, column);
    }

    // ---------------------------------------------------------------------------------------------------------------- selection

    /// <summary>Selects from <paramref name="anchor"/> to <paramref name="caret"/> (the caret ends up at <paramref name="caret"/>).</summary>
    public void Select(int anchor, int caret) => SetSelection(anchor, caret);

    /// <summary>Selects a range given by its start and length.</summary>
    public void SelectRange(int start, int length) => SetSelection(start, start + length);

    public void SelectAll() => SetSelection(0, Document.Length);

    internal void SetSelection(int anchor, int caret, bool resetColumn = true, bool reveal = true, bool userMove = true)
    {
        var length = Document.Length;
        anchor = Math.Clamp(anchor, 0, length);
        caret = Math.Clamp(caret, 0, length);
        var changed = anchor != _anchor || caret != _caret;
        _anchor = anchor;
        _caret = caret;
        if (userMove && changed) Document.BreakCoalescing();
        if (resetColumn) _desiredColumn = -1;
        RevealLine(Document.GetLineOfOffset(caret));
        UpdateSelectionState();
        if (reveal) ScrollToCaret();
        if (changed) OnCaretMoved();
    }

    private void UpdateSelectionState()
    {
        var (line, column) = Document.GetLocation(_caret);
        SetValue(CaretLinePropertyKey, line);
        SetValue(CaretColumnPropertyKey, column);
        SetValue(SelectionLengthPropertyKey, Math.Abs(_caret - _anchor));
        UpdateBracketMatch();
        _view?.RestartCaretBlink();
        InvalidateAll();
    }

    private void OnCaretMoved()
    {
        CaretPositionChanged?.Invoke(this, EventArgs.Empty);
        OnCaretMovedForCompletion();
    }

    // ---------------------------------------------------------------------------------------------------------------- document events

    private void OnTextPropertyChanged(string value)
    {
        if (_syncingText) return;
        if (Document.Text != value) Document.Text = value;
    }

    private void OnDocumentReset(object? sender, EventArgs e)
    {
        _anchor = 0;
        _caret = 0;
        _desiredColumn = -1;
        _folded.Clear();
        _changes.Clear();
        _foldings.Clear();
        _tokens = [];
        _bracketPair = null;
        _matches.Clear();
        _currentMatch = -1;
        Diagnostics.Clear();
        GutterMarkers.Clear();
        _layout.Reset();
        CloseCompletion();
        if (Syntax.Equals("auto", StringComparison.OrdinalIgnoreCase)) ResolveLanguage();
        _verticalOffset = 0;
        _horizontalOffset = 0;
        UpdateDocumentState();
        StartAnalysis(true);
        UpdateScrollBars();
        UpdateSelectionState();
        ScheduleFind();
        TextChanged?.Invoke(this, EventArgs.Empty);
        PublishText();
    }

    private void OnDocumentChanged(object? sender, DocumentChangedEventArgs e)
    {
        _anchor = e.Adjust(_anchor);
        _caret = e.Adjust(_caret);
        var linesChanged = e.RemovedLineBreaks != 0 || e.AddedLineBreaks != 0;

        _changes.Adjust(e);
        var lastChanged = e.IsInsertionAtLineStart ? e.StartLine + e.AddedLineBreaks - 1 : e.StartLine + e.AddedLineBreaks;
        for (var line = e.StartLine; line <= lastChanged; line++) _changes.Set(line, LineChangeState.Unsaved);
        _folded.Adjust(e);
        AdjustFoldings(e);
        AdjustMarkers(e);
        AdjustDiagnostics(e);
        ShiftTokens(e);
        _layout.OnDocumentChanged(e);
        if (linesChanged || _layout.WordWrap) _layout.ApplyFolds(_foldings);
        _matches.Clear();
        _currentMatch = -1;

        UpdateDocumentState();
        UpdateScrollBars();
        UpdateSelectionState();
        _analysisTimer.Stop();
        _analysisTimer.Start();
        ScheduleFind();
        TextChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnUndoRedoApplied(TextSelection? selection)
    {
        if (selection is { } s) SetSelection(s.Anchor, s.Caret, true, true, false);
        else ScrollToCaret();
    }

    private void UpdateDocumentState()
    {
        SetValue(LineCountPropertyKey, Document.LineCount);
        SetValue(IsModifiedPropertyKey, Document.IsModified);
        SetValue(LineEndingNamePropertyKey, Document.LineEnding == "\n" ? "LF" : "CRLF");
    }

    private void PublishText()
    {
        if (!BindingOperations.IsDataBound(this, TextProperty)) return;
        _syncingText = true;
        try
        {
            SetCurrentValue(TextProperty, Document.Text);
        }
        finally
        {
            _syncingText = false;
        }
    }

    private void ShiftTokens(DocumentChangedEventArgs e)
    {
        var tokens = _tokens;
        if (tokens.Count == 0) return;
        var first = 0;
        var high = tokens.Count;
        while (first < high)
        {
            var mid = (first + high) >> 1;
            if (tokens[mid].Start + tokens[mid].Length < e.Offset) first = mid + 1;
            else high = mid;
        }
        var write = first;
        for (var read = first; read < tokens.Count; read++)
        {
            var token = tokens[read];
            var start = e.Adjust(token.Start, true);
            var end = e.Adjust(token.Start + token.Length, true);
            if (end > start) tokens[write++] = new CodeToken(start, end - start, token.Kind);
        }
        if (write < tokens.Count) tokens.RemoveRange(write, tokens.Count - write);
    }

    private void AdjustFoldings(DocumentChangedEventArgs e)
    {
        if (e.RemovedLineBreaks == 0 && e.AddedLineBreaks == 0) return;
        for (var i = _foldings.Count - 1; i >= 0; i--)
        {
            var region = _foldings[i];
            var start = LineTracking.Adjust(region.StartLine, e);
            var end = LineTracking.Adjust(region.EndLine, e);
            if (start < 1 || end < 1 || end <= start)
            {
                _foldings.RemoveAt(i);
                continue;
            }
            region.StartLine = start;
            region.EndLine = end;
        }
    }

    private void AdjustMarkers(DocumentChangedEventArgs e)
    {
        if (e.RemovedLineBreaks == 0 && e.AddedLineBreaks == 0) return;
        for (var i = GutterMarkers.Count - 1; i >= 0; i--)
        {
            var marker = GutterMarkers[i];
            var line = LineTracking.Adjust(marker.Line, e);
            if (line < 1) GutterMarkers.RemoveAt(i);
            else marker.Line = line;
        }
    }

    private void AdjustDiagnostics(DocumentChangedEventArgs e)
    {
        if (Diagnostics.Count == 0) return;
        for (var i = Diagnostics.Count - 1; i >= 0; i--)
        {
            var diagnostic = Diagnostics[i];
            var start = e.Adjust(diagnostic.Offset, true);
            var end = e.Adjust(diagnostic.Offset + diagnostic.Length, false);
            if (end <= start && diagnostic.Length > 0)
            {
                Diagnostics.RemoveAt(i);
                continue;
            }
            diagnostic.Offset = start;
            diagnostic.Length = Math.Max(0, end - start);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------- language and analysis

    private void OnSyntaxChanged()
    {
        ResolveLanguage();
        _tokens = [];
        _foldings.Clear();
        _layout.ApplyFolds(_foldings);
        StartAnalysis(true);
        UpdateScrollBars();
        InvalidateAll();
    }

    private void ResolveLanguage()
    {
        var name = Syntax?.Trim();
        CodeLanguage language;
        if (string.IsNullOrEmpty(name) || name.Equals("plain", StringComparison.OrdinalIgnoreCase)) language = CodeLanguages.Plain;
        else if (name.Equals("auto", StringComparison.OrdinalIgnoreCase)) language = Document.Length == 0 ? CodeLanguages.Plain : CodeDetector.Detect(Document.Length <= 200_000 ? Document.Text : Document.GetText(0, 200_000)).Language ?? CodeLanguages.Plain;
        else language = CodeLanguages.Find(name) ?? CodeLanguages.Plain;
        SetValue(ResolvedLanguagePropertyKey, language);
    }

    /// <summary>Detects the language from the text and uses it.</summary>
    public CodeLanguage DetectLanguage()
    {
        Syntax = "auto";
        var language = ResolvedLanguage;
        Syntax = language.Name;
        return language;
    }

    private void StartAnalysis(bool immediate)
    {
        PublishText();
        var language = ResolvedLanguage;
        var version = Document.Version;
        _analysisVersion = version;
        if (Document.Length > MaxHighlightLength || ReferenceEquals(language, CodeLanguages.Plain) && Document.Length == 0)
        {
            ApplyAnalysis(SyntaxResult.Empty);
            return;
        }
        var text = Document.Text;
        if (immediate && text.Length <= 60_000)
        {
            ApplyAnalysis(EditorSyntax.Analyze(text, language));
            return;
        }
        Task.Run(() => EditorSyntax.Analyze(text, language)).ContinueWith(task =>
        {
            if (task.IsFaulted) return;
            Dispatcher.BeginInvoke(() =>
            {
                if (Document.Version == version && ReferenceEquals(language, ResolvedLanguage)) ApplyAnalysis(task.Result);
            });
        }, TaskScheduler.Default);
    }

    private void ApplyAnalysis(SyntaxResult result)
    {
        _tokens = result.Tokens as List<CodeToken> ?? result.Tokens.ToList();
        BuildFoldings(result.Folds);
        UpdateBracketMatch();
        InvalidateAll();
    }

    private void BuildFoldings(List<(int Start, int End)> folds)
    {
        _foldings.Clear();
        var open = new List<FoldingRegion>();
        var starts = new HashSet<int>();
        foreach (var (start, end) in folds)
        {
            if (start < 1 || end > Document.LineCount || end <= start) continue;
            while (open.Count > 0 && open[^1].EndLine < start) open.RemoveAt(open.Count - 1);
            var region = new FoldingRegion(start, end) { Level = open.Count, IsFolded = _folded.Contains(start) };
            _foldings.Add(region);
            starts.Add(start);
            open.Add(region);
        }
        foreach (var line in _folded.Items.Select(p => p.Key).ToList())
        {
            if (!starts.Contains(line)) _folded.Remove(line);
        }
        _layout.ApplyFolds(_foldings);
        UpdateScrollBars();
    }

    // ---------------------------------------------------------------------------------------------------------------- folding

    internal FoldingRegion? RegionStartingAt(int line)
    {
        var low = 0;
        var high = _foldings.Count - 1;
        while (low <= high)
        {
            var mid = (low + high) >> 1;
            var start = _foldings[mid].StartLine;
            if (start == line) return _foldings[mid];
            if (start < line) low = mid + 1;
            else high = mid - 1;
        }
        return null;
    }

    /// <summary>Folds the region that starts at the line.</summary>
    public bool Fold(int line) => SetFolded(line, true);

    /// <summary>Unfolds the region that starts at the line.</summary>
    public bool Unfold(int line) => SetFolded(line, false);

    public bool ToggleFold(int line)
    {
        var region = RegionStartingAt(line);
        return region != null && SetFolded(line, !region.IsFolded);
    }

    private bool SetFolded(int line, bool folded)
    {
        var region = RegionStartingAt(line);
        if (region == null || region.IsFolded == folded) return false;
        region.IsFolded = folded;
        if (folded) _folded.Set(line, true);
        else _folded.Remove(line);
        AfterFoldChange();
        return true;
    }

    /// <summary>Folds the innermost region around the caret, or unfolds the folded one the caret is in.</summary>
    public void ToggleFoldAtCaret()
    {
        var line = CaretLine;
        var region = _foldings.Where(r => r.StartLine <= line && line <= r.EndLine).OrderByDescending(r => r.StartLine).FirstOrDefault();
        if (region != null) ToggleFold(region.StartLine);
    }

    /// <summary>Folds every region (or only the ones of one level and deeper).</summary>
    public void FoldAll(int fromLevel = 0)
    {
        foreach (var region in _foldings.Where(r => r.Level >= fromLevel))
        {
            region.IsFolded = true;
            _folded.Set(region.StartLine, true);
        }
        AfterFoldChange();
    }

    public void UnfoldAll()
    {
        foreach (var region in _foldings)
        {
            region.IsFolded = false;
            _folded.Remove(region.StartLine);
        }
        AfterFoldChange();
    }

    private void AfterFoldChange()
    {
        _layout.ApplyFolds(_foldings);
        var line = Document.GetLineOfOffset(_caret);
        if (_layout.IsHidden(line))
        {
            var visible = _layout.VisibleLineAtOrBefore(line);
            var end = Document.GetLineEnd(visible);
            _anchor = _caret = end;
            UpdateSelectionState();
        }
        UpdateScrollBars();
        InvalidateAll();
    }

    /// <summary>Unfolds everything that hides the line. Returns true when something was unfolded.</summary>
    internal bool RevealLine(int line)
    {
        var changed = false;
        foreach (var region in _foldings)
        {
            if (region.IsFolded && region.StartLine < line && line <= region.EndLine)
            {
                region.IsFolded = false;
                _folded.Remove(region.StartLine);
                changed = true;
            }
        }
        if (changed)
        {
            _layout.ApplyFolds(_foldings);
            UpdateScrollBars();
            InvalidateAll();
        }
        return changed;
    }

    internal bool IsLineFolded(int line) => _layout.IsHidden(line);

    // ---------------------------------------------------------------------------------------------------------------- change markers

    /// <summary>Tells the editor the text was saved: the changed lines turn from "unsaved" to "saved" and <see cref="IsModified"/> is false.</summary>
    public void MarkSaved()
    {
        Document.SetSavePoint();
        foreach (var line in _changes.Items.Where(p => p.Value == LineChangeState.Unsaved).Select(p => p.Key).ToList()) _changes.Set(line, LineChangeState.Saved);
        UpdateDocumentState();
        InvalidateAll();
    }

    /// <summary>Forgets the change markers of the gutter.</summary>
    public void ClearChangeMarkers()
    {
        _changes.Clear();
        InvalidateAll();
    }

    // ---------------------------------------------------------------------------------------------------------------- gutter markers

    private void OnMarkersChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        InvalidateAll();
        var touched = (e.NewItems?.Cast<GutterMarker>() ?? []).Concat(e.OldItems?.Cast<GutterMarker>() ?? []);
        if (touched.Any(m => m.Kind == GutterMarkerKind.Breakpoint)) BreakpointsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The lines with a breakpoint.</summary>
    public IEnumerable<int> Breakpoints => GutterMarkers.Where(m => m.Kind == GutterMarkerKind.Breakpoint).Select(m => m.Line).OrderBy(l => l);

    /// <summary>Adds a breakpoint at the line, or removes the one that is there. Returns true when it was added.</summary>
    public bool ToggleBreakpoint(int line)
    {
        line = Math.Clamp(line, 1, Document.LineCount);
        var existing = GutterMarkers.Where(m => m.Kind == GutterMarkerKind.Breakpoint && m.Line == line).ToList();
        if (existing.Count > 0)
        {
            foreach (var marker in existing) GutterMarkers.Remove(marker);
            return false;
        }
        GutterMarkers.Add(new GutterMarker(GutterMarkerKind.Breakpoint, line) { ToolTip = "Breakpoint" });
        return true;
    }

    /// <summary>Adds a bookmark at the line, or removes the one that is there. Returns true when it was added.</summary>
    public bool ToggleBookmark(int line)
    {
        line = Math.Clamp(line, 1, Document.LineCount);
        var existing = GutterMarkers.Where(m => m.Kind == GutterMarkerKind.Bookmark && m.Line == line).ToList();
        if (existing.Count > 0)
        {
            foreach (var marker in existing) GutterMarkers.Remove(marker);
            return false;
        }
        GutterMarkers.Add(new GutterMarker(GutterMarkerKind.Bookmark, line) { ToolTip = "Bookmark" });
        return true;
    }

    /// <summary>Goes to the next (or previous) bookmark, wrapping around.</summary>
    public bool GoToBookmark(bool forward)
    {
        var lines = GutterMarkers.Where(m => m.Kind == GutterMarkerKind.Bookmark).Select(m => m.Line).Distinct().OrderBy(l => l).ToList();
        if (lines.Count == 0) return false;
        var current = CaretLine;
        var target = forward ? lines.FirstOrDefault(l => l > current) : lines.LastOrDefault(l => l < current);
        if (target == 0) target = forward ? lines[0] : lines[^1];
        GoToLine(target);
        return true;
    }

    /// <summary>Shows the debugger arrow and a highlighted line at <paramref name="line"/>; null removes it.</summary>
    public void SetExecutionLine(int? line)
    {
        foreach (var marker in GutterMarkers.Where(m => m.Kind == GutterMarkerKind.ExecutionPoint).ToList()) GutterMarkers.Remove(marker);
        if (line is not { } value) return;
        GutterMarkers.Add(new GutterMarker(GutterMarkerKind.ExecutionPoint, Math.Clamp(value, 1, Document.LineCount)) { ToolTip = "Execution stopped here" });
        ScrollToLine(value);
    }

    internal int? ExecutionLine => GutterMarkers.FirstOrDefault(m => m.Kind == GutterMarkerKind.ExecutionPoint)?.Line;

    internal void RaiseGutterClicked(int line, GutterArea area, bool right)
    {
        var args = new GutterClickedEventArgs(line, area, right);
        GutterClicked?.Invoke(this, args);
        if (args.Handled || right) return;
        switch (area)
        {
            case GutterArea.Icons:
                ToggleBreakpoint(line);
                break;
            case GutterArea.Folding:
                ToggleFold(line);
                break;
        }
    }

    // ---------------------------------------------------------------------------------------------------------------- diagnostics helpers

    /// <summary>Adds a problem at a line and column (from 1).</summary>
    public EditorDiagnostic AddDiagnostic(int line, int column, int length, DiagnosticSeverity severity, string message)
    {
        var diagnostic = new EditorDiagnostic(Document.GetOffset(line, column), length, severity, message);
        Diagnostics.Add(diagnostic);
        return diagnostic;
    }

    /// <summary>The problems at an offset (a range that touches it).</summary>
    public IEnumerable<EditorDiagnostic> GetDiagnosticsAt(int offset) =>
        Diagnostics.Where(d => offset >= d.Offset && offset < d.Offset + Math.Max(1, d.Length)).OrderBy(d => d.Severity);

    // ---------------------------------------------------------------------------------------------------------------- files

    /// <summary>Loads a file and picks the language from its extension (when <see cref="Syntax"/> is not fixed to one).</summary>
    public void LoadFile(string path, bool detectLanguage = true)
    {
        var text = File.ReadAllText(path);
        if (detectLanguage && CodeLanguages.FromFileName(path) is { } language) Syntax = language.Name;
        Document.Text = text;
        Document.ClearUndo();
        MarkSaved();
        ClearChangeMarkers();
    }

    /// <summary>Saves the text to a file with its line endings and calls <see cref="MarkSaved"/>.</summary>
    public void SaveFile(string path)
    {
        var text = Document.Text;
        if (Document.LineEnding != "\n") text = text.Replace("\n", Document.LineEnding);
        File.WriteAllText(path, text, new UTF8Encoding(false));
        MarkSaved();
    }

    /// <summary>Moves the keyboard focus into the text.</summary>
    public bool FocusEditor()
    {
        ApplyTemplate();
        return _view?.Focus() == true;
    }

    /// <summary>Moves the caret to a line (and column) and scrolls it into view; <paramref name="center"/> puts it in the middle.</summary>
    public void GoToLine(int line, int column = 1, bool center = false)
    {
        line = Math.Clamp(line, 1, Document.LineCount);
        SetSelection(Document.GetOffset(line, column), Document.GetOffset(line, column));
        if (center) ScrollToLine(line, true);
    }
}
