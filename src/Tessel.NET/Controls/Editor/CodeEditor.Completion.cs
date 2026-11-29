using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Tessel.NET.Controls;

/// <summary>What one row of the completion list shows.</summary>
public sealed class CompletionRow
{
    internal CompletionRow(CompletionItem item, string letter, Brush brush, int score)
    {
        Item = item;
        Letter = letter;
        KindBrush = brush;
        Score = score;
    }

    public CompletionItem Item { get; }

    public string Text => Item.Text;

    public string? Detail => Item.Detail;

    public string Letter { get; }

    public Brush KindBrush { get; }

    internal int Score { get; }
}

[TemplatePart(Name = "PART_CompletionPopup", Type = typeof(Popup))]
[TemplatePart(Name = "PART_CompletionList", Type = typeof(ListBox))]
[TemplatePart(Name = "PART_CompletionDoc", Type = typeof(TextBlock))]
[TemplatePart(Name = "PART_HoverPopup", Type = typeof(Popup))]
[TemplatePart(Name = "PART_HoverText", Type = typeof(TextBlock))]
[TemplatePart(Name = "PART_HoverAccent", Type = typeof(Border))]
[TemplatePart(Name = "PART_ErrorStrip", Type = typeof(Border))]
public partial class CodeEditor
{
    private const int VisibleCompletionRows = 9;
    private const int RowHeight = 24;

    private Popup? _completionPopup;
    private ListBox? _completionList;
    private TextBlock? _completionDoc;
    private List<CompletionItem> _completionItems = [];
    private int _completionPrefixStart;
    private char? _completionTrigger;
    private bool _completionManual;
    private bool _completionAccepting;

    private void ApplyCompletionParts()
    {
        if (_completionList != null) _completionList.PreviewMouseLeftButtonUp -= OnCompletionClick;
        if (_completionList != null) _completionList.SelectionChanged -= OnCompletionSelectionChanged;
        _completionPopup = GetTemplateChild("PART_CompletionPopup") as Popup;
        _completionList = GetTemplateChild("PART_CompletionList") as ListBox;
        _completionDoc = GetTemplateChild("PART_CompletionDoc") as TextBlock;
        if (_completionList != null)
        {
            _completionList.PreviewMouseLeftButtonUp += OnCompletionClick;
            _completionList.SelectionChanged += OnCompletionSelectionChanged;
        }
        ApplyHoverParts();
    }

    internal bool IsCompletionOpen => _completionPopup?.IsOpen == true;

    private Brush KindBrush(CompletionKind kind)
    {
        var colors = ActualColors;
        return (kind switch
        {
            CompletionKind.Keyword => colors.Keyword,
            CompletionKind.Type => colors.Type,
            CompletionKind.Function => colors.Function,
            CompletionKind.Constant => colors.Constant,
            CompletionKind.Property => colors.Property,
            CompletionKind.Variable => colors.Variable,
            CompletionKind.Snippet => colors.Attribute,
            _ => null,
        }) ?? LineNumberBrush ?? Brushes.Gray;
    }

    private static string KindLetter(CompletionKind kind) => kind switch
    {
        CompletionKind.Keyword => "K",
        CompletionKind.Type => "T",
        CompletionKind.Function => "f",
        CompletionKind.Constant => "C",
        CompletionKind.Property => "p",
        CompletionKind.Variable => "v",
        CompletionKind.Snippet => "S",
        _ => "a",
    };

    private int WordStartBefore(int offset)
    {
        var start = offset;
        while (start > 0 && EditorText.IsWordChar(Document[start - 1])) start--;
        return start;
    }

