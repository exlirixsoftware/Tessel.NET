using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Tessel.NET.Controls;

namespace Tessel.Gallery.Pages;

public partial class ChartsPage : UserControl
{
    private static readonly string[] Months = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

    private readonly Random _random = new(11);
    private readonly Dictionary<string, string> _samples = Samples();
    private bool _ready;

    public ChartsPage()
    {
        InitializeComponent();
        BuildCharts();

        foreach (var language in CodeLanguages.All) LanguagePicker.Items.Add(language.Name);
        LanguagePicker.SelectedItem = CodeLanguages.CSharp.Name;

        Source.Text = DemoText;
        StartShell();
        _ready = true;
        OnLanguageChanged(this, null!);
        OnSourceChanged(this, null!);
    }

    #region Terminal

    private void StartShell()
    {
        Shell.WriteLine("\u001b[1mTessel terminal\u001b[0m  -  type \u001b[36mhelp\u001b[0m for the commands.");
        Shell.WriteLine();
    }

    private void OnShellCommand(object? sender, TerminalCommandEventArgs e)
    {
        switch (e.Name.ToLowerInvariant())
        {
            case "":
                break;
            case "help":
                Shell.WriteLine("help            this list");
                Shell.WriteLine("echo <text>     writes the text");
                Shell.WriteLine("date            the date and time");
                Shell.WriteLine("colors          the kinds of text and the ANSI colors");
                Shell.WriteLine("theme <name>    light, dark or system");
                Shell.WriteLine("clear           clears the screen");
                break;
            case "echo":
                Shell.WriteLine(e.Arguments);
                break;
            case "date":
                Shell.WriteLine(DateTime.Now.ToString("F"));
                break;
            case "colors":
                Shell.WriteInfo("info: something worth knowing");
                Shell.WriteSuccess("success: it worked");
                Shell.WriteWarning("warning: check this");
                Shell.WriteError("error: it failed");
                Shell.WriteLine("ANSI: \u001b[31mred\u001b[0m \u001b[32mgreen\u001b[0m \u001b[33myellow\u001b[0m \u001b[34mblue\u001b[0m \u001b[35mmagenta\u001b[0m \u001b[36mcyan\u001b[0m \u001b[1mbold\u001b[0m");
                break;
            case "theme":
                if (Enum.TryParse<Tessel.NET.Theming.AppTheme>(e.Arguments, true, out var mode))
                {
                    Tessel.NET.Theming.ThemeManager.SetTheme(mode);
                    Shell.WriteSuccess($"Theme: {mode}");
                }
                else
                {
                    Shell.WriteError("Use: theme light | dark | system");
                }
                break;
            case "clear":
                Shell.Clear();
                break;
            default:
                Shell.WriteError($"'{e.Name}' is not a known command. Type help.");
                break;
        }
    }

    private void OnShellInterrupted(object? sender, EventArgs e) => Shell.WriteWarning("Cancelled.");

    #endregion

    #region Charts

    private IEnumerable<double> Random(int count, double min, double max) => Enumerable.Range(0, count).Select(_ => Math.Round(min + _random.NextDouble() * (max - min)));

