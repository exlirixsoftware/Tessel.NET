using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Tessel.NET.Mvvm;

namespace Tessel.NET.Controls;

/// <summary>What a player is doing.</summary>
public enum PlaybackState
{
    Stopped,
    Playing,
    Paused,
}

/// <summary>What a player does when a track ends.</summary>
public enum RepeatMode
{
    /// <summary>Plays the list once.</summary>
    None,

    /// <summary>Starts again from the first track after the last one.</summary>
    All,

    /// <summary>Plays the same track again and again.</summary>
    One,
}

/// <summary>Formats the times shown by the players.</summary>
public static class MediaTime
{
    /// <summary><c>3:07</c>, or <c>1:02:03</c> for an hour or more; negative and invalid times are <c>0:00</c>.</summary>
    public static string Format(TimeSpan time)
    {
        if (time < TimeSpan.Zero) time = TimeSpan.Zero;
        return time.TotalHours >= 1
            ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}"
            : $"{time.Minutes}:{time.Seconds:00}";
    }

    /// <summary>Formats a number of seconds (a slider value).</summary>
    public static string Format(double seconds) => Format(double.IsNaN(seconds) || double.IsInfinity(seconds) ? TimeSpan.Zero : TimeSpan.FromSeconds(Math.Min(seconds, TimeSpan.MaxValue.TotalSeconds - 1)));
}

/// <summary>A song or a clip in the list of a <see cref="MusicPlayer"/>.</summary>
public sealed class MediaTrack : ObservableObject
{
    private static readonly string[] AudioExtensions = [".mp3", ".wav", ".wma", ".m4a", ".aac", ".flac", ".mp2", ".aif", ".aiff", ".mid", ".midi"];
    private static readonly string[] VideoExtensions = [".mp4", ".m4v", ".mov", ".wmv", ".avi", ".mkv", ".mpg", ".mpeg", ".asf", ".ts"];

    private string _title = string.Empty;
    private string? _artist;
    private string? _album;
    private Uri? _source;
    private ImageSource? _artwork;
    private TimeSpan? _duration;
    private object? _tag;

    public MediaTrack()
    {
    }

    public MediaTrack(string title, Uri source, string? artist = null)
    {
        _title = title;
        _source = source;
        _artist = artist;
    }

    public string Title
    {
        get => _title;
        set => SetProperty(ref _title, value ?? string.Empty);
    }

    public string? Artist
    {
        get => _artist;
        set => SetProperty(ref _artist, value);
    }

    public string? Album
    {
        get => _album;
        set => SetProperty(ref _album, value);
    }

    /// <summary>The file or address to play.</summary>
    public Uri? Source
    {
        get => _source;
        set => SetProperty(ref _source, value);
    }

    /// <summary>The cover shown while the track plays.</summary>
    public ImageSource? Artwork
    {
        get => _artwork;
        set => SetProperty(ref _artwork, value);
    }

    /// <summary>The length; the player fills it in when it knows it, or set it to show the length in the list before the track is played.</summary>
    public TimeSpan? Duration
    {
        get => _duration;
        set
        {
            if (SetProperty(ref _duration, value)) OnPropertyChanged(nameof(DurationText));
        }
    }

    public string DurationText => _duration is { } d ? MediaTime.Format(d) : string.Empty;

    public object? Tag
    {
        get => _tag;
        set => SetProperty(ref _tag, value);
    }

    /// <summary>The artist and the title for a display ("Artist - Title" or only the title).</summary>
    public string DisplayName => string.IsNullOrEmpty(_artist) ? _title : _artist + " - " + _title;

    public override string ToString() => DisplayName;

    /// <summary>True for the audio and video files that the players can open (by their extension).</summary>
    public static bool IsMediaFile(string path) => IsAudioFile(path) || IsVideoFile(path);

    public static bool IsAudioFile(string path) => AudioExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    public static bool IsVideoFile(string path) => VideoExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Makes a track from a file name: the track number at the start is dropped ("03 - Song" is "Song"), "Artist - Title" is split, and
    /// underscores are spaces.
    /// </summary>
    public static MediaTrack FromFile(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path).Replace('_', ' ').Trim();
        var cleaned = Regex.Replace(name, @"^\s*\d{1,3}\s*[-.)_ ]\s*", string.Empty);
        if (cleaned.Length == 0) cleaned = name;

        string? artist = null;
        var title = cleaned;
        var split = cleaned.IndexOf(" - ", StringComparison.Ordinal);
        if (split > 0 && split < cleaned.Length - 3)
        {
            artist = cleaned[..split].Trim();
            title = cleaned[(split + 3)..].Trim();
        }
        return new MediaTrack(title, new Uri(Path.GetFullPath(path)), artist);
    }
}

/// <summary>
/// The order in which a player plays the items of a list: next and previous, shuffle and repeat. It only knows positions (0 to
/// <see cref="Count"/> - 1), so it works for any list. With shuffle every item is played once in a random order before any is repeated, and
/// the item that is playing stays where it is when shuffle is turned on or off.
/// </summary>
public sealed class PlaybackQueue
{
    private readonly Random _random;
    private List<int> _order = [];
    private int _position = -1;
    private bool _shuffled;

    public PlaybackQueue(Random? random = null) => _random = random ?? new Random();

    /// <summary>The number of items.</summary>
    public int Count { get; private set; }

    /// <summary>The item that is playing (null when none is).</summary>
    public int? Current => _position >= 0 && _position < _order.Count ? _order[_position] : null;

    /// <summary>The items in the order they are played.</summary>
    public IReadOnlyList<int> Order => _order;

