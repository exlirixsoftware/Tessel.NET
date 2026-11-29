using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Tessel.NET.Controls;

/// <summary>
/// A video player with the controls people expect: play and pause (also by clicking the picture), a seek bar, volume and mute, speed,
/// full screen (double-click or F), a big play button, a buffering indicator, and controls that hide while the video plays and the mouse rests.
/// It plays what Windows can play (mp4, wmv, avi, mov, mkv...). Keyboard: Space or K play/pause, Left/Right 5 seconds, J/L 10 seconds,
/// Up/Down volume, M mute, F full screen, Esc leaves full screen, 0 to 9 jump to 0% to 90%.
/// <code>&lt;tessel:VideoPlayer Source="C:\Videos\clip.mp4" AutoPlay="True" /&gt;</code>
/// </summary>
[TemplatePart(Name = "PART_Media", Type = typeof(MediaElement))]
[TemplatePart(Name = "PART_Surface", Type = typeof(FrameworkElement))]
[TemplatePart(Name = "PART_FullScreen", Type = typeof(ButtonBase))]
[TemplatePart(Name = "PART_Speed", Type = typeof(ButtonBase))]
[TemplatePart(Name = "PART_BigPlay", Type = typeof(ButtonBase))]
public class VideoPlayer : MediaPlayerBase
{
    private static readonly double[] Speeds = [0.5, 0.75, 1, 1.25, 1.5, 2];

    private MediaElement? _media;
    private FrameworkElement? _surface;
    private readonly DispatcherTimer _hideTimer = new();
    private bool _wantPlay;
    private bool _opened;
    private Uri? _loadedSource;

    // full screen
    private Window? _fullScreenWindow;
    private Panel? _fsPanel;
    private int _fsIndex;
    private FrameworkElement? _fsPlaceholder;
    private object? _fsWidth;
    private object? _fsHeight;

