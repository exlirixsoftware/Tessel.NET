using System;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Tessel.NET.Controls;

/// <summary>
/// A narrow strip right of the minimap that maps the whole text onto its height: a mark for every problem (colored by severity), breakpoint,
/// bookmark, changed line and find match, and the line of the caret. Click a mark to select the problem, click anywhere else to go to that line.
/// </summary>
internal sealed class EditorErrorStrip : FrameworkElement
{
    public const double StripWidth = 12;
    private const int MaxMarks = 6000;
    private const double HitTolerance = 4;

    private readonly CodeEditor _editor;
    private readonly DispatcherTimer _hoverTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private Point _hoverPoint;

    public EditorErrorStrip(CodeEditor editor)
    {
        _editor = editor;
        SnapsToDevicePixels = true;
        ClipToBounds = true;
        Cursor = Cursors.Hand;
        _hoverTimer.Tick += (_, _) =>
        {
            _hoverTimer.Stop();
            ShowTip();
        };
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(_editor.ShowErrorStrip ? StripWidth : 0, double.IsInfinity(availableSize.Height) ? 100 : availableSize.Height);

    private double MarkY(int line, double height, int rows)
    {
        var visible = _editor.Layout.VisibleLineAtOrBefore(line);
        return _editor.Layout.FirstRow(visible) / (double)rows * height;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var ed = _editor;
        var width = ActualWidth;
        var height = ActualHeight;
        if (!ed.ShowErrorStrip || width <= 0 || height <= 0) return;
        dc.DrawRectangle(ed.GutterBackground ?? Brushes.Transparent, null, new Rect(0, 0, width, height));
        var edge = new Pen(ed.BorderBrush, 1);
        edge.Freeze();
        dc.DrawLine(edge, new Point(0.5, 0), new Point(0.5, height));

        var rows = ed.Layout.TotalRows;
        if (rows == 0) return;
        var document = ed.Document;

        void Mark(int line, Brush? brush, double x, double markWidth)
        {
            if (brush == null) return;
            var y = MarkY(line, height, rows);
            var markHeight = Math.Max(3, height / rows);
            dc.DrawRectangle(brush, null, new Rect(x, Math.Min(y, height - markHeight), markWidth, markHeight));
        }

        foreach (var pair in ed.ChangeStates.Items.Take(MaxMarks))
        {
            Mark(pair.Key, pair.Value == LineChangeState.Unsaved ? ed.ChangeUnsavedBrush : ed.ChangeSavedBrush, 1.5, 2);
        }
        if (ed.IsFindOpen)
        {
            foreach (var (start, _) in ed.Matches.Take(MaxMarks)) Mark(document.GetLineOfOffset(start), ed.CurrentFindMatchBrush, 4, 3);
        }
        foreach (var marker in ed.GutterMarkers)
        {
            var brush = marker.Kind switch
            {
                GutterMarkerKind.Breakpoint => ed.BreakpointBrush,
                GutterMarkerKind.Bookmark => ed.BookmarkBrush,
                _ => marker.Brush ?? ed.ExecutionLineBrush,
            };
            Mark(marker.Line, brush, 1.5, 5);
        }
        foreach (var diagnostic in ed.Diagnostics.OrderByDescending(d => d.Severity).Take(MaxMarks))
        {
            Mark(document.GetLineOfOffset(diagnostic.Offset), ed.BrushFor(diagnostic.Severity), 6, 5);
        }

        var caretY = MarkY(ed.CaretLine, height, rows);
        dc.DrawRectangle(ed.LineNumberBrush ?? Brushes.Gray, null, new Rect(1, caretY, width - 1, 1.5));
    }

    private EditorDiagnostic? DiagnosticAt(double y)
    {
        var ed = _editor;
        var rows = ed.Layout.TotalRows;
        if (rows == 0 || ActualHeight <= 0) return null;
        EditorDiagnostic? best = null;
        var bestDistance = double.MaxValue;
        foreach (var diagnostic in ed.Diagnostics)
        {
            var markY = MarkY(ed.Document.GetLineOfOffset(diagnostic.Offset), ActualHeight, rows) + Math.Max(3, ActualHeight / rows) / 2;
            var distance = Math.Abs(markY - y);
            if (distance > HitTolerance + Math.Max(0, Math.Max(3, ActualHeight / rows) / 2)) continue;
            if (distance < bestDistance || (Math.Abs(distance - bestDistance) < 0.5 && best != null && diagnostic.Severity < best.Severity))
            {
                best = diagnostic;
                bestDistance = distance;
            }
        }
        return best;
    }

    private int LineAt(double y)
    {
        var rows = _editor.Layout.TotalRows;
        if (rows == 0) return 1;
        var row = (int)Math.Clamp(y / Math.Max(1, ActualHeight) * rows, 0, rows - 1);
        return _editor.Layout.LineAtRow(row, out _);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        var y = e.GetPosition(this).Y;
        _editor.HideHover();
        if (DiagnosticAt(y) is { } diagnostic)
        {
            _editor.SelectRange(diagnostic.Offset, diagnostic.Length);
            _editor.ScrollToLine(_editor.Document.GetLineOfOffset(diagnostic.Offset), true);
        }
        else
        {
            _editor.GoToLine(LineAt(y), 1, true);
        }
        _editor.FocusEditor();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var point = e.GetPosition(this);
        if ((point - _hoverPoint).Length <= 2) return;
        _hoverPoint = point;
        _editor.HideHover();
        _hoverTimer.Stop();
        _hoverTimer.Start();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _hoverTimer.Stop();
        _editor.HideHover();
    }

    private void ShowTip()
    {
        var ed = _editor;
        var diagnostic = DiagnosticAt(_hoverPoint.Y);
        string text;
        Brush? accent;
        if (diagnostic != null)
        {
            var line = ed.Document.GetLineOfOffset(diagnostic.Offset);
            text = $"Line {line}: {diagnostic.Message}";
            accent = ed.BrushFor(diagnostic.Severity);
        }
        else
        {
            var errors = ed.Diagnostics.Count(d => d.Severity == DiagnosticSeverity.Error);
            var warnings = ed.Diagnostics.Count(d => d.Severity == DiagnosticSeverity.Warning);
            if (errors + warnings == 0) return;
            text = $"{errors} error{(errors == 1 ? string.Empty : "s")}, {warnings} warning{(warnings == 1 ? string.Empty : "s")}";
            accent = errors > 0 ? ed.ErrorBrush : ed.WarningBrush;
        }
        ed.ShowHover(this, new Rect(0, _hoverPoint.Y - 10, 1, 20), text, accent, true);
    }
}