    internal void OnTypedForCompletion(char ch)
    {
        if (CompletionProvider == null || _completionPopup == null) return;
        if (_anchor != _caret) return;
        if (IsCompletionOpen)
        {
            if (!EditorText.IsWordChar(ch)) CloseCompletion();
            return;
        }
        var isTrigger = CompletionProvider.TriggerCharacters.Contains(ch);
        if (!isTrigger && !EditorText.IsWordChar(ch)) return;
        if (!isTrigger && char.IsDigit(ch) && WordStartBefore(_caret) == _caret - 1) return;
        var kind = TokenKindAt(Math.Max(0, _caret - 1));
        if (kind is CodeTokenKind.Comment or CodeTokenKind.String && !isTrigger) return;
        OpenCompletion(isTrigger ? ch : null, false);
    }

    internal void OnCaretMovedForCompletion()
    {
        if (!IsCompletionOpen || _completionAccepting) return;
        if (_anchor != _caret || _caret < _completionPrefixStart)
        {
            CloseCompletion();
            return;
        }
        for (var i = _completionPrefixStart; i < _caret; i++)
        {
            if (!EditorText.IsWordChar(Document[i]))
            {
                CloseCompletion();
                return;
            }
        }
        FilterCompletion();
    }

    /// <summary>Opens the completion list at the caret (Ctrl+Space).</summary>
    public void TriggerCompletion() => OpenCompletion(null, true);

    private void OpenCompletion(char? trigger, bool manual)
    {
        if (CompletionProvider == null || _completionPopup == null || _completionList == null || !CanEdit) return;
        _completionPrefixStart = WordStartBefore(_caret);
        _completionTrigger = trigger;
        _completionManual = manual;
        var context = new CompletionContext(this, _caret, _completionPrefixStart, trigger, manual);
        IReadOnlyList<CompletionItem> items;
        try
        {
            items = CompletionProvider.GetCompletions(context);
        }
        catch (Exception)
        {
            items = [];
        }
        _completionItems = items.ToList();
        if (_completionItems.Count == 0)
        {
            CloseCompletion();
            return;
        }
        FilterCompletion();
    }

    private static int Score(string label, string prefix)
    {
        if (prefix.Length == 0) return 100;
        if (label.StartsWith(prefix, StringComparison.Ordinal)) return 0;
        if (label.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return 1;
        var index = label.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
        if (index >= 0) return 10 + Math.Min(index, 20);
        var position = 0;
        foreach (var ch in prefix)
        {
            position = label.IndexOf(ch.ToString(), position, StringComparison.OrdinalIgnoreCase);
            if (position < 0) return -1;
            position++;
        }
        return 40 + Math.Min(label.Length, 40);
    }

    private void FilterCompletion()
    {
        if (_completionList == null || _completionPopup == null) return;
        var prefix = Document.GetText(_completionPrefixStart, Math.Max(0, _caret - _completionPrefixStart));
        var rows = new List<CompletionRow>();
        foreach (var item in _completionItems)
        {
            var score = Score(item.Text, prefix);
            if (score < 0) continue;
            if (prefix.Length > 0 && string.Equals(item.Text, prefix, StringComparison.Ordinal) && item.InsertText == null) continue;
            rows.Add(new CompletionRow(item, KindLetter(item.Kind), KindBrush(item.Kind), score));
        }
        if (rows.Count == 0 || (prefix.Length == 0 && !_completionManual && _completionTrigger == null))
        {
            CloseCompletion();
            return;
        }
        rows = rows.OrderBy(r => r.Score).ThenBy(r => r.Item.SortText ?? r.Item.Text, StringComparer.OrdinalIgnoreCase).Take(300).ToList();

        _completionList.ItemsSource = rows;
        _completionList.SelectedIndex = 0;
        _completionList.ScrollIntoView(rows[0]);
        _completionList.Height = Math.Min(rows.Count, VisibleCompletionRows) * RowHeight + 2;
        PositionCompletionPopup();
        if (!_completionPopup.IsOpen) _completionPopup.IsOpen = true;
        UpdateCompletionDoc();
    }

    private void PositionCompletionPopup()
    {
        if (_completionPopup == null || _view == null || _completionList == null) return;
        var start = Math.Min(_completionPrefixStart, _caret);
        var (x, y) = ContentPoint(start);
        var viewX = x - _horizontalOffset;
        var viewY = y - _verticalOffset;
        var height = _completionList.Height + 8 + (_completionDoc?.Text.Length > 0 ? 40 : 0);
        _completionPopup.PlacementTarget = _view;
        _completionPopup.Placement = PlacementMode.Relative;
        _completionPopup.HorizontalOffset = Math.Max(0, viewX - 28);
        _completionPopup.VerticalOffset = viewY + LineHeight + height > _viewportHeight && viewY - height > 0 ? viewY - height - 2 : viewY + LineHeight + 1;
    }

    private void UpdateCompletionDoc()
    {
        if (_completionDoc == null) return;
        var text = (_completionList?.SelectedItem as CompletionRow)?.Item.Documentation;
        _completionDoc.Text = text ?? string.Empty;
        _completionDoc.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnCompletionSelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateCompletionDoc();

    private void OnCompletionClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source) return;
        var container = ItemsControl.ContainerFromElement(_completionList, source) as ListBoxItem;
        if (container?.DataContext is not CompletionRow row) return;
        _completionList!.SelectedItem = row;
        AcceptCompletion();
        e.Handled = true;
    }

