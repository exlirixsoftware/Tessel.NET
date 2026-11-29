using System;
using System.Collections.Generic;
using System.Text;

namespace Tessel.NET.Controls;

/// <summary>Column math on monospaced text: tabs jump to the next multiple of the tab size.</summary>
internal static class EditorText
{
    /// <summary>The visual column (from 0) the character at <paramref name="index"/> starts at.</summary>
    public static int VisualColumn(string text, int index, int tabSize)
    {
        var column = 0;
        var end = Math.Min(index, text.Length);
        for (var i = 0; i < end; i++) column += text[i] == '\t' ? tabSize - (column % tabSize) : 1;
        return column;
    }

    /// <summary>The index of the character that is at a visual column (the nearest edge when the column is inside a tab).</summary>
    public static int IndexAtColumn(string text, int column, int tabSize)
    {
        var current = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var width = text[i] == '\t' ? tabSize - (current % tabSize) : 1;
            if (column < current + width) return column - current > width / 2 ? i + 1 : i;
            current += width;
        }
        return text.Length;
    }

    /// <summary>The text with tabs replaced by spaces; <paramref name="map"/> gives the position of each character in the result (null when there are no tabs).</summary>
    public static string Expand(string text, int tabSize, out int[]? map)
    {
        if (text.IndexOf('\t') < 0)
        {
            map = null;
            return text;
        }
        var builder = new StringBuilder(text.Length + 16);
        map = new int[text.Length + 1];
        for (var i = 0; i < text.Length; i++)
        {
            map[i] = builder.Length;
            if (text[i] == '\t') builder.Append(' ', tabSize - (builder.Length % tabSize));
            else builder.Append(text[i]);
        }
        map[text.Length] = builder.Length;
        return builder.ToString();
    }

    public static int IndentWidth(string text, int tabSize)
    {
        var column = 0;
        foreach (var ch in text)
        {
            if (ch == ' ') column++;
            else if (ch == '\t') column += tabSize - (column % tabSize);
            else break;
        }
        return column;
    }

    /// <summary>The number of leading spaces and tabs.</summary>
    public static int LeadingWhitespace(string text)
    {
        var i = 0;
        while (i < text.Length && (text[i] == ' ' || text[i] == '\t')) i++;
        return i;
    }

    public static bool IsWordChar(char ch) => char.IsLetterOrDigit(ch) || ch == '_';

    /// <summary>The characters at which the row of a wrapped line starts (the first is always 0).</summary>
    public static int[] Wrap(string text, int columns, int tabSize, out int continuationIndent)
    {
        columns = Math.Max(4, columns);
        var indent = IndentWidth(text, tabSize);
        continuationIndent = Math.Min(indent, columns / 2);
        var continuationColumns = Math.Max(4, columns - continuationIndent);
        var starts = new List<int> { 0 };
        var rowStart = 0;
        var column = 0;
        var capacity = columns;
        var lastBreak = -1;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            var width = ch == '\t' ? tabSize - (column % tabSize) : 1;
            var isSpace = ch == ' ' || ch == '\t';
            if (!isSpace && column + width > capacity && i > rowStart)
            {
                var next = lastBreak > rowStart ? lastBreak : i;
                starts.Add(next);
                rowStart = next;
                capacity = continuationColumns;
                column = 0;
                for (var j = next; j < i; j++) column += text[j] == '\t' ? tabSize - (column % tabSize) : 1;
                width = ch == '\t' ? tabSize - (column % tabSize) : 1;
                lastBreak = -1;
            }
            column += width;
            if (isSpace) lastBreak = i + 1;
        }
        return starts.ToArray();
    }
}

/// <summary>
/// Which visual rows each line takes: a line is one row, or more when it wraps, or none when it is folded away. Turns a row number into a line
/// and back, which is all the scrolling and drawing needs.
/// </summary>
internal sealed class EditorLayout
{
    private readonly TextDocument _document;
    private List<int>? _rows;
    private bool[] _hidden = [];
    private int[] _firstRow = [0];
    private bool _dirty = true;
    private int _columns = int.MaxValue;
    private int _tabSize = 4;

    public EditorLayout(TextDocument document) => _document = document;

    public bool WordWrap => _rows != null;

    public int Columns => _columns;

    /// <summary>Turns wrapping on or off and sets the width in columns; recomputes the rows when something changed.</summary>
    public void Configure(bool wrap, int columns, int tabSize)
    {
        columns = Math.Max(4, columns);
        if (wrap == (_rows != null) && (!wrap || columns == _columns) && tabSize == _tabSize) return;
        _tabSize = tabSize;
        _columns = wrap ? columns : int.MaxValue;
        if (!wrap)
        {
            _rows = null;
            _dirty = true;
            return;
        }
        _rows = new List<int>(_document.LineCount);
        for (var line = 1; line <= _document.LineCount; line++) _rows.Add(CountRows(line));
        _dirty = true;
    }

