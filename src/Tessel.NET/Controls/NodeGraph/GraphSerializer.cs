using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;

namespace Tessel.NET.Controls;

/// <summary>Where the editor looks: the position of the view and its zoom (saved with a graph so it opens where it was).</summary>
public readonly record struct GraphViewState(double X, double Y, double Zoom);

/// <summary>Saves a <see cref="NodeGraph"/> as JSON and loads it back. The file holds the nodes with their ports and values, the connections and the comments.</summary>
public static class GraphSerializer
{
    public static string ToJson(NodeGraph graph, GraphViewState? view = null, bool indented = true) => Write(graph, graph.Nodes, view, indented);

    /// <summary>Saves some nodes of a graph and the connections between them (for copy and paste).</summary>
    public static string ToJson(NodeGraph graph, IEnumerable<GraphNode> nodes, bool indented = false) => Write(graph, nodes.ToList(), null, indented, false);

    /// <summary>Replaces the content of <paramref name="graph"/> with a saved graph and clears its undo history.</summary>
    public static GraphViewState? LoadInto(NodeGraph graph, string json)
    {
        var parsed = Parse(json, false);
        graph.Clear();
        graph.LoadParts(parsed.Nodes, parsed.Connections, parsed.Comments);
        graph.ClearUndo();
        graph.RaiseReset();
        return parsed.View;
    }

    public static NodeGraph FromJson(string json)
    {
        var graph = new NodeGraph();
        LoadInto(graph, json);
        return graph;
    }

    internal sealed record Parsed(List<GraphNode> Nodes, List<(GraphPort From, GraphPort To)> Connections, List<GraphComment> Comments, GraphViewState? View);

    // ---------------------------------------------------------------------------------------------------------------- writing

