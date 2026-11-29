using System;
using System.Collections.Generic;
using System.Text;

namespace Tessel.NET.Controls;

/// <summary>A caret and the other end of the selection, as offsets in the text. <see cref="Anchor"/> equals <see cref="Caret"/> when nothing is selected.</summary>
public readonly record struct TextSelection(int Anchor, int Caret)
{
    public int Start => Math.Min(Anchor, Caret);

    public int End => Math.Max(Anchor, Caret);

    public int Length => End - Start;

    public bool IsEmpty => Anchor == Caret;
}

/// <summary>What a <see cref="TextDocument"/> change did. Lines are numbered from 1.</summary>
public sealed class DocumentChangedEventArgs : EventArgs
{
    internal DocumentChangedEventArgs(int offset, string oldText, string newText, int startLine, int removedBreaks, int addedBreaks, bool atLineStart, bool isUndoRedo)
    {
        Offset = offset;
        OldText = oldText;
        NewText = newText;
        StartLine = startLine;
        RemovedLineBreaks = removedBreaks;
        AddedLineBreaks = addedBreaks;
        IsInsertionAtLineStart = atLineStart;
        IsUndoRedo = isUndoRedo;
    }

    /// <summary>Where the change starts.</summary>
    public int Offset { get; }

    /// <summary>The text that was removed (empty for an insertion).</summary>
    public string OldText { get; }

    /// <summary>The text that was inserted (empty for a deletion).</summary>
    public string NewText { get; }

    /// <summary>The line that contains <see cref="Offset"/>.</summary>
    public int StartLine { get; }

    /// <summary>How many line breaks the removed text had.</summary>
    public int RemovedLineBreaks { get; }

    /// <summary>How many line breaks the inserted text has.</summary>
    public int AddedLineBreaks { get; }

    /// <summary>True when whole lines were inserted in front of the text of the line (so markers of that line move down with their text).</summary>
    public bool IsInsertionAtLineStart { get; }

    /// <summary>True when the change comes from undo or redo.</summary>
    public bool IsUndoRedo { get; }

    /// <summary>The change in the length of the text.</summary>
    public int Delta => NewText.Length - OldText.Length;

    /// <summary>Where a position that was at <paramref name="position"/> before the change is after it. A position inside removed text moves to its start.</summary>
    public int Adjust(int position, bool stickToInsertion = false)
    {
        if (position < Offset || (position == Offset && !stickToInsertion)) return position;
        if (position >= Offset + OldText.Length) return position + Delta;
        return Offset + NewText.Length;
    }
}

/// <summary>
/// The text of a <see cref="CodeEditor"/>: a gap buffer with an index of the lines, change events and an undo history. Lines are numbered from 1,
/// offsets from 0. Line breaks are stored as <c>\n</c> whatever the text had (see <see cref="LineEnding"/>).
/// </summary>
public sealed class TextDocument
{
    private sealed class UndoRecord
    {
        public readonly List<(int Offset, string Old, string New)> Changes = [];

        public TextSelection? Before;

        public TextSelection? After;

        public string? Key;

        public int Id;
    }

    private char[] _buffer = new char[512];
    private int _gapStart;
    private int _gapEnd = 512;
    private readonly List<int> _lineStarts = [0];
    private readonly List<UndoRecord> _undo = [];
    private readonly List<UndoRecord> _redo = [];
    private UndoRecord? _current;
    private int _groupDepth;
    private bool _canCoalesce;
    private int _nextId = 1;
    private int _savedId;

    public TextDocument(string? text = null)
    {
        if (!string.IsNullOrEmpty(text)) Text = text;
    }

    /// <summary>Raised after every change, also the ones of undo and redo.</summary>
    public event EventHandler<DocumentChangedEventArgs>? Changed;

    /// <summary>Raised when a text was replaced as a whole through <see cref="Text"/> (the history is cleared).</summary>
    public event EventHandler? Reset;

    /// <summary>Raised after undo or redo with the selection to restore, when <see cref="SelectionProvider"/> recorded one.</summary>
    public event Action<TextSelection?>? UndoRedoApplied;

    /// <summary>Gives the current selection; it is stored with each undo step so undo can put the caret back.</summary>
    public Func<TextSelection>? SelectionProvider { get; set; }

