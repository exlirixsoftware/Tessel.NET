using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Tessel.NET.Controls;

namespace Tessel.Gallery.Pages;

public partial class ChatPage : UserControl
{
    private static readonly string[] Replies =
    [
        "Sounds good to me.",
        "Can we talk about it in the stand-up? :eyes:",
        "I pushed the change, please take a look when you have a minute.",
        "Haha, yes :joy: exactly what I thought.",
        "Let me check the **build** first, then I will get back to you.",
        "Thanks! :tada: Shipping it today.",
        "Could you write a short note about it in the doc? `docs/changes.md` is the place.",
        "I like the idea. One question: what happens with `null` here?",
    ];

    private readonly ChatUser _me = new("You", "me") { Presence = AvatarPresence.Online };
    private readonly ChatUser _alice = new("Alice", "alice") { Presence = AvatarPresence.Online };
    private readonly ChatUser _bob = new("Bob", "bob") { Presence = AvatarPresence.Away };
    private readonly ChatUser _bot = new("Assistant", "assistant") { IsBot = true };
    private readonly Random _random = new();
    private int _olderPages;
    private int _replyIndex;
    private bool _ready;

    private DispatcherTimer? _streamTimer;
    private ChatMessage? _streaming;

    public ChatPage()
    {
        InitializeComponent();
        HeaderAvatars.ItemsSource = new[] { _alice, _bob, _me };
        HeaderAvatars.DisplayMemberPath = "Name";
        HeaderAvatars.AvatarSize = 30;

        Messenger.CurrentUser = _me;
        Messenger.Users!.Add(_alice);
        Messenger.Users.Add(_bob);
        Messenger.Commands!.Add(new ChatCommand("shrug", "Adds a shrug"));
        Messenger.Commands.Add(new ChatCommand("giphy", "Searches for a picture", "<text>"));
        Messenger.MessageSubmitted += OnMessengerSubmitted;
        Messenger.LoadOlderRequested += OnLoadOlder;
        Messenger.ReactionToggled += (_, e) => MessengerInfo.Text = $"Reaction {e.Emoji} {(e.Added ? "added to" : "removed from")} a message of {e.Message.Author?.Name}.";
        Messenger.MessageEdited += (_, e) => MessengerInfo.Text = "Edited: " + e.Message.Text;
        Messenger.MessageDeleting += (_, e) => MessengerInfo.Text = "Deleting a message of " + e.Message.Author?.Name + " (the view marks it as deleted).";
        Messenger.AttachmentClicked += (_, e) => MessengerInfo.Text = "Attachment clicked: " + e.Attachment.Name;
        Messenger.LinkClicked += (_, e) => MessengerInfo.Text = "Link clicked: " + e.Url;
        Messenger.UserTyping += (_, _) => MessengerInfo.Text = "UserTyping raised: tell the others that you are typing.";
        Messenger.RetryRequested += (_, e) =>
        {
            e.Message.Status = ChatMessageStatus.Sending;
            Later(900, () => e.Message.Status = ChatMessageStatus.Delivered);
        };
        ResetMessenger();

        Assistant.CurrentUser = _me;
        Assistant.Users!.Add(_bot);
        Assistant.Commands!.Add(new ChatCommand("clear", "Clears the conversation"));
        Assistant.Commands.Add(new ChatCommand("help", "Shows what you can ask"));
        Assistant.Commands.Add(new ChatCommand("code", "Shows a code example"));
        Assistant.AllowReplies = false;
        Assistant.MessageSubmitted += OnAssistantSubmitted;
        Assistant.StopRequested += (_, _) => StopStreaming();
        Assistant.SuggestionClicked += (_, e) => e.Handled = false;
        _ready = true;
    }

