using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Tessel.NET.Controls;

/// <summary>What the renderer needs to know about where a text is shown.</summary>
internal sealed class ChatRichContext
{
    public bool OnAccent { get; init; }

    public ChatUser? CurrentUser { get; init; }

    public Action<string>? LinkClicked { get; init; }

    public double FontSize { get; init; } = 14;

    public IReadOnlyCollection<string> UserNames { get; init; } = [];
}

/// <summary>The parts of a message text: paragraphs, headings, lists, quotes and code, with the inline formatting shown as text.</summary>
internal sealed class ChatRichText : StackPanel
{
    private static readonly Regex Heading = new(@"^\s{0,3}(#{1,3})\s+(.*)$", RegexOptions.Compiled);
    private static readonly Regex Bullet = new(@"^(\s*)[-*+]\s+(.*)$", RegexOptions.Compiled);
    private static readonly Regex Numbered = new(@"^(\s*)(\d+)[.)]\s+(.*)$", RegexOptions.Compiled);
    private static readonly Regex Rule = new(@"^\s*(-{3,}|\*{3,}|_{3,})\s*$", RegexOptions.Compiled);

    private static readonly Regex Inline = new(
        @"(?<code>`(?<c>[^`\n]+)`)" +
        @"|(?<bold>\*\*(?<b1>[^\n]+?)\*\*|__(?<b2>[^\n]+?)__)" +
        @"|(?<strike>~~(?<s1>[^\n]+?)~~)" +
        @"|(?<italic>(?<![\*\w])\*(?<i1>[^\s*][^*\n]*?)\*(?!\*)|(?<![\w_])_(?<i2>[^\s_][^_\n]*?)_(?![\w_]))" +
        @"|(?<link>\[(?<lt>[^\]\n]+)\]\((?<lu>https?://[^)\s]+)\))" +
        @"|(?<url>https?://[^\s<>]*[^\s<>.,;:!?)\]])" +
        @"|(?<mention>(?<![\w@])@(?<mn>[\p{L}\p{N}_.\-]*[\p{L}\p{N}_]))" +
        @"|(?<emoji>:(?<en>[a-z0-9_+\-]{2,}):)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    internal static readonly Dictionary<string, string> Emojis = new(StringComparer.OrdinalIgnoreCase)
    {
        ["smile"] = "\U0001F604", ["grin"] = "\U0001F601", ["joy"] = "\U0001F602", ["heart"] = "❤️", ["thumbsup"] = "\U0001F44D", ["+1"] = "\U0001F44D",
        ["thumbsdown"] = "\U0001F44E", ["-1"] = "\U0001F44E", ["clap"] = "\U0001F44F", ["fire"] = "\U0001F525", ["tada"] = "\U0001F389", ["eyes"] = "\U0001F440",
        ["thinking"] = "\U0001F914", ["wave"] = "\U0001F44B", ["pray"] = "\U0001F64F", ["ok_hand"] = "\U0001F44C", ["rocket"] = "\U0001F680", ["star"] = "⭐",
        ["check"] = "✅", ["x"] = "❌", ["warning"] = "⚠️", ["bug"] = "\U0001F41B", ["100"] = "\U0001F4AF", ["sob"] = "\U0001F62D",
        ["sunglasses"] = "\U0001F60E", ["wink"] = "\U0001F609", ["blush"] = "\U0001F60A", ["cry"] = "\U0001F622", ["angry"] = "\U0001F620", ["party"] = "\U0001F973",
        ["muscle"] = "\U0001F4AA", ["sparkles"] = "✨", ["coffee"] = "☕", ["bulb"] = "\U0001F4A1", ["lock"] = "\U0001F512", ["gear"] = "⚙️",
        ["zap"] = "⚡", ["pizza"] = "\U0001F355", ["beer"] = "\U0001F37A", ["sun"] = "☀️", ["moon"] = "\U0001F319", ["ghost"] = "\U0001F47B",
    };

    private readonly ChatRichContext _context;

    public ChatRichText(ChatRichContext context)
    {
        _context = context;
        Orientation = Orientation.Vertical;
    }

    private readonly List<string> _signatures = [];
    private ChatTypingDots? _dots;

    /// <summary>Shows a text. Parts that did not change are kept, so a streaming answer only touches its last part.</summary>
    public void SetText(string text, bool streaming)
    {
        if (_dots != null)
        {
            Children.Remove(_dots);
            _dots = null;
        }
        var blocks = ParseBlocks(text ?? string.Empty);
        for (var i = 0; i < blocks.Count; i++)
        {
            var block = blocks[i];
            var cursor = streaming && i == blocks.Count - 1 && block is not ChatFence;
            var signature = Signature(block) + (cursor ? "|cursor" : string.Empty);
            if (i < _signatures.Count)
            {
                if (_signatures[i] == signature) continue;
                if (block is ChatFence fence && Children[i] is CodeBlock existing && _signatures[i].StartsWith("F|", StringComparison.Ordinal))
                {
                    existing.Syntax = fence.Language.Length > 0 ? fence.Language : "auto";
                    existing.Code = fence.Code;
                    _signatures[i] = signature;
                    continue;
                }
                Children.RemoveAt(i);
                Children.Insert(i, CreateBlock(block, cursor));
                _signatures[i] = signature;
            }
            else
            {
                Children.Add(CreateBlock(block, cursor));
                _signatures.Add(signature);
            }
        }
        while (_signatures.Count > blocks.Count)
        {
            Children.RemoveAt(_signatures.Count - 1);
            _signatures.RemoveAt(_signatures.Count - 1);
        }
        if (streaming && (blocks.Count == 0 || blocks[^1] is ChatFence))
        {
            _dots = new ChatTypingDots { Margin = new Thickness(0, 4, 0, 2), HorizontalAlignment = HorizontalAlignment.Left };
            Children.Add(_dots);
        }
    }

    private static string Signature(ChatBlock block) => block switch
    {
        ChatParagraph p => "P|" + p.Text,
        ChatHeading h => "H" + h.Level + "|" + h.Text,
        ChatQuote q => "Q|" + q.Text,
        ChatFence f => "F|" + f.Language + "|" + f.Code,
        ChatList l => "L|" + l.Ordered + l.Start + "|" + string.Join("", l.Items.Select(i => i.Indent + ":" + i.Text)),
        _ => "R",
    };

    // ---------------------------------------------------------------------------------------------------------------- blocks

    internal abstract record ChatBlock;

    internal sealed record ChatParagraph(string Text) : ChatBlock;

    internal sealed record ChatHeading(int Level, string Text) : ChatBlock;

    internal sealed record ChatFence(string Language, string Code, bool Closed) : ChatBlock;

    internal sealed record ChatQuote(string Text) : ChatBlock;

    internal sealed record ChatList(bool Ordered, int Start, List<(int Indent, string Text)> Items) : ChatBlock;

    internal sealed record ChatRule : ChatBlock;

    internal static List<ChatBlock> ParseBlocks(string text)
    {
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var blocks = new List<ChatBlock>();
        var i = 0;
        while (i < lines.Length)
        {
            var line = lines[i];
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                var language = trimmed[3..].Trim();
                var code = new List<string>();
                var closed = false;
                i++;
                while (i < lines.Length)
                {
                    if (lines[i].TrimStart().StartsWith("```", StringComparison.Ordinal))
                    {
                        closed = true;
                        i++;
                        break;
                    }
                    code.Add(lines[i]);
                    i++;
                }
                blocks.Add(new ChatFence(language, string.Join("\n", code), closed));
                continue;
            }
            if (string.IsNullOrWhiteSpace(line))
            {
                i++;
                continue;
            }
            if (Rule.IsMatch(line))
            {
                blocks.Add(new ChatRule());
                i++;
                continue;
            }
            var heading = Heading.Match(line);
            if (heading.Success)
            {
                blocks.Add(new ChatHeading(heading.Groups[1].Length, heading.Groups[2].Value));
                i++;
                continue;
            }
            if (trimmed.StartsWith(">", StringComparison.Ordinal))
            {
                var quote = new List<string>();
                while (i < lines.Length && lines[i].TrimStart().StartsWith(">", StringComparison.Ordinal))
                {
                    var q = lines[i].TrimStart()[1..];
                    quote.Add(q.StartsWith(' ') ? q[1..] : q);
                    i++;
                }
                blocks.Add(new ChatQuote(string.Join("\n", quote)));
                continue;
            }
            if (Bullet.IsMatch(line) || Numbered.IsMatch(line))
            {
                var ordered = Numbered.IsMatch(line) && !Bullet.IsMatch(line);
                var start = ordered ? int.Parse(Numbered.Match(line).Groups[2].Value) : 1;
                var items = new List<(int, string)>();
                while (i < lines.Length)
                {
                    var b = Bullet.Match(lines[i]);
                    var n = Numbered.Match(lines[i]);
                    if (ordered ? n.Success : b.Success)
                    {
                        var m = ordered ? n : b;
                        items.Add((m.Groups[1].Length / 2, m.Groups[ordered ? 3 : 2].Value));
                        i++;
                    }
                    else if (items.Count > 0 && lines[i].StartsWith("  ", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(lines[i]))
                    {
                        var last = items[^1];
                        items[^1] = (last.Item1, last.Item2 + "\n" + lines[i].Trim());
                        i++;
                    }
                    else break;
                }
                blocks.Add(new ChatList(ordered, start, items));
                continue;
            }
            var paragraph = new List<string>();
            while (i < lines.Length && !string.IsNullOrWhiteSpace(lines[i]))
            {
                var current = lines[i];
                var currentTrimmed = current.TrimStart();
                if (paragraph.Count > 0 && (currentTrimmed.StartsWith("```", StringComparison.Ordinal) || Heading.IsMatch(current) || currentTrimmed.StartsWith(">", StringComparison.Ordinal) || Bullet.IsMatch(current) || Numbered.IsMatch(current) || Rule.IsMatch(current))) break;
                paragraph.Add(current);
                i++;
            }
            blocks.Add(new ChatParagraph(string.Join("\n", paragraph)));
        }
        return blocks;
    }

    private TextBlock TextBlockFor(string text, double sizeFactor = 1, bool bold = false, bool secondary = false, bool streamingCursor = false)
    {
        var block = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = _context.FontSize * sizeFactor };
        if (bold) block.FontWeight = FontWeights.SemiBold;
        if (secondary && !_context.OnAccent) block.SetResourceReference(TextBlock.ForegroundProperty, "Tessel.TextSecondaryBrush");
        AddInlines(block.Inlines, text, new InlineStyle());
        if (streamingCursor) block.Inlines.Add(new Run(" ▍") { FontWeight = FontWeights.Normal });
        return block;
    }

