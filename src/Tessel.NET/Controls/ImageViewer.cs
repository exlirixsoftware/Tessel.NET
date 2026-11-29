using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Tessel.NET.Controls;

/// <summary>How an <see cref="ImageViewer"/> fits the image into its window.</summary>
public enum ImageFitMode
{
    /// <summary>The whole image is visible (smaller images are not enlarged unless <see cref="ImageViewer.ScaleUpToFit"/>).</summary>
    Fit,

    /// <summary>The image fills the window; the parts outside are cut off (and can be panned to).</summary>
    Fill,

    /// <summary>One pixel of the image is one pixel on screen (100%).</summary>
    ActualSize,

    /// <summary>A zoom the user (or your code) chose.</summary>
    Custom,
}

/// <summary>What the mouse wheel does in an <see cref="ImageViewer"/>.</summary>
public enum ImageWheelBehavior
{
    Zoom,

    /// <summary>Shows the next or the previous image of the gallery.</summary>
    Navigate,
}

public sealed class ImageFailedEventArgs(object item, string message) : EventArgs
{
    /// <summary>The source that could not be loaded.</summary>
    public object Item { get; } = item;

    public string Message { get; } = message;
}

/// <summary>
/// Shows pictures the way a photo viewer does: zoom with the mouse wheel (around the pointer), drag to pan, double-click to switch between
/// "fit" and 100%, rotate and flip, and step through a gallery with thumbnails or a slideshow. <see cref="Source"/> is one image (an
/// <see cref="ImageSource"/>, a file path or a <see cref="Uri"/>); put several into <see cref="Images"/> for a gallery.
/// <code>&lt;tessel:ImageViewer Source="C:\Photos\holiday.jpg" /&gt;</code>
/// </summary>
[TemplatePart(Name = "PART_Stage", Type = typeof(Canvas))]
[TemplatePart(Name = "PART_Image", Type = typeof(Image))]
[TemplatePart(Name = "PART_Thumbs", Type = typeof(ListBox))]
public class ImageViewer : Control
{
    private Canvas? _stage;
    private Image? _image;
    private ListBox? _thumbs;
    private double _zoom = 1;
    private double _offsetX;
    private double _offsetY;
    private bool _internal;
    private bool _panning;
    private Point _lastPoint;
    private ImageSource? _current;
    private object? _loadedFor;
    private readonly DispatcherTimer _slideshow = new();

