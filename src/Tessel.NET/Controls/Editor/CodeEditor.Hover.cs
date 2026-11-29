using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;

namespace Tessel.NET.Controls;

[TemplatePart(Name = "PART_FoldPopup", Type = typeof(Popup))]
[TemplatePart(Name = "PART_FoldNumbers", Type = typeof(TextBlock))]
[TemplatePart(Name = "PART_FoldCode", Type = typeof(TextBlock))]
public partial class CodeEditor
{
    private const int MaxPreviewLines = 28;
    private const int MaxPreviewColumns = 140;

    private Popup? _hoverPopup;
    private TextBlock? _hoverText;
    private Border? _hoverAccent;
    private Popup? _foldPopup;
    private TextBlock? _foldNumbers;
    private TextBlock? _foldCode;

    private void ApplyHoverParts()
    {
        _hoverPopup = GetTemplateChild("PART_HoverPopup") as Popup;
        _hoverText = GetTemplateChild("PART_HoverText") as TextBlock;
        _hoverAccent = GetTemplateChild("PART_HoverAccent") as Border;
        _foldPopup = GetTemplateChild("PART_FoldPopup") as Popup;
        _foldNumbers = GetTemplateChild("PART_FoldNumbers") as TextBlock;
        _foldCode = GetTemplateChild("PART_FoldCode") as TextBlock;
    }

    /// <summary>Shows a small message popup next to a rectangle of <paramref name="target"/> (below it, or to its left).</summary>
    internal void ShowHover(FrameworkElement target, Rect rect, string text, Brush? accent, bool toLeft = false)
    {
        if (_hoverPopup == null || _hoverText == null) return;
        HideHover();
        _hoverText.Text = text;
        if (_hoverAccent != null) _hoverAccent.Background = accent ?? Brushes.Gray;
        _hoverPopup.PlacementTarget = target;
        if (toLeft)
        {
            _hoverPopup.Placement = PlacementMode.Left;
            _hoverPopup.PlacementRectangle = rect;
            _hoverPopup.HorizontalOffset = 0;
            _hoverPopup.VerticalOffset = 0;
        }
        else
        {
            _hoverPopup.Placement = PlacementMode.Relative;
            _hoverPopup.PlacementRectangle = Rect.Empty;
            _hoverPopup.HorizontalOffset = Math.Max(0, rect.Left);
            _hoverPopup.VerticalOffset = rect.Bottom + 2;
        }
        _hoverPopup.IsOpen = true;
    }

    internal void HideHover()
    {
        if (_hoverPopup is { IsOpen: true }) _hoverPopup.IsOpen = false;
        if (_foldPopup is { IsOpen: true }) _foldPopup.IsOpen = false;
    }

