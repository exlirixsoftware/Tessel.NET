using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Tessel.NET.Controls;

/// <summary>
/// A tool panel that floats above the content of a <see cref="FloatingPanelHost"/> inside the window (not a window of its own): a title bar to drag,
/// edges and corners to resize, buttons to minimize, maximize, pin and close. Panels are brought to the front when they are clicked.
/// <code>&lt;tessel:FloatingPanel Title="Inspector" Glyph="&amp;#xE713;" X="24" Y="24" Width="280" Height="360"&gt;...&lt;/tessel:FloatingPanel&gt;</code>
/// </summary>
[TemplatePart(Name = "PART_Header", Type = typeof(Thumb))]
[TemplatePart(Name = "PART_CloseButton", Type = typeof(ButtonBase))]
[TemplatePart(Name = "PART_MinimizeButton", Type = typeof(ButtonBase))]
[TemplatePart(Name = "PART_MaximizeButton", Type = typeof(ButtonBase))]
[TemplatePart(Name = "PART_PinButton", Type = typeof(ButtonBase))]
public class FloatingPanel : ContentControl
{
    private static readonly string[] ResizeEdges = ["N", "S", "E", "W", "NE", "NW", "SE", "SW"];

    private readonly List<(Thumb Thumb, DragDeltaEventHandler Delta, DragStartedEventHandler Started)> _thumbHandlers = [];
    private Thumb? _header;
    private double _dragTotalX;
    private double _dragTotalY;
    private double _dragStartX;
    private double _dragStartY;
    private (double Width, double Height)? _restoreSize;
    private bool _changingState;