    private UIElement CreateBlock(ChatBlock block, bool streamingLast)
    {
        switch (block)
        {
            case ChatParagraph paragraph:
                return Spaced(TextBlockFor(paragraph.Text, streamingCursor: streamingLast));
            case ChatHeading heading:
                return Spaced(TextBlockFor(heading.Text, heading.Level == 1 ? 1.35 : heading.Level == 2 ? 1.2 : 1.08, bold: true, streamingCursor: streamingLast), 6);
            case ChatQuote quote:
            {
                var border = new Border { BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(10, 2, 0, 2), Margin = new Thickness(0, 4, 0, 4) };
                if (_context.OnAccent) border.BorderBrush = new SolidColorBrush(Color.FromArgb(150, 255, 255, 255));
                else border.SetResourceReference(Border.BorderBrushProperty, "Tessel.BorderStrongBrush");
                border.Child = TextBlockFor(quote.Text, secondary: true, streamingCursor: streamingLast);
                return border;
            }
            case ChatList list:
                return CreateList(list, streamingLast);
            case ChatRule:
            {
                var line = new Border { Height = 1, Margin = new Thickness(0, 8, 0, 8) };
                if (_context.OnAccent) line.Background = new SolidColorBrush(Color.FromArgb(110, 255, 255, 255));
                else line.SetResourceReference(Border.BackgroundProperty, "Tessel.BorderStrongBrush");
                return line;
            }
            case ChatFence fence:
            {
                var code = new CodeBlock
                {
                    Code = fence.Code,
                    Syntax = fence.Language.Length > 0 ? fence.Language : "auto",
                    ShowLineNumbers = false,
                    FontSize = _context.FontSize - 1.5,
                    MaxHeight = 420,
                    Margin = new Thickness(0, 4, 0, 4),
                    Padding = new Thickness(12, 8, 24, 8),
                };
                return code;
            }
            default:
                return new Border();
        }
    }

