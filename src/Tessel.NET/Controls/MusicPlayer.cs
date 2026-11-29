using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Tessel.NET.Controls;

public sealed class MediaFailedEventArgs(MediaTrack? track, string message) : EventArgs
{
    /// <summary>The track that could not be played (null for a video that is not in a list).</summary>
    public MediaTrack? Track { get; } = track;

    public string Message { get; } = message;
}

/// <summary>
/// A music player with a playlist: play, pause, previous and next, a seek bar, volume, shuffle, repeat (none, all, one), the cover, and the
/// list of tracks (double-click one to play it). It plays what Windows can play (mp3, wav, wma, m4a, aac, flac...). Add tracks as
/// <see cref="MediaTrack"/>s, or files and folders.
/// Moving the player in the layout does not interrupt the music; call <see cref="MediaPlayerBase.Pause"/> or <see cref="MediaPlayerBase.Stop"/>
/// yourself when you remove it for good (for example when the page that holds it is closed).
/// <code>player.AddFolder(@"C:\Music"); player.Play();</code>
/// </summary>
[TemplatePart(Name = "PART_Playlist", Type = typeof(ListBox))]
[TemplatePart(Name = "PART_Shuffle", Type = typeof(ToggleButton))]
[TemplatePart(Name = "PART_Repeat", Type = typeof(ButtonBase))]
[TemplatePart(Name = "PART_Previous", Type = typeof(ButtonBase))]
[TemplatePart(Name = "PART_Next", Type = typeof(ButtonBase))]
public class MusicPlayer : MediaPlayerBase
{
    private MediaPlayer? _player;
    private ListBox? _playlist;
    private readonly PlaybackQueue _queue = new();
    private bool _syncingSelection;
    private int _failures;

