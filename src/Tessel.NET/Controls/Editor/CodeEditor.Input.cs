using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Tessel.NET.Controls;

public partial class CodeEditor
{
    private enum SelectMode
    {
        None,
        Character,
        Word,
        Line,
    }

    private bool _chord;
    private SelectMode _selectMode;
    private int _selectAnchorStart;
    private int _selectAnchorEnd;
    private Point _lastMousePoint;
    private readonly DispatcherTimer _autoScrollTimer = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private double _initialFontSize = double.NaN;

    private void InitializeInput()
    {
        _autoScrollTimer.Tick += (_, _) => ContinueMouseSelect(_lastMousePoint, true);
    }

    // ---------------------------------------------------------------------------------------------------------------- keyboard

    internal bool ProcessKeyDown(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers;
        var ctrl = modifiers.HasFlag(ModifierKeys.Control);
        var shift = modifiers.HasFlag(ModifierKeys.Shift);
        var alt = modifiers.HasFlag(ModifierKeys.Alt);
        if (ctrl && alt) return false; // AltGr: the character arrives as text input
        if (e.Key == Key.ImeProcessed) return false;

        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.System) return false;
        if (IsCompletionOpen && HandleCompletionKey(key, modifiers)) return true;

        if (_chord)
        {
            _chord = false;
            return HandleChord(key);
        }

        if (double.IsNaN(_initialFontSize)) _initialFontSize = FontSize;

        var select = shift ? "Select" : string.Empty;
        switch (key)
        {
            case Key.Left when !alt:
                return Cmd(select + (ctrl ? "WordLeft" : "CharLeft"));
            case Key.Right when !alt:
                return Cmd(select + (ctrl ? "WordRight" : "CharRight"));
            case Key.Up:
                if (alt && !ctrl) return Cmd(shift ? "DuplicateLinesUp" : "MoveLinesUp");
                if (ctrl && !shift) return Cmd("ScrollUp");
                return Cmd(select + "LineUp");
            case Key.Down:
                if (alt && !ctrl) return Cmd(shift ? "DuplicateLinesDown" : "MoveLinesDown");
                if (ctrl && !shift) return Cmd("ScrollDown");
                return Cmd(select + "LineDown");
            case Key.PageUp when !alt:
                return Cmd(select + "PageUp");
            case Key.PageDown when !alt:
                return Cmd(select + "PageDown");
            case Key.Home when !alt:
                return Cmd(select + (ctrl ? "DocumentStart" : "LineStart"));
            case Key.End when !alt:
                return Cmd(select + (ctrl ? "DocumentEnd" : "LineEnd"));
            case Key.Enter when !alt:
                return Cmd(ctrl ? (shift ? "InsertLineAbove" : "InsertLineBelow") : "NewLine");
            case Key.Tab when !ctrl && !alt:
                return Cmd(shift ? "Outdent" : "Indent");
            case Key.Back when !alt:
                return Cmd(ctrl ? "DeleteWordLeft" : "Backspace");
            case Key.Delete when !alt:
                return Cmd(shift && !ctrl ? "Cut" : ctrl ? "DeleteWordRight" : "Delete");
            case Key.Insert when !alt:
                return Cmd(ctrl ? "Copy" : shift ? "Paste" : "ToggleOverwrite");
            case Key.Escape:
                if (IsFindOpen || IsGoToOpen)
                {
                    HideFind();
                    HideGoTo();
                    return true;
                }
                if (_anchor != _caret) Cmd("ClearSelection");
                return true;
            case Key.F3:
                return Cmd(shift ? "FindPrevious" : "FindNext");
            case Key.F2:
                return Cmd(ctrl ? "ToggleBookmark" : shift ? "PreviousBookmark" : "NextBookmark");
            case Key.F9:
                return Cmd("ToggleBreakpoint");
            case Key.Space when ctrl && !shift:
                TriggerCompletion();
                return true;
        }

        if (alt && shift && key == Key.A) return Cmd("ToggleBlockComment");

        if (!ctrl || alt) return false;

