using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace Tessel.NET.Controls;

/// <summary>
/// The model of a <see cref="NodeEditor"/>: nodes with ports, the connections between them, comment boxes, and an undo history. Every change
/// made through its methods can be undone; <see cref="Changed"/> tells what happened. The graph knows nothing about what the nodes mean: your
/// engine reads it (see <see cref="ConnectionsOf"/>, <see cref="FlowTargets"/>, <see cref="TopologicalOrder"/>) and runs it.
/// </summary>
public sealed class NodeGraph
{
    private sealed record Command(string Name, Action Undo, Action Redo);

    private readonly List<GraphNode> _nodes = [];
    private readonly List<GraphConnection> _connections = [];
    private readonly List<GraphComment> _comments = [];
    private readonly Dictionary<GraphPort, List<GraphConnection>> _byPort = [];
    private readonly List<Command> _undo = [];
    private readonly List<Command> _redo = [];
    private List<Command>? _transaction;
    private int _transactionDepth;
    private bool _replaying;

    /// <summary>The node that contains this graph as its <see cref="GraphNode.SubGraph"/>, or null for a top level graph.</summary>
    public GraphNode? OwnerNode { get; internal set; }

    public IReadOnlyList<GraphNode> Nodes => _nodes;

    public IReadOnlyList<GraphConnection> Connections => _connections;

    public IReadOnlyList<GraphComment> Comments => _comments;

    /// <summary>Raised after every change, also by undo and redo.</summary>
    public event EventHandler<GraphChangedEventArgs>? Changed;

    /// <summary>Decides whether a value of the first type can be connected to an input of the second; the default allows equal types, "any", and int to float or double.</summary>
    public Func<string, string, bool> TypesCompatible { get; set; } = DefaultTypesCompatible;

    /// <summary>Allows a node to (indirectly) depend on its own value. Loops of the flow ports are always allowed.</summary>
    public bool AllowDataCycles { get; set; }

    public static bool DefaultTypesCompatible(string from, string to)
    {
        if (from.Equals(to, StringComparison.OrdinalIgnoreCase)) return true;
        if (from.Equals("any", StringComparison.OrdinalIgnoreCase) || to.Equals("any", StringComparison.OrdinalIgnoreCase)) return true;
        var integer = from.Equals("int", StringComparison.OrdinalIgnoreCase) || from.Equals("int32", StringComparison.OrdinalIgnoreCase);
        var floating = to.Equals("float", StringComparison.OrdinalIgnoreCase) || to.Equals("double", StringComparison.OrdinalIgnoreCase);
        return integer && floating || from.Equals("float", StringComparison.OrdinalIgnoreCase) && to.Equals("double", StringComparison.OrdinalIgnoreCase);
    }

    internal void Raise(GraphChangedEventArgs args) => Changed?.Invoke(this, args);

    // ---------------------------------------------------------------------------------------------------------------- undo

    public bool CanUndo => _undo.Count > 0 && _transaction == null;

    public bool CanRedo => _redo.Count > 0 && _transaction == null;

    /// <summary>The name of the step Undo would take back ("Add node", "Delete nodes").</summary>
    public string? UndoName => _undo.Count > 0 ? _undo[^1].Name : null;

    public string? RedoName => _redo.Count > 0 ? _redo[^1].Name : null;

    private void Push(Command command)
    {
        if (_replaying) return;
        if (_transaction != null)
        {
            _transaction.Add(command);
            return;
        }
        _undo.Add(command);
        _redo.Clear();
    }

    private void Do(string name, Action redo, Action undo)
    {
        redo();
        Push(new Command(name, undo, redo));
    }

    /// <summary>Makes everything the action changes one undo step.</summary>
    public void RunTransaction(string name, Action action)
    {
        if (_transactionDepth == 0) _transaction = [];
        _transactionDepth++;
        try
        {
            action();
        }
        finally
        {
            _transactionDepth--;
            if (_transactionDepth == 0)
            {
                var steps = _transaction!;
                _transaction = null;
                if (steps.Count > 0)
                {
                    var captured = steps.ToList();
                    Push(new Command(name, () =>
                    {
                        for (var i = captured.Count - 1; i >= 0; i--) captured[i].Undo();
                    }, () =>
                    {
                        foreach (var step in captured) step.Redo();
                    }));
                }
            }
        }
    }

