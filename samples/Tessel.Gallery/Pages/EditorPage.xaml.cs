using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Tessel.NET.Controls;

namespace Tessel.Gallery.Pages;

public partial class EditorPage : UserControl
{
    private static readonly string[] SampleNames = ["C#", "Python", "JSON", "XML", "SQL", "JavaScript"];

    private bool _ready;

    public EditorPage()
    {
        InitializeComponent();
        foreach (var name in SampleNames) LanguagePicker.Items.Add(name);
        Editor.CompletionProvider = new DemoCompletionProvider();
        Editor.CaretPositionChanged += (_, _) => UpdateInfo();
        Editor.TextChanged += (_, _) => UpdateInfo();
        Editor.BreakpointsChanged += (_, _) => UpdateInfo();

        Editor.Macros.Add(new EditorMacro("Comment the line and go down").Command("ToggleLineComment").Command("LineDown"));
        Editor.Macros.Add(new EditorMacro("Wrap the line in quotes").Command("LineStart").Type("\"").Command("LineEnd").Type("\""));
        Editor.Macros.Add(new EditorMacro("Replace every foo by bar").Replace("foo", "bar", all: true));
        Editor.Macros.Add(new EditorMacro("Delete the line and go to the next TODO").Command("DeleteLines").Find("TODO"));
        foreach (var macro in Editor.Macros) MacroPicker.Items.Add(macro.Name);
        Editor.MacroRecordingChanged += (_, _) =>
        {
            RecordButton.Content = Editor.IsRecordingMacro ? "Stop recording" : "Record";
            if (Editor.IsRecordingMacro) MacroInfo.Text = "Recording... type, move with the keys, use the commands, then stop (Ctrl+Shift+R).";
        };
        Editor.MacroRecorded += (_, e) =>
        {
            ShowMacro(e.Macro);
            MacroInfo.Text = $"Recorded {e.Macro.Steps.Count} steps. Play it, play it 10 times, or play it until it fails.";
        };
        Editor.MacroPlayed += (_, result) =>
            MacroInfo.Text = $"Played {result.Completed} time(s)" + (result.StoppedByFailure ? $"; stopped at: {result.FailedStep}" : string.Empty) + ". Ctrl+Z undoes the whole run.";
        _ready = true;
        LanguagePicker.SelectedIndex = 0;
    }

    private void UpdateInfo()
    {
        var breakpoints = Editor.Breakpoints.ToList();
        Info.Text = $"{Editor.LineCount} lines, {Editor.Foldings.Count} foldable regions, {Editor.Diagnostics.Count} problems, "
                    + (breakpoints.Count == 0 ? "no breakpoints" : "breakpoints on " + string.Join(", ", breakpoints))
                    + (Editor.IsModified ? ", modified" : string.Empty)
                    + ". Click the gutter next to a line to set a breakpoint.";
    }