    static VideoPlayer()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(VideoPlayer), new FrameworkPropertyMetadata(typeof(VideoPlayer)));
        FocusableProperty.OverrideMetadata(typeof(VideoPlayer), new FrameworkPropertyMetadata(true));
    }

    public VideoPlayer()
    {
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            if (State == PlaybackState.Playing && !IsMouseOverControls) SetValue(ControlsVisiblePropertyKey, false);
        };
        // moving the player into (or out of) the full screen window unloads it for a moment, so only the timer is stopped here
        Unloaded += (_, _) => _hideTimer.Stop();
        // the player is loaded again after a move: the controls must hide again while the video plays
        Loaded += (_, _) => RestartHideTimer();
    }

    #region Dependency properties

    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(
        nameof(Source), typeof(object), typeof(VideoPlayer), new PropertyMetadata(null, (d, _) => ((VideoPlayer)d).OnSourceChanged()));

    public static readonly DependencyProperty AutoPlayProperty = DependencyProperty.Register(
        nameof(AutoPlay), typeof(bool), typeof(VideoPlayer), new PropertyMetadata(true));

    public static readonly DependencyProperty IsLoopingProperty = DependencyProperty.Register(
        nameof(IsLooping), typeof(bool), typeof(VideoPlayer), new PropertyMetadata(false));

    public static readonly DependencyProperty StretchProperty = DependencyProperty.Register(
        nameof(Stretch), typeof(Stretch), typeof(VideoPlayer), new PropertyMetadata(Stretch.Uniform));

    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title), typeof(string), typeof(VideoPlayer), new PropertyMetadata(null));

    public static readonly DependencyProperty ShowControlsProperty = DependencyProperty.Register(
        nameof(ShowControls), typeof(bool), typeof(VideoPlayer), new PropertyMetadata(true));

    public static readonly DependencyProperty AutoHideDelayProperty = DependencyProperty.Register(
        nameof(AutoHideDelay), typeof(TimeSpan), typeof(VideoPlayer), new PropertyMetadata(TimeSpan.FromSeconds(2.5)));

    public static readonly DependencyProperty IsFullScreenProperty = DependencyProperty.Register(
        nameof(IsFullScreen), typeof(bool), typeof(VideoPlayer), new PropertyMetadata(false, (d, e) => ((VideoPlayer)d).OnFullScreenChanged((bool)e.NewValue)));

    private static readonly DependencyPropertyKey HasVideoPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(HasVideo), typeof(bool), typeof(VideoPlayer), new PropertyMetadata(false));

    public static readonly DependencyProperty HasVideoProperty = HasVideoPropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey HasSourcePropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(HasSource), typeof(bool), typeof(VideoPlayer), new PropertyMetadata(false));

    public static readonly DependencyProperty HasSourceProperty = HasSourcePropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey IsBufferingPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(IsBuffering), typeof(bool), typeof(VideoPlayer), new PropertyMetadata(false));

    public static readonly DependencyProperty IsBufferingProperty = IsBufferingPropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey ControlsVisiblePropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(ControlsVisible), typeof(bool), typeof(VideoPlayer), new PropertyMetadata(true));

    public static readonly DependencyProperty ControlsVisibleProperty = ControlsVisiblePropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey ErrorPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(Error), typeof(string), typeof(VideoPlayer), new PropertyMetadata(null));

    public static readonly DependencyProperty ErrorProperty = ErrorPropertyKey.DependencyProperty;

    /// <summary>The video or audio: a file path, a <see cref="Uri"/> or an address.</summary>
    public object? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    /// <summary>Starts playing as soon as a source is set (otherwise the first picture is shown and the video waits).</summary>
    public bool AutoPlay
    {
        get => (bool)GetValue(AutoPlayProperty);
        set => SetValue(AutoPlayProperty, value);
    }

    /// <summary>Starts again when the video ends.</summary>
    public bool IsLooping
    {
        get => (bool)GetValue(IsLoopingProperty);
        set => SetValue(IsLoopingProperty, value);
    }

    public Stretch Stretch
    {
        get => (Stretch)GetValue(StretchProperty);
        set => SetValue(StretchProperty, value);
    }

    /// <summary>A heading shown at the top while the controls are visible.</summary>
    public string? Title
    {
        get => (string?)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    /// <summary>False hides the control bar for good (the keyboard still works).</summary>
    public bool ShowControls
    {
        get => (bool)GetValue(ShowControlsProperty);
        set => SetValue(ShowControlsProperty, value);
    }

    /// <summary>How long the controls stay after the mouse stopped moving, while the video plays.</summary>
    public TimeSpan AutoHideDelay
    {
        get => (TimeSpan)GetValue(AutoHideDelayProperty);
        set => SetValue(AutoHideDelayProperty, value);
    }

    /// <summary>Shows the player on the whole screen (the player is moved into a window and put back afterwards).</summary>
    public bool IsFullScreen
    {
        get => (bool)GetValue(IsFullScreenProperty);
        set => SetValue(IsFullScreenProperty, value);
    }

    /// <summary>True when the media has a picture (false for music).</summary>
    public bool HasVideo => (bool)GetValue(HasVideoProperty);

    public bool HasSource => (bool)GetValue(HasSourceProperty);

    public bool IsBuffering => (bool)GetValue(IsBufferingProperty);

    /// <summary>True while the control bar is shown.</summary>
    public bool ControlsVisible => (bool)GetValue(ControlsVisibleProperty);

    /// <summary>The reason the media could not be played (null when it can).</summary>
    public string? Error => (string?)GetValue(ErrorProperty);

    /// <summary>The video's own width and height in pixels (0 until it is open).</summary>
    public Size VideoSize => _media is { NaturalVideoWidth: > 0 } m ? new Size(m.NaturalVideoWidth, m.NaturalVideoHeight) : default;

    #endregion

    public event EventHandler? MediaOpened;

    /// <summary>Raised when the video reached its end (and it does not loop).</summary>
    public event EventHandler? MediaEnded;

    public event EventHandler<MediaFailedEventArgs>? MediaFailed;

    protected override bool HasMedia => _media != null && HasSource && _opened;

    protected override TimeSpan EnginePosition
    {
        get => _media?.Position ?? TimeSpan.Zero;
        set
        {
            if (_media != null) _media.Position = value;
        }
    }

    internal bool IsMouseOverControls => GetTemplateChild("PART_Controls") is FrameworkElement controls && controls.IsMouseOver;

    #region Engine

    protected override void EngineVolume(double volume, bool muted)
    {
        if (_media == null) return;
        _media.Volume = volume;
        _media.IsMuted = muted;
    }

    protected override void EngineSpeed(double speed)
    {
        if (_media != null) _media.SpeedRatio = speed;
    }

    protected override void EnginePlay() => _media?.Play();

    protected override void EnginePause() => _media?.Pause();

    protected override void EngineStop() => _media?.Stop();

    private Uri? ResolveSource() => Source switch
    {
        Uri uri => uri,
        string text when !string.IsNullOrWhiteSpace(text) => Uri.TryCreate(text, UriKind.Absolute, out var absolute) ? absolute : new Uri(Path.GetFullPath(text)),
        _ => null,
    };

    private void OnSourceChanged()
    {
        _opened = false;
        _wantPlay = AutoPlay;
        SetValue(HasVideoPropertyKey, false);
        SetValue(ErrorPropertyKey, null);
        SetDuration(TimeSpan.Zero);
        SetPosition(TimeSpan.Zero);
        SetState(PlaybackState.Stopped);

        Uri? uri;
        try
        {
            uri = ResolveSource();
        }
        catch (Exception ex) when (ex is ArgumentException or UriFormatException or NotSupportedException or PathTooLongException)
        {
            uri = null;
            SetValue(ErrorPropertyKey, ex.Message);
        }
        SetValue(HasSourcePropertyKey, uri != null);
        _loadedSource = uri;
        Attach();
    }

    private void Attach()
    {
        if (_media == null) return;
        if (_loadedSource == null)
        {
            _media.Close();
            _media.Source = null;
            return;
        }

        _media.Source = _loadedSource;
        // a manual MediaElement opens its source when it is played; a video that should wait is paused as soon as it is open
        _media.Play();
    }

    private void OnMediaOpened()
    {
        _opened = true;
        SetValue(ErrorPropertyKey, null);
        SetDuration(_media!.NaturalDuration.HasTimeSpan ? _media.NaturalDuration.TimeSpan : TimeSpan.Zero);
        SetValue(HasVideoPropertyKey, _media.HasVideo);
        EngineVolume(Volume, IsMuted);
        EngineSpeed(SpeedRatio);
        if (_wantPlay)
        {
            SetState(PlaybackState.Playing);
        }
        else
        {
            // the first picture stays on screen until the user plays
            _media.Pause();
        }
        ShowControlsNow();
        MediaOpened?.Invoke(this, EventArgs.Empty);
    }

    private void OnMediaEnded()
    {
        if (IsLooping)
        {
            _media!.Position = TimeSpan.Zero;
            _media.Play();
            SetPosition(TimeSpan.Zero);
            return;
        }
        SetState(PlaybackState.Stopped);
        _media!.Pause();
        _media.Position = TimeSpan.Zero;
        SetPosition(TimeSpan.Zero);
        ShowControlsNow();
        MediaEnded?.Invoke(this, EventArgs.Empty);
    }

    private void OnMediaFailed(string message)
    {
        _opened = false;
        SetValue(ErrorPropertyKey, message);
        SetState(PlaybackState.Stopped);
        ShowControlsNow();
        MediaFailed?.Invoke(this, new MediaFailedEventArgs(null, message));
    }

    public override void Play()
    {
        if (!HasMedia) return;
        _wantPlay = true;
        base.Play();
        RestartHideTimer();
    }

    #endregion

    #region Template

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        WireTransport();

        if (_media != null)
        {
            _media.MediaOpened -= OnMediaElementOpened;
            _media.MediaEnded -= OnMediaElementEnded;
            _media.MediaFailed -= OnMediaElementFailed;
            _media.BufferingStarted -= OnBufferingStarted;
            _media.BufferingEnded -= OnBufferingEnded;
        }
        _media = GetTemplateChild("PART_Media") as MediaElement;
        if (_media != null)
        {
            _media.LoadedBehavior = MediaState.Manual;
            _media.UnloadedBehavior = MediaState.Manual;
            _media.ScrubbingEnabled = true;
            _media.MediaOpened += OnMediaElementOpened;
            _media.MediaEnded += OnMediaElementEnded;
            _media.MediaFailed += OnMediaElementFailed;
            _media.BufferingStarted += OnBufferingStarted;
            _media.BufferingEnded += OnBufferingEnded;
            EngineVolume(Volume, IsMuted);
            EngineSpeed(SpeedRatio);
            Attach();
        }

        _surface = GetTemplateChild("PART_Surface") as FrameworkElement;
        if (_surface != null)
        {
            _surface.MouseLeftButtonDown += (_, e) =>
            {
                Focus();
                if (e.ClickCount == 2) IsFullScreen = !IsFullScreen;
                else if (e.ClickCount == 1) TogglePlayback();
                e.Handled = true;
            };
        }
        if (GetTemplateChild("PART_BigPlay") is ButtonBase big) big.Click += (_, _) => Play();
        if (GetTemplateChild("PART_FullScreen") is ButtonBase full) full.Click += (_, _) => IsFullScreen = !IsFullScreen;
        if (GetTemplateChild("PART_Speed") is ButtonBase speed) speed.Click += (_, _) => CycleSpeed();
    }

    private void OnMediaElementOpened(object sender, RoutedEventArgs e) => OnMediaOpened();

    private void OnMediaElementEnded(object sender, RoutedEventArgs e) => OnMediaEnded();

    private void OnMediaElementFailed(object? sender, ExceptionRoutedEventArgs e) => OnMediaFailed(e.ErrorException?.Message ?? "The media cannot be played.");

    private void OnBufferingStarted(object sender, RoutedEventArgs e) => SetValue(IsBufferingPropertyKey, true);

    private void OnBufferingEnded(object sender, RoutedEventArgs e) => SetValue(IsBufferingPropertyKey, false);

    /// <summary>The next speed of 0.5, 0.75, 1, 1.25, 1.5 and 2 times.</summary>
    public void CycleSpeed()
    {
        var index = Array.FindIndex(Speeds, s => Math.Abs(s - SpeedRatio) < 0.01);
        SpeedRatio = Speeds[(index + 1) % Speeds.Length];
    }

    /// <summary>The picture that is on screen now (null when there is no video).</summary>
    public BitmapSource? CaptureFrame()
    {
        if (_media == null || !HasVideo || _media.ActualWidth < 1 || _media.ActualHeight < 1) return null;
        var bitmap = new RenderTargetBitmap((int)_media.ActualWidth, (int)_media.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(_media);
        bitmap.Freeze();
        return bitmap;
    }

    #endregion

    #region Controls and input

    private void ShowControlsNow()
    {
        SetValue(ControlsVisiblePropertyKey, true);
        RestartHideTimer();
    }

    private void RestartHideTimer()
    {
        _hideTimer.Stop();
        if (State != PlaybackState.Playing) return;
        _hideTimer.Interval = AutoHideDelay > TimeSpan.Zero ? AutoHideDelay : TimeSpan.FromSeconds(2.5);
        _hideTimer.Start();
    }

    protected override void OnStateChanged()
    {
        if (State == PlaybackState.Playing) RestartHideTimer();
        else ShowControlsNow();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!ControlsVisible) SetValue(ControlsVisiblePropertyKey, true);
        Cursor = null;
        RestartHideTimer();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        RestartHideTimer();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var handled = true;
        switch (e.Key)
        {
            case Key.Space or Key.K or Key.MediaPlayPause:
                TogglePlayback();
                break;
            case Key.Left:
                SeekBy(TimeSpan.FromSeconds((Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? -30 : -5));
                break;
            case Key.Right:
                SeekBy(TimeSpan.FromSeconds((Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 30 : 5));
                break;
            case Key.J:
                SeekBy(TimeSpan.FromSeconds(-10));
                break;
            case Key.L:
                SeekBy(TimeSpan.FromSeconds(10));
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
            case Key.F or Key.F11:
                IsFullScreen = !IsFullScreen;
                break;
            case Key.Escape when IsFullScreen:
                IsFullScreen = false;
                break;
            case >= Key.D0 and <= Key.D9:
                Seek(TimeSpan.FromTicks((long)(Duration.Ticks * (e.Key - Key.D0) / 10.0)));
                break;
            case >= Key.NumPad0 and <= Key.NumPad9:
                Seek(TimeSpan.FromTicks((long)(Duration.Ticks * (e.Key - Key.NumPad0) / 10.0)));
                break;
            case Key.OemPeriod:
                if (State == PlaybackState.Paused) SeekBy(TimeSpan.FromSeconds(1.0 / 25));
                break;
            case Key.OemComma:
                if (State == PlaybackState.Paused) SeekBy(TimeSpan.FromSeconds(-1.0 / 25));
                break;
            default:
                handled = false;
                break;
        }
        if (handled)
        {
            e.Handled = true;
            ShowControlsNow();
        }
    }

    #endregion

    #region Full screen

    private void OnFullScreenChanged(bool on)
    {
        if (on) EnterFullScreen();
        else LeaveFullScreen();
    }

    private void EnterFullScreen()
    {
        if (_fullScreenWindow != null) return;
        var parent = VisualTreeHelper.GetParent(this) as Panel;
        if (parent == null)
        {
            // only a player inside a panel can be moved: tell the application, which may do it its own way
            SetCurrentValue(IsFullScreenProperty, false);
            return;
        }

        _fsPanel = parent;
        _fsIndex = parent.Children.IndexOf(this);
        _fsWidth = ReadLocalValue(WidthProperty);
        _fsHeight = ReadLocalValue(HeightProperty);
        _fsPlaceholder = new Border { Width = ActualWidth, Height = ActualHeight, Margin = Margin, HorizontalAlignment = HorizontalAlignment, VerticalAlignment = VerticalAlignment };
        CopyGridPlacement(this, _fsPlaceholder);
        parent.Children.RemoveAt(_fsIndex);
        parent.Children.Insert(_fsIndex, _fsPlaceholder);

        Width = double.NaN;
        Height = double.NaN;
        _fullScreenWindow = new Window
        {
            WindowStyle = WindowStyle.None,
            WindowState = WindowState.Maximized,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Background = Brushes.Black,
            Owner = Window.GetWindow(_fsPlaceholder),
            Content = this,
        };
        _fullScreenWindow.Closed += (_, _) =>
        {
            if (IsFullScreen) SetCurrentValue(IsFullScreenProperty, false);
        };
        _fullScreenWindow.Show();
        Focus();
    }

    private static void CopyGridPlacement(UIElement from, UIElement to)
    {
        Grid.SetRow(to, Grid.GetRow(from));
        Grid.SetColumn(to, Grid.GetColumn(from));
        Grid.SetRowSpan(to, Grid.GetRowSpan(from));
        Grid.SetColumnSpan(to, Grid.GetColumnSpan(from));
        DockPanel.SetDock(to, DockPanel.GetDock(from));
    }

    private void LeaveFullScreen()
    {
        if (_fullScreenWindow == null) return;
        var window = _fullScreenWindow;
        _fullScreenWindow = null;
        window.Content = null;
        window.Close();

        if (_fsPanel != null && _fsPlaceholder != null)
        {
            var index = _fsPanel.Children.IndexOf(_fsPlaceholder);
            if (index >= 0)
            {
                _fsPanel.Children.RemoveAt(index);
                _fsPanel.Children.Insert(index, this);
            }
        }
        if (_fsWidth == DependencyProperty.UnsetValue) ClearValue(WidthProperty);
        else SetValue(WidthProperty, _fsWidth);
        if (_fsHeight == DependencyProperty.UnsetValue) ClearValue(HeightProperty);
        else SetValue(HeightProperty, _fsHeight);
        _fsPanel = null;
        _fsPlaceholder = null;
        Focus();
    }

    #endregion
}
