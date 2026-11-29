using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Tessel.NET.Controls;

/// <summary>What a <see cref="MacroStep"/> does.</summary>
public enum MacroStepKind
{
    /// <summary>Types text the way the keyboard does (auto indent and auto close apply).</summary>
    Text,
    /// <summary>Runs a named editor command (see <see cref="CodeEditor.CommandNames"/>), optionally several times.</summary>
    Command,
    /// <summary>Searches for the next (or previous) match and selects it.</summary>
    Find,
    /// <summary>Replaces the selected match, or every match.</summary>
    Replace,
    /// <summary>Moves the caret to a line.</summary>
    GoToLine,
}

/// <summary>One step of an <see cref="EditorMacro"/>. Make steps with the static methods.</summary>
public sealed class MacroStep
{
    private MacroStep(MacroStepKind kind) => Kind = kind;

    public MacroStepKind Kind { get; }

    /// <summary>The typed text (Text), the command name (Command) or the text to search for (Find, Replace).</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>How often a Command runs.</summary>
    public int Count { get; set; } = 1;

    /// <summary>The replacement of a Replace step.</summary>
    public string Replacement { get; init; } = string.Empty;

    public bool MatchCase { get; init; }

    public bool WholeWord { get; init; }

    public bool UseRegex { get; init; }

    /// <summary>A Find step searches backwards.</summary>
    public bool Backward { get; init; }

    /// <summary>A Replace step replaces every match instead of the selected one.</summary>
    public bool All { get; init; }

    /// <summary>The line (from 1) of a GoToLine step.</summary>
    public int Line { get; init; } = 1;

    public int Column { get; init; } = 1;

    public static MacroStep Type(string text) => new(MacroStepKind.Text) { Text = text };

    public static MacroStep Command(string name, int count = 1) => new(MacroStepKind.Command) { Text = name, Count = Math.Max(1, count) };

    public static MacroStep Find(string text, bool matchCase = false, bool wholeWord = false, bool useRegex = false, bool backward = false) =>
        new(MacroStepKind.Find) { Text = text, MatchCase = matchCase, WholeWord = wholeWord, UseRegex = useRegex, Backward = backward };

    public static MacroStep Replace(string text, string replacement, bool all = false, bool matchCase = false, bool wholeWord = false, bool useRegex = false) =>
        new(MacroStepKind.Replace) { Text = text, Replacement = replacement, All = all, MatchCase = matchCase, WholeWord = wholeWord, UseRegex = useRegex };

    public static MacroStep GoToLine(int line, int column = 1) => new(MacroStepKind.GoToLine) { Line = line, Column = column };

    internal MacroStep Clone() => (MacroStep)MemberwiseClone();

    /// <summary>A readable form: <c>Type "foo"</c>, <c>LineDown x3</c>, <c>Find "x"</c>.</summary>
    public override string ToString() => Kind switch
    {
        MacroStepKind.Text => "Type \"" + Visible(Text) + "\"",
        MacroStepKind.Command => Count > 1 ? $"{Text} x{Count}" : Text,
        MacroStepKind.Find => (Backward ? "Find previous \"" : "Find \"") + Text + "\"" + Options(),
        MacroStepKind.Replace => (All ? "Replace all \"" : "Replace \"") + Text + "\" with \"" + Replacement + "\"" + Options(),
        _ => $"Go to line {Line}" + (Column > 1 ? ":" + Column : string.Empty),
    };

    private string Options() => (MatchCase ? " [Aa]" : string.Empty) + (WholeWord ? " [word]" : string.Empty) + (UseRegex ? " [regex]" : string.Empty);

    private static string Visible(string text) => text.Replace("\n", "\\n").Replace("\t", "\\t");
}

/// <summary>
/// A list of steps that can be played back: recorded from the keyboard (<see cref="CodeEditor.StartMacroRecording"/>) or built in code.
/// <code>new EditorMacro("Wrap in quotes").Command("LineStart").Type("\"").Command("LineEnd").Type("\"")</code>
/// </summary>
public sealed class EditorMacro
{
    private readonly List<MacroStep> _steps = [];

    public EditorMacro(string name = "Macro") => Name = name;

    public string Name { get; set; }

    public IList<MacroStep> Steps => _steps;

    public EditorMacro Type(string text)
    {
        _steps.Add(MacroStep.Type(text));
        return this;
    }

    public EditorMacro Command(string name, int count = 1)
    {
        _steps.Add(MacroStep.Command(name, count));
        return this;
    }

    public EditorMacro Find(string text, bool matchCase = false, bool wholeWord = false, bool useRegex = false, bool backward = false)
    {
        _steps.Add(MacroStep.Find(text, matchCase, wholeWord, useRegex, backward));
        return this;
    }

    public EditorMacro Replace(string text, string replacement, bool all = false, bool matchCase = false, bool wholeWord = false, bool useRegex = false)
    {
        _steps.Add(MacroStep.Replace(text, replacement, all, matchCase, wholeWord, useRegex));
        return this;
    }

