using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Tessel.NET.Controls;

/// <summary>How <see cref="NodeEditor.AlignSelected"/> lines the selected nodes up.</summary>
public enum GraphAlignment
{
    Left,
    Right,
    Top,
    Bottom,
    CenterHorizontally,
    CenterVertically,
    DistributeHorizontally,
    DistributeVertically,
}

/// <summary>Raised when a node is double clicked. A node that has a sub-graph is entered unless <see cref="Handled"/> is set.</summary>
public sealed class NodeDoubleClickedEventArgs : EventArgs
{
    internal NodeDoubleClickedEventArgs(GraphNode node) => Node = node;

    public GraphNode Node { get; }

    public bool Handled { get; set; }
}

/// <summary>Raised when a connection that was dragged from a port is dropped on empty space.</summary>
public sealed class ConnectionDroppedEventArgs : EventArgs
{
    internal ConnectionDroppedEventArgs(GraphPort port, Point position)
    {
        Port = port;
        Position = position;
    }

    /// <summary>The port the connection was dragged from.</summary>
    public GraphPort Port { get; }

    /// <summary>Where it was dropped, in graph coordinates.</summary>
    public Point Position { get; }

    /// <summary>Set to true to stop the editor from opening the node search.</summary>
    public bool Handled { get; set; }
}

/// <summary>
/// A node graph editor for visual scripting: nodes with typed ports, wires, pan and zoom, selection, comment boxes, a minimap, copy and paste, align,
/// undo and redo, and a search to add nodes (Space, a double click on empty space, or dropping a wire there). It edits a <see cref="NodeGraph"/>; what
/// the nodes do is up to your engine. Everything is drawn by the control and only what is in view, so large graphs stay fast.
/// <code>&lt;tessel:NodeEditor Graph="{Binding Graph}" Library="{Binding Nodes}" /&gt;</code>
/// </summary>
[TemplatePart(Name = "PART_Surface", Type = typeof(Border))]
[TemplatePart(Name = "PART_PalettePopup", Type = typeof(Popup))]
[TemplatePart(Name = "PART_PaletteBox", Type = typeof(TextBox))]
[TemplatePart(Name = "PART_PaletteList", Type = typeof(ListBox))]
[TemplatePart(Name = "PART_PaletteHint", Type = typeof(TextBlock))]
[TemplatePart(Name = "PART_HoverPopup", Type = typeof(Popup))]
[TemplatePart(Name = "PART_HoverText", Type = typeof(TextBlock))]
[TemplatePart(Name = "PART_HoverAccent", Type = typeof(Border))]
[TemplatePart(Name = "PART_ZoomText", Type = typeof(TextBlock))]
public class NodeEditor : Control
{
    private static string _clipboardJson = string.Empty;

    private readonly HashSet<GraphNode> _selected = [];
    private NodeGraphSurface? _surface;
    private Popup? _palettePopup;
    private TextBox? _paletteBox;
    private ListBox? _paletteList;
    private TextBlock? _paletteHint;
    private Popup? _hoverPopup;
    private TextBlock? _hoverText;
    private Border? _hoverAccent;
    private TextBlock? _zoomText;
    private Point _paletteGraphPoint;
    private GraphPort? _paletteContext;
    private Point _viewOffset = new(60, 60);
    private NodeGraph? _subscribed;
    private readonly List<GraphNode> _path = [];
    private readonly Dictionary<NodeGraph, (Point Offset, double Zoom)> _views = [];
    private bool _themeHooked;

