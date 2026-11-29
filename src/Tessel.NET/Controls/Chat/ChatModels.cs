using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Tessel.NET.Controls;

/// <summary>Where a message is on its way.</summary>
public enum ChatMessageStatus
{
    /// <summary>No status is shown (messages of others, system messages).</summary>
    None,
    Sending,
    Sent,
    Delivered,
    Read,
    /// <summary>The message could not be sent; it shows a "Retry" button.</summary>
    Failed,
}

public enum ChatMessageKind
{
    Normal,
    /// <summary>A centered notice ("Alice joined", "Conversation cleared").</summary>
    System,
}

/// <summary>How the messages are laid out.</summary>
public enum ChatLayout
{
    /// <summary>Your messages on the right in colored bubbles, the others on the left (a messenger).</summary>
    Bubbles,
    /// <summary>Everything on the left without bubbles, the author above (an assistant or a team chat).</summary>
    Flat,
}

public enum ChatAttachmentKind
{
    File,
    Image,
}

public abstract class ChatObservable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }

    protected void Raise([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>A person (or a bot) in a conversation.</summary>
public sealed class ChatUser : ChatObservable
{
    private string _name;
    private ImageSource? _avatar;
    private AvatarPresence _presence;

    public ChatUser(string name, string? id = null)
    {
        _name = name;
        Id = id ?? name;
    }

    public string Id { get; }

    public string Name
    {
        get => _name;
        set => Set(ref _name, value);
    }

    /// <summary>A picture; without one the initials on a color made from the name are shown.</summary>
    public ImageSource? Avatar
    {
        get => _avatar;
        set => Set(ref _avatar, value);
    }

    public AvatarPresence Presence
    {
        get => _presence;
        set => Set(ref _presence, value);
    }

    /// <summary>Bots get a small "Bot" label next to the name.</summary>
    public bool IsBot { get; set; }

    public object? Tag { get; set; }

    public override string ToString() => Name;

    public override bool Equals(object? obj) => obj is ChatUser other && other.Id == Id;

    public override int GetHashCode() => Id.GetHashCode();
}

/// <summary>A file or a picture that belongs to a message (or waits in the composer).</summary>
public sealed class ChatAttachment
{
    private ImageSource? _image;

    public ChatAttachment(string name, ChatAttachmentKind kind = ChatAttachmentKind.File, long size = 0)
    {
        Name = name;
        Kind = kind;
        Size = size;
    }

    public string Name { get; }

    public ChatAttachmentKind Kind { get; }

    /// <summary>Bytes; 0 when unknown.</summary>
    public long Size { get; }

    /// <summary>The file on disk, when there is one.</summary>
    public string? Path { get; init; }

    public object? Tag { get; set; }

    /// <summary>The picture of an image (loaded from <see cref="Path"/> when it was not given).</summary>
    public ImageSource? Image
    {
        get
        {
            if (_image == null && Kind == ChatAttachmentKind.Image && Path != null && File.Exists(Path))
            {
                try
                {
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.UriSource = new Uri(Path);
                    bitmap.DecodePixelWidth = 640;
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.EndInit();
                    bitmap.Freeze();
                    _image = bitmap;
                }
                catch (Exception ex) when (ex is IOException or NotSupportedException or UriFormatException)
                {
                }
            }
            return _image;
        }
        init => _image = value;
    }

    public string SizeText => Size <= 0 ? string.Empty : Size < 1024 ? Size + " B" : Size < 1024 * 1024 ? (Size / 1024.0).ToString("0.#", CultureInfo.CurrentCulture) + " KB" : (Size / 1048576.0).ToString("0.#", CultureInfo.CurrentCulture) + " MB";

    private static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".tif", ".tiff"];

    /// <summary>An attachment for a file: pictures become image attachments.</summary>
    public static ChatAttachment FromFile(string path)
    {
        var info = new FileInfo(path);
        var isImage = ImageExtensions.Contains(info.Extension.ToLowerInvariant());
        return new ChatAttachment(info.Name, isImage ? ChatAttachmentKind.Image : ChatAttachmentKind.File, info.Exists ? info.Length : 0) { Path = path };
    }

    /// <summary>An attachment for a picture that is in memory (a screenshot from the clipboard).</summary>
    public static ChatAttachment FromImage(ImageSource image, string name = "image.png") => new(name, ChatAttachmentKind.Image) { Image = image };
}

/// <summary>An emoji that people reacted to a message with, and who they are.</summary>
public sealed class ChatReaction : ChatObservable
{
    private readonly ObservableCollection<ChatUser> _users = [];

    public ChatReaction(string emoji)
    {
        Emoji = emoji;
        _users.CollectionChanged += (_, _) => Raise(nameof(Count));
    }

    public string Emoji { get; }

    public ObservableCollection<ChatUser> Users => _users;

    public int Count => _users.Count;

    public bool Has(ChatUser user) => _users.Contains(user);
}

/// <summary>One message of a conversation. Change its properties and the view follows.</summary>
public sealed class ChatMessage : ChatObservable
{
    private string _text;
    private ChatMessageStatus _status;
    private bool _isEdited;
    private bool _isDeleted;
    private bool _isStreaming;
    private bool _isPinned;
    private IReadOnlyList<string> _suggestions = [];

    public ChatMessage(ChatUser? author, string text, DateTimeOffset? timestamp = null)
    {
        Author = author;
        _text = text;
        Timestamp = timestamp ?? DateTimeOffset.Now;
        Reactions.CollectionChanged += (_, _) => Raise(nameof(Reactions));
        Attachments.CollectionChanged += (_, _) => Raise(nameof(Attachments));
    }

    /// <summary>A system notice ("Bob left the chat").</summary>
    public static ChatMessage System(string text, DateTimeOffset? timestamp = null) => new(null, text, timestamp) { Kind = ChatMessageKind.System };

    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    public ChatUser? Author { get; }

    public ChatMessageKind Kind { get; init; }

    public DateTimeOffset Timestamp { get; }

    /// <summary>The text; a subset of Markdown is shown: **bold**, *italic*, ~~strike~~, `code`, fenced code, lists, quotes, headings, links, @mentions and :emoji: shortcodes.</summary>
    public string Text
    {
        get => _text;
        set => Set(ref _text, value);
    }

    public ChatMessageStatus Status
    {
        get => _status;
        set => Set(ref _status, value);
    }

    public bool IsEdited
    {
        get => _isEdited;
        set => Set(ref _isEdited, value);
    }

    /// <summary>A deleted message shows "This message was deleted".</summary>
    public bool IsDeleted
    {
        get => _isDeleted;
        set => Set(ref _isDeleted, value);
    }

    /// <summary>The text is still arriving (an assistant answering): a blinking cursor is shown at its end.</summary>
    public bool IsStreaming
    {
        get => _isStreaming;
        set => Set(ref _isStreaming, value);
    }

    public bool IsPinned
    {
        get => _isPinned;
        set => Set(ref _isPinned, value);
    }

    /// <summary>The message this one answers; a quote of it is shown on top.</summary>
    public ChatMessage? ReplyTo { get; init; }

    /// <summary>Quick answers shown as buttons under the message (only while it is the last one).</summary>
    public IReadOnlyList<string> Suggestions
    {
        get => _suggestions;
        set
        {
            _suggestions = value ?? [];
            Raise();
        }
    }

    public ObservableCollection<ChatAttachment> Attachments { get; } = [];

    public ObservableCollection<ChatReaction> Reactions { get; } = [];

    public object? Tag { get; set; }

    /// <summary>Adds text at the end (streaming).</summary>
    public void Append(string chunk)
    {
        if (string.IsNullOrEmpty(chunk)) return;
        Text = _text + chunk;
    }

    /// <summary>Adds or removes the reaction of a user. Returns true when it was added.</summary>
    public bool ToggleReaction(string emoji, ChatUser user)
    {
        var reaction = Reactions.FirstOrDefault(r => r.Emoji == emoji);
        if (reaction == null)
        {
            reaction = new ChatReaction(emoji);
            reaction.Users.Add(user);
            Reactions.Add(reaction);
            return true;
        }
        if (reaction.Has(user))
        {
            reaction.Users.Remove(user);
            if (reaction.Users.Count == 0) Reactions.Remove(reaction);
            return false;
        }
        reaction.Users.Add(user);
        return true;
    }

    public override string ToString() => (Author?.Name ?? "System") + ": " + Text;
}

/// <summary>A command typed in the composer after a slash ("/clear").</summary>
public sealed class ChatCommand
{
    public ChatCommand(string name, string description = "", string? arguments = null)
    {
        Name = name.TrimStart('/');
        Description = description;
        Arguments = arguments;
    }

    public string Name { get; }

    public string Description { get; }

    /// <summary>A hint for the arguments ("&lt;text&gt;").</summary>
    public string? Arguments { get; }
}

/// <summary>What the user submitted in the composer.</summary>
public sealed class ChatSubmitEventArgs : EventArgs
{
    internal ChatSubmitEventArgs(string text, IReadOnlyList<ChatAttachment> attachments, ChatMessage? replyTo, ChatMessage? editing)
    {
        Text = text;
        Attachments = attachments;
        ReplyTo = replyTo;
        EditedMessage = editing;
    }

    public string Text { get; }

    public IReadOnlyList<ChatAttachment> Attachments { get; }

    /// <summary>The message the user answers, or null.</summary>
    public ChatMessage? ReplyTo { get; }

    /// <summary>The message that was edited (the text is its new text), or null for a new message.</summary>
    public ChatMessage? EditedMessage { get; }

    /// <summary>The command when the text starts with a slash and names a known command, otherwise null.</summary>
    public ChatCommand? Command { get; internal set; }

    /// <summary>Set to true when you handle the message yourself; otherwise the view adds the message (or applies the edit).</summary>
    public bool Handled { get; set; }
}

public sealed class ChatMessageEventArgs : EventArgs
{
    internal ChatMessageEventArgs(ChatMessage message) => Message = message;

    public ChatMessage Message { get; }

    /// <summary>Set to true to stop the default action (for example the deletion).</summary>
    public bool Handled { get; set; }
}

public sealed class ChatReactionEventArgs : EventArgs
{
    internal ChatReactionEventArgs(ChatMessage message, string emoji, bool added)
    {
        Message = message;
        Emoji = emoji;
        Added = added;
    }

    public ChatMessage Message { get; }

    public string Emoji { get; }

    /// <summary>True when the current user added the reaction, false when they took it back.</summary>
    public bool Added { get; }
}

public sealed class ChatLinkEventArgs : EventArgs
{
    internal ChatLinkEventArgs(string url, ChatMessage? message)
    {
        Url = url;
        Message = message;
    }

    public string Url { get; }

    public ChatMessage? Message { get; }

    /// <summary>Set to true when you open the link yourself; otherwise http and https links open in the browser.</summary>
    public bool Handled { get; set; }
}

public sealed class ChatAttachmentEventArgs : EventArgs
{
    internal ChatAttachmentEventArgs(ChatAttachment attachment, ChatMessage? message)
    {
        Attachment = attachment;
        Message = message;
    }

    public ChatAttachment Attachment { get; }

    public ChatMessage? Message { get; }

    public bool Handled { get; set; }
}

public sealed class ChatSuggestionEventArgs : EventArgs
{
    internal ChatSuggestionEventArgs(ChatMessage message, string suggestion)
    {
        Message = message;
        Suggestion = suggestion;
    }

    public ChatMessage Message { get; }

    public string Suggestion { get; }

    /// <summary>Set to true when you answer yourself; otherwise the suggestion is submitted like typed text.</summary>
    public bool Handled { get; set; }
}

/// <summary>Raised before the context menu of a message opens; add your own items.</summary>
public sealed class ChatMenuEventArgs : EventArgs
{
    internal ChatMenuEventArgs(ChatMessage message, System.Windows.Controls.ContextMenu menu)
    {
        Message = message;
        Menu = menu;
    }

    public ChatMessage Message { get; }

    public System.Windows.Controls.ContextMenu Menu { get; }
}