    public RepeatMode Repeat { get; set; }

    /// <summary>Plays the items in a random order.</summary>
    public bool IsShuffled
    {
        get => _shuffled;
        set
        {
            if (_shuffled == value) return;
            _shuffled = value;
            Rebuild(Current);
        }
    }

    /// <summary>Starts over with <paramref name="count"/> items; <paramref name="current"/> stays the current one when it is still there.</summary>
    public void Reset(int count, int? current = null)
    {
        Count = Math.Max(0, count);
        Rebuild(current is { } c && c >= 0 && c < Count ? c : null);
    }

    private void Rebuild(int? current)
    {
        _order = Enumerable.Range(0, Count).ToList();
        if (_shuffled && Count > 1) Shuffle(_order, current);
        _position = current is { } c ? _order.IndexOf(c) : -1;
    }

    /// <summary>Shuffles the order; the current item (if any) is put first.</summary>
    private void Shuffle(List<int> order, int? first)
    {
        for (var i = order.Count - 1; i > 0; i--)
        {
            var j = _random.Next(i + 1);
            (order[i], order[j]) = (order[j], order[i]);
        }
        if (first is { } f)
        {
            order.Remove(f);
            order.Insert(0, f);
        }
    }

    /// <summary>Makes <paramref name="index"/> the current item; null when there is no such item.</summary>
    public int? MoveTo(int index)
    {
        if (index < 0 || index >= Count) return null;
        _position = _order.IndexOf(index);
        return index;
    }

    /// <summary>
    /// Makes <paramref name="index"/> the current item because the user chose it. With shuffle the item is put first and the others are
    /// shuffled behind it, so the items that follow are all the others.
    /// </summary>
    public int? Start(int index)
    {
        if (index < 0 || index >= Count) return null;
        if (_shuffled && Count > 1)
        {
            _order = Enumerable.Range(0, Count).ToList();
            Shuffle(_order, index);
            _position = 0;
        }
        else
        {
            _position = _order.IndexOf(index);
        }
        return index;
    }

    public bool HasNext => Count > 0 && (Repeat != RepeatMode.None || _position < _order.Count - 1);

    public bool HasPrevious => Count > 0 && (Repeat != RepeatMode.None || _position > 0);

    /// <summary>
    /// The item after the current one. <paramref name="automatic"/> is true when the track ended by itself (then <see cref="RepeatMode.One"/>
    /// plays it again). Null at the end of the list (the current item stays).
    /// </summary>
    public int? Next(bool automatic = false)
    {
        if (Count == 0) return null;
        if (_position < 0)
        {
            _position = 0;
            return Current;
        }
        if (automatic && Repeat == RepeatMode.One) return Current;

        if (_position + 1 < _order.Count)
        {
            _position++;
            return Current;
        }
        if (Repeat == RepeatMode.None) return null;

        // all played: start again (with a new random order, which does not begin with the item that was played last)
        var last = Current;
        if (_shuffled && Count > 1)
        {
            Shuffle(_order, null);
            if (_order[0] == last)
            {
                (_order[0], _order[^1]) = (_order[^1], _order[0]);
            }
        }
        _position = 0;
        return Current;
    }

    /// <summary>The item before the current one (the last one after the first when repeating); the first item stays the current one otherwise.</summary>
    public int? Previous()
    {
        if (Count == 0) return null;
        if (_position < 0)
        {
            _position = _order.Count - 1;
            return Current;
        }
        if (_position > 0) _position--;
        else if (Repeat != RepeatMode.None) _position = _order.Count - 1;
        return Current;
    }
}

/// <summary>Connects a seek <see cref="Slider"/> to a player: the slider follows the position, and dragging or clicking it seeks.</summary>
internal sealed class SeekController
{
    private readonly Slider _slider;
    private readonly Action<TimeSpan> _seek;
    private bool _updating;

    public SeekController(Slider slider, Action<TimeSpan> seek)
    {
        _slider = slider;
        _seek = seek;
        slider.Minimum = 0;
        slider.IsMoveToPointEnabled = true;
        slider.PreviewMouseLeftButtonDown += (_, _) => IsDragging = true;
        slider.AddHandler(UIElement.MouseLeftButtonUpEvent, new MouseButtonEventHandler((_, _) => Commit()), true);
        slider.LostMouseCapture += (_, _) => Commit();
        slider.ValueChanged += OnValueChanged;
    }

    /// <summary>True while the user holds the slider.</summary>
    public bool IsDragging { get; private set; }

    /// <summary>Raised while the user drags: the position the slider shows.</summary>
    public event Action<TimeSpan>? Previewing;

    private void OnValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updating) return;
        var position = TimeSpan.FromSeconds(e.NewValue);
        if (IsDragging) Previewing?.Invoke(position);
        else _seek(position);
    }

    private void Commit()
    {
        if (!IsDragging) return;
        IsDragging = false;
        _seek(TimeSpan.FromSeconds(_slider.Value));
    }

    /// <summary>Moves the slider to the position of the player (not while the user holds it).</summary>
    public void Update(TimeSpan position, TimeSpan duration, bool canSeek)
    {
        if (IsDragging) return;
        _updating = true;
        try
        {
            _slider.Maximum = Math.Max(duration.TotalSeconds, 0.001);
            _slider.Value = Math.Clamp(position.TotalSeconds, 0, _slider.Maximum);
            _slider.IsEnabled = canSeek && duration > TimeSpan.Zero;
        }
        finally
        {
            _updating = false;
        }
    }
}
