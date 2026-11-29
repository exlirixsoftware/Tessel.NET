using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Tessel.NET.Controls;

/// <summary>
/// A small overview of the whole text at the right of a <see cref="CodeEditor"/>: a colored sketch of every row, a slider that shows what is
/// visible (drag it or click anywhere to scroll), and marks for problems, breakpoints and find matches.
/// </summary>
internal sealed class EditorMinimap : FrameworkElement
{
    private const double RowHeight = 3;
    private const double CharWidth = 1.3;
    private const double SketchMargin = 6;

    private readonly CodeEditor _editor;
    private WriteableBitmap? _bitmap;
    private double _bitmapScaleX = 1;
    private double _bitmapScaleY = 1;
    private bool _cacheValid;
    private (int Version, int Rows, int FirstRow, double Width, double Height, object? Tokens, object? Colors, object? Foreground) _cacheKey;
    private bool _hover;
    private bool _dragging;
    private double _grabOffset;

    public EditorMinimap(CodeEditor editor)
    {
        _editor = editor;
        ClipToBounds = true;
        SnapsToDevicePixels = true;
        Cursor = Cursors.Arrow;
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(_editor.ShowMinimap ? _editor.MinimapWidth : 0, double.IsInfinity(availableSize.Height) ? 100 : availableSize.Height);

    // ---------------------------------------------------------------------------------------------------------------- geometry

    private double ContentHeight => _editor.Layout.TotalRows * RowHeight;

    /// <summary>How far the sketch is scrolled; a text taller than the minimap scrolls along with the editor.</summary>
    private double SketchOffset
    {
        get
        {
            var overflow = ContentHeight - ActualHeight;
            if (overflow <= 0) return 0;
            var maxV = Math.Max(1, _editor.ExtentHeight - _editor.ViewportHeight);
            return Math.Clamp(_editor.VerticalOffset / maxV, 0, 1) * overflow;
        }
    }

    private double SliderTop => _editor.VerticalOffset / _editor.LineHeight * RowHeight - SketchOffset;

    private double SliderHeight => Math.Max(10, _editor.ViewportHeight / _editor.LineHeight * RowHeight);

    /// <summary>Editor pixels per minimap pixel of slider movement (the slider moves with the scrolling sketch).</summary>
    private double SliderFactor
    {
        get
        {
            var overflow = ContentHeight - ActualHeight;
            var maxV = Math.Max(1, _editor.ExtentHeight - _editor.ViewportHeight);
            var k = RowHeight / _editor.LineHeight - (overflow > 0 ? overflow / maxV : 0);
            return Math.Max(0.0001, k);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------- render

    protected override void OnRender(DrawingContext dc)
    {
        var ed = _editor;
        var width = ActualWidth;
        var height = ActualHeight;
        if (!ed.ShowMinimap || width <= 0 || height <= 0) return;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, width, height));
        var edge = new Pen(ed.BorderBrush, 1);
        edge.Freeze();
        dc.DrawLine(edge, new Point(0.5, 0), new Point(0.5, height));

        var offset = SketchOffset;
        var firstRow = (int)Math.Floor(offset / RowHeight);
        var key = (ed.Document.Version, ed.Layout.TotalRows, firstRow, width, height, (object?)ed.Tokens, (object?)ed.ActualColors, (object?)ed.Foreground);
        if (!_cacheValid || _bitmap == null || !_cacheKey.Equals(key))
        {
            BuildSketch(firstRow, width, height);
            _cacheKey = key;
            _cacheValid = true;
        }
        var sketchTop = Math.Round((firstRow * RowHeight - offset) * _bitmapScaleY) / _bitmapScaleY;
        dc.DrawImage(_bitmap, new Rect(0, sketchTop, _bitmap!.PixelWidth / _bitmapScaleX, _bitmap.PixelHeight / _bitmapScaleY));

        DrawMarks(dc, offset, width, height);

        var sliderBrush = ed.MinimapSliderBrush;
        if (sliderBrush != null && ed.ExtentHeight > 0)
        {
            var top = SliderTop;
            var rect = new Rect(1, top, width - 1, Math.Min(SliderHeight, height));
            dc.PushOpacity(_hover || _dragging ? 1.0 : 0.65);
            dc.DrawRectangle(sliderBrush, null, rect);
            dc.Pop();
        }
    }

    private void BuildSketch(int firstRow, double width, double height)
    {
        var ed = _editor;
        var layout = ed.Layout;
        var document = ed.Document;
        var dpi = VisualTreeHelper.GetDpi(this);
        _bitmapScaleX = dpi.DpiScaleX;
        _bitmapScaleY = dpi.DpiScaleY;
        var pixelWidth = Math.Max(1, (int)Math.Ceiling(width * _bitmapScaleX));
        var rowCount = (int)Math.Ceiling(height / RowHeight) + 2;
        var pixelHeight = Math.Max(1, (int)Math.Ceiling(rowCount * RowHeight * _bitmapScaleY));
        if (_bitmap == null || _bitmap.PixelWidth != pixelWidth || _bitmap.PixelHeight != pixelHeight)
        {
            _bitmap = new WriteableBitmap(pixelWidth, pixelHeight, 96 * _bitmapScaleX, 96 * _bitmapScaleY, PixelFormats.Pbgra32, null);
        }
        var buffer = new int[pixelWidth * pixelHeight];

        var maxColumns = Math.Max(10, (int)((width - SketchMargin - 4) / CharWidth));
        var lastRow = Math.Min(layout.TotalRows - 1, firstRow + rowCount);
        var tokens = ed.Tokens;
        var kinds = new CodeTokenKind[maxColumns];
        var palette = new Dictionary<CodeTokenKind, int>();
        var cachedLine = -1;
        var cachedText = string.Empty;
        var cachedStarts = new[] { 0 };
        var cachedIndent = 0;

        for (var row = firstRow; row <= lastRow; row++)
        {
            var line = layout.LineAtRow(row, out var sub);
            if (line != cachedLine)
            {
                cachedLine = line;
                cachedText = document.GetLineText(line);
                cachedStarts = layout.RowStarts(line, cachedText, out cachedIndent);
            }
            sub = Math.Min(sub, cachedStarts.Length - 1);
            var from = cachedStarts[sub];
            var to = sub + 1 < cachedStarts.Length ? cachedStarts[sub + 1] : cachedText.Length;
            if (to <= from) continue;
            var rowText = cachedText.Substring(from, to - from);
            var expanded = EditorText.Expand(rowText, ed.TabSize, out var map);
            var indent = sub > 0 ? cachedIndent : 0;
            var columns = Math.Min(expanded.Length, maxColumns - indent);
            if (columns <= 0) continue;

            var docStart = document.GetLineStart(line) + from;
            Array.Clear(kinds, 0, kinds.Length);
            for (var t = ed.FirstTokenIndex(docStart); t < tokens.Count; t++)
            {
                var token = tokens[t];
                if (token.Start >= docStart + rowText.Length) break;
                var s = Math.Max(token.Start, docStart) - docStart;
                var e = Math.Min(token.Start + token.Length, docStart + rowText.Length) - docStart;
                var es = map != null ? map[s] : s;
                var ee = map != null ? map[e] : e;
                for (var i = es; i < ee && i < columns; i++) kinds[i] = token.Kind;
            }

            var y0 = (int)Math.Floor(((row - firstRow) * RowHeight + 0.6) * _bitmapScaleY);
            var y1 = Math.Max(y0 + 1, (int)Math.Ceiling(((row - firstRow + 1) * RowHeight - 0.6) * _bitmapScaleY));
            y1 = Math.Min(y1, pixelHeight);
            var i0 = 0;
            while (i0 < columns)
            {
                if (expanded[i0] == ' ')
                {
                    i0++;
                    continue;
                }
                var kind = kinds[i0];
                var i1 = i0 + 1;
                while (i1 < columns && expanded[i1] != ' ' && kinds[i1] == kind) i1++;
                if (!palette.TryGetValue(kind, out var color))
                {
                    color = PremultipliedColor(kind);
                    palette[kind] = color;
                }
                var x0 = (int)Math.Floor((SketchMargin + (i0 + indent) * CharWidth) * _bitmapScaleX);
                var x1 = Math.Min(pixelWidth, Math.Max(x0 + 1, (int)Math.Ceiling((SketchMargin + (i1 + indent) * CharWidth) * _bitmapScaleX)));
                for (var y = y0; y < y1; y++)
                {
                    var rowOffset = y * pixelWidth;
                    for (var x = x0; x < x1; x++) buffer[rowOffset + x] = color;
                }
                i0 = i1;
            }
        }
        _bitmap.WritePixels(new Int32Rect(0, 0, pixelWidth, pixelHeight), buffer, pixelWidth * 4, 0);
    }

    private int PremultipliedColor(CodeTokenKind kind)
    {
        var brush = _editor.ActualColors.For(kind) ?? _editor.TextBrush;
        var color = brush is SolidColorBrush solid ? solid.Color : Colors.Gray;
        var alpha = (kind == CodeTokenKind.Plain ? 0.5 : 0.8) * color.A / 255.0;
        var a = (int)Math.Round(alpha * 255);
        var r = (int)Math.Round(color.R * alpha);
        var g = (int)Math.Round(color.G * alpha);
        var b = (int)Math.Round(color.B * alpha);
        return (a << 24) | (r << 16) | (g << 8) | b;
    }

    private void DrawMarks(DrawingContext dc, double offset, double width, double height)
    {
        var ed = _editor;
        var layout = ed.Layout;
        var document = ed.Document;

        double YOfLine(int line) => layout.FirstRow(line) * RowHeight - offset;

        void Mark(int line, Brush? brush, double x, double markWidth)
        {
            if (brush == null || layout.IsHidden(line)) return;
            var y = YOfLine(line);
            if (y < -RowHeight || y > height) return;
            dc.DrawRectangle(brush, null, new Rect(x, y, markWidth, Math.Max(2, RowHeight - 0.5)));
        }

        if (ed.IsFindOpen)
        {
            foreach (var (start, _) in ed.Matches.Take(5000)) Mark(document.GetLineOfOffset(start), ed.CurrentFindMatchBrush, 2, 3);
        }
        foreach (var marker in ed.GutterMarkers)
        {
            var brush = marker.Kind switch
            {
                GutterMarkerKind.Breakpoint => ed.BreakpointBrush,
                GutterMarkerKind.Bookmark => ed.BookmarkBrush,
                _ => marker.Brush ?? ed.ExecutionLineBrush,
            };
            Mark(marker.Line, brush, 2, 5);
        }
        foreach (var diagnostic in ed.Diagnostics)
        {
            Mark(document.GetLineOfOffset(diagnostic.Offset), ed.BrushFor(diagnostic.Severity), width - 5, 4);
        }
        var caretLine = ed.CaretLine;
        if (!layout.IsHidden(caretLine))
        {
            var y = YOfLine(caretLine);
            if (y >= 0 && y <= height) dc.DrawRectangle(ed.CaretBrush ?? ed.TextBrush, null, new Rect(width - 2, y, 2, RowHeight));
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
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        var y = e.GetPosition(this).Y;
        var top = SliderTop;
        _grabOffset = y >= top && y <= top + SliderHeight ? y - top : SliderHeight / 2;
        _dragging = true;
        CaptureMouse();
        ScrollToSlider(y);
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragging && e.LeftButton == MouseButtonState.Pressed) ScrollToSlider(e.GetPosition(this).Y);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!_dragging) return;
        _dragging = false;
        ReleaseMouseCapture();
        InvalidateVisual();
    }

    private void ScrollToSlider(double pointerY)
    {
        var desiredTop = pointerY - _grabOffset;
        // slider top = vertical offset * factor, so the offset follows from the wanted top
        var vertical = desiredTop / SliderFactor;
        _editor.ScrollTo(Math.Clamp(vertical, 0, Math.Max(0, _editor.ExtentHeight - _editor.ViewportHeight)), _editor.HorizontalOffset);
    }
}
