using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Tessel.NET.Controls;

/// <summary>Draws a <see cref="NodeEditor"/> and handles its mouse and keyboard.</summary>
internal sealed class NodeGraphSurface : FrameworkElement
{
    private const double HeaderHeight = 28;
    private const double RowHeight = 22;
    private const double PortRadius = 5;
    private const double MinNodeWidth = 150;
    private const double CommentTitleHeight = 26;
    private const double MinimapWidth = 200;
    private const double MinimapHeight = 140;

    private enum Mode
    {
        None,
        Pan,
        DragNodes,
        DragComment,
        ResizeComment,
        Box,
        Connect,
        Minimap,
    }

    private sealed class NodeLayout
    {
        public int Stamp;
        public double Width;
        public double Height;
        public readonly Dictionary<GraphPort, double> PortY = [];
        public readonly Dictionary<GraphPort, Rect> ValueBoxes = [];
        public readonly List<GraphPort> Inputs = [];
        public readonly List<GraphPort> Outputs = [];
        public Rect ContentRect;
    }

    private readonly NodeEditor _ed;
    private readonly TextBox _valueEditor = new();
    private readonly DispatcherTimer _hoverTimer = new() { Interval = TimeSpan.FromMilliseconds(450) };
    private readonly Dictionary<(string Text, bool Bold, Brush? Brush), FormattedText> _texts = [];
    private readonly List<GraphNode> _visibleNodes = [];

    private int _stamp = 1;
    private Typeface _typeface = new("Segoe UI");
    private Mode _mode;
    private Point _lastMouse;
    private Point _panStart;
    private Point _panOffsetStart;
    private bool _panned;
    private bool _rightDown;

    private List<GraphNode> _dragNodes = [];
    private Dictionary<GraphNode, Point> _dragOld = [];
    private Point _dragStartGraph;
    private Point _dragPrimaryStart;
    private GraphNode? _dragPrimary;
    private GraphComment? _dragComment;
    private Rect _dragCommentOld;
    private bool _dragMoved;
    private bool _dragCtrlToggle;

    private Point _boxStart;
    private Rect _boxRect;
    private bool _boxAdd;

    private GraphPort? _connectFrom;
    private GraphConnection? _pickedConnection;
    private Point _connectEnd;

    private GraphPort? _hoverPort;
    private GraphNode? _hoverNode;
    private GraphConnection? _hoverConnection;
    private Point _hoverPoint;

    private GraphPort? _editingPort;

    public NodeGraphSurface(NodeEditor editor)
    {
        _ed = editor;
        Focusable = true;
        ClipToBounds = true;
        FocusVisualStyle = null;
        SnapsToDevicePixels = false;
        _valueEditor.Visibility = Visibility.Collapsed;
        _valueEditor.Padding = new Thickness(3, 0, 3, 0);
        _valueEditor.VerticalContentAlignment = VerticalAlignment.Center;
        AddVisualChild(_valueEditor);
        AddLogicalChild(_valueEditor);
        _valueEditor.PreviewKeyDown += OnValueEditorKey;
        _valueEditor.LostKeyboardFocus += (_, _) => CommitValue(true);
        _hoverTimer.Tick += (_, _) =>
        {
            _hoverTimer.Stop();
            ShowTip();
        };
        Cursor = Cursors.Arrow;
    }

    private readonly Dictionary<GraphNode, FrameworkElement> _hosted = [];
    private readonly List<FrameworkElement> _hostedList = [];
    private readonly List<(Rect Bounds, int Depth)> _crumbs = [];

    protected override int VisualChildrenCount => 1 + _hostedList.Count;

    protected override Visual GetVisualChild(int index) => index == 0 ? _valueEditor : _hostedList[index - 1];

    protected override Size MeasureOverride(Size availableSize)
    {
        _valueEditor.Measure(new Size(200, 40));
        var size = new Size(double.IsInfinity(availableSize.Width) ? 300 : availableSize.Width, double.IsInfinity(availableSize.Height) ? 200 : availableSize.Height);
        SyncHosted(size);
        foreach (var element in _hostedList) element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return size;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _valueEditor.Arrange(_valueEditorRect);
        if (_hosted.Count > 0)
        {
            var order = NodesInDrawOrder(finalSize);
            foreach (var (node, element) in _hosted)
            {
                var layout = LayoutOf(node);
                var origin = new Point(node.X + layout.ContentRect.X, node.Y + layout.ContentRect.Y);
                var desired = element.DesiredSize;
                element.RenderTransformOrigin = new Point(0, 0);
                element.RenderTransform = new ScaleTransform(Zoom, Zoom);
                element.Arrange(new Rect(ToScreen(origin), desired));
                element.Clip = ClipFor(node, new Rect(origin, desired), order);
            }
        }
        return finalSize;
    }

    private List<GraphNode> NodesInDrawOrder(Size size)
    {
        var graph = Graph;
        var list = new List<GraphNode>();
        if (graph == null) return list;
        var visible = new Rect(-Offset.X / Zoom, -Offset.Y / Zoom, size.Width / Zoom, size.Height / Zoom);
        visible.Inflate(40, 40);
        foreach (var node in graph.Nodes)
        {
            if (!_ed.IsSelected(node) && BoundsOf(node).IntersectsWith(visible)) list.Add(node);
        }
        foreach (var node in graph.Nodes)
        {
            if (_ed.IsSelected(node) && BoundsOf(node).IntersectsWith(visible)) list.Add(node);
        }
        return list;
    }

    /// <summary>The part of the content that is not covered by nodes drawn after (above) its own node.</summary>
    private Geometry? ClipFor(GraphNode node, Rect contentBounds, List<GraphNode> order)
    {
        var index = order.IndexOf(node);
        if (index < 0) return null;
        Geometry? clip = null;
        for (var i = index + 1; i < order.Count; i++)
        {
            var other = BoundsOf(order[i]);
            if (!other.IntersectsWith(contentBounds)) continue;
            clip ??= new RectangleGeometry(new Rect(0, 0, contentBounds.Width, contentBounds.Height));
            clip = new CombinedGeometry(GeometryCombineMode.Exclude, clip, new RectangleGeometry(new Rect(other.X - contentBounds.X, other.Y - contentBounds.Y, other.Width, other.Height)));
        }
        return clip;
    }

    private Func<GraphNode, FrameworkElement>? ContentFactoryOf(GraphNode node) => node.ContentFactory ?? _ed.Library?.Find(node.TypeId)?.ContentFactory;

    /// <summary>Adds the custom content of the nodes in view to the visual tree and removes the rest.</summary>
    private void SyncHosted(Size size)
    {
        var want = new Dictionary<GraphNode, FrameworkElement>();
        var graph = Graph;
        if (_rescan)
        {
            _rescan = false;
            var known = new Dictionary<string, bool>();
            _contentNodes = false;
            if (graph != null)
            {
                foreach (var node in graph.Nodes)
                {
                    if (node.IsReroute) continue;
                    if (node.Content != null || node.ContentFactory != null) { _contentNodes = true; break; }
                    if (!known.TryGetValue(node.TypeId, out var has)) known[node.TypeId] = has = _ed.Library?.Find(node.TypeId)?.ContentFactory != null;
                    if (has) { _contentNodes = true; break; }
                }
            }
        }
        if (!_contentNodes && _hosted.Count == 0) return;
        if (graph != null && Zoom >= 0.35)
        {
            var visible = new Rect(-Offset.X / Zoom, -Offset.Y / Zoom, size.Width / Zoom, size.Height / Zoom);
            visible.Inflate(40, 40);
            foreach (var node in graph.Nodes)
            {
                if (node.IsReroute) continue;
                var factory = node.Content == null ? ContentFactoryOf(node) : null;
                if (node.Content == null && factory == null) continue;
                if (!BoundsOf(node).IntersectsWith(visible)) continue;
                if (node.Content == null)
                {
                    node.SetContentSilently(factory!(node));
                    if (node.Content == null) continue;
                    node.LayoutValid = false;
                }
                want[node] = node.Content!;
            }
        }
        foreach (var (node, element) in _hosted.ToList())
        {
            if (want.TryGetValue(node, out var wanted) && ReferenceEquals(wanted, element)) continue;
            RemoveHosted(node, element);
        }
        foreach (var (node, element) in want)
        {
            if (!_hosted.ContainsKey(node)) AddHosted(node, element);
            element.IsEnabled = !_ed.IsReadOnly;
        }
    }

