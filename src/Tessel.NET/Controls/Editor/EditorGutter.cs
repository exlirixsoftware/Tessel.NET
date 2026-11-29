using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Tessel.NET.Controls;

/// <summary>The strip left of the text of a <see cref="CodeEditor"/>: change bars, icons, line numbers and fold buttons.</summary>
internal sealed class EditorGutter : FrameworkElement
{
    private const double Pad = 6;
    private const double IconWidth = 20;
    private const double FoldWidth = 16;

    private static readonly Geometry WarningGeometry = Frozen("M8,1.2 L15.2,14.4 L0.8,14.4 Z");
    private static readonly Geometry BookmarkGeometry = Frozen("M3.2,1 H12.8 V15 L8,10.8 L3.2,15 Z");
    private static readonly Geometry ArrowGeometry = Frozen("M1.5,4.5 H8.5 V1 L15,8 L8.5,15 V11.5 H1.5 Z");

    private readonly CodeEditor _editor;
    private readonly DispatcherTimer _hoverTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private bool _hover;
    private double _measuredWidth = -1;
    private int _dragAnchorLine;
    private bool _dragging;
    private Point _hoverPoint;
    private readonly Dictionary<(int Line, bool Current), FormattedText> _numberCache = [];
    private (object? Typeface, double Size, object? Normal, object? Current, double Dpi) _numberStamp;

    public EditorGutter(CodeEditor editor)
    {
        _editor = editor;
        ClipToBounds = true;
        SnapsToDevicePixels = true;
        _hoverTimer.Tick += (_, _) =>
        {
            _hoverTimer.Stop();
            ShowTip();
        };
    }

    private static Geometry Frozen(string path)
    {
        var geometry = Geometry.Parse(path);
        geometry.Freeze();
        return geometry;
    }

    private double NumberWidth => _editor.ShowLineNumbers ? Math.Max(2, _editor.Document.LineCount.ToString(CultureInfo.InvariantCulture).Length) * _editor.CharWidth + 14 : 0;

    private double IconColumn => _editor.ShowGutterIcons ? IconWidth : 0;

    private double FoldColumn => _editor.ShowFolding ? FoldWidth : 0;

