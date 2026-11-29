using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Tessel.NET.Controls;

/// <summary>
/// A text block that finds the code in a text and shows it as highlighted code blocks between the paragraphs: fenced blocks (three backticks
/// with an optional language), and, with <see cref="DetectCode"/>, paragraphs that look like code and blocks indented by four spaces. The
/// language of every block is detected. <c>`inline code`</c> in the prose is shown in a monospaced font. Use it for chat messages, answers,
/// documentation and logs.
/// <code>&lt;tessel:SmartTextBlock Text="{Binding Message}" /&gt;</code>
/// </summary>
[TemplatePart(Name = "PART_Panel", Type = typeof(StackPanel))]
public class SmartTextBlock : Control
{
    private StackPanel? _panel;

    static SmartTextBlock()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(SmartTextBlock), new FrameworkPropertyMetadata(typeof(SmartTextBlock)));
        FocusableProperty.OverrideMetadata(typeof(SmartTextBlock), new FrameworkPropertyMetadata(false));
    }

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(SmartTextBlock), new PropertyMetadata(string.Empty, (d, _) => ((SmartTextBlock)d).Rebuild()));

    public static readonly DependencyProperty DetectCodeProperty = DependencyProperty.Register(
        nameof(DetectCode), typeof(bool), typeof(SmartTextBlock), new PropertyMetadata(true, (d, _) => ((SmartTextBlock)d).Rebuild()));

    public static readonly DependencyProperty ShowLineNumbersProperty = DependencyProperty.Register(
        nameof(ShowLineNumbers), typeof(bool), typeof(SmartTextBlock), new PropertyMetadata(false, (d, _) => ((SmartTextBlock)d).Rebuild()));

    public static readonly DependencyProperty ShowCodeHeaderProperty = DependencyProperty.Register(
        nameof(ShowCodeHeader), typeof(bool), typeof(SmartTextBlock), new PropertyMetadata(true, (d, _) => ((SmartTextBlock)d).Rebuild()));

    public static readonly DependencyProperty CodeMaxHeightProperty = DependencyProperty.Register(
        nameof(CodeMaxHeight), typeof(double), typeof(SmartTextBlock), new PropertyMetadata(double.PositiveInfinity, (d, _) => ((SmartTextBlock)d).Rebuild()));

    public static readonly DependencyProperty ColorsProperty = DependencyProperty.Register(
        nameof(Colors), typeof(CodeColors), typeof(SmartTextBlock), new PropertyMetadata(null, (d, _) => ((SmartTextBlock)d).Rebuild()));

    public static readonly DependencyProperty ParagraphSpacingProperty = DependencyProperty.Register(
        nameof(ParagraphSpacing), typeof(double), typeof(SmartTextBlock), new PropertyMetadata(8d, (d, _) => ((SmartTextBlock)d).Rebuild()));

    /// <summary>The text with prose and code.</summary>
    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>Also finds code that is not fenced (paragraphs that look like code, and indented blocks). Fenced code is always shown as code.</summary>
    public bool DetectCode
    {
        get => (bool)GetValue(DetectCodeProperty);
        set => SetValue(DetectCodeProperty, value);
    }

    public bool ShowLineNumbers
    {
        get => (bool)GetValue(ShowLineNumbersProperty);
        set => SetValue(ShowLineNumbersProperty, value);
    }

    /// <summary>Shows the language name and the copy button above each code block.</summary>
    public bool ShowCodeHeader
    {
        get => (bool)GetValue(ShowCodeHeaderProperty);
        set => SetValue(ShowCodeHeaderProperty, value);
    }

    /// <summary>A code block taller than this scrolls.</summary>
    public double CodeMaxHeight
    {
        get => (double)GetValue(CodeMaxHeightProperty);
        set => SetValue(CodeMaxHeightProperty, value);
    }

    public CodeColors? Colors
    {
        get => (CodeColors?)GetValue(ColorsProperty);
        set => SetValue(ColorsProperty, value);
    }

    /// <summary>The space between prose and code blocks.</summary>
    public double ParagraphSpacing
    {
        get => (double)GetValue(ParagraphSpacingProperty);
        set => SetValue(ParagraphSpacingProperty, value);
    }

    /// <summary>The parts the text was split into.</summary>
    public IReadOnlyList<TextSegment> Segments { get; private set; } = [];

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _panel = GetTemplateChild("PART_Panel") as StackPanel;
        Rebuild();
    }

    private void Rebuild()
    {
        Segments = CodeDetector.Split(Text, DetectCode);
        if (_panel == null) return;

        _panel.Children.Clear();
        for (var i = 0; i < Segments.Count; i++)
        {
            var segment = Segments[i];
            FrameworkElement element;
            if (segment.Kind == TextSegmentKind.Code)
            {
                var block = new CodeBlock
                {
                    Code = segment.Text,
                    Syntax = segment.Language?.Name ?? "auto",
                    ShowLineNumbers = ShowLineNumbers,
                    ShowHeader = ShowCodeHeader,
                    Colors = Colors,
                    MaxHeight = CodeMaxHeight,
                };
                element = block;
            }
            else
            {
                element = Prose(segment.Text);
            }
            element.Margin = new Thickness(0, i == 0 ? 0 : ParagraphSpacing, 0, 0);
            _panel.Children.Add(element);
        }
    }

    private RichTextBox Prose(string text)
    {
        var paragraph = new Paragraph { Margin = new Thickness(0) };
        foreach (var inline in Inlines(text)) paragraph.Inlines.Add(inline);
        var document = new FlowDocument(paragraph) { PagePadding = new Thickness(0) };
        document.SetBinding(FlowDocument.FontFamilyProperty, new System.Windows.Data.Binding(nameof(FontFamily)) { Source = this });
        document.SetBinding(FlowDocument.FontSizeProperty, new System.Windows.Data.Binding(nameof(FontSize)) { Source = this });
        document.SetBinding(FlowDocument.ForegroundProperty, new System.Windows.Data.Binding(nameof(Foreground)) { Source = this });

        return new RichTextBox
        {
            Document = document,
            IsReadOnly = true,
            IsReadOnlyCaretVisible = false,
            Style = null,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            FocusVisualStyle = null,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
    }

    /// <summary>The runs of a prose paragraph: line breaks, and <c>`inline code`</c> in a monospaced font.</summary>
    internal IReadOnlyList<Inline> Inlines(string text)
    {
        var result = new List<Inline>();
        var lines = text.Replace("\r\n", "\n").Split('\n');
        for (var l = 0; l < lines.Length; l++)
        {
            if (l > 0) result.Add(new LineBreak());
            var line = lines[l];
            var position = 0;
            while (position < line.Length)
            {
                var open = line.IndexOf('`', position);
                var close = open < 0 ? -1 : line.IndexOf('`', open + 1);
                if (open < 0 || close < 0)
                {
                    result.Add(new Run(line[position..]));
                    break;
                }
                if (open > position) result.Add(new Run(line[position..open]));
                if (close > open + 1)
                {
                    var code = new Run(line.Substring(open + 1, close - open - 1)) { FontSize = FontSize * 0.92 };
                    code.SetResourceReference(TextElement.FontFamilyProperty, "Tessel.MonoFontFamily");
                    code.SetResourceReference(TextElement.BackgroundProperty, "Tessel.SurfaceAltBrush");
                    result.Add(code);
                }
                position = close + 1;
            }
        }
        return result;
    }
}