    static MusicPlayer()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(MusicPlayer), new FrameworkPropertyMetadata(typeof(MusicPlayer)));
        FocusableProperty.OverrideMetadata(typeof(MusicPlayer), new FrameworkPropertyMetadata(true));
    }

    public MusicPlayer()
    {
        Tracks.CollectionChanged += OnTracksChanged;
    }

    #region Dependency properties

    public static readonly DependencyProperty IsShuffleProperty = DependencyProperty.Register(
        nameof(IsShuffle), typeof(bool), typeof(MusicPlayer),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((MusicPlayer)d).OnShuffleChanged()));

    public static readonly DependencyProperty RepeatProperty = DependencyProperty.Register(
        nameof(Repeat), typeof(RepeatMode), typeof(MusicPlayer),
        new FrameworkPropertyMetadata(RepeatMode.None, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, e) => ((MusicPlayer)d)._queue.Repeat = (RepeatMode)e.NewValue));

    public static readonly DependencyProperty ShowPlaylistProperty = DependencyProperty.Register(
        nameof(ShowPlaylist), typeof(bool), typeof(MusicPlayer), new PropertyMetadata(true));

    private static readonly DependencyPropertyKey CurrentTrackPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(CurrentTrack), typeof(MediaTrack), typeof(MusicPlayer), new PropertyMetadata(null));

    public static readonly DependencyProperty CurrentTrackProperty = CurrentTrackPropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey CurrentIndexPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(CurrentIndex), typeof(int), typeof(MusicPlayer), new PropertyMetadata(-1));

    public static readonly DependencyProperty CurrentIndexProperty = CurrentIndexPropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey HasTracksPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(HasTracks), typeof(bool), typeof(MusicPlayer), new PropertyMetadata(false));

    public static readonly DependencyProperty HasTracksProperty = HasTracksPropertyKey.DependencyProperty;

    public static readonly RoutedEvent TrackChangedEvent = EventManager.RegisterRoutedEvent(
        nameof(TrackChanged), RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(MusicPlayer));

    /// <summary>Plays the tracks in a random order (each track once before any is repeated).</summary>
    public bool IsShuffle
    {
        get => (bool)GetValue(IsShuffleProperty);
        set => SetValue(IsShuffleProperty, value);
    }

    public RepeatMode Repeat
    {
        get => (RepeatMode)GetValue(RepeatProperty);
        set => SetValue(RepeatProperty, value);
    }

    public bool ShowPlaylist
    {
        get => (bool)GetValue(ShowPlaylistProperty);
        set => SetValue(ShowPlaylistProperty, value);
    }

    /// <summary>True when the playlist is not empty.</summary>
    public bool HasTracks => (bool)GetValue(HasTracksProperty);

    /// <summary>The track that is loaded (null when none is).</summary>
    public MediaTrack? CurrentTrack => (MediaTrack?)GetValue(CurrentTrackProperty);

    /// <summary>The position of <see cref="CurrentTrack"/> in <see cref="Tracks"/> (-1 when none).</summary>
    public int CurrentIndex => (int)GetValue(CurrentIndexProperty);

    public event RoutedEventHandler TrackChanged
    {
        add => AddHandler(TrackChangedEvent, value);
        remove => RemoveHandler(TrackChangedEvent, value);
    }

    #endregion

    /// <summary>The playlist.</summary>
    public ObservableCollection<MediaTrack> Tracks { get; } = [];

    /// <summary>Raised when a track cannot be played; the player goes on with the next one.</summary>
    public event EventHandler<MediaFailedEventArgs>? MediaFailed;

    /// <summary>Raised when the last track has ended and nothing follows (the list is over).</summary>
    public event EventHandler? PlaylistEnded;

    /// <summary>The order in which the tracks are played (positions in <see cref="Tracks"/>).</summary>
    public IReadOnlyList<int> PlayOrder => _queue.Order;

    protected override bool HasMedia => CurrentTrack?.Source != null && _player != null;

    protected override TimeSpan EnginePosition
    {
        get => _player?.Position ?? TimeSpan.Zero;
        set
        {
            if (_player != null) _player.Position = value;
        }
    }

    #region Engine

    private MediaPlayer Player()
    {
        if (_player != null) return _player;
        _player = new MediaPlayer();
        _player.MediaOpened += (_, _) => Dispatcher.BeginInvoke(OnOpened);
        _player.MediaEnded += (_, _) => Dispatcher.BeginInvoke(OnEnded);
        _player.MediaFailed += (_, e) => Dispatcher.BeginInvoke(() => OnFailed(e.ErrorException?.Message ?? "The file cannot be played."));
        EngineVolume(Volume, IsMuted);
        _player.SpeedRatio = SpeedRatio;
        return _player;
    }

    protected override void EngineVolume(double volume, bool muted)
    {
        if (_player != null) _player.Volume = muted ? 0 : volume;
    }

    protected override void EngineSpeed(double speed)
    {
        if (_player != null) _player.SpeedRatio = speed;
    }

    protected override void EnginePlay() => _player?.Play();

    protected override void EnginePause() => _player?.Pause();

    protected override void EngineStop() => _player?.Stop();

    private void OnOpened()
    {
        _failures = 0;
        if (_player is { NaturalDuration.HasTimeSpan: true } player)
        {
            SetDuration(player.NaturalDuration.TimeSpan);
            if (CurrentTrack != null) CurrentTrack.Duration = player.NaturalDuration.TimeSpan;
        }
    }

    private void OnEnded()
    {
        var next = _queue.Next(true);
        if (next == null)
        {
            Stop();
            PlaylistEnded?.Invoke(this, EventArgs.Empty);
            return;
        }
        Load(next.Value, true);
    }

    private void OnFailed(string message)
    {
        var track = CurrentTrack;
        MediaFailed?.Invoke(this, new MediaFailedEventArgs(track, message));
        _failures++;
        // skip to the next track, but give up when none of the tracks can be played
        if (_failures >= Math.Max(1, Tracks.Count) || _queue.Next(true) is not { } next)
        {
            SetState(PlaybackState.Stopped);
            _failures = 0;
            return;
        }
        Load(next, State == PlaybackState.Playing);
    }

    #endregion

    #region Tracks

    private void OnTracksChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        var current = CurrentTrack;
        SetValue(HasTracksPropertyKey, Tracks.Count > 0);
        _queue.Reset(Tracks.Count, current == null ? null : Tracks.IndexOf(current) is var at and >= 0 ? at : null);
        _queue.IsShuffled = IsShuffle;

        if (current != null && !Tracks.Contains(current))
        {
            // the track that was loaded has been removed
            _player?.Stop();
            _player?.Close();
            SetValue(CurrentTrackPropertyKey, null);
            SetValue(CurrentIndexPropertyKey, -1);
            SetDuration(TimeSpan.Zero);
            SetPosition(TimeSpan.Zero);
            SetState(PlaybackState.Stopped);
        }
        else
        {
            SetValue(CurrentIndexPropertyKey, current == null ? -1 : Tracks.IndexOf(current));
        }
        SyncSelection();
    }

    /// <summary>Adds a file to the playlist.</summary>
    public MediaTrack AddFile(string path)
    {
        var track = MediaTrack.FromFile(path);
        Tracks.Add(track);
        return track;
    }

    /// <summary>Adds the media files to the playlist (files that are not audio or video are skipped); returns how many were added.</summary>
    public int AddFiles(IEnumerable<string> paths)
    {
        var added = 0;
        foreach (var path in paths.Where(MediaTrack.IsAudioFile))
        {
            AddFile(path);
            added++;
        }
        return added;
    }

    /// <summary>Adds all the audio files of a folder, in the order of their names.</summary>
    public int AddFolder(string folder, bool recursive = false)
    {
        if (!Directory.Exists(folder)) return 0;
        var files = Directory.EnumerateFiles(folder, "*", recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly)
            .Where(MediaTrack.IsAudioFile)
            .OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase);
        return AddFiles(files);
    }

    public void Clear()
    {
        Tracks.Clear();
    }

    #endregion

    #region Playing

    /// <summary>Plays the track at the position of the list.</summary>
    public bool Play(int index)
    {
        if (_queue.Start(index) is not { } at) return false;
        Load(at, true);
        return true;
    }

    public bool Play(MediaTrack track)
    {
        var index = Tracks.IndexOf(track);
        return index >= 0 && Play(index);
    }

    /// <summary>Plays the next track (the next one of the shuffled order when shuffle is on); false at the end of the list.</summary>
    public bool Next()
    {
        if (_queue.Next() is not { } next) return false;
        Load(next, true);
        return true;
    }

    /// <summary>
    /// Goes to the previous track, or back to the start of the current one when it has been playing for more than three seconds.
    /// </summary>
    public bool Previous()
    {
        if (Position > TimeSpan.FromSeconds(3) && HasMedia)
        {
            Seek(TimeSpan.Zero);
            return true;
        }
        if (_queue.Previous() is not { } previous) return false;
        Load(previous, true);
        return true;
    }

    /// <summary>Loads the track and plays it (or leaves it paused at the start).</summary>
    private void Load(int index, bool play)
    {
        if (index < 0 || index >= Tracks.Count) return;
        var track = Tracks[index];
        SetValue(CurrentTrackPropertyKey, track);
        SetValue(CurrentIndexPropertyKey, index);
        SetDuration(track.Duration ?? TimeSpan.Zero);
        SetPosition(TimeSpan.Zero);
        SyncSelection();
        RaiseEvent(new RoutedEventArgs(TrackChangedEvent));

        if (track.Source == null)
        {
            OnFailed("The track has no source.");
            return;
        }
        var player = Player();
        player.Open(track.Source);
        if (play)
        {
            player.Play();
            SetState(PlaybackState.Playing);
        }
        else
        {
            SetState(PlaybackState.Stopped);
        }
    }

    protected override void OnStateChanged()
    {
        if (State == PlaybackState.Stopped && _player != null && HasMedia)
        {
            _player.Position = TimeSpan.Zero;
        }
    }

    /// <summary>Plays the loaded track; when none is loaded, starts with the first one (or the first of the shuffled order).</summary>
    public override void Play()
    {
        if (CurrentTrack == null)
        {
            if (Tracks.Count == 0) return;
            var first = _queue.Next();
            if (first is { } index) Load(index, true);
            return;
        }
        if (State == PlaybackState.Stopped && _player != null)
        {
            _player.Position = TimeSpan.Zero;
        }
        base.Play();
    }

    private void OnShuffleChanged()
    {
        _queue.IsShuffled = IsShuffle;
    }

    #endregion

    #region Template

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        WireTransport();

        if (GetTemplateChild("PART_Previous") is ButtonBase previous) previous.Click += (_, _) => Previous();
        if (GetTemplateChild("PART_Next") is ButtonBase next) next.Click += (_, _) => Next();
        if (GetTemplateChild("PART_Shuffle") is ToggleButton shuffle)
        {
            shuffle.SetBinding(ToggleButton.IsCheckedProperty, new System.Windows.Data.Binding(nameof(IsShuffle)) { Source = this, Mode = System.Windows.Data.BindingMode.TwoWay });
        }
        if (GetTemplateChild("PART_Repeat") is ButtonBase repeat) repeat.Click += (_, _) => Repeat = Repeat switch { RepeatMode.None => RepeatMode.All, RepeatMode.All => RepeatMode.One, _ => RepeatMode.None };

        _playlist = GetTemplateChild("PART_Playlist") as ListBox;
        if (_playlist != null)
        {
            _playlist.ItemsSource = Tracks;
            _playlist.SelectionChanged += (_, _) =>
            {
                if (_syncingSelection || _playlist.SelectedIndex < 0) return;
                // a click selects, a double-click (below) plays
            };
            _playlist.MouseDoubleClick += (_, e) =>
            {
                if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(_playlist, source) is ListBoxItem { DataContext: MediaTrack track }) Play(track);
            };
            _playlist.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter && _playlist.SelectedItem is MediaTrack track)
                {
                    Play(track);
                    e.Handled = true;
                }
            };
        }
        SyncSelection();
    }

    private void SyncSelection()
    {
        if (_playlist == null) return;
        _syncingSelection = true;
        try
        {
            _playlist.SelectedIndex = CurrentIndex;
            if (_playlist.SelectedItem != null) _playlist.ScrollIntoView(_playlist.SelectedItem);
        }
        finally
        {
            _syncingSelection = false;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var handled = true;
        switch (e.Key)
        {
            case Key.Space:
                TogglePlayback();
                break;
            case Key.MediaPlayPause:
                TogglePlayback();
                break;
            case Key.MediaNextTrack:
                Next();
                break;
            case Key.MediaPreviousTrack:
                Previous();
                break;
            case Key.Left when (Keyboard.Modifiers & ModifierKeys.Control) == 0:
                SeekBy(TimeSpan.FromSeconds(-5));
                break;
            case Key.Right when (Keyboard.Modifiers & ModifierKeys.Control) == 0:
                SeekBy(TimeSpan.FromSeconds(5));
                break;
            case Key.Left:
                Previous();
                break;
            case Key.Right:
                Next();
                break;
            case Key.Up:
                Volume += 0.05;
                break;
            case Key.Down:
                Volume -= 0.05;
                break;
            case Key.M:
                IsMuted = !IsMuted;
                break;
            case Key.S:
                IsShuffle = !IsShuffle;
                break;
            default:
                handled = false;
                break;
        }
        if (handled) e.Handled = true;
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
    }

    #endregion
}
