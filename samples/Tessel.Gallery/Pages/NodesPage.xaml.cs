using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Tessel.NET.Controls;

namespace Tessel.Gallery.Pages;

public partial class NodesPage : UserControl
{
    private readonly NodeLibrary _library = BuildLibrary();
    private readonly Random _random = new();
    private CancellationTokenSource? _cancel;
    private bool _ready;
    private (double X, double Y, double Z) _player = (0, 0, 0);

    public NodesPage()
    {
        InitializeComponent();
        Editor.Library = _library;
        Editor.SelectionChanged += (_, _) => UpdateInfo();
        Editor.Graph!.Changed += (_, _) => UpdateInfo();
        Editor.ActiveGraphChanged += (_, _) => UpdateInfo();
        _ready = true;
        LoadSample();
        Loaded += (_, _) => Editor.ZoomToFit();
    }

    private static NodeLibrary BuildLibrary() => new NodeLibrary()
        .Add(new NodeTemplate("Event.BeginPlay", "Event Begin Play", "Events") { Description = "Starts the flow when the game begins." }.FlowOut())
        .Add(new NodeTemplate("Flow.Branch", "Branch", "Flow") { Description = "Continues on True or False.", Keywords = "if condition" }.FlowIn().Input("Condition", "bool", false).FlowOut("True").FlowOut("False"))
        .Add(new NodeTemplate("Flow.Sequence", "Sequence", "Flow") { Description = "Runs its outputs one after the other." }.FlowIn().FlowOut("Then 0").FlowOut("Then 1"))
        .Add(new NodeTemplate("Flow.ForLoop", "For Loop", "Flow") { Description = "Repeats the loop body for each index.", Keywords = "repeat" }.FlowIn().Input("First", "int", 1).Input("Last", "int", 3).FlowOut("Loop Body").Output("Index", "int").FlowOut("Completed"))
        .Add(new NodeTemplate("Debug.Print", "Print String", "Debug") { Description = "Writes a value to the log." }.FlowIn().Input("Text", "any", "Hello").FlowOut())
        .Add(new NodeTemplate("Math.Add", "Add", "Math") { Keywords = "plus sum" }.Input("A", "float", 0.0).Input("B", "float", 0.0).Output("Result", "float"))
        .Add(new NodeTemplate("Math.Multiply", "Multiply", "Math") { Keywords = "times" }.Input("A", "float", 1.0).Input("B", "float", 1.0).Output("Result", "float"))
        .Add(new NodeTemplate("Math.Greater", "Greater Than", "Math") { Keywords = "compare" }.Input("A", "float", 0.0).Input("B", "float", 5.0).Output("Result", "bool"))
        .Add(new NodeTemplate("Math.Random", "Random Range", "Math") { Keywords = "rand" }.Input("Min", "float", 0.0).Input("Max", "float", 10.0).Output("Value", "float"))
        .Add(new NodeTemplate("Game.MakeVector", "Make Vector", "Game").Input("X", "float", 0.0).Input("Y", "float", 0.0).Input("Z", "float", 0.0).Output("Vector", "Vector3"))
        .Add(new NodeTemplate("Game.BreakVector", "Break Vector", "Game").Input("Vector", "Vector3").Output("X", "float").Output("Y", "float").Output("Z", "float"))
        .Add(new NodeTemplate("Game.GetPlayer", "Get Player Location", "Game").Output("Location", "Vector3"))
        .Add(new NodeTemplate("Game.SetPlayer", "Set Player Location", "Game") { Description = "Moves the player." }.FlowIn().Input("Location", "Vector3").FlowOut())
        .Add(new NodeTemplate("Ui.Slider", "Slider Value", "Inputs") { Description = "A number you set with a slider inside the node.", ContentFactory = CreateSlider, ContentSize = new Size(150, 46) }.Output("Value", "float"))
        .Add(new NodeTemplate("Graph.Function", "Function", "Functions") { Description = "A graph inside a node. Double click it to open.", HasSubGraph = true, Initializer = PrepareFunction }.FlowIn().FlowOut());

