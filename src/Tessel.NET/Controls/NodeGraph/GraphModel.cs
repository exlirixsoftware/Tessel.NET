using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace Tessel.NET.Controls;

/// <summary>Which side of a node a port is on.</summary>
public enum PortDirection
{
    Input,
    Output,
}

/// <summary>What changed in a <see cref="NodeGraph"/>.</summary>
public enum GraphChangeKind
{
    NodeAdded,
    NodeRemoved,
    /// <summary>A node was moved.</summary>
    NodeMoved,
    /// <summary>The title, the ports, the collapsed state or the debug highlight of a node changed.</summary>
    NodeChanged,
    ConnectionAdded,
    ConnectionRemoved,
    /// <summary>The debug highlight of a connection changed.</summary>
    ConnectionChanged,
    CommentAdded,
    CommentRemoved,
    CommentChanged,
    /// <summary>The whole graph was replaced or cleared.</summary>
    Reset,
}

public sealed class GraphChangedEventArgs : EventArgs
{
    internal GraphChangedEventArgs(GraphChangeKind kind, GraphNode? node = null, GraphConnection? connection = null, GraphComment? comment = null)
    {
        Kind = kind;
        Node = node;
        Connection = connection;
        Comment = comment;
    }

    public GraphChangeKind Kind { get; }

    public GraphNode? Node { get; }

    public GraphConnection? Connection { get; }

    public GraphComment? Comment { get; }
}

/// <summary>
/// A pin of a <see cref="GraphNode"/>. A <b>flow</b> port (<see cref="IsFlow"/>) carries the order of execution; the other ports carry values of
/// <see cref="DataType"/> ("float", "bool", "Vector3", ... or "any").
/// </summary>
public sealed class GraphPort
{
    public GraphPort(string name, PortDirection direction, string dataType = "any", bool isFlow = false)
    {
        Name = name;
        Direction = direction;
        DataType = isFlow ? "flow" : dataType;
        IsFlow = isFlow;
        AllowMultiple = direction == PortDirection.Output ? !isFlow : isFlow;
    }

    public Guid Id { get; internal set; } = Guid.NewGuid();

    public string Name { get; }

    public PortDirection Direction { get; }

    public string DataType { get; }

    public bool IsFlow { get; }

    /// <summary>The node the port belongs to.</summary>
    public GraphNode? Node { get; internal set; }

    /// <summary>The value an unconnected data input has; it is shown on the node and can be edited there (bool, number, string).</summary>
    public object? DefaultValue { get; set; }

    /// <summary>Whether several connections may use the port. Data outputs and flow inputs allow it by default.</summary>
    public bool AllowMultiple { get; set; }

    /// <summary>A color of its own; null uses the color of the data type.</summary>
    public Brush? Brush { get; set; }

    /// <summary>Shown in the tooltip.</summary>
    public string? Description { get; set; }

    public object? Tag { get; set; }

    public bool IsConnected => Node?.Graph?.IsConnected(this) == true;

    public override string ToString() => (Node?.Title ?? "?") + "." + Name;
}

/// <summary>One node of a <see cref="NodeGraph"/>: a title, ports and a position.</summary>
public sealed class GraphNode
{
    private double _x;
    private double _y;
    private string _title;
    private bool _collapsed;
    private bool _active;
    private readonly List<GraphPort> _inputs = [];
    private readonly List<GraphPort> _outputs = [];

    public GraphNode(string title, string typeId = "", double x = 0, double y = 0)
    {
        _title = title;
        TypeId = typeId;
        _x = x;
        _y = y;
    }

    public Guid Id { get; internal set; } = Guid.NewGuid();

    /// <summary>Tells your engine what the node does ("Math.Add"); it is saved with the graph.</summary>
    public string TypeId { get; set; }

    public NodeGraph? Graph { get; internal set; }

    public string Title
    {
        get => _title;
        set
        {
            if (_title == value) return;
            _title = value;
            Changed(GraphChangeKind.NodeChanged, true);
        }
    }

    /// <summary>Shown in the tooltip of the node.</summary>
    public string? Description { get; set; }

    /// <summary>Nodes of a category share the color of their header (see <see cref="NodeEditor.CategoryBrushes"/>).</summary>
    public string Category { get; set; } = "General";

