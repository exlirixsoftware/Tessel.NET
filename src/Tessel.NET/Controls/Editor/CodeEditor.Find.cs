using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace Tessel.NET.Controls;

[TemplatePart(Name = "PART_FindPanel", Type = typeof(FrameworkElement))]
[TemplatePart(Name = "PART_FindBox", Type = typeof(TextBox))]
[TemplatePart(Name = "PART_ReplaceBox", Type = typeof(TextBox))]
[TemplatePart(Name = "PART_ReplaceRow", Type = typeof(FrameworkElement))]
[TemplatePart(Name = "PART_ToggleReplace", Type = typeof(ToggleButton))]
[TemplatePart(Name = "PART_MatchCase", Type = typeof(ToggleButton))]
[TemplatePart(Name = "PART_WholeWord", Type = typeof(ToggleButton))]
[TemplatePart(Name = "PART_UseRegex", Type = typeof(ToggleButton))]
[TemplatePart(Name = "PART_FindPrev", Type = typeof(ButtonBase))]
[TemplatePart(Name = "PART_FindNext", Type = typeof(ButtonBase))]
[TemplatePart(Name = "PART_FindClose", Type = typeof(ButtonBase))]
[TemplatePart(Name = "PART_ReplaceOne", Type = typeof(ButtonBase))]
[TemplatePart(Name = "PART_ReplaceAll", Type = typeof(ButtonBase))]
[TemplatePart(Name = "PART_FindStatus", Type = typeof(TextBlock))]
[TemplatePart(Name = "PART_GoToPanel", Type = typeof(FrameworkElement))]
[TemplatePart(Name = "PART_GoToBox", Type = typeof(TextBox))]
[TemplatePart(Name = "PART_GoToHint", Type = typeof(TextBlock))]
public partial class CodeEditor
{
    private const int MaxMatches = 20_000;

    private readonly List<(int Start, int Length)> _matches = [];
    private readonly DispatcherTimer _findTimer = new() { Interval = TimeSpan.FromMilliseconds(160) };
    private int _currentMatch = -1;
    private string _findText = string.Empty;
    private string _replaceText = string.Empty;
    private bool _findMatchCase;
    private bool _findWholeWord;
    private bool _findUseRegex;
    private bool _findInvalid;
    private bool _updatingFindUi;

    private FrameworkElement? _findPanel;
    private TextBox? _findBox;
    private TextBox? _replaceBox;
    private FrameworkElement? _replaceRow;
    private ToggleButton? _toggleReplace;
    private ToggleButton? _matchCaseToggle;
    private ToggleButton? _wholeWordToggle;
    private ToggleButton? _regexToggle;
    private TextBlock? _findStatus;
    private FrameworkElement? _goToPanel;
    private TextBox? _goToBox;
    private TextBlock? _goToHint;

    private void InitializeFind()
    {
        _findTimer.Tick += (_, _) =>
        {
            _findTimer.Stop();
            RunFind(false);
        };
    }

    // ---------------------------------------------------------------------------------------------------------------- options

    public string FindText
    {
        get => _findText;
        set
        {
            _findText = value ?? string.Empty;
            if (_findBox != null && _findBox.Text != _findText) _findBox.Text = _findText;
            RunFind(false);
        }
    }

    public string ReplaceText
    {
        get => _replaceText;
        set
        {
            _replaceText = value ?? string.Empty;
            if (_replaceBox != null && _replaceBox.Text != _replaceText) _replaceBox.Text = _replaceText;
        }
    }

    public bool FindMatchCase
    {
        get => _findMatchCase;
        set
        {
            _findMatchCase = value;
            SyncToggles();
            RunFind(false);
        }
    }

    public bool FindWholeWord
    {
        get => _findWholeWord;
        set
        {
            _findWholeWord = value;
            SyncToggles();
            RunFind(false);
        }
    }

    public bool FindUseRegex
    {
        get => _findUseRegex;
        set
        {
            _findUseRegex = value;
            SyncToggles();
            RunFind(false);
        }
    }

    public bool IsFindOpen => _findPanel?.Visibility == Visibility.Visible;

    public bool IsGoToOpen => _goToPanel?.Visibility == Visibility.Visible;

    /// <summary>How many matches of <see cref="FindText"/> there are (while the find panel is open).</summary>
    public int FindMatchCount => _matches.Count;

    /// <summary>The matches that are highlighted: start and length.</summary>
    internal IReadOnlyList<(int Start, int Length)> Matches => _matches;

    internal int CurrentMatchIndex => _currentMatch;

    private void SyncToggles()
    {
        _updatingFindUi = true;
        if (_matchCaseToggle != null) _matchCaseToggle.IsChecked = _findMatchCase;
        if (_wholeWordToggle != null) _wholeWordToggle.IsChecked = _findWholeWord;
        if (_regexToggle != null) _regexToggle.IsChecked = _findUseRegex;
        _updatingFindUi = false;
    }