    static NodeEditor()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(NodeEditor), new FrameworkPropertyMetadata(typeof(NodeEditor)));
        FocusableProperty.OverrideMetadata(typeof(NodeEditor), new FrameworkPropertyMetadata(false));
    }

    public NodeEditor()
    {
        SetCurrentValue(GraphProperty, new NodeGraph());
        Loaded += (_, _) =>
        {
            if (_themeHooked) return;
            _themeHooked = true;
            Theming.ThemeManager.ThemeChanged += OnThemeChanged;
            InvalidateSurface(true);
        };
        Unloaded += (_, _) =>
        {
            Theming.ThemeManager.ThemeChanged -= OnThemeChanged;
            _themeHooked = false;
        };
        InitializeBrushes();
    }

    // ---------------------------------------------------------------------------------------------------------------- properties

    private static DependencyProperty Register<T>(string name, T defaultValue, Action<NodeEditor, DependencyPropertyChangedEventArgs>? changed = null, CoerceValueCallback? coerce = null, FrameworkPropertyMetadataOptions options = FrameworkPropertyMetadataOptions.None) =>
        DependencyProperty.Register(name, typeof(T), typeof(NodeEditor), new FrameworkPropertyMetadata(defaultValue, options, changed == null ? null : (d, e) => changed((NodeEditor)d, e), coerce));

    private static void Redraw(NodeEditor editor, DependencyPropertyChangedEventArgs e) => editor.InvalidateSurface(false);

    private static void Restyle(NodeEditor editor, DependencyPropertyChangedEventArgs e) => editor.InvalidateSurface(true);

    public static readonly DependencyProperty GraphProperty = Register<NodeGraph?>(nameof(Graph), null, (d, e) => d.OnGraphChanged((NodeGraph?)e.OldValue, (NodeGraph?)e.NewValue));

    public static readonly DependencyProperty LibraryProperty = Register<NodeLibrary?>(nameof(Library), null, (d, _) => d._surface?.RequestContentScan());

    public static readonly DependencyProperty ZoomProperty = Register(nameof(Zoom), 1.0, (d, e) => d.OnZoomChanged((double)e.OldValue), (d, v) => Math.Clamp((double)v, ((NodeEditor)d).MinZoom, ((NodeEditor)d).MaxZoom), FrameworkPropertyMetadataOptions.BindsTwoWayByDefault);

    public static readonly DependencyProperty MinZoomProperty = Register(nameof(MinZoom), 0.15, (d, _) => d.CoerceValue(ZoomProperty));

    public static readonly DependencyProperty MaxZoomProperty = Register(nameof(MaxZoom), 2.5, (d, _) => d.CoerceValue(ZoomProperty));

    public static readonly DependencyProperty ShowGridProperty = Register(nameof(ShowGrid), true, Redraw);

    public static readonly DependencyProperty ShowMinimapProperty = Register(nameof(ShowMinimap), true, Redraw);

    public static readonly DependencyProperty SnapToGridProperty = Register(nameof(SnapToGrid), true);

    public static readonly DependencyProperty GridSizeProperty = Register(nameof(GridSize), 24.0, Redraw, (_, v) => Math.Max(4, (double)v));

    public static readonly DependencyProperty IsReadOnlyProperty = Register(nameof(IsReadOnly), false, Redraw);

    public static readonly DependencyProperty GridBrushProperty = Register<Brush?>(nameof(GridBrush), null, Redraw);

    public static readonly DependencyProperty GridMajorBrushProperty = Register<Brush?>(nameof(GridMajorBrush), null, Redraw);

    public static readonly DependencyProperty NodeBackgroundProperty = Register<Brush?>(nameof(NodeBackground), null, Redraw);

    public static readonly DependencyProperty NodeBorderBrushProperty = Register<Brush?>(nameof(NodeBorderBrush), null, Redraw);

    public static readonly DependencyProperty FlowBrushProperty = Register<Brush?>(nameof(FlowBrush), null, Redraw);

    public static readonly DependencyProperty SelectionBrushProperty = Register<Brush?>(nameof(SelectionBrush), null, Redraw);

    public static readonly DependencyProperty ActiveBrushProperty = Register<Brush?>(nameof(ActiveBrush), null, Redraw);

    public static readonly DependencyProperty HeaderForegroundProperty = Register<Brush?>(nameof(HeaderForeground), null, Restyle);

    public static readonly DependencyProperty PortLabelBrushProperty = Register<Brush?>(nameof(PortLabelBrush), null, Restyle);

    public static readonly DependencyProperty ValueBackgroundBrushProperty = Register<Brush?>(nameof(ValueBackgroundBrush), null, Redraw);

    public static readonly DependencyProperty SelectionBoxBrushProperty = Register<Brush?>(nameof(SelectionBoxBrush), null, Redraw);

    public static readonly DependencyProperty MinimapBackgroundProperty = Register<Brush?>(nameof(MinimapBackground), null, Redraw);

    /// <summary>The graph that is edited. A new empty one is created for you.</summary>
    public NodeGraph? Graph
    {
        get => (NodeGraph?)GetValue(GraphProperty);
        set => SetValue(GraphProperty, value);
    }

    /// <summary>The kinds of nodes the user can add; without it the node search stays closed.</summary>
    public NodeLibrary? Library
    {
        get => (NodeLibrary?)GetValue(LibraryProperty);
        set => SetValue(LibraryProperty, value);
    }

    public double Zoom
    {
        get => (double)GetValue(ZoomProperty);
        set => SetValue(ZoomProperty, value);
    }

    public double MinZoom
    {
        get => (double)GetValue(MinZoomProperty);
        set => SetValue(MinZoomProperty, value);
    }

    public double MaxZoom
    {
        get => (double)GetValue(MaxZoomProperty);
        set => SetValue(MaxZoomProperty, value);
    }

    public bool ShowGrid
    {
        get => (bool)GetValue(ShowGridProperty);
        set => SetValue(ShowGridProperty, value);
    }

    public bool ShowMinimap
    {
        get => (bool)GetValue(ShowMinimapProperty);
        set => SetValue(ShowMinimapProperty, value);
    }

    /// <summary>Moved nodes jump to the grid.</summary>
    public bool SnapToGrid
    {
        get => (bool)GetValue(SnapToGridProperty);
        set => SetValue(SnapToGridProperty, value);
    }

    public double GridSize
    {
        get => (double)GetValue(GridSizeProperty);
        set => SetValue(GridSizeProperty, value);
    }

    /// <summary>Blocks every edit; the view can still be moved and nodes selected.</summary>
    public bool IsReadOnly
    {
        get => (bool)GetValue(IsReadOnlyProperty);
        set => SetValue(IsReadOnlyProperty, value);
    }

    public Brush? GridBrush { get => (Brush?)GetValue(GridBrushProperty); set => SetValue(GridBrushProperty, value); }

    public Brush? GridMajorBrush { get => (Brush?)GetValue(GridMajorBrushProperty); set => SetValue(GridMajorBrushProperty, value); }

    public Brush? NodeBackground { get => (Brush?)GetValue(NodeBackgroundProperty); set => SetValue(NodeBackgroundProperty, value); }

    public Brush? NodeBorderBrush { get => (Brush?)GetValue(NodeBorderBrushProperty); set => SetValue(NodeBorderBrushProperty, value); }

    /// <summary>The color of flow (execution) ports and wires; it follows the theme. <see cref="TypeBrushes"/> with the key "flow" overrides it.</summary>
    public Brush? FlowBrush { get => (Brush?)GetValue(FlowBrushProperty); set => SetValue(FlowBrushProperty, value); }

    public Brush? SelectionBrush { get => (Brush?)GetValue(SelectionBrushProperty); set => SetValue(SelectionBrushProperty, value); }

    public Brush? ActiveBrush { get => (Brush?)GetValue(ActiveBrushProperty); set => SetValue(ActiveBrushProperty, value); }

    public Brush? HeaderForeground { get => (Brush?)GetValue(HeaderForegroundProperty); set => SetValue(HeaderForegroundProperty, value); }

    public Brush? PortLabelBrush { get => (Brush?)GetValue(PortLabelBrushProperty); set => SetValue(PortLabelBrushProperty, value); }

    public Brush? ValueBackgroundBrush { get => (Brush?)GetValue(ValueBackgroundBrushProperty); set => SetValue(ValueBackgroundBrushProperty, value); }

    public Brush? SelectionBoxBrush { get => (Brush?)GetValue(SelectionBoxBrushProperty); set => SetValue(SelectionBoxBrushProperty, value); }

    public Brush? MinimapBackground { get => (Brush?)GetValue(MinimapBackgroundProperty); set => SetValue(MinimapBackgroundProperty, value); }

    /// <summary>The color of the ports and wires of each data type (the key is the type name). Add your own types here.</summary>
    public Dictionary<string, Brush> TypeBrushes { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The header color of each node category.</summary>
    public Dictionary<string, Brush> CategoryBrushes { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The graph that is shown: <see cref="Graph"/>, or the sub-graph that was entered.</summary>
    public NodeGraph? ActiveGraph => _path.Count == 0 ? Graph : _path[^1].SubGraph;

    /// <summary>The nodes whose sub-graphs were entered to get to <see cref="ActiveGraph"/> (empty at the top level).</summary>
    public IReadOnlyList<GraphNode> SubGraphPath => _path;

    public IReadOnlyCollection<GraphNode> SelectedNodes => _selected;

    public GraphConnection? SelectedConnection { get; private set; }

    public GraphComment? SelectedComment { get; private set; }

    /// <summary>Where the graph origin is on the screen (device independent pixels).</summary>
    public Point ViewOffset
    {
        get => _viewOffset;
        set
        {
            _viewOffset = value;
            InvalidateSurface(false);
            ViewChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Raised when the selection changes.</summary>
    public event EventHandler? SelectionChanged;

    /// <summary>Raised when a node is double clicked (open your own details for it; set Handled to stop the editor from entering a sub-graph).</summary>
    public event EventHandler<NodeDoubleClickedEventArgs>? NodeDoubleClicked;

    /// <summary>Raised when the editor shows another graph: a sub-graph was entered or left.</summary>
    public event EventHandler? ActiveGraphChanged;

    /// <summary>Raised when a connection dragged from a port is dropped on empty space. By default the node search opens.</summary>
    public event EventHandler<ConnectionDroppedEventArgs>? ConnectionDropped;

    /// <summary>Raised when the view is panned or zoomed.</summary>
    public event EventHandler? ViewChanged;

    // ---------------------------------------------------------------------------------------------------------------- brushes

    private static Brush Solid(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    private void InitializeBrushes()
    {
        foreach (var (name, color) in new[]
                 {
                     ("bool", "#E5534B"), ("int", "#38B2A4"), ("float", "#7DC243"), ("double", "#7DC243"), ("string", "#D86CC2"), ("Vector3", "#F2C94C"),
                     ("Vector2", "#F2994A"), ("object", "#4C8BF5"), ("Color", "#F28CB1"), ("any", "#9AA0A6"),
                 })
        {
            TypeBrushes[name] = Solid(color);
        }
        foreach (var (name, color) in new[]
                 {
                     ("Events", "#B3322F"), ("Flow", "#56677A"), ("Math", "#2E8B57"), ("Variables", "#3A7CA5"), ("Logic", "#B8712D"), ("Debug", "#8553B0"), ("Functions", "#2F6FD0"),
                     ("General", "#4B5563"),
                 })
        {
            CategoryBrushes[name] = Solid(color);
        }
    }

    private static readonly string[] FallbackColors = ["#C96F4A", "#4A9CC9", "#9A6FC9", "#6FA85A", "#C9A24A", "#C94A7F", "#4AC9B2", "#7A86C9"];

    private static Brush FallbackBrush(string key)
    {
        var hash = 17;
        foreach (var ch in key.ToLowerInvariant()) hash = hash * 31 + ch;
        return Solid(FallbackColors[(hash & 0x7FFFFFFF) % FallbackColors.Length]);
    }

    private readonly Dictionary<string, Brush> _fallbacks = new(StringComparer.OrdinalIgnoreCase);

    internal Brush TypeBrush(GraphPort port)
    {
        if (port.Brush != null) return port.Brush;
        var type = port.Node?.IsReroute == true && ActiveGraph != null ? ActiveGraph.GetEffectiveType(port) : port.DataType;
        if (TypeBrushes.TryGetValue(type, out var known)) return known;
        if (port.IsFlow) return FlowBrush ?? Foreground;
        if (!_fallbacks.TryGetValue(type, out var made)) _fallbacks[type] = made = FallbackBrush(type);
        return made;
    }

    internal Brush HeaderBrushOf(GraphNode node)
    {
        if (node.HeaderBrush != null) return node.HeaderBrush;
        if (CategoryBrushes.TryGetValue(node.Category, out var known)) return known;
        if (!_fallbacks.TryGetValue("cat:" + node.Category, out var made)) _fallbacks["cat:" + node.Category] = made = FallbackBrush(node.Category);
        return made;
    }

    // ---------------------------------------------------------------------------------------------------------------- template

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (_paletteBox != null) _paletteBox.PreviewKeyDown -= OnPaletteKey;
        if (_paletteBox != null) _paletteBox.TextChanged -= OnPaletteText;
        if (_paletteList != null) _paletteList.PreviewMouseLeftButtonUp -= OnPaletteClick;

        _surface = new NodeGraphSurface(this);
        if (GetTemplateChild("PART_Surface") is Border host) host.Child = _surface;
        _palettePopup = GetTemplateChild("PART_PalettePopup") as Popup;
        _paletteBox = GetTemplateChild("PART_PaletteBox") as TextBox;
        _paletteList = GetTemplateChild("PART_PaletteList") as ListBox;
        _paletteHint = GetTemplateChild("PART_PaletteHint") as TextBlock;
        _hoverPopup = GetTemplateChild("PART_HoverPopup") as Popup;
        _hoverText = GetTemplateChild("PART_HoverText") as TextBlock;
        _hoverAccent = GetTemplateChild("PART_HoverAccent") as Border;
        _zoomText = GetTemplateChild("PART_ZoomText") as TextBlock;
        if (_paletteBox != null)
        {
            _paletteBox.PreviewKeyDown += OnPaletteKey;
            _paletteBox.TextChanged += OnPaletteText;
        }
        if (_paletteList != null) _paletteList.PreviewMouseLeftButtonUp += OnPaletteClick;
        UpdateZoomText();
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == FontFamilyProperty || e.Property == FontSizeProperty) InvalidateSurface(true);
    }

    private void OnThemeChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(() => InvalidateSurface(true));

    internal void InvalidateSurface(bool restyle)
    {
        _surface?.Invalidate(restyle);
    }

    private void UpdateZoomText()
    {
        if (_zoomText != null) _zoomText.Text = $"{Zoom * 100:0}%";
    }

    private void OnZoomChanged(double oldValue)
    {
        UpdateZoomText();
        InvalidateSurface(false);
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Subscribe(NodeGraph? graph)
    {
        if (ReferenceEquals(_subscribed, graph)) return;
        if (_subscribed != null) _subscribed.Changed -= OnGraphModelChanged;
        _subscribed = graph;
        if (graph != null) graph.Changed += OnGraphModelChanged;
    }

    private void OnGraphChanged(NodeGraph? old, NodeGraph? graph)
    {
        _path.Clear();
        _views.Clear();
        Subscribe(graph);
        _selected.Clear();
        SelectedConnection = null;
        SelectedComment = null;
        _surface?.Invalidate(true);
        _surface?.RequestContentScan();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnGraphModelChanged(object? sender, GraphChangedEventArgs e)
    {
        var selectionChanged = false;
        switch (e.Kind)
        {
            case GraphChangeKind.NodeRemoved when e.Node != null:
                selectionChanged = _selected.Remove(e.Node);
                break;
            case GraphChangeKind.ConnectionRemoved when e.Connection != null && e.Connection == SelectedConnection:
                SelectedConnection = null;
                selectionChanged = true;
                break;
            case GraphChangeKind.CommentRemoved when e.Comment != null && e.Comment == SelectedComment:
                SelectedComment = null;
                selectionChanged = true;
                break;
            case GraphChangeKind.Reset:
                _selected.Clear();
                SelectedConnection = null;
                SelectedComment = null;
                selectionChanged = true;
                break;
        }
        _surface?.Invalidate(e.Kind is GraphChangeKind.NodeChanged or GraphChangeKind.Reset);
        if (e.Kind is GraphChangeKind.NodeAdded or GraphChangeKind.NodeChanged or GraphChangeKind.Reset) _surface?.RequestContentScan();
        if (selectionChanged) SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    // ---------------------------------------------------------------------------------------------------------------- sub-graphs

    /// <summary>Shows the sub-graph of a node of the active graph. Returns false when the node has none.</summary>
    public bool EnterSubGraph(GraphNode node)
    {
        var graph = ActiveGraph;
        if (graph == null || node.Graph != graph || node.SubGraph == null) return false;
        SwitchGraph(() => _path.Add(node));
        return true;
    }

    /// <summary>Goes back to the graph that contains the active sub-graph.</summary>
    public bool ExitSubGraph()
    {
        if (_path.Count == 0) return false;
        SwitchGraph(() => _path.RemoveAt(_path.Count - 1));
        return true;
    }

    /// <summary>Goes to a level of the path: 0 is the top level graph.</summary>
    public void NavigateToDepth(int depth)
    {
        depth = Math.Clamp(depth, 0, _path.Count);
        if (depth == _path.Count) return;
        SwitchGraph(() => _path.RemoveRange(depth, _path.Count - depth));
    }

    private void SwitchGraph(Action change)
    {
        var old = ActiveGraph;
        if (old != null) _views[old] = (_viewOffset, Zoom);
        change();
        var graph = ActiveGraph;
        Subscribe(graph);
        _selected.Clear();
        SelectedConnection = null;
        SelectedComment = null;
        HideHover();
        if (_palettePopup is { IsOpen: true }) _palettePopup.IsOpen = false;
        if (graph != null && _views.TryGetValue(graph, out var saved))
        {
            SetCurrentValue(ZoomProperty, saved.Zoom);
            _viewOffset = saved.Offset;
        }
        else
        {
            SetCurrentValue(ZoomProperty, 1.0);
            _viewOffset = new Point(60, 60);
            if (graph != null && graph.Nodes.Count > 0) Dispatcher.BeginInvoke(new Action(() => ZoomToFit()), DispatcherPriority.Loaded);
        }
        InvalidateSurface(true);
        _surface?.RequestContentScan();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        ActiveGraphChanged?.Invoke(this, EventArgs.Empty);
        ViewChanged?.Invoke(this, EventArgs.Empty);
        FocusEditor();
    }

    /// <summary>Moves the selected nodes into a new node with a sub-graph (a function); the wires that crossed the border become its ports.</summary>
    public GraphNode? CollapseSelectionToSubGraph(string title = "Sub-graph")
    {
        if (!CanEdit || _selected.Count == 0) return null;
        var container = ActiveGraph!.CollapseToSubGraph(_selected.ToList(), title);
        if (container != null) Select(container);
        return container;
    }

    /// <summary>Adds a reroute node (a small dot that bends wires) at a point of the graph.</summary>
    public GraphNode? AddReroute(Point graphPoint, bool flow = false)
    {
        if (!CanEdit) return null;
        var node = GraphNode.CreateReroute(SnapValue(graphPoint.X), SnapValue(graphPoint.Y), flow);
        ActiveGraph!.AddNode(node);
        Select(node);
        return node;
    }

    // ---------------------------------------------------------------------------------------------------------------- selection

    public void Select(GraphNode node, bool add = false)
    {
        if (!add)
        {
            _selected.Clear();
            SelectedConnection = null;
            SelectedComment = null;
        }
        _selected.Add(node);
        AfterSelectionChange();
    }

    public void SelectNodes(IEnumerable<GraphNode> nodes, bool add = false)
    {
        if (!add)
        {
            _selected.Clear();
            SelectedConnection = null;
            SelectedComment = null;
        }
        foreach (var node in nodes) _selected.Add(node);
        AfterSelectionChange();
    }

    internal void ToggleSelected(GraphNode node)
    {
        if (!_selected.Remove(node)) _selected.Add(node);
        AfterSelectionChange();
    }

    internal void SelectConnection(GraphConnection? connection)
    {
        _selected.Clear();
        SelectedComment = null;
        SelectedConnection = connection;
        AfterSelectionChange();
    }

    internal void SelectComment(GraphComment? comment)
    {
        _selected.Clear();
        SelectedConnection = null;
        SelectedComment = comment;
        AfterSelectionChange();
    }

    public void SelectAll()
    {
        if (ActiveGraph == null) return;
        SelectNodes(ActiveGraph.Nodes);
    }

    public void ClearSelection()
    {
        if (_selected.Count == 0 && SelectedConnection == null && SelectedComment == null) return;
        _selected.Clear();
        SelectedConnection = null;
        SelectedComment = null;
        AfterSelectionChange();
    }

    private void AfterSelectionChange()
    {
        InvalidateSurface(false);
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    internal bool IsSelected(GraphNode node) => _selected.Contains(node);

    // ---------------------------------------------------------------------------------------------------------------- editing commands

    private bool CanEdit => !IsReadOnly && ActiveGraph != null;

    /// <summary>Deletes the selected nodes (with their connections), the selected connection or the selected comment.</summary>
    public void DeleteSelection()
    {
        if (!CanEdit) return;
        var graph = ActiveGraph!;
        graph.RunTransaction("Delete", () =>
        {
            if (_selected.Count > 0) graph.RemoveNodes(_selected.ToList());
            if (SelectedConnection != null) graph.Disconnect(SelectedConnection);
            if (SelectedComment != null) graph.RemoveComment(SelectedComment);
        });
    }

    public void Undo()
    {
        if (CanEdit) ActiveGraph!.Undo();
    }

    public void Redo()
    {
        if (CanEdit) ActiveGraph!.Redo();
    }

    /// <summary>Copies the selected nodes and the connections between them.</summary>
    public void Copy()
    {
        if (ActiveGraph == null || _selected.Count == 0) return;
        _clipboardJson = GraphSerializer.ToJson(ActiveGraph, ActiveGraph.Nodes.Where(_selected.Contains));
        try
        {
            Clipboard.SetDataObject(_clipboardJson, true);
        }
        catch (ExternalException)
        {
        }
    }

    public void Cut()
    {
        Copy();
        DeleteSelection();
    }

    /// <summary>Pastes the copied nodes with their connections near <paramref name="at"/> (graph coordinates), or next to the originals.</summary>
    public void Paste(Point? at = null)
    {
        if (!CanEdit) return;
        var json = _clipboardJson;
        try
        {
            if (Clipboard.ContainsText() && Clipboard.GetText() is { } text && text.StartsWith("{", StringComparison.Ordinal) && text.Contains("\"nodes\"", StringComparison.Ordinal)) json = text;
        }
        catch (ExternalException)
        {
        }
        if (string.IsNullOrEmpty(json)) return;

        GraphSerializer.Parsed parsed;
        try
        {
            parsed = GraphSerializer.Parse(json, true);
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return;
        }
        if (parsed.Nodes.Count == 0) return;

        var left = parsed.Nodes.Min(n => n.X);
        var top = parsed.Nodes.Min(n => n.Y);
        var offset = at is { } point ? new Vector(point.X - left, point.Y - top) : new Vector(40, 40);
        var graph = ActiveGraph!;
        graph.RunTransaction("Paste", () =>
        {
            foreach (var node in parsed.Nodes)
            {
                node.X += offset.X;
                node.Y += offset.Y;
                graph.AddNode(node);
            }
            foreach (var (from, to) in parsed.Connections) graph.Connect(from, to);
        });
        SelectNodes(parsed.Nodes);
    }

    /// <summary>Copies and pastes the selected nodes next to the originals.</summary>
    public void Duplicate()
    {
        var saved = _clipboardJson;
        Copy();
        Paste(null);
        _clipboardJson = saved.Length > 0 ? saved : _clipboardJson;
    }

    /// <summary>Puts a comment box around the selected nodes (or an empty one in the middle of the view).</summary>
    public GraphComment? CommentSelection(string title = "Comment")
    {
        if (!CanEdit) return null;
        var graph = ActiveGraph!;
        Rect box;
        if (_selected.Count > 0)
        {
            box = _selected.Select(n => NodeBounds(n)).Aggregate(Rect.Union);
            box.Inflate(24, 24);
            box = new Rect(box.X, box.Y - 28, box.Width, box.Height + 28);
        }
        else
        {
            var center = ToGraphPoint(new Point(ActualWidth / 2, ActualHeight / 2));
            box = new Rect(center.X - 150, center.Y - 100, 300, 200);
        }
        var comment = new GraphComment(title, box.X, box.Y, box.Width, box.Height);
        graph.AddComment(comment);
        SelectComment(comment);
        return comment;
    }

    /// <summary>Aligns or spreads out the selected nodes (one undo step).</summary>
    public void AlignSelected(GraphAlignment alignment)
    {
        if (!CanEdit || ActiveGraph == null) return;
        var nodes = _selected.ToList();
        if (nodes.Count < 2) return;
        var bounds = nodes.ToDictionary(n => n, n => NodeBounds(n));
        var old = nodes.ToDictionary(n => n, n => n.Position);
        switch (alignment)
        {
            case GraphAlignment.Left:
                var left = bounds.Values.Min(b => b.Left);
                foreach (var n in nodes) n.X = left;
                break;
            case GraphAlignment.Right:
                var right = bounds.Values.Max(b => b.Right);
                foreach (var n in nodes) n.X = right - bounds[n].Width;
                break;
            case GraphAlignment.Top:
                var top = bounds.Values.Min(b => b.Top);
                foreach (var n in nodes) n.Y = top;
                break;
            case GraphAlignment.Bottom:
                var bottom = bounds.Values.Max(b => b.Bottom);
                foreach (var n in nodes) n.Y = bottom - bounds[n].Height;
                break;
            case GraphAlignment.CenterHorizontally:
                var cy = bounds.Values.Average(b => b.Top + b.Height / 2);
                foreach (var n in nodes) n.Y = cy - bounds[n].Height / 2;
                break;
            case GraphAlignment.CenterVertically:
                var cx = bounds.Values.Average(b => b.Left + b.Width / 2);
                foreach (var n in nodes) n.X = cx - bounds[n].Width / 2;
                break;
            case GraphAlignment.DistributeHorizontally when nodes.Count > 2:
            {
                var ordered = nodes.OrderBy(n => bounds[n].Left).ToList();
                var span = bounds[ordered[^1]].Left - bounds[ordered[0]].Left;
                for (var i = 1; i < ordered.Count - 1; i++) ordered[i].X = bounds[ordered[0]].Left + span * i / (ordered.Count - 1);
                break;
            }
            case GraphAlignment.DistributeVertically when nodes.Count > 2:
            {
                var ordered = nodes.OrderBy(n => bounds[n].Top).ToList();
                var span = bounds[ordered[^1]].Top - bounds[ordered[0]].Top;
                for (var i = 1; i < ordered.Count - 1; i++) ordered[i].Y = bounds[ordered[0]].Top + span * i / (ordered.Count - 1);
                break;
            }
        }
        ActiveGraph.RecordMove(old);
    }

    /// <summary>Creates a node from a template in the graph, selects it and returns it.</summary>
    public GraphNode? AddNode(NodeTemplate template, Point graphPoint)
    {
        if (!CanEdit) return null;
        var node = template.CreateNode(SnapValue(graphPoint.X), SnapValue(graphPoint.Y));
        ActiveGraph!.AddNode(node);
        Select(node);
        return node;
    }

    internal double SnapValue(double value) => SnapToGrid ? Math.Round(value / GridSize) * GridSize : value;

    // ---------------------------------------------------------------------------------------------------------------- view

    public Point ToGraphPoint(Point screen) => new((screen.X - _viewOffset.X) / Zoom, (screen.Y - _viewOffset.Y) / Zoom);

    public Point ToScreenPoint(Point graph) => new(graph.X * Zoom + _viewOffset.X, graph.Y * Zoom + _viewOffset.Y);

    /// <summary>The box of a node in graph coordinates (valid once the editor has been drawn).</summary>
    public Rect NodeBounds(GraphNode node) => _surface?.BoundsOf(node) ?? new Rect(node.X, node.Y, 160, 60);

    /// <summary>Zooms around a screen point.</summary>
    public void ZoomAt(Point screen, double newZoom)
    {
        var before = ToGraphPoint(screen);
        SetCurrentValue(ZoomProperty, newZoom);
        var after = Zoom;
        _viewOffset = new Point(screen.X - before.X * after, screen.Y - before.Y * after);
        InvalidateSurface(false);
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Moves the view so a point of the graph is in the middle.</summary>
    public void CenterOn(Point graphPoint)
    {
        ViewOffset = new Point(ActualWidth / 2 - graphPoint.X * Zoom, ActualHeight / 2 - graphPoint.Y * Zoom);
    }

    public void CenterOn(GraphNode node) => CenterOn(NodeBounds(node).GetCenter());

    /// <summary>Zooms and moves the view so the given nodes (the selection, or all nodes) fill it.</summary>
    public void ZoomToFit(IEnumerable<GraphNode>? nodes = null, double padding = 60)
    {
        var list = (nodes ?? (_selected.Count > 0 ? _selected : ActiveGraph?.Nodes ?? [])).ToList();
        var boxes = list.Select(NodeBounds).ToList();
        if (ActiveGraph != null && nodes == null && _selected.Count == 0) boxes.AddRange(ActiveGraph.Comments.Select(c => c.Bounds));
        if (boxes.Count == 0 || ActualWidth <= 0 || ActualHeight <= 0) return;
        var bounds = boxes.Aggregate(Rect.Union);
        var zoom = Math.Min((ActualWidth - padding * 2) / Math.Max(1, bounds.Width), (ActualHeight - padding * 2) / Math.Max(1, bounds.Height));
        zoom = Math.Clamp(zoom, MinZoom, Math.Min(1.0, MaxZoom));
        SetCurrentValue(ZoomProperty, zoom);
        var center = bounds.GetCenter();
        ViewOffset = new Point(ActualWidth / 2 - center.X * zoom, ActualHeight / 2 - center.Y * zoom);
    }

    /// <summary>Moves the keyboard focus into the graph.</summary>
    public bool FocusEditor()
    {
        ApplyTemplate();
        return _surface?.Focus() == true;
    }

    // ---------------------------------------------------------------------------------------------------------------- node search

    /// <summary>Opens the node search at a point of the graph. With a <paramref name="port"/> only nodes that fit it are listed, and the new node is connected to it.</summary>
    public void ShowPalette(Point graphPoint, GraphPort? port = null)
    {
        if (!CanEdit || Library == null || _palettePopup == null || _paletteBox == null || _surface == null) return;
        _paletteGraphPoint = graphPoint;
        _paletteContext = port;
        var screen = ToScreenPoint(graphPoint);
        _palettePopup.PlacementTarget = _surface;
        _palettePopup.Placement = PlacementMode.Relative;
        _palettePopup.HorizontalOffset = Math.Clamp(screen.X, 0, Math.Max(0, ActualWidth - 330));
        _palettePopup.VerticalOffset = Math.Clamp(screen.Y, 0, Math.Max(0, ActualHeight - 360));
        if (_paletteHint != null) _paletteHint.Text = port == null ? "Add a node" : $"Nodes that fit {port.Name.Trim().DefaultIfEmpty("the port")} ({port.DataType})";
        _paletteBox.Text = string.Empty;
        FillPalette();
        _palettePopup.IsOpen = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => _paletteBox.Focus()));
    }

    public void ClosePalette()
    {
        if (_palettePopup is { IsOpen: true })
        {
            _palettePopup.IsOpen = false;
            FocusEditor();
        }
    }

    internal bool IsPaletteOpen => _palettePopup?.IsOpen == true;

    private bool Fits(NodeTemplate template, GraphPort port) => template.Ports.Any(p => FitsPort(p, port));

    private bool FitsPort(PortTemplate candidate, GraphPort port)
    {
        if (candidate.Direction == port.Direction || candidate.IsFlow != port.IsFlow) return false;
        if (candidate.IsFlow) return true;
        var graph = ActiveGraph;
        var rule = graph?.TypesCompatible ?? NodeGraph.DefaultTypesCompatible;
        return port.Direction == PortDirection.Output ? rule(port.DataType, candidate.DataType) : rule(candidate.DataType, port.DataType);
    }

    private void FillPalette()
    {
        if (_paletteList == null || _paletteBox == null || Library == null) return;
        var context = _paletteContext;
        var found = Library.Search(_paletteBox.Text, context == null ? null : t => Fits(t, context));
        _paletteList.ItemsSource = found;
        _paletteList.SelectedIndex = found.Count > 0 ? 0 : -1;
        if (found.Count > 0) _paletteList.ScrollIntoView(found[0]);
        _paletteList.Visibility = found.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnPaletteText(object sender, TextChangedEventArgs e) => FillPalette();

    private void OnPaletteKey(object sender, KeyEventArgs e)
    {
        if (_paletteList == null) return;
        var count = _paletteList.Items.Count;
        switch (e.Key)
        {
            case Key.Down:
                if (count > 0) _paletteList.SelectedIndex = Math.Min(count - 1, _paletteList.SelectedIndex + 1);
                _paletteList.ScrollIntoView(_paletteList.SelectedItem);
                e.Handled = true;
                break;
            case Key.Up:
                if (count > 0) _paletteList.SelectedIndex = Math.Max(0, _paletteList.SelectedIndex - 1);
                _paletteList.ScrollIntoView(_paletteList.SelectedItem);
                e.Handled = true;
                break;
            case Key.Enter:
                AcceptPalette();
                e.Handled = true;
                break;
            case Key.Escape:
                ClosePalette();
                e.Handled = true;
                break;
        }
    }

    private void OnPaletteClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source) return;
        if (ItemsControl.ContainerFromElement(_paletteList, source) is not ListBoxItem { DataContext: NodeTemplate template }) return;
        _paletteList!.SelectedItem = template;
        AcceptPalette();
        e.Handled = true;
    }

    private void AcceptPalette()
    {
        if (_paletteList?.SelectedItem is not NodeTemplate template || ActiveGraph == null)
        {
            ClosePalette();
            return;
        }
        var context = _paletteContext;
        var graph = ActiveGraph;
        var point = _paletteGraphPoint;
        if (_palettePopup != null) _palettePopup.IsOpen = false;
        graph.RunTransaction("Add node", () =>
        {
            var node = AddNode(template, point);
            if (node == null || context == null) return;
            var target = node.Ports.FirstOrDefault(p => p.Direction != context.Direction && p.IsFlow == context.IsFlow && graph.CanConnect(context, p, out _));
            if (target != null) graph.Connect(context, target);
        });
        FocusEditor();
    }

    // ---------------------------------------------------------------------------------------------------------------- called by the surface

    internal void RaiseNodeDoubleClicked(GraphNode node)
    {
        var args = new NodeDoubleClickedEventArgs(node);
        NodeDoubleClicked?.Invoke(this, args);
        if (!args.Handled && node.SubGraph != null) EnterSubGraph(node);
    }

    internal void RaiseConnectionDropped(GraphPort port, Point graphPoint)
    {
        var args = new ConnectionDroppedEventArgs(port, graphPoint);
        ConnectionDropped?.Invoke(this, args);
        if (!args.Handled) ShowPalette(graphPoint, port);
    }

    internal void SetView(Point offset)
    {
        _viewOffset = offset;
        InvalidateSurface(false);
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    internal void ShowHover(FrameworkElement target, Rect rect, string text, Brush? accent)
    {
        if (_hoverPopup == null || _hoverText == null) return;
        _hoverText.Text = text;
        if (_hoverAccent != null) _hoverAccent.Background = accent ?? Brushes.Gray;
        _hoverPopup.PlacementTarget = target;
        _hoverPopup.Placement = PlacementMode.Relative;
        _hoverPopup.HorizontalOffset = Math.Max(0, rect.Left);
        _hoverPopup.VerticalOffset = rect.Bottom + 2;
        _hoverPopup.IsOpen = true;
    }

    internal void HideHover()
    {
        if (_hoverPopup is { IsOpen: true }) _hoverPopup.IsOpen = false;
    }
}

internal static class NodeEditorExtensions
{
    public static Point GetCenter(this Rect rect) => new(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);

    public static string DefaultIfEmpty(this string text, string fallback) => string.IsNullOrWhiteSpace(text) ? fallback : text;
}