    /// <summary>A header color of its own; null uses the color of the category.</summary>
    public Brush? HeaderBrush { get; set; }

    public double X
    {
        get => _x;
        set
        {
            if (_x == value) return;
            _x = value;
            Changed(GraphChangeKind.NodeMoved, false);
        }
    }

    public double Y
    {
        get => _y;
        set
        {
            if (_y == value) return;
            _y = value;
            Changed(GraphChangeKind.NodeMoved, false);
        }
    }

    public Point Position
    {
        get => new(_x, _y);
        set
        {
            if (_x == value.X && _y == value.Y) return;
            _x = value.X;
            _y = value.Y;
            Changed(GraphChangeKind.NodeMoved, false);
        }
    }

    /// <summary>A collapsed node shows only the ports that are connected.</summary>
    public bool IsCollapsed
    {
        get => _collapsed;
        set
        {
            if (_collapsed == value) return;
            _collapsed = value;
            Changed(GraphChangeKind.NodeChanged, true);
        }
    }

    /// <summary>Draws a glow around the node, for showing which node a running graph is at.</summary>
    public bool IsActive
    {
        get => _active;
        set
        {
            if (_active == value) return;
            _active = value;
            Changed(GraphChangeKind.NodeChanged, false);
        }
    }

    public object? Tag { get; set; }

    /// <summary>A reroute node is a small dot with one input and one output that bends a wire; see <see cref="CreateReroute"/>.</summary>
    public bool IsReroute { get; internal set; }

    /// <summary>
    /// Makes a reroute node: a dot you can drop on a wire to bend it or to split it into several. Its ports take the type of the wire that arrives
    /// (data) or are flow ports (<paramref name="isFlow"/>).
    /// </summary>
    public static GraphNode CreateReroute(double x = 0, double y = 0, bool isFlow = false)
    {
        var node = new GraphNode(string.Empty, "Reroute", x, y) { IsReroute = true, Category = "Reroute" };
        if (isFlow)
        {
            node.AddFlowInput();
            node.AddFlowOutput();
        }
        else
        {
            node.AddInput(string.Empty, "any");
            node.AddOutput(string.Empty, "any");
        }
        return node;
    }

    private NodeGraph? _subGraph;

    /// <summary>
    /// A graph inside the node (a function, a macro, a collapsed group). The editor shows an "open" button on the node and a double click enters it.
    /// What the ports of the node mean for the inner graph is up to your engine; the inner graph usually has <c>Graph.Inputs</c> and
    /// <c>Graph.Outputs</c> boundary nodes (see <see cref="NodeGraph.CollapseToSubGraph"/>).
    /// </summary>
    public NodeGraph? SubGraph
    {
        get => _subGraph;
        set
        {
            if (ReferenceEquals(_subGraph, value)) return;
            if (_subGraph != null) _subGraph.OwnerNode = null;
            _subGraph = value;
            if (value != null) value.OwnerNode = this;
            Changed(GraphChangeKind.NodeChanged, true);
        }
    }

    /// <summary>Values of your own that are saved with the node (a color, a number a custom <see cref="Content"/> edits).</summary>
    public Dictionary<string, string> Data { get; } = [];

    /// <summary>Makes the custom content of the node when it is first shown; nodes made from a <see cref="NodeTemplate"/> get its factory, and loaded nodes find it by <see cref="TypeId"/> in the library of the editor.</summary>
    public Func<GraphNode, FrameworkElement>? ContentFactory { get; set; }

    private FrameworkElement? _content;

    /// <summary>
    /// A control shown inside the node under its ports (a slider, a color picker, a preview). The editor hosts it, scales it with the zoom and keeps it
    /// behind the nodes that overlap it. It is not saved: keep its values in <see cref="Data"/> or in port values.
    /// </summary>
    public FrameworkElement? Content
    {
        get => _content;
        set
        {
            if (ReferenceEquals(_content, value)) return;
            _content = value;
            Changed(GraphChangeKind.NodeChanged, true);
        }
    }

    internal void SetContentSilently(FrameworkElement? element)
    {
        _content = element;
        LayoutValid = false;
    }