    // ---------------------------------------------------------------------------------------------------------------- template parts

    private void ApplyTemplateParts()
    {
        DetachFindParts();
        ApplyCompletionParts();
        _findPanel = GetTemplateChild("PART_FindPanel") as FrameworkElement;
        _findBox = GetTemplateChild("PART_FindBox") as TextBox;
        _replaceBox = GetTemplateChild("PART_ReplaceBox") as TextBox;
        _replaceRow = GetTemplateChild("PART_ReplaceRow") as FrameworkElement;
        _toggleReplace = GetTemplateChild("PART_ToggleReplace") as ToggleButton;
        _matchCaseToggle = GetTemplateChild("PART_MatchCase") as ToggleButton;
        _wholeWordToggle = GetTemplateChild("PART_WholeWord") as ToggleButton;
        _regexToggle = GetTemplateChild("PART_UseRegex") as ToggleButton;
        _findStatus = GetTemplateChild("PART_FindStatus") as TextBlock;
        _goToPanel = GetTemplateChild("PART_GoToPanel") as FrameworkElement;
        _goToBox = GetTemplateChild("PART_GoToBox") as TextBox;
        _goToHint = GetTemplateChild("PART_GoToHint") as TextBlock;

        if (_findPanel != null) _findPanel.Visibility = Visibility.Collapsed;
        if (_goToPanel != null) _goToPanel.Visibility = Visibility.Collapsed;
        if (_replaceRow != null) _replaceRow.Visibility = Visibility.Collapsed;

        if (_findBox != null)
        {
            _findBox.Text = _findText;
            _findBox.TextChanged += OnFindBoxChanged;
            _findBox.PreviewKeyDown += OnFindKeyDown;
        }
        if (_replaceBox != null)
        {
            _replaceBox.Text = _replaceText;
            _replaceBox.TextChanged += (_, _) => _replaceText = _replaceBox!.Text;
            _replaceBox.PreviewKeyDown += OnReplaceKeyDown;
        }
        if (_toggleReplace != null)
        {
            _toggleReplace.Checked += (_, _) => SetReplaceVisible(true);
            _toggleReplace.Unchecked += (_, _) => SetReplaceVisible(false);
        }
        HookToggle(_matchCaseToggle, v => _findMatchCase = v);
        HookToggle(_wholeWordToggle, v => _findWholeWord = v);
        HookToggle(_regexToggle, v => _findUseRegex = v);
        HookButton("PART_FindPrev", () => ExecuteCommand("FindPrevious"));
        HookButton("PART_FindNext", () => ExecuteCommand("FindNext"));
        HookButton("PART_FindClose", HideFind);
        HookButton("PART_ReplaceOne", () => ExecuteCommand("ReplaceCurrent"));
        HookButton("PART_ReplaceAll", () => ExecuteCommand("ReplaceAll"));
        if (_goToBox != null)
        {
            _goToBox.PreviewKeyDown += OnGoToKeyDown;
            _goToBox.LostKeyboardFocus += (_, _) =>
            {
                if (IsGoToOpen && !_goToBox.IsKeyboardFocusWithin) HideGoTo(false);
            };
        }
        SyncToggles();
    }

    private void DetachFindParts()
    {
        if (_findBox != null)
        {
            _findBox.TextChanged -= OnFindBoxChanged;
            _findBox.PreviewKeyDown -= OnFindKeyDown;
        }
        if (_replaceBox != null) _replaceBox.PreviewKeyDown -= OnReplaceKeyDown;
        if (_goToBox != null) _goToBox.PreviewKeyDown -= OnGoToKeyDown;
    }

    private void HookToggle(ToggleButton? toggle, Action<bool> set)
    {
        if (toggle == null) return;
        void Changed(object? s, RoutedEventArgs e)
        {
            if (_updatingFindUi) return;
            set(toggle.IsChecked == true);
            RunFind(true);
        }
        toggle.Checked += Changed;
        toggle.Unchecked += Changed;
    }

    private void HookButton(string name, Action action)
    {
        if (GetTemplateChild(name) is ButtonBase button) button.Click += (_, _) => action();
    }

