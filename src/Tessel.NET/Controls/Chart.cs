using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Tessel.NET.Controls;

/// <summary>What was clicked in a <see cref="Chart"/>.</summary>
public sealed class ChartPointEventArgs(ChartSeries? series, int index, double value, string? category) : RoutedEventArgs
{
    /// <summary>The series (null for a pie, which uses the first series for its slices).</summary>
    public ChartSeries? Series { get; } = series;

    /// <summary>The position of the category, the point or the slice.</summary>
    public int Index { get; } = index;

    public double Value { get; } = value;

    public string? Category { get; } = category;
}

/// <summary>
/// Charts for dashboards and reports: lines, areas, columns (side by side or stacked), scatter plots, pies and donuts, with axes, a grid,
/// a legend, tooltips and an animation. Give it <see cref="Series"/> (each with <see cref="ChartSeries.Values"/>) and the
/// <see cref="Categories"/> for the horizontal axis. A series can use its own <see cref="ChartSeries.Kind"/>, so columns and a line can share a
/// chart; a click on a name in the legend hides that series.
/// <code>&lt;tessel:Chart Kind="Bar" Categories="{Binding Months}" Title="Revenue"&gt;&lt;tessel:ChartSeries Name="2026" Values="{Binding Revenue}" /&gt;&lt;/tessel:Chart&gt;</code>
/// </summary>
[System.Windows.Markup.ContentProperty(nameof(Series))]
public class Chart : Control
{
    private static readonly Color[] PaletteColors =
    [
        Color.FromRgb(0x4F, 0x46, 0xE5), Color.FromRgb(0x08, 0x91, 0xB2), Color.FromRgb(0x05, 0x96, 0x69), Color.FromRgb(0xD9, 0x77, 0x06),
        Color.FromRgb(0xDB, 0x27, 0x77), Color.FromRgb(0x7C, 0x3A, 0xED), Color.FromRgb(0xDC, 0x26, 0x26), Color.FromRgb(0x25, 0x63, 0xEB),
    ];

    private readonly List<(Rect Rect, int Index, bool IsSeries)> _legend = [];
    private int _hoverIndex = -1;
    private int _hoverSeries = -1;
    private Point _mouse;
    private bool _hasMouse;
    private int _lastSeriesCount = -1;
    private readonly HashSet<int> _hiddenSlices = [];