    private void Later(int milliseconds, Action action)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            action();
        };
        timer.Start();
    }

    // ---------------------------------------------------------------------------------------------------------------- messenger

    private void ResetMessenger()
    {
        _olderPages = 0;
        _replyIndex = 0;
        Messenger.Clear();
        var yesterday = DateTimeOffset.Now.Date.AddDays(-1).AddHours(16);
        var today = DateTimeOffset.Now.AddMinutes(-42);
        var hello = new ChatMessage(_alice, "Morning all! I finished the first pass of the **new layout**. Could you take a look?", yesterday);
        var pinned = new ChatMessage(_alice, "Reminder: the review is on Friday at 10:00. :wave:", yesterday.AddMinutes(2)) { IsPinned = true };
        hello.ToggleReaction("\U0001F44D", _bob);
        var answer = new ChatMessage(_me, "Looks great! I have only one remark about the header.", yesterday.AddMinutes(30)) { Status = ChatMessageStatus.Read };
        var question = new ChatMessage(_bob, "Which one, the sticky one? I thought it was fine.", today) { ReplyTo = answer };
        var code = new ChatMessage(_alice, "Here is how I solved it:\n\n```csharp\nvar header = new Header { Sticky = false };\nheader.Margin = new Thickness(0, 8, 0, 8);\n```\n\nNothing else changed. Details in [the doc](https://example.com/header) or just ask @Bob.", today.AddMinutes(3));
        Messenger.AddMessages([hello, pinned, answer, ChatMessage.System("Bob joined the conversation", today.AddMinutes(-1)), question, code]);
        Messenger.AddMessage(new ChatMessage(_me, "Perfect, thank you both!", today.AddMinutes(8)) { Status = ChatMessageStatus.Delivered });
        Messenger.HasMoreHistory = true;
        MessengerInfo.Text = "Scroll to the top to load older messages (3 pages). Hover a message for the actions, right click for the menu, press Up in the empty composer to edit your last message.";
    }

    private void OnMessengerSubmitted(object? sender, ChatSubmitEventArgs e)
    {
        if (e.EditedMessage != null) return;
        if (e.Command?.Name == "shrug")
        {
            e.Handled = true;
            Messenger.AddMessage(new ChatMessage(_me, e.Text.Length > 7 ? e.Text[7..] + " ¯\\_(ツ)_/¯" : "¯\\_(ツ)_/¯") { Status = ChatMessageStatus.Sent });
            return;
        }
        // The view adds the message; follow it with a status change and a reply from Alice.
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            var sent = Messenger.Messages!.LastOrDefault(m => Equals(m.Author, _me));
            if (sent == null) return;
            sent.Status = ChatMessageStatus.Sending;
            Later(500, () => sent.Status = ChatMessageStatus.Delivered);
            Later(1300, () =>
            {
                sent.Status = ChatMessageStatus.Read;
                Messenger.SetTyping(_alice, true);
            });
            Later(3200, () =>
            {
                Messenger.SetTyping(_alice, false);
                Messenger.AddMessage(new ChatMessage(_alice, Replies[_replyIndex++ % Replies.Length]));
            });
        });
    }

    private void OnLoadOlder(object? sender, EventArgs e)
    {
        Messenger.IsLoadingOlder = true;
        Later(800, () =>
        {
            var older = new List<ChatMessage>();
            var end = (Messenger.Messages!.FirstOrDefault()?.Timestamp ?? DateTimeOffset.Now).AddMinutes(-3);
            for (var i = 0; i < 24; i++)
            {
                var author = i % 5 == 0 ? _bob : _alice;
                older.Add(new ChatMessage(author, $"Older message {_olderPages * 24 + 24 - i}: " + Replies[(i + _olderPages) % Replies.Length], end.AddMinutes(-(24 - i) * 7)));
            }
            Messenger.IsLoadingOlder = false;
            Messenger.PrependMessages(older);
            _olderPages++;
            Messenger.HasMoreHistory = _olderPages < 3;
            if (!Messenger.HasMoreHistory) Messenger.Messages!.Insert(0, ChatMessage.System("This is the start of the conversation", Messenger.Messages[0].Timestamp.AddMinutes(-1)));
        });
    }

    private void OnIncoming(object sender, RoutedEventArgs e)
    {
        Messenger.SetTyping(_bob, true);
        Later(1200, () =>
        {
            Messenger.SetTyping(_bob, false);
            Messenger.AddMessage(new ChatMessage(_bob, Replies[_random.Next(Replies.Length)]));
        });
    }

    private void OnBurst(object sender, RoutedEventArgs e)
    {
        for (var i = 0; i < 3; i++)
        {
            var index = i;
            Later(250 + i * 500, () => Messenger.AddMessage(new ChatMessage(index == 1 ? _bob : _alice, Replies[_random.Next(Replies.Length)])));
        }
    }

    private void OnFailed(object sender, RoutedEventArgs e) =>
        Messenger.AddMessage(new ChatMessage(_me, "This message could not be sent.", DateTimeOffset.Now) { Status = ChatMessageStatus.Failed });

    private void OnJump(object sender, RoutedEventArgs e)
    {
        if (Messenger.Messages!.Count > 0) Messenger.ScrollToMessage(Messenger.Messages.First(m => m.Kind == ChatMessageKind.Normal));
    }

    private void OnMarkRead(object sender, RoutedEventArgs e) => Messenger.MarkAllRead();

    private void OnResetMessenger(object sender, RoutedEventArgs e) => ResetMessenger();

    private void OnOptionsChanged(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        Messenger.Layout = FlatSwitch.IsChecked == true ? ChatLayout.Flat : ChatLayout.Bubbles;
        Messenger.ShowAvatars = AvatarsSwitch.IsChecked == true;
        Messenger.ShowAuthorNames = NamesSwitch.IsChecked == true;
        Messenger.ShowTimestamps = TimesSwitch.IsChecked == true;
        Messenger.ShowStatus = StatusSwitch.IsChecked == true;
        Messenger.SendOnEnter = EnterSwitch.IsChecked == true;
        Messenger.IsReadOnly = ReadOnlySwitch.IsChecked == true;
    }

    // ---------------------------------------------------------------------------------------------------------------- assistant

    private const string CodeReply = """
        Sure, here is a small example that **debounces** a call in C#:

        ```csharp
        public sealed class Debouncer
        {
            private CancellationTokenSource? _cts;

            public async Task RunAsync(Func<Task> action, TimeSpan delay)
            {
                _cts?.Cancel();
                _cts = new CancellationTokenSource();
                try
                {
                    await Task.Delay(delay, _cts.Token);
                    await action();
                }
                catch (TaskCanceledException)
                {
                }
            }
        }
        ```

        A few notes:

        1. Every call cancels the one before it.
        2. `TaskCanceledException` is the normal way out, so it is swallowed.
        3. Use it for search boxes, resizing and saving drafts.

        > Tip: keep one `Debouncer` per control, not one per call.
        """;

    private const string HelpReply = """
        I am only a **simulation**, but I can show what the chat does:

        - answers that stream in piece by piece
        - `inline code`, *italic*, ~~strikethrough~~ and [links](https://example.com)
        - fenced code with syntax colors
        - quotes, lists and headings

        Try asking for *some code*, or type `/code`.
        """;

    private const string FeaturesReply = """
        ## What this chat can do

        **Messages**
        - Grouped by author and day, with avatars and times
        - Bubbles or a flat layout
        - Replies, reactions, pinning, editing and deleting

        **Composer**
        - Mentions with @, commands with /, emoji with :name:
        - Attach files, paste pictures, drop files

        ---

        Everything here is a normal `ChatMessage` you can bind to your own model.
        """;

    private void OnAssistantSubmitted(object? sender, ChatSubmitEventArgs e)
    {
        e.Handled = true;
        if (e.Command?.Name == "clear")
        {
            StopStreaming();
            Assistant.Clear();
            return;
        }
        Assistant.AddMessage(new ChatMessage(_me, e.Text, DateTimeOffset.Now)
        {
            Status = ChatMessageStatus.Read,
        });
        var message = Assistant.Messages![^1];
        foreach (var attachment in e.Attachments) message.Attachments.Add(attachment);

        string answer;
        var lower = e.Text.ToLowerInvariant();
        if (e.Attachments.Count > 0) answer = $"I received **{e.Attachments.Count}** file(s): " + string.Join(", ", e.Attachments.Select(a => "`" + a.Name + "`")) + ". I cannot open them, this is a simulation.";
        else if (e.Command?.Name == "help" || lower.Contains("help")) answer = HelpReply;
        else if (e.Command?.Name == "code" || lower.Contains("code") || lower.Contains("example") || lower.Contains("function")) answer = CodeReply;
        else if (lower.Contains("what can") || lower.Contains("feature") || lower.Contains("do")) answer = FeaturesReply;
        else answer = $"You wrote: *\"{e.Text}\"*. I do not understand much, but try **some code** or **what can you do**.";
        StartStreaming(answer);
    }

    private void StartStreaming(string answer)
    {
        StopStreaming();
        var message = new ChatMessage(_bot, string.Empty) { IsStreaming = true };
        _streaming = message;
        Assistant.IsGenerating = true;
        Assistant.AddMessage(message);
        var position = 0;
        var waited = 0;
        _streamTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(28) };
        _streamTimer.Tick += (_, _) =>
        {
            if (waited++ < 20) return; // "thinking"
            var take = Math.Min(_random.Next(2, 9), answer.Length - position);
            message.Append(answer.Substring(position, take));
            position += take;
            if (position < answer.Length) return;
            _streamTimer!.Stop();
            _streaming = null;
            message.IsStreaming = false;
            message.Suggestions = ["Show me some code", "What can you do?", "Explain more"];
            Assistant.IsGenerating = false;
        };
        _streamTimer.Start();
    }

    private void StopStreaming()
    {
        _streamTimer?.Stop();
        if (_streaming != null)
        {
            _streaming.IsStreaming = false;
            if (_streaming.Text.Length == 0) _streaming.Text = "*(stopped)*";
            else _streaming.Append("\n\n*(stopped)*");
            _streaming = null;
        }
        Assistant.IsGenerating = false;
    }
}
