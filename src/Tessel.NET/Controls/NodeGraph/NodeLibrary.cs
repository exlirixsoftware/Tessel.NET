using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace Tessel.NET.Controls;

/// <summary>A port a <see cref="NodeTemplate"/> gives its nodes.</summary>
public sealed class PortTemplate
{
    public PortTemplate(string name, PortDirection direction, string dataType = "any", bool isFlow = false, object? defaultValue = null)
    {
        Name = name;
        Direction = direction;
        DataType = isFlow ? "flow" : dataType;
        IsFlow = isFlow;
        DefaultValue = defaultValue;
    }

    public string Name { get; }

    public PortDirection Direction { get; }

    public string DataType { get; }

    public bool IsFlow { get; }

    public object? DefaultValue { get; }
}

/// <summary>
/// A kind of node the user can add (it is listed in the search of the editor). Describe its ports with <see cref="Input"/>, <see cref="Output"/>,
/// <see cref="FlowIn"/> and <see cref="FlowOut"/>, then <see cref="CreateNode"/> makes a node.
/// <code>new NodeTemplate("Math.Add", "Add", "Math").Input("A", "float", 0.0).Input("B", "float", 0.0).Output("Result", "float")</code>
/// </summary>
public sealed class NodeTemplate
{
    private readonly List<PortTemplate> _ports = [];

    public NodeTemplate(string typeId, string title, string category = "General")
    {
        TypeId = typeId;
        Title = title;
        Category = category;
    }

    /// <summary>The identifier your engine knows the node by; it is stored on the nodes and saved.</summary>
    public string TypeId { get; }

    public string Title { get; }

    public string Category { get; }

    public string? Description { get; set; }

    /// <summary>More words that find the node in the search ("plus sum").</summary>
    public string? Keywords { get; set; }

    /// <summary>Nodes made from the template contain an empty graph of their own (a function or macro).</summary>
    public bool HasSubGraph { get; set; }

    /// <summary>Makes the custom control a node of this template shows under its ports (see <see cref="GraphNode.Content"/>).</summary>
    public Func<GraphNode, System.Windows.FrameworkElement>? ContentFactory { get; set; }

    /// <summary>Called with every node made from the template, to prepare it further (the inner graph of a function, values in <see cref="GraphNode.Data"/>).</summary>
    public Action<GraphNode>? Initializer { get; set; }

    /// <summary>The space reserved for the content before it is created.</summary>
    public System.Windows.Size ContentSize { get; set; } = new(160, 32);

    public IReadOnlyList<PortTemplate> Ports => _ports;

    public NodeTemplate Input(string name, string dataType = "any", object? defaultValue = null)
    {
        _ports.Add(new PortTemplate(name, PortDirection.Input, dataType, false, defaultValue));
        return this;
    }

    public NodeTemplate Output(string name, string dataType = "any")
    {
        _ports.Add(new PortTemplate(name, PortDirection.Output, dataType));
        return this;
    }

    /// <summary>Adds a flow (execution) input; an empty name shows just an arrow.</summary>
    public NodeTemplate FlowIn(string name = "")
    {
        _ports.Add(new PortTemplate(name, PortDirection.Input, "flow", true));
        return this;
    }

    public NodeTemplate FlowOut(string name = "")
    {
        _ports.Add(new PortTemplate(name, PortDirection.Output, "flow", true));
        return this;
    }

    public GraphNode CreateNode(double x = 0, double y = 0)
    {
        var node = new GraphNode(Title, TypeId, x, y) { Category = Category, Description = Description, ContentFactory = ContentFactory, ContentSize = ContentSize };
        if (HasSubGraph) node.SubGraph = new NodeGraph();
        Initializer?.Invoke(node);
        foreach (var port in _ports)
        {
            node.AddPort(new GraphPort(port.Name, port.Direction, port.DataType, port.IsFlow) { DefaultValue = port.DefaultValue });
        }
        return node;
    }

    public override string ToString() => Category + " > " + Title;
}

/// <summary>The kinds of nodes a <see cref="NodeEditor"/> offers when the user searches for a node to add.</summary>
public sealed class NodeLibrary : IEnumerable<NodeTemplate>
{
    private readonly List<NodeTemplate> _templates = [];

    public NodeLibrary Add(NodeTemplate template)
    {
        _templates.Add(template);
        return this;
    }

    public int Count => _templates.Count;

    public NodeTemplate? Find(string typeId) => _templates.FirstOrDefault(t => t.TypeId == typeId);

    /// <summary>The templates that match the text (title, category, keywords or description), best match first.</summary>
    public IReadOnlyList<NodeTemplate> Search(string? text, Func<NodeTemplate, bool>? filter = null)
    {
        text = text?.Trim() ?? string.Empty;
        var candidates = filter == null ? _templates : _templates.Where(filter).ToList();
        if (text.Length == 0) return candidates.OrderBy(t => t.Category).ThenBy(t => t.Title).ToList();
        return candidates
            .Select(t => (Template: t, Score: Score(t, text)))
            .Where(p => p.Score >= 0)
            .OrderBy(p => p.Score)
            .ThenBy(p => p.Template.Title, StringComparer.OrdinalIgnoreCase)
            .Select(p => p.Template)
            .ToList();
    }

    private static int Score(NodeTemplate template, string text)
    {
        if (template.Title.StartsWith(text, StringComparison.OrdinalIgnoreCase)) return 0;
        if (template.Title.Contains(text, StringComparison.OrdinalIgnoreCase)) return 1;
        if (template.Category.Contains(text, StringComparison.OrdinalIgnoreCase)) return 2;
        if (template.Keywords?.Contains(text, StringComparison.OrdinalIgnoreCase) == true) return 3;
        if (template.Description?.Contains(text, StringComparison.OrdinalIgnoreCase) == true) return 4;
        var position = 0;
        foreach (var ch in text)
        {
            position = template.Title.IndexOf(ch.ToString(), position, StringComparison.OrdinalIgnoreCase);
            if (position < 0) return -1;
            position++;
        }
        return 5;
    }

    public IEnumerator<NodeTemplate> GetEnumerator() => _templates.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
