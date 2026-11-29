using System;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Tessel.NET.Controls;

internal enum ChatItemKind
{
    Message,
    Date,
    Unread,
    Typing,
    Loading,
}

/// <summary>One row of the list of a <see cref="ChatView"/>: a message, a date separator, the unread marker, the typing line or the "loading" line.</summary>
internal sealed class ChatItem : ChatObservable
{
    private bool _isGroupStart = true;
    private bool _isGroupEnd = true;
    private bool _isLast;
    private string _text = string.Empty;
    private int _highlight;

    public ChatItem(ChatView owner, ChatItemKind kind, ChatMessage? message = null)
    {
        Owner = owner;
        Kind = kind;
        Message = message;
    }

    public ChatView Owner { get; }

    public ChatItemKind Kind { get; }

    public ChatMessage? Message { get; }

    /// <summary>The label of a date or typing line.</summary>
    public string Text
    {
        get => _text;
        set => Set(ref _text, value);
    }

    public DateTime Date { get; init; }

    public bool IsGroupStart
    {
        get => _isGroupStart;
        set => Set(ref _isGroupStart, value);
    }

    public bool IsGroupEnd
    {
        get => _isGroupEnd;
        set => Set(ref _isGroupEnd, value);
    }

    /// <summary>The last message of the conversation (its suggestions are shown).</summary>
    public bool IsLast
    {
        get => _isLast;
        set => Set(ref _isLast, value);
    }

    public int Highlight
    {
        get => _highlight;
        set => Set(ref _highlight, value);
    }

    public void Invalidate() => Raise("Refresh");
}

/// <summary>Builds the visuals of one <see cref="ChatItem"/> and keeps them in step with its message.</summary>
internal sealed class ChatRowHost : Border
{
    private ChatItem? _item;
    private ChatMessage? _message;
    private ChatView? _owner;
    private ChatRichText? _rich;
    private Panel? _limit;
    private double _limitReserve;
    private Grid? _root;
    private FrameworkElement? _toolbar;
    private bool _toolbarLocked;
    private bool _loaded;
    private bool _textDirty;
    private DispatcherTimer? _timer;
    private SolidColorBrush? _flash;
    private bool _flashing;

    public ChatRowHost()
    {
        DataContextChanged += (_, e) => Bind(e.NewValue as ChatItem);
        Loaded += (_, _) =>
        {
            _loaded = true;
            Subscribe(true);
        };
        Unloaded += (_, _) =>
        {
            _loaded = false;
            Subscribe(false);
            _timer?.Stop();
        };
    }

    private void Bind(ChatItem? item)
    {
        if (_loaded) Subscribe(false);
        _item = item;
        _message = item?.Message;
        _owner = item?.Owner;
        if (_loaded) Subscribe(true);
        Rebuild();
    }

    private void Subscribe(bool on)
    {
        if (_item == null) return;
        if (on)
        {
            _item.PropertyChanged += OnItemChanged;
            if (_message != null)
            {
                _message.PropertyChanged += OnMessageChanged;
                _message.Reactions.CollectionChanged += OnReactionsChanged;
                foreach (var reaction in _message.Reactions) reaction.Users.CollectionChanged += OnReactionsChanged;
            }
        }
        else
        {
            _item.PropertyChanged -= OnItemChanged;
            if (_message != null)
            {
                _message.PropertyChanged -= OnMessageChanged;
                _message.Reactions.CollectionChanged -= OnReactionsChanged;
                foreach (var reaction in _message.Reactions) reaction.Users.CollectionChanged -= OnReactionsChanged;
            }
        }
    }