    /// <summary>The control that lives inside a Slider Value node; it keeps its value in the Data of the node, so it is saved with the graph.</summary>
    private static FrameworkElement CreateSlider(GraphNode node)
    {
        var value = node.Data.TryGetValue("value", out var text) && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : 10;
        var slider = new Slider { Minimum = 0, Maximum = 20, Value = value, Width = 150, SmallChange = 0.5 };
        var label = new TextBlock { FontSize = 11, Margin = new Thickness(2, 0, 0, 0), Text = "Value " + value.ToString("0.##", CultureInfo.InvariantCulture) };
        label.SetResourceReference(TextBlock.ForegroundProperty, "Tessel.TextSecondaryBrush");
        slider.ValueChanged += (_, e) =>
        {
            node.Data["value"] = e.NewValue.ToString("0.##", CultureInfo.InvariantCulture);
            label.Text = "Value " + node.Data["value"];
        };
        var panel = new StackPanel { Width = 150 };
        panel.Children.Add(slider);
        panel.Children.Add(label);
        return panel;
    }

    /// <summary>A new Function starts with the boundary nodes inside: flow comes in at Graph.Inputs and leaves at Graph.Outputs.</summary>
    private static void PrepareFunction(GraphNode function)
    {
        var inner = function.SubGraph!;
        var entry = new GraphNode("Inputs", "Graph.Inputs", 0, 60) { Category = "Sub-graph" };
        entry.AddFlowOutput();
        var exit = new GraphNode("Outputs", "Graph.Outputs", 480, 60) { Category = "Sub-graph" };
        exit.AddFlowInput();
        inner.AddNode(entry);
        inner.AddNode(exit);
        inner.Connect(entry.Outputs[0], exit.Inputs[0]);
        inner.ClearUndo();
    }

