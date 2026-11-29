using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Tessel.NET.Controls;

/// <summary>An entry of the suggestion list of the composer (a mention, a command or an emoji).</summary>
internal sealed class ChatSuggestItem
{
    public string Lead { get; init; } = string.Empty;

    public string Title { get; init; } = string.Empty;

    public string Detail { get; init; } = string.Empty;

    public ChatUser? User { get; init; }

    /// <summary>What replaces the text the user typed.</summary>
    public string Insert { get; init; } = string.Empty;

    public Visibility AvatarVisibility => User != null ? Visibility.Visible : Visibility.Collapsed;

    public Visibility LeadVisibility => Lead.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    public ImageSource? Image => User?.Avatar;
}

public sealed class ChatAttachRequestedEventArgs : EventArgs
{
    /// <summary>Set to true when you pick the files yourself (call <see cref="ChatView.AddAttachment"/>); otherwise the file dialog opens.</summary>
    public bool Handled { get; set; }
}

/// <summary>
/// A complete chat: messages grouped by author and day, bubbles or flat layout, Markdown with code blocks, replies, reactions, attachments,
/// editing, deleting, pinning, mentions and slash commands, a typing indicator, an unread marker, streaming answers (for assistants),
/// older history that loads when you scroll up, and a composer with emoji, paste and drop of files and pictures.
/// </summary>
[TemplatePart(Name = "PART_Items", Type = typeof(ItemsControl))]
[TemplatePart(Name = "PART_Input", Type = typeof(TextBox))]
public class ChatView : Control
{
    private static readonly Regex CommandToken = new(@"^/([^\s]*)$", RegexOptions.Compiled);
    private static readonly Regex MentionToken = new(@"(?<![\w@])@([\p{L}\p{N}_.\-]*)$", RegexOptions.Compiled);
    private static readonly Regex EmojiToken = new(@"(?<![\w:]):([a-z0-9_+\-]{2,})$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly string[] EmojiPalette =
    [
        "\U0001F44D", "❤️", "\U0001F602", "\U0001F389", "\U0001F62E", "\U0001F622", "\U0001F525", "\U0001F440",
        "\U0001F44F", "\U0001F64F", "\U0001F914", "\U0001F60A", "\U0001F604", "\U0001F601", "\U0001F609", "\U0001F60E",
        "\U0001F970", "\U0001F60D", "\U0001F618", "\U0001F633", "\U0001F62D", "\U0001F621", "\U0001F631", "\U0001F634",
        "\U0001F44E", "\U0001F44B", "\U0001F44C", "✌️", "\U0001F91D", "\U0001F4AA", "\U0001F64C", "\U0001F91E",
        "\U0001F680", "✨", "\U0001F4A1", "\U0001F4AF", "✅", "❌", "⚠️", "\U0001F41B",
        "☕", "\U0001F355", "\U0001F37A", "\U0001F382", "\U0001F31F", "☀️", "\U0001F319", "\U0001F308",
        "\U0001F431", "\U0001F436", "\U0001F984", "\U0001F47B", "\U0001F916", "\U0001F4A9", "\U0001F9E0", "\U0001F3AE",
    ];

    private readonly ObservableCollection<ChatItem> _rows = [];
    private readonly Dictionary<ChatMessage, ChatItem> _messageItems = [];
    private readonly Dictionary<DateTime, ChatItem> _dateItems = [];
    private readonly ObservableCollection<ChatAttachment> _pending = [];
    private readonly List<ChatMessage> _added = [];
    private ChatItem? _unreadItem;
    private ChatItem? _typingItem;
    private ChatItem? _loadingItem;
    private ChatMessage? _firstUnread;
    private INotifyCollectionChanged? _messagesSource;
    private INotifyCollectionChanged? _typingSource;
    private int _suspend;
    private bool _dirty;
    private bool _stick = true;
    private bool _loadOlderRaised;
    private bool _syncingDraft;
    private bool _syncingSuggest;
    private int _highlightCounter;

    private ItemsControl? _itemsControl;
    private ScrollViewer? _scroll;
    private TextBox? _input;
    private TextBlock? _placeholder;
    private Button? _sendButton;
    private Button? _stopButton;
    private Button? _toBottom;
    private Border? _badge;
    private TextBlock? _badgeText;
    private Border? _header;
    private TextBlock? _title;
    private TextBlock? _subtitle;
    private TextBlock? _empty;
    private Border? _composer;
    private Border? _inputBorder;
    private Border? _replyBar;
    private TextBlock? _replyTitle;
    private TextBlock? _replyText;
    private Border? _editBar;
    private WrapPanel? _attachmentPanel;
    private TextBlock? _counter;
    private Popup? _suggestPopup;
    private ListBox? _suggestList;
    private Popup? _emojiPopup;
    private WrapPanel? _emojiGrid;
    private ChatMessage? _replyTo;
    private ChatMessage? _editing;
    private string _draftBeforeEdit = string.Empty;
    private ChatMessage? _emojiMessage;
    private Action? _emojiClosed;
    private DateTime _emojiClosedAt;
    private (int Start, int Length)? _suggestRange;
    private DateTime _lastTypingRaised = DateTime.MinValue;

    static ChatView()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(ChatView), new FrameworkPropertyMetadata(typeof(ChatView)));
        FocusableProperty.OverrideMetadata(typeof(ChatView), new FrameworkPropertyMetadata(false));
    }

    public ChatView()
    {
        SetValue(MessagesProperty, new ObservableCollection<ChatMessage>());
        SetValue(UsersProperty, new ObservableCollection<ChatUser>());
        SetValue(CommandsProperty, new ObservableCollection<ChatCommand>());
        SetValue(TypingUsersProperty, new ObservableCollection<ChatUser>());
        _pending.CollectionChanged += (_, _) => OnPendingChanged();
        AllowDrop = true;
        Loaded += (_, _) => Rebuild();
    }

    // ---------------------------------------------------------------------------------------------------------------- properties

    private static DependencyProperty Reg<T>(string name, T defaultValue, PropertyChangedCallback? changed = null, FrameworkPropertyMetadataOptions options = FrameworkPropertyMetadataOptions.None) =>
        DependencyProperty.Register(name, typeof(T), typeof(ChatView), new FrameworkPropertyMetadata(defaultValue, options, changed));

    private static void RowsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((ChatView)d).RefreshRows();

    public static readonly DependencyProperty MessagesProperty = Reg<IList<ChatMessage>?>(nameof(Messages), null, (d, e) => ((ChatView)d).OnMessagesChanged(e.OldValue as IList<ChatMessage>, e.NewValue as IList<ChatMessage>));

    /// <summary>The messages, oldest first. Add to the collection (or use <see cref="AddMessage"/>) and the view follows; bind an ObservableCollection of your own if you like.</summary>
    public IList<ChatMessage>? Messages
    {
        get => (IList<ChatMessage>?)GetValue(MessagesProperty);
        set => SetValue(MessagesProperty, value);
    }

    public static readonly DependencyProperty CurrentUserProperty = Reg<ChatUser?>(nameof(CurrentUser), null, RowsChanged);

    /// <summary>Who "you" are: your messages are on the right and can be edited and deleted.</summary>
    public ChatUser? CurrentUser
    {
        get => (ChatUser?)GetValue(CurrentUserProperty);
        set => SetValue(CurrentUserProperty, value);
    }

    public static readonly DependencyProperty UsersProperty = Reg<IList<ChatUser>?>(nameof(Users), null);

    /// <summary>The people that can be mentioned with @ in the composer.</summary>
    public IList<ChatUser>? Users
    {
        get => (IList<ChatUser>?)GetValue(UsersProperty);
        set => SetValue(UsersProperty, value);
    }

    public static readonly DependencyProperty CommandsProperty = Reg<IList<ChatCommand>?>(nameof(Commands), null);

    /// <summary>The slash commands that are suggested when the text starts with a /.</summary>
    public IList<ChatCommand>? Commands
    {
        get => (IList<ChatCommand>?)GetValue(CommandsProperty);
        set => SetValue(CommandsProperty, value);
    }

    public static readonly DependencyProperty TypingUsersProperty = Reg<IList<ChatUser>?>(nameof(TypingUsers), null, (d, e) => ((ChatView)d).OnTypingSourceChanged(e.NewValue as IList<ChatUser>));

    /// <summary>Who is typing right now ("Alice is typing..." and animated dots at the end of the list).</summary>
    public IList<ChatUser> TypingUsers
    {
        get => (IList<ChatUser>?)GetValue(TypingUsersProperty) ?? [];
        set => SetValue(TypingUsersProperty, value);
    }

    public static readonly DependencyProperty TitleProperty = Reg<string?>(nameof(Title), null, (d, _) => ((ChatView)d).UpdateHeader());

    public string? Title
    {
        get => (string?)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public static readonly DependencyProperty SubtitleProperty = Reg<string?>(nameof(Subtitle), null, (d, _) => ((ChatView)d).UpdateHeader());

    public string? Subtitle
    {
        get => (string?)GetValue(SubtitleProperty);
        set => SetValue(SubtitleProperty, value);
    }

    public static readonly DependencyProperty HeaderContentProperty = Reg<object?>(nameof(HeaderContent), null, (d, _) => ((ChatView)d).UpdateHeader());

    /// <summary>Anything shown on the right of the header (buttons, an avatar group).</summary>
    public object? HeaderContent
    {
        get => GetValue(HeaderContentProperty);
        set => SetValue(HeaderContentProperty, value);
    }

    public static readonly DependencyProperty EmptyTextProperty = Reg<string>(nameof(EmptyText), "No messages yet. Say hello!");

    public string EmptyText
    {
        get => (string)GetValue(EmptyTextProperty);
        set => SetValue(EmptyTextProperty, value);
    }

    public static readonly DependencyProperty PlaceholderProperty = Reg<string>(nameof(Placeholder), "Write a message...");

    public string Placeholder
    {
        get => (string)GetValue(PlaceholderProperty);
        set => SetValue(PlaceholderProperty, value);
    }

    public static readonly DependencyProperty LayoutProperty = Reg(nameof(Layout), ChatLayout.Bubbles, RowsChanged);

    public ChatLayout Layout
    {
        get => (ChatLayout)GetValue(LayoutProperty);
        set => SetValue(LayoutProperty, value);
    }

    public static readonly DependencyProperty ShowAvatarsProperty = Reg(nameof(ShowAvatars), true, RowsChanged);

    public bool ShowAvatars
    {
        get => (bool)GetValue(ShowAvatarsProperty);
        set => SetValue(ShowAvatarsProperty, value);
    }

    public static readonly DependencyProperty ShowAuthorNamesProperty = Reg(nameof(ShowAuthorNames), true, RowsChanged);

    public bool ShowAuthorNames
    {
        get => (bool)GetValue(ShowAuthorNamesProperty);
        set => SetValue(ShowAuthorNamesProperty, value);
    }

    public static readonly DependencyProperty ShowTimestampsProperty = Reg(nameof(ShowTimestamps), true, RowsChanged);

    public bool ShowTimestamps
    {
        get => (bool)GetValue(ShowTimestampsProperty);
        set => SetValue(ShowTimestampsProperty, value);
    }

    public static readonly DependencyProperty ShowStatusProperty = Reg(nameof(ShowStatus), true, RowsChanged);

    /// <summary>Shows the delivery status (sending, sent, delivered, read) of your messages.</summary>
    public bool ShowStatus
    {
        get => (bool)GetValue(ShowStatusProperty);
        set => SetValue(ShowStatusProperty, value);
    }

    public static readonly DependencyProperty TimestampFormatProperty = Reg(nameof(TimestampFormat), "t", RowsChanged);

    public string TimestampFormat
    {
        get => (string)GetValue(TimestampFormatProperty);
        set => SetValue(TimestampFormatProperty, value);
    }

    public static readonly DependencyProperty GroupIntervalProperty = Reg(nameof(GroupInterval), TimeSpan.FromMinutes(5), (d, _) => ((ChatView)d).Rebuild());

    /// <summary>Messages of the same author that are closer than this belong to one group (one avatar and name).</summary>
    public TimeSpan GroupInterval
    {
        get => (TimeSpan)GetValue(GroupIntervalProperty);
        set => SetValue(GroupIntervalProperty, value);
    }

    public static readonly DependencyProperty MaxContentWidthProperty = Reg(nameof(MaxContentWidth), 640d, RowsChanged);

    /// <summary>The widest a bubble (or the text in the flat layout) gets.</summary>
    public double MaxContentWidth
    {
        get => (double)GetValue(MaxContentWidthProperty);
        set => SetValue(MaxContentWidthProperty, value);
    }

    public static readonly DependencyProperty SendOnEnterProperty = Reg(nameof(SendOnEnter), true);

    /// <summary>Enter sends and Shift+Enter makes a new line; when false Ctrl+Enter sends.</summary>
    public bool SendOnEnter
    {
        get => (bool)GetValue(SendOnEnterProperty);
        set => SetValue(SendOnEnterProperty, value);
    }

    public static readonly DependencyProperty IsReadOnlyProperty = Reg(nameof(IsReadOnly), false, (d, _) =>
    {
        var view = (ChatView)d;
        view.UpdateComposerVisibility();
        view.RefreshRows();
    });

    /// <summary>Hides the composer and the actions on messages.</summary>
    public bool IsReadOnly
    {
        get => (bool)GetValue(IsReadOnlyProperty);
        set => SetValue(IsReadOnlyProperty, value);
    }

    public static readonly DependencyProperty AllowAttachmentsProperty = Reg(nameof(AllowAttachments), true, (d, _) => ((ChatView)d).UpdateComposerState());

    public bool AllowAttachments
    {
        get => (bool)GetValue(AllowAttachmentsProperty);
        set => SetValue(AllowAttachmentsProperty, value);
    }

    public static readonly DependencyProperty MaxAttachmentsProperty = Reg(nameof(MaxAttachments), 10);

    public int MaxAttachments
    {
        get => (int)GetValue(MaxAttachmentsProperty);
        set => SetValue(MaxAttachmentsProperty, value);
    }

    public static readonly DependencyProperty AllowReactionsProperty = Reg(nameof(AllowReactions), true, RowsChanged);

    public bool AllowReactions
    {
        get => (bool)GetValue(AllowReactionsProperty);
        set => SetValue(AllowReactionsProperty, value);
    }

    public static readonly DependencyProperty AllowEditingProperty = Reg(nameof(AllowEditing), true);

    /// <summary>Your own messages can be edited (menu, or the Up key in an empty composer).</summary>
    public bool AllowEditing
    {
        get => (bool)GetValue(AllowEditingProperty);
        set => SetValue(AllowEditingProperty, value);
    }

    public static readonly DependencyProperty AllowDeletingProperty = Reg(nameof(AllowDeleting), true);

    public bool AllowDeleting
    {
        get => (bool)GetValue(AllowDeletingProperty);
        set => SetValue(AllowDeletingProperty, value);
    }

    public static readonly DependencyProperty AllowRepliesProperty = Reg(nameof(AllowReplies), true, RowsChanged);

    public bool AllowReplies
    {
        get => (bool)GetValue(AllowRepliesProperty);
        set => SetValue(AllowRepliesProperty, value);
    }

    public static readonly DependencyProperty AllowPinningProperty = Reg(nameof(AllowPinning), true);

    public bool AllowPinning
    {
        get => (bool)GetValue(AllowPinningProperty);
        set => SetValue(AllowPinningProperty, value);
    }

    public static readonly DependencyProperty MaxLengthProperty = Reg(nameof(MaxLength), 0, (d, _) => ((ChatView)d).UpdateComposerState());

    /// <summary>The most characters a message can have; 0 means no limit.</summary>
    public int MaxLength
    {
        get => (int)GetValue(MaxLengthProperty);
        set => SetValue(MaxLengthProperty, value);
    }

    public static readonly DependencyProperty IsGeneratingProperty = Reg(nameof(IsGenerating), false, (d, _) => ((ChatView)d).UpdateComposerState());

    /// <summary>An answer is being produced (an assistant): the send button becomes a stop button that raises <see cref="StopRequested"/>.</summary>
    public bool IsGenerating
    {
        get => (bool)GetValue(IsGeneratingProperty);
        set => SetValue(IsGeneratingProperty, value);
    }

    public static readonly DependencyProperty MaxComposerLinesProperty = Reg(nameof(MaxComposerLines), 8, (d, _) => ((ChatView)d).UpdateComposerState());

    public int MaxComposerLines
    {
        get => (int)GetValue(MaxComposerLinesProperty);
        set => SetValue(MaxComposerLinesProperty, value);
    }

    public static readonly DependencyProperty AutoScrollProperty = Reg(nameof(AutoScroll), true);

    /// <summary>The list follows new messages (and a streaming answer) while it is scrolled to the end.</summary>
    public bool AutoScroll
    {
        get => (bool)GetValue(AutoScrollProperty);
        set => SetValue(AutoScrollProperty, value);
    }

    public static readonly DependencyProperty HasMoreHistoryProperty = Reg(nameof(HasMoreHistory), false, (d, _) => ((ChatView)d)._loadOlderRaised = false);

    /// <summary>There are older messages: scrolling to the top raises <see cref="LoadOlderRequested"/>.</summary>
    public bool HasMoreHistory
    {
        get => (bool)GetValue(HasMoreHistoryProperty);
        set => SetValue(HasMoreHistoryProperty, value);
    }

    public static readonly DependencyProperty IsLoadingOlderProperty = Reg(nameof(IsLoadingOlder), false, (d, _) => ((ChatView)d).Rebuild());

    /// <summary>Shows "Loading earlier messages" at the top. Set it while you fetch older ones.</summary>
    public bool IsLoadingOlder
    {
        get => (bool)GetValue(IsLoadingOlderProperty);
        set => SetValue(IsLoadingOlderProperty, value);
    }

    public static readonly DependencyProperty DraftTextProperty = Reg(nameof(DraftText), string.Empty, (d, e) => ((ChatView)d).OnDraftChanged((string)e.NewValue), FrameworkPropertyMetadataOptions.BindsTwoWayByDefault);

    /// <summary>The text in the composer.</summary>
    public string DraftText
    {
        get => (string)GetValue(DraftTextProperty);
        set => SetValue(DraftTextProperty, value);
    }

    private static readonly DependencyPropertyKey UnreadCountPropertyKey = DependencyProperty.RegisterReadOnly(nameof(UnreadCount), typeof(int), typeof(ChatView), new PropertyMetadata(0));

    public static readonly DependencyProperty UnreadCountProperty = UnreadCountPropertyKey.DependencyProperty;

    /// <summary>How many messages of others arrived while the list was scrolled up.</summary>
    public int UnreadCount => (int)GetValue(UnreadCountProperty);

    private static readonly DependencyPropertyKey IsAtBottomPropertyKey = DependencyProperty.RegisterReadOnly(nameof(IsAtBottom), typeof(bool), typeof(ChatView), new PropertyMetadata(true));

    public static readonly DependencyProperty IsAtBottomProperty = IsAtBottomPropertyKey.DependencyProperty;

    public bool IsAtBottom => (bool)GetValue(IsAtBottomProperty);

    public static readonly DependencyProperty IncomingBackgroundProperty = Reg<Brush?>(nameof(IncomingBackground), null);

    public Brush? IncomingBackground
    {
        get => (Brush?)GetValue(IncomingBackgroundProperty);
        set => SetValue(IncomingBackgroundProperty, value);
    }

    public static readonly DependencyProperty IncomingForegroundProperty = Reg<Brush?>(nameof(IncomingForeground), null);

    public Brush? IncomingForeground
    {
        get => (Brush?)GetValue(IncomingForegroundProperty);
        set => SetValue(IncomingForegroundProperty, value);
    }

    public static readonly DependencyProperty OutgoingBackgroundProperty = Reg<Brush?>(nameof(OutgoingBackground), null);

    public Brush? OutgoingBackground
    {
        get => (Brush?)GetValue(OutgoingBackgroundProperty);
        set => SetValue(OutgoingBackgroundProperty, value);
    }

    public static readonly DependencyProperty OutgoingForegroundProperty = Reg<Brush?>(nameof(OutgoingForeground), null);

    public Brush? OutgoingForeground
    {
        get => (Brush?)GetValue(OutgoingForegroundProperty);
        set => SetValue(OutgoingForegroundProperty, value);
    }

    /// <summary>Files and pictures that wait in the composer.</summary>
    public IList<ChatAttachment> PendingAttachments => _pending;

    /// <summary>The message the composer answers, or null.</summary>
    public ChatMessage? ReplyingTo => _replyTo;

    /// <summary>The message the composer edits, or null.</summary>
    public ChatMessage? EditingMessage => _editing;

    // ---------------------------------------------------------------------------------------------------------------- events

    /// <summary>The user sent a message. Unless you set <see cref="ChatSubmitEventArgs.Handled"/> the view adds it (or applies the edit) itself.</summary>
    public event EventHandler<ChatSubmitEventArgs>? MessageSubmitted;

    /// <summary>The text of a message was edited by the user.</summary>
    public event EventHandler<ChatMessageEventArgs>? MessageEdited;

    /// <summary>The user deletes a message. Set Handled to do it yourself (remove it, or ask first); otherwise it shows "This message was deleted".</summary>
    public event EventHandler<ChatMessageEventArgs>? MessageDeleting;

    public event EventHandler<ChatReactionEventArgs>? ReactionToggled;

    public event EventHandler<ChatAttachmentEventArgs>? AttachmentClicked;

    public event EventHandler<ChatLinkEventArgs>? LinkClicked;

    /// <summary>A quick answer under a message was clicked.</summary>
    public event EventHandler<ChatSuggestionEventArgs>? SuggestionClicked;

    /// <summary>The "Retry" of a message that failed to send was clicked.</summary>
    public event EventHandler<ChatMessageEventArgs>? RetryRequested;

    /// <summary>The stop button was clicked while <see cref="IsGenerating"/> is true.</summary>
    public event EventHandler? StopRequested;

    /// <summary>The list was scrolled to the top and <see cref="HasMoreHistory"/> is true: load older messages and call <see cref="PrependMessages"/>.</summary>
    public event EventHandler? LoadOlderRequested;

    /// <summary>The user types (raised at most every 3 seconds): tell the others.</summary>
    public event EventHandler? UserTyping;

    /// <summary>The attach button was clicked.</summary>
    public event EventHandler<ChatAttachRequestedEventArgs>? AttachRequested;

    /// <summary>The context menu of a message is about to open; add your own items to <see cref="ChatMenuEventArgs.Menu"/>.</summary>
    public event EventHandler<ChatMenuEventArgs>? MessageMenuOpening;

    // ---------------------------------------------------------------------------------------------------------------- template

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        DetachParts();

        _itemsControl = GetTemplateChild("PART_Items") as ItemsControl;
        _input = GetTemplateChild("PART_Input") as TextBox;
        _placeholder = GetTemplateChild("PART_Placeholder") as TextBlock;
        _sendButton = GetTemplateChild("PART_Send") as Button;
        _stopButton = GetTemplateChild("PART_Stop") as Button;
        _toBottom = GetTemplateChild("PART_ToBottom") as Button;
        _badge = GetTemplateChild("PART_Badge") as Border;
        _badgeText = GetTemplateChild("PART_BadgeText") as TextBlock;
        _header = GetTemplateChild("PART_Header") as Border;
        _title = GetTemplateChild("PART_Title") as TextBlock;
        _subtitle = GetTemplateChild("PART_Subtitle") as TextBlock;
        _empty = GetTemplateChild("PART_Empty") as TextBlock;
        _composer = GetTemplateChild("PART_Composer") as Border;
        _inputBorder = GetTemplateChild("PART_InputBorder") as Border;
        _replyBar = GetTemplateChild("PART_ReplyBar") as Border;
        _replyTitle = GetTemplateChild("PART_ReplyTitle") as TextBlock;
        _replyText = GetTemplateChild("PART_ReplyText") as TextBlock;
        _editBar = GetTemplateChild("PART_EditBar") as Border;
        _attachmentPanel = GetTemplateChild("PART_AttachmentPanel") as WrapPanel;
        _counter = GetTemplateChild("PART_Counter") as TextBlock;
        _suggestPopup = GetTemplateChild("PART_SuggestPopup") as Popup;
        _suggestList = GetTemplateChild("PART_SuggestList") as ListBox;
        _emojiPopup = GetTemplateChild("PART_EmojiPopup") as Popup;
        _emojiGrid = GetTemplateChild("PART_EmojiGrid") as WrapPanel;

        if (_itemsControl != null)
        {
            _itemsControl.ItemTemplate = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(ChatRowHost)) };
            _itemsControl.ItemsSource = _rows;
            _itemsControl.ApplyTemplate();
            _scroll = _itemsControl.Template?.FindName("PART_Scroll", _itemsControl) as ScrollViewer;
            if (_scroll != null) _scroll.ScrollChanged += OnScrollChanged;
        }
        if (_input != null)
        {
            _input.Text = DraftText;
            _input.TextChanged += OnInputTextChanged;
            _input.PreviewKeyDown += OnInputKeyDown;
            _input.SelectionChanged += OnInputSelectionChanged;
            DataObject.AddPastingHandler(_input, OnInputPasting);
        }
        if (_sendButton != null) _sendButton.Click += OnSendClick;
        if (_stopButton != null) _stopButton.Click += (_, _) => StopRequested?.Invoke(this, EventArgs.Empty);
        if (_toBottom != null) _toBottom.Click += (_, _) => ScrollToEnd();
        if (GetTemplateChild("PART_Attach") is Button attach) attach.Click += OnAttachClick;
        if (GetTemplateChild("PART_Emoji") is Button emoji) emoji.Click += (_, _) => ToggleComposerEmoji(emoji);
        if (GetTemplateChild("PART_ReplyCancel") is Button replyCancel) replyCancel.Click += (_, _) => CancelReply();
        if (GetTemplateChild("PART_EditCancel") is Button editCancel) editCancel.Click += (_, _) => CancelEditing();
        if (_suggestList != null)
        {
            _suggestList.PreviewMouseLeftButtonUp += OnSuggestClicked;
        }
        if (_emojiPopup != null) _emojiPopup.Closed += OnEmojiClosed;
        BuildEmojiGrid();
        UpdateHeader();
        UpdateComposerVisibility();
        UpdateComposerState();
        UpdatePlaceholder();
        UpdateToBottom();
        UpdateEmpty();
    }

    private void DetachParts()
    {
        if (_scroll != null) _scroll.ScrollChanged -= OnScrollChanged;
        if (_input != null)
        {
            _input.TextChanged -= OnInputTextChanged;
            _input.PreviewKeyDown -= OnInputKeyDown;
            _input.SelectionChanged -= OnInputSelectionChanged;
            DataObject.RemovePastingHandler(_input, OnInputPasting);
        }
        if (_sendButton != null) _sendButton.Click -= OnSendClick;
    }

    // ---------------------------------------------------------------------------------------------------------------- messages

    private void OnMessagesChanged(IList<ChatMessage>? oldValue, IList<ChatMessage>? newValue)
    {
        if (_messagesSource != null) _messagesSource.CollectionChanged -= OnMessagesCollectionChanged;
        _messagesSource = newValue as INotifyCollectionChanged;
        if (_messagesSource != null) _messagesSource.CollectionChanged += OnMessagesCollectionChanged;
        _firstUnread = null;
        SetUnread(0);
        _messageItems.Clear();
        _dateItems.Clear();
        _stick = true;
        Rebuild();
        ScheduleScrollToEnd();
    }

    private void OnMessagesCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Add && e.NewItems != null && e.NewStartingIndex >= 0 && Messages != null && e.NewStartingIndex + e.NewItems.Count >= Messages.Count)
        {
            foreach (ChatMessage message in e.NewItems) _added.Add(message);
        }
        if (_suspend > 0)
        {
            _dirty = true;
            return;
        }
        ProcessAdded();
        Rebuild();
    }

    /// <summary>Own messages scroll the list to the end; messages of others only when it is at the end already, otherwise they count as unread.</summary>
    private void ProcessAdded()
    {
        if (_added.Count == 0) return;
        var added = _added.ToList();
        _added.Clear();
        foreach (var message in added)
        {
            if (message.Kind == ChatMessageKind.System) continue;
            var own = CurrentUser != null && message.Author != null && message.Author.Equals(CurrentUser);
            if (own)
            {
                _firstUnread = null;
                SetUnread(0);
                _stick = true;
                ScheduleScrollToEnd();
            }
            else if (_stick && AutoScroll && IsLoaded)
            {
                _firstUnread = null;
                ScheduleScrollToEnd();
            }
            else if (!_stick || !AutoScroll)
            {
                _firstUnread ??= message;
                SetUnread(UnreadCount + 1);
            }
        }
    }

    /// <summary>Adds a message at the end.</summary>
    public void AddMessage(ChatMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        (Messages ?? throw new InvalidOperationException("Messages is null.")).Add(message);
    }

    public void AddMessages(IEnumerable<ChatMessage> messages)
    {
        var list = Messages ?? throw new InvalidOperationException("Messages is null.");
        _suspend++;
        try
        {
            foreach (var message in messages) list.Add(message);
        }
        finally
        {
            _suspend--;
        }
        if (_suspend == 0 && _dirty)
        {
            _dirty = false;
            ProcessAdded();
            Rebuild();
        }
    }

    /// <summary>Adds older messages at the start; the list keeps showing what it showed (nothing jumps).</summary>
    public void PrependMessages(IEnumerable<ChatMessage> older)
    {
        var list = Messages ?? throw new InvalidOperationException("Messages is null.");
        var anchor = CaptureAnchor();
        _suspend++;
        try
        {
            var index = 0;
            foreach (var message in older) list.Insert(index++, message);
        }
        finally
        {
            _suspend--;
        }
        _dirty = false;
        _added.Clear();
        _loadOlderRaised = false;
        Rebuild();
        RestoreAnchor(anchor);
    }

    public bool RemoveMessage(ChatMessage message) => Messages?.Remove(message) ?? false;

    /// <summary>Removes all messages and the pending reply, edit and attachments.</summary>
    public void Clear()
    {
        Messages?.Clear();
        _firstUnread = null;
        SetUnread(0);
        CancelReply();
        CancelEditing();
        _pending.Clear();
        _stick = true;
    }

    /// <summary>Messages whose text contains the given text (case insensitive).</summary>
    public IReadOnlyList<ChatMessage> FindMessages(string text) =>
        string.IsNullOrEmpty(text) || Messages == null
            ? []
            : Messages.Where(m => m.Kind == ChatMessageKind.Normal && !m.IsDeleted && m.Text.Contains(text, StringComparison.CurrentCultureIgnoreCase)).ToList();

    public void SetTyping(ChatUser user, bool isTyping)
    {
        var list = TypingUsers;
        if (isTyping && !list.Contains(user)) list.Add(user);
        else if (!isTyping) list.Remove(user);
    }

    private void OnTypingSourceChanged(IList<ChatUser>? list)
    {
        if (_typingSource != null) _typingSource.CollectionChanged -= OnTypingChanged;
        _typingSource = list as INotifyCollectionChanged;
        if (_typingSource != null) _typingSource.CollectionChanged += OnTypingChanged;
        Rebuild();
    }

    private void OnTypingChanged(object? sender, NotifyCollectionChangedEventArgs e) => Rebuild();

    private void RefreshRows()
    {
        foreach (var row in _rows) row.Invalidate();
    }

    // ---------------------------------------------------------------------------------------------------------------- rows

    private bool SameGroup(ChatMessage a, ChatMessage b) =>
        a.Kind == ChatMessageKind.Normal && b.Kind == ChatMessageKind.Normal && Equals(a.Author, b.Author) && b.Timestamp - a.Timestamp <= GroupInterval && b.Timestamp >= a.Timestamp;

    private static string DateLabel(DateTime date)
    {
        var today = DateTime.Today;
        if (date == today) return "Today";
        if (date == today.AddDays(-1)) return "Yesterday";
        if (date > today.AddDays(-7) && date < today) return date.ToString("dddd", CultureInfo.CurrentCulture);
        return date.ToString(date.Year == today.Year ? "d MMMM" : "d MMMM yyyy", CultureInfo.CurrentCulture);
    }

    private string TypingLabel()
    {
        var users = TypingUsers.ToList();
        return users.Count switch
        {
            0 => string.Empty,
            1 => users[0].Name + " is typing...",
            2 => users[0].Name + " and " + users[1].Name + " are typing...",
            _ => users.Count + " people are typing...",
        };
    }

    private void Rebuild()
    {
        if (_suspend > 0)
        {
            _dirty = true;
            return;
        }
        var source = (Messages ?? []).Where(m => m != null).ToList();
        var desired = new List<ChatItem>(source.Count + 4);
        var messageItems = new List<ChatItem>(source.Count);
        var usedDates = new HashSet<DateTime>();

        if (IsLoadingOlder) desired.Add(_loadingItem ??= new ChatItem(this, ChatItemKind.Loading));

        DateTime? lastDate = null;
        ChatMessage? previous = null;
        foreach (var message in source)
        {
            var date = message.Timestamp.ToLocalTime().Date;
            if (lastDate != date)
            {
                if (!_dateItems.TryGetValue(date, out var dateItem)) _dateItems[date] = dateItem = new ChatItem(this, ChatItemKind.Date) { Date = date };
                dateItem.Text = DateLabel(date);
                desired.Add(dateItem);
                usedDates.Add(date);
                lastDate = date;
                previous = null;
            }
            if (ReferenceEquals(message, _firstUnread))
            {
                desired.Add(_unreadItem ??= new ChatItem(this, ChatItemKind.Unread));
                _unreadItem.Text = "New messages";
                previous = null;
            }
            if (!_messageItems.TryGetValue(message, out var item)) _messageItems[message] = item = new ChatItem(this, ChatItemKind.Message, message);
            item.IsGroupStart = previous == null || !SameGroup(previous, message);
            item.IsLast = false;
            desired.Add(item);
            messageItems.Add(item);
            previous = message;
        }
        for (var i = 0; i < messageItems.Count; i++)
        {
            var next = i + 1 < messageItems.Count ? messageItems[i + 1] : null;
            // A date or the unread line between two messages starts a new group for the next one already (previous was reset).
            messageItems[i].IsGroupEnd = next == null || next.IsGroupStart;
        }
        if (messageItems.Count > 0) messageItems[^1].IsLast = true;

        var typing = TypingLabel();
        if (typing.Length > 0)
        {
            _typingItem ??= new ChatItem(this, ChatItemKind.Typing);
            _typingItem.Text = typing;
            desired.Add(_typingItem);
        }

        // Prune what is gone.
        if (_messageItems.Count > source.Count)
        {
            var alive = new HashSet<ChatMessage>(source);
            foreach (var key in _messageItems.Keys.Where(k => !alive.Contains(k)).ToList()) _messageItems.Remove(key);
        }
        foreach (var key in _dateItems.Keys.Where(k => !usedDates.Contains(k)).ToList()) _dateItems.Remove(key);

        Sync(desired);
        UpdateEmpty();
    }

    private void Sync(List<ChatItem> desired)
    {
        var wanted = new HashSet<ChatItem>(desired);
        for (var i = _rows.Count - 1; i >= 0; i--)
        {
            if (!wanted.Contains(_rows[i])) _rows.RemoveAt(i);
        }
        for (var i = 0; i < desired.Count; i++)
        {
            if (i < _rows.Count && ReferenceEquals(_rows[i], desired[i])) continue;
            var existing = _rows.IndexOf(desired[i]);
            if (existing >= 0) _rows.Move(existing, i);
            else _rows.Insert(i, desired[i]);
        }
    }

    private void UpdateEmpty()
    {
        if (_empty == null) return;
        _empty.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------------------------------------------------------------------------------------------------------------- scrolling

    private VirtualizingStackPanel? ItemsPanel => _itemsControl == null ? null : FindChild<VirtualizingStackPanel>(_itemsControl);

    private static T? FindChild<T>(DependencyObject parent) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(parent);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) return match;
            var found = FindChild<T>(child);
            if (found != null) return found;
        }
        return null;
    }

    private void OnScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (_scroll == null) return;
        var atBottom = _scroll.VerticalOffset >= _scroll.ScrollableHeight - 2;
        if (e.VerticalChange < 0 && !atBottom) _stick = false;
        else if (e.VerticalChange > 0 && atBottom) _stick = true;
        else if (e.ExtentHeightChange == 0 && e.ViewportHeightChange == 0) _stick = atBottom;

        if ((e.ExtentHeightChange != 0 || e.ViewportHeightChange != 0) && _stick && AutoScroll && !atBottom)
        {
            _scroll.ScrollToBottom();
            atBottom = true;
        }
        if (atBottom != IsAtBottom) SetValue(IsAtBottomPropertyKey, atBottom);
        if (atBottom && UnreadCount > 0) SetUnread(0);
        UpdateToBottom();

        if (HasMoreHistory && !IsLoadingOlder && !_loadOlderRaised && _scroll.VerticalOffset < 40 && _scroll.ScrollableHeight > 0 && e.VerticalChange <= 0)
        {
            _loadOlderRaised = true;
            LoadOlderRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private void SetUnread(int value)
    {
        if (value == UnreadCount) return;
        SetValue(UnreadCountPropertyKey, value);
        UpdateToBottom();
    }

    private void UpdateToBottom()
    {
        if (_toBottom != null) _toBottom.Visibility = IsAtBottom && UnreadCount == 0 ? Visibility.Collapsed : (_scroll != null && _scroll.ScrollableHeight > 0 ? Visibility.Visible : Visibility.Collapsed);
        if (_badge != null && _badgeText != null)
        {
            _badge.Visibility = UnreadCount > 0 ? Visibility.Visible : Visibility.Collapsed;
            _badgeText.Text = UnreadCount > 99 ? "99+" : UnreadCount.ToString(CultureInfo.CurrentCulture);
        }
    }

    /// <summary>Scrolls to the newest message and keeps following new ones.</summary>
    public void ScrollToEnd()
    {
        _stick = true;
        ScheduleScrollToEnd();
        _firstUnread = null;
        SetUnread(0);
        Rebuild();
    }

    private void ScheduleScrollToEnd()
    {
        if (_scroll == null) return;
        _scroll.ScrollToBottom();
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (_scroll == null || !_stick) return;
            _scroll.UpdateLayout();
            _scroll.ScrollToBottom();
        });
    }

    /// <summary>Scrolls to a message and flashes it.</summary>
    public bool ScrollToMessage(ChatMessage message, bool highlight = true)
    {
        if (_itemsControl == null || _scroll == null || !_messageItems.TryGetValue(message, out var item)) return false;
        var index = _rows.IndexOf(item);
        if (index < 0) return false;
        _stick = false;
        ItemsPanel?.BringIndexIntoViewPublic(index);
        _itemsControl.UpdateLayout();
        if (_itemsControl.ItemContainerGenerator.ContainerFromIndex(index) is FrameworkElement container)
        {
            var y = container.TransformToAncestor(_scroll).Transform(new Point(0, 0)).Y;
            _scroll.ScrollToVerticalOffset(Math.Max(0, _scroll.VerticalOffset + y - Math.Max(0, (_scroll.ViewportHeight - container.ActualHeight) / 3)));
            _itemsControl.UpdateLayout();
        }
        if (highlight) item.Highlight = ++_highlightCounter;
        return true;
    }

    /// <summary>Forgets the "New messages" line and the unread count.</summary>
    public void MarkAllRead()
    {
        _firstUnread = null;
        SetUnread(0);
        Rebuild();
    }

    private (ChatItem Item, double Y)? CaptureAnchor()
    {
        if (_itemsControl == null || _scroll == null || ItemsPanel is not { } panel) return null;
        foreach (UIElement child in panel.Children)
        {
            if (child is not FrameworkElement element || element.DataContext is not ChatItem item) continue;
            var y = element.TransformToAncestor(_scroll).Transform(new Point(0, 0)).Y;
            if (y + element.ActualHeight > 0) return (item, y);
        }
        return null;
    }

    private void RestoreAnchor((ChatItem Item, double Y)? anchor)
    {
        if (anchor == null || _itemsControl == null || _scroll == null) return;
        var index = _rows.IndexOf(anchor.Value.Item);
        if (index < 0) return;
        _stick = false;
        _itemsControl.UpdateLayout();
        ItemsPanel?.BringIndexIntoViewPublic(index);
        _itemsControl.UpdateLayout();
        if (_itemsControl.ItemContainerGenerator.ContainerFromIndex(index) is FrameworkElement container)
        {
            var y = container.TransformToAncestor(_scroll).Transform(new Point(0, 0)).Y;
            _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset + y - anchor.Value.Y);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------- header, composer state

    private void UpdateHeader()
    {
        if (_header == null) return;
        var has = !string.IsNullOrEmpty(Title) || !string.IsNullOrEmpty(Subtitle) || HeaderContent != null;
        _header.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        if (_title != null) _title.Visibility = string.IsNullOrEmpty(Title) ? Visibility.Collapsed : Visibility.Visible;
        if (_subtitle != null) _subtitle.Visibility = string.IsNullOrEmpty(Subtitle) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateComposerVisibility()
    {
        if (_composer != null) _composer.Visibility = IsReadOnly ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateComposerState()
    {
        if (_input != null)
        {
            _input.MaxLength = Math.Max(0, MaxLength);
            _input.MaxLines = Math.Max(1, MaxComposerLines);
        }
        if (GetTemplateChild("PART_Attach") is UIElement attach) attach.Visibility = AllowAttachments ? Visibility.Visible : Visibility.Collapsed;
        if (_sendButton != null) _sendButton.Visibility = IsGenerating ? Visibility.Collapsed : Visibility.Visible;
        if (_stopButton != null) _stopButton.Visibility = IsGenerating ? Visibility.Visible : Visibility.Collapsed;
        UpdateSendEnabled();
        UpdateCounter();
    }

    private void UpdateSendEnabled()
    {
        if (_sendButton != null) _sendButton.IsEnabled = !IsReadOnly && ((_input?.Text.Trim().Length ?? 0) > 0 || _pending.Count > 0);
    }

    private void UpdatePlaceholder()
    {
        if (_placeholder != null) _placeholder.Visibility = string.IsNullOrEmpty(_input?.Text) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateCounter()
    {
        if (_counter == null) return;
        var length = _input?.Text.Length ?? 0;
        if (MaxLength > 0 && length >= MaxLength * 0.8)
        {
            _counter.Visibility = Visibility.Visible;
            _counter.Text = length + " / " + MaxLength;
            if (length >= MaxLength) _counter.SetResourceReference(TextBlock.ForegroundProperty, "Tessel.DangerBrush");
            else _counter.SetResourceReference(TextBlock.ForegroundProperty, "Tessel.TextTertiaryBrush");
        }
        else _counter.Visibility = Visibility.Collapsed;
    }

    /// <summary>Puts the keyboard focus into the composer.</summary>
    public void FocusInput() => _input?.Focus();

    /// <summary>Inserts text at the caret of the composer.</summary>
    public void InsertText(string text)
    {
        if (_input == null || string.IsNullOrEmpty(text)) return;
        var start = _input.SelectionStart;
        _input.SelectedText = text;
        _input.CaretIndex = start + text.Length;
        _input.Focus();
    }

    private void OnDraftChanged(string value)
    {
        if (_syncingDraft || _input == null) return;
        if (_input.Text != value) _input.Text = value ?? string.Empty;
    }

    // ---------------------------------------------------------------------------------------------------------------- composer input

    private void OnInputTextChanged(object sender, TextChangedEventArgs e)
    {
        _syncingDraft = true;
        try
        {
            SetCurrentValue(DraftTextProperty, _input!.Text);
        }
        finally
        {
            _syncingDraft = false;
        }
        UpdatePlaceholder();
        UpdateSendEnabled();
        UpdateCounter();
        UpdateSuggestions();
        if (_input.Text.Length > 0 && DateTime.UtcNow - _lastTypingRaised > TimeSpan.FromSeconds(3))
        {
            _lastTypingRaised = DateTime.UtcNow;
            UserTyping?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnInputSelectionChanged(object sender, RoutedEventArgs e)
    {
        if (!_syncingSuggest) UpdateSuggestions();
    }

    private void OnInputKeyDown(object sender, KeyEventArgs e)
    {
        if (_input == null) return;
        var suggestOpen = _suggestPopup is { IsOpen: true } && _suggestList is { Items.Count: > 0 };
        if (suggestOpen)
        {
            switch (e.Key)
            {
                case Key.Down:
                    _suggestList!.SelectedIndex = Math.Min(_suggestList.Items.Count - 1, _suggestList.SelectedIndex + 1);
                    _suggestList.ScrollIntoView(_suggestList.SelectedItem);
                    e.Handled = true;
                    return;
                case Key.Up:
                    _suggestList!.SelectedIndex = Math.Max(0, _suggestList.SelectedIndex - 1);
                    _suggestList.ScrollIntoView(_suggestList.SelectedItem);
                    e.Handled = true;
                    return;
                case Key.Tab:
                case Key.Enter:
                    if (!Keyboard.IsKeyDown(Key.LeftShift) && !Keyboard.IsKeyDown(Key.RightShift))
                    {
                        AcceptSuggestion(_suggestList!.SelectedItem as ChatSuggestItem);
                        e.Handled = true;
                        return;
                    }
                    break;
                case Key.Escape:
                    _suggestPopup!.IsOpen = false;
                    e.Handled = true;
                    return;
            }
        }

        switch (e.Key)
        {
            case Key.Enter:
                var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
                var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
                if (SendOnEnter ? !shift : ctrl)
                {
                    Submit();
                    e.Handled = true;
                }
                else if (!SendOnEnter && ctrl) e.Handled = true;
                break;
            case Key.Escape:
                if (_editing != null)
                {
                    CancelEditing();
                    e.Handled = true;
                }
                else if (_replyTo != null)
                {
                    CancelReply();
                    e.Handled = true;
                }
                break;
            case Key.Up:
                if (_input.Text.Length == 0 && _editing == null && AllowEditing && !IsReadOnly && _pending.Count == 0)
                {
                    var last = Messages?.LastOrDefault(m => m.Kind == ChatMessageKind.Normal && !m.IsDeleted && IsMine(m));
                    if (last != null)
                    {
                        StartEditing(last);
                        e.Handled = true;
                    }
                }
                break;
            case Key.V when (Keyboard.Modifiers & ModifierKeys.Control) != 0:
                if (AllowAttachments && TryPasteAttachments()) e.Handled = true;
                break;
        }
    }

    private void OnInputPasting(object sender, DataObjectPastingEventArgs e)
    {
        // Pasted pictures and files (the menu and Shift+Insert come here too) become attachments instead of text.
        if (!AllowAttachments) return;
        if (e.DataObject.GetDataPresent(DataFormats.FileDrop) || (e.DataObject.GetDataPresent(DataFormats.Bitmap) && !e.DataObject.GetDataPresent(DataFormats.UnicodeText)))
        {
            if (AddFromDataObject(e.DataObject)) e.CancelCommand();
        }
    }

    private bool TryPasteAttachments()
    {
        try
        {
            if (Clipboard.ContainsFileDropList() || (Clipboard.ContainsImage() && !Clipboard.ContainsText()))
            {
                var data = Clipboard.GetDataObject();
                return data != null && AddFromDataObject(data);
            }
        }
        catch (System.Runtime.InteropServices.COMException)
        {
        }
        return false;
    }

    private bool AddFromDataObject(IDataObject data)
    {
        var added = false;
        if (data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] files)
        {
            foreach (var file in files.Where(System.IO.File.Exists)) added |= AddAttachment(ChatAttachment.FromFile(file));
        }
        else if (data.GetData(DataFormats.Bitmap) is BitmapSource bitmap)
        {
            if (!bitmap.IsFrozen && bitmap.CanFreeze) bitmap.Freeze();
            added |= AddAttachment(ChatAttachment.FromImage(bitmap, "pasted-image.png"));
        }
        return added;
    }

    protected override void OnDragOver(DragEventArgs e)
    {
        base.OnDragOver(e);
        e.Effects = AllowAttachments && !IsReadOnly && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    protected override void OnDrop(DragEventArgs e)
    {
        base.OnDrop(e);
        if (AllowAttachments && !IsReadOnly && AddFromDataObject(e.Data)) FocusInput();
        e.Handled = true;
    }

    // ---------------------------------------------------------------------------------------------------------------- attachments

    /// <summary>Adds a file or picture to the composer. Returns false when the limit is reached.</summary>
    public bool AddAttachment(ChatAttachment attachment)
    {
        if (_pending.Count >= MaxAttachments) return false;
        _pending.Add(attachment);
        return true;
    }

    public void ClearAttachments() => _pending.Clear();

    private void OnAttachClick(object sender, RoutedEventArgs e)
    {
        var args = new ChatAttachRequestedEventArgs();
        AttachRequested?.Invoke(this, args);
        if (args.Handled) return;
        var dialog = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Title = "Attach files" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
        {
            foreach (var file in dialog.FileNames) AddAttachment(ChatAttachment.FromFile(file));
        }
        FocusInput();
    }

    private void OnPendingChanged()
    {
        UpdateSendEnabled();
        if (_attachmentPanel == null) return;
        _attachmentPanel.Children.Clear();
        foreach (var attachment in _pending.ToList())
        {
            var chip = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(6, 5, 4, 5), Margin = new Thickness(0, 0, 6, 6) };
            chip.SetResourceReference(Border.BackgroundProperty, "Tessel.SubtleBrush");
            chip.SetResourceReference(Border.BorderBrushProperty, "Tessel.BorderBrush");
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            if (attachment.Kind == ChatAttachmentKind.Image && attachment.Image != null)
            {
                row.Children.Add(new Border
                {
                    Width = 34,
                    Height = 34,
                    CornerRadius = new CornerRadius(5),
                    Margin = new Thickness(0, 0, 8, 0),
                    Background = new ImageBrush(attachment.Image) { Stretch = Stretch.UniformToFill },
                });
            }
            else
            {
                var icon = new TextBlock { Text = attachment.Kind == ChatAttachmentKind.Image ? "" : "", FontSize = 20, Margin = new Thickness(4, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
                icon.SetResourceReference(TextBlock.FontFamilyProperty, "Tessel.IconFontFamily");
                icon.SetResourceReference(TextBlock.ForegroundProperty, "Tessel.AccentBrush");
                row.Children.Add(icon);
            }
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, MaxWidth = 180 };
            text.Children.Add(new TextBlock { Text = attachment.Name, FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis });
            if (attachment.SizeText.Length > 0)
            {
                var size = new TextBlock { Text = attachment.SizeText, FontSize = 11 };
                size.SetResourceReference(TextBlock.ForegroundProperty, "Tessel.TextTertiaryBrush");
                text.Children.Add(size);
            }
            row.Children.Add(text);
            var remove = new Button { Content = "", Width = 24, Height = 24, MinHeight = 0, Margin = new Thickness(6, 0, 0, 0), ToolTip = "Remove", Focusable = false };
            remove.SetResourceReference(StyleProperty, "Tessel.Button.Icon");
            remove.FontSize = 10;
            var captured = attachment;
            remove.Click += (_, _) => _pending.Remove(captured);
            row.Children.Add(remove);
            chip.Child = row;
            _attachmentPanel.Children.Add(chip);
        }
        _attachmentPanel.Visibility = _pending.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------------------------------------------------------------------------------------------------------------- reply, edit

    private bool IsMine(ChatMessage message) => CurrentUser != null && message.Author != null && message.Author.Equals(CurrentUser);

    /// <summary>Starts an answer to a message (a quote shows above the composer).</summary>
    public void StartReply(ChatMessage message)
    {
        if (IsReadOnly) return;
        CancelEditing();
        _replyTo = message;
        if (_replyBar != null)
        {
            _replyBar.Visibility = Visibility.Visible;
            if (_replyTitle != null) _replyTitle.Text = "Replying to " + (message.Author?.Name ?? "message");
            if (_replyText != null) _replyText.Text = message.Text.Length > 0 ? ChatRichText.ToPlainText(message.Text) : message.Attachments.Count > 0 ? message.Attachments[0].Name : string.Empty;
        }
        FocusInput();
    }

    public void CancelReply()
    {
        _replyTo = null;
        if (_replyBar != null) _replyBar.Visibility = Visibility.Collapsed;
    }

    /// <summary>Starts editing one of your messages (its text goes into the composer); returns false for messages of others.</summary>
    public bool StartEditing(ChatMessage message)
    {
        if (IsReadOnly || !AllowEditing || message.IsDeleted || message.Kind != ChatMessageKind.Normal || !IsMine(message) || _input == null) return false;
        CancelReply();
        if (_editing == null) _draftBeforeEdit = _input.Text;
        _editing = message;
        if (_editBar != null) _editBar.Visibility = Visibility.Visible;
        _input.Text = message.Text;
        _input.CaretIndex = _input.Text.Length;
        FocusInput();
        return true;
    }

    public void CancelEditing()
    {
        if (_editing == null) return;
        _editing = null;
        if (_editBar != null) _editBar.Visibility = Visibility.Collapsed;
        if (_input != null) _input.Text = _draftBeforeEdit;
        _draftBeforeEdit = string.Empty;
    }

    // ---------------------------------------------------------------------------------------------------------------- submit

    private void OnSendClick(object sender, RoutedEventArgs e) => Submit();

    /// <summary>Sends what is in the composer (what the Enter key does).</summary>
    public void Submit()
    {
        if (_input == null || IsReadOnly) return;
        var text = _input.Text.Trim();
        if (text.Length == 0 && _pending.Count == 0) return;

        var attachments = _pending.ToList();
        var args = new ChatSubmitEventArgs(text, attachments, _replyTo, _editing);
        if (_editing == null && text.StartsWith('/') && Commands != null)
        {
            var word = text.Split(' ', 2)[0][1..];
            args.Command = Commands.FirstOrDefault(c => string.Equals(c.Name, word, StringComparison.OrdinalIgnoreCase));
        }
        MessageSubmitted?.Invoke(this, args);
        if (!args.Handled)
        {
            if (_editing != null)
            {
                var edited = _editing;
                if (edited.Text != text)
                {
                    edited.Text = text;
                    edited.IsEdited = true;
                    MessageEdited?.Invoke(this, new ChatMessageEventArgs(edited));
                }
            }
            else if (Messages != null)
            {
                var message = new ChatMessage(CurrentUser, text) { ReplyTo = _replyTo, Status = ChatMessageStatus.Sent };
                foreach (var attachment in attachments) message.Attachments.Add(attachment);
                Messages.Add(message);
            }
        }

        _editing = null;
        _draftBeforeEdit = string.Empty;
        if (_editBar != null) _editBar.Visibility = Visibility.Collapsed;
        CancelReply();
        _pending.Clear();
        _input.Text = string.Empty;
        _firstUnread = null;
        FocusInput();
    }

    // ---------------------------------------------------------------------------------------------------------------- suggestions (mentions, commands, emoji)

    private void UpdateSuggestions()
    {
        if (_input == null || _suggestPopup == null || _suggestList == null) return;
        var caret = Math.Min(_input.CaretIndex, _input.Text.Length);
        var before = _input.Text[..caret];
        var items = new List<ChatSuggestItem>();
        (int, int)? range = null;

        var command = CommandToken.Match(before);
        var mention = MentionToken.Match(before);
        var emoji = EmojiToken.Match(before);
        if (command.Success && Commands is { Count: > 0 })
        {
            var query = command.Groups[1].Value;
            items.AddRange(Commands
                .Where(c => c.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
                .OrderBy(c => c.Name.StartsWith(query, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .Select(c => new ChatSuggestItem { Lead = "/", Title = c.Name + (c.Arguments != null ? " " + c.Arguments : string.Empty), Detail = c.Description, Insert = "/" + c.Name + " " }));
            range = (command.Index, command.Length);
        }
        else if (mention.Success && Users is { Count: > 0 })
        {
            var query = mention.Groups[1].Value;
            items.AddRange(Users
                .Where(u => !u.Equals(CurrentUser) && u.Name.Replace(' ', '_').Contains(query, StringComparison.OrdinalIgnoreCase))
                .OrderBy(u => u.Name.StartsWith(query, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .Take(8)
                .Select(u => new ChatSuggestItem { Title = u.Name, Detail = u.IsBot ? "Bot" : string.Empty, User = u, Insert = "@" + u.Name.Replace(' ', '_') + " " }));
            range = (mention.Index, mention.Length);
        }
        else if (emoji.Success)
        {
            var query = emoji.Groups[1].Value;
            items.AddRange(ChatRichText.Emojis
                .Where(p => p.Key.Contains(query, StringComparison.OrdinalIgnoreCase))
                .OrderBy(p => p.Key.StartsWith(query, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .Take(8)
                .Select(p => new ChatSuggestItem { Lead = p.Value, Title = ":" + p.Key + ":", Insert = p.Value }));
            range = (emoji.Index, emoji.Length);
        }

        if (items.Count == 0 || range == null)
        {
            _suggestPopup.IsOpen = false;
            _suggestRange = null;
            return;
        }
        _suggestRange = range;
        _suggestList.ItemsSource = items;
        _suggestList.SelectedIndex = 0;
        if (_inputBorder != null) _suggestList.MinWidth = Math.Min(320, _inputBorder.ActualWidth);
        _suggestPopup.IsOpen = true;
    }

    private void OnSuggestClicked(object sender, MouseButtonEventArgs e)
    {
        var element = e.OriginalSource as DependencyObject;
        while (element != null && element is not ListBoxItem) element = VisualTreeHelper.GetParent(element);
        if (element is ListBoxItem { DataContext: ChatSuggestItem item })
        {
            AcceptSuggestion(item);
            e.Handled = true;
        }
    }

    private void AcceptSuggestion(ChatSuggestItem? item)
    {
        if (item == null || _input == null || _suggestRange == null)
        {
            if (_suggestPopup != null) _suggestPopup.IsOpen = false;
            return;
        }
        var (start, length) = _suggestRange.Value;
        _syncingSuggest = true;
        try
        {
            _input.Select(start, length);
            _input.SelectedText = item.Insert;
            _input.CaretIndex = start + item.Insert.Length;
        }
        finally
        {
            _syncingSuggest = false;
        }
        if (_suggestPopup != null) _suggestPopup.IsOpen = false;
        _input.Focus();
    }

    // ---------------------------------------------------------------------------------------------------------------- emoji picker

    private void BuildEmojiGrid()
    {
        if (_emojiGrid == null) return;
        _emojiGrid.Children.Clear();
        foreach (var emoji in EmojiPalette)
        {
            var button = new Button { Content = emoji, Width = 36, Height = 34, MinHeight = 0, Padding = new Thickness(0), FontSize = 18, FontFamily = new FontFamily("Segoe UI Emoji, Segoe UI"), Focusable = false };
            button.SetResourceReference(StyleProperty, "Tessel.Button.Subtle");
            var text = emoji;
            button.Click += (_, _) => PickEmoji(text);
            _emojiGrid.Children.Add(button);
        }
    }

    private void ToggleComposerEmoji(FrameworkElement target)
    {
        if (_emojiPopup == null) return;
        if (DateTime.UtcNow - _emojiClosedAt < TimeSpan.FromMilliseconds(200)) return;
        _emojiMessage = null;
        _emojiClosed = null;
        _emojiPopup.PlacementTarget = target;
        _emojiPopup.Placement = PlacementMode.Top;
        _emojiPopup.IsOpen = true;
    }

    internal void OpenEmojiPicker(ChatMessage message, FrameworkElement target, Action closed)
    {
        if (_emojiPopup == null) return;
        _emojiMessage = message;
        _emojiClosed = closed;
        _emojiPopup.PlacementTarget = target;
        _emojiPopup.Placement = PlacementMode.Bottom;
        _emojiPopup.IsOpen = true;
    }

    private void PickEmoji(string emoji)
    {
        if (_emojiPopup != null) _emojiPopup.IsOpen = false;
        if (_emojiMessage != null) ToggleReaction(_emojiMessage, emoji);
        else InsertText(emoji);
    }

    private void OnEmojiClosed(object? sender, EventArgs e)
    {
        _emojiClosedAt = DateTime.UtcNow;
        var closed = _emojiClosed;
        _emojiClosed = null;
        _emojiMessage = null;
        closed?.Invoke();
    }

    // ---------------------------------------------------------------------------------------------------------------- actions used by the rows

    /// <summary>Adds or removes the reaction of the current user.</summary>
    public void ToggleReaction(ChatMessage message, string emoji)
    {
        if (CurrentUser == null || !AllowReactions || message.IsDeleted) return;
        var added = message.ToggleReaction(emoji, CurrentUser);
        ReactionToggled?.Invoke(this, new ChatReactionEventArgs(message, emoji, added));
    }

    internal ChatRichContext CreateRichContext(bool onAccent, ChatMessage message) => new()
    {
        OnAccent = onAccent,
        CurrentUser = CurrentUser,
        FontSize = FontSize,
        LinkClicked = url => RaiseLink(url, message),
    };

    internal void RaiseLink(string url, ChatMessage? message)
    {
        var args = new ChatLinkEventArgs(url, message);
        LinkClicked?.Invoke(this, args);
        if (args.Handled) return;
        if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
            }
        }
    }

    internal void RaiseAttachment(ChatAttachment attachment, ChatMessage message) =>
        AttachmentClicked?.Invoke(this, new ChatAttachmentEventArgs(attachment, message));

    internal void RaiseRetry(ChatMessage message) => RetryRequested?.Invoke(this, new ChatMessageEventArgs(message));

    internal void UseSuggestion(ChatMessage message, string suggestion)
    {
        var args = new ChatSuggestionEventArgs(message, suggestion);
        SuggestionClicked?.Invoke(this, args);
        if (args.Handled || IsReadOnly || _input == null) return;
        _input.Text = suggestion;
        Submit();
    }

    /// <summary>Deletes a message the way the menu does.</summary>
    public void DeleteMessage(ChatMessage message)
    {
        var args = new ChatMessageEventArgs(message);
        MessageDeleting?.Invoke(this, args);
        if (args.Handled) return;
        message.IsDeleted = true;
        message.IsStreaming = false;
        message.IsPinned = false;
        message.Suggestions = [];
        message.Attachments.Clear();
        message.Reactions.Clear();
        message.Text = string.Empty;
    }

    private static MenuItem MenuEntry(string header, string glyph, Action action, bool danger = false)
    {
        var icon = new TextBlock { Text = glyph, FontSize = 14 };
        icon.SetResourceReference(TextBlock.FontFamilyProperty, "Tessel.IconFontFamily");
        if (danger) icon.SetResourceReference(TextBlock.ForegroundProperty, "Tessel.DangerBrush");
        var item = new MenuItem { Header = header, Icon = icon };
        item.Click += (_, _) => action();
        return item;
    }

    internal void BuildMenu(ChatMessage message, ContextMenu menu)
    {
        if (message.Kind == ChatMessageKind.System) return;
        var mine = IsMine(message);
        if (!message.IsDeleted)
        {
            if (AllowReplies && !IsReadOnly) menu.Items.Add(MenuEntry("Reply", "", () => StartReply(message)));
            if (message.Text.Length > 0) menu.Items.Add(MenuEntry("Copy text", "", () => CopyText(message.Text)));
            if (mine && AllowEditing && !IsReadOnly && message.Text.Length > 0) menu.Items.Add(MenuEntry("Edit", "", () => StartEditing(message)));
            if (AllowPinning && !IsReadOnly) menu.Items.Add(MenuEntry(message.IsPinned ? "Unpin" : "Pin", "", () => message.IsPinned = !message.IsPinned));
            if (mine && AllowDeleting && !IsReadOnly)
            {
                menu.Items.Add(new Separator());
                menu.Items.Add(MenuEntry("Delete", "", () => DeleteMessage(message), danger: true));
            }
        }
        MessageMenuOpening?.Invoke(this, new ChatMenuEventArgs(message, menu));
    }

    private static void CopyText(string text)
    {
        try
        {
            Clipboard.SetDataObject(text, true);
        }
        catch (System.Runtime.InteropServices.COMException)
        {
        }
    }

    // ---------------------------------------------------------------------------------------------------------------- test hooks

    internal IReadOnlyList<ChatItem> Rows => _rows;

    internal ScrollViewer? Scroller => _scroll;

    internal TextBox? InputBox => _input;

    internal ListBox? SuggestList => _suggestList;

    internal Popup? SuggestPopup => _suggestPopup;

    internal Popup? EmojiPopup => _emojiPopup;
}