    private void BuildCharts()
    {
        LineChart.Categories = Enumerable.Range(1, 14).Select(d => d.ToString()).ToList();
        LineChart.Series.Clear();
        LineChart.Series.Add(new ChartSeries { Name = "Visitors", Values = new[] { 120d, 132, 101, 134, 190, 230, 210, 180, 195, 240, 260, 230, 280, 310 } });
        LineChart.Series.Add(new ChartSeries { Name = "Returning", Values = new[] { 40d, 52, 48, 61, 70, 96, 90, 80, 88, 102, 110, 99, 125, 140 } });

        BarChart.Categories = new[] { "Q1", "Q2", "Q3", "Q4" };
        BarChart.Series.Clear();
        BarChart.Series.Add(new ChartSeries { Name = "2025", Values = new[] { 42000d, 51000, 48000, 63000 } });
        BarChart.Series.Add(new ChartSeries { Name = "2026", Values = new[] { 51000d, 58000, 61000, 72000 } });

        StackChart.Categories = new[] { "Mon", "Tue", "Wed", "Thu", "Fri" };
        StackChart.Series.Clear();
        StackChart.Series.Add(new ChartSeries { Name = "Open", Values = new[] { 12d, 9, 14, 8, 11 }, Brush = (Brush)Application.Current.Resources["Tessel.DangerBrush"] });
        StackChart.Series.Add(new ChartSeries { Name = "In progress", Values = new[] { 7d, 11, 6, 9, 5 }, Brush = (Brush)Application.Current.Resources["Tessel.WarningBrush"] });
        StackChart.Series.Add(new ChartSeries { Name = "Closed", Values = new[] { 20d, 24, 18, 27, 31 }, Brush = (Brush)Application.Current.Resources["Tessel.SuccessBrush"] });

        MixedChart.Categories = Months.Take(6).ToList();
        MixedChart.Series.Clear();
        MixedChart.Series.Add(new ChartSeries { Name = "Sales", Values = new[] { 30d, 42, 38, 55, 61, 70 } });
        MixedChart.Series.Add(new ChartSeries { Name = "Target", Kind = ChartKind.Line, Values = new[] { 35d, 40, 45, 50, 58, 65 }, Brush = (Brush)Application.Current.Resources["Tessel.WarningBrush"] });

        DonutChart.Categories = new[] { "Search", "Direct", "Social", "Email", "Other" };
        DonutChart.Series.Clear();
        DonutChart.Series.Add(new ChartSeries { Name = "Share", Values = new[] { 42d, 24, 18, 11, 5 } });

        ScatterChart.Series.Clear();
        ScatterChart.Series.Add(new ChartSeries { Name = "Women", Points = Enumerable.Range(0, 28).Select(_ => new Point(150 + _random.NextDouble() * 35, 48 + _random.NextDouble() * 32)).ToList() });
        ScatterChart.Series.Add(new ChartSeries { Name = "Men", Points = Enumerable.Range(0, 28).Select(_ => new Point(165 + _random.NextDouble() * 35, 62 + _random.NextDouble() * 38)).ToList() });
    }

    private void OnRandomData(object sender, RoutedEventArgs e)
    {
        foreach (var chart in new[] { LineChart, BarChart, StackChart, MixedChart })
        {
            foreach (var series in chart.Series)
            {
                var current = series.Values?.Cast<object>().Select(Convert.ToDouble).ToList() ?? [];
                var count = current.Count;
                var max = current.DefaultIfEmpty(100).Max();
                series.Values = Random(count, max * 0.3, max * 1.2).ToList();
            }
        }
        DonutChart.Series[0].Values = Random(5, 5, 50).ToList();
        ChartInfo.Text = "New data";
    }