    /// <summary>The line break of the text when it was loaded: <c>\r\n</c> or <c>\n</c>.</summary>
    public string LineEnding { get; set; } = "\r\n";

    /// <summary>Grows with each change; use it to know whether the text is still the same.</summary>
    public int Version { get; private set; }

    public int Length => _buffer.Length - (_gapEnd - _gapStart);

    public int LineCount => _lineStarts.Count;

    public char this[int offset]
    {
        get
        {
            if ((uint)offset >= (uint)Length) throw new ArgumentOutOfRangeException(nameof(offset));
            return offset < _gapStart ? _buffer[offset] : _buffer[offset + (_gapEnd - _gapStart)];
        }
    }

    /// <summary>The whole text. Setting it replaces everything and clears the undo history.</summary>
    public string Text
    {
        get => GetText(0, Length);
        set
        {
            value ??= string.Empty;
            LineEnding = DetectLineEnding(value);
            var normalized = Normalize(value);
            _buffer = new char[Math.Max(512, normalized.Length + 256)];
            normalized.CopyTo(0, _buffer, 0, normalized.Length);
            _gapStart = normalized.Length;
            _gapEnd = _buffer.Length;
            _lineStarts.Clear();
            _lineStarts.Add(0);
            for (var i = 0; i < normalized.Length; i++)
            {
                if (normalized[i] == '\n') _lineStarts.Add(i + 1);
            }
            _undo.Clear();
            _redo.Clear();
            _current = null;
            _groupDepth = 0;
            _savedId = 0;
            _canCoalesce = false;
            Version++;
            Reset?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool CanUndo => _undo.Count > 0 && _groupDepth == 0;

    public bool CanRedo => _redo.Count > 0 && _groupDepth == 0;

    /// <summary>True when the text differs from the text at the last <see cref="SetSavePoint"/> (or from the loaded text).</summary>
    public bool IsModified => (_undo.Count == 0 ? 0 : _undo[^1].Id) != _savedId;

    /// <summary>Remembers the current state as the saved one.</summary>
    public void SetSavePoint()
    {
        _savedId = _undo.Count == 0 ? 0 : _undo[^1].Id;
        _canCoalesce = false;
    }

    public static string DetectLineEnding(string text)
    {
        var lf = text.IndexOf('\n');
        if (lf < 0) return Environment.NewLine;
        return lf > 0 && text[lf - 1] == '\r' ? "\r\n" : "\n";
    }

    /// <summary>Replaces <c>\r\n</c> and lone <c>\r</c> by <c>\n</c>.</summary>
    public static string Normalize(string text)
    {
        if (text.IndexOf('\r') < 0) return text;
        return text.Replace("\r\n", "\n").Replace('\r', '\n');
    }

    public string GetText(int offset, int length)
    {
        if (offset < 0 || length < 0 || offset + length > Length) throw new ArgumentOutOfRangeException(nameof(offset));
        if (length == 0) return string.Empty;
        var chars = new char[length];
        CopyTo(offset, chars, 0, length);
        return new string(chars);
    }

    public void CopyTo(int offset, char[] destination, int destinationIndex, int length)
    {
        var gap = _gapEnd - _gapStart;
        if (offset + length <= _gapStart)
        {
            Array.Copy(_buffer, offset, destination, destinationIndex, length);
        }
        else if (offset >= _gapStart)
        {
            Array.Copy(_buffer, offset + gap, destination, destinationIndex, length);
        }
        else
        {
            var first = _gapStart - offset;
            Array.Copy(_buffer, offset, destination, destinationIndex, first);
            Array.Copy(_buffer, _gapEnd, destination, destinationIndex + first, length - first);
        }
    }

    /// <summary>The line (1-based) that contains the offset; the end of the text belongs to the last line.</summary>
    public int GetLineOfOffset(int offset)
    {
        if (offset <= 0) return 1;
        var low = 0;
        var high = _lineStarts.Count - 1;
        while (low < high)
        {
            var mid = (low + high + 1) >> 1;
            if (_lineStarts[mid] <= offset) low = mid;
            else high = mid - 1;
        }
        return low + 1;
    }

    /// <summary>The offset of the first character of a line.</summary>
    public int GetLineStart(int line) => _lineStarts[Math.Clamp(line, 1, _lineStarts.Count) - 1];

    /// <summary>The offset after the last character of a line (before its line break).</summary>
    public int GetLineEnd(int line)
    {
        line = Math.Clamp(line, 1, _lineStarts.Count);
        return line < _lineStarts.Count ? _lineStarts[line] - 1 : Length;
    }

    public int GetLineLength(int line) => GetLineEnd(line) - GetLineStart(line);

    public string GetLineText(int line)
    {
        var start = GetLineStart(line);
        return GetText(start, GetLineEnd(line) - start);
    }

    /// <summary>The line and the column (both from 1) of an offset.</summary>
    public (int Line, int Column) GetLocation(int offset)
    {
        offset = Math.Clamp(offset, 0, Length);
        var line = GetLineOfOffset(offset);
        return (line, offset - GetLineStart(line) + 1);
    }

    /// <summary>The offset of a line and column (both from 1); the column is limited to the line.</summary>
    public int GetOffset(int line, int column)
    {
        line = Math.Clamp(line, 1, LineCount);
        return GetLineStart(line) + Math.Clamp(column - 1, 0, GetLineLength(line));
    }

    public void Insert(int offset, string text) => Replace(offset, 0, text);

    public void Remove(int offset, int length) => Replace(offset, length, string.Empty);

    public void Replace(int offset, int length, string? text)
    {
        if (offset < 0 || length < 0 || offset + length > Length) throw new ArgumentOutOfRangeException(nameof(offset));
        text = Normalize(text ?? string.Empty);
        if (length == 0 && text.Length == 0) return;

        var auto = _groupDepth == 0;
        if (auto) BeginUndoGroup();
        var old = GetText(offset, length);
        _current!.Changes.Add((offset, old, text));
        ReplaceCore(offset, length, old, text, false);
        if (auto) EndUndoGroup();
    }

    private void ReplaceCore(int offset, int length, string old, string text, bool isUndoRedo)
    {
        var startLineIndex = GetLineOfOffset(offset) - 1;
        var startLine = startLineIndex + 1;
        var removedBreaks = CountBreaks(old);
        var addedBreaks = CountBreaks(text);
        var atLineStart = length == 0 && text.Length > 0 && text[^1] == '\n' && offset == _lineStarts[startLineIndex];

        // text
        MoveGap(offset);
        _gapEnd += length;
        EnsureGap(text.Length);
        text.CopyTo(0, _buffer, _gapStart, text.Length);
        _gapStart += text.Length;

        // line index
        if (removedBreaks > 0) _lineStarts.RemoveRange(startLineIndex + 1, removedBreaks);
        var delta = text.Length - length;
        if (delta != 0)
        {
            for (var i = startLineIndex + 1; i < _lineStarts.Count; i++) _lineStarts[i] += delta;
        }
        if (addedBreaks > 0)
        {
            var starts = new int[addedBreaks];
            var k = 0;
            for (var i = 0; i < text.Length; i++)
            {
                if (text[i] == '\n') starts[k++] = offset + i + 1;
            }
            _lineStarts.InsertRange(startLineIndex + 1, starts);
        }

        Version++;
        Changed?.Invoke(this, new DocumentChangedEventArgs(offset, old, text, startLine, removedBreaks, addedBreaks, atLineStart, isUndoRedo));
    }

    private static int CountBreaks(string text)
    {
        var count = 0;
        foreach (var ch in text)
        {
            if (ch == '\n') count++;
        }
        return count;
    }

    private void MoveGap(int position)
    {
        if (position == _gapStart) return;
        if (position < _gapStart)
        {
            var count = _gapStart - position;
            Array.Copy(_buffer, position, _buffer, _gapEnd - count, count);
            _gapStart = position;
            _gapEnd -= count;
        }
        else
        {
            var count = position - _gapStart;
            Array.Copy(_buffer, _gapEnd, _buffer, _gapStart, count);
            _gapStart += count;
            _gapEnd += count;
        }
    }

    private void EnsureGap(int size)
    {
        var gap = _gapEnd - _gapStart;
        if (gap >= size) return;
        var tail = _buffer.Length - _gapEnd;
        var newLength = Math.Max(_buffer.Length * 2, _buffer.Length + size + 256);
        var bigger = new char[newLength];
        Array.Copy(_buffer, 0, bigger, 0, _gapStart);
        Array.Copy(_buffer, _gapEnd, bigger, newLength - tail, tail);
        _gapEnd = newLength - tail;
        _buffer = bigger;
    }

    // ---- undo ----

    /// <summary>
    /// Starts a group: all changes until the matching <see cref="EndUndoGroup"/> are one undo step. A group with the same <paramref name="coalesceKey"/>
    /// as the one before is merged into it (typing a word is one step) unless <see cref="BreakCoalescing"/> was called in between.
    /// </summary>
    public void BeginUndoGroup(string? coalesceKey = null)
    {
        if (_groupDepth == 0)
        {
            _current = new UndoRecord { Before = SelectionProvider?.Invoke(), Key = coalesceKey };
        }
        _groupDepth++;
    }

    public void EndUndoGroup()
    {
        if (_groupDepth == 0) return;
        _groupDepth--;
        if (_groupDepth > 0) return;
        var record = _current!;
        _current = null;
        if (record.Changes.Count == 0) return;
        record.After = SelectionProvider?.Invoke();
        _redo.Clear();
        if (record.Key != null && _canCoalesce && _undo.Count > 0 && _undo[^1].Key == record.Key)
        {
            var last = _undo[^1];
            last.Changes.AddRange(record.Changes);
            last.After = record.After;
            return;
        }
        record.Id = _nextId++;
        _undo.Add(record);
        _canCoalesce = record.Key != null;
    }

    /// <summary>The next change starts a new undo step even if it has the same key as the one before.</summary>
    public void BreakCoalescing() => _canCoalesce = false;

    public void ClearUndo()
    {
        _undo.Clear();
        _redo.Clear();
        _canCoalesce = false;
        _savedId = 0;
    }

    public bool Undo()
    {
        if (!CanUndo) return false;
        var record = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        for (var i = record.Changes.Count - 1; i >= 0; i--)
        {
            var (offset, old, text) = record.Changes[i];
            ReplaceCore(offset, text.Length, text, old, true);
        }
        _redo.Add(record);
        _canCoalesce = false;
        UndoRedoApplied?.Invoke(record.Before);
        return true;
    }

    public bool Redo()
    {
        if (!CanRedo) return false;
        var record = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        foreach (var (offset, old, text) in record.Changes) ReplaceCore(offset, old.Length, old, text, true);
        _undo.Add(record);
        _canCoalesce = false;
        UndoRedoApplied?.Invoke(record.After);
        return true;
    }

    public override string ToString() => Text;
}

/// <summary>Keeps a set of line numbers in step with the edits of a <see cref="TextDocument"/>.</summary>
internal static class LineTracking
{
    /// <summary>The new number of a line after a change, or -1 when the line was merged away.</summary>
    public static int Adjust(int line, DocumentChangedEventArgs e)
    {
        var removed = e.RemovedLineBreaks;
        var added = e.AddedLineBreaks;
        if (removed == 0 && added == 0) return line;
        if (e.IsInsertionAtLineStart) return line >= e.StartLine ? line + added : line;
        if (line <= e.StartLine) return line;
        if (line <= e.StartLine + removed) return -1;
        return line + added - removed;
    }
}

/// <summary>Values attached to lines that move with the text.</summary>
internal sealed class LineMap<T>
{
    private Dictionary<int, T> _items = [];

    public int Count => _items.Count;

    public IEnumerable<KeyValuePair<int, T>> Items => _items;

    public bool TryGet(int line, out T value) => _items.TryGetValue(line, out value!);

    public bool Contains(int line) => _items.ContainsKey(line);

    public void Set(int line, T value) => _items[line] = value;

    public bool Remove(int line) => _items.Remove(line);

    public void Clear() => _items.Clear();

    public void Adjust(DocumentChangedEventArgs e)
    {
        if (_items.Count == 0 || (e.RemovedLineBreaks == 0 && e.AddedLineBreaks == 0)) return;
        var next = new Dictionary<int, T>(_items.Count);
        foreach (var (line, value) in _items)
        {
            var moved = LineTracking.Adjust(line, e);
            if (moved > 0) next[moved] = value;
        }
        _items = next;
    }
}
