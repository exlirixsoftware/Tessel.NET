using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;

namespace Tessel.NET.Controls;

public partial class CodeEditor
{
    /// <summary>The most repeats a macro played "until it fails" may run (a stop for macros that never fail).</summary>
    public const int MaxMacroRuns = 100_000;

    /// <summary>How long a macro may run before it is stopped (a stop for macros that never fail).</summary>
    public TimeSpan MacroTimeLimit { get; set; } = TimeSpan.FromSeconds(10);

    private Dictionary<string, Func<bool?>>? _commands;
    private EditorMacro? _recording;
    private bool _playingMacro;

    public static readonly DependencyProperty IsRecordingMacroProperty = DependencyProperty.Register(
        nameof(IsRecordingMacro), typeof(bool), typeof(CodeEditor), new PropertyMetadata(false));

    /// <summary>True while the keyboard is being recorded into a macro (Ctrl+Shift+R starts and stops it).</summary>
    public bool IsRecordingMacro
    {
        get => (bool)GetValue(IsRecordingMacroProperty);
        private set => SetValue(IsRecordingMacroProperty, value);
    }

    /// <summary>Macros of your own that can be played by name (<see cref="PlayMacro(string, int, bool)"/>); recorded macros are not added automatically.</summary>
    public ObservableCollection<EditorMacro> Macros { get; } = [];

    /// <summary>The macro that was recorded last (Ctrl+Shift+P plays it).</summary>
    public EditorMacro? LastMacro { get; set; }

