using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;

namespace Tessel.NET.Controls;

public partial class CodeEditor
{
    private const string LineCopyFormat = "Tessel.EditorLineCopy";
    private const string OpeningBrackets = "([{";
    private const string ClosingBrackets = ")]}";

    private bool CanEdit => !IsReadOnly;

    private string IndentUnit => InsertSpaces ? new string(' ', TabSize) : "\t";

    private void Edit(Action action, string? key = null)
    {
        Document.BeginUndoGroup(key);
        try
        {
            action();
        }
        finally
        {
            Document.EndUndoGroup();
        }
    }

    private void CaretAfterEdit(int position) => SetSelection(position, position, true, true, false);

    private char CharAt(int offset) => offset >= 0 && offset < Document.Length ? Document[offset] : '\0';

    // ---------------------------------------------------------------------------------------------------------------- undo and clipboard

    public void Undo()
    {
        if (!CanEdit) return;
        CloseCompletion();
        Document.Undo();
    }

    public void Redo()
    {
        if (!CanEdit) return;
        CloseCompletion();
        Document.Redo();
    }

    private static bool TryClipboard(Action action)
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                action();
                return true;
            }
            catch (ExternalException)
            {
                System.Threading.Thread.Sleep(30);
            }
        }
        return false;
    }

    private void SetClipboard(string text, bool wholeLine)
    {
        var data = new DataObject();
        data.SetText(text.Replace("\n", Document.LineEnding));
        if (wholeLine) data.SetData(LineCopyFormat, true);
        TryClipboard(() => Clipboard.SetDataObject(data, true));
    }

    /// <summary>Copies the selection; with no selection the whole line is copied (and pastes as a whole line).</summary>
    public void Copy()
    {
        if (_anchor != _caret)
        {
            SetClipboard(SelectedText, false);
            return;
        }
        var line = Document.GetLineOfOffset(_caret);
        SetClipboard(Document.GetLineText(line) + "\n", true);
    }

    public void Cut()
    {
        if (!CanEdit)
        {
            Copy();
            return;
        }
        Copy();
        if (_anchor != _caret) DeleteSelection();
        else DeleteLines();
    }

    public void Paste()
    {
        if (!CanEdit) return;
        var text = string.Empty;
        var wholeLine = false;
        if (!TryClipboard(() =>
            {
                if (!Clipboard.ContainsText()) return;
                text = Clipboard.GetText();
                wholeLine = Clipboard.ContainsData(LineCopyFormat);
            }) || text.Length == 0)
        {
            return;
        }

        text = TextDocument.Normalize(text);
        Edit(() =>
        {
            if (wholeLine && _anchor == _caret)
            {
                var start = Document.GetLineStart(CaretLine);
                var caret = _caret;
                Document.Insert(start, text);
                CaretAfterEdit(caret + text.Length);
                return;
            }
            ReplaceSelectionWith(text);
        });
        CloseCompletion();
    }

    // ---------------------------------------------------------------------------------------------------------------- text input

    /// <summary>Replaces the selection with a text (or inserts it at the caret).</summary>
    public void InsertText(string text)
    {
        if (!CanEdit || string.IsNullOrEmpty(text)) return;
        Edit(() => ReplaceSelectionWith(text));
    }

    private void ReplaceSelectionWith(string text)
    {
        text = TextDocument.Normalize(text);
        var start = SelectionStart;
        Document.Replace(start, SelectionLength, text);
        CaretAfterEdit(start + text.Length);
    }

    private void DeleteSelection()
    {
        if (_anchor == _caret) return;
        Edit(() =>
        {
            var start = SelectionStart;
            Document.Remove(start, SelectionLength);
            CaretAfterEdit(start);
        });
    }

    internal void ProcessTextInput(string text)
    {
        if (!CanEdit || string.IsNullOrEmpty(text)) return;
        text = text.Replace("\r\n", "\n").Replace('\r', '\n');
        foreach (var ch in text)
        {
            if (char.IsControl(ch) && ch != '\n' && ch != '\t') return;
        }
        RecordTyped(text);
        TypeText(text);
    }

    /// <summary>Types text as the keyboard does (auto indent, auto close); macros and commands call this, the view calls <see cref="ProcessTextInput"/> which also records.</summary>
    internal void TypeText(string text)
    {
        if (!CanEdit || string.IsNullOrEmpty(text)) return;
        if (text.Length == 1)
        {
            if (text[0] == '\n') InsertNewLine();
            else TypeCharacter(text[0]);
            return;
        }
        Edit(() => ReplaceSelectionWith(text));
        CloseCompletion();
    }

    private static bool IsQuote(char ch) => ch == '"' || ch == '\'' || ch == '`';

    private bool ShouldAutoClose(char opener, char next, char previous)
    {
        if (!AutoCloseBrackets) return false;
        if (IsQuote(opener))
        {
            if (ReferenceEquals(ResolvedLanguage, CodeLanguages.Plain)) return false;
            if (EditorText.IsWordChar(previous) || EditorText.IsWordChar(next)) return false;
            if (opener == '\'' && (ReferenceEquals(ResolvedLanguage, CodeLanguages.Rust) || ReferenceEquals(ResolvedLanguage, CodeLanguages.Cpp) && false)) return false;
            return next == '\0' || next == '\n' || char.IsWhiteSpace(next) || ClosingBrackets.Contains(next) || next is ',' or ';' or '.' or ':';
        }
        return next == '\0' || next == '\n' || char.IsWhiteSpace(next) || ClosingBrackets.Contains(next) || next is ',' or ';' or '.' or ':' or '>';
    }

    private void TypeCharacter(char ch)
    {
        var start = SelectionStart;
        var hasSelection = _anchor != _caret;
        var next = CharAt(_caret);
        var previous = CharAt(SelectionStart - 1);

        // wrap the selection in brackets or quotes
        if (hasSelection && AutoCloseBrackets && (OpeningBrackets.Contains(ch) || IsQuote(ch)))
        {
            var closer = IsQuote(ch) ? ch : ClosingBrackets[OpeningBrackets.IndexOf(ch)];
            Edit(() =>
            {
                var selected = SelectedText;
                Document.Replace(start, selected.Length, ch + selected + closer);
                SetSelection(start + 1, start + 1 + selected.Length, true, true, false);
            });
            return;
        }

        // type over a closing character that is already there
        if (!hasSelection && AutoCloseBrackets && next == ch && (ClosingBrackets.Contains(ch) || IsQuote(ch)))
        {
            CaretAfterEdit(_caret + 1);
            Document.BreakCoalescing();
            return;
        }

        // open a bracket or quote together with its closing one
        if (!hasSelection && (OpeningBrackets.Contains(ch) || IsQuote(ch)) && ShouldAutoClose(ch, next, previous))
        {
            var closer = IsQuote(ch) ? ch : ClosingBrackets[OpeningBrackets.IndexOf(ch)];
            Edit(() =>
            {
                Document.Insert(_caret, new string([ch, closer]));
                CaretAfterEdit(start + 1);
            });
            Document.BreakCoalescing();
            AfterTyping(ch);
            return;
        }

        Edit(() =>
        {
            if (hasSelection)
            {
                Document.Remove(start, SelectionLength);
                SetSelection(start, start, true, false, false);
            }
            else if (IsOverwriteMode && next != '\0' && next != '\n')
            {
                Document.Remove(_caret, 1);
            }

            var position = _caret;
            Document.Insert(position, ch.ToString());
            CaretAfterEdit(position + 1);
            if (ClosingBrackets.Contains(ch) || ch == '}') OutdentBeforeCloser(position);
        }, !hasSelection && EditorText.IsWordChar(ch) && !IsOverwriteMode ? "type" : null);
        AfterTyping(ch);
    }

    /// <summary>Typing <c>}</c> on a line that holds only whitespace moves the line one indent to the left.</summary>
    private void OutdentBeforeCloser(int closerOffset)
    {
        if (!AutoIndent) return;
        var line = Document.GetLineOfOffset(closerOffset);
        var lineStart = Document.GetLineStart(line);
        var before = Document.GetText(lineStart, closerOffset - lineStart);
        if (before.Length == 0 || before.Trim().Length != 0) return;
        var width = EditorText.IndentWidth(before, TabSize);
        if (width == 0) return;
        var wanted = MatchingIndent(closerOffset, width);
        if (wanted >= width) return;
        var newIndent = InsertSpaces ? new string(' ', wanted) : new string('\t', wanted / TabSize) + new string(' ', wanted % TabSize);
        var caretAfter = _caret - before.Length + newIndent.Length;
        Document.Replace(lineStart, before.Length, newIndent);
        CaretAfterEdit(caretAfter);
    }

    /// <summary>The indentation of the line that has the opening bracket of the closer at <paramref name="closerOffset"/>; otherwise one unit less.</summary>
    private int MatchingIndent(int closerOffset, int currentWidth)
    {
        var match = FindMatchingBracket(closerOffset);
        if (match is { } open)
        {
            var openLine = Document.GetLineOfOffset(open);
            return EditorText.IndentWidth(Document.GetLineText(openLine), TabSize);
        }
        return Math.Max(0, currentWidth - TabSize);
    }

    private void AfterTyping(char ch)
    {
        if (!AutoComplete || _playingMacro) return;
        OnTypedForCompletion(ch);
    }

    private void InsertNewLine()
    {
        if (!CanEdit) return;
        CloseCompletion();
        Edit(() =>
        {
            if (_anchor != _caret)
            {
                var start = SelectionStart;
                Document.Remove(start, SelectionLength);
                SetSelection(start, start, true, false, false);
            }

            var line = CaretLine;
            var lineStart = Document.GetLineStart(line);
            var lineText = Document.GetLineText(line);
            var column = _caret - lineStart;
            var before = lineText[..column];
            var after = lineText[column..];
            var insert = "\n";
            var caretOffset = 1;
            var removeBefore = 0;

            if (AutoIndent)
            {
                var leading = EditorText.LeadingWhitespace(lineText);
                var indent = lineText[..Math.Min(leading, column)];
                var trimmedBefore = before.TrimEnd();
                var last = trimmedBefore.Length > 0 ? trimmedBefore[^1] : '\0';
                var extra = string.Empty;
                var splitBrackets = false;
                if (OpeningBrackets.Contains(last))
                {
                    extra = IndentUnit;
                    var closer = ClosingBrackets[OpeningBrackets.IndexOf(last)];
                    splitBrackets = after.TrimStart().StartsWith(closer);
                }
                else if (last == ':' && IndentsAfterColon && IsCodeAt(lineStart + trimmedBefore.Length - 1))
                {
                    extra = IndentUnit;
                }

                if (before.Length > 0 && before.Trim().Length == 0)
                {
                    removeBefore = before.Length;
                    indent = before;
                    if (leading > column) indent = lineText[..leading];
                }

                if (splitBrackets)
                {
                    insert = "\n" + indent + extra + "\n" + indent;
                    caretOffset = 1 + indent.Length + extra.Length;
                }
                else
                {
                    insert = "\n" + indent + extra;
                    caretOffset = insert.Length;
                }
            }

            var position = _caret;
            if (removeBefore > 0)
            {
                Document.Remove(position - removeBefore, removeBefore);
                position -= removeBefore;
            }
            Document.Insert(position, insert);
            CaretAfterEdit(position + caretOffset);
        });
    }

    private bool IndentsAfterColon => ReferenceEquals(ResolvedLanguage, CodeLanguages.Python) || ReferenceEquals(ResolvedLanguage, CodeLanguages.Yaml);

    // ---------------------------------------------------------------------------------------------------------------- deleting

    public void Backspace()
    {
        if (!CanEdit) return;
        if (_anchor != _caret)
        {
            DeleteSelection();
            return;
        }
        if (_caret == 0) return;
        Edit(() =>
        {
            var caret = _caret;
            var previous = CharAt(caret - 1);
            var next = CharAt(caret);
            var length = 1;
            if (AutoCloseBrackets && ((OpeningBrackets.Contains(previous) && next == ClosingBrackets[OpeningBrackets.IndexOf(previous)]) || (IsQuote(previous) && next == previous)))
            {
                Document.Remove(caret - 1, 2);
                CaretAfterEdit(caret - 1);
                return;
            }

            var lineStart = Document.GetLineStart(Document.GetLineOfOffset(caret));
            if (InsertSpaces && AutoIndent && caret > lineStart && Document.GetText(lineStart, caret - lineStart).All(c => c == ' '))
            {
                var column = caret - lineStart;
                length = column % TabSize == 0 ? TabSize : column % TabSize;
            }
            else if (char.IsLowSurrogate(previous) && char.IsHighSurrogate(CharAt(caret - 2)))
            {
                length = 2;
            }
            Document.Remove(caret - length, length);
            CaretAfterEdit(caret - length);
        }, "back");
    }

    public void DeleteForward()
    {
        if (!CanEdit) return;
        if (_anchor != _caret)
        {
            DeleteSelection();
            return;
        }
        if (_caret >= Document.Length) return;
        Edit(() =>
        {
            var caret = _caret;
            var length = char.IsHighSurrogate(CharAt(caret)) && char.IsLowSurrogate(CharAt(caret + 1)) ? 2 : 1;
            Document.Remove(caret, length);
            CaretAfterEdit(caret);
        }, "del");
    }

    public void DeleteWordBackward()
    {
        if (!CanEdit) return;
        if (_anchor != _caret)
        {
            DeleteSelection();
            return;
        }
        var start = PreviousWordBoundary(_caret);
        if (start == _caret) return;
        Edit(() =>
        {
            Document.Remove(start, _caret - start);
            CaretAfterEdit(start);
        });
    }

    public void DeleteWordForward()
    {
        if (!CanEdit) return;
        if (_anchor != _caret)
        {
            DeleteSelection();
            return;
        }
        var end = NextWordBoundary(_caret);
        if (end == _caret) return;
        Edit(() =>
        {
            Document.Remove(_caret, end - _caret);
            CaretAfterEdit(_caret);
        });
    }

    // ---------------------------------------------------------------------------------------------------------------- words

    private static int CharClass(char ch) => ch switch
    {
        ' ' or '\t' => 0,
        '\n' => 3,
        _ when EditorText.IsWordChar(ch) => 1,
        _ => 2,
    };

    internal int NextWordBoundary(int position)
    {
        var length = Document.Length;
        if (position >= length) return length;
        if (Document[position] == '\n') return position + 1;
        var cls = CharClass(Document[position]);
        while (position < length && CharClass(Document[position]) == cls && cls != 3) position++;
        while (position < length && (Document[position] == ' ' || Document[position] == '\t')) position++;
        return position;
    }

    internal int PreviousWordBoundary(int position)
    {
        if (position <= 0) return 0;
        position--;
        while (position > 0 && (Document[position] == ' ' || Document[position] == '\t')) position--;
        if (Document[position] == '\n') return position;
        var cls = CharClass(Document[position]);
        while (position > 0 && CharClass(Document[position - 1]) == cls && Document[position - 1] != '\n') position--;
        return position;
    }

    /// <summary>The range of the word (or the run of punctuation or spaces) at an offset.</summary>
    internal (int Start, int End) WordRangeAt(int offset)
    {
        var length = Document.Length;
        offset = Math.Clamp(offset, 0, length);
        if (length == 0) return (0, 0);
        var probe = offset < length && Document[offset] != '\n' ? offset : Math.Max(0, offset - 1);
        if (offset < length && !EditorText.IsWordChar(Document[offset]) && offset > 0 && EditorText.IsWordChar(Document[offset - 1])) probe = offset - 1;
        var cls = CharClass(Document[probe]);
        if (cls == 3) return (offset, offset);
        var start = probe;
        var end = probe + 1;
        while (start > 0 && CharClass(Document[start - 1]) == cls) start--;
        while (end < length && CharClass(Document[end]) == cls) end++;
        return (start, end);
    }

    // ---------------------------------------------------------------------------------------------------------------- indentation

    /// <summary>The first and last line a selection touches (a selection that ends at the start of a line does not touch that line).</summary>
    private (int First, int Last) SelectedLines()
    {
        var first = Document.GetLineOfOffset(SelectionStart);
        var last = Document.GetLineOfOffset(SelectionStart + SelectionLength);
        if (last > first && SelectionStart + SelectionLength == Document.GetLineStart(last)) last--;
        return (first, last);
    }

    /// <summary>Tab: indents the selected lines, or inserts spaces up to the next tab stop (or a tab character).</summary>
    public void Indent()
    {
        if (!CanEdit) return;
        if (_anchor != _caret)
        {
            ChangeIndentation(false);
            return;
        }
        Edit(() =>
        {
            if (!InsertSpaces)
            {
                Document.Insert(_caret, "\t");
                CaretAfterEdit(_caret + 1);
                return;
            }
            var line = CaretLine;
            var lineStart = Document.GetLineStart(line);
            var column = EditorText.VisualColumn(Document.GetText(lineStart, _caret - lineStart), _caret - lineStart, TabSize);
            var spaces = new string(' ', TabSize - (column % TabSize));
            Document.Insert(_caret, spaces);
            CaretAfterEdit(_caret + spaces.Length);
        });
    }

    /// <summary>Shift+Tab: removes one level of indentation from the selected lines (or the line of the caret).</summary>
    public void Outdent()
    {
        if (!CanEdit) return;
        ChangeIndentation(true);
    }

    private void ChangeIndentation(bool outdent)
    {
        var (first, last) = SelectedLines();
        var unit = IndentUnit;
        var oldSelection = (Start: SelectionStart, End: SelectionStart + SelectionLength);
        var forward = _caret >= _anchor;
        var hadSelection = _anchor != _caret;
        var caretOld = _caret;
        var deltas = new Dictionary<int, int>();
        Edit(() =>
        {
            for (var line = first; line <= last; line++)
            {
                var start = Document.GetLineStart(line);
                var text = Document.GetLineText(line);
                if (!outdent)
                {
                    if (text.Length == 0 && first != last) continue;
                    Document.Insert(start, unit);
                    deltas[line] = unit.Length;
                }
                else
                {
                    var remove = 0;
                    if (text.StartsWith('\t')) remove = 1;
                    else
                    {
                        while (remove < TabSize && remove < text.Length && text[remove] == ' ') remove++;
                    }
                    if (remove == 0) continue;
                    Document.Remove(start, remove);
                    deltas[line] = -remove;
                }
            }
        });

        // restore the selection around the changed lines
        if (!hadSelection)
        {
            var lineStart = Document.GetLineStart(first);
            var delta = deltas.TryGetValue(first, out var d) ? d : 0;
            CaretAfterEdit(Math.Max(lineStart, caretOld + delta));
            return;
        }
        var firstDelta = deltas.TryGetValue(first, out var fd) ? fd : 0;
        var totalDelta = deltas.Values.Sum();
        var newStart = oldSelection.Start;
        var firstLineStart = Document.GetLineStart(first);
        if (oldSelection.Start > firstLineStart) newStart = Math.Max(firstLineStart, oldSelection.Start + firstDelta);
        var newEnd = oldSelection.End + totalDelta;
        newEnd = Math.Clamp(newEnd, newStart, Document.Length);
        if (forward) SetSelection(newStart, newEnd, true, true, false);
        else SetSelection(newEnd, newStart, true, true, false);
    }

    // ---------------------------------------------------------------------------------------------------------------- comments

    /// <summary>Comments the selected lines, or uncomments them when they all are commented.</summary>
    public void ToggleLineComment()
    {
        if (!CanEdit) return;
        var prefix = EditorSyntax.LineComment(ResolvedLanguage);
        if (prefix == null)
        {
            ToggleBlockComment();
            return;
        }
        var (first, last) = SelectedLines();
        var oldStart = SelectionStart;
        var oldEnd = SelectionStart + SelectionLength;
        var texts = Enumerable.Range(first, last - first + 1).Select(l => Document.GetLineText(l)).ToList();
        var nonEmpty = texts.Where(t => t.Trim().Length > 0).ToList();
        if (nonEmpty.Count == 0) return;
        var allCommented = nonEmpty.All(t => t.TrimStart().StartsWith(prefix, StringComparison.Ordinal));
        var minIndent = nonEmpty.Min(t => EditorText.LeadingWhitespace(t));
        var deltas = new Dictionary<int, int>();
        Edit(() =>
        {
            for (var i = 0; i < texts.Count; i++)
            {
                var line = first + i;
                var text = texts[i];
                if (text.Trim().Length == 0) continue;
                var start = Document.GetLineStart(line);
                if (allCommented)
                {
                    var at = start + EditorText.LeadingWhitespace(text);
                    var length = prefix.Length + (CharAt(at + prefix.Length) == ' ' ? 1 : 0);
                    Document.Remove(at, length);
                    deltas[line] = -length;
                }
                else
                {
                    Document.Insert(start + minIndent, prefix + " ");
                    deltas[line] = prefix.Length + 1;
                }
            }
        });
        RestoreSelectionAfterLineEdit(first, oldStart, oldEnd, deltas);
    }

    private void RestoreSelectionAfterLineEdit(int first, int oldStart, int oldEnd, Dictionary<int, int> deltas)
    {
        var forward = _caret >= _anchor || oldStart == oldEnd;
        int Map(int position)
        {
            var result = position;
            foreach (var (line, delta) in deltas)
            {
                var lineStart = LineStartBefore(line, deltas);
                if (position > lineStart) result += delta;
            }
            return Math.Clamp(result, 0, Document.Length);
        }
        var start = Map(oldStart);
        var end = Map(oldEnd);
        if (forward) SetSelection(start, end, true, true, false);
        else SetSelection(end, start, true, true, false);
    }

    /// <summary>The start of a line as it was before the edits (the edits only touched the lines in <paramref name="deltas"/>, so earlier lines have shifted).</summary>
    private int LineStartBefore(int line, Dictionary<int, int> deltas)
    {
        var start = Document.GetLineStart(line);
        foreach (var (other, delta) in deltas)
        {
            if (other < line) start -= delta;
        }
        return start;
    }

    /// <summary>Wraps the selection (or the line) in the block comment of the language, or removes it.</summary>
    public void ToggleBlockComment()
    {
        if (!CanEdit) return;
        var comments = ResolvedLanguage.BlockComments;
        if (comments.Length == 0) return;
        var (open, close) = comments[0];
        Edit(() =>
        {
            var start = SelectionStart;
            var end = SelectionStart + SelectionLength;
            if (start == end)
            {
                var line = CaretLine;
                var lineStart = Document.GetLineStart(line);
                var text = Document.GetLineText(line);
                start = lineStart + EditorText.LeadingWhitespace(text);
                end = lineStart + text.TrimEnd().Length;
                if (end <= start) return;
            }
            var selected = Document.GetText(start, end - start);
            if (selected.StartsWith(open, StringComparison.Ordinal) && selected.EndsWith(close, StringComparison.Ordinal) && selected.Length >= open.Length + close.Length)
            {
                var inner = selected.Substring(open.Length, selected.Length - open.Length - close.Length);
                var trimmed = inner.StartsWith(' ') ? inner[1..] : inner;
                if (trimmed.EndsWith(' ')) trimmed = trimmed[..^1];
                Document.Replace(start, selected.Length, trimmed);
                SetSelection(start, start + trimmed.Length, true, true, false);
            }
            else
            {
                var wrapped = open + " " + selected + " " + close;
                Document.Replace(start, selected.Length, wrapped);
                SetSelection(start, start + wrapped.Length, true, true, false);
            }
        });
    }

    // ---------------------------------------------------------------------------------------------------------------- line commands

    /// <summary>Moves the selected lines up or down by one line.</summary>
    public void MoveLines(bool down)
    {
        if (!CanEdit) return;
        var (first, last) = SelectedLines();
        if (down ? last >= Document.LineCount : first <= 1) return;
        var oldStart = SelectionStart;
        var oldEnd = SelectionStart + SelectionLength;
        var forward = _caret >= _anchor;
        Edit(() =>
        {
            var blockStart = Document.GetLineStart(first);
            var blockEnd = Document.GetLineEnd(last);
            var block = Document.GetText(blockStart, blockEnd - blockStart);
            int shift;
            if (down)
            {
                var neighborEnd = Document.GetLineEnd(last + 1);
                var neighbor = Document.GetText(blockEnd + 1, neighborEnd - blockEnd - 1);
                Document.Replace(blockStart, neighborEnd - blockStart, neighbor + "\n" + block);
                shift = neighbor.Length + 1;
            }
            else
            {
                var neighborStart = Document.GetLineStart(first - 1);
                var neighbor = Document.GetText(neighborStart, blockStart - 1 - neighborStart);
                Document.Replace(neighborStart, blockEnd - neighborStart, block + "\n" + neighbor);
                shift = -(neighbor.Length + 1);
            }
            if (forward) SetSelection(oldStart + shift, oldEnd + shift, true, true, false);
            else SetSelection(oldEnd + shift, oldStart + shift, true, true, false);
        });
    }

    /// <summary>Copies the selected lines above or below themselves; the selection moves to the copy.</summary>
    public void DuplicateLines(bool down)
    {
        if (!CanEdit) return;
        var (first, last) = SelectedLines();
        var oldStart = SelectionStart;
        var oldEnd = SelectionStart + SelectionLength;
        var forward = _caret >= _anchor;
        Edit(() =>
        {
            var blockStart = Document.GetLineStart(first);
            var blockEnd = Document.GetLineEnd(last);
            var block = Document.GetText(blockStart, blockEnd - blockStart);
            int shift;
            if (down)
            {
                Document.Insert(blockEnd, "\n" + block);
                shift = block.Length + 1;
            }
            else
            {
                Document.Insert(blockStart, block + "\n");
                shift = 0;
            }
            if (forward) SetSelection(oldStart + shift, oldEnd + shift, true, true, false);
            else SetSelection(oldEnd + shift, oldStart + shift, true, true, false);
        });
    }

    /// <summary>Deletes the selected lines (the line of the caret when nothing is selected).</summary>
    public void DeleteLines()
    {
        if (!CanEdit) return;
        var (first, last) = SelectedLines();
        Edit(() =>
        {
            var start = Document.GetLineStart(first);
            var end = Document.GetLineEnd(last);
            if (last < Document.LineCount) end++;
            else if (first > 1) start--;
            Document.Remove(start, end - start);
            var line = Math.Min(first, Document.LineCount);
            CaretAfterEdit(Document.GetLineStart(line));
        });
    }

    /// <summary>Starts a new line below (or above) the current one, indented like it, and moves there.</summary>
    public void InsertLine(bool below)
    {
        if (!CanEdit) return;
        Edit(() =>
        {
            var line = CaretLine;
            var text = Document.GetLineText(line);
            var indent = AutoIndent ? text[..EditorText.LeadingWhitespace(text)] : string.Empty;
            var trimmed = text.TrimEnd();
            if (AutoIndent && below && trimmed.Length > 0 && (OpeningBrackets.Contains(trimmed[^1]) || (trimmed[^1] == ':' && IndentsAfterColon))) indent += IndentUnit;
            if (below)
            {
                var end = Document.GetLineEnd(line);
                Document.Insert(end, "\n" + indent);
                CaretAfterEdit(end + 1 + indent.Length);
            }
            else
            {
                var start = Document.GetLineStart(line);
                Document.Insert(start, indent + "\n");
                CaretAfterEdit(start + indent.Length);
            }
        });
    }

    /// <summary>Joins the line with the next one.</summary>
    public void JoinLines()
    {
        if (!CanEdit) return;
        var (first, last) = SelectedLines();
        if (last == first) last = first + 1;
        if (last > Document.LineCount) return;
        Edit(() =>
        {
            var position = 0;
            for (var line = last - 1; line >= first; line--)
            {
                var end = Document.GetLineEnd(line);
                var next = Document.GetLineText(line + 1);
                var leading = EditorText.LeadingWhitespace(next);
                var current = Document.GetLineText(line);
                var glue = current.Length > 0 && !char.IsWhiteSpace(current[^1]) && leading < next.Length ? " " : string.Empty;
                Document.Replace(end, 1 + leading, glue);
                position = end;
            }
            CaretAfterEdit(position);
        });
    }

    /// <summary>Selects the line of the caret; again, the next line too.</summary>
    public void SelectLine()
    {
        var (first, last) = SelectedLines();
        var start = Document.GetLineStart(first);
        var end = last < Document.LineCount ? Document.GetLineStart(last + 1) : Document.Length;
        if (SelectionStart == start && SelectionStart + SelectionLength == end && end < Document.Length)
        {
            end = last + 1 < Document.LineCount ? Document.GetLineStart(last + 2) : Document.Length;
        }
        SetSelection(start, end);
    }

    /// <summary>Removes the spaces and tabs at the end of every line.</summary>
    public void TrimTrailingWhitespace()
    {
        if (!CanEdit) return;
        Edit(() =>
        {
            var caret = _caret;
            for (var line = Document.LineCount; line >= 1; line--)
            {
                var text = Document.GetLineText(line);
                var trimmed = text.TrimEnd(' ', '\t');
                if (trimmed.Length == text.Length) continue;
                var start = Document.GetLineStart(line);
                Document.Remove(start + trimmed.Length, text.Length - trimmed.Length);
            }
            CaretAfterEdit(Math.Min(caret, Document.Length));
        });
    }

    /// <summary>Changes the case of the selected text.</summary>
    public void ConvertCase(bool upper)
    {
        if (!CanEdit || _anchor == _caret) return;
        Edit(() =>
        {
            var start = SelectionStart;
            var text = SelectedText;
            var converted = upper ? text.ToUpperInvariant() : text.ToLowerInvariant();
            if (converted == text) return;
            var anchor = _anchor;
            var caret = _caret;
            Document.Replace(start, text.Length, converted);
            SetSelection(anchor, caret, true, false, false);
        });
    }

    /// <summary>Replaces each tab in the leading whitespace of every line by spaces, or the other way round.</summary>
    public void ConvertIndentation(bool toSpaces)
    {
        if (!CanEdit) return;
        Edit(() =>
        {
            var caret = _caret;
            for (var line = Document.LineCount; line >= 1; line--)
            {
                var text = Document.GetLineText(line);
                var leading = EditorText.LeadingWhitespace(text);
                if (leading == 0) continue;
                var width = EditorText.IndentWidth(text, TabSize);
                var replacement = toSpaces ? new string(' ', width) : new string('\t', width / TabSize) + new string(' ', width % TabSize);
                if (replacement == text[..leading]) continue;
                Document.Replace(Document.GetLineStart(line), leading, replacement);
            }
            CaretAfterEdit(Math.Min(caret, Document.Length));
        });
    }

    // ---------------------------------------------------------------------------------------------------------------- bracket matching

    private bool IsCodeAt(int offset)
    {
        var kind = TokenKindAt(offset);
        return kind != CodeTokenKind.String && kind != CodeTokenKind.Comment;
    }

    internal CodeTokenKind TokenKindAt(int offset)
    {
        var tokens = _tokens;
        var low = 0;
        var high = tokens.Count - 1;
        var found = -1;
        while (low <= high)
        {
            var mid = (low + high) >> 1;
            if (tokens[mid].Start <= offset)
            {
                found = mid;
                low = mid + 1;
            }
            else
            {
                high = mid - 1;
            }
        }
        if (found >= 0 && offset < tokens[found].Start + tokens[found].Length) return tokens[found].Kind;
        return CodeTokenKind.Plain;
    }

    /// <summary>The offset of the bracket that matches the one at <paramref name="offset"/>, or null.</summary>
    public int? FindMatchingBracket(int offset)
    {
        if (offset < 0 || offset >= Document.Length) return null;
        var ch = Document[offset];
        var openIndex = OpeningBrackets.IndexOf(ch);
        var closeIndex = ClosingBrackets.IndexOf(ch);
        if (openIndex < 0 && closeIndex < 0) return null;
        var startsInCode = IsCodeAt(offset);
        var step = openIndex >= 0 ? 1 : -1;
        var open = openIndex >= 0 ? ch : OpeningBrackets[closeIndex];
        var close = openIndex >= 0 ? ClosingBrackets[openIndex] : ch;
        var depth = 0;
        var limit = Math.Min(Document.Length, 200_000);
        var travelled = 0;
        for (var i = offset; i >= 0 && i < Document.Length && travelled < limit; i += step, travelled++)
        {
            var c = Document[i];
            if (c != open && c != close) continue;
            if (IsCodeAt(i) != startsInCode) continue;
            depth += c == open ? 1 : -1;
            if (depth == 0) return i;
        }
        return null;
    }

    private void UpdateBracketMatch()
    {
        var previous = _bracketPair;
        _bracketPair = null;
        if (HighlightMatchingBrackets && _anchor == _caret && Document.Length > 0)
        {
            foreach (var position in new[] { _caret, _caret - 1 })
            {
                if (position < 0 || position >= Document.Length) continue;
                if (OpeningBrackets.IndexOf(Document[position]) < 0 && ClosingBrackets.IndexOf(Document[position]) < 0) continue;
                if (FindMatchingBracket(position) is { } match)
                {
                    _bracketPair = (position, match);
                    break;
                }
            }
        }
        if (previous != _bracketPair) InvalidateAll();
    }

    /// <summary>Moves the caret to the bracket that matches the one at the caret.</summary>
    public void GoToMatchingBracket(bool select = false)
    {
        foreach (var position in new[] { _caret, _caret - 1 })
        {
            if (position < 0 || position >= Document.Length) continue;
            if (FindMatchingBracket(position) is { } match)
            {
                var target = match > position ? match + 1 : match;
                SetSelection(select ? _anchor : target, target);
                return;
            }
        }
    }
}