    public bool Undo()
    {
        if (!CanUndo) return false;
        var command = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        _replaying = true;
        try
        {
            command.Undo();
        }
        finally
        {
            _replaying = false;
        }
        _redo.Add(command);
        return true;
    }

    public bool Redo()
    {
        if (!CanRedo) return false;
        var command = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        _replaying = true;
        try
        {
            command.Redo();
        }
        finally
        {
            _replaying = false;
        }
        _undo.Add(command);
        return true;
    }

    public void ClearUndo()
    {
        _undo.Clear();
        _redo.Clear();
    }

    // ---------------------------------------------------------------------------------------------------------------- raw changes (no undo)

    private void RawAddNode(GraphNode node, int index)
    {
        node.Graph = this;
        foreach (var port in node.Ports) port.Node = node;
        node.LayoutValid = false;
        _nodes.Insert(Math.Clamp(index, 0, _nodes.Count), node);
        Raise(new GraphChangedEventArgs(GraphChangeKind.NodeAdded, node));
    }

    private void RawRemoveNode(GraphNode node)
    {
        if (!_nodes.Remove(node)) return;
        node.Graph = null;
        Raise(new GraphChangedEventArgs(GraphChangeKind.NodeRemoved, node));
    }

    private void RawAddConnection(GraphConnection connection, int index)
    {
        _connections.Insert(Math.Clamp(index, 0, _connections.Count), connection);
        foreach (var port in new[] { connection.From, connection.To })
        {
            if (!_byPort.TryGetValue(port, out var list)) _byPort[port] = list = [];
            list.Add(connection);
        }
        InvalidateLayout(connection);
        Raise(new GraphChangedEventArgs(GraphChangeKind.ConnectionAdded, null, connection));
    }

    private void RawRemoveConnection(GraphConnection connection)
    {
        if (!_connections.Remove(connection)) return;
        foreach (var port in new[] { connection.From, connection.To })
        {
            if (_byPort.TryGetValue(port, out var list))
            {
                list.Remove(connection);
                if (list.Count == 0) _byPort.Remove(port);
            }
        }
        InvalidateLayout(connection);
        Raise(new GraphChangedEventArgs(GraphChangeKind.ConnectionRemoved, null, connection));
    }

    /// <summary>A collapsed node shows only connected ports, so connecting changes its size.</summary>
    private static void InvalidateLayout(GraphConnection connection)
    {
        if (connection.From.Node != null) connection.From.Node.LayoutValid = false;
        if (connection.To.Node != null) connection.To.Node.LayoutValid = false;
    }

    // ---------------------------------------------------------------------------------------------------------------- nodes

    public void AddNode(GraphNode node)
    {
        if (node.Graph != null) throw new InvalidOperationException("The node is already in a graph.");
        Do("Add node", () => RawAddNode(node, _nodes.Count), () => RawRemoveNode(node));
    }

    /// <summary>Removes a node and the connections of its ports.</summary>
    public void RemoveNode(GraphNode node) => RemoveNodes([node]);

    public void RemoveNodes(IEnumerable<GraphNode> nodes)
    {
        var list = nodes.Where(n => n.Graph == this).Distinct().ToList();
        if (list.Count == 0) return;
        RunTransaction(list.Count == 1 ? "Delete node" : "Delete nodes", () =>
        {
            foreach (var node in list)
            {
                foreach (var connection in _connections.Where(c => c.From.Node == node || c.To.Node == node).ToList()) Disconnect(connection);
                var index = _nodes.IndexOf(node);
                Do("Remove node", () => RawRemoveNode(node), () => RawAddNode(node, index));
            }
        });
    }

    public GraphNode? FindNode(Guid id) => _nodes.FirstOrDefault(n => n.Id == id);

    public IEnumerable<GraphNode> FindNodes(string typeId) => _nodes.Where(n => n.TypeId == typeId);