    private void AddHosted(GraphNode node, FrameworkElement element)
    {
        if (element.Parent != null || VisualTreeHelper.GetParent(element) != null) return;
        AddVisualChild(element);
        AddLogicalChild(element);
        _hosted[node] = element;
        _hostedList.Add(element);
        element.SizeChanged += OnHostedSizeChanged;
        node.LayoutValid = false;
    }

    private void RemoveHosted(GraphNode node, FrameworkElement element)
    {
        element.SizeChanged -= OnHostedSizeChanged;
        _hosted.Remove(node);
        _hostedList.Remove(element);
        RemoveVisualChild(element);
        RemoveLogicalChild(element);
    }

    private void OnHostedSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var node = _hosted.FirstOrDefault(p => ReferenceEquals(p.Value, sender)).Key;
        if (node == null) return;
        node.LayoutValid = false;
        InvalidateMeasure();
        InvalidateVisual();
    }

    private bool IsInsideHosted(DependencyObject? element)
    {
        for (var current = element; current != null; current = current is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current))
        {
            if (current is FrameworkElement fe && _hostedList.Contains(fe)) return true;
        }
        return false;
    }

        private Rect _valueEditorRect = new(0, 0, 0, 0);

    private NodeGraph? Graph => _ed.ActiveGraph;

    private double Zoom => _ed.Zoom;

    private Point Offset => _ed.ViewOffset;

    public void Invalidate(bool restyle)
    {
        if (restyle)
        {
            _stamp++;
            _texts.Clear();
            _pens.Clear();
            _typeface = new Typeface(_ed.FontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        }
        if (_contentNodes || _hosted.Count > 0) InvalidateMeasure();
        InvalidateVisual();
    }

    private bool _contentNodes;
    private bool _rescan = true;

    /// <summary>Looks again for nodes with custom content (after nodes were added or changed, or another graph is shown).</summary>
    public void RequestContentScan()
    {
        _rescan = true;
        InvalidateMeasure();
    }

    private Point ToGraph(Point screen) => _ed.ToGraphPoint(screen);

    private Point ToScreen(Point graph) => _ed.ToScreenPoint(graph);

    // ---------------------------------------------------------------------------------------------------------------- text and layout

    private FormattedText Text(string text, bool bold, Brush? brush, double size)
    {
        var key = (text, bold, brush);
        if (_texts.TryGetValue(key, out var cached)) return cached;
        if (_texts.Count > 4000) _texts.Clear();
        var formatted = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            bold ? new Typeface(_typeface.FontFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal) : _typeface, size, brush ?? Brushes.Black, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        _texts[key] = formatted;
        return formatted;
    }

    private double LabelSize => _ed.FontSize;

    private double TextWidth(string text, bool bold) => text.Length == 0 ? 0 : Text(text, bold, null, bold ? LabelSize + 1 : LabelSize).WidthIncludingTrailingWhitespace;

    private static string ValueText(GraphPort port) => port.DefaultValue switch
    {
        null => string.Empty,
        bool => string.Empty,
        double d => d.ToString("0.###", CultureInfo.InvariantCulture),
        float f => f.ToString("0.###", CultureInfo.InvariantCulture),
        string s => s.Length > 16 ? s[..16] + "..." : s,
        var other => Convert.ToString(other, CultureInfo.InvariantCulture) ?? string.Empty,
    };

    private static bool ShowsValue(GraphPort port) => port.Direction == PortDirection.Input && !port.IsFlow && port.DefaultValue != null && !port.IsConnected;

    private NodeLayout LayoutOf(GraphNode node)
    {
        if (node.LayoutValid && node.LayoutCache is NodeLayout cached && cached.Stamp == _stamp) return cached;
        var graph = Graph;
        var layout = new NodeLayout { Stamp = _stamp };
        if (node.IsReroute)
        {
            layout.Width = 24;
            layout.Height = 14;
            layout.Inputs.AddRange(node.Inputs);
            layout.Outputs.AddRange(node.Outputs);
            foreach (var port in node.Ports) layout.PortY[port] = 7;
            node.LayoutCache = layout;
            node.LayoutValid = true;
            return layout;
        }
        foreach (var port in node.Inputs)
        {
            if (!node.IsCollapsed || graph?.IsConnected(port) == true) layout.Inputs.Add(port);
        }
        foreach (var port in node.Outputs)
        {
            if (!node.IsCollapsed || graph?.IsConnected(port) == true) layout.Outputs.Add(port);
        }

        var inputsWidth = 0.0;
        foreach (var port in layout.Inputs)
        {
            var width = 14 + TextWidth(port.Name, false);
            if (ShowsValue(port)) width += 8 + ValueBoxWidth(port);
            inputsWidth = Math.Max(inputsWidth, width);
        }
        var outputsWidth = 0.0;
        foreach (var port in layout.Outputs) outputsWidth = Math.Max(outputsWidth, 14 + TextWidth(port.Name, false));

        layout.Width = Math.Max(MinNodeWidth, Math.Max(TextWidth(node.Title, true) + 52 + (node.SubGraph != null ? 24 : 0), inputsWidth + outputsWidth + 32));
        var rows = Math.Max(layout.Inputs.Count, layout.Outputs.Count);
        layout.Height = HeaderHeight + 8 + rows * RowHeight + (rows == 0 ? 4 : 0);
        for (var i = 0; i < layout.Inputs.Count; i++) layout.PortY[layout.Inputs[i]] = HeaderHeight + 4 + i * RowHeight + RowHeight / 2;
        for (var i = 0; i < layout.Outputs.Count; i++) layout.PortY[layout.Outputs[i]] = HeaderHeight + 4 + i * RowHeight + RowHeight / 2;
        foreach (var port in layout.Inputs)
        {
            if (!ShowsValue(port)) continue;
            var x = 14 + TextWidth(port.Name, false) + 8;
            layout.ValueBoxes[port] = new Rect(x, layout.PortY[port] - 9, ValueBoxWidth(port), 18);
        }

        if (node.Content != null || ContentFactoryOf(node) != null)
        {
            var size = node.ContentSize;
            if (node.Content is { } element)
            {
                element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                size = element.DesiredSize;
            }
            layout.ContentRect = new Rect(10, layout.Height + (rows == 0 ? -4 : 0), size.Width, size.Height);
            layout.Width = Math.Max(layout.Width, size.Width + 20);
            layout.Height = layout.ContentRect.Bottom + 10;
        }
        node.LayoutCache = layout;
        node.LayoutValid = true;
        return layout;
    }

    private double ValueBoxWidth(GraphPort port) => port.DefaultValue is bool ? 18 : Math.Clamp(TextWidth(ValueText(port), false) + 12, 36, 110);

    public Rect BoundsOf(GraphNode node)
    {
        var layout = LayoutOf(node);
        return new Rect(node.X, node.Y, layout.Width, layout.Height);
    }

    private Point PortPoint(GraphPort port)
    {
        var node = port.Node!;
        var layout = LayoutOf(node);
        var y = layout.PortY.TryGetValue(port, out var value) ? value : HeaderHeight / 2;
        return new Point(node.X + (port.Direction == PortDirection.Output ? layout.Width : 0), node.Y + y);
    }

    // ---------------------------------------------------------------------------------------------------------------- brushes

    private Brush B(Brush? brush, Brush fallback) => brush ?? fallback;

    private Brush Accent => B(_ed.SelectionBrush, Brushes.DodgerBlue);

    private Color AccentColor => (_ed.SelectionBrush as SolidColorBrush)?.Color ?? Colors.DodgerBlue;

    private Brush NodeFill => B(_ed.NodeBackground, Brushes.DimGray);

    private Brush NodeBorder => B(_ed.NodeBorderBrush, Brushes.Gray);

    private Brush LabelBrush => B(_ed.PortLabelBrush, _ed.Foreground);

    private Brush HeaderText => B(_ed.HeaderForeground, Brushes.White);

    private readonly Dictionary<(Brush Brush, double Thickness, bool Round), Pen> _pens = [];

    /// <summary>A shared pen for a brush and thickness (drawing makes thousands of them per frame otherwise).</summary>
    private Pen PenOf(Brush brush, double thickness, bool round = true)
    {
        var key = (brush, thickness, round);
        if (_pens.TryGetValue(key, out var pen)) return pen;
        if (_pens.Count > 600) _pens.Clear();
        pen = MakePen(brush, thickness, round);
        _pens[key] = pen;
        return pen;
    }

    private static Pen MakePen(Brush brush, double thickness, bool round = true)
    {
        var pen = new Pen(brush, thickness);
        if (round)
        {
            pen.StartLineCap = PenLineCap.Round;
            pen.EndLineCap = PenLineCap.Round;
            pen.LineJoin = PenLineJoin.Round;
        }
        if (pen.CanFreeze && brush.IsFrozen) pen.Freeze();
        return pen;
    }

    // ---------------------------------------------------------------------------------------------------------------- render

    protected override void OnRender(DrawingContext dc)
    {
        var width = ActualWidth;
        var height = ActualHeight;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, width, height));
        if (width <= 0 || height <= 0) return;
        if (_ed.ShowGrid) DrawGrid(dc, width, height);
        var graph = Graph;
        if (graph == null) return;

        var zoom = Zoom;
        var visible = new Rect(-Offset.X / zoom, -Offset.Y / zoom, width / zoom, height / zoom);
        visible.Inflate(20, 20);

        dc.PushTransform(new MatrixTransform(zoom, 0, 0, zoom, Offset.X, Offset.Y));
        foreach (var comment in graph.Comments) DrawComment(dc, comment, visible);
        DrawConnections(dc, graph, visible);

        _visibleNodes.Clear();
        foreach (var node in graph.Nodes)
        {
            if (BoundsOf(node).IntersectsWith(visible)) _visibleNodes.Add(node);
        }
        foreach (var node in _visibleNodes)
        {
            if (!_ed.IsSelected(node)) DrawNode(dc, node);
        }
        foreach (var node in _visibleNodes)
        {
            if (_ed.IsSelected(node)) DrawNode(dc, node);
        }
        if (_mode == Mode.Connect && _connectFrom != null) DrawConnectPreview(dc);
        dc.Pop();

        if (_mode == Mode.Box && _boxRect.Width + _boxRect.Height > 0) DrawBox(dc);
        if (_ed.ShowMinimap && graph.Nodes.Count > 0) DrawMinimap(dc, graph, width, height);
        DrawBreadcrumb(dc);
    }

    private void DrawBreadcrumb(DrawingContext dc)
    {
        _crumbs.Clear();
        var path = _ed.SubGraphPath;
        if (path.Count == 0) return;
        var names = new List<string> { "Graph" };
        names.AddRange(path.Select(n => n.Title.Length > 0 ? n.Title : n.TypeId));
        var size = LabelSize + 1;
        var gap = 22.0;
        var widths = names.Select(n => TextWidth(n, true)).ToList();
        var total = widths.Sum() + gap * (names.Count - 1) + 24;
        var pill = new Rect(12, 10, total, 28);
        dc.DrawRoundedRectangle(B(_ed.MinimapBackground, Brushes.Black), MakePen(NodeBorder, 1), pill, 8, 8);
        var x = pill.X + 12;
        for (var i = 0; i < names.Count; i++)
        {
            var last = i == names.Count - 1;
            var text = Text(names[i], last, last ? _ed.Foreground : LabelBrush, size);
            dc.DrawText(text, new Point(x, pill.Y + (pill.Height - text.Height) / 2));
            if (!last) _crumbs.Add((new Rect(x - 4, pill.Y, widths[i] + 8, pill.Height), i));
            x += widths[i];
            if (!last)
            {
                var arrow = MakePen(LabelBrush, 1.3);
                dc.DrawLine(arrow, new Point(x + 9, pill.Y + 9), new Point(x + 13, pill.Y + 14));
                dc.DrawLine(arrow, new Point(x + 13, pill.Y + 14), new Point(x + 9, pill.Y + 19));
                x += gap;
            }
        }
    }

    private void DrawGrid(DrawingContext dc, double width, double height)
    {
        var step = _ed.GridSize * Zoom;
        if (step < 6) return;
        var minor = MakePen(B(_ed.GridBrush, Brushes.LightGray), 1, false);
        var major = MakePen(B(_ed.GridMajorBrush, Brushes.Gray), 1, false);
        var startX = Offset.X % step;
        var startY = Offset.Y % step;
        var firstIndexX = (int)Math.Round((startX - Offset.X) / step);
        var firstIndexY = (int)Math.Round((startY - Offset.Y) / step);
        var index = firstIndexX;
        for (var x = startX; x <= width; x += step, index++)
        {
            var isMajor = index % 5 == 0;
            dc.DrawLine(isMajor ? major : minor, new Point(Math.Floor(x) + 0.5, 0), new Point(Math.Floor(x) + 0.5, height));
        }
        index = firstIndexY;
        for (var y = startY; y <= height; y += step, index++)
        {
            var isMajor = index % 5 == 0;
            dc.DrawLine(isMajor ? major : minor, new Point(0, Math.Floor(y) + 0.5), new Point(width, Math.Floor(y) + 0.5));
        }
    }

    private void DrawComment(DrawingContext dc, GraphComment comment, Rect visible)
    {
        var bounds = comment.Bounds;
        if (!bounds.IntersectsWith(visible)) return;
        var color = comment.Color ?? (_ed.SelectionBrush as SolidColorBrush)?.Color ?? Colors.Gray;
        var selected = _ed.SelectedComment == comment;
        var fill = new SolidColorBrush(Color.FromArgb(34, color.R, color.G, color.B));
        var title = new SolidColorBrush(Color.FromArgb((byte)(selected ? 120 : 80), color.R, color.G, color.B));
        var border = MakePen(new SolidColorBrush(Color.FromArgb((byte)(selected ? 255 : 150), color.R, color.G, color.B)), selected ? 2 : 1);
        dc.DrawRoundedRectangle(fill, border, bounds, 6, 6);
        dc.PushClip(new RectangleGeometry(new Rect(bounds.X, bounds.Y, bounds.Width, CommentTitleHeight)));
        dc.DrawRoundedRectangle(title, null, bounds, 6, 6);
        dc.Pop();
        if (Zoom > 0.25) dc.DrawText(Text(comment.Title, true, _ed.Foreground, LabelSize + 1), new Point(bounds.X + 10, bounds.Y + (CommentTitleHeight - LabelSize - 3) / 2));
        var handle = new Point(bounds.Right, bounds.Bottom);
        var gripBrush = new SolidColorBrush(Color.FromArgb(160, color.R, color.G, color.B));
        var grip = new StreamGeometry();
        using (var context = grip.Open())
        {
            context.BeginFigure(new Point(handle.X - 14, handle.Y), true, true);
            context.LineTo(new Point(handle.X, handle.Y - 14), false, false);
            context.LineTo(handle, false, false);
        }
        dc.DrawGeometry(gripBrush, null, grip);
    }

    private static (Point C1, Point C2) Control(Point from, Point to)
    {
        var dx = Math.Max(50, Math.Abs(to.X - from.X) * 0.5);
        return (new Point(from.X + dx, from.Y), new Point(to.X - dx, to.Y));
    }

    private static StreamGeometry WireGeometry(Point from, Point to)
    {
        var (c1, c2) = Control(from, to);
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(from, false, false);
            context.BezierTo(c1, c2, to, true, true);
        }
        geometry.Freeze();
        return geometry;
    }

    private void DrawConnections(DrawingContext dc, NodeGraph graph, Rect visible)
    {
        foreach (var connection in graph.Connections)
        {
            if (connection == _pickedConnection || connection.From.Node == null || connection.To.Node == null) continue;
            var from = PortPoint(connection.From);
            var to = PortPoint(connection.To);
            var box = new Rect(from, to);
            box.Inflate(80, 40);
            if (!box.IntersectsWith(visible)) continue;

            var selected = _ed.SelectedConnection == connection;
            var related = _ed.IsSelected(connection.From.Node) || _ed.IsSelected(connection.To.Node) || connection == _hoverConnection;
            var brush = _ed.TypeBrush(connection.From);
            var thickness = connection.From.IsFlow ? 3.2 : 2.2;
            var geometry = WireGeometry(from, to);
            if (connection.IsActive)
            {
                var glow = new SolidColorBrush(Color.FromArgb(110, 255, 210, 80));
                dc.DrawGeometry(null, PenOf(glow, thickness + 7), geometry);
            }
            if (selected) dc.DrawGeometry(null, PenOf(Accent, thickness + 4), geometry);
            else if (related) dc.DrawGeometry(null, PenOf(brush, thickness + 2.5), WireGeometry(from, to));
            dc.DrawGeometry(null, PenOf(selected ? Accent : brush, thickness), geometry);
        }
    }

    private void DrawConnectPreview(DrawingContext dc)
    {
        var port = _connectFrom!;
        var start = PortPoint(port);
        var end = _connectEnd;
        var geometry = port.Direction == PortDirection.Output ? WireGeometry(start, end) : WireGeometry(end, start);
        // a new pen: the shared ones are frozen (their brushes are), and a frozen pen cannot take a dash style
        var pen = new Pen(_ed.TypeBrush(port), 2.4) { DashStyle = DashStyles.Dash, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.DrawGeometry(null, pen, geometry);
    }

    private void DrawReroute(DrawingContext dc, GraphNode node, NodeLayout layout)
    {
        var bounds = new Rect(node.X, node.Y, layout.Width, layout.Height);
        var brush = _ed.TypeBrush(node.Outputs[0]);
        var selected = _ed.IsSelected(node);
        if (node.IsActive) dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(110, 255, 210, 80)), null, new Rect(bounds.X - 4, bounds.Y - 4, bounds.Width + 8, bounds.Height + 8), 10, 10);
        dc.DrawRoundedRectangle(brush, selected ? PenOf(Accent, 2.2) : PenOf(NodeBorder, 1), bounds, 7, 7);
        dc.DrawEllipse(NodeFill, null, new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2), 3, 3);
    }

    private static void DrawSubGraphIcon(DrawingContext dc, Point center, Brush brush)
    {
        var pen = MakePen(brush, 1.3);
        dc.DrawRoundedRectangle(null, pen, new Rect(center.X - 5, center.Y - 3, 8, 8), 1.5, 1.5);
        dc.DrawLine(pen, new Point(center.X - 2, center.Y - 5.5), new Point(center.X + 5.5, center.Y - 5.5));
        dc.DrawLine(pen, new Point(center.X + 5.5, center.Y - 5.5), new Point(center.X + 5.5, center.Y + 2));
    }

    private void DrawNode(DrawingContext dc, GraphNode node)
    {
        var layout = LayoutOf(node);
        if (node.IsReroute)
        {
            DrawReroute(dc, node, layout);
            return;
        }
        var zoom = Zoom;
        var bounds = new Rect(node.X, node.Y, layout.Width, layout.Height);
        var selected = _ed.IsSelected(node);
        var headerBrush = _ed.HeaderBrushOf(node);

        if (node.IsActive)
        {
            var glow = new SolidColorBrush(Color.FromArgb(90, 255, 210, 80));
            var rect = bounds;
            rect.Inflate(5, 5);
            dc.DrawRoundedRectangle(glow, null, rect, 9, 9);
        }
        var border = selected ? PenOf(Accent, 2.2) : PenOf(NodeBorder, 1);
        dc.DrawRoundedRectangle(NodeFill, border, bounds, 7, 7);

        // header
        if (zoom < 0.5)
        {
            dc.DrawRoundedRectangle(headerBrush, null, new Rect(bounds.X, bounds.Y, bounds.Width, HeaderHeight), 5, 5);
        }
        else
        {
            dc.PushClip(new RectangleGeometry(new Rect(bounds.X, bounds.Y, bounds.Width, HeaderHeight)));
            dc.DrawRoundedRectangle(headerBrush, null, bounds, 7, 7);
            dc.Pop();
        }
        if (selected) dc.DrawRoundedRectangle(null, PenOf(Accent, 2.2), bounds, 7, 7);

        if (zoom >= 0.3)
        {
            dc.DrawText(Text(node.Title, true, HeaderText, LabelSize + 1), new Point(bounds.X + 12, bounds.Y + (HeaderHeight - LabelSize - 4) / 2));
            DrawChevron(dc, new Point(bounds.Right - 16, bounds.Y + HeaderHeight / 2), node.IsCollapsed, HeaderText);
            if (node.SubGraph != null) DrawSubGraphIcon(dc, new Point(bounds.Right - 40, bounds.Y + HeaderHeight / 2), HeaderText);
        }

        var showLabels = zoom >= 0.45;
        var capable = Graph;
        foreach (var port in layout.Inputs)
        {
            var y = bounds.Y + layout.PortY[port];
            DrawPort(dc, port, new Point(bounds.X, y), capable);
            if (!showLabels) continue;
            if (port.Name.Length > 0) dc.DrawText(Text(port.Name, false, LabelBrush, LabelSize), new Point(bounds.X + 14, y - LabelSize * 0.68));
            if (layout.ValueBoxes.TryGetValue(port, out var box)) DrawValueBox(dc, port, new Rect(bounds.X + box.X, bounds.Y + box.Y, box.Width, box.Height));
        }
        foreach (var port in layout.Outputs)
        {
            var y = bounds.Y + layout.PortY[port];
            DrawPort(dc, port, new Point(bounds.Right, y), capable);
            if (!showLabels || port.Name.Length == 0) continue;
            var text = Text(port.Name, false, LabelBrush, LabelSize);
            dc.DrawText(text, new Point(bounds.Right - 14 - text.WidthIncludingTrailingWhitespace, y - LabelSize * 0.68));
        }
    }

    private static void DrawChevron(DrawingContext dc, Point center, bool collapsed, Brush brush)
    {
        var pen = MakePen(brush, 1.5);
        if (collapsed)
        {
            dc.DrawLine(pen, new Point(center.X - 2, center.Y - 4), new Point(center.X + 2, center.Y));
            dc.DrawLine(pen, new Point(center.X + 2, center.Y), new Point(center.X - 2, center.Y + 4));
        }
        else
        {
            dc.DrawLine(pen, new Point(center.X - 4, center.Y - 2), new Point(center.X, center.Y + 2));
            dc.DrawLine(pen, new Point(center.X, center.Y + 2), new Point(center.X + 4, center.Y - 2));
        }
    }

    private void DrawPort(DrawingContext dc, GraphPort port, Point center, NodeGraph? graph)
    {
        if (Zoom < 0.2) return;
        var brush = _ed.TypeBrush(port);
        var connected = graph?.IsConnected(port) == true;
        var compatible = _mode == Mode.Connect && _connectFrom != null && port != _connectFrom && graph != null && graph.CanConnect(_connectFrom, port, out _);
        var hovered = port == _hoverPort;
        if (compatible || (hovered && _mode == Mode.None))
        {
            var halo = new SolidColorBrush(Color.FromArgb(90, AccentColor.R, AccentColor.G, AccentColor.B));
            dc.DrawEllipse(halo, null, center, PortRadius + 5, PortRadius + 5);
        }
        if (port.IsFlow)
        {
            var arrow = new StreamGeometry();
            using (var context = arrow.Open())
            {
                context.BeginFigure(new Point(center.X - 4.5, center.Y - 5.5), true, true);
                context.LineTo(new Point(center.X + 2, center.Y - 5.5), false, false);
                context.LineTo(new Point(center.X + 6.5, center.Y), false, false);
                context.LineTo(new Point(center.X + 2, center.Y + 5.5), false, false);
                context.LineTo(new Point(center.X - 4.5, center.Y + 5.5), false, false);
            }
            dc.DrawGeometry(connected ? brush : null, PenOf(brush, 1.6), arrow);
            return;
        }
        dc.DrawEllipse(connected ? brush : NodeFill, PenOf(brush, 1.8), center, PortRadius, PortRadius);
    }

    private void DrawValueBox(DrawingContext dc, GraphPort port, Rect box)
    {
        dc.DrawRoundedRectangle(B(_ed.ValueBackgroundBrush, Brushes.Black), PenOf(NodeBorder, 1), box, 4, 4);
        if (port.DefaultValue is bool on)
        {
            if (on)
            {
                var pen = PenOf(_ed.TypeBrush(port), 2);
                dc.DrawLine(pen, new Point(box.X + 4.5, box.Y + 9), new Point(box.X + 8, box.Y + 12.5));
                dc.DrawLine(pen, new Point(box.X + 8, box.Y + 12.5), new Point(box.X + 14, box.Y + 5.5));
            }
            return;
        }
        var text = Text(ValueText(port), false, LabelBrush, LabelSize - 0.5);
        dc.DrawText(text, new Point(box.X + 6, box.Y + (box.Height - text.Height) / 2));
    }

    private void DrawBox(DrawingContext dc)
    {
        var accent = AccentColor;
        dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(40, accent.R, accent.G, accent.B)), MakePen(Accent, 1, false), _boxRect);
    }

    // ---------------------------------------------------------------------------------------------------------------- minimap

    private Rect MinimapRect => new(ActualWidth - MinimapWidth - 12, ActualHeight - MinimapHeight - 12, MinimapWidth, MinimapHeight);

    private (Rect Content, double Scale, Point Origin) MinimapMap(NodeGraph graph)
    {
        var map = MinimapRect;
        var view = new Rect(-Offset.X / Zoom, -Offset.Y / Zoom, ActualWidth / Zoom, ActualHeight / Zoom);
        var content = graph.Nodes.Select(BoundsOf).Concat(graph.Comments.Select(c => c.Bounds)).DefaultIfEmpty(view).Aggregate(Rect.Union);
        content = Rect.Union(content, view);
        content.Inflate(40, 40);
        var scale = Math.Min((map.Width - 8) / content.Width, (map.Height - 8) / content.Height);
        var origin = new Point(map.X + (map.Width - content.Width * scale) / 2, map.Y + (map.Height - content.Height * scale) / 2);
        return (content, scale, origin);
    }

    private void DrawMinimap(DrawingContext dc, NodeGraph graph, double width, double height)
    {
        var map = MinimapRect;
        if (map.X < 0 || map.Y < 0) return;
        dc.DrawRoundedRectangle(B(_ed.MinimapBackground, Brushes.Black), MakePen(NodeBorder, 1), map, 6, 6);
        var (content, scale, origin) = MinimapMap(graph);
        dc.PushClip(new RectangleGeometry(map));
        Rect ToMap(Rect r) => new(origin.X + (r.X - content.X) * scale, origin.Y + (r.Y - content.Y) * scale, Math.Max(2, r.Width * scale), Math.Max(2, r.Height * scale));
        foreach (var comment in graph.Comments)
        {
            var color = comment.Color ?? ((_ed.SelectionBrush as SolidColorBrush)?.Color ?? Colors.Gray);
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(50, color.R, color.G, color.B)), null, ToMap(comment.Bounds));
        }
        foreach (var node in graph.Nodes)
        {
            dc.DrawRectangle(_ed.IsSelected(node) ? Accent : _ed.HeaderBrushOf(node), null, ToMap(BoundsOf(node)));
        }
        var view = ToMap(new Rect(-Offset.X / Zoom, -Offset.Y / Zoom, width / Zoom, height / Zoom));
        dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(28, 255, 255, 255)), MakePen(Accent, 1.4, false), view);
        dc.Pop();
    }

    // ---------------------------------------------------------------------------------------------------------------- hit testing

    private IEnumerable<GraphNode> NodesTopFirst()
    {
        var graph = Graph;
        if (graph == null) yield break;
        foreach (var node in graph.Nodes.Reverse().Where(_ed.IsSelected)) yield return node;
        foreach (var node in graph.Nodes.Reverse().Where(n => !_ed.IsSelected(n))) yield return node;
    }

    private GraphPort? PortAt(Point g)
    {
        var radius = Math.Max(7, 11 / Zoom);
        foreach (var node in NodesTopFirst())
        {
            var bounds = BoundsOf(node);
            var near = bounds;
            near.Inflate(radius, 4);
            if (!near.Contains(g)) continue;
            var layout = LayoutOf(node);
            var hit = node.IsReroute ? 7 : radius;
            foreach (var port in layout.Inputs.Concat(layout.Outputs))
            {
                var center = PortPoint(port);
                if ((center - g).LengthSquared <= hit * hit) return port;
            }
        }
        return null;
    }

    private GraphNode? NodeAt(Point g) => NodesTopFirst().FirstOrDefault(n => BoundsOf(n).Contains(g));

    private GraphComment? CommentTitleAt(Point g) => Graph?.Comments.Reverse().FirstOrDefault(c => new Rect(c.X, c.Y, c.Width, CommentTitleHeight).Contains(g));

    private GraphComment? CommentResizeAt(Point g) => Graph?.Comments.Reverse().FirstOrDefault(c => g.X >= c.Bounds.Right - 16 && g.X <= c.Bounds.Right + 4 && g.Y >= c.Bounds.Bottom - 16 && g.Y <= c.Bounds.Bottom + 4);

    private GraphConnection? ConnectionAt(Point g)
    {
        var graph = Graph;
        if (graph == null) return null;
        var tolerance = Math.Max(6, 8 / Zoom);
        GraphConnection? best = null;
        var bestDistance = double.MaxValue;
        foreach (var connection in graph.Connections)
        {
            if (connection.From.Node == null || connection.To.Node == null) continue;
            var from = PortPoint(connection.From);
            var to = PortPoint(connection.To);
            var box = new Rect(from, to);
            box.Inflate(tolerance + 60, tolerance + 60);
            if (!box.Contains(g)) continue;
            var (c1, c2) = Control(from, to);
            var previous = from;
            for (var i = 1; i <= 24; i++)
            {
                var t = i / 24.0;
                var u = 1 - t;
                var point = new Point(
                    u * u * u * from.X + 3 * u * u * t * c1.X + 3 * u * t * t * c2.X + t * t * t * to.X,
                    u * u * u * from.Y + 3 * u * u * t * c1.Y + 3 * u * t * t * c2.Y + t * t * t * to.Y);
                var distance = DistanceToSegment(g, previous, point);
                if (distance < tolerance && distance < bestDistance)
                {
                    best = connection;
                    bestDistance = distance;
                }
                previous = point;
            }
        }
        return best;
    }

    private static double DistanceToSegment(Point p, Point a, Point b)
    {
        var ab = b - a;
        var length = ab.LengthSquared;
        if (length == 0) return (p - a).Length;
        var t = Math.Clamp(((p.X - a.X) * ab.X + (p.Y - a.Y) * ab.Y) / length, 0, 1);
        return (p - new Point(a.X + ab.X * t, a.Y + ab.Y * t)).Length;
    }

    // ---------------------------------------------------------------------------------------------------------------- mouse

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (PointerDown(e.GetPosition(this), e.ChangedButton, e.ClickCount, Keyboard.Modifiers)) e.Handled = true;
    }

    internal bool PointerDown(Point screen, MouseButton button, int clickCount, ModifierKeys modifiers)
    {
        Focus();
        _ed.HideHover();
        CommitValue(true);
        _lastMouse = screen;
        var g = ToGraph(screen);

        if (button == MouseButton.Middle)
        {
            BeginPan(screen);
            CaptureIfPressed();
            return true;
        }
        if (button == MouseButton.Right)
        {
            _rightDown = true;
            _panned = false;
            _panStart = screen;
            _panOffsetStart = Offset;
            CaptureIfPressed();
            return true;
        }
        if (button != MouseButton.Left) return false;

        var graph = Graph;
        if (graph == null) return false;
        var ctrl = modifiers.HasFlag(ModifierKeys.Control) || modifiers.HasFlag(ModifierKeys.Shift);

        if (_ed.ShowMinimap && graph.Nodes.Count > 0 && MinimapRect.Contains(screen))
        {
            _mode = Mode.Minimap;
            MoveViewToMinimap(screen, graph);
            CaptureIfPressed();
            return true;
        }

        if (_ed.IsPaletteOpen) _ed.ClosePalette();
        var canEdit = !_ed.IsReadOnly;
        foreach (var (bounds, depth) in _crumbs)
        {
            if (!bounds.Contains(screen)) continue;
            _ed.NavigateToDepth(depth);
            return true;
        }

        var port = PortAt(g);
        if (port != null && canEdit)
        {
            BeginConnect(port, g, ctrl);
            CaptureIfPressed();
            return true;
        }

        var node = NodeAt(g);
        if (node != null)
        {
            HandleNodeDown(node, g, clickCount, ctrl, canEdit);
            CaptureIfPressed();
            return true;
        }

        var resize = canEdit ? CommentResizeAt(g) : null;
        if (resize != null)
        {
            _ed.SelectComment(resize);
            _dragComment = resize;
            _dragCommentOld = resize.Bounds;
            _dragStartGraph = g;
            _mode = Mode.ResizeComment;
            CaptureIfPressed();
            return true;
        }
        var comment = CommentTitleAt(g);
        if (comment != null)
        {
            _ed.SelectComment(comment);
            if (canEdit) BeginCommentDrag(comment, g);
            CaptureIfPressed();
            return true;
        }

        var connection = ConnectionAt(g);
        if (connection != null)
        {
            if (modifiers.HasFlag(ModifierKeys.Alt) && canEdit) graph.Disconnect(connection);
            else if (clickCount >= 2 && canEdit)
            {
                var reroute = graph.InsertReroute(connection, g);
                if (reroute != null) _ed.Select(reroute);
            }
            else _ed.SelectConnection(connection);
            return true;
        }

        if (clickCount == 2)
        {
            _ed.ShowPalette(g);
            return true;
        }
        _mode = Mode.Box;
        _boxStart = screen;
        _boxRect = new Rect(screen, screen);
        _boxAdd = ctrl;
        if (!ctrl) _ed.ClearSelection();
        CaptureIfPressed();
        return true;
    }

    /// <summary>Captures the mouse for a drag, but only while a button is really down (capturing with no button down makes no sense).</summary>
    private void CaptureIfPressed()
    {
        if (Mouse.LeftButton == MouseButtonState.Pressed || Mouse.RightButton == MouseButtonState.Pressed || Mouse.MiddleButton == MouseButtonState.Pressed) CaptureMouse();
    }

    private void BeginPan(Point screen)
    {
        _mode = Mode.Pan;
        _panStart = screen;
        _panOffsetStart = Offset;
        _panned = false;
        Cursor = Cursors.ScrollAll;
    }

    private void HandleNodeDown(GraphNode node, Point g, int clickCount, bool ctrl, bool canEdit)
    {
        var layout = LayoutOf(node);
        var local = new Point(g.X - node.X, g.Y - node.Y);

        // sub-graph button and collapse chevron
        if (!node.IsReroute && local.Y <= HeaderHeight && node.SubGraph != null && local.X >= layout.Width - 52 && local.X < layout.Width - 28)
        {
            _ed.EnterSubGraph(node);
            return;
        }
        if (!node.IsReroute && local.Y <= HeaderHeight && local.X >= layout.Width - 28 && canEdit)
        {
            Graph!.SetCollapsed(node, !node.IsCollapsed);
            return;
        }
        // value boxes of unconnected inputs
        if (canEdit)
        {
            foreach (var (port, box) in layout.ValueBoxes)
            {
                if (!box.Contains(local)) continue;
                if (port.DefaultValue is bool on)
                {
                    Graph!.SetDefaultValue(port, !on);
                    return;
                }
                if (clickCount >= 2)
                {
                    BeginEditValue(node, port, box);
                    return;
                }
            }
        }

        if (ctrl)
        {
            if (_ed.IsSelected(node)) _dragCtrlToggle = true;
            else _ed.Select(node, true);
        }
        else if (!_ed.IsSelected(node))
        {
            _ed.Select(node);
        }
        if (clickCount >= 2 && local.Y <= HeaderHeight)
        {
            _ed.RaiseNodeDoubleClicked(node);
            return;
        }
        if (!canEdit)
        {
            _mode = Mode.None;
            return;
        }
        _mode = Mode.DragNodes;
        _dragNodes = _ed.SelectedNodes.ToList();
        _dragOld = _dragNodes.ToDictionary(n => n, n => n.Position);
        _dragPrimary = node;
        _dragPrimaryStart = node.Position;
        _dragStartGraph = g;
        _dragMoved = false;
        _dragComment = null;
    }

    private void BeginCommentDrag(GraphComment comment, Point g)
    {
        _mode = Mode.DragComment;
        _dragComment = comment;
        _dragCommentOld = comment.Bounds;
        var inside = Graph!.Nodes.Where(n => comment.Bounds.Contains(BoundsOf(n))).ToList();
        _dragNodes = inside;
        _dragOld = inside.ToDictionary(n => n, n => n.Position);
        _dragPrimary = null;
        _dragStartGraph = g;
        _dragMoved = false;
    }

    private void BeginConnect(GraphPort port, Point g, bool ctrl)
    {
        var graph = Graph!;
        _mode = Mode.Connect;
        _pickedConnection = null;
        _connectFrom = port;
        _connectEnd = g;
        // pulling on a connected single input picks its wire up so it can be moved
        if (port.Direction == PortDirection.Input && !port.AllowMultiple && !ctrl && graph.ConnectionTo(port) is { } existing)
        {
            _pickedConnection = existing;
            _connectFrom = existing.From;
        }
    }

    private void MoveViewToMinimap(Point screen, NodeGraph graph)
    {
        var (content, scale, origin) = MinimapMap(graph);
        var graphPoint = new Point(content.X + (screen.X - origin.X) / scale, content.Y + (screen.Y - origin.Y) / scale);
        _ed.CenterOn(graphPoint);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        PointerMove(e.GetPosition(this), e.RightButton == MouseButtonState.Pressed);
    }

    internal void PointerMove(Point screen, bool rightPressed)
    {
        _lastMouse = screen;
        var g = ToGraph(screen);

        if (_rightDown && rightPressed && !_panned && (screen - _panStart).Length > 4)
        {
            _panned = true;
            _mode = Mode.Pan;
            Cursor = Cursors.ScrollAll;
        }
        switch (_mode)
        {
            case Mode.Pan:
                _ed.SetView(new Point(_panOffsetStart.X + screen.X - _panStart.X, _panOffsetStart.Y + screen.Y - _panStart.Y));
                _panned = true;
                return;
            case Mode.Minimap:
                if (Graph != null) MoveViewToMinimap(screen, Graph);
                return;
            case Mode.Box:
                _boxRect = new Rect(_boxStart, screen);
                SelectInBox();
                InvalidateVisual();
                return;
            case Mode.Connect:
                _connectEnd = g;
                InvalidateVisual();
                return;
            case Mode.DragNodes:
            case Mode.DragComment:
                DragMove(g);
                return;
            case Mode.ResizeComment:
                if (_dragComment != null)
                {
                    _dragComment.Width = _dragCommentOld.Width + (g.X - _dragStartGraph.X);
                    _dragComment.Height = _dragCommentOld.Height + (g.Y - _dragStartGraph.Y);
                }
                return;
        }

        // hover
        _hoverTimer.Stop();
        _ed.HideHover();
        _hoverPoint = screen;
        var port = PortAt(g);
        var node = port == null ? NodeAt(g) : port.Node;
        var connection = port == null && node == null ? ConnectionAt(g) : null;
        var changed = port != _hoverPort || connection != _hoverConnection || node != _hoverNode;
        _hoverPort = port;
        _hoverNode = node;
        _hoverConnection = connection;
        Cursor = port != null || connection != null || _crumbs.Any(c => c.Bounds.Contains(screen)) ? Cursors.Hand : CommentResizeAt(g) != null ? Cursors.SizeNWSE : Cursors.Arrow;
        if (changed) InvalidateVisual();
        if (port != null || node != null || connection != null) _hoverTimer.Start();
    }

    private void DragMove(Point g)
    {
        var dx = g.X - _dragStartGraph.X;
        var dy = g.Y - _dragStartGraph.Y;
        if (!_dragMoved && Math.Abs(dx * Zoom) + Math.Abs(dy * Zoom) < 3) return;
        _dragMoved = true;
        if (_mode == Mode.DragNodes && _dragPrimary != null && _ed.SnapToGrid)
        {
            dx = _ed.SnapValue(_dragPrimaryStart.X + dx) - _dragPrimaryStart.X;
            dy = _ed.SnapValue(_dragPrimaryStart.Y + dy) - _dragPrimaryStart.Y;
        }
        foreach (var node in _dragNodes) node.Position = new Point(_dragOld[node].X + dx, _dragOld[node].Y + dy);
        if (_mode == Mode.DragComment && _dragComment != null)
        {
            _dragComment.X = _dragCommentOld.X + dx;
            _dragComment.Y = _dragCommentOld.Y + dy;
        }
    }

    private void SelectInBox()
    {
        var graph = Graph;
        if (graph == null) return;
        var a = ToGraph(_boxRect.TopLeft);
        var b = ToGraph(_boxRect.BottomRight);
        var area = new Rect(a, b);
        var inside = graph.Nodes.Where(n => BoundsOf(n).IntersectsWith(area)).ToList();
        _ed.SelectNodes(inside, _boxAdd);
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (PointerUp(e.GetPosition(this), e.ChangedButton)) e.Handled = true;
    }

    internal bool PointerUp(Point screen, MouseButton button)
    {
        var g = ToGraph(screen);
        var graph = Graph;

        if (button == MouseButton.Right)
        {
            var wasPanning = _panned;
            _rightDown = false;
            if (IsMouseCaptured) ReleaseMouseCapture();
            _mode = Mode.None;
            Cursor = Cursors.Arrow;
            if (!wasPanning) ShowContextMenu(screen, g);
            _panned = false;
            return true;
        }
        if (button == MouseButton.Middle)
        {
            if (IsMouseCaptured) ReleaseMouseCapture();
            _mode = Mode.None;
            Cursor = Cursors.Arrow;
            return false;
        }
        if (button != MouseButton.Left) return false;

        var mode = _mode;
        _mode = Mode.None;
        if (IsMouseCaptured) ReleaseMouseCapture();
        switch (mode)
        {
            case Mode.Connect:
                FinishConnect(g);
                break;
            case Mode.DragNodes:
                if (_dragMoved && graph != null) graph.RecordMove(_dragOld);
                else if (_dragCtrlToggle && _dragPrimary != null) _ed.ToggleSelected(_dragPrimary);
                break;
            case Mode.DragComment:
                if (_dragMoved && graph != null && _dragComment != null)
                {
                    var comment = _dragComment;
                    var oldBounds = _dragCommentOld;
                    var olds = _dragOld;
                    graph.RunTransaction("Move comment", () =>
                    {
                        graph.RecordMove(olds);
                        graph.RecordCommentChange(comment, oldBounds);
                    });
                }
                break;
            case Mode.ResizeComment:
                if (graph != null && _dragComment != null) graph.RecordCommentChange(_dragComment, _dragCommentOld);
                break;
            case Mode.Box:
                _boxRect = default;
                break;
        }
        _dragCtrlToggle = false;
        _dragNodes = [];
        _dragOld = [];
        _dragComment = null;
        InvalidateVisual();
        return false;
    }

    private void FinishConnect(Point g)
    {
        var graph = Graph;
        var from = _connectFrom;
        var picked = _pickedConnection;
        _connectFrom = null;
        _pickedConnection = null;
        if (graph == null || from == null) return;

        var target = PortAt(g);
        if (target == null)
        {
            // dropped on a node: connect to its first port that fits
            var node = NodeAt(g);
            if (node != null && node != from.Node) target = node.Ports.FirstOrDefault(p => p.Direction != from.Direction && p.IsFlow == from.IsFlow && graph.CanConnect(from, p, out _));
        }

        if (target != null)
        {
            if (graph.CanConnect(from, target, out _))
            {
                graph.RunTransaction("Connect", () =>
                {
                    if (picked != null) graph.Disconnect(picked);
                    graph.Connect(from, target);
                });
            }
            return;
        }

        // dropped on empty space
        if (picked != null) graph.Disconnect(picked);
        _ed.RaiseConnectionDropped(from, g);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _hoverTimer.Stop();
        _ed.HideHover();
        if (_hoverPort != null || _hoverConnection != null || _hoverNode != null)
        {
            _hoverPort = null;
            _hoverConnection = null;
            _hoverNode = null;
            InvalidateVisual();
        }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_mode == Mode.Connect)
        {
            _connectFrom = null;
            _pickedConnection = null;
        }
        _mode = Mode.None;
        _rightDown = false;
        InvalidateVisual();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        var screen = e.GetPosition(this);
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            _ed.SetView(new Point(Offset.X + e.Delta / 2.0, Offset.Y));
        }
        else
        {
            var factor = Math.Pow(1.0015, e.Delta);
            _ed.ZoomAt(screen, Zoom * factor);
        }
        e.Handled = true;
    }

    // ---------------------------------------------------------------------------------------------------------------- hover tips

    private void ShowTip()
    {
        string? text = null;
        Brush? accent = null;
        if (_hoverPort is { } port)
        {
            text = $"{(port.Name.Length > 0 ? port.Name : "Flow")}  ({port.DataType})";
            if (ShowsValue(port)) text += $"\nValue: {(port.DefaultValue is bool b ? (b ? "true" : "false") : ValueText(port))}";
            if (!string.IsNullOrEmpty(port.Description)) text += "\n" + port.Description;
            accent = _ed.TypeBrush(port);
        }
        else if (_hoverNode is { } node && !string.IsNullOrEmpty(node.Description))
        {
            text = node.Title + "\n" + node.Description;
            accent = _ed.HeaderBrushOf(node);
        }
        else if (_hoverConnection is { } connection)
        {
            text = $"{connection.From.Node?.Title}.{connection.From.Name}  ->  {connection.To.Node?.Title}.{connection.To.Name}\nAlt+click or select and press Delete to remove";
            accent = _ed.TypeBrush(connection.From);
        }
        if (text == null) return;
        _ed.ShowHover(this, new Rect(_hoverPoint.X + 12, _hoverPoint.Y + 10, 1, 1), text, accent);
    }

    // ---------------------------------------------------------------------------------------------------------------- value editor

    private void BeginEditValue(GraphNode node, GraphPort port, Rect box)
    {
        _editingPort = port;
        var screenTopLeft = ToScreen(new Point(node.X + box.X, node.Y + box.Y));
        var width = Math.Max(60, box.Width * Zoom);
        var rect = new Rect(screenTopLeft.X, screenTopLeft.Y, width, Math.Max(20, box.Height * Zoom));
        _valueEditorRect = rect;
        _valueEditor.FontSize = Math.Max(9, LabelSize * Zoom);
        _valueEditor.Text = port.DefaultValue is double d ? d.ToString("0.#####", CultureInfo.InvariantCulture) : Convert.ToString(port.DefaultValue, CultureInfo.InvariantCulture) ?? string.Empty;
        _valueEditor.Visibility = Visibility.Visible;
        InvalidateArrange();
        UpdateLayout();
        _valueEditor.Focus();
        _valueEditor.SelectAll();
    }

    private void OnValueEditorKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitValue(true);
            Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CommitValue(false);
            Focus();
            e.Handled = true;
        }
    }

    private void CommitValue(bool accept)
    {
        var port = _editingPort;
        if (port == null) return;
        _editingPort = null;
        var text = _valueEditor.Text;
        _valueEditor.Visibility = Visibility.Collapsed;
        if (!accept || Graph == null) return;
        object? value = port.DefaultValue switch
        {
            int => int.TryParse(text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var i) || int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out i) ? i : port.DefaultValue,
            double or float => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) || double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out d) ? d : port.DefaultValue,
            _ => text,
        };
        Graph.SetDefaultValue(port, value);
    }

    // ---------------------------------------------------------------------------------------------------------------- keyboard

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (IsInsideHosted(e.OriginalSource as DependencyObject) || IsInsideHosted(Keyboard.FocusedElement as DependencyObject)) return;
        var modifiers = Keyboard.Modifiers;
        var ctrl = modifiers.HasFlag(ModifierKeys.Control);
        var shift = modifiers.HasFlag(ModifierKeys.Shift);
        var alt = modifiers.HasFlag(ModifierKeys.Alt);
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        e.Handled = true;
        switch (key)
        {
            case Key.Delete or Key.Back:
                _ed.DeleteSelection();
                break;
            case Key.A when ctrl:
                _ed.SelectAll();
                break;
            case Key.C when ctrl:
                _ed.Copy();
                break;
            case Key.X when ctrl:
                _ed.Cut();
                break;
            case Key.V when ctrl:
                _ed.Paste(ToGraph(_lastMouse));
                break;
            case Key.D when ctrl:
                _ed.Duplicate();
                break;
            case Key.Z when ctrl && !shift:
                _ed.Undo();
                break;
            case Key.Y when ctrl || (key == Key.Z && ctrl && shift):
            case Key.Z when ctrl && shift:
                _ed.Redo();
                break;
            case Key.F when !ctrl:
                _ed.ZoomToFit();
                break;
            case Key.Home:
                _ed.ZoomToFit(Graph?.Nodes);
                break;
            case Key.C when !ctrl:
                _ed.CommentSelection();
                break;
            case Key.Space:
                _ed.ShowPalette(ToGraph(_lastMouse));
                break;
            case Key.Escape:
                if (_mode == Mode.Connect)
                {
                    _connectFrom = null;
                    _pickedConnection = null;
                    _mode = Mode.None;
                    if (IsMouseCaptured) ReleaseMouseCapture();
                    InvalidateVisual();
                }
                else
                {
                    _ed.ClearSelection();
                }
                break;
            case Key.Left when alt && !ctrl:
                _ed.ExitSubGraph();
                break;
            case Key.Left or Key.Right or Key.Up or Key.Down:
                Nudge(key, alt ? 1 : _ed.GridSize);
                break;
            default:
                e.Handled = false;
                break;
        }
    }

    private void Nudge(Key key, double amount)
    {
        if (_ed.IsReadOnly || Graph == null || _ed.SelectedNodes.Count == 0) return;
        var dx = key == Key.Left ? -amount : key == Key.Right ? amount : 0;
        var dy = key == Key.Up ? -amount : key == Key.Down ? amount : 0;
        Graph.MoveNodes(_ed.SelectedNodes.ToList(), dx, dy);
    }

    // ---------------------------------------------------------------------------------------------------------------- context menu

    private void ShowContextMenu(Point screen, Point g)
    {
        var graph = Graph;
        if (graph == null) return;
        var menu = new ContextMenu { PlacementTarget = this };
        void Add(string header, Action action, bool enabled = true, string? gesture = null)
        {
            var item = new MenuItem { Header = header, IsEnabled = enabled, InputGestureText = gesture };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        var canEdit = !_ed.IsReadOnly;

        var port = PortAt(g);
        var node = port == null ? NodeAt(g) : port.Node;
        var connection = port == null && node == null ? ConnectionAt(g) : null;
        var comment = port == null && node == null && connection == null ? CommentTitleAt(g) : null;

        if (port != null)
        {
            Add("Disconnect", () => graph.DisconnectAll(port), canEdit && port.IsConnected);
            menu.Items.Add(new Separator());
        }
        if (node != null)
        {
            if (!_ed.IsSelected(node)) _ed.Select(node);
            Add("Delete", _ed.DeleteSelection, canEdit, "Del");
            Add("Duplicate", _ed.Duplicate, canEdit, "Ctrl+D");
            Add("Copy", _ed.Copy, true, "Ctrl+C");
            Add("Cut", _ed.Cut, canEdit, "Ctrl+X");
            menu.Items.Add(new Separator());
            if (!node.IsReroute) Add(node.IsCollapsed ? "Expand" : "Collapse", () => graph.SetCollapsed(node, !node.IsCollapsed), canEdit);
            Add("Break all connections", () => graph.DisconnectAll(node), canEdit);
            if (node.SubGraph != null) Add("Open sub-graph", () => _ed.EnterSubGraph(node), true, "Double click");
            if (!node.IsReroute) Add("Collapse to sub-graph", () => _ed.CollapseSelectionToSubGraph(), canEdit);
            if (_ed.SelectedNodes.Count > 1) AddAlignMenu(menu, canEdit);
            menu.Items.Add(new Separator());
            Add("Comment selection", () => _ed.CommentSelection(), canEdit, "C");
        }
        else if (connection != null)
        {
            Add("Add reroute here", () => { var r = graph.InsertReroute(connection, g); if (r != null) _ed.Select(r); }, canEdit, "Double click");
            Add("Delete connection", () => graph.Disconnect(connection), canEdit);
        }
        else if (comment != null)
        {
            _ed.SelectComment(comment);
            Add("Delete comment", () => graph.RemoveComment(comment), canEdit);
        }
        else
        {
            Add("Add node...", () => _ed.ShowPalette(g), canEdit && _ed.Library != null, "Space");
            Add("Add comment", () => _ed.CommentSelection(), canEdit, "C");
            Add("Add reroute", () => _ed.AddReroute(g), canEdit);
            if (_ed.SubGraphPath.Count > 0) Add("Back to " + (_ed.SubGraphPath.Count == 1 ? "Graph" : _ed.SubGraphPath[^2].Title), () => _ed.ExitSubGraph(), true, "Alt+Left");
            menu.Items.Add(new Separator());
            Add("Paste", () => _ed.Paste(g), canEdit, "Ctrl+V");
            Add("Select all", _ed.SelectAll, true, "Ctrl+A");
            menu.Items.Add(new Separator());
            Add("Undo", _ed.Undo, canEdit && graph.CanUndo && true, "Ctrl+Z");
            Add("Redo", _ed.Redo, canEdit && graph.CanRedo, "Ctrl+Y");
            menu.Items.Add(new Separator());
            Add("Fit to view", () => _ed.ZoomToFit(graph.Nodes), graph.Nodes.Count > 0, "Home");
        }
        menu.IsOpen = true;
    }

    private void AddAlignMenu(ContextMenu menu, bool enabled)
    {
        var align = new MenuItem { Header = "Align", IsEnabled = enabled };
        foreach (var (text, mode) in new[]
                 {
                     ("Left", GraphAlignment.Left), ("Right", GraphAlignment.Right), ("Top", GraphAlignment.Top), ("Bottom", GraphAlignment.Bottom),
                     ("Center horizontally", GraphAlignment.CenterHorizontally), ("Center vertically", GraphAlignment.CenterVertically),
                     ("Distribute horizontally", GraphAlignment.DistributeHorizontally), ("Distribute vertically", GraphAlignment.DistributeVertically),
                 })
        {
            var item = new MenuItem { Header = text };
            var captured = mode;
            item.Click += (_, _) => _ed.AlignSelected(captured);
            align.Items.Add(item);
        }
        menu.Items.Add(align);
    }
}