    static Chart()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(Chart), new FrameworkPropertyMetadata(typeof(Chart)));
        FocusableProperty.OverrideMetadata(typeof(Chart), new FrameworkPropertyMetadata(false));
    }

    public Chart()
    {
        Series.Changed += (_, _) =>
        {
            if (Series.Count != _lastSeriesCount)
            {
                _lastSeriesCount = Series.Count;
                RestartAnimation();
            }
            InvalidateVisual();
        };
        Loaded += (_, _) => RestartAnimation();
    }

    #region Dependency properties

    private static FrameworkPropertyMetadata Render(object? value) => new(value, FrameworkPropertyMetadataOptions.AffectsRender);

    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(ChartKind), typeof(Chart), new FrameworkPropertyMetadata(ChartKind.Line, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((Chart)d).OnKindChanged()));

    public static readonly DependencyProperty CategoriesProperty = DependencyProperty.Register(
        nameof(Categories), typeof(IEnumerable), typeof(Chart), Render(null));

    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title), typeof(string), typeof(Chart), Render(null));

    public static readonly DependencyProperty XTitleProperty = DependencyProperty.Register(
        nameof(XTitle), typeof(string), typeof(Chart), Render(null));

    public static readonly DependencyProperty YTitleProperty = DependencyProperty.Register(
        nameof(YTitle), typeof(string), typeof(Chart), Render(null));

    public static readonly DependencyProperty ShowLegendProperty = DependencyProperty.Register(
        nameof(ShowLegend), typeof(bool), typeof(Chart), Render(true));

    public static readonly DependencyProperty LegendPositionProperty = DependencyProperty.Register(
        nameof(LegendPosition), typeof(ChartLegendPosition), typeof(Chart), Render(ChartLegendPosition.Bottom));

    public static readonly DependencyProperty ShowGridProperty = DependencyProperty.Register(
        nameof(ShowGrid), typeof(bool), typeof(Chart), Render(true));

    public static readonly DependencyProperty ShowMarkersProperty = DependencyProperty.Register(
        nameof(ShowMarkers), typeof(bool), typeof(Chart), Render(true));

    public static readonly DependencyProperty ShowValueLabelsProperty = DependencyProperty.Register(
        nameof(ShowValueLabels), typeof(bool), typeof(Chart), Render(false));

    public static readonly DependencyProperty IsSmoothProperty = DependencyProperty.Register(
        nameof(IsSmooth), typeof(bool), typeof(Chart), Render(false));

    public static readonly DependencyProperty MinimumProperty = DependencyProperty.Register(
        nameof(Minimum), typeof(double), typeof(Chart), Render(double.NaN));

    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum), typeof(double), typeof(Chart), Render(double.NaN));

    public static readonly DependencyProperty ValueFormatProperty = DependencyProperty.Register(
        nameof(ValueFormat), typeof(string), typeof(Chart), Render("0.##"));

    public static readonly DependencyProperty InnerRadiusProperty = DependencyProperty.Register(
        nameof(InnerRadius), typeof(double), typeof(Chart), new FrameworkPropertyMetadata(0.62, FrameworkPropertyMetadataOptions.AffectsRender, null, (_, v) => Math.Clamp((double)v, 0.1, 0.9)));

    public static readonly DependencyProperty BarGapProperty = DependencyProperty.Register(
        nameof(BarGap), typeof(double), typeof(Chart), new FrameworkPropertyMetadata(0.3, FrameworkPropertyMetadataOptions.AffectsRender, null, (_, v) => Math.Clamp((double)v, 0, 0.9)));

    public static readonly DependencyProperty CenterTextProperty = DependencyProperty.Register(
        nameof(CenterText), typeof(string), typeof(Chart), Render(null));

    public static readonly DependencyProperty AnimationDurationProperty = DependencyProperty.Register(
        nameof(AnimationDuration), typeof(TimeSpan), typeof(Chart), new PropertyMetadata(TimeSpan.FromMilliseconds(650)));

    public static readonly DependencyProperty PaletteProperty = DependencyProperty.Register(
        nameof(Palette), typeof(IList<Brush>), typeof(Chart), Render(null));

    public static readonly DependencyProperty GridBrushProperty = DependencyProperty.Register(
        nameof(GridBrush), typeof(Brush), typeof(Chart), Render(Brushes.Gainsboro));

    private static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(
        nameof(Progress), typeof(double), typeof(Chart), new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly RoutedEvent PointClickedEvent = EventManager.RegisterRoutedEvent(
        nameof(PointClicked), RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(Chart));

    /// <summary>The default way the series are drawn.</summary>
    public ChartKind Kind
    {
        get => (ChartKind)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    /// <summary>The labels of the horizontal axis (columns, lines), and the names of the slices of a pie.</summary>
    public IEnumerable? Categories
    {
        get => (IEnumerable?)GetValue(CategoriesProperty);
        set => SetValue(CategoriesProperty, value);
    }

    public string? Title
    {
        get => (string?)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string? XTitle
    {
        get => (string?)GetValue(XTitleProperty);
        set => SetValue(XTitleProperty, value);
    }

    public string? YTitle
    {
        get => (string?)GetValue(YTitleProperty);
        set => SetValue(YTitleProperty, value);
    }

    public bool ShowLegend
    {
        get => (bool)GetValue(ShowLegendProperty);
        set => SetValue(ShowLegendProperty, value);
    }

    public ChartLegendPosition LegendPosition
    {
        get => (ChartLegendPosition)GetValue(LegendPositionProperty);
        set => SetValue(LegendPositionProperty, value);
    }

    public bool ShowGrid
    {
        get => (bool)GetValue(ShowGridProperty);
        set => SetValue(ShowGridProperty, value);
    }

    /// <summary>Dots on the points of lines and areas.</summary>
    public bool ShowMarkers
    {
        get => (bool)GetValue(ShowMarkersProperty);
        set => SetValue(ShowMarkersProperty, value);
    }

    /// <summary>The value is written on every column and point (and the percentage on the slices of a pie).</summary>
    public bool ShowValueLabels
    {
        get => (bool)GetValue(ShowValueLabelsProperty);
        set => SetValue(ShowValueLabelsProperty, value);
    }

    /// <summary>Rounds the lines.</summary>
    public bool IsSmooth
    {
        get => (bool)GetValue(IsSmoothProperty);
        set => SetValue(IsSmoothProperty, value);
    }

    /// <summary>The lowest value of the vertical axis (NaN = from the data).</summary>
    public double Minimum
    {
        get => (double)GetValue(MinimumProperty);
        set => SetValue(MinimumProperty, value);
    }

    public double Maximum
    {
        get => (double)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    /// <summary>The number format of the axis, the labels and the tooltips ("0.##", "N0", "C0", "P0"...).</summary>
    public string ValueFormat
    {
        get => (string)GetValue(ValueFormatProperty);
        set => SetValue(ValueFormatProperty, value);
    }

    /// <summary>The size of the hole of a donut, 0.1 to 0.9 of the radius.</summary>
    public double InnerRadius
    {
        get => (double)GetValue(InnerRadiusProperty);
        set => SetValue(InnerRadiusProperty, value);
    }

    /// <summary>The space between the columns of a category, 0 to 0.9 of its width.</summary>
    public double BarGap
    {
        get => (double)GetValue(BarGapProperty);
        set => SetValue(BarGapProperty, value);
    }

    /// <summary>The text in the hole of a donut (the total when null).</summary>
    public string? CenterText
    {
        get => (string?)GetValue(CenterTextProperty);
        set => SetValue(CenterTextProperty, value);
    }

    /// <summary>The length of the animation when the chart appears or the data changes (zero turns it off).</summary>
    public TimeSpan AnimationDuration
    {
        get => (TimeSpan)GetValue(AnimationDurationProperty);
        set => SetValue(AnimationDurationProperty, value);
    }

    /// <summary>The colors of series and slices that have none of their own (a palette of eight colors when null).</summary>
    public IList<Brush>? Palette
    {
        get => (IList<Brush>?)GetValue(PaletteProperty);
        set => SetValue(PaletteProperty, value);
    }

    public Brush GridBrush
    {
        get => (Brush)GetValue(GridBrushProperty);
        set => SetValue(GridBrushProperty, value);
    }

    private double Progress => (double)GetValue(ProgressProperty);

    /// <summary>The data.</summary>
    public FreezableCollection<ChartSeries> Series { get; } = [];

    /// <summary>Raised when a column, point or slice is clicked (<see cref="ChartPointEventArgs"/>).</summary>
    public event RoutedEventHandler PointClicked
    {
        add => AddHandler(PointClickedEvent, value);
        remove => RemoveHandler(PointClickedEvent, value);
    }

    #endregion

    #region Data

    private bool IsPie => Kind is ChartKind.Pie or ChartKind.Donut;

    private sealed class Item(ChartSeries series, int index, ChartKind kind, Brush brush, List<double> values, List<Point> points)
    {
        public ChartSeries Series { get; } = series;

        public int Index { get; } = index;

        public ChartKind Kind { get; } = kind;

        public Brush Brush { get; } = brush;

        public List<double> Values { get; } = values;

        public List<Point> Points { get; } = points;

        public string Name => Series.Name ?? "Series " + (Index + 1);
    }

    private Brush PaletteBrush(int index)
    {
        if (Palette is { Count: > 0 } palette) return palette[index % palette.Count];
        var brush = new SolidColorBrush(PaletteColors[index % PaletteColors.Length]);
        brush.Freeze();
        return brush;
    }

    /// <summary>The series that are shown, with their effective kind and color.</summary>
    private List<Item> Items(bool onlyVisible = true)
    {
        var items = new List<Item>();
        for (var i = 0; i < Series.Count; i++)
        {
            var series = Series[i];
            if (onlyVisible && !series.IsVisible) continue;
            var kind = IsPie ? Kind : series.Kind ?? Kind;
            items.Add(new Item(series, i, kind, series.Brush ?? PaletteBrush(i), series.Numbers(), series.Points?.ToList() ?? []));
        }
        return items;
    }

    internal List<string> CategoryLabels(int count)
    {
        var labels = new List<string>();
        if (Categories != null)
        {
            foreach (var item in Categories) labels.Add(item?.ToString() ?? string.Empty);
        }
        for (var i = labels.Count; i < count; i++) labels.Add((i + 1).ToString(CultureInfo.CurrentCulture));
        return labels;
    }

    private string Format(double value) => value.ToString(string.IsNullOrEmpty(ValueFormat) ? "0.##" : ValueFormat, CultureInfo.CurrentCulture);

    /// <summary>A nice axis from <paramref name="min"/> to <paramref name="max"/>: round numbers and a step of 1, 2 or 5 times a power of ten.</summary>
    internal static (double Min, double Max, double Step) NiceScale(double min, double max, int maxTicks = 6)
    {
        if (double.IsNaN(min) || double.IsNaN(max)) return (0, 1, 0.2);
        if (max - min < 1e-12)
        {
            if (Math.Abs(max) < 1e-12) return (0, 1, 0.2);
            var pad = Math.Abs(max) * 0.1;
            min -= pad;
            max += pad;
        }
        var range = NiceNumber(max - min, false);
        var step = NiceNumber(range / Math.Max(1, maxTicks - 1), true);
        return (Math.Floor(min / step + 1e-9) * step, Math.Ceiling(max / step - 1e-9) * step, step);
    }

    private static double NiceNumber(double value, bool round)
    {
        var exponent = Math.Floor(Math.Log10(value));
        var fraction = value / Math.Pow(10, exponent);
        var nice = round ? (fraction < 1.5 ? 1 : fraction < 3 ? 2 : fraction < 7 ? 5 : 10) : (fraction <= 1 ? 1 : fraction <= 2 ? 2 : fraction <= 5 ? 5 : 10);
        return nice * Math.Pow(10, exponent);
    }

    #endregion

    #region Animation

    private void OnKindChanged()
    {
        _hiddenSlices.Clear();
        RestartAnimation();
    }

    private void RestartAnimation()
    {
        if (AnimationDuration <= TimeSpan.Zero || !IsLoaded)
        {
            BeginAnimation(ProgressProperty, null);
            SetValue(ProgressProperty, 1d);
            return;
        }
        BeginAnimation(ProgressProperty, new DoubleAnimation(0, 1, AnimationDuration) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    #endregion

    #region Layout

    private FormattedText Text(string text, Brush brush, double size, bool bold = false, double maxWidth = double.PositiveInfinity)
    {
        var typeface = new Typeface(FontFamily, FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal);
        var formatted = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        if (!double.IsInfinity(maxWidth))
        {
            formatted.MaxTextWidth = Math.Max(1, maxWidth);
            formatted.MaxLineCount = 1;
            formatted.Trimming = TextTrimming.CharacterEllipsis;
        }
        return formatted;
    }

    /// <summary>What is plotted: the axes and the area they leave. Computed together because the labels decide the margins.</summary>
    private sealed class Frame
    {
        public Rect Plot;
        public double Min;
        public double Max;
        public double Step;
        public double XMin;
        public double XMax;
        public double XStep;
        public int Count;
        public List<string> Labels = [];
        public bool Scatter;
    }

    private Rect _bounds;
    private Frame? _frame;

    private double TitleHeight => string.IsNullOrEmpty(Title) ? 0 : 30;

    /// <summary>The legend: its items, and the space it takes at the edge it is on.</summary>
    private (List<(string Label, Brush Brush, bool Active, int Index, bool IsSeries)> Items, double Size) LegendLayout()
    {
        var entries = new List<(string, Brush, bool, int, bool)>();
        if (!ShowLegend) return (entries, 0);

        if (IsPie)
        {
            var first = Items().FirstOrDefault() ?? Items(false).FirstOrDefault();
            var count = first?.Values.Count ?? 0;
            var labels = CategoryLabels(count);
            for (var i = 0; i < count; i++) entries.Add((labels[i], PaletteBrush(i), !_hiddenSlices.Contains(i), i, false));
        }
        else
        {
            foreach (var item in Items(false)) entries.Add((item.Name, item.Brush, item.Series.IsVisible, item.Index, true));
        }
        if (entries.Count == 0 || (!IsPie && entries.Count < 2 && Series.Count < 2 && string.IsNullOrEmpty(Series.FirstOrDefault()?.Name))) return (entries, 0);

        var size = LegendPosition == ChartLegendPosition.Right ? entries.Max(e => Text(e.Item1, Foreground, 12).Width) + 38 : 28;
        return (entries, size);
    }

    private Frame BuildFrame(double width, double height)
    {
        var frame = new Frame();
        var items = Items().Where(i => !IsPie).ToList();
        var foreground = Foreground ?? Brushes.Gray;
        var (_, legendSize) = LegendLayout();

        var top = 10 + TitleHeight + (LegendPosition == ChartLegendPosition.Top ? legendSize : 0);
        var bottom = 10 + (LegendPosition == ChartLegendPosition.Bottom ? legendSize : 0);
        var right = 16 + (LegendPosition == ChartLegendPosition.Right ? legendSize : 0);

        if (IsPie)
        {
            frame.Plot = new Rect(10, top, Math.Max(10, width - 10 - right), Math.Max(10, height - top - bottom));
            return frame;
        }

        frame.Scatter = items.Count > 0 && items.All(i => i.Kind == ChartKind.Scatter);

        // the vertical axis
        double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
        void Extend(double v)
        {
            if (double.IsNaN(v)) return;
            lo = Math.Min(lo, v);
            hi = Math.Max(hi, v);
        }

        if (frame.Scatter)
        {
            double xlo = double.PositiveInfinity, xhi = double.NegativeInfinity;
            foreach (var item in items)
            {
                foreach (var p in item.Points)
                {
                    Extend(p.Y);
                    xlo = Math.Min(xlo, p.X);
                    xhi = Math.Max(xhi, p.X);
                }
            }
            (frame.XMin, frame.XMax, frame.XStep) = double.IsInfinity(xlo) ? (0, 1, 0.2) : NiceScale(xlo, xhi, 8);
        }
        else
        {
            frame.Count = Math.Max(items.Select(i => i.Values.Count).DefaultIfEmpty(0).Max(), Categories == null ? 0 : Categories.Cast<object>().Count());
            frame.Labels = CategoryLabels(frame.Count);
            var stacked = items.Where(i => i.Kind == ChartKind.StackedBar).ToList();
            for (var c = 0; c < frame.Count; c++)
            {
                double positive = 0, negative = 0;
                foreach (var item in stacked)
                {
                    var v = c < item.Values.Count ? item.Values[c] : double.NaN;
                    if (double.IsNaN(v)) continue;
                    if (v >= 0) positive += v;
                    else negative += v;
                }
                if (stacked.Count > 0)
                {
                    Extend(positive);
                    Extend(negative);
                }
                foreach (var item in items.Where(i => i.Kind != ChartKind.StackedBar))
                {
                    if (c < item.Values.Count) Extend(item.Values[c]);
                }
            }
            if (items.Any(i => i.Kind is ChartKind.Bar or ChartKind.StackedBar or ChartKind.Area))
            {
                Extend(0);
            }
        }
        if (double.IsInfinity(lo)) (lo, hi) = (0, 1);
        if (!double.IsNaN(Minimum)) lo = Minimum;
        if (!double.IsNaN(Maximum)) hi = Maximum;
        (frame.Min, frame.Max, frame.Step) = NiceScale(lo, hi, 6);
        if (!double.IsNaN(Minimum)) frame.Min = Minimum;
        if (!double.IsNaN(Maximum)) frame.Max = Maximum;
        if (frame.Max <= frame.Min) frame.Max = frame.Min + 1;

        double labelWidth = 0;
        for (var v = frame.Min; v <= frame.Max + frame.Step / 2; v += frame.Step) labelWidth = Math.Max(labelWidth, Text(Format(v), foreground, 11.5).Width);
        var left = 14 + labelWidth + (string.IsNullOrEmpty(YTitle) ? 0 : 20);
        var bottomMargin = bottom + 26 + (string.IsNullOrEmpty(XTitle) ? 0 : 20);

        frame.Plot = new Rect(left, top, Math.Max(10, width - left - right), Math.Max(10, height - top - bottomMargin));
        return frame;
    }

    private double YOf(Frame frame, double value) => frame.Plot.Bottom - (value - frame.Min) / (frame.Max - frame.Min) * frame.Plot.Height;

    private double XOfScatter(Frame frame, double x) => frame.Plot.Left + (x - frame.XMin) / (frame.XMax - frame.XMin) * frame.Plot.Width;

    private double CategoryWidth(Frame frame) => frame.Plot.Width / Math.Max(1, frame.Count);

    private double CategoryCenter(Frame frame, int index) => frame.Plot.Left + (index + 0.5) * CategoryWidth(frame);

    #endregion

    #region Rendering

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var width = ActualWidth;
        var height = ActualHeight;
        if (width < 60 || height < 60) return;

        _bounds = new Rect(0, 0, width, height);
        _legend.Clear();
        var foreground = Foreground ?? Brushes.Gray;

        if (!string.IsNullOrEmpty(Title))
        {
            var title = Text(Title!, foreground, 14, true, width - 20);
            dc.DrawText(title, new Point(10, 8));
        }

        var frame = BuildFrame(width, height);
        _frame = frame;

        if (IsPie) DrawPie(dc, frame, foreground);
        else DrawCartesian(dc, frame, foreground);

        DrawLegend(dc, frame, width, height, foreground);
        if (_hasMouse) DrawTooltip(dc, frame, foreground);
    }

    private void DrawCartesian(DrawingContext dc, Frame frame, Brush foreground)
    {
        var plot = frame.Plot;
        var gridPen = new Pen(GridBrush, 1);
        var items = Items();

        // horizontal grid and the labels of the vertical axis
        for (var v = frame.Min; v <= frame.Max + frame.Step / 2; v += frame.Step)
        {
            var y = YOf(frame, v);
            if (ShowGrid)
            {
                dc.PushOpacity(Math.Abs(v) < frame.Step / 1000 ? 1 : 0.55);
                dc.DrawLine(gridPen, new Point(plot.Left, y), new Point(plot.Right, y));
                dc.Pop();
            }
            var label = Text(Format(v), foreground, 11.5);
            dc.DrawText(label, new Point(plot.Left - 8 - label.Width, y - label.Height / 2));
        }

        // the labels of the horizontal axis
        if (frame.Scatter)
        {
            for (var x = frame.XMin; x <= frame.XMax + frame.XStep / 2; x += frame.XStep)
            {
                var px = XOfScatter(frame, x);
                if (ShowGrid)
                {
                    dc.PushOpacity(0.35);
                    dc.DrawLine(gridPen, new Point(px, plot.Top), new Point(px, plot.Bottom));
                    dc.Pop();
                }
                var label = Text(Format(x), foreground, 11.5);
                dc.DrawText(label, new Point(px - label.Width / 2, plot.Bottom + 6));
            }
        }
        else if (frame.Count > 0)
        {
            var widest = frame.Labels.Max(l => Text(l, foreground, 11.5).Width) + 10;
            var stride = Math.Max(1, (int)Math.Ceiling(widest / CategoryWidth(frame)));
            for (var i = 0; i < frame.Count; i += stride)
            {
                var label = Text(frame.Labels[i], foreground, 11.5, false, CategoryWidth(frame) * stride - 4);
                dc.DrawText(label, new Point(CategoryCenter(frame, i) - label.Width / 2, plot.Bottom + 6));
            }
        }

        if (!string.IsNullOrEmpty(XTitle))
        {
            var title = Text(XTitle!, foreground, 12);
            dc.DrawText(title, new Point(plot.Left + (plot.Width - title.Width) / 2, plot.Bottom + 28));
        }
        if (!string.IsNullOrEmpty(YTitle))
        {
            var title = Text(YTitle!, foreground, 12);
            dc.PushTransform(new RotateTransform(-90, 10, plot.Top + plot.Height / 2));
            dc.DrawText(title, new Point(10 - title.Width / 2, plot.Top + plot.Height / 2 - title.Height / 2));
            dc.Pop();
        }

        // hover band
        if (!frame.Scatter && _hoverIndex >= 0 && _hoverIndex < frame.Count)
        {
            dc.PushOpacity(0.08);
            dc.DrawRectangle(foreground, null, new Rect(plot.Left + _hoverIndex * CategoryWidth(frame), plot.Top, CategoryWidth(frame), plot.Height));
            dc.Pop();
        }

        dc.PushClip(new RectangleGeometry(new Rect(plot.Left - 4, plot.Top - 8, plot.Width + 8, plot.Height + 16)));
        var progress = Progress;

        if (frame.Scatter)
        {
            foreach (var item in items)
            {
                for (var p = 0; p < item.Points.Count; p++)
                {
                    var point = item.Points[p];
                    var center = new Point(XOfScatter(frame, point.X), YOf(frame, point.Y));
                    var hover = item.Index == _hoverSeries && p == _hoverIndex;
                    dc.PushOpacity(0.8);
                    dc.DrawEllipse(item.Brush, new Pen(Background ?? Brushes.White, 1.2), center, (hover ? 7 : 5) * progress, (hover ? 7 : 5) * progress);
                    dc.Pop();
                }
            }
        }
        else
        {
            DrawBars(dc, frame, items, progress, foreground);
            foreach (var item in items.Where(i => i.Kind is ChartKind.Area or ChartKind.Line))
            {
                DrawLine(dc, frame, item, progress, foreground);
            }
        }
        dc.Pop();
    }

    private void DrawBars(DrawingContext dc, Frame frame, List<Item> items, double progress, Brush foreground)
    {
        var clustered = items.Where(i => i.Kind == ChartKind.Bar).ToList();
        var stacked = items.Where(i => i.Kind == ChartKind.StackedBar).ToList();
        var groups = clustered.Count + (stacked.Count > 0 ? 1 : 0);
        if (groups == 0) return;

        var catWidth = CategoryWidth(frame);
        var groupWidth = catWidth * (1 - BarGap);
        var barWidth = groupWidth / groups;
        var zero = YOf(frame, Math.Clamp(0, frame.Min, frame.Max));
        var radius = Math.Min(3, barWidth / 3);

        for (var c = 0; c < frame.Count; c++)
        {
            var groupLeft = CategoryCenter(frame, c) - groupWidth / 2;
            var slot = 0;
            foreach (var item in clustered)
            {
                if (c < item.Values.Count && !double.IsNaN(item.Values[c]))
                {
                    var top = YOf(frame, item.Values[c]);
                    var animated = zero + (top - zero) * progress;
                    var rect = new Rect(groupLeft + slot * barWidth + 1, Math.Min(animated, zero), Math.Max(1, barWidth - 2), Math.Max(1, Math.Abs(zero - animated)));
                    dc.DrawRoundedRectangle(item.Brush, null, rect, radius, radius);
                    if (ShowValueLabels && progress > 0.95) DrawValueLabel(dc, item.Values[c], rect, foreground, item.Values[c] >= 0);
                }
                slot++;
            }

            double positive = 0, negative = 0;
            foreach (var item in stacked)
            {
                if (c >= item.Values.Count || double.IsNaN(item.Values[c])) continue;
                var value = item.Values[c];
                var from = value >= 0 ? positive : negative;
                var to = from + value;
                if (value >= 0) positive = to;
                else negative = to;
                var y1 = zero + (YOf(frame, from) - zero) * progress;
                var y2 = zero + (YOf(frame, to) - zero) * progress;
                var rect = new Rect(groupLeft + slot * barWidth + 1, Math.Min(y1, y2), Math.Max(1, barWidth - 2), Math.Max(1, Math.Abs(y1 - y2)));
                dc.DrawRectangle(item.Brush, new Pen(Background ?? Brushes.White, 0.8), rect);
                if (ShowValueLabels && progress > 0.95 && rect.Height > 14) DrawValueLabel(dc, value, rect, Brushes.White, null);
            }
        }
    }

    private void DrawValueLabel(DrawingContext dc, double value, Rect rect, Brush brush, bool? above)
    {
        var label = Text(Format(value), brush, 11, false);
        var y = above == null ? rect.Top + (rect.Height - label.Height) / 2 : above.Value ? rect.Top - label.Height - 2 : rect.Bottom + 2;
        dc.DrawText(label, new Point(rect.Left + (rect.Width - label.Width) / 2, y));
    }

    private void DrawLine(DrawingContext dc, Frame frame, Item item, double progress, Brush foreground)
    {
        // runs of values without gaps
        var runs = new List<List<Point>>();
        List<Point>? current = null;
        for (var c = 0; c < frame.Count && c < item.Values.Count; c++)
        {
            if (double.IsNaN(item.Values[c]))
            {
                current = null;
                continue;
            }
            if (current == null)
            {
                current = [];
                runs.Add(current);
            }
            current.Add(new Point(CategoryCenter(frame, c), YOf(frame, item.Values[c])));
        }

        var plot = frame.Plot;
        dc.PushClip(new RectangleGeometry(new Rect(plot.Left - 6, plot.Top - 10, (plot.Width + 12) * progress, plot.Height + 20)));
        var baseline = YOf(frame, Math.Clamp(0, frame.Min, frame.Max));
        foreach (var run in runs)
        {
            var line = Path(run, null);
            if (item.Kind == ChartKind.Area && run.Count > 1)
            {
                dc.PushOpacity(0.2);
                dc.DrawGeometry(item.Brush, null, Path(run, baseline));
                dc.Pop();
            }
            dc.DrawGeometry(null, new Pen(item.Brush, 2.4) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, line);
        }

        if (ShowMarkers || ShowValueLabels)
        {
            foreach (var run in runs)
            {
                for (var i = 0; i < run.Count; i++)
                {
                    if (ShowMarkers) dc.DrawEllipse(item.Brush, new Pen(Background ?? Brushes.White, 1.6), run[i], 3.6, 3.6);
                }
            }
            if (ShowValueLabels)
            {
                for (var c = 0; c < frame.Count && c < item.Values.Count; c++)
                {
                    if (double.IsNaN(item.Values[c])) continue;
                    var label = Text(Format(item.Values[c]), foreground, 11);
                    dc.DrawText(label, new Point(CategoryCenter(frame, c) - label.Width / 2, YOf(frame, item.Values[c]) - label.Height - 6));
                }
            }
        }
        dc.Pop();

        // the marker of the hovered category
        if (_hoverIndex >= 0 && _hoverIndex < item.Values.Count && !double.IsNaN(item.Values[_hoverIndex]))
        {
            var p = new Point(CategoryCenter(frame, _hoverIndex), YOf(frame, item.Values[_hoverIndex]));
            dc.DrawEllipse(item.Brush, new Pen(Background ?? Brushes.White, 2), p, 5.5, 5.5);
        }
    }

    private Geometry Path(List<Point> points, double? baseline)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            if (baseline != null)
            {
                ctx.BeginFigure(new Point(points[0].X, baseline.Value), true, true);
                ctx.LineTo(points[0], false, false);
            }
            else
            {
                ctx.BeginFigure(points[0], false, false);
            }
            var stroke = baseline == null;
            if (IsSmooth && points.Count > 2)
            {
                for (var i = 0; i < points.Count - 1; i++)
                {
                    var p0 = points[Math.Max(i - 1, 0)];
                    var p1 = points[i];
                    var p2 = points[i + 1];
                    var p3 = points[Math.Min(i + 2, points.Count - 1)];
                    ctx.BezierTo(new Point(p1.X + (p2.X - p0.X) / 6, p1.Y + (p2.Y - p0.Y) / 6), new Point(p2.X - (p3.X - p1.X) / 6, p2.Y - (p3.Y - p1.Y) / 6), p2, stroke, stroke);
                }
            }
            else
            {
                for (var i = 1; i < points.Count; i++) ctx.LineTo(points[i], stroke, stroke);
            }
            if (baseline != null) ctx.LineTo(new Point(points[^1].X, baseline.Value), false, false);
        }
        geometry.Freeze();
        return geometry;
    }

    #endregion

    #region Pie

    /// <summary>The slices of the pie: value, share (0 to 1), start angle and sweep in degrees, and the position in the data.</summary>
    internal List<(int Index, double Value, double Share, double Start, double Sweep)> Slices()
    {
        var result = new List<(int, double, double, double, double)>();
        var first = Items(false).FirstOrDefault();
        if (first == null) return result;

        var visible = first.Values.Select((v, i) => (v, i)).Where(x => !double.IsNaN(x.v) && x.v > 0 && !_hiddenSlices.Contains(x.i)).ToList();
        var total = visible.Sum(x => x.v);
        if (total <= 0) return result;

        var angle = -90.0;
        foreach (var (value, index) in visible)
        {
            var sweep = value / total * 360;
            result.Add((index, value, value / total, angle, sweep));
            angle += sweep;
        }
        return result;
    }

    private (Point Center, double Radius, double Inner) PieGeometry(Frame frame)
    {
        var plot = frame.Plot;
        var radius = Math.Max(10, Math.Min(plot.Width, plot.Height) / 2 - 8);
        var inner = Kind == ChartKind.Donut ? radius * InnerRadius : 0;
        return (new Point(plot.Left + plot.Width / 2, plot.Top + plot.Height / 2), radius, inner);
    }

    private static Point OnCircle(Point center, double radius, double degrees)
    {
        var radians = degrees * Math.PI / 180;
        return new Point(center.X + radius * Math.Cos(radians), center.Y + radius * Math.Sin(radians));
    }

    private void DrawPie(DrawingContext dc, Frame frame, Brush foreground)
    {
        var slices = Slices();
        var (center, radius, inner) = PieGeometry(frame);
        var progress = Progress;

        if (slices.Count == 0)
        {
            var empty = Text("No data", foreground, 13);
            dc.DrawText(empty, new Point(center.X - empty.Width / 2, center.Y - empty.Height / 2));
            return;
        }

        foreach (var slice in slices)
        {
            var sweep = Math.Min(slice.Sweep * progress, 359.99);
            if (sweep <= 0.01) continue;
            var hover = slice.Index == _hoverIndex;
            var offset = hover ? 6 : 0;
            var middle = slice.Start + slice.Sweep / 2;
            var shift = new Vector(Math.Cos(middle * Math.PI / 180) * offset, Math.Sin(middle * Math.PI / 180) * offset);
            var c = new Point(center.X + shift.X, center.Y + shift.Y);

            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open())
            {
                var end = slice.Start + sweep;
                var large = sweep > 180;
                if (inner > 0)
                {
                    ctx.BeginFigure(OnCircle(c, radius, slice.Start), true, true);
                    ctx.ArcTo(OnCircle(c, radius, end), new Size(radius, radius), 0, large, SweepDirection.Clockwise, true, false);
                    ctx.LineTo(OnCircle(c, inner, end), true, false);
                    ctx.ArcTo(OnCircle(c, inner, slice.Start), new Size(inner, inner), 0, large, SweepDirection.Counterclockwise, true, false);
                }
                else
                {
                    ctx.BeginFigure(c, true, true);
                    ctx.LineTo(OnCircle(c, radius, slice.Start), true, false);
                    ctx.ArcTo(OnCircle(c, radius, end), new Size(radius, radius), 0, large, SweepDirection.Clockwise, true, false);
                }
            }
            geometry.Freeze();
            dc.DrawGeometry(PaletteBrush(slice.Index), new Pen(Background ?? Brushes.White, 2) { LineJoin = PenLineJoin.Round }, geometry);

            if (ShowValueLabels && slice.Sweep > 18 && progress > 0.95)
            {
                var labelRadius = inner > 0 ? (radius + inner) / 2 : radius * 0.66;
                var label = Text(slice.Share.ToString("P0", CultureInfo.CurrentCulture), Brushes.White, 12, true);
                var p = OnCircle(c, labelRadius, middle);
                dc.DrawText(label, new Point(p.X - label.Width / 2, p.Y - label.Height / 2));
            }
        }

        if (inner > 0)
        {
            var text = CenterText ?? Format(slices.Sum(s => s.Value));
            var size = Math.Max(12, Math.Min(26, inner * 0.5));
            var total = Text(text, foreground, size, true, inner * 1.7);
            dc.DrawText(total, new Point(center.X - total.Width / 2, center.Y - total.Height / 2));
        }
    }

    #endregion

    #region Legend and tooltip

    private void DrawLegend(DrawingContext dc, Frame frame, double width, double height, Brush foreground)
    {
        var (entries, size) = LegendLayout();
        if (entries.Count == 0 || size == 0) return;

        var rects = new List<Rect>();
        var texts = entries.Select(e => Text(e.Label, foreground, 12, false, 180)).ToList();
        double x, y;
        if (LegendPosition == ChartLegendPosition.Right)
        {
            x = width - size + 6;
            y = 12 + TitleHeight;
            for (var i = 0; i < entries.Count; i++)
            {
                rects.Add(new Rect(x, y, size - 10, 22));
                y += 24;
            }
        }
        else
        {
            var total = texts.Sum(t => t.Width + 34) - 14;
            x = Math.Max(10, (width - total) / 2);
            y = LegendPosition == ChartLegendPosition.Top ? 10 + TitleHeight + 2 : height - size + 2;
            for (var i = 0; i < entries.Count; i++)
            {
                rects.Add(new Rect(x, y, texts[i].Width + 22, 22));
                x += texts[i].Width + 34;
            }
        }

        for (var i = 0; i < entries.Count; i++)
        {
            var (_, brush, active, index, isSeries) = entries[i];
            var rect = rects[i];
            _legend.Add((rect, index, isSeries));
            dc.PushOpacity(active ? 1 : 0.4);
            dc.DrawRoundedRectangle(brush, null, new Rect(rect.Left, rect.Top + 6, 10, 10), 3, 3);
            dc.DrawText(texts[i], new Point(rect.Left + 16, rect.Top + (rect.Height - texts[i].Height) / 2));
            if (!active) dc.DrawLine(new Pen(foreground, 1), new Point(rect.Left + 16, rect.Top + 11), new Point(rect.Left + 16 + texts[i].Width, rect.Top + 11));
            dc.Pop();
        }
    }

    /// <summary>The lines of the tooltip for the category (or point, or slice) under the mouse.</summary>
    internal List<(Brush? Brush, string Text, bool Bold)> TooltipLines()
    {
        var lines = new List<(Brush?, string, bool)>();
        if (_hoverIndex < 0) return lines;

        if (IsPie)
        {
            var slice = Slices().FirstOrDefault(s => s.Index == _hoverIndex);
            if (slice.Value <= 0) return lines;
            var labels = CategoryLabels(_hoverIndex + 1);
            lines.Add((PaletteBrush(_hoverIndex), labels[_hoverIndex], true));
            lines.Add((null, $"{Format(slice.Value)}  ({slice.Share:P1})", false));
            return lines;
        }

        var items = Items();
        if (_frame?.Scatter == true)
        {
            var item = items.FirstOrDefault(i => i.Index == _hoverSeries);
            if (item == null || _hoverIndex >= item.Points.Count) return lines;
            var p = item.Points[_hoverIndex];
            lines.Add((item.Brush, item.Name, true));
            lines.Add((null, $"{Format(p.X)}, {Format(p.Y)}", false));
            return lines;
        }

        var category = CategoryLabels(_hoverIndex + 1)[_hoverIndex];
        lines.Add((null, category, true));
        foreach (var item in items)
        {
            if (_hoverIndex < item.Values.Count && !double.IsNaN(item.Values[_hoverIndex])) lines.Add((item.Brush, $"{item.Name}: {Format(item.Values[_hoverIndex])}", false));
        }
        return lines;
    }

    private void DrawTooltip(DrawingContext dc, Frame frame, Brush foreground)
    {
        var lines = TooltipLines();
        if (lines.Count == 0) return;

        var texts = lines.Select(l => Text(l.Text, foreground, 12, l.Bold)).ToList();
        var width = texts.Max(t => t.Width) + 32;
        var height = texts.Sum(t => t.Height + 3) + 12;
        var x = _mouse.X + 14;
        var y = _mouse.Y + 14;
        if (x + width > ActualWidth - 4) x = _mouse.X - width - 10;
        if (y + height > ActualHeight - 4) y = _mouse.Y - height - 10;
        x = Math.Max(4, x);
        y = Math.Max(4, y);

        dc.DrawRoundedRectangle(Background ?? Brushes.White, new Pen(BorderBrush ?? GridBrush, 1), new Rect(x, y, width, height), 6, 6);
        var top = y + 6;
        for (var i = 0; i < texts.Count; i++)
        {
            if (lines[i].Brush != null) dc.DrawEllipse(lines[i].Brush, null, new Point(x + 12, top + texts[i].Height / 2), 4, 4);
            dc.DrawText(texts[i], new Point(x + (lines[i].Brush != null ? 22 : 10), top));
            top += texts[i].Height + 3;
        }
    }

    #endregion

    #region Input

    /// <summary>Finds what is under the point: the category (or the slice, or the point of a scatter plot) and the series.</summary>
    internal (int Index, int Series) FindAt(Point point)
    {
        var frame = _frame;
        if (frame == null) return (-1, -1);

        if (IsPie)
        {
            var (center, radius, inner) = PieGeometry(frame);
            var dx = point.X - center.X;
            var dy = point.Y - center.Y;
            var distance = Math.Sqrt(dx * dx + dy * dy);
            if (distance > radius + 6 || distance < inner) return (-1, -1);
            var angle = Math.Atan2(dy, dx) * 180 / Math.PI;
            foreach (var slice in Slices())
            {
                var rel = (angle - slice.Start + 720) % 360;
                if (rel <= slice.Sweep) return (slice.Index, -1);
            }
            return (-1, -1);
        }

        if (!frame.Plot.Contains(point)) return (-1, -1);

        if (frame.Scatter)
        {
            var best = (Index: -1, Series: -1);
            var bestDistance = 14.0;
            foreach (var item in Items())
            {
                for (var p = 0; p < item.Points.Count; p++)
                {
                    var dx = XOfScatter(frame, item.Points[p].X) - point.X;
                    var dy = YOf(frame, item.Points[p].Y) - point.Y;
                    var d = Math.Sqrt(dx * dx + dy * dy);
                    if (d < bestDistance)
                    {
                        bestDistance = d;
                        best = (p, item.Index);
                    }
                }
            }
            return best;
        }

        var index = (int)Math.Floor((point.X - frame.Plot.Left) / CategoryWidth(frame));
        if (index < 0 || index >= frame.Count) return (-1, -1);

        // the series whose value is nearest to the pointer
        var nearest = -1;
        var nearestDistance = double.MaxValue;
        foreach (var item in Items())
        {
            if (index >= item.Values.Count || double.IsNaN(item.Values[index])) continue;
            var d = Math.Abs(YOf(frame, item.Values[index]) - point.Y);
            if (d < nearestDistance)
            {
                nearestDistance = d;
                nearest = item.Index;
            }
        }
        return (index, nearest);
    }

    /// <summary>The legend item under the point (position in the data, and whether it is a series or a slice).</summary>
    internal (int Index, bool IsSeries)? LegendAt(Point point)
    {
        foreach (var (rect, index, isSeries) in _legend)
        {
            if (rect.Contains(point)) return (index, isSeries);
        }
        return null;
    }

    internal void PointerMove(Point point)
    {
        _mouse = point;
        _hasMouse = true;
        var (index, series) = FindAt(point);
        _hoverIndex = index;
        _hoverSeries = series;
        Cursor = LegendAt(point) != null || index >= 0 ? Cursors.Hand : null;
        InvalidateVisual();
    }

    /// <summary>Handles a click: the legend shows or hides a series (or slice), the chart raises <see cref="PointClicked"/>.</summary>
    internal void PointerDown(Point point)
    {
        if (LegendAt(point) is { } legend)
        {
            if (legend.IsSeries && legend.Index < Series.Count) Series[legend.Index].IsVisible = !Series[legend.Index].IsVisible;
            else if (!_hiddenSlices.Remove(legend.Index)) _hiddenSlices.Add(legend.Index);
            InvalidateVisual();
            return;
        }

        var (index, series) = FindAt(point);
        if (index < 0) return;
        ChartSeries? source = null;
        double value;
        if (IsPie)
        {
            value = Slices().FirstOrDefault(s => s.Index == index).Value;
        }
        else
        {
            source = series >= 0 && series < Series.Count ? Series[series] : null;
            var item = Items().FirstOrDefault(i => i.Index == series);
            value = item == null ? double.NaN : _frame?.Scatter == true && index < item.Points.Count ? item.Points[index].Y : index < item.Values.Count ? item.Values[index] : double.NaN;
        }
        var category = _frame?.Scatter == true ? null : CategoryLabels(index + 1)[index];
        RaiseEvent(new ChartPointEventArgs(source, index, value, category) { RoutedEvent = PointClickedEvent });
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        PointerMove(e.GetPosition(this));
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _hasMouse = false;
        _hoverIndex = -1;
        _hoverSeries = -1;
        Cursor = null;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        PointerDown(e.GetPosition(this));
    }

    #endregion
}