    static FloatingPanel()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(FloatingPanel), new FrameworkPropertyMetadata(typeof(FloatingPanel)));
        FocusableProperty.OverrideMetadata(typeof(FloatingPanel), new FrameworkPropertyMetadata(false));
    }

    public FloatingPanel()
    {
        GotKeyboardFocus += (_, _) => Host?.Activate(this);
    }

    private static DependencyProperty Register<T>(string name, T defaultValue, FrameworkPropertyMetadataOptions options = FrameworkPropertyMetadataOptions.None, PropertyChangedCallback? changed = null) =>
        DependencyProperty.Register(name, typeof(T), typeof(FloatingPanel), new FrameworkPropertyMetadata(defaultValue, options, changed));

    public static readonly DependencyProperty TitleProperty = Register("Title", string.Empty);

    public static readonly DependencyProperty GlyphProperty = Register<string?>("Glyph", null);

    public static readonly DependencyProperty HeaderContentProperty = Register<object?>("HeaderContent", null);

    public static readonly DependencyProperty XProperty = Register("X", 0.0, FrameworkPropertyMetadataOptions.AffectsParentArrange, (d, _) => ((FloatingPanel)d).OnLocationChanged());

    public static readonly DependencyProperty YProperty = Register("Y", 0.0, FrameworkPropertyMetadataOptions.AffectsParentArrange, (d, _) => ((FloatingPanel)d).OnLocationChanged());

    public static readonly DependencyProperty IsOpenProperty = Register("IsOpen", true, FrameworkPropertyMetadataOptions.AffectsParentMeasure | FrameworkPropertyMetadataOptions.AffectsParentArrange, (d, e) => ((FloatingPanel)d).OnIsOpenChanged((bool)e.NewValue));

    public static readonly DependencyProperty IsMinimizedProperty = Register("IsMinimized", false, FrameworkPropertyMetadataOptions.AffectsParentMeasure | FrameworkPropertyMetadataOptions.AffectsParentArrange, (d, e) => ((FloatingPanel)d).OnStateChanged());

    public static readonly DependencyProperty IsMaximizedProperty = Register("IsMaximized", false, FrameworkPropertyMetadataOptions.AffectsParentMeasure | FrameworkPropertyMetadataOptions.AffectsParentArrange, (d, e) => ((FloatingPanel)d).OnStateChanged());

    public static readonly DependencyProperty IsPinnedProperty = Register("IsPinned", false, FrameworkPropertyMetadataOptions.None, (d, _) => ((FloatingPanel)d).Host?.UpdateOrder());

    public static readonly DependencyProperty CanCloseProperty = Register("CanClose", true);

    public static readonly DependencyProperty CanMinimizeProperty = Register("CanMinimize", true);

    public static readonly DependencyProperty CanMaximizeProperty = Register("CanMaximize", false);

    public static readonly DependencyProperty CanPinProperty = Register("CanPin", false);

    public static readonly DependencyProperty CanMoveProperty = Register("CanMove", true);

    public static readonly DependencyProperty CanResizeProperty = Register("CanResize", true);

    public static readonly DependencyProperty PanelIdProperty = Register<string?>("PanelId", null);

    private static readonly DependencyPropertyKey IsActivePropertyKey = DependencyProperty.RegisterReadOnly(
        "IsActive", typeof(bool), typeof(FloatingPanel), new PropertyMetadata(false));

    public static readonly DependencyProperty IsActiveProperty = IsActivePropertyKey.DependencyProperty;

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    /// <summary>A character of the icon font shown before the title.</summary>
    public string? Glyph
    {
        get => (string?)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    /// <summary>Anything shown in the title bar before the window buttons (a small toolbar, a search box).</summary>
    public object? HeaderContent
    {
        get => GetValue(HeaderContentProperty);
        set => SetValue(HeaderContentProperty, value);
    }

    /// <summary>The distance from the left edge of the host.</summary>
    public double X
    {
        get => (double)GetValue(XProperty);
        set => SetValue(XProperty, value);
    }

    /// <summary>The distance from the top edge of the host.</summary>
    public double Y
    {
        get => (double)GetValue(YProperty);
        set => SetValue(YProperty, value);
    }

    /// <summary>False hides the panel (its place and size are kept); <see cref="Close"/> asks first.</summary>
    public bool IsOpen
    {
        get => (bool)GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    /// <summary>Shows only the title bar. The height comes back when the panel is restored.</summary>
    public bool IsMinimized
    {
        get => (bool)GetValue(IsMinimizedProperty);
        set => SetValue(IsMinimizedProperty, value);
    }

    /// <summary>Fills the host. The size comes back when the panel is restored.</summary>
    public bool IsMaximized
    {
        get => (bool)GetValue(IsMaximizedProperty);
        set => SetValue(IsMaximizedProperty, value);
    }

    /// <summary>A pinned panel stays above the panels that are not pinned.</summary>
    public bool IsPinned
    {
        get => (bool)GetValue(IsPinnedProperty);
        set => SetValue(IsPinnedProperty, value);
    }

    public bool CanClose
    {
        get => (bool)GetValue(CanCloseProperty);
        set => SetValue(CanCloseProperty, value);
    }

    public bool CanMinimize
    {
        get => (bool)GetValue(CanMinimizeProperty);
        set => SetValue(CanMinimizeProperty, value);
    }

    public bool CanMaximize
    {
        get => (bool)GetValue(CanMaximizeProperty);
        set => SetValue(CanMaximizeProperty, value);
    }

    /// <summary>Shows a pin button that keeps the panel on top.</summary>
    public bool CanPin
    {
        get => (bool)GetValue(CanPinProperty);
        set => SetValue(CanPinProperty, value);
    }

    public bool CanMove
    {
        get => (bool)GetValue(CanMoveProperty);
        set => SetValue(CanMoveProperty, value);
    }

    public bool CanResize
    {
        get => (bool)GetValue(CanResizeProperty);
        set => SetValue(CanResizeProperty, value);
    }

    /// <summary>Names the panel in a saved layout; without it the <c>Name</c> or the title is used.</summary>
    public string? PanelId
    {
        get => (string?)GetValue(PanelIdProperty);
        set => SetValue(PanelIdProperty, value);
    }

    /// <summary>True for the panel that was clicked or opened last (the one in front of the unpinned panels).</summary>
    public bool IsActive => (bool)GetValue(IsActiveProperty);

    /// <summary>The host the panel is in, or null.</summary>
    public FloatingPanelHost? Host => Parent as FloatingPanelHost;

    /// <summary>Raised when the panel becomes the active one.</summary>
    public event EventHandler? Activated;

    /// <summary>Raised before the panel closes; set <see cref="CancelEventArgs.Cancel"/> to keep it open.</summary>
    public event CancelEventHandler? Closing;

    public event EventHandler? Closed;

    /// <summary>Raised when <see cref="X"/> or <see cref="Y"/> changes.</summary>
    public event EventHandler? LocationChanged;

    /// <summary>Raised when the panel is minimized, maximized or restored.</summary>
    public event EventHandler? StateChanged;

    internal string Key => PanelId ?? (string.IsNullOrEmpty(Name) ? Title : Name);

    internal void SetActive(bool active)
    {
        if (IsActive == active) return;
        SetValue(IsActivePropertyKey, active);
        if (active) Activated?.Invoke(this, EventArgs.Empty);
    }

    // ---------------------------------------------------------------------------------------------------------------- state

    private void OnLocationChanged() => LocationChanged?.Invoke(this, EventArgs.Empty);

    private void OnIsOpenChanged(bool open)
    {
        Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (open) Host?.Activate(this);
        else
        {
            if (IsActive) Host?.ActivateNext(this);
            Closed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Asks the panel to close (see <see cref="Closing"/>). Returns false when it stayed open.</summary>
    public bool Close()
    {
        if (!IsOpen) return true;
        var args = new CancelEventArgs();
        Closing?.Invoke(this, args);
        if (args.Cancel) return false;
        IsOpen = false;
        return true;
    }

    /// <summary>Brings the panel to the front and makes it the active one.</summary>
    public void Activate() => Host?.Activate(this);

    /// <summary>Takes the panel out of the minimized or maximized state.</summary>
    public void Restore()
    {
        IsMaximized = false;
        IsMinimized = false;
    }

    private void OnStateChanged()
    {
        if (_changingState) return;
        _changingState = true;
        try
        {
            if (!IsMinimized && !IsMaximized)
            {
                if (_restoreSize is { } saved)
                {
                    _restoreSize = null;
                    Width = saved.Width;
                    Height = saved.Height;
                }
            }
            else
            {
                // the size of the normal state is kept; a minimized panel keeps its width and shows only the title bar, a maximized one fills the host
                _restoreSize ??= (Width, Height);
                if (IsMaximized)
                {
                    ClearValue(WidthProperty);
                    ClearValue(HeightProperty);
                }
                else
                {
                    Width = _restoreSize.Value.Width;
                    ClearValue(HeightProperty);
                }
            }
        }
        finally
        {
            _changingState = false;
        }
        StateChanged?.Invoke(this, EventArgs.Empty);
        Host?.UpdateOrder();
    }

    /// <summary>The size the panel has when it is neither minimized nor maximized.</summary>
    internal (double Width, double Height) NormalSize => _restoreSize ?? (Width, Height);

    internal void SetNormalSize(double width, double height)
    {
        if (_restoreSize != null) _restoreSize = (width, height);
        else
        {
            Width = width;
            Height = height;
        }
    }

    // ---------------------------------------------------------------------------------------------------------------- template

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        foreach (var (thumb, delta, started) in _thumbHandlers)
        {
            thumb.DragDelta -= delta;
            thumb.DragStarted -= started;
        }
        _thumbHandlers.Clear();
        if (_header != null)
        {
            _header.DragStarted -= OnHeaderDragStarted;
            _header.DragDelta -= OnHeaderDragDelta;
            _header.PreviewMouseLeftButtonDown -= OnHeaderMouseDown;
        }

        _header = GetTemplateChild("PART_Header") as Thumb;
        if (_header != null)
        {
            _header.DragStarted += OnHeaderDragStarted;
            _header.DragDelta += OnHeaderDragDelta;
            _header.PreviewMouseLeftButtonDown += OnHeaderMouseDown;
        }
        foreach (var edge in ResizeEdges)
        {
            if (GetTemplateChild("PART_Resize" + edge) is not Thumb thumb) continue;
            var captured = edge;
            DragDeltaEventHandler delta = (_, e) => Resize(captured, e);
            DragStartedEventHandler started = (_, _) => Host?.Activate(this);
            thumb.DragDelta += delta;
            thumb.DragStarted += started;
            _thumbHandlers.Add((thumb, delta, started));
        }
        Hook("PART_CloseButton", () => Close());
        Hook("PART_MinimizeButton", () => IsMinimized = !IsMinimized);
        Hook("PART_MaximizeButton", () => IsMaximized = !IsMaximized);
        Hook("PART_PinButton", () => IsPinned = !IsPinned);
    }

    private readonly Dictionary<string, RoutedEventHandler> _buttonHandlers = [];

    private void Hook(string name, Action action)
    {
        if (GetTemplateChild(name) is not ButtonBase button) return;
        if (_buttonHandlers.TryGetValue(name, out var old)) button.Click -= old;
        RoutedEventHandler handler = (_, _) => action();
        _buttonHandlers[name] = handler;
        button.Click += handler;
    }

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseDown(e);
        Host?.Activate(this);
    }

    // ---------------------------------------------------------------------------------------------------------------- moving and resizing

    private void OnHeaderMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2) return;
        if (CanMinimize && !IsMaximized) IsMinimized = !IsMinimized;
        else if (CanMaximize) IsMaximized = !IsMaximized;
        e.Handled = true;
    }

    private void OnHeaderDragStarted(object sender, DragStartedEventArgs e)
    {
        Host?.Activate(this);
        _dragTotalX = 0;
        _dragTotalY = 0;
        _dragStartX = X;
        _dragStartY = Y;
    }

    private void OnHeaderDragDelta(object sender, DragDeltaEventArgs e)
    {
        if (!CanMove || IsMaximized) return;
        _dragTotalX += e.HorizontalChange;
        _dragTotalY += e.VerticalChange;
        var x = _dragStartX + _dragTotalX;
        var y = _dragStartY + _dragTotalY;
        if (Host is { } host) (x, y) = host.ConstrainPosition(this, x, y, true);
        X = x;
        Y = y;
    }

    private void Resize(string edge, DragDeltaEventArgs e)
    {
        if (!CanResize || IsMaximized) return;
        var width = double.IsNaN(Width) ? ActualWidth : Width;
        var height = double.IsNaN(Height) ? ActualHeight : Height;
        var newWidth = width;
        var newHeight = height;
        var x = X;
        var y = Y;
        var host = Host;
        if (edge.Contains('E')) newWidth = width + e.HorizontalChange;
        if (edge.Contains('W')) newWidth = width - e.HorizontalChange;
        if (!IsMinimized)
        {
            if (edge.Contains('S')) newHeight = height + e.VerticalChange;
            if (edge.Contains('N')) newHeight = height - e.VerticalChange;
        }
        newWidth = Math.Clamp(newWidth, Math.Max(MinWidth, 40), double.IsInfinity(MaxWidth) ? double.MaxValue : MaxWidth);
        newHeight = Math.Clamp(newHeight, Math.Max(MinHeight, 80), double.IsInfinity(MaxHeight) ? double.MaxValue : MaxHeight);
        if (edge.Contains('W')) x = X + (width - newWidth);
        if (edge.Contains('N') && !IsMinimized) y = Y + (height - newHeight);

        if (host is { KeepPanelsInside: true } && host.ActualWidth > 0)
        {
            if (edge.Contains('E')) newWidth = Math.Min(newWidth, Math.Max(MinWidth, host.ActualWidth - x));
            if (edge.Contains('S') && !IsMinimized) newHeight = Math.Min(newHeight, Math.Max(MinHeight, host.ActualHeight - y));
            if (edge.Contains('W') && x < 0)
            {
                newWidth += x;
                x = 0;
            }
            if (edge.Contains('N') && !IsMinimized && y < 0)
            {
                newHeight += y;
                y = 0;
            }
        }
        if (edge.Contains('E') || edge.Contains('W')) Width = newWidth;
        if (!IsMinimized && (edge.Contains('N') || edge.Contains('S'))) Height = newHeight;
        if (edge.Contains('W')) X = x;
        if (edge.Contains('N') && !IsMinimized) Y = y;
    }
}

