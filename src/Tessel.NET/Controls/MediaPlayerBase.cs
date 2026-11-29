using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace Tessel.NET.Controls;

/// <summary>
/// What <see cref="MusicPlayer"/> and <see cref="VideoPlayer"/> have in common: the play state, the position and length, the volume, the
/// speed, and the buttons and sliders of the transport bar (play/pause, seek, volume, mute). You do not derive from it yourself.
/// </summary>
public abstract class MediaPlayerBase : Control
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private SeekController? _seek;
    private Slider? _volumeSlider;
    private ToggleButton? _mute;
    private bool _updatingPosition;
    private bool _updatingVolume;

    internal MediaPlayerBase()
    {
        _timer.Tick += (_, _) => RefreshPosition();
        Unloaded += (_, _) => _timer.Stop();

        // a player that is moved (into a full screen window and back) is unloaded and loaded again while it keeps playing:
        // the timer that follows the position must start again, or the seek bar and the times would stop
        Loaded += (_, _) =>
        {
            if (State == PlaybackState.Playing) _timer.Start();
            if (HasMedia) RefreshPosition();
        };
    }

    #region Dependency properties

    public static readonly DependencyProperty VolumeProperty = DependencyProperty.Register(
        nameof(Volume), typeof(double), typeof(MediaPlayerBase),
        new FrameworkPropertyMetadata(0.8, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((MediaPlayerBase)d).OnVolumeChanged(), (_, v) => Math.Clamp((double)v, 0, 1)));

    public static readonly DependencyProperty IsMutedProperty = DependencyProperty.Register(
        nameof(IsMuted), typeof(bool), typeof(MediaPlayerBase), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((MediaPlayerBase)d).OnVolumeChanged()));

    public static readonly DependencyProperty SpeedRatioProperty = DependencyProperty.Register(
        nameof(SpeedRatio), typeof(double), typeof(MediaPlayerBase),
        new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((MediaPlayerBase)d).EngineSpeed(((MediaPlayerBase)d).SpeedRatio), (_, v) => Math.Clamp((double)v, 0.25, 4)));

    public static readonly DependencyProperty PositionProperty = DependencyProperty.Register(
        nameof(Position), typeof(TimeSpan), typeof(MediaPlayerBase),
        new FrameworkPropertyMetadata(TimeSpan.Zero, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, e) => ((MediaPlayerBase)d).OnPositionChanged((TimeSpan)e.NewValue)));

    private static readonly DependencyPropertyKey DurationPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(Duration), typeof(TimeSpan), typeof(MediaPlayerBase), new PropertyMetadata(TimeSpan.Zero, (d, _) => ((MediaPlayerBase)d).UpdateTexts()));

    public static readonly DependencyProperty DurationProperty = DurationPropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey StatePropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(State), typeof(PlaybackState), typeof(MediaPlayerBase), new PropertyMetadata(PlaybackState.Stopped));

    public static readonly DependencyProperty StateProperty = StatePropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey PositionTextPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(PositionText), typeof(string), typeof(MediaPlayerBase), new PropertyMetadata("0:00"));

    public static readonly DependencyProperty PositionTextProperty = PositionTextPropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey DurationTextPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(DurationText), typeof(string), typeof(MediaPlayerBase), new PropertyMetadata("0:00"));

    public static readonly DependencyProperty DurationTextProperty = DurationTextPropertyKey.DependencyProperty;

    public static readonly RoutedEvent StateChangedEvent = EventManager.RegisterRoutedEvent(
        nameof(StateChanged), RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(MediaPlayerBase));

    /// <summary>The loudness, 0 to 1.</summary>
    public double Volume
    {
        get => (double)GetValue(VolumeProperty);
        set => SetValue(VolumeProperty, value);
    }

    public bool IsMuted
    {
        get => (bool)GetValue(IsMutedProperty);
        set => SetValue(IsMutedProperty, value);
    }

    /// <summary>How fast the media plays: 1 is normal (0.25 to 4).</summary>
    public double SpeedRatio
    {
        get => (double)GetValue(SpeedRatioProperty);
        set => SetValue(SpeedRatioProperty, value);
    }

    /// <summary>Where the playback is. Setting it jumps there.</summary>
    public TimeSpan Position
    {
        get => (TimeSpan)GetValue(PositionProperty);
        set => SetValue(PositionProperty, value);
    }

    /// <summary>The length of the media that is open (zero until it is known).</summary>
    public TimeSpan Duration => (TimeSpan)GetValue(DurationProperty);

    public PlaybackState State => (PlaybackState)GetValue(StateProperty);

    /// <summary>The position as text (<c>1:23</c>).</summary>
    public string PositionText => (string)GetValue(PositionTextProperty);

    public string DurationText => (string)GetValue(DurationTextProperty);

    /// <summary>Raised when <see cref="State"/> changes.</summary>
    public event RoutedEventHandler StateChanged
    {
        add => AddHandler(StateChangedEvent, value);
        remove => RemoveHandler(StateChangedEvent, value);
    }

    #endregion

    #region Engine

    /// <summary>The position the engine is at.</summary>
    protected abstract TimeSpan EnginePosition { get; set; }

    protected abstract void EngineVolume(double volume, bool muted);

    protected abstract void EngineSpeed(double speed);

    protected abstract void EnginePlay();

    protected abstract void EnginePause();

    protected abstract void EngineStop();

    /// <summary>True when something is open that can be played.</summary>
    protected abstract bool HasMedia { get; }

    #endregion

    #region Transport

    /// <summary>Plays (or resumes).</summary>
    public virtual void Play()
    {
        if (!HasMedia) return;
        EnginePlay();
        SetState(PlaybackState.Playing);
    }

    public void Pause()
    {
        if (!HasMedia || State != PlaybackState.Playing) return;
        EnginePause();
        SetState(PlaybackState.Paused);
    }

    /// <summary>Stops and goes back to the beginning.</summary>
    public void Stop()
    {
        if (!HasMedia) return;
        EngineStop();
        SetPosition(TimeSpan.Zero);
        SetState(PlaybackState.Stopped);
    }

    public void TogglePlayback()
    {
        if (State == PlaybackState.Playing) Pause();
        else Play();
    }

    /// <summary>Jumps to a position (limited to the length).</summary>
    public void Seek(TimeSpan position)
    {
        if (!HasMedia) return;
        var limit = Duration > TimeSpan.Zero ? Duration : TimeSpan.MaxValue;
        position = position < TimeSpan.Zero ? TimeSpan.Zero : position > limit ? limit : position;
        EnginePosition = position;
        SetPosition(position);
    }

    public void SeekBy(TimeSpan delta) => Seek(Position + delta);

    protected void SetState(PlaybackState state)
    {
        if (State == state) return;
        SetValue(StatePropertyKey, state);
        if (state == PlaybackState.Playing) _timer.Start();
        else _timer.Stop();
        RaiseEvent(new RoutedEventArgs(StateChangedEvent));
        OnStateChanged();
    }

    protected virtual void OnStateChanged()
    {
    }

    protected void SetDuration(TimeSpan duration) => SetValue(DurationPropertyKey, duration < TimeSpan.Zero ? TimeSpan.Zero : duration);

    /// <summary>Updates <see cref="Position"/> without telling the engine to seek.</summary>
    protected void SetPosition(TimeSpan position)
    {
        _updatingPosition = true;
        try
        {
            SetCurrentValue(PositionProperty, position);
        }
        finally
        {
            _updatingPosition = false;
        }
        UpdateTexts();
    }

    private void RefreshPosition()
    {
        if (!HasMedia) return;
        SetPosition(EnginePosition);
    }

    private void OnPositionChanged(TimeSpan position)
    {
        if (_updatingPosition) return;
        if (HasMedia) EnginePosition = position;
        UpdateTexts();
    }

    private void OnVolumeChanged()
    {
        EngineVolume(Volume, IsMuted);
        UpdateVolumeControls();
    }

    private void UpdateTexts()
    {
        SetValue(PositionTextPropertyKey, MediaTime.Format(Position));
        SetValue(DurationTextPropertyKey, MediaTime.Format(Duration));
        _seek?.Update(Position, Duration, HasMedia);
    }

    #endregion

    #region Template

    /// <summary>Hooks up the buttons and sliders that the template has: PART_PlayPause, PART_Stop, PART_Seek, PART_Volume, PART_Mute.</summary>
    protected void WireTransport()
    {
        if (GetTemplateChild("PART_PlayPause") is ButtonBase playPause) playPause.Click += (_, _) => TogglePlayback();
        if (GetTemplateChild("PART_Stop") is ButtonBase stop) stop.Click += (_, _) => Stop();

        _seek = GetTemplateChild("PART_Seek") is Slider seek ? new SeekController(seek, Seek) : null;
        if (_seek != null)
        {
            _seek.Previewing += position => SetValue(PositionTextPropertyKey, MediaTime.Format(position));
            _seek.Update(Position, Duration, HasMedia);
        }

        _volumeSlider = GetTemplateChild("PART_Volume") as Slider;
        if (_volumeSlider != null)
        {
            _volumeSlider.Minimum = 0;
            _volumeSlider.Maximum = 1;
            _volumeSlider.ValueChanged += (_, e) =>
            {
                if (_updatingVolume) return;
                Volume = e.NewValue;
                if (e.NewValue > 0 && IsMuted) IsMuted = false;
            };
        }
        _mute = GetTemplateChild("PART_Mute") as ToggleButton;
        if (_mute != null)
        {
            _mute.Click += (_, _) => IsMuted = _mute.IsChecked == true;
        }
        UpdateVolumeControls();
        UpdateTexts();
    }

    private void UpdateVolumeControls()
    {
        _updatingVolume = true;
        try
        {
            if (_volumeSlider != null) _volumeSlider.Value = IsMuted ? 0 : Volume;
            if (_mute != null) _mute.IsChecked = IsMuted || Volume <= 0;
        }
        finally
        {
            _updatingVolume = false;
        }
    }

    #endregion
}