    /// <summary>Moves nodes by a distance (one undo step).</summary>
    public void MoveNodes(IEnumerable<GraphNode> nodes, double dx, double dy)
    {
        var moves = nodes.Select(n => (Node: n, Old: n.Position, New: new Point(n.X + dx, n.Y + dy))).ToList();
        if (moves.Count == 0 || (dx == 0 && dy == 0)) return;
        Do("Move", () => { foreach (var m in moves) m.Node.Position = m.New; }, () => { foreach (var m in moves) m.Node.Position = m.Old; });
    }

    /// <summary>Records a move that already happened (the editor moves nodes while the mouse drags, then calls this once).</summary>
    public void RecordMove(IReadOnlyDictionary<GraphNode, Point> oldPositions)
    {
        var moves = oldPositions.Select(p => (Node: p.Key, Old: p.Value, New: p.Key.Position)).Where(m => m.Old != m.New).ToList();
        if (moves.Count == 0) return;
        Push(new Command("Move", () => { foreach (var m in moves) m.Node.Position = m.Old; }, () => { foreach (var m in moves) m.Node.Position = m.New; }));
    }

    public void SetCollapsed(GraphNode node, bool collapsed)
    {
        var old = node.IsCollapsed;
        if (old == collapsed) return;
        Do(collapsed ? "Collapse node" : "Expand node", () => node.IsCollapsed = collapsed, () => node.IsCollapsed = old);
    }

    public void SetDefaultValue(GraphPort port, object? value)
    {
        var old = port.DefaultValue;
        if (Equals(old, value)) return;
        Do("Change value", () => { port.DefaultValue = value; NotifyNodeChanged(port); }, () => { port.DefaultValue = old; NotifyNodeChanged(port); });
    }

    private void NotifyNodeChanged(GraphPort port)
    {
        if (port.Node != null)
        {
            port.Node.LayoutValid = false;
            Raise(new GraphChangedEventArgs(GraphChangeKind.NodeChanged, port.Node));
        }
    }

    // ---------------------------------------------------------------------------------------------------------------- connections

    public IReadOnlyList<GraphConnection> ConnectionsOf(GraphPort port) => _byPort.TryGetValue(port, out var list) ? list : [];

    public bool IsConnected(GraphPort port) => _byPort.ContainsKey(port);

    /// <summary>The connection that feeds an input port (the first one when it allows several).</summary>
    public GraphConnection? ConnectionTo(GraphPort input) => ConnectionsOf(input).FirstOrDefault();

    /// <summary>The input ports an output (typically a flow output) leads to.</summary>
    public IEnumerable<GraphPort> FlowTargets(GraphPort output) => ConnectionsOf(output).Select(c => c.To);

    /// <summary>Whether two ports may be connected, and why not when they may not.</summary>
    public bool CanConnect(GraphPort a, GraphPort b, out string? reason)
    {
        reason = null;
        var (from, to) = a.Direction == PortDirection.Output ? (a, b) : (b, a);
        if (from.Direction != PortDirection.Output || to.Direction != PortDirection.Input)
        {
            reason = "A connection goes from an output to an input.";
            return false;
        }
        if (from.Node == null || to.Node == null || from.Node.Graph != this || to.Node.Graph != this)
        {
            reason = "The ports are not in this graph.";
            return false;
        }
        if (from.Node == to.Node)
        {
            reason = "A node cannot be connected to itself.";
            return false;
        }
        if (from.IsFlow != to.IsFlow)
        {
            reason = "Flow ports connect only to flow ports.";
            return false;
        }
        if (!from.IsFlow)
        {
            // reroute nodes pass the type of the wire through, so the real source and the real targets are compared
            var source = GetEffectiveType(from);
            foreach (var target in ResolveTargetTypes(to, 0))
            {
                if (!TypesCompatible(source, target))
                {
                    reason = $"{source} does not fit {target}.";
                    return false;
                }
            }
        }
        if (ConnectionsOf(from).Any(c => c.To == to))
        {
            reason = "They are connected already.";
            return false;
        }
        if (!from.IsFlow && !AllowDataCycles && DependsOn(from.Node, to.Node))
        {
            reason = "That would make the node depend on itself.";
            return false;
        }
        return true;
    }