    private void OnSampleChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || LanguagePicker.SelectedIndex < 0) return;
        var name = SampleNames[LanguagePicker.SelectedIndex];
        Editor.Syntax = name;
        Editor.Text = Samples[name];
        Editor.Diagnostics.Clear();
        Editor.ClearChangeMarkers();
        Editor.MarkSaved();
        UpdateInfo();
    }

    private void OnOptionsChanged(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        Editor.ShowMinimap = MinimapSwitch.IsChecked == true;
        Editor.WordWrap = WrapSwitch.IsChecked == true;
        Editor.ShowWhitespace = WhitespaceSwitch.IsChecked == true;
        Editor.ShowLineNumbers = LinesSwitch.IsChecked == true;
        Editor.ShowFolding = FoldSwitch.IsChecked == true;
        Editor.ShowIndentGuides = GuidesSwitch.IsChecked == true;
        Editor.ShowStatusBar = StatusSwitch.IsChecked == true;
        Editor.ShowErrorStrip = StripSwitch.IsChecked == true;
        Editor.IsReadOnly = ReadOnlySwitch.IsChecked == true;
    }

    private EditorMacro? _macro;

    private void ShowMacro(EditorMacro macro)
    {
        _macro = macro;
        StepsList.ItemsSource = macro.Steps.Select(s => s.ToString()).ToList();
        MacroJson.Text = macro.ToJson();
    }

    private void OnRecord(object sender, RoutedEventArgs e)
    {
        if (Editor.IsRecordingMacro) Editor.StopMacroRecording();
        else
        {
            Editor.StartMacroRecording("Recorded macro");
            Editor.FocusEditor();
        }
    }

    private void OnMacroPicked(object sender, SelectionChangedEventArgs e)
    {
        if (MacroPicker.SelectedIndex >= 0 && MacroPicker.SelectedIndex < Editor.Macros.Count) ShowMacro(Editor.Macros[MacroPicker.SelectedIndex]);
    }

    private void Play(int repeat, bool untilFailure)
    {
        if (_macro == null)
        {
            MacroInfo.Text = "Record a macro or pick one first.";
            return;
        }
        Editor.PlayMacro(_macro, repeat, untilFailure);
        Editor.FocusEditor();
    }

    private void OnPlay(object sender, RoutedEventArgs e) => Play(1, false);

    private void OnPlayTen(object sender, RoutedEventArgs e) => Play(10, false);

    private void OnPlayUntilEnd(object sender, RoutedEventArgs e) => Play(1, true);

    private void OnKeepMacro(object sender, RoutedEventArgs e)
    {
        if (_macro == null || Editor.Macros.Contains(_macro)) return;
        _macro.Name = "My macro " + (Editor.Macros.Count - 3);
        Editor.Macros.Add(_macro);
        MacroPicker.Items.Add(_macro.Name);
        MacroPicker.SelectedIndex = MacroPicker.Items.Count - 1;
    }

    private void OnFold(object sender, RoutedEventArgs e) => Editor.FoldAll();

    private void OnUnfold(object sender, RoutedEventArgs e) => Editor.UnfoldAll();

    private void OnFind(object sender, RoutedEventArgs e) => Editor.ShowFind(false);

    private void OnReplace(object sender, RoutedEventArgs e) => Editor.ShowFind(true);

    private void OnGoTo(object sender, RoutedEventArgs e) => Editor.ShowGoTo();

    private void OnBreakpoint(object sender, RoutedEventArgs e)
    {
        Editor.ToggleBreakpoint(Editor.CaretLine);
        Editor.FocusEditor();
    }

    private void OnStep(object sender, RoutedEventArgs e)
    {
        var lines = Editor.Breakpoints.ToList();
        var current = Editor.GutterMarkers.FirstOrDefault(m => m.Kind == GutterMarkerKind.ExecutionPoint)?.Line ?? 0;
        var next = lines.FirstOrDefault(l => l > current);
        if (next == 0) next = lines.Count > 0 ? lines[0] : Editor.CaretLine;
        Editor.SetExecutionLine(next);
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        Editor.MarkSaved();
        UpdateInfo();
    }

    private void OnClearProblems(object sender, RoutedEventArgs e) => Editor.Diagnostics.Clear();

    /// <summary>A tiny linter: TODO notes, very long lines, trailing spaces and a few words that should not be left in.</summary>
    private void OnLint(object sender, RoutedEventArgs e)
    {
        Editor.Diagnostics.Clear();
        var document = Editor.Document;
        for (var line = 1; line <= document.LineCount; line++)
        {
            var text = document.GetLineText(line);
            var todo = text.IndexOf("TODO", StringComparison.Ordinal);
            if (todo >= 0) Editor.AddDiagnostic(line, todo + 1, 4, DiagnosticSeverity.Info, "There is still something to do here.");
            if (text.Length > 100) Editor.AddDiagnostic(line, 101, text.Length - 100, DiagnosticSeverity.Warning, $"The line is {text.Length} characters long (limit 100).");
            var trimmed = text.TrimEnd();
            if (trimmed.Length < text.Length) Editor.AddDiagnostic(line, trimmed.Length + 1, text.Length - trimmed.Length, DiagnosticSeverity.Hint, "Trailing whitespace.");
            foreach (var word in new[] { "debugger", "Console.ReadLine", "console.log" })
            {
                var at = text.IndexOf(word, StringComparison.Ordinal);
                if (at >= 0) Editor.AddDiagnostic(line, at + 1, word.Length, DiagnosticSeverity.Error, $"'{word}' must not be left in the code.");
            }
        }
        if (Editor.Diagnostics.Count == 0) Editor.AddDiagnostic(1, 1, 1, DiagnosticSeverity.Info, "No problems found: the first character is marked so you can see how a message looks.");
        UpdateInfo();
    }

    private static readonly Dictionary<string, string> Samples = new()
    {
        ["C#"] = """
            using System;
            using System.Collections.Generic;
            using System.Linq;

            namespace Inventory
            {
                #region Models

                /// <summary>An item that can be stored.</summary>
                public record Item(string Name, int Quantity, decimal Price);

                #endregion

                public class Warehouse
                {
                    private readonly Dictionary<string, Item> _items = new();

                    public event EventHandler<Item>? Changed;

                    public int Count => _items.Count;

                    public void Add(Item item)
                    {
                        if (item is null)
                        {
                            throw new ArgumentNullException(nameof(item));
                        }

                        // TODO: merge the quantities of items with the same name
                        _items[item.Name] = item;
                        Changed?.Invoke(this, item);
                    }

                    public decimal TotalValue()
                    {
                        var total = 0m;
                        foreach (var item in _items.Values)
                        {
                            total += item.Quantity * item.Price;
                        }
                        return total;
                    }

                    public IEnumerable<Item> Cheapest(int count) =>
                        _items.Values
                              .OrderBy(i => i.Price)
                              .Take(count);

                    public static void Main()
                    {
                        var warehouse = new Warehouse();
                        warehouse.Add(new Item("Bolt", 120, 0.15m));
                        warehouse.Add(new Item("Nut", 300, 0.05m));
                        Console.WriteLine($"Value: {warehouse.TotalValue():C}");
                    }
                }
            }
            """,
        ["Python"] = """"
            import json
            from dataclasses import dataclass


            @dataclass
            class Task:
                title: str
                done: bool = False


            class Todo:
                """A list of tasks."""

                def __init__(self):
                    self.tasks = []

                def add(self, title):
                    # TODO: reject empty titles
                    self.tasks.append(Task(title))

                def finish(self, index):
                    if 0 <= index < len(self.tasks):
                        self.tasks[index].done = True
                    else:
                        raise IndexError(f"no task {index}")

                def report(self):
                    for number, task in enumerate(self.tasks, 1):
                        mark = "x" if task.done else " "
                        print(f"{number:>2}. [{mark}] {task.title}")


            if __name__ == "__main__":
                todo = Todo()
                todo.add("write the editor")
                todo.add("test the editor")
                todo.finish(0)
                todo.report()
            """",
        ["JSON"] = """
            {
              "name": "tessel-demo",
              "version": "1.5.0",
              "scripts": {
                "build": "tsc -p .",
                "test": "jest --coverage",
                "lint": "eslint src"
              },
              "dependencies": {
                "left-pad": "^1.3.0",
                "react": "^18.2.0"
              },
              "keywords": ["ui", "wpf", "editor"],
              "private": true
            }
            """,
        ["XML"] = """
            <?xml version="1.0" encoding="utf-8"?>
            <Project Sdk="Microsoft.NET.Sdk">

              <!-- The library project -->
              <PropertyGroup>
                <TargetFramework>net10.0-windows</TargetFramework>
                <UseWPF>true</UseWPF>
                <Version>1.5.0</Version>
              </PropertyGroup>

              <ItemGroup>
                <PackageReference Include="Example.Package" Version="2.1.0" />
                <ProjectReference Include="..\Other\Other.csproj" />
              </ItemGroup>

            </Project>
            """,
        ["SQL"] = """
            -- the orders of the last month
            SELECT c.name,
                   COUNT(o.id)      AS orders,
                   SUM(o.total)     AS revenue
            FROM customers c
            JOIN orders o ON o.customer_id = c.id
            WHERE o.created_at >= DATEADD(month, -1, GETDATE())
              AND o.status IN ('paid', 'shipped')
            GROUP BY c.name
            HAVING SUM(o.total) > 1000
            ORDER BY revenue DESC;
            """,
        ["JavaScript"] = """
            const items = [3, 1, 4, 1, 5, 9, 2, 6];

            function median(values) {
              const sorted = [...values].sort((a, b) => a - b);
              const middle = Math.floor(sorted.length / 2);
              return sorted.length % 2
                ? sorted[middle]
                : (sorted[middle - 1] + sorted[middle]) / 2;
            }

            class Stats {
              constructor(numbers) {
                this.numbers = numbers;
              }

              get mean() {
                return this.numbers.reduce((s, n) => s + n, 0) / this.numbers.length;
              }
            }

            console.log(median(items), new Stats(items).mean);
            """,
    };

    /// <summary>Snippets for C#, members after a dot for a few types, and the words of the text (the default provider).</summary>
    private sealed class DemoCompletionProvider : ICompletionProvider
    {
        private readonly WordCompletionProvider _words = new();

        public IReadOnlyList<char> TriggerCharacters { get; } = ['.'];

        public IReadOnlyList<CompletionItem> GetCompletions(CompletionContext context)
        {
            if (context.Trigger == '.')
            {
                var document = context.Document;
                var end = context.PrefixStart - 1;
                var start = end;
                while (start > 0 && (char.IsLetterOrDigit(document[start - 1]) || document[start - 1] == '_')) start--;
                var target = end > start ? document.GetText(start, end - start) : string.Empty;
                return target switch
                {
                    "Console" =>
                    [
                        new CompletionItem("WriteLine", CompletionKind.Function) { Detail = "void (string)", Documentation = "Writes a line to the standard output.", InsertText = "WriteLine($0)" },
                        new CompletionItem("Write", CompletionKind.Function) { Detail = "void (string)", InsertText = "Write($0)" },
                        new CompletionItem("ReadLine", CompletionKind.Function) { Detail = "string?", InsertText = "ReadLine()" },
                        new CompletionItem("Clear", CompletionKind.Function) { Detail = "void", InsertText = "Clear()" },
                    ],
                    "string" or "String" =>
                    [
                        new CompletionItem("IsNullOrEmpty", CompletionKind.Function) { Detail = "bool (string?)", InsertText = "IsNullOrEmpty($0)" },
                        new CompletionItem("Join", CompletionKind.Function) { Detail = "string (string, IEnumerable)", InsertText = "Join($0)" },
                        new CompletionItem("Format", CompletionKind.Function) { Detail = "string (string, params)", InsertText = "Format($0)" },
                    ],
                    _ =>
                    [
                        new CompletionItem("ToString", CompletionKind.Function) { Detail = "string", InsertText = "ToString()" },
                        new CompletionItem("Equals", CompletionKind.Function) { Detail = "bool (object?)", InsertText = "Equals($0)" },
                        new CompletionItem("GetHashCode", CompletionKind.Function) { Detail = "int", InsertText = "GetHashCode()" },
                    ],
                };
            }

            var items = new List<CompletionItem>(_words.GetCompletions(context));
            if (context.Language == CodeLanguages.CSharp)
            {
                items.Add(new CompletionItem("for", CompletionKind.Snippet) { Detail = "snippet", Documentation = "A for loop.", InsertText = "for (var i = 0; i < $0; i++)\n{\n}" });
                items.Add(new CompletionItem("foreach", CompletionKind.Snippet) { Detail = "snippet", Documentation = "A foreach loop.", InsertText = "foreach (var item in $0)\n{\n}" });
                items.Add(new CompletionItem("if", CompletionKind.Snippet) { Detail = "snippet", InsertText = "if ($0)\n{\n}" });
                items.Add(new CompletionItem("prop", CompletionKind.Snippet) { Detail = "snippet", Documentation = "An auto property.", InsertText = "public $0 Name { get; set; }" });
                items.Add(new CompletionItem("cw", CompletionKind.Snippet) { Detail = "snippet", Documentation = "Console.WriteLine", InsertText = "Console.WriteLine($0);" });
            }
            return items;
        }
    }
}