    private void OnKindChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        LineChart.Kind = KindPicker.SelectedIndex switch
        {
            1 => ChartKind.Line,
            2 => ChartKind.Bar,
            _ => ChartKind.Area,
        };
    }

    private void OnChartClicked(object sender, RoutedEventArgs e)
    {
        var point = (ChartPointEventArgs)e;
        var chart = (Chart)sender;
        ChartInfo.Text = $"{chart.Title}: {point.Category ?? "point " + (point.Index + 1)} = {point.Value:0.##}" + (point.Series?.Name is { } name ? $" ({name})" : string.Empty);
    }

    #endregion

    #region Code

    private void OnLanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || LanguagePicker.SelectedItem is not string name) return;
        Block.Code = _samples[name];
        OnCodeOptions(this, null!);
    }

    private void OnCodeOptions(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        var name = LanguagePicker.SelectedItem as string ?? CodeLanguages.CSharp.Name;
        Block.Syntax = AutoSwitch.IsChecked == true ? "auto" : name;
        Block.ShowLineNumbers = LinesSwitch.IsChecked == true;
        Block.WordWrap = WrapSwitch.IsChecked == true;

        var detected = CodeDetector.Detect(Block.Code);
        DetectInfo.Text = detected.Language == null
            ? "Detection: no language found"
            : $"Detection: {detected.Language.Name} ({detected.Confidence:P0} sure, code score {detected.CodeScore:0.00}); shown as {Block.ResolvedLanguage.Name}";
    }

    private void OnSourceChanged(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        Smart.DetectCode = DetectSwitch.IsChecked == true;
        Smart.Text = Source.Text;
        var code = Smart.Segments.Where(s => s.Kind == TextSegmentKind.Code).ToList();
        SegmentInfo.Text = $"{Smart.Segments.Count} parts, {code.Count} code block(s)" + (code.Count > 0 ? ": " + string.Join(", ", code.Select(s => s.Language?.Name + (s.IsFenced ? " (fenced)" : " (detected)"))) : string.Empty);
    }

    private const string DemoText = """
        Here is how you can read a file in Python. Use `open` with a context manager:

        ```python
        from pathlib import Path

        def count_lines(path):
            with open(path, encoding="utf-8") as f:
                return sum(1 for _ in f)

        print(count_lines(Path("notes.txt")))
        ```

        In C# it is shorter, and this paragraph has no fence at all, so the code is detected on its own:

        var lines = File.ReadAllLines("notes.txt");
        Console.WriteLine($"{lines.Length} lines");

        You can also ask the database for the busiest users:

        SELECT name, COUNT(*) AS posts
        FROM users u JOIN posts p ON p.user_id = u.id
        WHERE u.active = 1
        GROUP BY name ORDER BY posts DESC;

        And a config file looks like this:

            version: "3"
            services:
              web:
                image: nginx

        That is all, thanks for reading!
        """;

    private static Dictionary<string, string> Samples() => new()
    {
        ["C#"] = "using System;\nusing System.Linq;\n\nnamespace Demo;\n\n[Serializable]\npublic class Greeter\n{\n    private readonly string _name;\n\n    public Greeter(string name) => _name = name;\n\n    // Says hello to everybody in the list.\n    public async Task<int> HelloAsync(IEnumerable<string> people)\n    {\n        foreach (var person in people.Where(p => p.Length > 2))\n        {\n            Console.WriteLine($\"Hello {person}, I am {_name}! 42\");\n        }\n        return await Task.FromResult(people.Count());\n    }\n}",
        ["Java"] = "package demo;\n\nimport java.util.List;\n\npublic class Main {\n    @Override\n    public String toString() { return \"Main\"; }\n\n    public static void main(String[] args) {\n        List<String> names = List.of(\"Ada\", \"Alan\");\n        for (String name : names) {\n            System.out.println(\"Hello \" + name); // greet\n        }\n    }\n}",
        ["JavaScript"] = "import { readFile } from 'fs/promises';\n\nconst greet = async (name = 'world') => {\n  const text = await readFile('./greeting.txt', 'utf8');\n  console.log(`${text}, ${name}!`); // template string\n  return /^[a-z]+$/i.test(name) ? true : null;\n};\n\nexport default function main() {\n  document.querySelector('#out').textContent = greet('Ada');\n}",
        ["TypeScript"] = "interface User {\n  id: number;\n  name: string;\n  email?: string;\n}\n\nexport type Id = User['id'];\n\nexport class Repo<T extends User> {\n  private items: T[] = [];\n\n  add(item: T): void {\n    this.items.push(item);\n  }\n\n  find(id: Id): T | undefined {\n    return this.items.find((x) => x.id === id);\n  }\n}",
        ["Python"] = "from dataclasses import dataclass\n\n@dataclass\nclass Point:\n    x: float\n    y: float = 0.0\n\n    def distance(self, other: \"Point\") -> float:\n        \"\"\"Distance to another point.\"\"\"\n        return ((self.x - other.x) ** 2 + (self.y - other.y) ** 2) ** 0.5\n\nif __name__ == \"__main__\":\n    p = Point(3, 4)  # a point\n    print(f\"Distance: {p.distance(Point(0))}\")",
        ["C"] = "#include <stdio.h>\n#include <stdlib.h>\n\n#define SIZE 10\n\nint main(void) {\n    int *numbers = malloc(SIZE * sizeof(int));\n    for (int i = 0; i < SIZE; i++) {\n        numbers[i] = i * i;\n        printf(\"%d squared is %d\\n\", i, numbers[i]);\n    }\n    free(numbers);\n    return 0; /* done */\n}",
        ["C++"] = "#include <iostream>\n#include <vector>\n#include <memory>\n\ntemplate <typename T>\nclass Stack {\npublic:\n    void push(const T& value) { items_.push_back(value); }\n    T pop() {\n        T top = items_.back();\n        items_.pop_back();\n        return top;\n    }\nprivate:\n    std::vector<T> items_;\n};\n\nint main() {\n    auto stack = std::make_unique<Stack<int>>();\n    stack->push(42);\n    std::cout << stack->pop() << std::endl;\n}",
        ["Go"] = "package main\n\nimport (\n\t\"fmt\"\n\t\"sync\"\n)\n\ntype Counter struct {\n\tmu sync.Mutex\n\tn  int\n}\n\nfunc (c *Counter) Inc() {\n\tc.mu.Lock()\n\tdefer c.mu.Unlock()\n\tc.n++\n}\n\nfunc main() {\n\tcounter := &Counter{}\n\tvar wg sync.WaitGroup\n\tfor i := 0; i < 100; i++ {\n\t\twg.Add(1)\n\t\tgo func() { defer wg.Done(); counter.Inc() }()\n\t}\n\twg.Wait()\n\tfmt.Println(\"total:\", counter.n)\n}",
        ["Rust"] = "use std::collections::HashMap;\n\n#[derive(Debug, Clone)]\nstruct User {\n    name: String,\n    age: u32,\n}\n\nfn oldest<'a>(users: &'a [User]) -> Option<&'a User> {\n    users.iter().max_by_key(|u| u.age)\n}\n\nfn main() {\n    let mut ages: HashMap<String, u32> = HashMap::new();\n    ages.insert(String::from(\"Ada\"), 36);\n    let users = vec![User { name: \"Ada\".into(), age: 36 }];\n    println!(\"{:?}\", oldest(&users));\n}",
        ["Kotlin"] = "package demo\n\nimport kotlinx.coroutines.*\n\ndata class User(val name: String, val age: Int = 18)\n\nsealed interface Result {\n    object Loading : Result\n    data class Ok(val users: List<User>) : Result\n}\n\nfun main() = runBlocking {\n    val users = listOf(User(\"Ada\", 36), User(\"Alan\"))\n    val names = users.filter { it.age > 20 }.map { it.name }\n    println(\"Adults: $names\") // string template\n}",
        ["Swift"] = "import SwiftUI\n\nstruct ContentView: View {\n    @State private var count = 0\n\n    var body: some View {\n        VStack(spacing: 12) {\n            Text(\"Tapped \\(count) times\")\n                .font(.title)\n            Button(\"Tap me\") {\n                count += 1\n            }\n        }\n        .padding()\n    }\n}",
        ["PHP"] = "<?php\n\nnamespace App\\Models;\n\nclass User\n{\n    private array $roles = ['admin', 'editor'];\n\n    public function __construct(private string $name) {}\n\n    public function greet(): string\n    {\n        // build the greeting\n        return \"Hello {$this->name}\" . count($this->roles);\n    }\n}\n\n$user = new User(\"Ada\");\necho $user->greet();\n?>",
        ["Ruby"] = "require 'json'\n\nclass Greeter\n  attr_reader :name\n\n  def initialize(name)\n    @name = name\n  end\n\n  def hello\n    puts \"Hello, #{@name}!\" # say hi\n  end\nend\n\n%w[Ada Alan].each do |person|\n  Greeter.new(person).hello\nend\n\nconfig = { mode: :fast, retries: 3 }",
        ["SQL"] = "-- the busiest users of the last month\nSELECT u.name,\n       COUNT(*) AS posts,\n       AVG(p.score) AS average_score\nFROM users u\nINNER JOIN posts p ON p.user_id = u.id\nWHERE p.created_at >= '2026-10-01'\n  AND u.active = 1\nGROUP BY u.name\nHAVING COUNT(*) > 5\nORDER BY posts DESC\nLIMIT 10;\n\nCREATE TABLE tags (id INT PRIMARY KEY, label VARCHAR(40) NOT NULL);",
        ["HTML"] = "<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n  <meta charset=\"utf-8\">\n  <title>Hello &amp; welcome</title>\n  <link rel=\"stylesheet\" href=\"site.css\">\n</head>\n<body class=\"home\">\n  <!-- the main navigation -->\n  <nav id=\"menu\"><a href=\"/\">Home</a></nav>\n  <p>Don't panic, it's just a page.</p>\n  <script src=\"app.js\"></script>\n</body>\n</html>",
        ["XML"] = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<Window x:Class=\"Demo.MainWindow\"\n        xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"\n        xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"\n        Title=\"Demo\" Width=\"600\">\n  <!-- layout -->\n  <Grid>\n    <Button x:Name=\"Go\" Content=\"Click &amp; go\" Click=\"OnGo\" />\n    <![CDATA[ raw text ]]>\n  </Grid>\n</Window>",
        ["CSS"] = "@import url('theme.css');\n\n:root {\n  --accent: #4f46e5;\n}\n\n/* cards */\n.card:hover > .title,\n#main a::after {\n  color: var(--accent);\n  margin: 0 auto 12px;\n  font-size: 1.25rem;\n  transition: all 0.2s ease-in-out !important;\n  background: linear-gradient(90deg, rgba(0, 0, 0, .1), transparent);\n}\n\n@media (max-width: 600px) {\n  .card { display: none; }\n}",
        ["JSON"] = "{\n  \"name\": \"tessel-demo\",\n  \"version\": \"1.3.0\",\n  \"private\": true,\n  \"scripts\": {\n    \"build\": \"tsc -p .\",\n    \"test\": \"jest --coverage\"\n  },\n  \"dependencies\": { \"left-pad\": \"^1.3.0\" },\n  \"keywords\": [\"ui\", \"wpf\", null],\n  \"ratio\": -2.5e3,\n  \"stable\": true\n}",
        ["YAML"] = "# docker compose file\nversion: \"3.9\"\nservices:\n  web:\n    image: nginx:1.25\n    ports:\n      - \"80:80\"\n    environment:\n      DEBUG: true\n      RETRIES: 3\n    depends_on: [db]\n  db:\n    image: postgres\n    volumes:\n      - data:&vol /var/lib/postgresql\nvolumes:\n  data: {}",
        ["Bash"] = "#!/bin/bash\nset -euo pipefail\n\nNAME=\"${1:-world}\"  # first argument\n\nif [ -f \"./config.env\" ]; then\n  source ./config.env\nfi\n\nfor file in *.log; do\n  echo \"Compressing $file\"\n  tar --create --gzip --file \"$file.tgz\" \"$file\"\ndone\n\nsudo apt-get install -y curl | grep -v \"already\"",
        ["PowerShell"] = "<# Cleans old log files #>\nparam(\n    [string]$Path = \"C:\\Logs\",\n    [int]$Days = 30\n)\n\n$limit = (Get-Date).AddDays(-$Days)\nGet-ChildItem -Path $Path -Recurse -Filter *.log |\n    Where-Object { $_.LastWriteTime -lt $limit } |\n    ForEach-Object {\n        Write-Host \"Removing $($_.Name)\" # log it\n        Remove-Item $_.FullName -Force\n    }",
    };

    #endregion
}