    private double DesiredWidth
    {
        get
        {
            var total = IconColumn + NumberWidth + FoldColumn;
            return total == 0 ? 0 : total + Pad;
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        _measuredWidth = DesiredWidth;
        return new Size(_measuredWidth, double.IsInfinity(availableSize.Height) ? 100 : availableSize.Height);
    }

    private GutterArea AreaAt(double x)
    {
        if (x < Pad + IconColumn) return GutterArea.Icons;
        if (x < Pad + IconColumn + NumberWidth) return GutterArea.LineNumbers;
        return GutterArea.Folding;
    }

    private int LineAt(double y)
    {
        var ed = _editor;
        var row = (int)Math.Floor((y + ed.VerticalOffset) / ed.LineHeight);
        if (row < 0 || row >= ed.Layout.TotalRows) return -1;
        return ed.Layout.LineAtRow(row, out _);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var ed = _editor;
        var width = ActualWidth;
        var height = ActualHeight;
        if (Math.Abs(DesiredWidth - _measuredWidth) > 0.5) Dispatcher.BeginInvoke(InvalidateMeasure);
        dc.DrawRectangle(ed.GutterBackground ?? Brushes.Transparent, null, new Rect(0, 0, width, height));
        if (width <= 0 || height <= 0 || ed.Layout.TotalRows == 0) return;

        var layout = ed.Layout;
        var document = ed.Document;
        var lineHeight = ed.LineHeight;
        var firstRow = (int)Math.Floor(ed.VerticalOffset / lineHeight);
        var lastRow = (int)Math.Ceiling((ed.VerticalOffset + height) / lineHeight);
        var caretLine = ed.CaretLine;
        var numberBrush = ed.LineNumberBrush ?? Brushes.Gray;
        var currentBrush = ed.CurrentLineNumberBrush ?? ed.TextBrush;
        var dpi = ed.PixelsPerDip;
        var stamp = ((object?)ed.Typeface, ed.FontSize, (object?)numberBrush, (object?)currentBrush, dpi);
        if (!_numberStamp.Equals(stamp))
        {
            _numberCache.Clear();
            _numberStamp = stamp;
        }
        var numberLeft = Pad + IconColumn;
        var foldLeft = Pad + IconColumn + NumberWidth;

        var markers = ed.GutterMarkers.GroupBy(m => m.Line).ToDictionary(g => g.Key, g => g.ToList());
        var severities = new Dictionary<int, DiagnosticSeverity>();
        foreach (var diagnostic in ed.Diagnostics)
        {
            var line = document.GetLineOfOffset(diagnostic.Offset);
            if (!severities.TryGetValue(line, out var known) || diagnostic.Severity < known) severities[line] = diagnostic.Severity;
        }

        var current = layout.LineAtRow(firstRow, out _);
        while (current <= document.LineCount)
        {
            var rows = layout.RowsOf(current);
            if (rows == 0)
            {
                current++;
                continue;
            }
            var first = layout.FirstRow(current);
            if (first > lastRow) break;
            var y = first * lineHeight - ed.VerticalOffset;

            if (ed.ChangeStates.TryGet(current, out var state) && state != LineChangeState.None)
            {
                var brush = state == LineChangeState.Unsaved ? ed.ChangeUnsavedBrush : ed.ChangeSavedBrush;
                if (brush != null) dc.DrawRectangle(brush, null, new Rect(1, y, 3, lineHeight * rows));
            }

            if (ed.ShowGutterIcons) DrawIcon(dc, current, markers, severities, new Rect(Pad, y, IconWidth, lineHeight));

            if (ed.ShowLineNumbers)
            {
                var isCurrent = current == caretLine;
                if (!_numberCache.TryGetValue((current, isCurrent), out var text))
                {
                    text = new FormattedText(current.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, ed.Typeface, ed.FontSize, isCurrent ? currentBrush : numberBrush, dpi);
                    if (_numberCache.Count > 600) _numberCache.Clear();
                    _numberCache[(current, isCurrent)] = text;
                }
                dc.DrawText(text, new Point(numberLeft + NumberWidth - 10 - text.WidthIncludingTrailingWhitespace, y + (lineHeight - text.Height) / 2));
            }

            if (ed.ShowFolding)
            {
                var region = ed.RegionStartingAt(current);
                if (region != null && (_hover || region.IsFolded)) DrawChevron(dc, new Rect(foldLeft, y, FoldWidth, lineHeight), region.IsFolded, numberBrush);
            }
            current++;
        }

        var edge = new Pen(ed.BorderBrush, 1);
        edge.Freeze();
        dc.DrawLine(edge, new Point(width - 0.5, 0), new Point(width - 0.5, height));
    }

    private void DrawIcon(DrawingContext dc, int line, Dictionary<int, List<GutterMarker>> markers, Dictionary<int, DiagnosticSeverity> severities, Rect cell)
    {
        var ed = _editor;
        markers.TryGetValue(line, out var list);
        var marker = list?.FirstOrDefault(m => m.Kind == GutterMarkerKind.ExecutionPoint)
                     ?? list?.FirstOrDefault(m => m.Kind == GutterMarkerKind.Breakpoint)
                     ?? list?.FirstOrDefault(m => m.Kind == GutterMarkerKind.Custom)
                     ?? list?.FirstOrDefault(m => m.Kind == GutterMarkerKind.Bookmark);
        const double size = 14;
        var x = cell.X + (cell.Width - size) / 2;
        var y = cell.Y + (cell.Height - size) / 2;
        var scale = size / 16.0;

        void Place(Action draw)
        {
            dc.PushTransform(new TranslateTransform(x, y));
            dc.PushTransform(new ScaleTransform(scale, scale));
            draw();
            dc.Pop();
            dc.Pop();
        }

        if (marker != null)
        {
            switch (marker.Kind)
            {
                case GutterMarkerKind.Breakpoint:
                {
                    var brush = marker.Brush ?? ed.BreakpointBrush ?? Brushes.Red;
                    Place(() =>
                    {
                        if (marker.IsEnabled) dc.DrawEllipse(brush, null, new Point(8, 8), 6.5, 6.5);
                        else dc.DrawEllipse(null, new Pen(brush, 1.6), new Point(8, 8), 5.8, 5.8);
                    });
                    return;
                }
                case GutterMarkerKind.ExecutionPoint:
                    Place(() => dc.DrawGeometry(marker.Brush ?? Brushes.Gold, new Pen(Brushes.DarkGoldenrod, 0.8), ArrowGeometry));
                    return;
                case GutterMarkerKind.Bookmark:
                    Place(() => dc.DrawGeometry(marker.Brush ?? ed.BookmarkBrush ?? Brushes.DodgerBlue, null, BookmarkGeometry));
                    return;
                default:
                    Place(() =>
                    {
                        if (marker.Icon != null) dc.DrawGeometry(marker.Brush ?? ed.TextBrush, null, marker.Icon);
                        else dc.DrawEllipse(marker.Brush ?? ed.TextBrush, null, new Point(8, 8), 5, 5);
                    });
                    return;
            }
        }

        if (!severities.TryGetValue(line, out var severity)) return;
        var color = ed.BrushFor(severity) ?? Brushes.Gray;
        var white = new Pen(Brushes.White, 1.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        Place(() =>
        {
            switch (severity)
            {
                case DiagnosticSeverity.Error:
                    dc.DrawEllipse(color, null, new Point(8, 8), 7, 7);
                    dc.DrawLine(white, new Point(5.2, 5.2), new Point(10.8, 10.8));
                    dc.DrawLine(white, new Point(10.8, 5.2), new Point(5.2, 10.8));
                    break;
                case DiagnosticSeverity.Warning:
                    dc.DrawGeometry(color, null, WarningGeometry);
                    dc.DrawLine(white, new Point(8, 5.5), new Point(8, 9.6));
                    dc.DrawEllipse(Brushes.White, null, new Point(8, 12), 0.9, 0.9);
                    break;
                case DiagnosticSeverity.Info:
                    dc.DrawEllipse(color, null, new Point(8, 8), 7, 7);
                    dc.DrawLine(white, new Point(8, 7), new Point(8, 11.6));
                    dc.DrawEllipse(Brushes.White, null, new Point(8, 4.8), 0.9, 0.9);
                    break;
                default:
                    dc.DrawEllipse(color, null, new Point(8, 8), 3, 3);
                    break;
            }
        });
    }

    private static void DrawChevron(DrawingContext dc, Rect cell, bool folded, Brush brush)
    {
        var pen = new Pen(brush, 1.3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        var cx = cell.X + cell.Width / 2;
        var cy = cell.Y + cell.Height / 2;
        if (folded)
        {
            dc.DrawLine(pen, new Point(cx - 1.5, cy - 3.5), new Point(cx + 1.8, cy));
            dc.DrawLine(pen, new Point(cx + 1.8, cy), new Point(cx - 1.5, cy + 3.5));
        }
        else
        {
            dc.DrawLine(pen, new Point(cx - 3.5, cy - 1.5), new Point(cx, cy + 1.8));
            dc.DrawLine(pen, new Point(cx, cy + 1.8), new Point(cx + 3.5, cy - 1.5));
        }
    }

    // ---------------------------------------------------------------------------------------------------------------- mouse

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        _hover = true;
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = false;
        _hoverTimer.Stop();
        _editor.HideHover();
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        var point = e.GetPosition(this);
        var line = LineAt(point.Y);
        if (line < 1) return;
        _editor.HideHover();
        var area = AreaAt(point.X);
        if (area == GutterArea.LineNumbers)
        {
            _editor.FocusEditor();
            _editor.RaiseGutterClicked(line, area, false);
            _dragAnchorLine = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? _editor.CaretLine : line;
            _dragging = true;
            CaptureMouse();
            _editor.SelectLines(_dragAnchorLine, line);
        }
        else
        {
            _editor.FocusEditor();
            _editor.RaiseGutterClicked(line, area, false);
        }
        e.Handled = true;
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonDown(e);
        var point = e.GetPosition(this);
        var line = LineAt(point.Y);
        if (line >= 1) _editor.RaiseGutterClicked(line, AreaAt(point.X), true);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var point = e.GetPosition(this);
        if (_dragging && e.LeftButton == MouseButtonState.Pressed)
        {
            var row = (int)Math.Floor((point.Y + _editor.VerticalOffset) / _editor.LineHeight);
            var line = point.Y < 0 ? Math.Max(1, _editor.Layout.LineAtRow(Math.Max(0, row), out _)) : _editor.Layout.LineAtRow(row, out _);
            _editor.SelectLines(_dragAnchorLine, line);
            return;
        }
        var area = AreaAt(point.X);
        Cursor = area == GutterArea.LineNumbers ? Cursors.Arrow : Cursors.Hand;
        if ((point - _hoverPoint).Length > 2)
        {
            _hoverPoint = point;
            _editor.HideHover();
            _hoverTimer.Stop();
            if (area == GutterArea.Icons || area == GutterArea.Folding) _hoverTimer.Start();
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_dragging)
        {
            _dragging = false;
            ReleaseMouseCapture();
        }
    }

    private void ShowTip()
    {
        var ed = _editor;
        var line = LineAt(_hoverPoint.Y);
        if (line < 1) return;
        if (AreaAt(_hoverPoint.X) == GutterArea.Folding)
        {
            if (ed.RegionStartingAt(line) is { IsFolded: true } region)
            {
                var top = ed.Layout.FirstRow(line) * ed.LineHeight - ed.VerticalOffset;
                ed.ShowFoldPreview(this, new Rect(ActualWidth, top, 1, ed.LineHeight), region);
            }
            return;
        }
        var messages = new List<string>();
        Brush? accent = null;
        foreach (var marker in ed.MarkersOfLine(line))
        {
            if (!string.IsNullOrEmpty(marker.ToolTip)) messages.Add(marker.ToolTip);
        }
        foreach (var diagnostic in ed.Diagnostics.Where(d => ed.Document.GetLineOfOffset(d.Offset) == line).OrderBy(d => d.Severity))
        {
            messages.Add(diagnostic.Message);
            accent ??= ed.BrushFor(diagnostic.Severity);
        }
        if (messages.Count == 0) return;
        var y = (ed.Layout.FirstRow(line) * ed.LineHeight) - ed.VerticalOffset;
        ed.ShowHover(this, new Rect(IconWidth + Pad + 4, y, 1, ed.LineHeight), string.Join("\n", messages), accent ?? ed.BreakpointBrush);
    }
}