    /// <summary>Commands of your own: name to a function that returns whether it worked. They can be used in macros and run with <see cref="ExecuteCommand"/>.</summary>
    public Dictionary<string, Func<CodeEditor, bool>> CustomCommands { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Raised when recording stops with the macro that was recorded.</summary>
    public event EventHandler<MacroRecordedEventArgs>? MacroRecorded;

    /// <summary>Raised when recording starts or stops.</summary>
    public event EventHandler? MacroRecordingChanged;

    /// <summary>Raised after a macro was played.</summary>
    public event EventHandler<MacroPlayResult>? MacroPlayed;

    // ---------------------------------------------------------------------------------------------------------------- commands

    private Dictionary<string, Func<bool?>> CommandTable => _commands ??= CreateCommands();

    /// <summary>The names of the built-in commands (and your <see cref="CustomCommands"/>) that macros and <see cref="ExecuteCommand"/> know.</summary>
    public IEnumerable<string> CommandNames => CommandTable.Keys.Concat(CustomCommands.Keys).OrderBy(n => n, StringComparer.OrdinalIgnoreCase);

    private Dictionary<string, Func<bool?>> CreateCommands()
    {
        var c = new Dictionary<string, Func<bool?>>(StringComparer.OrdinalIgnoreCase);
        void Add(string name, Action action) => c[name] = () =>
        {
            action();
            return null;
        };
        void Condition(string name, Func<bool> function) => c[name] = () => function();
        // a command that goes to a fixed place or flips a setting always counts as done, even when nothing changed
        void Always(string name, Action action) => c[name] = () =>
        {
            action();
            return true;
        };
        void Motion(string name, Action<bool> move, bool absolute = false)
        {
            if (absolute)
            {
                Always(name, () => move(false));
                Always("Select" + name, () => move(true));
                return;
            }
            Add(name, () => move(false));
            Add("Select" + name, () => move(true));
        }

        Motion("CharLeft", extend =>
        {
            if (!extend && _anchor != _caret) SetSelection(SelectionStart, SelectionStart);
            else MoveCaret(StepLeft(_caret), extend);
        });
        Motion("CharRight", extend =>
        {
            if (!extend && _anchor != _caret) SetSelection(SelectionStart + SelectionLength, SelectionStart + SelectionLength);
            else MoveCaret(StepRight(_caret), extend);
        });
        Motion("WordLeft", extend => MoveCaret(PreviousWordBoundary(_caret), extend));
        Motion("WordRight", extend => MoveCaret(NextWordBoundary(_caret), extend));
        // up and down count as done only when they reach another line (on the first or last line they fail, so "repeat until it fails" ends there)
        void Vertical(string name, int rows)
        {
            bool Move(bool extend)
            {
                var before = RowOf(_caret).Row;
                MoveVertical(rows, extend);
                return RowOf(_caret).Row != before;
            }
            Condition(name, () => Move(false));
            Condition("Select" + name, () => Move(true));
        }
        Vertical("LineUp", -1);
        Vertical("LineDown", 1);
        Motion("PageUp", extend => MovePage(-1, extend));
        Motion("PageDown", extend => MovePage(1, extend));
        Motion("LineStart", extend => MoveCaret(HomeOffset(_caret), extend), true);
        Motion("LineEnd", extend => MoveCaret(Document.GetLineEnd(Document.GetLineOfOffset(_caret)), extend), true);
        Motion("DocumentStart", extend => MoveCaret(0, extend), true);
        Motion("DocumentEnd", extend => MoveCaret(Document.Length, extend), true);

        Add("NewLine", () => TypeText("\n"));
        Add("Backspace", Backspace);
        Add("Delete", DeleteForward);
        Add("DeleteWordLeft", DeleteWordBackward);
        Add("DeleteWordRight", DeleteWordForward);
        Add("InsertLineBelow", () => InsertLine(true));
        Add("InsertLineAbove", () => InsertLine(false));
        Add("Indent", Indent);
        Add("Outdent", Outdent);
        Add("IndentLines", () => ChangeIndentation(false));
        Add("ToggleLineComment", ToggleLineComment);
        Add("ToggleBlockComment", ToggleBlockComment);
        Add("MoveLinesUp", () => MoveLines(false));
        Add("MoveLinesDown", () => MoveLines(true));
        Add("DuplicateLinesUp", () => DuplicateLines(false));
        Add("DuplicateLinesDown", () => DuplicateLines(true));
        Add("DeleteLines", DeleteLines);
        Add("JoinLines", JoinLines);
        Always("SelectLine", SelectLine);
        Always("SelectAll", SelectAll);
        Always("ClearSelection", () => SetSelection(_caret, _caret));
        Add("Cut", Cut);
        Always("Copy", Copy);
        Add("Paste", Paste);
        Add("Undo", Undo);
        Add("Redo", Redo);
        Add("UpperCase", () => ConvertCase(true));
        Add("LowerCase", () => ConvertCase(false));
        Add("TrimTrailingWhitespace", TrimTrailingWhitespace);
        Add("ConvertIndentationToSpaces", () => ConvertIndentation(true));
        Add("ConvertIndentationToTabs", () => ConvertIndentation(false));
        Add("GoToMatchingBracket", () => GoToMatchingBracket());
        Add("SelectToMatchingBracket", () => GoToMatchingBracket(true));
        Always("ToggleOverwrite", () => IsOverwriteMode = !IsOverwriteMode);
        Always("FoldAll", () => FoldAll());
        Always("UnfoldAll", UnfoldAll);
        Always("FoldRegion", () => FoldAtCaret(true));
        Always("UnfoldRegion", () => FoldAtCaret(false));
        Always("ToggleFold", ToggleFoldAtCaret);
        Always("ToggleBookmark", () => ToggleBookmark(CaretLine));
        Always("ToggleBreakpoint", () => ToggleBreakpoint(CaretLine));
        Condition("NextBookmark", () => GoToBookmark(true));
        Condition("PreviousBookmark", () => GoToBookmark(false));
        Condition("FindNext", FindNext);
        Condition("FindPrevious", FindPrevious);
        Condition("ReplaceCurrent", ReplaceCurrent);
        Condition("ReplaceAll", () => ReplaceAll() > 0);
        Always("ScrollUp", () => ScrollByRows(-1));
        Always("ScrollDown", () => ScrollByRows(1));
        return c;
    }

    /// <summary>
    /// Runs a built-in command by name ("LineDown", "ToggleLineComment", "SelectWordRight", ...; see <see cref="CommandNames"/>) or one of your
    /// <see cref="CustomCommands"/>. Returns whether it did something: the text or the caret changed, or the command said so. Unknown names return false.
    /// While a macro is being recorded the command is recorded.
    /// </summary>
    public bool ExecuteCommand(string name)
    {
        if (!_playingMacro) RecordCommand(name);
        return InvokeCommand(name);
    }

    private bool InvokeCommand(string name)
    {
        var version = Document.Version;
        var anchor = _anchor;
        var caret = _caret;
        if (CommandTable.TryGetValue(name, out var builtIn))
        {
            var result = builtIn();
            return result ?? (Document.Version != version || _anchor != anchor || _caret != caret);
        }
        if (CustomCommands.TryGetValue(name, out var custom)) return custom(this);
        return false;
    }

    /// <summary>The key handler runs commands through this so they can be recorded.</summary>
    private bool Cmd(string name)
    {
        ExecuteCommand(name);
        return true;
    }

    // ---------------------------------------------------------------------------------------------------------------- recording

    /// <summary>Starts recording what is typed and the commands that are run (the keyboard, the context menu, the find panel). The mouse is not recorded. Returns false when a recording is running.</summary>
    public bool StartMacroRecording(string name = "Recorded macro")
    {
        if (_recording != null || _playingMacro) return false;
        _recording = new EditorMacro(name);
        IsRecordingMacro = true;
        MacroRecordingChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Stops recording and returns the macro (also in <see cref="LastMacro"/> and <see cref="MacroRecorded"/>); null when nothing was recording.</summary>
    public EditorMacro? StopMacroRecording()
    {
        var macro = _recording;
        if (macro == null) return null;
        _recording = null;
        IsRecordingMacro = false;
        LastMacro = macro;
        MacroRecordingChanged?.Invoke(this, EventArgs.Empty);
        MacroRecorded?.Invoke(this, new MacroRecordedEventArgs(macro));
        return macro;
    }

    /// <summary>Stops recording and throws the steps away.</summary>
    public void CancelMacroRecording()
    {
        if (_recording == null) return;
        _recording = null;
        IsRecordingMacro = false;
        MacroRecordingChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Starts recording, or stops it when it runs.</summary>
    public EditorMacro? ToggleMacroRecording()
    {
        if (_recording != null) return StopMacroRecording();
        StartMacroRecording();
        return null;
    }

    private void RecordCommand(string name)
    {
        var macro = _recording;
        if (macro == null) return;
        switch (name.ToLowerInvariant())
        {
            case "findnext":
            case "findprevious":
                macro.Steps.Add(MacroStep.Find(FindText, FindMatchCase, FindWholeWord, FindUseRegex, name.Equals("FindPrevious", StringComparison.OrdinalIgnoreCase)));
                return;
            case "replacecurrent":
            case "replaceall":
                macro.Steps.Add(MacroStep.Replace(FindText, ReplaceText, name.Equals("ReplaceAll", StringComparison.OrdinalIgnoreCase), FindMatchCase, FindWholeWord, FindUseRegex));
                return;
        }
        if (macro.Steps.Count > 0 && macro.Steps[^1] is { Kind: MacroStepKind.Command } last && last.Text.Equals(name, StringComparison.OrdinalIgnoreCase)) last.Count++;
        else macro.Steps.Add(MacroStep.Command(name));
    }

    /// <summary>Text typed by the user; consecutive typing is one step.</summary>
    private void RecordTyped(string text)
    {
        var macro = _recording;
        if (macro == null || _playingMacro) return;
        if (text == "\n")
        {
            RecordCommand("NewLine");
            return;
        }
        if (macro.Steps.Count > 0 && macro.Steps[^1] is { Kind: MacroStepKind.Text } last)
        {
            macro.Steps[^1] = MacroStep.Type(last.Text + text);
            return;
        }
        macro.Steps.Add(MacroStep.Type(text));
    }

    /// <summary>A completion replaced the typed word: the macro must type the result instead of the part that was typed.</summary>
    private void RecordCompletion(int prefixLength, string inserted)
    {
        var macro = _recording;
        if (macro == null || _playingMacro) return;
        // the typed part of the word goes away from the recording; the part that was there before is deleted by the macro
        var remaining = prefixLength;
        if (macro.Steps.Count > 0 && macro.Steps[^1] is { Kind: MacroStepKind.Text } last)
        {
            var typed = Math.Min(remaining, last.Text.Length);
            var kept = last.Text[..^typed];
            macro.Steps.RemoveAt(macro.Steps.Count - 1);
            if (kept.Length > 0) macro.Steps.Add(MacroStep.Type(kept));
            remaining -= typed;
        }
        if (remaining > 0) macro.Steps.Add(MacroStep.Command("Backspace", remaining));
        macro.Steps.Add(MacroStep.Type(inserted));
    }

    private void RecordGoToLine(int line, int column)
    {
        if (_recording != null && !_playingMacro) _recording.Steps.Add(MacroStep.GoToLine(line, column));
    }

    // ---------------------------------------------------------------------------------------------------------------- playing

    /// <summary>Plays a macro of <see cref="Macros"/> by name.</summary>
    public MacroPlayResult PlayMacro(string name, int repeat = 1, bool untilFailure = false)
    {
        var macro = Macros.FirstOrDefault(m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException("There is no macro named " + name, nameof(name));
        return PlayMacro(macro, repeat, untilFailure);
    }

    /// <summary>
    /// Plays a macro <paramref name="repeat"/> times, or (<paramref name="untilFailure"/>) again and again until a step fails: a search finds nothing, the
    /// caret cannot move further, a command changes nothing. The whole run is one undo step. Playing is refused while recording.
    /// </summary>
    public MacroPlayResult PlayMacro(EditorMacro macro, int repeat = 1, bool untilFailure = false)
    {
        if (_playingMacro || _recording != null || macro.Steps.Count == 0) return new MacroPlayResult(0, false, null);
        var completed = 0;
        string? failed = null;
        CloseCompletion();
        _playingMacro = true;
        Document.BreakCoalescing();
        Document.BeginUndoGroup();
        try
        {
            var limit = untilFailure ? MaxMacroRuns : Math.Max(0, repeat);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (var run = 0; run < limit; run++)
            {
                if (watch.Elapsed > MacroTimeLimit)
                {
                    failed = "(time limit)";
                    break;
                }
                var runFailed = false;
                foreach (var step in macro.Steps)
                {
                    if (RunStep(step)) continue;
                    failed = step.ToString();
                    runFailed = true;
                    break;
                }
                if (runFailed)
                {
                    // a failed run counts as not completed; a fixed repeat stops at the first failure too
                    break;
                }
                completed++;
            }
        }
        finally
        {
            Document.EndUndoGroup();
            Document.BreakCoalescing();
            _playingMacro = false;
            ScrollToCaret();
        }
        var result = new MacroPlayResult(completed, failed != null, failed);
        MacroPlayed?.Invoke(this, result);
        return result;
    }

    private bool RunStep(MacroStep step)
    {
        switch (step.Kind)
        {
            case MacroStepKind.Text:
                if (!CanEdit) return false;
                foreach (var ch in step.Text) TypeText(ch.ToString());
                return true;
            case MacroStepKind.Command:
                for (var i = 0; i < step.Count; i++)
                {
                    if (!InvokeCommand(step.Text)) return false;
                }
                return true;
            case MacroStepKind.Find:
                SetFindState(step);
                return step.Backward ? FindPrevious() : FindNext();
            case MacroStepKind.Replace:
                SetFindState(step);
                ReplaceText = step.Replacement;
                return step.All ? ReplaceAll() > 0 : ReplaceCurrent();
            case MacroStepKind.GoToLine:
                GoToLine(step.Line, step.Column);
                return true;
        }
        return false;
    }

    private void SetFindState(MacroStep step)
    {
        _findMatchCase = step.MatchCase;
        _findWholeWord = step.WholeWord;
        _findUseRegex = step.UseRegex;
        SyncToggles();
        FindText = step.Text;
    }
}