    /// <summary>Starts over for a new text.</summary>
    public void Reset()
    {
        if (_rows != null)
        {
            _rows = new List<int>(_document.LineCount);
            for (var line = 1; line <= _document.LineCount; line++) _rows.Add(CountRows(line));
        }
        _hidden = new bool[_document.LineCount + 1];
        _dirty = true;
    }

    public void OnDocumentChanged(DocumentChangedEventArgs e)
    {
        if (_rows != null)
        {
            var index = e.StartLine - 1;
            if (e.RemovedLineBreaks > 0) _rows.RemoveRange(index + 1, e.RemovedLineBreaks);
            if (e.AddedLineBreaks > 0)
            {
                var added = new int[e.AddedLineBreaks];
                Array.Fill(added, 1);
                _rows.InsertRange(index + 1, added);
            }
            for (var line = e.StartLine; line <= e.StartLine + e.AddedLineBreaks && line <= _rows.Count; line++) _rows[line - 1] = CountRows(line);
        }
        if (e.RemovedLineBreaks != 0 || e.AddedLineBreaks != 0 || _rows != null) _dirty = true;
    }

    /// <summary>Marks the lines hidden by folded regions (the first line of a region stays visible).</summary>
    public void ApplyFolds(IReadOnlyList<FoldingRegion> regions)
    {
        var count = _document.LineCount;
        var diff = new int[count + 2];
        foreach (var region in regions)
        {
            if (!region.IsFolded) continue;
            var from = Math.Clamp(region.StartLine + 1, 1, count + 1);
            var to = Math.Clamp(region.EndLine, 0, count);
            if (to < from) continue;
            diff[from]++;
            diff[to + 1]--;
        }
        _hidden = new bool[count + 1];
        var depth = 0;
        for (var line = 1; line <= count; line++)
        {
            depth += diff[line];
            _hidden[line] = depth > 0;
        }
        _dirty = true;
    }

    private int CountRows(int line)
    {
        var length = _document.GetLineLength(line);
        if (length * _tabSize <= _columns || length <= 1) return 1;
        var text = _document.GetLineText(line);
        if (text.IndexOf('\t') < 0 && length <= _columns) return 1;
        return EditorText.Wrap(text, _columns, _tabSize, out _).Length;
    }

    public bool IsHidden(int line) => line >= 1 && line < _hidden.Length && _hidden[line];

    /// <summary>The rows a line takes when it is not hidden.</summary>
    public int WrapRows(int line) => _rows != null && line >= 1 && line <= _rows.Count ? _rows[line - 1] : 1;

    public int RowsOf(int line) => IsHidden(line) ? 0 : WrapRows(line);

    private void Build()
    {
        if (!_dirty) return;
        var count = _document.LineCount;
        if (_hidden.Length != count + 1) _hidden = new bool[count + 1];
        if (_firstRow.Length != count + 2) _firstRow = new int[count + 2];
        var row = 0;
        for (var line = 1; line <= count; line++)
        {
            _firstRow[line] = row;
            row += _hidden[line] ? 0 : (_rows != null ? _rows[line - 1] : 1);
        }
        _firstRow[count + 1] = row;
        _dirty = false;
    }

    public int TotalRows
    {
        get
        {
            Build();
            return _firstRow[_document.LineCount + 1];
        }
    }

    /// <summary>The row a line starts at. For a hidden line it is the row of the next visible line.</summary>
    public int FirstRow(int line)
    {
        Build();
        return _firstRow[Math.Clamp(line, 1, _document.LineCount + 1)];
    }

    /// <summary>The line shown at a row and which of its rows that is.</summary>
    public int LineAtRow(int row, out int subRow)
    {
        Build();
        var count = _document.LineCount;
        row = Math.Clamp(row, 0, Math.Max(0, _firstRow[count + 1] - 1));
        var low = 1;
        var high = count;
        while (low < high)
        {
            var mid = (low + high + 1) >> 1;
            if (_firstRow[mid] <= row) low = mid;
            else high = mid - 1;
        }
        subRow = Math.Min(row - _firstRow[low], Math.Max(0, WrapRows(low) - 1));
        return low;
    }

    /// <summary>The nearest visible line at or before <paramref name="line"/> (a folded line shows as its region start).</summary>
    public int VisibleLineAtOrBefore(int line)
    {
        line = Math.Clamp(line, 1, _document.LineCount);
        while (line > 1 && IsHidden(line)) line--;
        return line;
    }

    public int NextVisibleLine(int line)
    {
        line++;
        while (line <= _document.LineCount && IsHidden(line)) line++;
        return line;
    }

    public int PreviousVisibleLine(int line)
    {
        line--;
        while (line >= 1 && IsHidden(line)) line--;
        return line;
    }

    /// <summary>The characters at which the rows of a line start, and how far continuation rows are indented (in columns).</summary>
    public int[] RowStarts(int line, string text, out int continuationIndent)
    {
        if (_rows == null || _rows[line - 1] == 1)
        {
            continuationIndent = 0;
            return [0];
        }
        return EditorText.Wrap(text, _columns, _tabSize, out continuationIndent);
    }
}