    private static FrameworkElement Spaced(FrameworkElement element, double top = 0)
    {
        element.Margin = new Thickness(0, top, 0, 4);
        return element;
    }

    private UIElement CreateList(ChatList list, bool streamingLast)
    {
        var panel = new StackPanel();
        var number = list.Start;
        for (var i = 0; i < list.Items.Count; i++)
        {
            var (indent, text) = list.Items[i];
            var grid = new Grid { Margin = new Thickness(Math.Min(indent, 3) * 18, 0, 0, 2) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var marker = new TextBlock { Text = list.Ordered ? number + "." : "•", Margin = new Thickness(2, 0, 8, 0), FontSize = _context.FontSize, MinWidth = 12 };
            if (!_context.OnAccent) marker.SetResourceReference(TextBlock.ForegroundProperty, "Tessel.TextSecondaryBrush");
            number++;
            Grid.SetColumn(marker, 0);
            var item = TextBlockFor(text, streamingCursor: streamingLast && i == list.Items.Count - 1);
            Grid.SetColumn(item, 1);
            grid.Children.Add(marker);
            grid.Children.Add(item);
            panel.Children.Add(grid);
        }
        return panel;
    }

    // ---------------------------------------------------------------------------------------------------------------- inline formatting

    private readonly record struct InlineStyle(bool Bold = false, bool Italic = false, bool Strike = false);

    private void AddInlines(InlineCollection target, string text, InlineStyle style)
    {
        var position = 0;
        foreach (Match match in Inline.Matches(text))
        {
            if (match.Index > position) AddText(target, text[position..match.Index], style);
            position = match.Index + match.Length;

            if (match.Groups["code"].Success)
            {
                var run = new Run(match.Groups["c"].Value) { FontSize = _context.FontSize * 0.93 };
                run.SetResourceReference(TextElement.FontFamilyProperty, "Tessel.MonoFontFamily");
                if (_context.OnAccent) run.Background = new SolidColorBrush(Color.FromArgb(60, 255, 255, 255));
                else run.SetResourceReference(TextElement.BackgroundProperty, "Tessel.SubtleBrush");
                ApplyStyle(run, style);
                target.Add(run);
            }
            else if (match.Groups["bold"].Success)
            {
                AddInlines(target, match.Groups["b1"].Success ? match.Groups["b1"].Value : match.Groups["b2"].Value, style with { Bold = true });
            }
            else if (match.Groups["strike"].Success)
            {
                AddInlines(target, match.Groups["s1"].Value, style with { Strike = true });
            }
            else if (match.Groups["italic"].Success)
            {
                AddInlines(target, match.Groups["i1"].Success ? match.Groups["i1"].Value : match.Groups["i2"].Value, style with { Italic = true });
            }
            else if (match.Groups["link"].Success)
            {
                target.Add(MakeLink(match.Groups["lt"].Value, match.Groups["lu"].Value, style));
            }
            else if (match.Groups["url"].Success)
            {
                target.Add(MakeLink(match.Value, match.Value, style));
            }
            else if (match.Groups["mention"].Success)
            {
                var name = match.Groups["mn"].Value;
                var run = new Run("@" + name.Replace('_', ' ')) { FontWeight = FontWeights.SemiBold };
                var mine = _context.CurrentUser != null && string.Equals(_context.CurrentUser.Name.Replace(' ', '_'), name, StringComparison.OrdinalIgnoreCase);
                if (_context.OnAccent) run.Foreground = Brushes.White;
                else run.SetResourceReference(TextElement.ForegroundProperty, "Tessel.AccentBrush");
                if (mine && !_context.OnAccent) run.SetResourceReference(TextElement.BackgroundProperty, "Tessel.AccentSubtleBrush");
                ApplyStyle(run, style);
                target.Add(run);
            }
            else if (match.Groups["emoji"].Success)
            {
                var code = match.Groups["en"].Value;
                AddText(target, Emojis.TryGetValue(code, out var emoji) ? emoji : match.Value, style);
            }
        }
        if (position < text.Length) AddText(target, text[position..], style);
    }

    private void AddText(InlineCollection target, string text, InlineStyle style)
    {
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0) target.Add(new LineBreak());
            if (lines[i].Length == 0) continue;
            var run = new Run(lines[i]);
            ApplyStyle(run, style);
            target.Add(run);
        }
    }

    private static void ApplyStyle(Run run, InlineStyle style)
    {
        if (style.Bold) run.FontWeight = FontWeights.Bold;
        if (style.Italic) run.FontStyle = FontStyles.Italic;
        if (style.Strike) run.TextDecorations = TextDecorations.Strikethrough;
    }

    private Inline MakeLink(string text, string url, InlineStyle style)
    {
        var run = new Run(text);
        ApplyStyle(run, style);
        var link = new Hyperlink(run) { ToolTip = url };
        if (_context.OnAccent) link.Foreground = Brushes.White;
        else link.SetResourceReference(TextElement.ForegroundProperty, "Tessel.AccentBrush");
        link.Click += (_, _) => _context.LinkClicked?.Invoke(url);
        return link;
    }

    /// <summary>The text without Markdown marks (for previews and copying a short form).</summary>
    internal static string ToPlainText(string text)
    {
        var result = Regex.Replace(text, @"```[a-zA-Z0-9_+\-#.]*\n?", string.Empty);
        result = Regex.Replace(result, @"\[([^\]\n]+)\]\(https?://[^)\s]+\)", "$1");
        result = Regex.Replace(result, @"(\*\*|__|~~|`)", string.Empty);
        result = Regex.Replace(result, @"^\s{0,3}#{1,3}\s+", string.Empty, RegexOptions.Multiline);
        result = Regex.Replace(result, @":([a-z0-9_+\-]{2,}):", m => Emojis.TryGetValue(m.Groups[1].Value, out var e) ? e : m.Value);
        return result.Replace('\n', ' ').Trim();
    }
}