    public EditorMacro GoToLine(int line, int column = 1)
    {
        _steps.Add(MacroStep.GoToLine(line, column));
        return this;
    }

    public EditorMacro Clone()
    {
        var copy = new EditorMacro(Name);
        foreach (var step in _steps) copy._steps.Add(step.Clone());
        return copy;
    }

    public override string ToString() => Name + " (" + _steps.Count + " steps)";

    // ---------------------------------------------------------------------------------------------------------------- JSON

    /// <summary>Saves the macro as JSON.</summary>
    public string ToJson(bool indented = true) => ToJson([this], indented, single: true);

    /// <summary>Saves several macros as one JSON text.</summary>
    public static string ToJson(IEnumerable<EditorMacro> macros, bool indented = true) => ToJson(macros, indented, single: false);

    private static string ToJson(IEnumerable<EditorMacro> macros, bool indented, bool single)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = indented }))
        {
            if (!single) writer.WriteStartArray();
            foreach (var macro in macros)
            {
                writer.WriteStartObject();
                writer.WriteString("name", macro.Name);
                writer.WriteStartArray("steps");
                foreach (var step in macro._steps) WriteStep(writer, step);
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            if (!single) writer.WriteEndArray();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WriteStep(Utf8JsonWriter writer, MacroStep step)
    {
        writer.WriteStartObject();
        writer.WriteString("kind", step.Kind.ToString());
        switch (step.Kind)
        {
            case MacroStepKind.Text:
                writer.WriteString("text", step.Text);
                break;
            case MacroStepKind.Command:
                writer.WriteString("name", step.Text);
                if (step.Count != 1) writer.WriteNumber("count", step.Count);
                break;
            case MacroStepKind.Find:
            case MacroStepKind.Replace:
                writer.WriteString("text", step.Text);
                if (step.Kind == MacroStepKind.Replace)
                {
                    writer.WriteString("replacement", step.Replacement);
                    if (step.All) writer.WriteBoolean("all", true);
                }
                if (step.Backward) writer.WriteBoolean("backward", true);
                if (step.MatchCase) writer.WriteBoolean("matchCase", true);
                if (step.WholeWord) writer.WriteBoolean("wholeWord", true);
                if (step.UseRegex) writer.WriteBoolean("regex", true);
                break;
            case MacroStepKind.GoToLine:
                writer.WriteNumber("line", step.Line);
                if (step.Column != 1) writer.WriteNumber("column", step.Column);
                break;
        }
        writer.WriteEndObject();
    }

    /// <summary>Loads one macro (or the first of a list) from JSON.</summary>
    public static EditorMacro FromJson(string json) => ListFromJson(json).FirstOrDefault() ?? new EditorMacro();

    /// <summary>Loads macros saved with <see cref="ToJson(IEnumerable{EditorMacro}, bool)"/> (or a single macro).</summary>
    public static List<EditorMacro> ListFromJson(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var macros = new List<EditorMacro>();
        foreach (var element in root.ValueKind == JsonValueKind.Array ? root.EnumerateArray().ToList() : [root])
        {
            var macro = new EditorMacro(Text(element, "name", "Macro"));
            if (element.TryGetProperty("steps", out var steps))
            {
                foreach (var stepElement in steps.EnumerateArray())
                {
                    if (ReadStep(stepElement) is { } step) macro._steps.Add(step);
                }
            }
            macros.Add(macro);
        }
        return macros;
    }

    private static string Text(JsonElement element, string name, string fallback = "") =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? fallback : fallback;

    private static int Number(JsonElement element, string name, int fallback) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : fallback;

    private static bool Flag(JsonElement element, string name) => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static MacroStep? ReadStep(JsonElement element)
    {
        if (!Enum.TryParse<MacroStepKind>(Text(element, "kind"), true, out var kind)) return null;
        return kind switch
        {
            MacroStepKind.Text => MacroStep.Type(Text(element, "text")),
            MacroStepKind.Command => MacroStep.Command(Text(element, "name"), Number(element, "count", 1)),
            MacroStepKind.Find => MacroStep.Find(Text(element, "text"), Flag(element, "matchCase"), Flag(element, "wholeWord"), Flag(element, "regex"), Flag(element, "backward")),
            MacroStepKind.Replace => MacroStep.Replace(Text(element, "text"), Text(element, "replacement"), Flag(element, "all"), Flag(element, "matchCase"), Flag(element, "wholeWord"), Flag(element, "regex")),
            _ => MacroStep.GoToLine(Number(element, "line", 1), Number(element, "column", 1)),
        };
    }
}

/// <summary>What happened when a macro was played.</summary>
public readonly record struct MacroPlayResult(int Completed, bool StoppedByFailure, string? FailedStep);

/// <summary>Raised when macro recording starts or stops.</summary>
public sealed class MacroRecordedEventArgs : EventArgs
{
    internal MacroRecordedEventArgs(EditorMacro macro) => Macro = macro;

    public EditorMacro Macro { get; }
}