    private static string Write(NodeGraph graph, IReadOnlyCollection<GraphNode> nodes, GraphViewState? view, bool indented, bool includeComments = true)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = indented }))
        {
            WriteGraph(writer, graph, nodes, view, includeComments);
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WriteGraph(Utf8JsonWriter writer, NodeGraph graph, IReadOnlyCollection<GraphNode> nodes, GraphViewState? view, bool includeComments)
    {
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", 1);
            if (view is { } v)
            {
                writer.WriteStartObject("view");
                writer.WriteNumber("x", v.X);
                writer.WriteNumber("y", v.Y);
                writer.WriteNumber("zoom", v.Zoom);
                writer.WriteEndObject();
            }

            var included = new HashSet<GraphNode>(nodes);
            writer.WriteStartArray("nodes");
            foreach (var node in nodes) WriteNode(writer, node);
            writer.WriteEndArray();

            writer.WriteStartArray("connections");
            foreach (var connection in graph.Connections)
            {
                if (connection.From.Node == null || connection.To.Node == null) continue;
                if (!included.Contains(connection.From.Node) || !included.Contains(connection.To.Node)) continue;
                writer.WriteStartObject();
                writer.WriteString("from", connection.From.Id);
                writer.WriteString("to", connection.To.Id);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();

            writer.WriteStartArray("comments");
            if (includeComments)
            {
                foreach (var comment in graph.Comments)
                {
                    writer.WriteStartObject();
                    writer.WriteString("id", comment.Id);
                    writer.WriteString("title", comment.Title);
                    writer.WriteNumber("x", comment.X);
                    writer.WriteNumber("y", comment.Y);
                    writer.WriteNumber("width", comment.Width);
                    writer.WriteNumber("height", comment.Height);
                    if (comment.Color is { } color) writer.WriteString("color", ColorText(color));
                    writer.WriteEndObject();
                }
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
    }

    private static string ColorText(Color color) => $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}";

    private static void WriteNode(Utf8JsonWriter writer, GraphNode node)
    {
        writer.WriteStartObject();
        writer.WriteString("id", node.Id);
        writer.WriteString("type", node.TypeId);
        writer.WriteString("title", node.Title);
        if (!string.IsNullOrEmpty(node.Description)) writer.WriteString("description", node.Description);
        writer.WriteString("category", node.Category);
        if (node.HeaderBrush is SolidColorBrush header) writer.WriteString("color", ColorText(header.Color));
        writer.WriteNumber("x", node.X);
        writer.WriteNumber("y", node.Y);
        if (node.IsCollapsed) writer.WriteBoolean("collapsed", true);
        if (node.IsReroute) writer.WriteBoolean("reroute", true);
        if (node.Data.Count > 0)
        {
            writer.WriteStartObject("data");
            foreach (var (key, value) in node.Data) writer.WriteString(key, value);
            writer.WriteEndObject();
        }
        if (node.SubGraph != null)
        {
            writer.WritePropertyName("graph");
            WriteGraph(writer, node.SubGraph, node.SubGraph.Nodes.ToList(), null, true);
        }
        writer.WriteStartArray("inputs");
        foreach (var port in node.Inputs) WritePort(writer, port);
        writer.WriteEndArray();
        writer.WriteStartArray("outputs");
        foreach (var port in node.Outputs) WritePort(writer, port);
        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static void WritePort(Utf8JsonWriter writer, GraphPort port)
    {
        writer.WriteStartObject();
        writer.WriteString("id", port.Id);
        writer.WriteString("name", port.Name);
        writer.WriteString("type", port.DataType);
        if (port.IsFlow) writer.WriteBoolean("flow", true);
        writer.WriteBoolean("multiple", port.AllowMultiple);
        if (!string.IsNullOrEmpty(port.Description)) writer.WriteString("description", port.Description);
        switch (port.DefaultValue)
        {
            case null:
                break;
            case bool b:
                writer.WriteBoolean("default", b);
                break;
            case string s:
                writer.WriteString("default", s);
                break;
            case sbyte or byte or short or ushort or int or uint or long:
                writer.WriteNumber("default", Convert.ToInt64(port.DefaultValue, CultureInfo.InvariantCulture));
                break;
            case float or double or decimal:
                writer.WriteNumber("default", Convert.ToDouble(port.DefaultValue, CultureInfo.InvariantCulture));
                break;
            default:
                writer.WriteString("default", Convert.ToString(port.DefaultValue, CultureInfo.InvariantCulture));
                break;
        }
        writer.WriteEndObject();
    }

    // ---------------------------------------------------------------------------------------------------------------- reading

    /// <summary>Reads a saved graph. With <paramref name="freshIds"/> every node, port and comment gets a new id (for pasting).</summary>
    internal static Parsed Parse(string json, bool freshIds)
    {
        using var document = JsonDocument.Parse(json);
        return ParseElement(document.RootElement, freshIds);
    }

    private static Parsed ParseElement(JsonElement root, bool freshIds)
    {
        var nodes = new List<GraphNode>();
        var ports = new Dictionary<Guid, GraphPort>();
        if (root.TryGetProperty("nodes", out var nodeArray))
        {
            foreach (var element in nodeArray.EnumerateArray()) nodes.Add(ReadNode(element, ports, freshIds));
        }

        var connections = new List<(GraphPort, GraphPort)>();
        if (root.TryGetProperty("connections", out var connectionArray))
        {
            foreach (var element in connectionArray.EnumerateArray())
            {
                if (Guid.TryParse(element.GetProperty("from").GetString(), out var from) && Guid.TryParse(element.GetProperty("to").GetString(), out var to)
                    && ports.TryGetValue(from, out var fromPort) && ports.TryGetValue(to, out var toPort))
                {
                    connections.Add((fromPort, toPort));
                }
            }
        }

        var comments = new List<GraphComment>();
        if (root.TryGetProperty("comments", out var commentArray))
        {
            foreach (var element in commentArray.EnumerateArray())
            {
                var comment = new GraphComment(Text(element, "title"), Number(element, "x"), Number(element, "y"), Number(element, "width", 200), Number(element, "height", 120));
                if (!freshIds && Guid.TryParse(Text(element, "id"), out var id)) comment.Id = id;
                if (element.TryGetProperty("color", out var color) && ParseColor(color.GetString()) is { } c) comment.Color = c;
                comments.Add(comment);
            }
        }

        GraphViewState? view = null;
        if (root.TryGetProperty("view", out var viewElement)) view = new GraphViewState(Number(viewElement, "x"), Number(viewElement, "y"), Number(viewElement, "zoom", 1));
        return new Parsed(nodes, connections, comments, view);
    }

    private static string Text(JsonElement element, string name) => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;

    private static double Number(JsonElement element, string name, double fallback = 0) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : fallback;

    private static Color? ParseColor(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        try
        {
            return (Color)ColorConverter.ConvertFromString(text);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static GraphNode ReadNode(JsonElement element, Dictionary<Guid, GraphPort> ports, bool freshIds)
    {
        var node = new GraphNode(Text(element, "title"), Text(element, "type"), Number(element, "x"), Number(element, "y"))
        {
            Category = Text(element, "category") is { Length: > 0 } category ? category : "General",
            Description = Text(element, "description") is { Length: > 0 } description ? description : null,
        };
        if (!freshIds && Guid.TryParse(Text(element, "id"), out var id)) node.Id = id;
        if (element.TryGetProperty("collapsed", out var collapsed) && collapsed.ValueKind == JsonValueKind.True) node.IsCollapsed = true;
        if (element.TryGetProperty("reroute", out var reroute) && reroute.ValueKind == JsonValueKind.True) node.IsReroute = true;
        if (element.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in data.EnumerateObject()) node.Data[property.Name] = property.Value.GetString() ?? string.Empty;
        }
        if (element.TryGetProperty("graph", out var inner) && inner.ValueKind == JsonValueKind.Object)
        {
            var parsedInner = ParseElement(inner, freshIds);
            var sub = new NodeGraph();
            sub.LoadParts(parsedInner.Nodes, parsedInner.Connections, parsedInner.Comments);
            node.SubGraph = sub;
        }
        if (ParseColor(Text(element, "color")) is { } color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            node.HeaderBrush = brush;
        }
        foreach (var (name, direction) in new[] { ("inputs", PortDirection.Input), ("outputs", PortDirection.Output) })
        {
            if (!element.TryGetProperty(name, out var array)) continue;
            foreach (var portElement in array.EnumerateArray())
            {
                var type = Text(portElement, "type");
                var isFlow = portElement.TryGetProperty("flow", out var flow) && flow.ValueKind == JsonValueKind.True;
                var port = new GraphPort(Text(portElement, "name"), direction, type.Length > 0 ? type : "any", isFlow)
                {
                    Description = Text(portElement, "description") is { Length: > 0 } text ? text : null,
                    DefaultValue = ReadValue(portElement, type),
                };
                if (portElement.TryGetProperty("multiple", out var multiple)) port.AllowMultiple = multiple.ValueKind == JsonValueKind.True;
                var originalId = Guid.TryParse(Text(portElement, "id"), out var portId) ? portId : Guid.NewGuid();
                if (!freshIds) port.Id = originalId;
                ports[originalId] = port;
                node.AddPort(port);
            }
        }
        return node;
    }

    private static object? ReadValue(JsonElement portElement, string type)
    {
        if (!portElement.TryGetProperty("default", out var value)) return null;
        switch (value.ValueKind)
        {
            case JsonValueKind.True:
                return true;
            case JsonValueKind.False:
                return false;
            case JsonValueKind.String:
                return value.GetString();
            case JsonValueKind.Number:
                if (type.Equals("int", StringComparison.OrdinalIgnoreCase) && value.TryGetInt32(out var integer)) return integer;
                return value.GetDouble();
            default:
                return null;
        }
    }
}