    /// <summary>Whether data that leaves <paramref name="start"/> can reach <paramref name="target"/> through data connections.</summary>
    private bool DependsOn(GraphNode target, GraphNode start)
    {
        var seen = new HashSet<GraphNode>();
        var stack = new Stack<GraphNode>();
        stack.Push(start);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (node == target) return true;
            if (!seen.Add(node)) continue;
            foreach (var output in node.Outputs.Where(o => !o.IsFlow))
            {
                foreach (var connection in ConnectionsOf(output))
                {
                    if (connection.To.Node != null) stack.Push(connection.To.Node);
                }
            }
        }
        return false;
    }

    /// <summary>The data type a port carries: its own type, or for the ports of a reroute node the type of the wire that comes in.</summary>
    public string GetEffectiveType(GraphPort port)
    {
        var current = port;
        for (var depth = 0; depth < 64; depth++)
        {
            if (current.Node?.IsReroute != true) return current.DataType;
            var input = current.Node.Inputs[0];
            if (current.Direction == PortDirection.Input && ConnectionTo(current) is null)
            {
                return ResolveTargetTypes(current, 0).FirstOrDefault(t => !t.Equals("any", StringComparison.OrdinalIgnoreCase)) ?? "any";
            }
            var connection = ConnectionTo(current.Direction == PortDirection.Input ? current : input);
            if (connection == null) return "any";
            current = connection.From;
        }
        return "any";
    }

    private IEnumerable<string> ResolveTargetTypes(GraphPort input, int depth)
    {
        if (input.Node?.IsReroute != true || depth > 64) return [input.DataType];
        var types = ConnectionsOf(input.Node.Outputs[0]).SelectMany(c => ResolveTargetTypes(c.To, depth + 1)).ToList();
        return types.Count == 0 ? ["any"] : types;
    }

    /// <summary>Connects two ports (given in either order). A port that allows only one connection loses its old one. Returns null when they do not fit.</summary>
    public GraphConnection? Connect(GraphPort a, GraphPort b)
    {
        if (!CanConnect(a, b, out _)) return null;
        var (from, to) = a.Direction == PortDirection.Output ? (a, b) : (b, a);
        var connection = new GraphConnection(from, to);
        RunTransaction("Connect", () =>
        {
            if (!to.AllowMultiple) foreach (var old in ConnectionsOf(to).ToList()) Disconnect(old);
            if (!from.AllowMultiple) foreach (var old in ConnectionsOf(from).ToList()) Disconnect(old);
            Do("Add connection", () => RawAddConnection(connection, _connections.Count), () => RawRemoveConnection(connection));
        });
        return connection;
    }

    public void Disconnect(GraphConnection connection)
    {
        if (!_connections.Contains(connection)) return;
        var index = _connections.IndexOf(connection);
        Do("Disconnect", () => RawRemoveConnection(connection), () => RawAddConnection(connection, index));
    }

    public void DisconnectAll(GraphPort port)
    {
        var list = ConnectionsOf(port).ToList();
        if (list.Count == 0) return;
        RunTransaction("Disconnect", () => { foreach (var connection in list) Disconnect(connection); });
    }

    public void DisconnectAll(GraphNode node)
    {
        var list = _connections.Where(c => c.From.Node == node || c.To.Node == node).ToList();
        if (list.Count == 0) return;
        RunTransaction("Disconnect", () => { foreach (var connection in list) Disconnect(connection); });
    }

    /// <summary>The nodes ordered so that every node comes after the nodes whose data it uses; null when the data connections form a cycle.</summary>
    public IReadOnlyList<GraphNode>? TopologicalOrder()
    {
        var incoming = _nodes.ToDictionary(n => n, _ => 0);
        foreach (var connection in _connections.Where(c => !c.From.IsFlow))
        {
            if (connection.To.Node != null && connection.From.Node != connection.To.Node) incoming[connection.To.Node]++;
        }
        var queue = new Queue<GraphNode>(_nodes.Where(n => incoming[n] == 0));
        var order = new List<GraphNode>();
        while (queue.Count > 0)
        {
            var node = queue.Dequeue();
            order.Add(node);
            foreach (var connection in _connections.Where(c => !c.From.IsFlow && c.From.Node == node && c.To.Node != null))
            {
                if (--incoming[connection.To.Node!] == 0) queue.Enqueue(connection.To.Node!);
            }
        }
        return order.Count == _nodes.Count ? order : null;
    }

    /// <summary>Splits a connection with a reroute node placed at <paramref name="position"/> (one undo step). Returns the new node.</summary>
    public GraphNode? InsertReroute(GraphConnection connection, Point position)
    {
        if (!_connections.Contains(connection)) return null;
        var reroute = GraphNode.CreateReroute(position.X - 12, position.Y - 7, connection.From.IsFlow);
        RunTransaction("Add reroute", () =>
        {
            var from = connection.From;
            var to = connection.To;
            Disconnect(connection);
            AddNode(reroute);
            Connect(from, reroute.Inputs[0]);
            Connect(reroute.Outputs[0], to);
        });
        return reroute;
    }

    /// <summary>
    /// Moves nodes into a new node that has a <see cref="GraphNode.SubGraph"/>. The wires that crossed the border become ports of the new node and
    /// <c>Graph.Inputs</c> and <c>Graph.Outputs</c> boundary nodes inside; the inner graph holds copies of the nodes. One undo step.
    /// </summary>
    public GraphNode? CollapseToSubGraph(IEnumerable<GraphNode> nodes, string title = "Sub-graph")
    {
        var set = nodes.Where(n => n.Graph == this).Distinct().ToList();
        if (set.Count == 0) return null;
        var inside = new HashSet<GraphNode>(set);
        var incoming = _connections.Where(c => !inside.Contains(c.From.Node!) && inside.Contains(c.To.Node!)).ToList();
        var outgoing = _connections.Where(c => inside.Contains(c.From.Node!) && !inside.Contains(c.To.Node!)).ToList();

        // copies of the nodes and of the wires between them
        var json = GraphSerializer.ToJson(this, set);
        var parsed = GraphSerializer.Parse(json, true);
        var map = new Dictionary<GraphPort, GraphPort>();
        for (var i = 0; i < set.Count; i++)
        {
            var original = set[i].Ports.ToList();
            var copy = parsed.Nodes[i].Ports.ToList();
            for (var p = 0; p < original.Count; p++) map[original[p]] = copy[p];
        }

        var sub = new NodeGraph { TypesCompatible = TypesCompatible, AllowDataCycles = AllowDataCycles };
        var copies = parsed.Nodes;
        var left = copies.Min(n => n.X);
        var right = copies.Max(n => n.X) + 260;
        var top = copies.Min(n => n.Y);
        var bottom = copies.Max(n => n.Y);
        var centerY = (top + bottom) / 2;
        sub.LoadParts(copies, parsed.Connections, []);

        var container = new GraphNode(title, "Graph.SubGraph", set.Average(n => n.X), set.Average(n => n.Y)) { Category = "Sub-graph" };
        var boundaryIn = new GraphNode("Inputs", "Graph.Inputs", left - 300, centerY - 40) { Category = "Sub-graph" };
        var boundaryOut = new GraphNode("Outputs", "Graph.Outputs", right + 40, centerY - 40) { Category = "Sub-graph" };
        var wiresIn = new List<(GraphPort Inner, GraphPort Boundary)>();
        var wiresOut = new List<(GraphPort Inner, GraphPort Boundary)>();
        var externalIn = new List<(GraphPort From, GraphPort ContainerPort)>();
        var externalOut = new List<(GraphPort ContainerPort, GraphPort To)>();
        var usedNames = new HashSet<string>();
        string Unique(string wanted)
        {
            var name = wanted.Length == 0 ? "Pin" : wanted;
            var candidate = name;
            for (var i = 2; !usedNames.Add(candidate); i++) candidate = name + " " + i;
            return candidate;
        }

        foreach (var group in incoming.GroupBy(c => c.From))
        {
            var source = group.Key;
            var name = Unique(source.Name.Length > 0 ? source.Name : source.Node!.Title);
            var containerPort = new GraphPort(name, PortDirection.Input, source.DataType, source.IsFlow);
            var boundaryPort = new GraphPort(name, PortDirection.Output, source.DataType, source.IsFlow);
            container.AddPort(containerPort);
            boundaryIn.AddPort(boundaryPort);
            externalIn.Add((source, containerPort));
            foreach (var connection in group) wiresIn.Add((map[connection.To], boundaryPort));
        }
        usedNames.Clear();
        foreach (var group in outgoing.GroupBy(c => c.From))
        {
            var source = group.Key;
            var name = Unique(source.Name.Length > 0 ? source.Name : source.Node!.Title);
            var containerPort = new GraphPort(name, PortDirection.Output, source.DataType, source.IsFlow);
            var boundaryPort = new GraphPort(name, PortDirection.Input, source.DataType, source.IsFlow);
            container.AddPort(containerPort);
            boundaryOut.AddPort(boundaryPort);
            wiresOut.Add((map[source], boundaryPort));
            foreach (var connection in group) externalOut.Add((containerPort, connection.To));
        }
        if (boundaryIn.Outputs.Count > 0) sub.AddNode(boundaryIn);
        if (boundaryOut.Inputs.Count > 0) sub.AddNode(boundaryOut);
        foreach (var (inner, boundary) in wiresIn) sub.Connect(boundary, inner);
        foreach (var (inner, boundary) in wiresOut) sub.Connect(inner, boundary);
        sub.ClearUndo();
        container.SubGraph = sub;

        RunTransaction("Collapse to sub-graph", () =>
        {
            RemoveNodes(set);
            AddNode(container);
            foreach (var (from, containerPort) in externalIn) Connect(from, containerPort);
            foreach (var (containerPort, to) in externalOut) Connect(containerPort, to);
        });
        return container;
    }

    // ---------------------------------------------------------------------------------------------------------------- comments

    public void AddComment(GraphComment comment)
    {
        if (comment.Graph != null) throw new InvalidOperationException("The comment is already in a graph.");
        Do("Add comment", () => RawAddComment(comment, _comments.Count), () => RawRemoveComment(comment));
    }

    public void RemoveComment(GraphComment comment)
    {
        var index = _comments.IndexOf(comment);
        if (index < 0) return;
        Do("Delete comment", () => RawRemoveComment(comment), () => RawAddComment(comment, index));
    }

    private void RawAddComment(GraphComment comment, int index)
    {
        comment.Graph = this;
        _comments.Insert(Math.Clamp(index, 0, _comments.Count), comment);
        Raise(new GraphChangedEventArgs(GraphChangeKind.CommentAdded, null, null, comment));
    }

    private void RawRemoveComment(GraphComment comment)
    {
        if (!_comments.Remove(comment)) return;
        comment.Graph = null;
        Raise(new GraphChangedEventArgs(GraphChangeKind.CommentRemoved, null, null, comment));
    }

    /// <summary>Records a change of the box of a comment that already happened (moved or resized while dragging).</summary>
    public void RecordCommentChange(GraphComment comment, Rect oldBounds)
    {
        var now = comment.Bounds;
        if (now == oldBounds) return;
        void Apply(Rect r)
        {
            comment.X = r.X;
            comment.Y = r.Y;
            comment.Width = r.Width;
            comment.Height = r.Height;
        }
        Push(new Command("Move comment", () => Apply(oldBounds), () => Apply(now)));
    }

    // ---------------------------------------------------------------------------------------------------------------- whole graph

    /// <summary>Removes everything and the undo history.</summary>
    public void Clear()
    {
        foreach (var node in _nodes) node.Graph = null;
        foreach (var comment in _comments) comment.Graph = null;
        _nodes.Clear();
        _connections.Clear();
        _comments.Clear();
        _byPort.Clear();
        ClearUndo();
        Raise(new GraphChangedEventArgs(GraphChangeKind.Reset));
    }

    /// <summary>Adds nodes, connections and comments without recording undo steps (loading).</summary>
    internal void LoadParts(IEnumerable<GraphNode> nodes, IEnumerable<(GraphPort From, GraphPort To)> connections, IEnumerable<GraphComment> comments)
    {
        foreach (var node in nodes) RawAddNode(node, _nodes.Count);
        foreach (var (from, to) in connections) RawAddConnection(new GraphConnection(from, to), _connections.Count);
        foreach (var comment in comments) RawAddComment(comment, _comments.Count);
    }

    internal void RaiseReset() => Raise(new GraphChangedEventArgs(GraphChangeKind.Reset));
}