    private void OnItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ChatItem.Highlight)) Flash();
        else Rebuild();
    }

    private void OnReactionsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        Subscribe(false);
        Subscribe(true);
        Rebuild();
    }

    private void OnMessageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ChatMessage.Text) && _rich != null && _message is { IsDeleted: false })
        {
            // Streaming: only the text changes, so only the text is rebuilt (and not more often than every 50 ms).
            _textDirty = true;
            if (_message.IsStreaming)
            {
                if (_timer == null)
                {
                    _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(50) };
                    _timer.Tick += (_, _) =>
                    {
                        _timer.Stop();
                        FlushText();
                    };
                }
                if (!_timer.IsEnabled) _timer.Start();
            }
            else FlushText();
            return;
        }
        if (e.PropertyName == nameof(ChatMessage.Text)) return;
        FlushText();
        Rebuild();
    }

    private void FlushText()
    {
        if (!_textDirty || _rich == null || _message == null) return;
        _textDirty = false;
        _rich.SetText(_message.Text, _message.IsStreaming);
    }

    private void Flash()
    {
        if (_root == null) return;
        var color = (TryFindResource("Tessel.AccentSubtleBrush") as SolidColorBrush)?.Color ?? Color.FromArgb(60, 0, 120, 215);
        _flash = new SolidColorBrush(color);
        _flashing = true;
        _root.Background = _flash;
        _flash.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(color, Colors.Transparent, TimeSpan.FromMilliseconds(1800))
        {
            BeginTime = TimeSpan.FromMilliseconds(250),
            FillBehavior = FillBehavior.Stop,
        });
        var keep = _flash;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2200) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            _flashing = false;
            if (_root != null && ReferenceEquals(_root.Background, keep)) _root.Background = Brushes.Transparent;
        };
        timer.Start();
    }

    protected override Size MeasureOverride(Size constraint)
    {
        if (_limit != null && _owner != null && !double.IsInfinity(constraint.Width))
        {
            var avatar = _owner.ShowAvatars ? 44 : 0;
            double max;
            if (_owner.Layout == ChatLayout.Bubbles) max = Math.Min(_owner.MaxContentWidth, (constraint.Width - 32) * 0.82 - avatar);
            else max = Math.Min(_owner.MaxContentWidth + 240, constraint.Width - 32 - avatar);
            _limit.MaxWidth = Math.Max(120, max - _limitReserve);
        }
        return base.MeasureOverride(constraint);
    }

    // ---------------------------------------------------------------------------------------------------------------- building

    private void Rebuild()
    {
        _rich = null;
        _limit = null;
        _root = null;
        _toolbar = null;
        _textDirty = false;
        _timer?.Stop();
        Child = null;
        if (_item == null || _owner == null) return;

        switch (_item.Kind)
        {
            case ChatItemKind.Date:
                Child = Separator(_item.Text, false);
                break;
            case ChatItemKind.Unread:
                Child = Separator(_item.Text, true);
                break;
            case ChatItemKind.Typing:
                Child = BuildTyping();
                break;
            case ChatItemKind.Loading:
                Child = Pill("Loading earlier messages…", false);
                break;
            default:
                if (_message == null) break;
                Child = _message.Kind == ChatMessageKind.System ? Pill(_message.Text, true) : BuildMessage(_message);
                break;
        }
    }

    private static TextBlock Icon(string glyph, double size = 14)
    {
        var block = new TextBlock { Text = glyph, FontSize = size, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        block.SetResourceReference(TextBlock.FontFamilyProperty, "Tessel.IconFontFamily");
        return block;
    }

    private static void Secondary(TextBlock block, bool tertiary = false) =>
        block.SetResourceReference(TextBlock.ForegroundProperty, tertiary ? "Tessel.TextTertiaryBrush" : "Tessel.TextSecondaryBrush");

    private static Button SmallButton(string glyph, string tooltip, RoutedEventHandler click)
    {
        var button = new Button { Content = glyph, ToolTip = tooltip, Width = 28, Height = 28, MinHeight = 0, FocusVisualStyle = null, Focusable = false };
        button.SetResourceReference(StyleProperty, "Tessel.Button.Icon");
        button.FontSize = 13;
        button.Click += click;
        return button;
    }

    private UIElement Separator(string text, bool accent)
    {
        var grid = new Grid { Margin = new Thickness(20, 12, 20, 6) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var left = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Center };
        var right = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Center };
        var resource = accent ? "Tessel.AccentBrush" : "Tessel.BorderBrush";
        left.SetResourceReference(Border.BackgroundProperty, resource);
        right.SetResourceReference(Border.BackgroundProperty, resource);
        var label = new TextBlock { Text = text, Margin = new Thickness(12, 0, 12, 0), FontSize = 11.5, FontWeight = accent ? FontWeights.SemiBold : FontWeights.Normal };
        if (accent) label.SetResourceReference(TextBlock.ForegroundProperty, "Tessel.AccentBrush");
        else Secondary(label, true);
        Grid.SetColumn(label, 1);
        Grid.SetColumn(right, 2);
        grid.Children.Add(left);
        grid.Children.Add(label);
        grid.Children.Add(right);
        return grid;
    }

    private UIElement Pill(string text, bool system)
    {
        var label = new TextBlock { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
        Secondary(label, !system);
        var pill = new Border { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(20, system ? 8 : 12, 20, 6), Padding = new Thickness(system ? 12 : 0, system ? 4 : 0, system ? 12 : 0, system ? 4 : 0), CornerRadius = new CornerRadius(10), Child = label };
        if (system) pill.SetResourceReference(Border.BackgroundProperty, "Tessel.SubtleBrush");
        return pill;
    }

    private UIElement BuildTyping()
    {
        var owner = _owner!;
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 8, 16, 4) };
        var users = owner.TypingUsers.ToList();
        for (var i = 0; i < Math.Min(users.Count, 3); i++)
        {
            panel.Children.Add(new Avatar { Width = 22, Height = 22, DisplayName = users[i].Name, ImageSource = users[i].Avatar, Margin = new Thickness(i == 0 ? 0 : -6, 0, 0, 0) });
        }
        var bubble = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(8, 0, 8, 0), Child = new ChatTypingDots() };
        bubble.SetResourceReference(Border.BackgroundProperty, "Tessel.SubtleBrush");
        panel.Children.Add(bubble);
        var label = new TextBlock { Text = _item!.Text, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        Secondary(label, true);
        panel.Children.Add(label);
        return panel;
    }

    private bool IsMine(ChatMessage message) => _owner!.CurrentUser != null && message.Author != null && message.Author.Equals(_owner.CurrentUser);

    private UIElement BuildMessage(ChatMessage message)
    {
        var owner = _owner!;
        var item = _item!;
        var mine = IsMine(message);
        var bubbles = owner.Layout == ChatLayout.Bubbles;
        var showAvatar = owner.ShowAvatars && (!bubbles || !mine);
        var rightSide = bubbles && mine;

        var root = new Grid { Margin = new Thickness(16, item.IsGroupStart ? 10 : 2, 16, 0), Background = Brushes.Transparent };
        _root = root;
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = showAvatar ? new GridLength(40) : new GridLength(0) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        if (showAvatar && item.IsGroupStart && message.Author != null)
        {
            var avatar = new Avatar { Width = 32, Height = 32, DisplayName = message.Author.Name, ImageSource = message.Author.Avatar, Presence = message.Author.Presence, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 0) };
            root.Children.Add(avatar);
        }

        var column = new StackPanel { HorizontalAlignment = rightSide ? HorizontalAlignment.Right : bubbles ? HorizontalAlignment.Left : HorizontalAlignment.Stretch };
        Grid.SetColumn(column, 1);
        root.Children.Add(column);

        // Author line: above the bubble in bubbles for others, always for flat.
        var showName = item.IsGroupStart && message.Author != null && owner.ShowAuthorNames && (!bubbles || !mine);
        if (showName)
        {
            var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(bubbles ? 4 : 0, 0, 0, 3) };
            var name = new TextBlock { Text = message.Author!.Name, FontWeight = FontWeights.SemiBold, FontSize = 13 };
            if (!bubbles && mine) name.SetResourceReference(TextBlock.ForegroundProperty, "Tessel.AccentBrush");
            else Secondary(name);
            header.Children.Add(name);
            if (message.Author.IsBot)
            {
                var tag = new Border { CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 0, 5, 1), Margin = new Thickness(6, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                tag.SetResourceReference(Border.BackgroundProperty, "Tessel.AccentSubtleBrush");
                var tagText = new TextBlock { Text = "BOT", FontSize = 9.5, FontWeight = FontWeights.Bold };
                tagText.SetResourceReference(TextBlock.ForegroundProperty, "Tessel.AccentBrush");
                tag.Child = tagText;
                header.Children.Add(tag);
            }
            if (!bubbles && owner.ShowTimestamps)
            {
                var time = new TextBlock { Text = FormatTime(message.Timestamp), FontSize = 11.5, Margin = new Thickness(8, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                Secondary(time, true);
                header.Children.Add(time);
            }
            column.Children.Add(header);
        }

        if (message.IsPinned)
        {
            var pin = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(bubbles ? 4 : 0, 0, 0, 2), HorizontalAlignment = column.HorizontalAlignment };
            var glyph = Icon("", 11);
            Secondary(glyph, true);
            var label = new TextBlock { Text = "Pinned", FontSize = 11, Margin = new Thickness(4, 0, 0, 0) };
            Secondary(label, true);
            pin.Children.Add(glyph);
            pin.Children.Add(label);
            column.Children.Add(pin);
        }

        // The bubble.
        var onAccent = bubbles && mine;
        var bubble = new Border { HorizontalAlignment = column.HorizontalAlignment };
        var content = new StackPanel();
        bubble.Child = content;
        if (bubbles)
        {
            var big = new CornerRadius(16);
            var tail = 5.0;
            bubble.CornerRadius = mine
                ? new CornerRadius(16, item.IsGroupStart ? 16 : 16, item.IsGroupEnd ? tail : 16, 16)
                : new CornerRadius(item.IsGroupStart ? 16 : 16, 16, 16, item.IsGroupEnd ? tail : 16);
            _ = big;
            bubble.Padding = new Thickness(12, 8, 12, 6);
            bubble.SetBinding(BackgroundProperty, new Binding(mine ? nameof(ChatView.OutgoingBackground) : nameof(ChatView.IncomingBackground)) { Source = owner });
            bubble.SetBinding(TextElement.ForegroundProperty, new Binding(mine ? nameof(ChatView.OutgoingForeground) : nameof(ChatView.IncomingForeground)) { Source = owner });
        }
        else
        {
            bubble.Padding = new Thickness(0);
            bubble.CornerRadius = new CornerRadius(6);
        }
        _limit = null;

        if (message.IsDeleted)
        {
            var deleted = new TextBlock { Text = "This message was deleted", FontStyle = FontStyles.Italic, FontSize = 13 };
            if (onAccent) deleted.Opacity = 0.8;
            else Secondary(deleted, true);
            content.Children.Add(deleted);
        }
        else
        {
            if (message.ReplyTo != null) content.Children.Add(BuildQuote(message.ReplyTo, onAccent));

            var images = message.Attachments.Where(a => a.Kind == ChatAttachmentKind.Image).ToList();
            var files = message.Attachments.Where(a => a.Kind != ChatAttachmentKind.Image).ToList();
            foreach (var image in images) content.Children.Add(BuildImage(image, message));
            foreach (var file in files) content.Children.Add(BuildFile(file, message, onAccent));

            if (message.Text.Length > 0 || message.IsStreaming)
            {
                var context = owner.CreateRichContext(onAccent, message);
                _rich = new ChatRichText(context);
                _rich.SetText(message.Text, message.IsStreaming);
                content.Children.Add(_rich);
            }
        }

        // Footer: time, "edited", status (bubbles); "edited" only (flat).
        if (bubbles && (owner.ShowTimestamps || (mine && owner.ShowStatus)) && !message.IsDeleted)
        {
            var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 2, 0, 0) };
            void AddText(string text)
            {
                var block = new TextBlock { Text = text, FontSize = 10.5, Margin = new Thickness(footer.Children.Count == 0 ? 0 : 6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Opacity = onAccent ? 0.78 : 1 };
                if (!onAccent) Secondary(block, true);
                footer.Children.Add(block);
            }
            if (message.IsEdited) AddText("edited");
            if (owner.ShowTimestamps) AddText(FormatTime(message.Timestamp));
            if (mine && owner.ShowStatus && message.Status != ChatMessageStatus.None) footer.Children.Add(StatusIcon(message.Status, onAccent));
            content.Children.Add(footer);
        }
        else if (!bubbles && message.IsEdited && !message.IsDeleted)
        {
            var edited = new TextBlock { Text = "(edited)", FontSize = 11, Margin = new Thickness(0, 0, 0, 0) };
            Secondary(edited, true);
            content.Children.Add(edited);
        }

        if (owner.ShowTimestamps && !showName) bubble.ToolTip = message.Timestamp.ToLocalTime().ToString("f", CultureInfo.CurrentCulture);

        // Toolbar beside the bubble (bubbles) or over its corner (flat).
        FrameworkElement bubbleElement = bubble;
        var toolbar = message.IsDeleted ? null : BuildToolbar(message);
        _toolbar = toolbar;
        if (toolbar != null && bubbles)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = column.HorizontalAlignment };
            toolbar.VerticalAlignment = VerticalAlignment.Center;
            toolbar.Margin = rightSide ? new Thickness(0, 0, 6, 0) : new Thickness(6, 0, 0, 0);
            if (rightSide)
            {
                row.Children.Add(toolbar);
                row.Children.Add(bubble);
            }
            else
            {
                row.Children.Add(bubble);
                row.Children.Add(toolbar);
            }
            bubbleElement = row;
            _limitReserve = 92;
        }
        else _limitReserve = 0;
        column.Children.Add(bubbleElement);
        _limit = column;

        if (toolbar != null && !bubbles)
        {
            toolbar.HorizontalAlignment = HorizontalAlignment.Right;
            toolbar.VerticalAlignment = VerticalAlignment.Top;
            toolbar.Margin = new Thickness(0, -6, 0, 0);
            Grid.SetColumn(toolbar, 1);
            Panel.SetZIndex(toolbar, 5);
            root.Children.Add(toolbar);
        }

        // Reactions.
        if (!message.IsDeleted && message.Reactions.Count > 0)
        {
            var reactions = new WrapPanel { Margin = new Thickness(bubbles ? 2 : 0, 4, 0, 0), HorizontalAlignment = column.HorizontalAlignment };
            foreach (var reaction in message.Reactions.ToList()) reactions.Children.Add(BuildReaction(message, reaction));
            column.Children.Add(reactions);
        }

        if (message.Status == ChatMessageStatus.Failed && mine)
        {
            var failed = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 4, 0, 0), HorizontalAlignment = column.HorizontalAlignment };
            var text = new TextBlock { Text = "Not sent.", FontSize = 12 };
            text.SetResourceReference(TextBlock.ForegroundProperty, "Tessel.DangerBrush");
            var retry = new TextBlock { Text = "Retry", FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(6, 0, 0, 0), Cursor = Cursors.Hand };
            retry.SetResourceReference(TextBlock.ForegroundProperty, "Tessel.AccentBrush");
            retry.MouseLeftButtonUp += (_, _) => owner.RaiseRetry(message);
            failed.Children.Add(text);
            failed.Children.Add(retry);
            column.Children.Add(failed);
        }

        if (item.IsLast && !mine && !message.IsDeleted && message.Suggestions.Count > 0 && !message.IsStreaming)
        {
            var suggestions = new WrapPanel { Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
            foreach (var suggestion in message.Suggestions)
            {
                var button = new Button { Content = suggestion, Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(12, 4, 12, 4), MinHeight = 0, FontSize = 12.5 };
                button.SetResourceReference(StyleProperty, "Tessel.Button.Outline");
                var text = suggestion;
                button.Click += (_, _) => owner.UseSuggestion(message, text);
                suggestions.Children.Add(button);
            }
            column.Children.Add(suggestions);
        }

        // Hover: the toolbar shows; flat rows get a soft background.
        if (toolbar != null)
        {
            toolbar.Opacity = 0;
            toolbar.IsHitTestVisible = false;
        }
        root.MouseEnter += (_, _) => SetHover(true);
        root.MouseLeave += (_, _) => SetHover(false);

        root.ContextMenu = new ContextMenu();
        root.ContextMenuOpening += (_, e) =>
        {
            var menu = root.ContextMenu!;
            menu.Items.Clear();
            owner.BuildMenu(message, menu);
            if (menu.Items.Count == 0) e.Handled = true;
        };
        return root;
    }

    private void SetHover(bool on)
    {
        if (_root == null) return;
        if (_toolbar != null)
        {
            var show = on || _toolbarLocked;
            _toolbar.Opacity = show ? 1 : 0;
            _toolbar.IsHitTestVisible = show;
        }
        if (_owner is { Layout: ChatLayout.Flat } && !_flashing)
        {
            if (on) _root.SetResourceReference(Panel.BackgroundProperty, "Tessel.SubtleBrush");
            else _root.Background = Brushes.Transparent;
        }
    }

    private string FormatTime(DateTimeOffset time)
    {
        try
        {
            return time.ToLocalTime().ToString(_owner!.TimestampFormat, CultureInfo.CurrentCulture);
        }
        catch (FormatException)
        {
            return time.ToLocalTime().ToString("t", CultureInfo.CurrentCulture);
        }
    }

    private UIElement StatusIcon(ChatMessageStatus status, bool onAccent)
    {
        var (glyph, tooltip, brush) = status switch
        {
            ChatMessageStatus.Sending => ("", "Sending", (string?)null),
            ChatMessageStatus.Sent => ("", "Sent", null),
            ChatMessageStatus.Delivered => ("", "Delivered", null),
            ChatMessageStatus.Read => ("", "Read", "Tessel.InfoBrush"),
            _ => ("", "Not sent", "Tessel.DangerBrush"),
        };
        var icon = Icon(glyph, 11);
        icon.Margin = new Thickness(5, 0, 0, 0);
        icon.ToolTip = tooltip;
        if (glyph.Length == 2) icon.FontSize = 10;
        if (status == ChatMessageStatus.Read && onAccent) icon.Foreground = Brushes.White;
        else if (brush != null) icon.SetResourceReference(TextBlock.ForegroundProperty, brush);
        else if (onAccent) icon.Opacity = 0.85;
        else Secondary(icon, true);
        return icon;
    }

    private UIElement BuildQuote(ChatMessage replied, bool onAccent)
    {
        var owner = _owner!;
        var border = new Border { BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 0, 6), CornerRadius = new CornerRadius(4), Cursor = Cursors.Hand };
        if (onAccent)
        {
            border.BorderBrush = Brushes.White;
            border.Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255));
        }
        else
        {
            border.SetResourceReference(Border.BorderBrushProperty, "Tessel.AccentBrush");
            border.SetResourceReference(Border.BackgroundProperty, "Tessel.AccentSubtleBrush");
        }
        var stack = new StackPanel();
        var name = new TextBlock { Text = replied.Author?.Name ?? "Message", FontWeight = FontWeights.SemiBold, FontSize = 12 };
        if (onAccent) name.Foreground = Brushes.White;
        else name.SetResourceReference(TextBlock.ForegroundProperty, "Tessel.AccentBrush");
        var preview = replied.IsDeleted ? "This message was deleted" : replied.Text.Length > 0 ? ChatRichText.ToPlainText(replied.Text) : replied.Attachments.Count > 0 ? "\U0001F4CE " + replied.Attachments[0].Name : string.Empty;
        var text = new TextBlock { Text = preview, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 18, Opacity = onAccent ? 0.9 : 1 };
        if (!onAccent) Secondary(text);
        stack.Children.Add(name);
        stack.Children.Add(text);
        border.Child = stack;
        border.MouseLeftButtonUp += (_, e) =>
        {
            owner.ScrollToMessage(replied);
            e.Handled = true;
        };
        return border;
    }

    private UIElement BuildImage(ChatAttachment attachment, ChatMessage message)
    {
        var owner = _owner!;
        var source = attachment.Image;
        double width = 240, height = 160;
        if (source != null && source.Width > 0 && source.Height > 0)
        {
            var scale = Math.Min(1, Math.Min(300 / source.Width, 240 / source.Height));
            if (source.Width * scale < 80) scale = 80 / source.Width;
            width = Math.Max(60, source.Width * scale);
            height = Math.Max(40, source.Height * scale);
        }
        var rect = new Rectangle { Width = width, Height = height, RadiusX = 8, RadiusY = 8, Margin = new Thickness(0, 0, 0, 4), Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Left, ToolTip = attachment.Name };
        if (source != null) rect.Fill = new ImageBrush(source) { Stretch = Stretch.UniformToFill };
        else rect.SetResourceReference(Shape.FillProperty, "Tessel.SubtleBrush");
        rect.MouseLeftButtonUp += (_, e) =>
        {
            owner.RaiseAttachment(attachment, message);
            e.Handled = true;
        };
        return rect;
    }

    private UIElement BuildFile(ChatAttachment attachment, ChatMessage message, bool onAccent)
    {
        var owner = _owner!;
        var border = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 7, 12, 7), Margin = new Thickness(0, 0, 0, 4), Cursor = Cursors.Hand, MinWidth = 180, ToolTip = attachment.Name };
        if (onAccent) border.Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255));
        else border.SetResourceReference(Border.BackgroundProperty, "Tessel.ControlBackgroundBrush");
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var icon = Icon("", 20);
        icon.Margin = new Thickness(0, 0, 10, 0);
        if (!onAccent) icon.SetResourceReference(TextBlock.ForegroundProperty, "Tessel.AccentBrush");
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = attachment.Name, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        if (attachment.SizeText.Length > 0)
        {
            var size = new TextBlock { Text = attachment.SizeText, FontSize = 11.5, Opacity = onAccent ? 0.8 : 1 };
            if (!onAccent) Secondary(size, true);
            text.Children.Add(size);
        }
        Grid.SetColumn(text, 1);
        grid.Children.Add(icon);
        grid.Children.Add(text);
        border.Child = grid;
        border.MouseLeftButtonUp += (_, e) =>
        {
            owner.RaiseAttachment(attachment, message);
            e.Handled = true;
        };
        return border;
    }

    private UIElement BuildReaction(ChatMessage message, ChatReaction reaction)
    {
        var owner = _owner!;
        var mine = owner.CurrentUser != null && reaction.Has(owner.CurrentUser);
        var chip = new Border { CornerRadius = new CornerRadius(11), Padding = new Thickness(8, 2, 9, 2), Margin = new Thickness(0, 0, 4, 2), BorderThickness = new Thickness(1), Cursor = Cursors.Hand };
        chip.SetResourceReference(Border.BackgroundProperty, mine ? "Tessel.AccentSubtleBrush" : "Tessel.SubtleBrush");
        chip.SetResourceReference(Border.BorderBrushProperty, mine ? "Tessel.AccentBrush" : "Tessel.BorderBrush");
        var stack = new StackPanel { Orientation = Orientation.Horizontal };
        stack.Children.Add(new TextBlock { Text = reaction.Emoji, FontSize = 13, FontFamily = new FontFamily("Segoe UI Emoji, Segoe UI"), VerticalAlignment = VerticalAlignment.Center });
        var count = new TextBlock { Text = reaction.Count.ToString(CultureInfo.CurrentCulture), FontSize = 12, Margin = new Thickness(5, 0, 0, 0), FontWeight = mine ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center };
        if (mine) count.SetResourceReference(TextBlock.ForegroundProperty, "Tessel.AccentBrush");
        else Secondary(count);
        stack.Children.Add(count);
        chip.Child = stack;
        chip.ToolTip = string.Join(", ", reaction.Users.Select(u => u.Name));
        chip.MouseLeftButtonUp += (_, e) =>
        {
            if (owner.AllowReactions && !owner.IsReadOnly) owner.ToggleReaction(message, reaction.Emoji);
            e.Handled = true;
        };
        return chip;
    }

    private FrameworkElement? BuildToolbar(ChatMessage message)
    {
        var owner = _owner!;
        if (owner.IsReadOnly && !owner.AllowReactions) return null;
        var stack = new StackPanel { Orientation = Orientation.Horizontal };
        if (owner.AllowReactions && !owner.IsReadOnly)
        {
            var react = SmallButton("", "Add reaction", (sender, _) =>
            {
                _toolbarLocked = true;
                owner.OpenEmojiPicker(message, (FrameworkElement)sender, () =>
                {
                    _toolbarLocked = false;
                    SetHover(_root?.IsMouseOver == true);
                });
            });
            stack.Children.Add(react);
        }
        if (owner.AllowReplies && !owner.IsReadOnly) stack.Children.Add(SmallButton("", "Reply", (_, _) => owner.StartReply(message)));
        var more = SmallButton("", "More", (sender, _) =>
        {
            var menu = new ContextMenu { PlacementTarget = (UIElement)sender, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            owner.BuildMenu(message, menu);
            if (menu.Items.Count == 0) return;
            _toolbarLocked = true;
            menu.Closed += (_, _) =>
            {
                _toolbarLocked = false;
                SetHover(_root?.IsMouseOver == true);
            };
            menu.IsOpen = true;
        });
        stack.Children.Add(more);
        var border = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(1), Child = stack };
        border.SetResourceReference(Border.BackgroundProperty, "Tessel.SurfaceBrush");
        border.SetResourceReference(Border.BorderBrushProperty, "Tessel.BorderBrush");
        return border;
    }
}
