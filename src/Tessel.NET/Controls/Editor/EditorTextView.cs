using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Tessel.NET.Controls;

/// <summary>One visual row of the text view: a line, or a part of a wrapped line.</summary>
internal sealed class RowInfo
{
    public int Line;
    public int Sub;
    public int RowIndex;
    public double Y;
    public int DocStart;
    public int DocEnd;
    public string Text = string.Empty;
    public int IndentColumns;
    public bool IsLastOfLine;
    public string LineText = string.Empty;
}

/// <summary>Draws the text of a <see cref="CodeEditor"/> and takes its keyboard and mouse input.</summary>
internal sealed class EditorTextView : FrameworkElement
{
    private readonly CodeEditor _editor;
    private readonly DrawingVisual _caretVisual = new();
    private readonly DispatcherTimer _blink = new() { Interval = TimeSpan.FromMilliseconds(530) };
    private readonly DispatcherTimer _hoverTimer = new() { Interval = TimeSpan.FromMilliseconds(450) };
    private readonly List<RowInfo> _rows = [];
    private readonly List<(int Line, Rect Rect)> _chips = [];
    private bool _caretOn = true;
    private Point _hoverPoint;
    private bool _hoverShown;

    public EditorTextView(CodeEditor editor)
    {
        _editor = editor;
        Focusable = true;
        KeyboardNavigation.SetIsTabStop(this, true);
        ClipToBounds = true;
        Cursor = Cursors.IBeam;
        FocusVisualStyle = null;
        SnapsToDevicePixels = true;
        AddVisualChild(_caretVisual);
        InputMethod.SetIsInputMethodEnabled(this, true);
        _blink.Tick += (_, _) =>
        {
            _caretOn = !_caretOn;
            UpdateCaretVisual();
        };
        _hoverTimer.Tick += (_, _) =>
        {
            _hoverTimer.Stop();
            ShowHover();
        };
        Loaded += (_, _) => _blink.Start();
        Unloaded += (_, _) =>
        {
            _blink.Stop();
            _hoverTimer.Stop();
        };
    }

    protected override int VisualChildrenCount => 1;