        switch (key)
        {
            case Key.A:
                return Cmd("SelectAll");
            case Key.C:
                return Cmd("Copy");
            case Key.X:
                return Cmd("Cut");
            case Key.V:
                return Cmd("Paste");
            case Key.Z:
                return Cmd(shift ? "Redo" : "Undo");
            case Key.Y:
                return Cmd("Redo");
            case Key.F:
                ShowFind(false);
                return true;
            case Key.H:
                ShowFind(true);
                return true;
            case Key.G:
                ShowGoTo();
                return true;
            case Key.L:
                return Cmd("SelectLine");
            case Key.J:
                return Cmd("JoinLines");
            case Key.R when shift:
                ToggleMacroRecording();
                return true;
            case Key.P when shift:
                if (LastMacro != null) PlayMacro(LastMacro);
                return true;
            case Key.K when shift:
                return Cmd("DeleteLines");
            case Key.K:
                _chord = true;
                return true;
            case Key.OemQuestion or Key.Divide or Key.D7 when key != Key.D7 || shift:
                return Cmd(shift && key == Key.OemQuestion ? "ToggleBlockComment" : "ToggleLineComment");
            case Key.OemPipe or Key.OemBackslash when shift:
                return Cmd("GoToMatchingBracket");
            case Key.OemOpenBrackets when shift:
                return Cmd("FoldRegion");
            case Key.OemCloseBrackets when shift:
                return Cmd("UnfoldRegion");
            case Key.OemCloseBrackets:
                return Cmd("IndentLines");
            case Key.OemOpenBrackets:
                return Cmd("Outdent");
            case Key.OemPlus or Key.Add:
                SetFontSize(FontSize + 1);
                return true;
            case Key.OemMinus or Key.Subtract:
                SetFontSize(FontSize - 1);
                return true;
            case Key.D0 or Key.NumPad0:
                SetFontSize(_initialFontSize);
                return true;
        }
        return false;
    }

    private bool HandleChord(Key key)
    {
        switch (key)
        {
            case Key.D0 or Key.NumPad0:
                return Cmd("FoldAll");
            case Key.J:
                return Cmd("UnfoldAll");
            case Key.L:
                return Cmd("ToggleFold");
            case Key.C or Key.U:
                return Cmd("ToggleLineComment");
            case Key.B:
                return Cmd("ToggleBlockComment");
            case Key.K:
                return Cmd("ToggleBookmark");
            case >= Key.D1 and <= Key.D7:
                FoldLevel(key - Key.D1 + 1);
                return true;
            case >= Key.NumPad1 and <= Key.NumPad7:
                FoldLevel(key - Key.NumPad1 + 1);
                return true;
        }
        return false;
    }

    private void SetFontSize(double size) => FontSize = Math.Clamp(size, 6, 72);

    /// <summary>Folds the regions of one nesting level (1 is the outermost).</summary>
    public void FoldLevel(int level)
    {
        foreach (var region in _foldings.Where(r => r.Level == level - 1))
        {
            region.IsFolded = true;
            _folded.Set(region.StartLine, true);
        }
        AfterFoldChange();
    }

    private void FoldAtCaret(bool fold)
    {
        var line = CaretLine;
        var candidates = _foldings.Where(r => r.StartLine <= line && line <= r.EndLine).OrderByDescending(r => r.StartLine).ToList();
        if (fold)
        {
            var target = candidates.FirstOrDefault(r => !r.IsFolded);
            if (target != null) Fold(target.StartLine);
        }
        else
        {
            var target = _foldings.FirstOrDefault(r => r.IsFolded && r.StartLine == line) ?? candidates.FirstOrDefault(r => r.IsFolded);
            if (target != null) Unfold(target.StartLine);
        }
    }

    private void MoveCaret(int position, bool extend)
    {
        position = Math.Clamp(position, 0, Document.Length);
        SetSelection(extend ? _anchor : position, position);
    }

    private int StepLeft(int position)
    {
        if (position <= 0) return 0;
        position--;
        if (position > 0 && char.IsLowSurrogate(Document[position]) && char.IsHighSurrogate(Document[position - 1])) position--;
        return position;
    }

    private int StepRight(int position)
    {
        if (position >= Document.Length) return Document.Length;
        if (char.IsHighSurrogate(Document[position]) && position + 1 < Document.Length && char.IsLowSurrogate(Document[position + 1])) return position + 2;
        return position + 1;
    }

    private int HomeOffset(int offset)
    {
        var line = Document.GetLineOfOffset(offset);
        var start = Document.GetLineStart(line);
        var firstNonBlank = start + EditorText.LeadingWhitespace(Document.GetLineText(line));
        return offset == firstNonBlank ? start : firstNonBlank;
    }

    private void MoveVertical(int rows, bool extend)
    {
        var (row, _, column) = RowOf(_caret);
        if (_desiredColumn < 0) _desiredColumn = column;
        var target = row + rows;
        int offset;
        if (target < 0) offset = 0;
        else if (target >= _layout.TotalRows) offset = Document.Length;
        else
        {
            var line = _layout.LineAtRow(target, out var sub);
            offset = OffsetFromRowColumn(line, sub, _desiredColumn);
        }
        SetSelection(extend ? _anchor : offset, offset, false);
    }

    private void MovePage(int direction, bool extend)
    {
        var rows = Math.Max(1, (int)(_viewportHeight / LineHeight) - 1);
        var before = _verticalOffset;
        MoveVertical(direction * rows, extend);
        ScrollTo(Math.Max(0, before + direction * rows * LineHeight), _horizontalOffset);
        ScrollToCaret();
    }

    // ---------------------------------------------------------------------------------------------------------------- mouse

    private Point ToContent(Point viewPoint) => new(viewPoint.X + _horizontalOffset, viewPoint.Y + _verticalOffset);

    internal int OffsetAtViewPoint(Point viewPoint)
    {
        var p = ToContent(viewPoint);
        return OffsetFromContentPoint(p.X, p.Y);
    }

    internal void BeginMouseSelect(Point viewPoint, int clickCount, bool shift)
    {
        _lastMousePoint = viewPoint;
        var offset = OffsetAtViewPoint(viewPoint);
        CloseCompletion();
        if (clickCount >= 3)
        {
            _selectMode = SelectMode.Line;
            var line = Document.GetLineOfOffset(offset);
            _selectAnchorStart = Document.GetLineStart(line);
            _selectAnchorEnd = line < Document.LineCount ? Document.GetLineStart(line + 1) : Document.Length;
            SetSelection(_selectAnchorStart, _selectAnchorEnd);
        }
        else if (clickCount == 2)
        {
            _selectMode = SelectMode.Word;
            (_selectAnchorStart, _selectAnchorEnd) = WordRangeAt(offset);
            SetSelection(_selectAnchorStart, _selectAnchorEnd);
        }
        else
        {
            _selectMode = SelectMode.Character;
            if (shift) SetSelection(_anchor, offset);
            else SetSelection(offset, offset);
            _selectAnchorStart = _selectAnchorEnd = _anchor;
        }
        _autoScrollTimer.Start();
    }

    internal void ContinueMouseSelect(Point viewPoint, bool fromTimer = false)
    {
        if (_selectMode == SelectMode.None) return;
        _lastMousePoint = viewPoint;
        if (_view != null)
        {
            var dy = 0.0;
            if (viewPoint.Y < 0) dy = Math.Max(-3, viewPoint.Y / 8) * LineHeight / 2;
            else if (viewPoint.Y > _viewportHeight) dy = Math.Min(3, (viewPoint.Y - _viewportHeight) / 8) * LineHeight / 2;
            var dx = 0.0;
            if (!WordWrap)
            {
                if (viewPoint.X < 0) dx = Math.Max(-40, viewPoint.X / 2);
                else if (viewPoint.X > _viewportWidth) dx = Math.Min(40, (viewPoint.X - _viewportWidth) / 2);
            }
            if (dy != 0 || dx != 0) ScrollTo(_verticalOffset + dy, _horizontalOffset + dx);
            else if (fromTimer) return;
        }

        var offset = OffsetAtViewPoint(viewPoint);
        switch (_selectMode)
        {
            case SelectMode.Character:
                SetSelection(_anchor, offset, true, false);
                break;
            case SelectMode.Word:
            {
                var (start, end) = WordRangeAt(offset);
                if (offset >= _selectAnchorStart) SetSelection(_selectAnchorStart, Math.Max(end, _selectAnchorEnd), true, false);
                else SetSelection(_selectAnchorEnd, Math.Min(start, _selectAnchorStart), true, false);
                break;
            }
            case SelectMode.Line:
            {
                var line = Document.GetLineOfOffset(offset);
                var lineStart = Document.GetLineStart(line);
                var lineEnd = line < Document.LineCount ? Document.GetLineStart(line + 1) : Document.Length;
                if (lineStart >= _selectAnchorStart) SetSelection(_selectAnchorStart, lineEnd, true, false);
                else SetSelection(_selectAnchorEnd, lineStart, true, false);
                break;
            }
        }
    }

    internal void EndMouseSelect()
    {
        _selectMode = SelectMode.None;
        _autoScrollTimer.Stop();
    }

    /// <summary>Selects whole lines from one to another (a drag over the line numbers).</summary>
    internal void SelectLines(int anchorLine, int caretLine)
    {
        var count = Document.LineCount;
        anchorLine = Math.Clamp(anchorLine, 1, count);
        caretLine = Math.Clamp(caretLine, 1, count);
        int StartOf(int l) => Document.GetLineStart(l);
        int EndOf(int l) => l < count ? Document.GetLineStart(l + 1) : Document.Length;
        if (caretLine >= anchorLine) SetSelection(StartOf(anchorLine), EndOf(caretLine));
        else SetSelection(EndOf(anchorLine), StartOf(caretLine));
    }

    internal void ProcessMouseWheel(int delta, ModifierKeys modifiers)
    {
        if (modifiers.HasFlag(ModifierKeys.Control))
        {
            if (double.IsNaN(_initialFontSize)) _initialFontSize = FontSize;
            SetFontSize(FontSize + (delta > 0 ? 1 : -1));
            return;
        }
        var notches = delta / 120.0;
        if (modifiers.HasFlag(ModifierKeys.Shift) && !WordWrap)
        {
            ScrollTo(_verticalOffset, _horizontalOffset - notches * CharWidth * 6);
            return;
        }
        ScrollByRows(-notches * Math.Max(1, SystemParameters.WheelScrollLines));
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (e.Handled) return;
        ProcessMouseWheel(e.Delta, Keyboard.Modifiers);
        e.Handled = true;
    }

    // ---------------------------------------------------------------------------------------------------------------- context menu

    private MenuItem? _menuCut;
    private MenuItem? _menuCopy;
    private MenuItem? _menuPaste;
    private MenuItem? _menuUndo;
    private MenuItem? _menuRedo;

    private void InitializeMenu()
    {
        InitializeInput();
        var menu = new ContextMenu();
        MenuItem Item(string header, string gesture, Action action, out MenuItem item)
        {
            item = new MenuItem { Header = header, InputGestureText = gesture };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
            return item;
        }
        void Add(string header, string gesture, Action action) => Item(header, gesture, action, out _);

        Item("Undo", "Ctrl+Z", () => ExecuteCommand("Undo"), out _menuUndo);
        Item("Redo", "Ctrl+Y", () => ExecuteCommand("Redo"), out _menuRedo);
        menu.Items.Add(new Separator());
        Item("Cut", "Ctrl+X", () => ExecuteCommand("Cut"), out _menuCut);
        Item("Copy", "Ctrl+C", () => ExecuteCommand("Copy"), out _menuCopy);
        Item("Paste", "Ctrl+V", () => ExecuteCommand("Paste"), out _menuPaste);
        Add("Select all", "Ctrl+A", () => ExecuteCommand("SelectAll"));
        menu.Items.Add(new Separator());
        Add("Find...", "Ctrl+F", () => ShowFind(false));
        Add("Replace...", "Ctrl+H", () => ShowFind(true));
        Add("Go to line...", "Ctrl+G", ShowGoTo);
        menu.Items.Add(new Separator());
        Add("Toggle line comment", "Ctrl+/", () => ExecuteCommand("ToggleLineComment"));
        Add("Fold all", "Ctrl+K Ctrl+0", () => ExecuteCommand("FoldAll"));
        Add("Unfold all", "Ctrl+K Ctrl+J", () => ExecuteCommand("UnfoldAll"));
        menu.Opened += (_, _) =>
        {
            _menuUndo!.IsEnabled = CanUndo && CanEdit;
            _menuRedo!.IsEnabled = CanRedo && CanEdit;
            _menuCut!.IsEnabled = CanEdit;
            _menuCopy!.IsEnabled = true;
            _menuPaste!.IsEnabled = CanEdit;
        };
        ContextMenu = menu;
    }
}