/// <summary>
/// The area <see cref="FloatingPanel"/>s float in. A child that is not a panel (a viewport, a canvas, an editor) fills the host and stays behind the
/// panels. Panels keep inside the host, snap to its edges and to each other, come to the front when clicked, and can be cascaded, tiled, saved and restored.
/// <code>&lt;tessel:FloatingPanelHost&gt;&lt;Grid x:Name="Viewport" /&gt;&lt;tessel:FloatingPanel Title="Log" ... /&gt;&lt;/tessel:FloatingPanelHost&gt;</code>
/// </summary>
public class FloatingPanelHost : Panel
{
    private const double MinVisible = 60;
    private const double HeaderHeight = 36;

    private readonly List<FloatingPanel> _order = [];

    public static readonly DependencyProperty SnapToEdgesProperty = DependencyProperty.Register(
        nameof(SnapToEdges), typeof(bool), typeof(FloatingPanelHost), new PropertyMetadata(true));

    public static readonly DependencyProperty SnapDistanceProperty = DependencyProperty.Register(
        nameof(SnapDistance), typeof(double), typeof(FloatingPanelHost), new PropertyMetadata(10.0));

    public static readonly DependencyProperty KeepPanelsInsideProperty = DependencyProperty.Register(
        nameof(KeepPanelsInside), typeof(bool), typeof(FloatingPanelHost), new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsArrange));

    /// <summary>Panels snap to the edges of the host and to the edges of other panels while they are dragged.</summary>
    public bool SnapToEdges
    {
        get => (bool)GetValue(SnapToEdgesProperty);
        set => SetValue(SnapToEdgesProperty, value);
    }

    /// <summary>How close an edge must be to snap (in pixels).</summary>
    public double SnapDistance
    {
        get => (double)GetValue(SnapDistanceProperty);
        set => SetValue(SnapDistanceProperty, value);
    }

    /// <summary>Keeps the title bar of every panel inside the host, so a panel can never be lost outside it.</summary>
    public bool KeepPanelsInside
    {
        get => (bool)GetValue(KeepPanelsInsideProperty);
        set => SetValue(KeepPanelsInsideProperty, value);
    }

    public IEnumerable<FloatingPanel> Panels => InternalChildren.OfType<FloatingPanel>();

    /// <summary>The panels from the back to the front (pinned panels last).</summary>
    public IReadOnlyList<FloatingPanel> PanelsInOrder => _order;

    public FloatingPanel? ActivePanel { get; private set; }

    /// <summary>Raised when another panel becomes the active one.</summary>
    public event EventHandler? ActivePanelChanged;

    protected override void OnVisualChildrenChanged(DependencyObject visualAdded, DependencyObject visualRemoved)
    {
        base.OnVisualChildrenChanged(visualAdded, visualRemoved);
        if (visualRemoved is FloatingPanel removed)
        {
            _order.Remove(removed);
            if (ActivePanel == removed) ActivateNext(removed);
        }
        if (visualAdded is FloatingPanel added)
        {
            _order.Add(added);
            UpdateOrder();
            if (added.IsOpen && ActivePanel == null) Activate(added);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------- order

    /// <summary>Brings a panel to the front of the panels that are not pinned and makes it the active one.</summary>
    public void Activate(FloatingPanel panel)
    {
        if (!_order.Contains(panel)) return;
        _order.Remove(panel);
        _order.Add(panel);
        UpdateOrder();
        if (ActivePanel == panel) return;
        var old = ActivePanel;
        ActivePanel = panel;
        old?.SetActive(false);
        panel.SetActive(true);
        ActivePanelChanged?.Invoke(this, EventArgs.Empty);
    }

    internal void ActivateNext(FloatingPanel closing)
    {
        var next = _order.LastOrDefault(p => p != closing && p.IsOpen);
        if (next != null) Activate(next);
        else if (ActivePanel == closing)
        {
            closing.SetActive(false);
            ActivePanel = null;
            ActivePanelChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    internal void UpdateOrder()
    {
        var ordered = _order.Where(p => !p.IsPinned).Concat(_order.Where(p => p.IsPinned)).ToList();
        for (var i = 0; i < ordered.Count; i++) SetZIndex(ordered[i], i + 1);
    }

    /// <summary>Opens a panel (adding it to the host when it is not in it) and brings it to the front.</summary>
    public void Show(FloatingPanel panel)
    {
        if (!Children.Contains(panel)) Children.Add(panel);
        panel.IsOpen = true;
        Activate(panel);
    }

    // ---------------------------------------------------------------------------------------------------------------- layout

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (UIElement child in InternalChildren)
        {
            if (child is FloatingPanel) child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            else child.Measure(availableSize);
        }
        return new Size(double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width, double.IsInfinity(availableSize.Height) ? 0 : availableSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (UIElement child in InternalChildren)
        {
            if (child is not FloatingPanel panel)
            {
                child.Arrange(new Rect(finalSize));
                continue;
            }
            if (!panel.IsOpen) continue;
            if (panel.IsMaximized)
            {
                panel.Arrange(new Rect(finalSize));
                continue;
            }
            var size = panel.DesiredSize;
            var x = panel.X;
            var y = panel.Y;
            if (KeepPanelsInside)
            {
                x = Math.Clamp(x, -(size.Width - MinVisible), Math.Max(-(size.Width - MinVisible), finalSize.Width - MinVisible));
                y = Math.Clamp(y, 0, Math.Max(0, finalSize.Height - HeaderHeight));
            }
            panel.Arrange(new Rect(new Point(x, y), size));
        }
        return finalSize;
    }

    /// <summary>
    /// Applies the rules of the host to a position a panel is dragged to: it stays inside, and when <paramref name="snap"/> is set it snaps to the edges
    /// of the host and of the other open panels.
    /// </summary>
    internal (double X, double Y) ConstrainPosition(FloatingPanel panel, double x, double y, bool snap)
    {
        var width = panel.ActualWidth;
        var height = panel.ActualHeight;
        if (snap && SnapToEdges)
        {
            var xs = new List<double> { 0, ActualWidth };
            var ys = new List<double> { 0, ActualHeight };
            foreach (var other in Panels)
            {
                if (other == panel || !other.IsOpen || other.IsMaximized) continue;
                xs.Add(other.X);
                xs.Add(other.X + other.ActualWidth);
                ys.Add(other.Y);
                ys.Add(other.Y + other.ActualHeight);
            }
            x = SnapAxis(x, width, xs);
            y = SnapAxis(y, height, ys);
        }
        if (KeepPanelsInside && ActualWidth > 0)
        {
            x = Math.Clamp(x, -(width - MinVisible), Math.Max(-(width - MinVisible), ActualWidth - MinVisible));
            y = Math.Clamp(y, 0, Math.Max(0, ActualHeight - HeaderHeight));
        }
        return (x, y);
    }

    private double SnapAxis(double start, double length, List<double> lines)
    {
        var best = double.MaxValue;
        var shift = 0.0;
        foreach (var line in lines)
        {
            foreach (var edge in new[] { start, start + length })
            {
                var difference = line - edge;
                if (Math.Abs(difference) < SnapDistance && Math.Abs(difference) < Math.Abs(best))
                {
                    best = difference;
                    shift = difference;
                }
            }
        }
        return best == double.MaxValue ? start : start + shift;
    }

    // ---------------------------------------------------------------------------------------------------------------- arranging

    /// <summary>Puts the open panels in a staircase from the top left corner.</summary>
    public void Cascade(double step = 32)
    {
        var index = 0;
        foreach (var panel in _order.Where(p => p.IsOpen).ToList())
        {
            panel.Restore();
            var offset = 16 + index * step;
            if (ActualHeight > 0 && offset + 120 > ActualHeight) index = 0;
            offset = 16 + index * step;
            panel.X = offset;
            panel.Y = offset;
            index++;
        }
    }

    /// <summary>Spreads the open panels over the host in a grid.</summary>
    public void Tile(double gap = 8)
    {
        var open = _order.Where(p => p.IsOpen).ToList();
        if (open.Count == 0 || ActualWidth <= 0 || ActualHeight <= 0) return;
        var columns = (int)Math.Ceiling(Math.Sqrt(open.Count));
        var rows = (int)Math.Ceiling(open.Count / (double)columns);
        var width = (ActualWidth - gap * (columns + 1)) / columns;
        var height = (ActualHeight - gap * (rows + 1)) / rows;
        for (var i = 0; i < open.Count; i++)
        {
            var panel = open[i];
            panel.Restore();
            panel.X = gap + i % columns * (width + gap);
            panel.Y = gap + i / columns * (height + gap);
            panel.Width = Math.Max(panel.MinWidth, width);
            panel.Height = Math.Max(panel.MinHeight, height);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------- layout text

    /// <summary>The place, size, state and order of the panels as text; <see cref="RestoreLayout"/> reads it back. Panels are found by <see cref="FloatingPanel.PanelId"/>, name or title.</summary>
    public string SaveLayout()
    {
        string Number(double value) => double.IsNaN(value) ? "auto" : value.ToString("0.###", CultureInfo.InvariantCulture);
        return string.Join(";", _order.Select(p =>
        {
            var (width, height) = p.NormalSize;
            return string.Join("|", Uri.EscapeDataString(p.Key), Number(p.X), Number(p.Y), Number(width), Number(height),
                p.IsOpen ? 1 : 0, p.IsMinimized ? 1 : 0, p.IsMaximized ? 1 : 0, p.IsPinned ? 1 : 0);
        }));
    }

    /// <summary>Applies a layout from <see cref="SaveLayout"/>; panels that are not in it stay as they are.</summary>
    public void RestoreLayout(string layout)
    {
        if (string.IsNullOrWhiteSpace(layout)) return;
        double Parse(string text) => text == "auto" ? double.NaN : double.Parse(text, CultureInfo.InvariantCulture);
        var order = new List<FloatingPanel>();
        foreach (var entry in layout.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = entry.Split('|');
            if (parts.Length < 9) continue;
            var panel = Panels.FirstOrDefault(p => p.Key == Uri.UnescapeDataString(parts[0]));
            if (panel == null) continue;
            try
            {
                panel.Restore();
                panel.X = Parse(parts[1]);
                panel.Y = Parse(parts[2]);
                panel.Width = Parse(parts[3]);
                panel.Height = Parse(parts[4]);
                panel.IsOpen = parts[5] == "1";
                panel.IsPinned = parts[8] == "1";
                panel.IsMinimized = parts[6] == "1";
                panel.IsMaximized = parts[7] == "1";
                order.Add(panel);
            }
            catch (FormatException)
            {
            }
        }
        foreach (var panel in order)
        {
            _order.Remove(panel);
            _order.Add(panel);
        }
        UpdateOrder();
        var top = _order.LastOrDefault(p => p.IsOpen);
        if (top != null) Activate(top);
    }
}