    static ImageViewer()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(ImageViewer), new FrameworkPropertyMetadata(typeof(ImageViewer)));
        FocusableProperty.OverrideMetadata(typeof(ImageViewer), new FrameworkPropertyMetadata(true));
    }

    public ImageViewer()
    {
        Images.CollectionChanged += OnImagesChanged;
        _slideshow.Tick += (_, _) =>
        {
            if (Images.Count < 2) StopSlideshow();
            else Next(true);
        };
        Unloaded += (_, _) => _slideshow.Stop();
    }

    #region Dependency properties

    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(
        nameof(Source), typeof(object), typeof(ImageViewer), new PropertyMetadata(null, (d, _) => ((ImageViewer)d).LoadCurrent()));

    public static readonly DependencyProperty SelectedIndexProperty = DependencyProperty.Register(
        nameof(SelectedIndex), typeof(int), typeof(ImageViewer),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((ImageViewer)d).OnSelectedIndexChanged(), CoerceIndex));

    public static readonly DependencyProperty ZoomProperty = DependencyProperty.Register(
        nameof(Zoom), typeof(double), typeof(ImageViewer),
        new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, e) => ((ImageViewer)d).OnZoomPropertyChanged((double)e.NewValue)));

    public static readonly DependencyProperty MinZoomProperty = DependencyProperty.Register(
        nameof(MinZoom), typeof(double), typeof(ImageViewer), new PropertyMetadata(0.02, (d, _) => ((ImageViewer)d).Apply(), (_, v) => Math.Clamp((double)v, 0.001, 1)));

    public static readonly DependencyProperty MaxZoomProperty = DependencyProperty.Register(
        nameof(MaxZoom), typeof(double), typeof(ImageViewer), new PropertyMetadata(32d, (d, _) => ((ImageViewer)d).Apply(), (_, v) => Math.Clamp((double)v, 1, 256)));

    public static readonly DependencyProperty FitModeProperty = DependencyProperty.Register(
        nameof(FitMode), typeof(ImageFitMode), typeof(ImageViewer), new PropertyMetadata(ImageFitMode.Fit, (d, _) => ((ImageViewer)d).OnFitModeChanged()));

    public static readonly DependencyProperty ScaleUpToFitProperty = DependencyProperty.Register(
        nameof(ScaleUpToFit), typeof(bool), typeof(ImageViewer), new PropertyMetadata(false, (d, _) => ((ImageViewer)d).Apply()));

    public static readonly DependencyProperty ShowToolbarProperty = DependencyProperty.Register(
        nameof(ShowToolbar), typeof(bool), typeof(ImageViewer), new PropertyMetadata(true));

    public static readonly DependencyProperty ShowThumbnailsProperty = DependencyProperty.Register(
        nameof(ShowThumbnails), typeof(bool), typeof(ImageViewer), new PropertyMetadata(true));

    public static readonly DependencyProperty ShowInfoProperty = DependencyProperty.Register(
        nameof(ShowInfo), typeof(bool), typeof(ImageViewer), new PropertyMetadata(true));

    public static readonly DependencyProperty SlideshowIntervalProperty = DependencyProperty.Register(
        nameof(SlideshowInterval), typeof(TimeSpan), typeof(ImageViewer), new PropertyMetadata(TimeSpan.FromSeconds(3), (d, _) => ((ImageViewer)d).UpdateSlideshowInterval()));

    public static readonly DependencyProperty WheelBehaviorProperty = DependencyProperty.Register(
        nameof(WheelBehavior), typeof(ImageWheelBehavior), typeof(ImageViewer), new PropertyMetadata(ImageWheelBehavior.Zoom));

    private static readonly DependencyPropertyKey RotationPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(Rotation), typeof(int), typeof(ImageViewer), new PropertyMetadata(0));

    public static readonly DependencyProperty RotationProperty = RotationPropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey IsFlippedPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(IsFlipped), typeof(bool), typeof(ImageViewer), new PropertyMetadata(false));

    public static readonly DependencyProperty IsFlippedProperty = IsFlippedPropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey IsSlideshowRunningPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(IsSlideshowRunning), typeof(bool), typeof(ImageViewer), new PropertyMetadata(false));

    public static readonly DependencyProperty IsSlideshowRunningProperty = IsSlideshowRunningPropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey InfoPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(Info), typeof(string), typeof(ImageViewer), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty InfoProperty = InfoPropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey IsGalleryPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(IsGallery), typeof(bool), typeof(ImageViewer), new PropertyMetadata(false));

    public static readonly DependencyProperty IsGalleryProperty = IsGalleryPropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey HasImagePropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(HasImage), typeof(bool), typeof(ImageViewer), new PropertyMetadata(false));

    public static readonly DependencyProperty HasImageProperty = HasImagePropertyKey.DependencyProperty;

    public static readonly RoutedEvent SelectedIndexChangedEvent = EventManager.RegisterRoutedEvent(
        nameof(SelectedIndexChanged), RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(ImageViewer));

    /// <summary>The picture: an <see cref="ImageSource"/>, a file path, a <see cref="Uri"/> or an address. Ignored while <see cref="Images"/> has items.</summary>
    public object? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    /// <summary>The index of the picture that is shown in the gallery (<see cref="Images"/>).</summary>
    public int SelectedIndex
    {
        get => (int)GetValue(SelectedIndexProperty);
        set => SetValue(SelectedIndexProperty, value);
    }

    /// <summary>The zoom: 1 is 100% (a pixel of the picture is a pixel on screen). Setting it makes the fit mode <see cref="ImageFitMode.Custom"/>.</summary>
    public double Zoom
    {
        get => (double)GetValue(ZoomProperty);
        set => SetValue(ZoomProperty, value);
    }

    public double MinZoom
    {
        get => (double)GetValue(MinZoomProperty);
        set => SetValue(MinZoomProperty, value);
    }

    public double MaxZoom
    {
        get => (double)GetValue(MaxZoomProperty);
        set => SetValue(MaxZoomProperty, value);
    }

    public ImageFitMode FitMode
    {
        get => (ImageFitMode)GetValue(FitModeProperty);
        set => SetValue(FitModeProperty, value);
    }

    /// <summary>Lets "fit" enlarge pictures that are smaller than the window.</summary>
    public bool ScaleUpToFit
    {
        get => (bool)GetValue(ScaleUpToFitProperty);
        set => SetValue(ScaleUpToFitProperty, value);
    }

    public bool ShowToolbar
    {
        get => (bool)GetValue(ShowToolbarProperty);
        set => SetValue(ShowToolbarProperty, value);
    }

    /// <summary>The strip of thumbnails under a gallery of more than one picture.</summary>
    public bool ShowThumbnails
    {
        get => (bool)GetValue(ShowThumbnailsProperty);
        set => SetValue(ShowThumbnailsProperty, value);
    }

    /// <summary>The size, the zoom and the position in the gallery, in a corner.</summary>
    public bool ShowInfo
    {
        get => (bool)GetValue(ShowInfoProperty);
        set => SetValue(ShowInfoProperty, value);
    }

    /// <summary>The time each picture is shown in the slideshow.</summary>
    public TimeSpan SlideshowInterval
    {
        get => (TimeSpan)GetValue(SlideshowIntervalProperty);
        set => SetValue(SlideshowIntervalProperty, value);
    }

    public ImageWheelBehavior WheelBehavior
    {
        get => (ImageWheelBehavior)GetValue(WheelBehaviorProperty);
        set => SetValue(WheelBehaviorProperty, value);
    }

    /// <summary>The turn of the picture: 0, 90, 180 or 270 degrees clockwise.</summary>
    public int Rotation => (int)GetValue(RotationProperty);

    /// <summary>True when the picture is mirrored left to right.</summary>
    public bool IsFlipped => (bool)GetValue(IsFlippedProperty);

    public bool IsSlideshowRunning => (bool)GetValue(IsSlideshowRunningProperty);

    /// <summary>A line about the picture: its size, the zoom and the place in the gallery.</summary>
    public string Info => (string)GetValue(InfoProperty);

    /// <summary>True when <see cref="Images"/> has more than one picture (the buttons to step through them and the thumbnails are shown).</summary>
    public bool IsGallery => (bool)GetValue(IsGalleryProperty);

    /// <summary>True when a picture is shown.</summary>
    public bool HasImage => (bool)GetValue(HasImageProperty);

    #endregion

    /// <summary>The pictures of a gallery: <see cref="ImageSource"/>s, file paths or <see cref="Uri"/>s.</summary>
    public ObservableCollection<object> Images { get; } = [];

    /// <summary>The picture that is shown (null when there is none or it could not be loaded).</summary>
    public ImageSource? CurrentImage => _current;

    public event RoutedEventHandler SelectedIndexChanged
    {
        add => AddHandler(SelectedIndexChangedEvent, value);
        remove => RemoveHandler(SelectedIndexChangedEvent, value);
    }

    /// <summary>Raised when a picture cannot be loaded (a missing file, a format that is not supported).</summary>
    public event EventHandler<ImageFailedEventArgs>? ImageFailed;

    #region Loading

    private static object CoerceIndex(DependencyObject d, object value)
    {
        var count = ((ImageViewer)d).Images.Count;
        return count == 0 ? 0 : Math.Clamp((int)value, 0, count - 1);
    }

    private object? CurrentItem => Images.Count > 0 ? Images[Math.Clamp(SelectedIndex, 0, Images.Count - 1)] : Source;

    /// <summary>Makes an image from a source: an <see cref="ImageSource"/> as it is, a path or an address loaded.</summary>
    internal ImageSource? Load(object? item)
    {
        try
        {
            switch (item)
            {
                case null:
                    return null;
                case ImageSource image:
                    return image;
                case Uri uri:
                    return Open(uri);
                case string text when !string.IsNullOrWhiteSpace(text):
                    return Open(Uri.TryCreate(text, UriKind.Absolute, out var absolute) ? absolute : new Uri(Path.GetFullPath(text)));
                default:
                    return null;
            }
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UriFormatException or ArgumentException or UnauthorizedAccessException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            ImageFailed?.Invoke(this, new ImageFailedEventArgs(item!, ex.Message));
            return null;
        }
    }

    private static BitmapImage Open(Uri uri)
    {
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.UriSource = uri;
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
        bitmap.EndInit();
        if (bitmap.CanFreeze) bitmap.Freeze();
        return bitmap;
    }

    private void LoadCurrent()
    {
        var item = CurrentItem;
        if (!ReferenceEquals(item, _loadedFor) || _current == null)
        {
            _loadedFor = item;
            _current = Load(item);
            SetValue(HasImagePropertyKey, _current != null);
            if (_image != null)
            {
                _image.Source = _current;
                RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
            }
            // a new picture starts with the fit mode (and no turn)
            _offsetX = _offsetY = 0;
            SetValue(RotationPropertyKey, 0);
            SetValue(IsFlippedPropertyKey, false);
            if (FitMode == ImageFitMode.Custom) SetCurrentValue(FitModeProperty, ImageFitMode.Fit);
        }
        Apply();
    }

    private void OnImagesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        CoerceValue(SelectedIndexProperty);
        SetCurrentValue(SelectedIndexProperty, SelectedIndex);
        SetValue(IsGalleryPropertyKey, Images.Count > 1);
        _loadedFor = null;
        LoadCurrent();
        UpdateThumbs();
        if (Images.Count < 2) StopSlideshow();
    }

    private void OnSelectedIndexChanged()
    {
        LoadCurrent();
        UpdateThumbs();
        RaiseEvent(new RoutedEventArgs(SelectedIndexChangedEvent));
    }

    private void UpdateThumbs()
    {
        if (_thumbs != null && _thumbs.SelectedIndex != SelectedIndex && Images.Count > 0)
        {
            _thumbs.SelectedIndex = SelectedIndex;
            _thumbs.ScrollIntoView(_thumbs.SelectedItem);
        }
    }

    #endregion

    #region Template

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (_stage != null) _stage.SizeChanged -= OnStageSizeChanged;

        _stage = GetTemplateChild("PART_Stage") as Canvas;
        _image = GetTemplateChild("PART_Image") as Image;
        _thumbs = GetTemplateChild("PART_Thumbs") as ListBox;
        if (_stage != null) _stage.SizeChanged += OnStageSizeChanged;
        if (_thumbs != null)
        {
            _thumbs.ItemsSource = Images;
            _thumbs.SelectionChanged += (_, _) =>
            {
                if (_thumbs.SelectedIndex >= 0 && _thumbs.SelectedIndex != SelectedIndex) SelectedIndex = _thumbs.SelectedIndex;
            };
        }
        if (_image != null)
        {
            _image.Source = _current;
            _image.Stretch = Stretch.Fill;
            _image.Width = double.NaN;
        }
        WireButtons();
        Apply();
        UpdateThumbs();
    }

    private void WireButtons()
    {
        void Hook(string name, Action action)
        {
            if (GetTemplateChild(name) is System.Windows.Controls.Primitives.ButtonBase button) button.Click += (_, _) => action();
        }
        Hook("PART_Previous", () => Previous());
        Hook("PART_Next", () => Next());
        Hook("PART_ZoomIn", ZoomIn);
        Hook("PART_ZoomOut", ZoomOut);
        Hook("PART_Fit", FitToWindow);
        Hook("PART_Actual", ActualSize);
        Hook("PART_RotateLeft", RotateLeft);
        Hook("PART_RotateRight", RotateRight);
        Hook("PART_Flip", FlipHorizontal);
        Hook("PART_Slideshow", ToggleSlideshow);
        Hook("PART_Copy", () => CopyToClipboard());
    }

    private void OnStageSizeChanged(object sender, SizeChangedEventArgs e) => Apply();

    #endregion

    #region Geometry

    private (double Width, double Height) PixelSize
    {
        get
        {
            switch (_current)
            {
                case BitmapSource bitmap:
                    return (bitmap.PixelWidth, bitmap.PixelHeight);
                case { } image:
                    return (image.Width, image.Height);
                default:
                    return (0, 0);
            }
        }
    }

    private (double Width, double Height) Rotated()
    {
        var (w, h) = PixelSize;
        return Rotation % 180 == 0 ? (w, h) : (h, w);
    }

    private double FitScale(double viewW, double viewH, bool fill)
    {
        var (rw, rh) = Rotated();
        if (rw <= 0 || rh <= 0) return 1;
        var scale = fill ? Math.Max(viewW / rw, viewH / rh) : Math.Min(viewW / rw, viewH / rh);
        return !fill && !ScaleUpToFit ? Math.Min(scale, 1) : scale;
    }

    /// <summary>The matrix that places the image in the stage: centered, scaled, mirrored, turned and moved by the pan.</summary>
    internal Matrix CurrentMatrix
    {
        get
        {
            var (w, h) = PixelSize;
            var matrix = Matrix.Identity;
            matrix.Translate(-w / 2, -h / 2);
            matrix.Scale(IsFlipped ? -_zoom : _zoom, _zoom);
            matrix.Rotate(Rotation);
            matrix.Translate((_stage?.ActualWidth ?? 0) / 2 + _offsetX, (_stage?.ActualHeight ?? 0) / 2 + _offsetY);
            return matrix;
        }
    }

    internal double OffsetX => _offsetX;

    internal double OffsetY => _offsetY;

    /// <summary>True when the picture is larger than the window in some direction, so it can be dragged.</summary>
    public bool CanPan
    {
        get
        {
            if (_stage == null) return false;
            var (rw, rh) = Rotated();
            return rw * _zoom > _stage.ActualWidth + 0.5 || rh * _zoom > _stage.ActualHeight + 0.5;
        }
    }

    private void Apply()
    {
        if (_stage == null || _image == null) return;
        var viewW = _stage.ActualWidth;
        var viewH = _stage.ActualHeight;

        if (_current == null)
        {
            _image.Visibility = Visibility.Collapsed;
            SetValue(InfoPropertyKey, string.Empty);
            return;
        }
        _image.Visibility = Visibility.Visible;
        if (viewW <= 0 || viewH <= 0) return;

        var (w, h) = PixelSize;
        _image.Width = w;
        _image.Height = h;
        Canvas.SetLeft(_image, 0);
        Canvas.SetTop(_image, 0);

        _zoom = FitMode switch
        {
            ImageFitMode.Fit => FitScale(viewW, viewH, false),
            ImageFitMode.Fill => FitScale(viewW, viewH, true),
            ImageFitMode.ActualSize => 1,
            _ => _zoom,
        };
        _zoom = Math.Clamp(_zoom, MinZoom, MaxZoom);

        // the picture cannot be dragged out of the window: it stays centered in a direction where it is smaller
        var (rw, rh) = Rotated();
        var maxX = Math.Max(0, (rw * _zoom - viewW) / 2);
        var maxY = Math.Max(0, (rh * _zoom - viewH) / 2);
        _offsetX = Math.Clamp(_offsetX, -maxX, maxX);
        _offsetY = Math.Clamp(_offsetY, -maxY, maxY);

        _image.RenderTransform = new MatrixTransform(CurrentMatrix);
        RenderOptions.SetBitmapScalingMode(_image, _zoom >= 3 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
        Cursor = CanPan ? Cursors.Hand : null;

        _internal = true;
        try
        {
            if (Math.Abs(Zoom - _zoom) > 1e-12) SetCurrentValue(ZoomProperty, _zoom);
        }
        finally
        {
            _internal = false;
        }

        var place = Images.Count > 1 ? $"   {SelectedIndex + 1} / {Images.Count}" : string.Empty;
        SetValue(InfoPropertyKey, $"{w:0} × {h:0}   {_zoom:P0}{place}");
    }

    private void OnZoomPropertyChanged(double value)
    {
        if (_internal) return;
        _zoom = Math.Clamp(value, MinZoom, MaxZoom);
        if (FitMode != ImageFitMode.Custom) SetCurrentValue(FitModeProperty, ImageFitMode.Custom);
        else Apply();
    }

    private void OnFitModeChanged()
    {
        if (FitMode != ImageFitMode.Custom) _offsetX = _offsetY = 0;
        Apply();
    }

    #endregion

    #region Commands

    /// <summary>Zooms by <paramref name="factor"/> keeping the point of the picture under <paramref name="anchor"/> (a point of the window; the center when null) where it is.</summary>
    public void ZoomBy(double factor, Point? anchor = null)
    {
        if (_stage == null || _current == null) return;
        var target = Math.Clamp(_zoom * factor, MinZoom, MaxZoom);
        var ratio = target / _zoom;
        var center = new Point(_stage.ActualWidth / 2, _stage.ActualHeight / 2);
        var at = anchor ?? center;
        _offsetX = (at.X - center.X) - ((at.X - center.X) - _offsetX) * ratio;
        _offsetY = (at.Y - center.Y) - ((at.Y - center.Y) - _offsetY) * ratio;
        _zoom = target;
        if (FitMode != ImageFitMode.Custom) SetCurrentValue(FitModeProperty, ImageFitMode.Custom);
        Apply();
    }

    public void ZoomIn() => ZoomBy(1.25);

    public void ZoomOut() => ZoomBy(0.8);

    /// <summary>Shows the whole picture.</summary>
    public void FitToWindow() => FitMode = ImageFitMode.Fit;

    /// <summary>Shows the picture at 100%.</summary>
    public void ActualSize() => FitMode = ImageFitMode.ActualSize;

    public void RotateRight() => RotateBy(90);

    public void RotateLeft() => RotateBy(270);

    private void RotateBy(int degrees)
    {
        if (_current == null) return;
        SetValue(RotationPropertyKey, (Rotation + degrees) % 360);
        _offsetX = _offsetY = 0;
        Apply();
    }

    /// <summary>Mirrors the picture left to right.</summary>
    public void FlipHorizontal()
    {
        if (_current == null) return;
        SetValue(IsFlippedPropertyKey, !IsFlipped);
        _offsetX = -_offsetX;
        Apply();
    }

    /// <summary>Back to the fit mode with no turn and no mirror.</summary>
    public void Reset()
    {
        SetValue(RotationPropertyKey, 0);
        SetValue(IsFlippedPropertyKey, false);
        _offsetX = _offsetY = 0;
        FitMode = ImageFitMode.Fit;
        Apply();
    }

    /// <summary>Moves the picture by a distance in pixels (a drag does this); it cannot leave the window.</summary>
    internal void PanBy(double dx, double dy)
    {
        _offsetX += dx;
        _offsetY += dy;
        Apply();
    }

    public bool Next(bool wrap = false)
    {
        if (Images.Count < 2) return false;
        if (SelectedIndex + 1 < Images.Count) SelectedIndex++;
        else if (wrap) SelectedIndex = 0;
        else return false;
        return true;
    }

    public bool Previous(bool wrap = false)
    {
        if (Images.Count < 2) return false;
        if (SelectedIndex > 0) SelectedIndex--;
        else if (wrap) SelectedIndex = Images.Count - 1;
        else return false;
        return true;
    }

    public void StartSlideshow()
    {
        if (Images.Count < 2) return;
        UpdateSlideshowInterval();
        _slideshow.Start();
        SetValue(IsSlideshowRunningPropertyKey, true);
    }

    public void StopSlideshow()
    {
        _slideshow.Stop();
        SetValue(IsSlideshowRunningPropertyKey, false);
    }

    public void ToggleSlideshow()
    {
        if (IsSlideshowRunning) StopSlideshow();
        else StartSlideshow();
    }

    private void UpdateSlideshowInterval() => _slideshow.Interval = SlideshowInterval > TimeSpan.Zero ? SlideshowInterval : TimeSpan.FromSeconds(3);

    /// <summary>Puts the picture on the clipboard.</summary>
    public bool CopyToClipboard()
    {
        if (_current is not BitmapSource bitmap) return false;
        try
        {
            Clipboard.SetImage(bitmap);
            return true;
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            return false;
        }
    }

    #endregion

    #region Input

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_stage == null || _current == null) return;
        if (WheelBehavior == ImageWheelBehavior.Navigate && Images.Count > 1)
        {
            if (e.Delta < 0) Next();
            else Previous();
        }
        else
        {
            ZoomBy(Math.Pow(1.15, e.Delta / 120.0), e.GetPosition(_stage));
        }
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        if (_stage == null || _current == null || !_stage.IsMouseOver) return;
        if (e.ClickCount == 2)
        {
            if (FitMode == ImageFitMode.Fit)
            {
                var at = e.GetPosition(_stage);
                FitMode = ImageFitMode.Custom;
                ZoomBy(1 / _zoom, at);
            }
            else
            {
                FitToWindow();
            }
            e.Handled = true;
            return;
        }
        if (CanPan)
        {
            _panning = true;
            _lastPoint = e.GetPosition(this);
            CaptureMouse();
            Cursor = Cursors.SizeAll;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_panning) return;
        var point = e.GetPosition(this);
        PanBy(point.X - _lastPoint.X, point.Y - _lastPoint.Y);
        _lastPoint = point;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        EndPan();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        EndPan();
    }

    private void EndPan()
    {
        if (!_panning) return;
        _panning = false;
        if (IsMouseCaptured) ReleaseMouseCapture();
        Cursor = CanPan ? Cursors.Hand : null;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        var handled = true;
        switch (e.Key)
        {
            case Key.Add or Key.OemPlus:
                ZoomIn();
                break;
            case Key.Subtract or Key.OemMinus:
                ZoomOut();
                break;
            case Key.D0 or Key.NumPad0:
                FitToWindow();
                break;
            case Key.D1 or Key.NumPad1:
                ActualSize();
                break;
            case Key.R:
                if (shift) RotateLeft();
                else RotateRight();
                break;
            case Key.H:
                FlipHorizontal();
                break;
            case Key.Left:
                if (CanPan) PanBy(40, 0);
                else Previous();
                break;
            case Key.Right:
                if (CanPan) PanBy(-40, 0);
                else Next();
                break;
            case Key.Up:
                PanBy(0, 40);
                break;
            case Key.Down:
                PanBy(0, -40);
                break;
            case Key.Home:
                if (Images.Count > 0) SelectedIndex = 0;
                break;
            case Key.End:
                if (Images.Count > 0) SelectedIndex = Images.Count - 1;
                break;
            case Key.Space or Key.Enter:
                ToggleSlideshow();
                break;
            case Key.Escape:
                StopSlideshow();
                break;
            case Key.C when (Keyboard.Modifiers & ModifierKeys.Control) != 0:
                CopyToClipboard();
                break;
            default:
                handled = false;
                break;
        }
        if (handled) e.Handled = true;
    }

    #endregion
}

/// <summary>Makes a small picture of a gallery item for the strip of thumbnails.</summary>
internal sealed class ImageThumbnailConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        try
        {
            switch (value)
            {
                case BitmapSource bitmap:
                    return bitmap;
                case ImageSource image:
                    return image;
                case string or Uri:
                    var uri = value as Uri ?? (Uri.TryCreate((string)value, UriKind.Absolute, out var absolute) ? absolute : new Uri(Path.GetFullPath((string)value)));
                    var thumb = new BitmapImage();
                    thumb.BeginInit();
                    thumb.UriSource = uri;
                    thumb.DecodePixelHeight = 120;
                    thumb.CacheOption = BitmapCacheOption.OnLoad;
                    thumb.EndInit();
                    if (thumb.CanFreeze) thumb.Freeze();
                    return thumb;
                default:
                    return null;
            }
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UriFormatException or ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}
