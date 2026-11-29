using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Tessel.NET.Controls;

/// <summary>How a <see cref="Chart"/> (or one of its series) is drawn.</summary>
public enum ChartKind
{
    /// <summary>A line through the values of each series.</summary>
    Line,

    /// <summary>A line with the area below it filled.</summary>
    Area,

    /// <summary>Columns, the series side by side in each category.</summary>
    Bar,

    /// <summary>Columns, the series stacked on top of each other.</summary>
    StackedBar,

    /// <summary>Points at (x, y) positions: use <see cref="ChartSeries.Points"/>.</summary>
    Scatter,

    /// <summary>The values of the first series as slices of a pie.</summary>
    Pie,

    /// <summary>A pie with a hole, with the total in the middle.</summary>
    Donut,
}

/// <summary>Where the legend of a <see cref="Chart"/> is.</summary>
public enum ChartLegendPosition
{
    Top,
    Bottom,
    Right,
}

/// <summary>
/// The data of one line, set of columns or group of points in a <see cref="Chart"/>. <see cref="Values"/> are the numbers for the
/// categories of the chart (an observable collection updates the chart as it changes); <see cref="Points"/> are the positions of a scatter
/// plot. A series can use a <see cref="Kind"/> of its own, so columns and a line can share one chart. The brush can be a theme resource.
/// </summary>
public sealed class ChartSeries : Freezable
{
    private INotifyCollectionChanged? _observedValues;
    private INotifyCollectionChanged? _observedPoints;

    public static readonly DependencyProperty NameProperty = DependencyProperty.Register(
        nameof(Name), typeof(string), typeof(ChartSeries), new PropertyMetadata(null));

    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values), typeof(IEnumerable), typeof(ChartSeries), new PropertyMetadata(null, (d, e) => ((ChartSeries)d).Watch(ref ((ChartSeries)d)._observedValues, e.NewValue)));

    public static readonly DependencyProperty PointsProperty = DependencyProperty.Register(
        nameof(Points), typeof(IEnumerable<Point>), typeof(ChartSeries), new PropertyMetadata(null, (d, e) => ((ChartSeries)d).Watch(ref ((ChartSeries)d)._observedPoints, e.NewValue)));

    public static readonly DependencyProperty BrushProperty = DependencyProperty.Register(
        nameof(Brush), typeof(Brush), typeof(ChartSeries), new PropertyMetadata(null));

    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(ChartKind?), typeof(ChartSeries), new PropertyMetadata(null));

    public static readonly DependencyProperty IsVisibleProperty = DependencyProperty.Register(
        nameof(IsVisible), typeof(bool), typeof(ChartSeries), new PropertyMetadata(true));

    /// <summary>The name in the legend and the tooltip.</summary>
    public string? Name
    {
        get => (string?)GetValue(NameProperty);
        set => SetValue(NameProperty, value);
    }

    /// <summary>One number per category (null or NaN leaves a gap).</summary>
    public IEnumerable? Values
    {
        get => (IEnumerable?)GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    /// <summary>The positions of a scatter plot.</summary>
    public IEnumerable<Point>? Points
    {
        get => (IEnumerable<Point>?)GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    /// <summary>The color (null takes the next color of the chart's palette).</summary>
    public Brush? Brush
    {
        get => (Brush?)GetValue(BrushProperty);
        set => SetValue(BrushProperty, value);
    }

    /// <summary>Draws this series in its own way (null uses the kind of the chart): a line over columns, for example.</summary>
    public ChartKind? Kind
    {
        get => (ChartKind?)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    /// <summary>False hides the series (clicking its name in the legend does this).</summary>
    public bool IsVisible
    {
        get => (bool)GetValue(IsVisibleProperty);
        set => SetValue(IsVisibleProperty, value);
    }

    private void Watch(ref INotifyCollectionChanged? field, object? value)
    {
        if (field != null) field.CollectionChanged -= OnCollectionChanged;
        field = value as INotifyCollectionChanged;
        if (field != null) field.CollectionChanged += OnCollectionChanged;
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        // tells the chart (through Changed) that the numbers changed
        WritePreamble();
        WritePostscript();
    }

    /// <summary>The values as numbers; null and anything that is not a number become NaN.</summary>
    internal List<double> Numbers()
    {
        var list = new List<double>();
        if (Values == null) return list;
        foreach (var item in Values)
        {
            if (item == null)
            {
                list.Add(double.NaN);
                continue;
            }
            try
            {
                var number = Convert.ToDouble(item, CultureInfo.InvariantCulture);
                list.Add(double.IsInfinity(number) ? double.NaN : number);
            }
            catch (Exception ex) when (ex is InvalidCastException or FormatException or OverflowException)
            {
                list.Add(double.NaN);
            }
        }
        return list;
    }

    protected override Freezable CreateInstanceCore() => new ChartSeries();

    public override string ToString() => Name ?? "Series";
}