/// <summary>Three dots that pulse one after the other ("is typing", waiting for an answer).</summary>
internal sealed class ChatTypingDots : FrameworkElement
{
    private readonly System.Windows.Shapes.Ellipse[] _dots;
    private readonly Grid _host = new();

    public ChatTypingDots()
    {
        _dots = new System.Windows.Shapes.Ellipse[3];
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        for (var i = 0; i < 3; i++)
        {
            var dot = new System.Windows.Shapes.Ellipse { Width = 7, Height = 7, Margin = new Thickness(i == 0 ? 0 : 4, 0, 0, 0), Opacity = 0.35 };
            dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Tessel.TextTertiaryBrush");
            _dots[i] = dot;
            panel.Children.Add(dot);
        }
        _host.Children.Add(panel);
        AddVisualChild(_host);
        AddLogicalChild(_host);
        Loaded += (_, _) => Start();
        Unloaded += (_, _) => Stop();
    }

    protected override int VisualChildrenCount => 1;

    protected override Visual GetVisualChild(int index) => _host;

    protected override Size MeasureOverride(Size availableSize)
    {
        _host.Measure(availableSize);
        return _host.DesiredSize;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _host.Arrange(new Rect(finalSize));
        return finalSize;
    }

    private void Start()
    {
        for (var i = 0; i < _dots.Length; i++)
        {
            var animation = new System.Windows.Media.Animation.DoubleAnimation(0.25, 1, TimeSpan.FromMilliseconds(450))
            {
                AutoReverse = true,
                RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever,
                BeginTime = TimeSpan.FromMilliseconds(i * 150),
            };
            _dots[i].BeginAnimation(OpacityProperty, animation);
        }
    }

    private void Stop()
    {
        foreach (var dot in _dots) dot.BeginAnimation(OpacityProperty, null);
    }
}