    /// <summary>Shows the lines that a folded region hides, with the colors of the editor, in a popup below <paramref name="rect"/>.</summary>
    internal bool ShowFoldPreview(FrameworkElement target, Rect rect, FoldingRegion region)
    {
        if (_foldPopup == null || _foldNumbers == null || _foldCode == null) return false;
        HideHover();
        var first = region.StartLine + 1;
        var last = Math.Min(region.EndLine, Document.LineCount);
        if (last < first) return false;
        var shown = Math.Min(last - first + 1, MaxPreviewLines);

        // the common indentation is cut off so the popup stays narrow
        var lines = new List<(int Line, string Text, int[]? Map)>();
        var indent = int.MaxValue;
        for (var line = first; line < first + shown; line++)
        {
            var expanded = EditorText.Expand(Document.GetLineText(line), TabSize, out var map);
            lines.Add((line, expanded, map));
            if (expanded.Trim().Length > 0) indent = Math.Min(indent, EditorText.LeadingWhitespace(expanded));
        }
        if (indent == int.MaxValue) indent = 0;

        var colors = ActualColors;
        var numberBuilder = new System.Text.StringBuilder();
        _foldCode.Inlines.Clear();
        var numberWidth = last.ToString().Length;
        for (var i = 0; i < lines.Count; i++)
        {
            var (line, text, map) = lines[i];
            if (i > 0)
            {
                numberBuilder.Append('\n');
                _foldCode.Inlines.Add(new LineBreak());
            }
            numberBuilder.Append(line.ToString().PadLeft(numberWidth));

            var cut = Math.Min(indent, text.Length);
            var body = text[cut..];
            var truncated = body.Length > MaxPreviewColumns;
            if (truncated) body = body[..MaxPreviewColumns];
            var lineStart = Document.GetLineStart(line);
            var position = 0;
            for (var t = FirstTokenIndex(lineStart); t < _tokens.Count && position < body.Length; t++)
            {
                var token = _tokens[t];
                if (token.Start >= lineStart + (map != null ? map.Length - 1 : text.Length)) break;
                var from = token.Start - lineStart;
                var to = Math.Min(token.Start + token.Length - lineStart, Document.GetLineLength(line));
                var expandedFrom = (map != null ? map[Math.Clamp(from, 0, map.Length - 1)] : from) - cut;
                var expandedTo = (map != null ? map[Math.Clamp(to, 0, map.Length - 1)] : to) - cut;
                expandedFrom = Math.Clamp(expandedFrom, 0, body.Length);
                expandedTo = Math.Clamp(expandedTo, 0, body.Length);
                if (expandedTo <= position) continue;
                if (expandedFrom > position) AddPreviewRun(body[position..expandedFrom], null);
                var start = Math.Max(expandedFrom, position);
                AddPreviewRun(body[start..expandedTo], colors.For(token.Kind));
                position = expandedTo;
            }
            if (position < body.Length) AddPreviewRun(body[position..], null);
            if (truncated) AddPreviewRun("...", HintBrush);
        }
        if (last - first + 1 > shown)
        {
            numberBuilder.Append('\n');
            _foldCode.Inlines.Add(new LineBreak());
            AddPreviewRun($"... {last - first + 1 - shown} more lines", HintBrush);
        }

        var lineHeight = Math.Round(FontSize * 1.45);
        foreach (var block in new[] { _foldNumbers, _foldCode })
        {
            block.FontFamily = FontFamily;
            block.FontSize = FontSize;
            block.LineHeight = lineHeight;
            block.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        }
        _foldNumbers.Text = numberBuilder.ToString();
        _foldPopup.PlacementTarget = target;
        _foldPopup.Placement = PlacementMode.Relative;
        _foldPopup.PlacementRectangle = Rect.Empty;
        _foldPopup.HorizontalOffset = Math.Max(0, rect.Left);
        _foldPopup.VerticalOffset = rect.Bottom + 2;
        _foldPopup.IsOpen = true;
        return true;
    }

    private void AddPreviewRun(string text, Brush? brush)
    {
        if (text.Length == 0 || _foldCode == null) return;
        var run = new Run(text);
        if (brush != null) run.Foreground = brush;
        _foldCode.Inlines.Add(run);
    }

    /// <summary>The columns at which indent guides are drawn for a line; a blank line takes the smaller indent of the lines around it.</summary>
    internal int GuideIndent(int line)
    {
        var text = Document.GetLineText(line);
        if (text.Trim().Length > 0) return EditorText.IndentWidth(text, TabSize);
        var above = 0;
        for (var l = line - 1; l >= 1 && l >= line - 40; l--)
        {
            var t = Document.GetLineText(l);
            if (t.Trim().Length == 0) continue;
            above = EditorText.IndentWidth(t, TabSize);
            break;
        }
        var below = 0;
        for (var l = line + 1; l <= Document.LineCount && l <= line + 40; l++)
        {
            var t = Document.GetLineText(l);
            if (t.Trim().Length == 0) continue;
            below = EditorText.IndentWidth(t, TabSize);
            break;
        }
        return Math.Min(above, below);
    }

    /// <summary>The index of the first token that ends after the offset.</summary>
    internal int FirstTokenIndex(int offset)
    {
        var tokens = _tokens;
        var low = 0;
        var high = tokens.Count;
        while (low < high)
        {
            var mid = (low + high) >> 1;
            if (tokens[mid].Start + tokens[mid].Length <= offset) low = mid + 1;
            else high = mid;
        }
        return low;
    }

    internal IEnumerable<GutterMarker> MarkersOfLine(int line) => GutterMarkers.Where(m => m.Line == line);
}