    internal void CloseCompletion()
    {
        if (_completionPopup is { IsOpen: true }) _completionPopup.IsOpen = false;
    }

    internal bool HandleCompletionKey(Key key, ModifierKeys modifiers)
    {
        if (_completionList == null) return false;
        var count = _completionList.Items.Count;
        switch (key)
        {
            case Key.Down when modifiers == ModifierKeys.None:
                MoveCompletion(1, count);
                return true;
            case Key.Up when modifiers == ModifierKeys.None:
                MoveCompletion(-1, count);
                return true;
            case Key.PageDown:
                MoveCompletion(VisibleCompletionRows - 1, count, false);
                return true;
            case Key.PageUp:
                MoveCompletion(-(VisibleCompletionRows - 1), count, false);
                return true;
            case Key.Enter or Key.Tab when modifiers == ModifierKeys.None:
                AcceptCompletion();
                return true;
            case Key.Escape:
                CloseCompletion();
                return true;
            case Key.Space when modifiers == ModifierKeys.Control:
                FilterCompletion();
                return true;
        }
        return false;
    }

    private void MoveCompletion(int step, int count, bool wrap = true)
    {
        if (_completionList == null || count == 0) return;
        var index = _completionList.SelectedIndex + step;
        if (wrap) index = (index % count + count) % count;
        else index = Math.Clamp(index, 0, count - 1);
        _completionList.SelectedIndex = index;
        _completionList.ScrollIntoView(_completionList.SelectedItem);
    }

    /// <summary>Inserts the selected suggestion in place of the word before the caret.</summary>
    public void AcceptCompletion()
    {
        if (_completionList?.SelectedItem is not CompletionRow row || !CanEdit)
        {
            CloseCompletion();
            return;
        }
        _completionAccepting = true;
        try
        {
            var item = row.Item;
            var text = TextDocument.Normalize(item.InsertText ?? item.Text);
            var line = CaretLine;
            var lineText = Document.GetLineText(line);
            var indent = lineText[..EditorText.LeadingWhitespace(lineText)];
            text = text.Replace("\n", "\n" + indent);
            var caretInText = text.IndexOf("$0", StringComparison.Ordinal);
            if (caretInText >= 0) text = text.Remove(caretInText, 2);
            else caretInText = text.Length;

            var start = _completionPrefixStart;
            var end = _caret;
            RecordCompletion(end - start, text);
            Edit(() =>
            {
                Document.Replace(start, end - start, text);
                CaretAfterEdit(start + caretInText);
            });
        }
        finally
        {
            _completionAccepting = false;
            CloseCompletion();
        }
    }
}