    /// <summary>The size reserved for the content before it is created (it is measured afterwards).</summary>
    public Size ContentSize { get; set; } = new(160, 32);

    public IReadOnlyList<GraphPort> Inputs => _inputs;

    public IReadOnlyList<GraphPort> Outputs => _outputs;

    public IEnumerable<GraphPort> Ports => _inputs.Concat(_outputs);

    internal bool LayoutValid;
    internal object? LayoutCache;

    private void Changed(GraphChangeKind kind, bool layout)
    {
        if (layout) LayoutValid = false;
        Graph?.Raise(new GraphChangedEventArgs(kind, this));
    }

    public GraphPort AddInput(string name, string dataType = "any", object? defaultValue = null) => AddPort(new GraphPort(name, PortDirection.Input, dataType) { DefaultValue = defaultValue });

    public GraphPort AddOutput(string name, string dataType = "any") => AddPort(new GraphPort(name, PortDirection.Output, dataType));

    /// <summary>Adds a flow (execution) input; an empty name shows just an arrow.</summary>
    public GraphPort AddFlowInput(string name = "") => AddPort(new GraphPort(name, PortDirection.Input, "flow", true));

    public GraphPort AddFlowOutput(string name = "") => AddPort(new GraphPort(name, PortDirection.Output, "flow", true));

    public GraphPort AddPort(GraphPort port)
    {
        port.Node = this;
        (port.Direction == PortDirection.Input ? _inputs : _outputs).Add(port);
        Changed(GraphChangeKind.NodeChanged, true);
        return port;
    }

    /// <summary>Removes a port and the connections that use it.</summary>
    public void RemovePort(GraphPort port)
    {
        Graph?.DisconnectAll(port);
        if (!(port.Direction == PortDirection.Input ? _inputs : _outputs).Remove(port)) return;
        port.Node = null;
        Changed(GraphChangeKind.NodeChanged, true);
    }

    public GraphPort? FindPort(string name, PortDirection? direction = null) =>
        Ports.FirstOrDefault(p => p.Name == name && (direction == null || p.Direction == direction));

    public override string ToString() => Title;
}

/// <summary>A wire from an output port to an input port.</summary>
public sealed class GraphConnection
{
    private bool _active;

    internal GraphConnection(GraphPort from, GraphPort to)
    {
        From = from;
        To = to;
    }

    public Guid Id { get; internal set; } = Guid.NewGuid();

    /// <summary>The output port.</summary>
    public GraphPort From { get; }

    /// <summary>The input port.</summary>
    public GraphPort To { get; }

    /// <summary>Draws the wire with a glow, for showing where a running graph passes.</summary>
    public bool IsActive
    {
        get => _active;
        set
        {
            if (_active == value) return;
            _active = value;
            From.Node?.Graph?.Raise(new GraphChangedEventArgs(GraphChangeKind.ConnectionChanged, null, this));
        }
    }

    public object? Tag { get; set; }

    public override string ToString() => From + " -> " + To;
}

/// <summary>A titled box drawn behind nodes to group them; moving it moves the nodes inside.</summary>
public sealed class GraphComment
{
    private string _title;
    private double _x;
    private double _y;
    private double _width;
    private double _height;

    public GraphComment(string title, double x, double y, double width, double height)
    {
        _title = title;
        _x = x;
        _y = y;
        _width = width;
        _height = height;
    }

    public Guid Id { get; internal set; } = Guid.NewGuid();

    public NodeGraph? Graph { get; internal set; }

    public string Title
    {
        get => _title;
        set => Set(ref _title, value);
    }

    public double X
    {
        get => _x;
        set => Set(ref _x, value);
    }

    public double Y
    {
        get => _y;
        set => Set(ref _y, value);
    }

    public double Width
    {
        get => _width;
        set => Set(ref _width, Math.Max(60, value));
    }

    public double Height
    {
        get => _height;
        set => Set(ref _height, Math.Max(40, value));
    }

    /// <summary>The color of the box; null uses the comment color of the editor.</summary>
    public Color? Color { get; set; }

    public Rect Bounds => new(_x, _y, _width, _height);

    private void Set<T>(ref T field, T value)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Graph?.Raise(new GraphChangedEventArgs(GraphChangeKind.CommentChanged, null, null, this));
    }
}