    private void LoadSample()
    {
        var graph = new NodeGraph();
        GraphNode Make(string id, double x, double y) => _library.Find(id)!.CreateNode(x, y);
        var begin = Make("Event.BeginPlay", 0, 120);
        var print1 = Make("Debug.Print", 264, 96);
        print1.Inputs[1].DefaultValue = "Starting";
        var loop = Make("Flow.ForLoop", 840, 72);
        var print2 = Make("Debug.Print", 1440, 24);
        var random = Make("Math.Random", 264, 336);
        var greater = Make("Math.Greater", 552, 360);
        var branch = Make("Flow.Branch", 1152, 216);
        var vector = Make("Game.MakeVector", 552, 552);
        vector.Inputs[1].DefaultValue = 2.0;
        var setPlayer = Make("Game.SetPlayer", 1440, 192);
        var printLow = Make("Debug.Print", 1440, 384);
        printLow.Inputs[1].DefaultValue = "Too low";
        var printDone = Make("Debug.Print", 1152, 24);
        printDone.Inputs[1].DefaultValue = "Loop finished";
        var slider = Make("Ui.Slider", 0, 360);
        slider.Data["value"] = "10";
        var greet = Make("Graph.Function", 552, 72);
        greet.Title = "Greet";
        greet.AddInput("Name", "string", "World");
        var greetIn = new GraphNode("Inputs", "Graph.Inputs", 0, 40) { Category = "Sub-graph" };
        greetIn.AddFlowOutput();
        greetIn.AddOutput("Name", "string");
        var greetPrint = Make("Debug.Print", 264, 0);
        var greetOut = new GraphNode("Outputs", "Graph.Outputs", 576, 40) { Category = "Sub-graph" };
        greetOut.AddFlowInput();
        var inside = greet.SubGraph!;
        foreach (var inner in inside.Nodes.ToList()) inside.RemoveNode(inner);
        inside.AddNode(greetIn);
        inside.AddNode(greetPrint);
        inside.AddNode(greetOut);
        greetPrint.Inputs[1].DefaultValue = "Hello";
        inside.Connect(greetIn.Outputs[0], greetPrint.Inputs[0]);
        inside.Connect(greetIn.Outputs[1], greetPrint.Inputs[1]);
        inside.Connect(greetPrint.Outputs[0], greetOut.Inputs[0]);
        inside.ClearUndo();
        foreach (var node in new[] { begin, print1, loop, print2, random, greater, branch, vector, setPlayer, printLow, printDone, slider, greet }) graph.AddNode(node);

        graph.Connect(begin.Outputs[0], print1.Inputs[0]);
        graph.Connect(print1.Outputs[0], greet.Inputs[0]);
        graph.Connect(greet.Outputs[0], loop.Inputs[0]);
        graph.Connect(slider.Outputs[0], random.Inputs[1]);
        graph.Connect(loop.FindPort("Loop Body")!, print2.Inputs[0]);
        graph.Connect(loop.FindPort("Index")!, print2.Inputs[1]);
        graph.Connect(loop.FindPort("Completed")!, branch.Inputs[0]);
        graph.Connect(random.Outputs[0], greater.Inputs[0]);
        graph.Connect(greater.Outputs[0], branch.Inputs[1]);
        graph.Connect(branch.FindPort("True")!, setPlayer.Inputs[0]);
        graph.Connect(branch.FindPort("False")!, printLow.Inputs[0]);
        var toVector = graph.Connect(random.Outputs[0], vector.Inputs[0])!;
        graph.Connect(vector.Outputs[0], setPlayer.Inputs[1]);
        graph.Connect(branch.FindPort("True")!, printDone.Inputs[0]);
        graph.InsertReroute(toVector, new Point(440, 600));
        graph.AddComment(new GraphComment("Start", -24, 48, 520, 160) { Color = System.Windows.Media.Colors.SteelBlue });
        graph.AddComment(new GraphComment("Decision", 240, 288, 940, 360) { Color = System.Windows.Media.Colors.SeaGreen });
        graph.ClearUndo();

        Editor.Graph = graph;
        graph.Changed += (_, _) => UpdateInfo();
        UpdateInfo();
        Editor.Dispatcher.BeginInvoke(new Action(() => Editor.ZoomToFit()), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void UpdateInfo()
    {
        if (!_ready || Editor.ActiveGraph == null) return;
        var graph = Editor.ActiveGraph;
        var where = Editor.SubGraphPath.Count == 0 ? "Graph" : "Graph > " + string.Join(" > ", Editor.SubGraphPath.Select(n => n.Title));
        Info.Text = $"{where}: {graph.Nodes.Count} nodes, {graph.Connections.Count} connections, {Editor.SelectedNodes.Count} selected"
                    + (graph.UndoName != null ? $". Undo: {graph.UndoName}" : string.Empty)
                    + ". Zoom " + $"{Editor.Zoom * 100:0}%";
    }

    private void OnOptionsChanged(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        Editor.ShowGrid = GridSwitch.IsChecked == true;
        Editor.ShowMinimap = MinimapSwitch.IsChecked == true;
        Editor.SnapToGrid = SnapSwitch.IsChecked == true;
        Editor.IsReadOnly = ReadOnlySwitch.IsChecked == true;
    }

    private void OnFit(object sender, RoutedEventArgs e) => Editor.ZoomToFit(Editor.Graph?.Nodes);

    private void OnUndo(object sender, RoutedEventArgs e) => Editor.Undo();

    private void OnRedo(object sender, RoutedEventArgs e) => Editor.Redo();

    private void OnComment(object sender, RoutedEventArgs e) => Editor.CommentSelection();

    private void OnAlignLeft(object sender, RoutedEventArgs e) => Editor.AlignSelected(GraphAlignment.Left);

    private void OnAlignTop(object sender, RoutedEventArgs e) => Editor.AlignSelected(GraphAlignment.Top);

    private void OnAddNode(object sender, RoutedEventArgs e)
    {
        Editor.FocusEditor();
        Editor.ShowPalette(Editor.ToGraphPoint(new Point(Editor.ActualWidth / 2 - 100, Editor.ActualHeight / 2 - 100)));
    }

    private void OnCollapse(object sender, RoutedEventArgs e) => Editor.CollapseSelectionToSubGraph("Sub-graph");

    private void OnReroute(object sender, RoutedEventArgs e) => Editor.AddReroute(Editor.ToGraphPoint(new Point(Editor.ActualWidth / 2, Editor.ActualHeight / 2)));

    private void OnBack(object sender, RoutedEventArgs e) => Editor.ExitSubGraph();

    private void OnReset(object sender, RoutedEventArgs e)
    {
        OnStop(sender, e);
        LoadSample();
        Editor.ZoomToFit(Editor.Graph?.Nodes);
    }

    // ---------------------------------------------------------------------------------------------------------------- a tiny interpreter

    private void OnStop(object sender, RoutedEventArgs e) => _cancel?.Cancel();

    private async void OnRun(object sender, RoutedEventArgs e)
    {
        if (_cancel != null) return;
        var graph = Editor.Graph;
        if (graph == null) return;
        var start = graph.FindNodes("Event.BeginPlay").FirstOrDefault();
        Log.Clear();
        if (start == null)
        {
            Log.WriteWarning("There is no Event Begin Play node. Add one (Space) and connect it.");
            return;
        }
        _cancel = new CancellationTokenSource();
        RunButton.IsEnabled = false;
        var loopIndex = new Dictionary<GraphNode, int>();
        try
        {
            Log.WriteInfo("Run started");
            await FollowAsync(graph, start.Outputs[0], loopIndex, _cancel.Token);
            Log.WriteSuccess($"Run finished. Player is at ({_player.X:0.##}, {_player.Y:0.##}, {_player.Z:0.##})");
        }
        catch (OperationCanceledException)
        {
            Log.WriteWarning("Stopped");
        }
        catch (Exception ex)
        {
            Log.WriteError("Error: " + ex.Message);
        }
        finally
        {
            ClearActive(graph);
            _cancel = null;
            RunButton.IsEnabled = true;
        }
    }

    private static void ClearActive(NodeGraph graph)
    {
        foreach (var node in graph.Nodes)
        {
            node.IsActive = false;
            if (node.SubGraph != null) ClearActive(node.SubGraph);
        }
        foreach (var connection in graph.Connections) connection.IsActive = false;
    }

    /// <summary>Runs the nodes a flow output leads to.</summary>
    private async Task FollowAsync(NodeGraph graph, GraphPort flowOut, Dictionary<GraphNode, int> loops, CancellationToken token)
    {
        foreach (var connection in graph.ConnectionsOf(flowOut).ToList())
        {
            token.ThrowIfCancellationRequested();
            connection.IsActive = true;
            await Task.Delay(220, token);
            connection.IsActive = false;
            await RunNodeAsync(graph, connection.To.Node!, loops, token);
        }
    }

    private async Task RunNodeAsync(NodeGraph graph, GraphNode node, Dictionary<GraphNode, int> loops, CancellationToken token)
    {
        node.IsActive = true;
        await Task.Delay(260, token);
        GraphPort Out(string name) => node.FindPort(name, PortDirection.Output)!;
        switch (node.TypeId)
        {
            case "Debug.Print":
                Log.WriteLine(Format(Eval(graph, node.Inputs[1], loops)));
                node.IsActive = false;
                await FollowAsync(graph, node.Outputs[0], loops, token);
                break;
            case "Flow.Branch":
                var condition = Eval(graph, node.Inputs[1], loops) is true;
                Log.WriteLine($"Branch: {(condition ? "True" : "False")}", TerminalLineKind.Info);
                node.IsActive = false;
                await FollowAsync(graph, Out(condition ? "True" : "False"), loops, token);
                break;
            case "Flow.Sequence":
                node.IsActive = false;
                await FollowAsync(graph, Out("Then 0"), loops, token);
                await FollowAsync(graph, Out("Then 1"), loops, token);
                break;
            case "Flow.ForLoop":
                var first = Convert.ToInt32(Eval(graph, node.FindPort("First")!, loops), CultureInfo.InvariantCulture);
                var last = Convert.ToInt32(Eval(graph, node.FindPort("Last")!, loops), CultureInfo.InvariantCulture);
                node.IsActive = false;
                for (var i = first; i <= last; i++)
                {
                    loops[node] = i;
                    await FollowAsync(graph, Out("Loop Body"), loops, token);
                }
                await FollowAsync(graph, Out("Completed"), loops, token);
                break;
            case "Graph.Function" or "Graph.SubGraph":
                // run the flow that starts at the Graph.Inputs node inside, then continue with the flow outputs of the node
                var inner = node.SubGraph;
                var entry = inner?.Nodes.FirstOrDefault(n => n.TypeId == "Graph.Inputs");
                if (inner != null && entry != null)
                {
                    foreach (var port in entry.Outputs.Where(p => p.IsFlow)) await FollowAsync(inner, port, loops, token);
                }
                node.IsActive = false;
                foreach (var port in node.Outputs.Where(p => p.IsFlow)) await FollowAsync(graph, port, loops, token);
                break;
            case "Game.SetPlayer":
                if (Eval(graph, node.Inputs[1], loops) is ValueTuple<double, double, double> location) _player = location;
                Log.WriteSuccess($"Player moved to ({_player.X:0.##}, {_player.Y:0.##}, {_player.Z:0.##})");
                node.IsActive = false;
                await FollowAsync(graph, node.Outputs[0], loops, token);
                break;
            default:
                node.IsActive = false;
                break;
        }
        node.IsActive = false;
    }

    private static string Format(object? value) => value switch
    {
        null => string.Empty,
        double d => d.ToString("0.##", CultureInfo.InvariantCulture),
        ValueTuple<double, double, double> v => $"({v.Item1:0.##}, {v.Item2:0.##}, {v.Item3:0.##})",
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
    };

    /// <summary>The value of an input port: what the wire into it carries, or its own value.</summary>
    private object? Eval(NodeGraph graph, GraphPort input, Dictionary<GraphNode, int> loops)
    {
        var connection = graph.ConnectionTo(input);
        return connection == null ? input.DefaultValue : EvalOutput(graph, connection.From, loops);
    }

    private double Number(NodeGraph graph, GraphPort input, Dictionary<GraphNode, int> loops) => Convert.ToDouble(Eval(graph, input, loops) ?? 0.0, CultureInfo.InvariantCulture);

    private object? EvalOutput(NodeGraph graph, GraphPort output, Dictionary<GraphNode, int> loops)
    {
        var node = output.Node!;
        switch (node.TypeId)
        {
            case "Math.Add":
                return Number(graph, node.Inputs[0], loops) + Number(graph, node.Inputs[1], loops);
            case "Math.Multiply":
                return Number(graph, node.Inputs[0], loops) * Number(graph, node.Inputs[1], loops);
            case "Math.Greater":
                return Number(graph, node.Inputs[0], loops) > Number(graph, node.Inputs[1], loops);
            case "Math.Random":
                var min = Number(graph, node.Inputs[0], loops);
                var max = Number(graph, node.Inputs[1], loops);
                return Math.Round(min + _random.NextDouble() * (max - min), 2);
            case "Game.MakeVector":
                return (Number(graph, node.Inputs[0], loops), Number(graph, node.Inputs[1], loops), Number(graph, node.Inputs[2], loops));
            case "Game.BreakVector":
                var vector = Eval(graph, node.Inputs[0], loops) is ValueTuple<double, double, double> v ? v : (0.0, 0.0, 0.0);
                return output.Name == "X" ? vector.Item1 : output.Name == "Y" ? vector.Item2 : vector.Item3;
            case "Game.GetPlayer":
                return _player;
            case "Ui.Slider":
                return node.Data.TryGetValue("value", out var sliderText) && double.TryParse(sliderText, NumberStyles.Float, CultureInfo.InvariantCulture, out var sliderValue) ? sliderValue : 10.0;
            case "Graph.Inputs":
                // a value that came in through the ports of the function node
                var owner = graph.OwnerNode;
                var outer = owner?.FindPort(output.Name, PortDirection.Input);
                return owner?.Graph != null && outer != null ? Eval(owner.Graph, outer, loops) : null;
            case "Flow.ForLoop":
                return loops.TryGetValue(node, out var index) ? index : 0;
            default:
                return null;
        }
    }
}