    protected override Visual GetVisualChild(int index) => _caretVisual;

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 100 : availableSize.Width, double.IsInfinity(availableSize.Height) ? 100 : availableSize.Height);

    public void RestartCaretBlink()
    {
        _caretOn = true;
        _blink.Stop();
        if (IsLoaded) _blink.Start();
        UpdateCaretVisual();
    }

    // ---------------------------------------------------------------------------------------------------------------- rows

    private void BuildRows()
    {
        _rows.Clear();
        var ed = _editor;
        var layout = ed.Layout;
        var document = ed.Document;
        var lineHeight = ed.LineHeight;
        if (layout.TotalRows == 0 || lineHeight <= 0) return;
        var firstRow = (int)Math.Floor(ed.VerticalOffset / lineHeight);
        var lastRow = (int)Math.Ceiling((ed.VerticalOffset + ActualHeight) / lineHeight);
        var line = layout.LineAtRow(firstRow, out _);
        while (line <= document.LineCount)
        {
            var rows = layout.RowsOf(line);
            if (rows == 0)
            {
                line++;
                continue;
            }
            var first = layout.FirstRow(line);
            if (first > lastRow) break;
            var text = document.GetLineText(line);
            var starts = layout.RowStarts(line, text, out var indent);
            var lineStart = document.GetLineStart(line);
            for (var sub = 0; sub < rows && sub < starts.Length; sub++)
            {
                var rowIndex = first + sub;
                if (rowIndex < firstRow) continue;
                if (rowIndex > lastRow) break;
                var from = starts[sub];
                var to = sub + 1 < starts.Length ? starts[sub + 1] : text.Length;
                _rows.Add(new RowInfo
                {
                    Line = line,
                    Sub = sub,
                    RowIndex = rowIndex,
                    Y = rowIndex * lineHeight - ed.VerticalOffset,
                    DocStart = lineStart + from,
                    DocEnd = lineStart + to,
                    Text = text.Substring(from, to - from),
                    IndentColumns = sub > 0 ? indent : 0,
                    IsLastOfLine = sub + 1 >= starts.Length,
                    LineText = text,
                });
            }
            line++;
        }
    }

    private double ColumnX(RowInfo row, int indexInRow)
    {
        var column = EditorText.VisualColumn(row.Text, indexInRow, _editor.TabSize) + row.IndentColumns;
        return CodeEditor.TextPadding + column * _editor.CharWidth - _editor.HorizontalOffset;
    }

    /// <summary>The x range of an offset range inside a row; null when the row does not overlap it.</summary>
    private (double X1, double X2)? RangeX(RowInfo row, int start, int end, bool extendPastLineEnd)
    {
        var from = Math.Max(start, row.DocStart);
        var to = Math.Min(end, row.DocEnd);
        var overlaps = from < to || (extendPastLineEnd && row.IsLastOfLine && end > row.DocEnd && start <= row.DocEnd) || (start == end && start >= row.DocStart && start <= row.DocEnd);
        if (!overlaps) return null;
        from = Math.Clamp(from, row.DocStart, row.DocEnd);
        to = Math.Clamp(to, row.DocStart, row.DocEnd);
        var x1 = ColumnX(row, from - row.DocStart);
        var x2 = ColumnX(row, to - row.DocStart);
        if (extendPastLineEnd && row.IsLastOfLine && end > row.DocEnd) x2 += Math.Max(4, _editor.CharWidth * 0.6);
        return (x1, x2);
    }

    private static Pen MakePen(Brush? brush, double thickness)
    {
        var pen = new Pen(brush ?? Brushes.Gray, thickness);
        if (pen.CanFreeze) pen.Freeze();
        return pen;
    }

    // ---------------------------------------------------------------------------------------------------------------- render

    protected override void OnRender(DrawingContext dc)
    {
        var ed = _editor;
        var width = ActualWidth;
        var height = ActualHeight;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, width, height));
        _chips.Clear();
        if (width <= 0 || height <= 0) return;
        BuildRows();

        var charWidth = ed.CharWidth;
        var lineHeight = ed.LineHeight;
        var focused = ed.IsEditorFocused;
        var caretLine = ed.CaretLine;
        var executionLine = ed.ExecutionLine;

        // current line and execution line
        foreach (var row in _rows)
        {
            if (executionLine == row.Line && ed.ExecutionLineBrush != null) dc.DrawRectangle(ed.ExecutionLineBrush, null, new Rect(0, row.Y, width, lineHeight));
            else if (ed.HighlightCurrentLine && row.Line == caretLine && ed.SelectionLength == 0 && ed.CurrentLineBrush != null && focused) dc.DrawRectangle(ed.CurrentLineBrush, null, new Rect(0, row.Y, width, lineHeight));
        }

        DrawRulers(dc, width, height);
        if (ed.ShowIndentGuides) DrawIndentGuides(dc);
        DrawFindMatches(dc);
        DrawSelection(dc, focused);
        DrawBracketPair(dc);
        DrawText(dc, width);
        if (ed.ShowWhitespace) DrawWhitespace(dc, width);
        DrawFoldChips(dc);
        DrawDiagnostics(dc);
        UpdateCaretVisual();
    }

    private void DrawRulers(DrawingContext dc, double width, double height)
    {
        var ed = _editor;
        if (string.IsNullOrWhiteSpace(ed.Rulers) || ed.RulerBrush == null) return;
        var pen = MakePen(ed.RulerBrush, 1);
        foreach (var part in ed.Rulers.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (!int.TryParse(part, out var column) || column <= 0) continue;
            var x = Math.Floor(CodeEditor.TextPadding + column * ed.CharWidth - ed.HorizontalOffset) + 0.5;
            if (x < 0 || x > width) continue;
            dc.DrawLine(pen, new Point(x, 0), new Point(x, height));
        }
    }

    private void DrawIndentGuides(DrawingContext dc)
    {
        var ed = _editor;
        if (ed.IndentGuideBrush == null) return;
        var pen = MakePen(ed.IndentGuideBrush, 1);
        var tab = ed.TabSize;
        foreach (var row in _rows)
        {
            var indent = ed.GuideIndent(row.Line);
            for (var column = 0; column < indent; column += tab)
            {
                var x = Math.Floor(CodeEditor.TextPadding + (column + row.IndentColumns) * ed.CharWidth - ed.HorizontalOffset) + 0.5;
                dc.DrawLine(pen, new Point(x, row.Y), new Point(x, row.Y + ed.LineHeight));
            }
        }
    }

    private void DrawFindMatches(DrawingContext dc)
    {
        var ed = _editor;
        if (!ed.IsFindOpen || ed.Matches.Count == 0 || _rows.Count == 0) return;
        var matches = ed.Matches;
        var low = _rows[0].DocStart;
        var high = _rows[^1].DocEnd;
        var lo = 0;
        var hi = matches.Count - 1;
        while (lo < hi)
        {
            var mid = (lo + hi) >> 1;
            if (matches[mid].Start + matches[mid].Length <= low) lo = mid + 1;
            else hi = mid;
        }
        for (var i = lo; i < matches.Count && matches[i].Start <= high; i++)
        {
            var (start, length) = matches[i];
            var brush = i == ed.CurrentMatchIndex ? ed.CurrentFindMatchBrush : ed.FindMatchBrush;
            if (brush == null) continue;
            foreach (var row in _rows)
            {
                if (RangeX(row, start, start + length, false) is not { } range || range.X2 <= range.X1) continue;
                dc.DrawRoundedRectangle(brush, null, new Rect(range.X1, row.Y + 1, range.X2 - range.X1, ed.LineHeight - 2), 2, 2);
            }
        }
    }

    private void DrawSelection(DrawingContext dc, bool focused)
    {
        var ed = _editor;
        if (ed.SelectionLength == 0) return;
        var brush = focused ? ed.SelectionBrush : ed.InactiveSelectionBrush ?? ed.SelectionBrush;
        if (brush == null) return;
        var start = ed.SelectionStart;
        var end = start + ed.SelectionLength;
        foreach (var row in _rows)
        {
            if (row.DocEnd < start || row.DocStart > end) continue;
            if (RangeX(row, start, end, true) is not { } range) continue;
            var x2 = range.X2;
            if (x2 <= range.X1 && !(row.IsLastOfLine && end > row.DocEnd)) continue;
            if (x2 <= range.X1) x2 = range.X1 + Math.Max(4, ed.CharWidth * 0.6);
            dc.DrawRectangle(brush, null, new Rect(range.X1, row.Y, x2 - range.X1, ed.LineHeight));
        }
    }

    private void DrawBracketPair(DrawingContext dc)
    {
        var ed = _editor;
        if (ed.BracketPair is not { } pair || ed.MatchingBracketBrush == null) return;
        var pen = MakePen(ed.CurrentLineNumberBrush ?? Brushes.Gray, 1);
        foreach (var offset in new[] { pair.Open, pair.Close })
        {
            foreach (var row in _rows)
            {
                if (offset < row.DocStart || offset >= row.DocEnd) continue;
                var x1 = ColumnX(row, offset - row.DocStart);
                dc.DrawRectangle(ed.MatchingBracketBrush, pen, new Rect(x1 + 0.5, row.Y + 1.5, ed.CharWidth - 1, ed.LineHeight - 3));
            }
        }
    }

    private void DrawText(DrawingContext dc, double width)
    {
        var ed = _editor;
        var colors = ed.ActualColors;
        var tokens = ed.Tokens;
        var charWidth = ed.CharWidth;
        var dpi = ed.PixelsPerDip;
        var fontSize = ed.FontSize;
        foreach (var row in _rows)
        {
            if (row.Text.Length == 0) continue;
            var expanded = EditorText.Expand(row.Text, ed.TabSize, out var map);
            var startColumn = 0;
            var length = expanded.Length;
            if (!ed.WordWrap)
            {
                startColumn = Math.Max(0, (int)Math.Floor((ed.HorizontalOffset - CodeEditor.TextPadding) / charWidth) - 2);
                var endColumn = (int)Math.Ceiling((ed.HorizontalOffset + width - CodeEditor.TextPadding) / charWidth) + 2;
                if (startColumn >= expanded.Length) continue;
                length = Math.Min(expanded.Length, endColumn) - startColumn;
                if (length <= 0) continue;
            }
            var slice = startColumn == 0 && length == expanded.Length ? expanded : expanded.Substring(startColumn, length);
            var formatted = new FormattedText(slice, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, ed.Typeface, fontSize, ed.TextBrush, dpi);

            var index = ed.FirstTokenIndex(row.DocStart);
            for (; index < tokens.Count; index++)
            {
                var token = tokens[index];
                if (token.Start >= row.DocEnd) break;
                var brush = colors.For(token.Kind);
                if (brush == null) continue;
                var from = Math.Max(token.Start, row.DocStart) - row.DocStart;
                var to = Math.Min(token.Start + token.Length, row.DocEnd) - row.DocStart;
                var expandedFrom = map != null ? map[from] : from;
                var expandedTo = map != null ? map[to] : to;
                var s = Math.Max(expandedFrom, startColumn) - startColumn;
                var e = Math.Min(expandedTo, startColumn + length) - startColumn;
                if (e > s) formatted.SetForegroundBrush(brush, s, e - s);
            }

            var x = CodeEditor.TextPadding + (row.IndentColumns + startColumn) * charWidth - ed.HorizontalOffset;
            dc.DrawText(formatted, new Point(x, row.Y + (ed.LineHeight - formatted.Height) / 2));
        }
    }

    private void DrawWhitespace(DrawingContext dc, double width)
    {
        var ed = _editor;
        var brush = ed.WhitespaceBrush;
        if (brush == null) return;
        var pen = MakePen(brush, 1);
        var charWidth = ed.CharWidth;
        foreach (var row in _rows)
        {
            var column = 0;
            for (var i = 0; i < row.Text.Length; i++)
            {
                var ch = row.Text[i];
                var tabWidth = ch == '\t' ? ed.TabSize - column % ed.TabSize : 1;
                var x = CodeEditor.TextPadding + (column + row.IndentColumns) * charWidth - ed.HorizontalOffset;
                if (x > width) break;
                var y = row.Y + ed.LineHeight / 2;
                if (ch == ' ' && x + charWidth >= 0) dc.DrawEllipse(brush, null, new Point(x + charWidth / 2, y), 1.1, 1.1);
                else if (ch == '\t' && x + tabWidth * charWidth >= 0)
                {
                    var x1 = x + 2;
                    var x2 = x + tabWidth * charWidth - 2;
                    dc.DrawLine(pen, new Point(x1, y), new Point(x2, y));
                    dc.DrawLine(pen, new Point(x2 - 3, y - 3), new Point(x2, y));
                    dc.DrawLine(pen, new Point(x2 - 3, y + 3), new Point(x2, y));
                }
                column += tabWidth;
            }
        }
    }

    private void DrawFoldChips(DrawingContext dc)
    {
        var ed = _editor;
        var brush = ed.LineNumberBrush ?? Brushes.Gray;
        foreach (var row in _rows)
        {
            if (!row.IsLastOfLine) continue;
            var region = ed.RegionStartingAt(row.Line);
            if (region is not { IsFolded: true }) continue;
            var x = ColumnX(row, row.Text.Length) + ed.CharWidth;
            var rect = new Rect(x, row.Y + 3, ed.CharWidth * 3 + 4, ed.LineHeight - 6);
            var pen = MakePen(brush, 1);
            dc.DrawRoundedRectangle(ed.CurrentLineBrush ?? ed.InactiveSelectionBrush, pen, rect, 3, 3);
            var label = new FormattedText("...", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, ed.Typeface, ed.FontSize, brush, ed.PixelsPerDip);
            dc.DrawText(label, new Point(rect.X + (rect.Width - label.WidthIncludingTrailingWhitespace) / 2, rect.Y + (rect.Height - label.Height) / 2));
            _chips.Add((row.Line, rect));
        }
    }

    private void DrawDiagnostics(DrawingContext dc)
    {
        var ed = _editor;
        if (ed.Diagnostics.Count == 0 || _rows.Count == 0) return;
        var low = _rows[0].DocStart;
        var high = _rows[^1].DocEnd;
        foreach (var diagnostic in ed.Diagnostics)
        {
            var start = diagnostic.Offset;
            var end = diagnostic.Offset + Math.Max(1, diagnostic.Length);
            if (end < low || start > high) continue;
            var brush = ed.BrushFor(diagnostic.Severity);
            if (brush == null) continue;
            var pen = MakePen(brush, 1);
            foreach (var row in _rows)
            {
                if (row.Text.Length == 0 && !(start >= row.DocStart && start <= row.DocEnd)) continue;
                if (RangeX(row, start, Math.Min(end, row.DocEnd), false) is not { } range) continue;
                var x1 = range.X1;
                var x2 = Math.Max(range.X2, x1 + ed.CharWidth);
                var y = row.Y + ed.LineHeight - 3;
                if (diagnostic.Severity == DiagnosticSeverity.Hint)
                {
                    var dotted = new Pen(brush, 1) { DashStyle = DashStyles.Dot };
                    dc.DrawLine(dotted, new Point(x1, y + 0.5), new Point(x2, y + 0.5));
                    continue;
                }
                var geometry = new StreamGeometry();
                using (var context = geometry.Open())
                {
                    context.BeginFigure(new Point(x1, y + 1), false, false);
                    var up = false;
                    for (var x = x1 + 2; x <= x2 + 2; x += 2)
                    {
                        context.LineTo(new Point(Math.Min(x, x2), y + (up ? 1 : 3) - 1), true, false);
                        up = !up;
                    }
                }
                geometry.Freeze();
                dc.DrawGeometry(null, pen, geometry);
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------------- caret

    private void UpdateCaretVisual()
    {
        var ed = _editor;
        using var dc = _caretVisual.RenderOpen();
        if (!_caretOn || !IsKeyboardFocused || ed.ViewportHeight <= 0) return;
        var (x, y) = ed.ContentPoint(ed.CaretOffset);
        var viewX = x - ed.HorizontalOffset;
        var viewY = y - ed.VerticalOffset;
        if (viewX < -1 || viewX > ActualWidth || viewY + ed.LineHeight < 0 || viewY > ActualHeight) return;
        var brush = ed.CaretBrush ?? ed.TextBrush;
        if (ed.IsOverwriteMode) dc.DrawRectangle(brush, null, new Rect(viewX, viewY + 1, ed.CharWidth, ed.LineHeight - 2));
        else dc.DrawRectangle(brush, null, new Rect(Math.Floor(viewX), viewY + 1, 2, ed.LineHeight - 2));
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        RestartCaretBlink();
        _editor.InvalidateAll();
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        UpdateCaretVisual();
        _editor.InvalidateAll();
    }

    // ---------------------------------------------------------------------------------------------------------------- input

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        _editor.HideHover();
        if (_editor.ProcessKeyDown(e)) e.Handled = true;
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
    }

    protected override void OnTextInput(TextCompositionEventArgs e)
    {
        base.OnTextInput(e);
        if (string.IsNullOrEmpty(e.Text)) return;
        _editor.ProcessTextInput(e.Text);
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        _editor.HideHover();
        var point = e.GetPosition(this);
        foreach (var (line, rect) in _chips)
        {
            if (!rect.Contains(point)) continue;
            _editor.Unfold(line);
            e.Handled = true;
            return;
        }
        CaptureMouse();
        _editor.BeginMouseSelect(point, e.ClickCount, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var point = e.GetPosition(this);
        if (IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed)
        {
            _editor.ContinueMouseSelect(point);
            return;
        }
        var overChip = _chips.Any(c => c.Rect.Contains(point));
        Cursor = overChip ? Cursors.Hand : Cursors.IBeam;
        if ((point - _hoverPoint).Length > 2)
        {
            if (_hoverShown) _editor.HideHover();
            _hoverShown = false;
            _hoverPoint = point;
            _hoverTimer.Stop();
            _hoverTimer.Start();
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
            _editor.EndMouseSelect();
        }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _editor.EndMouseSelect();
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonDown(e);
        Focus();
        var offset = _editor.OffsetAtViewPoint(e.GetPosition(this));
        if (offset < _editor.SelectionStart || offset > _editor.SelectionStart + _editor.SelectionLength) _editor.SetSelection(offset, offset);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _hoverTimer.Stop();
        _hoverShown = false;
        _editor.HideHover();
    }

    private void ShowHover()
    {
        var ed = _editor;
        foreach (var (chipLine, chipRect) in _chips)
        {
            if (!chipRect.Contains(_hoverPoint)) continue;
            if (ed.RegionStartingAt(chipLine) is { IsFolded: true } region && ed.ShowFoldPreview(this, chipRect, region)) _hoverShown = true;
            return;
        }
        var offset = ed.OffsetAtViewPoint(_hoverPoint);
        var line = ed.Document.GetLineOfOffset(offset);
        var found = ed.GetDiagnosticsAt(offset).ToList();
        if (found.Count == 0) return;
        var (x, y) = ed.ContentPoint(offset);
        var rect = new Rect(x - ed.HorizontalOffset, y - ed.VerticalOffset, ed.CharWidth, ed.LineHeight);
        // only when the pointer is on the text, not far right of the line end
        var lineEndX = ed.ContentPoint(ed.Document.GetLineEnd(line)).X - ed.HorizontalOffset;
        if (_hoverPoint.X > lineEndX + ed.CharWidth * 2 && offset >= ed.Document.GetLineEnd(line)) return;
        var text = string.Join("\n", found.Select(d => (d.Source != null ? d.Source + ": " : string.Empty) + d.Message + (d.Code != null ? " (" + d.Code + ")" : string.Empty)));
        ed.ShowHover(this, rect, text, ed.BrushFor(found[0].Severity));
        _hoverShown = true;
    }
}