    private void SetReplaceVisible(bool visible)
    {
        if (_replaceRow != null) _replaceRow.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnFindBoxChanged(object sender, TextChangedEventArgs e)
    {
        _findText = _findBox!.Text;
        RunFind(true);
    }

    private void OnFindKeyDown(object sender, KeyEventArgs e)
    {
        var shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        switch (e.Key)
        {
            case Key.Enter:
                ExecuteCommand(shift ? "FindPrevious" : "FindNext");
                e.Handled = true;
                break;
            case Key.Escape:
                HideFind();
                e.Handled = true;
                break;
            case Key.F3:
                ExecuteCommand(shift ? "FindPrevious" : "FindNext");
                e.Handled = true;
                break;
            case Key.H when Keyboard.Modifiers == ModifierKeys.Control:
                ShowFind(true);
                e.Handled = true;
                break;
            case Key.F when Keyboard.Modifiers == ModifierKeys.Control:
                ShowFind(false);
                e.Handled = true;
                break;
        }
    }

    private void OnReplaceKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ExecuteCommand("ReplaceCurrent");
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            HideFind();
            e.Handled = true;
        }
    }

    // ---------------------------------------------------------------------------------------------------------------- show and hide

    /// <summary>Opens the find panel (with the replace row when <paramref name="replace"/> is true) and takes the selected text as the search text.</summary>
    public void ShowFind(bool replace = false)
    {
        ApplyTemplate();
        HideGoTo(false);
        if (_findPanel == null) return;
        _findPanel.Visibility = Visibility.Visible;
        var selected = SelectedText;
        if (selected.Length > 0 && selected.Length <= 200 && !selected.Contains('\n')) FindText = selected;
        if (_toggleReplace != null) _toggleReplace.IsChecked = replace || _replaceRow?.Visibility == Visibility.Visible;
        else SetReplaceVisible(replace);
        RunFind(true);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            var box = replace && _findText.Length > 0 && _replaceBox != null ? _replaceBox : _findBox;
            box?.Focus();
            box?.SelectAll();
        }));
    }

    /// <summary>Closes the find panel and puts the focus back into the text.</summary>
    public void HideFind()
    {
        if (_findPanel == null || _findPanel.Visibility != Visibility.Visible) return;
        _findPanel.Visibility = Visibility.Collapsed;
        _matches.Clear();
        _currentMatch = -1;
        InvalidateAll();
        FocusEditor();
    }

    /// <summary>Opens the go to line box.</summary>
    public void ShowGoTo()
    {
        ApplyTemplate();
        if (_goToPanel == null || _goToBox == null) return;
        _goToPanel.Visibility = Visibility.Visible;
        if (_goToHint != null) _goToHint.Text = $"Line 1 to {Document.LineCount}  (now {CaretLine}). Use line:column to give a column.";
        _goToBox.Text = string.Empty;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => _goToBox.Focus()));
    }

    public void HideGoTo() => HideGoTo(true);

    private void HideGoTo(bool focusEditor)
    {
        if (_goToPanel == null || _goToPanel.Visibility != Visibility.Visible) return;
        _goToPanel.Visibility = Visibility.Collapsed;
        if (focusEditor) FocusEditor();
    }

    private void OnGoToKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            HideGoTo();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            var parts = _goToBox!.Text.Split([':', ',', ' '], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length > 0 && int.TryParse(parts[0], out var line))
            {
                var column = parts.Length > 1 && int.TryParse(parts[1], out var c) ? c : 1;
                HideGoTo();
                RecordGoToLine(line, column);
                GoToLine(line, column, true);
            }
            e.Handled = true;
        }
    }

    // ---------------------------------------------------------------------------------------------------------------- searching

    private Regex? BuildRegex()
    {
        _findInvalid = false;
        if (_findText.Length == 0) return null;
        var pattern = _findUseRegex ? _findText : Regex.Escape(_findText);
        if (_findWholeWord) pattern = @"(?<![\p{L}\p{N}_])(?:" + pattern + @")(?![\p{L}\p{N}_])";
        var options = RegexOptions.CultureInvariant | RegexOptions.Multiline;
        if (!_findMatchCase) options |= RegexOptions.IgnoreCase;
        try
        {
            return new Regex(pattern, options, TimeSpan.FromSeconds(1));
        }
        catch (ArgumentException)
        {
            _findInvalid = true;
            return null;
        }
    }

    private void ScheduleFind()
    {
        if (!IsFindOpen) return;
        _findTimer.Stop();
        _findTimer.Start();
    }

    private void ComputeMatches()
    {
        _matches.Clear();
        var regex = BuildRegex();
        if (regex == null) return;
        try
        {
            foreach (Match match in regex.Matches(Document.Text))
            {
                if (match.Length == 0) continue;
                _matches.Add((match.Index, match.Length));
                if (_matches.Count >= MaxMatches) break;
            }
        }
        catch (RegexMatchTimeoutException)
        {
        }
    }

    /// <summary>Searches the whole text again; <paramref name="select"/> also moves to the first match at or after the caret.</summary>
    private void RunFind(bool select)
    {
        _matches.Clear();
        _currentMatch = -1;
        if (!IsFindOpen)
        {
            InvalidateAll();
            return;
        }

        ComputeMatches();
        var from = SelectionStart;
        _currentMatch = _matches.FindIndex(m => m.Start >= from);
        if (_currentMatch < 0 && _matches.Count > 0) _currentMatch = 0;
        if (select && _currentMatch >= 0) SelectMatch(_currentMatch, false);
        UpdateFindStatus();
        InvalidateAll();
    }

    private void SelectMatch(int index, bool focusEditor)
    {
        _currentMatch = index;
        var (start, length) = _matches[index];
        SetSelection(start, start + length);
        var line = Document.GetLineOfOffset(start);
        var top = _layout.FirstRow(line) * LineHeight;
        if (top < _verticalOffset + LineHeight || top > _verticalOffset + _viewportHeight - LineHeight * 2) ScrollToLine(line, true);
        UpdateFindStatus();
        if (focusEditor) FocusEditor();
    }

    private void UpdateFindStatus()
    {
        if (_findStatus == null) return;
        if (_findText.Length == 0) _findStatus.Text = string.Empty;
        else if (_findInvalid) _findStatus.Text = "Invalid pattern";
        else if (_matches.Count == 0) _findStatus.Text = "No results";
        else _findStatus.Text = (_currentMatch >= 0 && SelectionLength > 0 ? $"{_currentMatch + 1} of " : "") + (_matches.Count >= MaxMatches ? $"{MaxMatches}+" : _matches.Count.ToString());
    }

    /// <summary>Selects the next match after the selection (wrapping around). Returns false when there is none.</summary>
    public bool FindNext()
    {
        if (_findText.Length == 0)
        {
            ShowFind(false);
            return false;
        }
        EnsureMatches();
        if (_matches.Count == 0) return false;
        var from = SelectionStart + SelectionLength;
        if (SelectionLength == 0) from = _caret;
        var index = _matches.FindIndex(m => m.Start >= from);
        if (index < 0) index = 0;
        SelectMatch(index, !IsFindOpen);
        return true;
    }

    /// <summary>Selects the previous match before the selection (wrapping around).</summary>
    public bool FindPrevious()
    {
        if (_findText.Length == 0)
        {
            ShowFind(false);
            return false;
        }
        EnsureMatches();
        if (_matches.Count == 0) return false;
        var from = SelectionStart;
        var index = _matches.FindLastIndex(m => m.Start < from);
        if (index < 0) index = _matches.Count - 1;
        SelectMatch(index, !IsFindOpen);
        return true;
    }

    private void EnsureMatches()
    {
        if (_matches.Count == 0 || !IsFindOpen) ComputeMatches();
    }

    /// <summary>Searches for a text and selects the next match; the options stay in effect for F3.</summary>
    public bool Find(string text, bool matchCase = false, bool wholeWord = false, bool useRegex = false)
    {
        _findText = text ?? string.Empty;
        _findMatchCase = matchCase;
        _findWholeWord = wholeWord;
        _findUseRegex = useRegex;
        if (_findBox != null) _findBox.Text = _findText;
        SyncToggles();
        _matches.Clear();
        return FindNext();
    }

    private Match? MatchAt(int start, int length)
    {
        var regex = BuildRegex();
        if (regex == null) return null;
        var text = Document.Text;
        var match = regex.Match(text, start);
        return match.Success && match.Index == start && match.Length == length ? match : null;
    }

    /// <summary>Replaces the selected match by the replace text (the next match when the selection is not one), then selects the next match.</summary>
    public bool ReplaceCurrent()
    {
        if (!CanEdit || _findText.Length == 0) return false;
        var match = SelectionLength > 0 ? MatchAt(SelectionStart, SelectionLength) : null;
        if (match == null)
        {
            FindNext();
            return false;
        }
        var replacement = _findUseRegex ? match.Result(_replaceText) : _replaceText;
        Edit(() =>
        {
            var start = SelectionStart;
            Document.Replace(start, SelectionLength, replacement);
            CaretAfterEdit(start + replacement.Length);
        });
        RunFind(false);
        FindNext();
        return true;
    }

    /// <summary>Replaces every match; one undo step. Returns how many were replaced.</summary>
    public int ReplaceAll()
    {
        if (!CanEdit || _findText.Length == 0) return 0;
        var regex = BuildRegex();
        if (regex == null) return 0;
        var text = Document.Text;
        var matches = regex.Matches(text).Cast<Match>().Where(m => m.Length > 0).Take(MaxMatches * 5).ToList();
        if (matches.Count == 0) return 0;
        Edit(() =>
        {
            for (var i = matches.Count - 1; i >= 0; i--)
            {
                var match = matches[i];
                var replacement = _findUseRegex ? match.Result(_replaceText) : _replaceText;
                Document.Replace(match.Index, match.Length, replacement);
            }
            CaretAfterEdit(Math.Min(_caret, Document.Length));
        });
        RunFind(false);
        if (_findStatus != null) _findStatus.Text = $"{matches.Count} replaced";
        return matches.Count;
    }
}
