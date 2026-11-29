using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Tessel.NET.Controls;

namespace Tessel.Gallery.Pages;

public partial class MediaPage : UserControl
{
    private const string SampleVideo = @"C:\Windows\SystemApps\Microsoft.Windows.CloudExperienceHost_cw5n1h2txyewy\media\oobe-intro.mp4";

    private static readonly string[] PictureFilter = ["jpg", "jpeg", "png", "bmp", "gif", "tif", "tiff", "webp", "ico"];

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "TesselMediaDemo");

    public MediaPage()
    {
        InitializeComponent();
        LoadSamplePictures();
        BuildSampleMusic();
        SampleVideoButton.IsEnabled = File.Exists(SampleVideo);
        Video.MediaOpened += (_, _) => VideoInfo.Text = Video.HasVideo ? $"{Video.VideoSize.Width:0} × {Video.VideoSize.Height:0} pixels, {MediaTime.Format(Video.Duration)}" : $"Audio only, {MediaTime.Format(Video.Duration)}";
        Video.MediaFailed += (_, e) => VideoInfo.Text = "Cannot play this file: " + e.Message;
        Music.TrackChanged += (_, _) => UpdateMusicInfo();
        Music.StateChanged += (_, _) => UpdateMusicInfo();
        Unloaded += (_, _) =>
        {
            Music.Pause();
            Video.Pause();
        };
    }

    #region Pictures

    /// <summary>A picture drawn in code: a colored gradient with some shapes, so the demo needs no files.</summary>
    private static BitmapSource Draw(int width, int height, Color from, Color to, string label)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(from, to, 45), null, new Rect(0, 0, width, height));
            var random = new Random(label.GetHashCode());
            for (var i = 0; i < 26; i++)
            {
                var color = Color.FromArgb((byte)random.Next(25, 90), 255, 255, 255);
                var size = random.Next(height / 14, height / 3);
                dc.DrawEllipse(new SolidColorBrush(color), null, new Point(random.Next(width), random.Next(height)), size, size);
            }
            for (var x = 0; x < width; x += 100) dc.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(40, 0, 0, 0)), 1), new Point(x, 0), new Point(x, height));
            var text = new FormattedText(label, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI Semibold"), height / 7.0, Brushes.White, 1.0);
            dc.DrawText(text, new Point(width * 0.05, height * 0.05));
            var size2 = new FormattedText($"{width} × {height}", System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), height / 16.0, Brushes.White, 1.0);
            dc.DrawText(size2, new Point(width * 0.05, height * 0.05 + height / 6.0));
        }
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private void LoadSamplePictures()
    {
        Viewer.Images.Clear();
        Viewer.Images.Add(Draw(2400, 1500, Color.FromRgb(0x4F, 0x46, 0xE5), Color.FromRgb(0x08, 0x91, 0xB2), "Landscape"));
        Viewer.Images.Add(Draw(1200, 1800, Color.FromRgb(0xDB, 0x27, 0x77), Color.FromRgb(0xD9, 0x77, 0x06), "Portrait"));
        Viewer.Images.Add(Draw(1600, 1600, Color.FromRgb(0x05, 0x96, 0x69), Color.FromRgb(0x25, 0x63, 0xEB), "Square"));
        Viewer.Images.Add(Draw(3000, 1000, Color.FromRgb(0x7C, 0x3A, 0xED), Color.FromRgb(0xDC, 0x26, 0x26), "Panorama"));
        Viewer.Images.Add(Draw(640, 400, Color.FromRgb(0x1E, 0x29, 0x3B), Color.FromRgb(0x4F, 0x46, 0xE5), "Small"));
        Viewer.SelectedIndex = 0;
    }

    private void OnResetPictures(object sender, RoutedEventArgs e) => LoadSamplePictures();

    private void OnAddPictures(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Add pictures",
            Multiselect = true,
            Filter = "Pictures|" + string.Join(";", PictureFilter.Select(x => "*." + x)) + "|All files|*.*",
        };
        if (dialog.ShowDialog() != true) return;
        if (Viewer.Images.Count > 0 && Viewer.Images[0] is ImageSource) Viewer.Images.Clear();
        foreach (var file in dialog.FileNames) Viewer.Images.Add(file);
        Viewer.SelectedIndex = Math.Max(0, Viewer.Images.Count - dialog.FileNames.Length);
    }

    private void OnWheelMode(object sender, RoutedEventArgs e)
        => Viewer.WheelBehavior = ((System.Windows.Controls.Primitives.ToggleButton)sender).IsChecked == true ? ImageWheelBehavior.Navigate : ImageWheelBehavior.Zoom;

    #endregion

    #region Video

    private void OnOpenVideo(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Open a video or audio file",
            Filter = "Video and audio|*.mp4;*.m4v;*.mov;*.wmv;*.avi;*.mkv;*.mpg;*.mpeg;*.mp3;*.wav;*.wma;*.m4a;*.flac|All files|*.*",
        };
        if (dialog.ShowDialog() != true) return;
        Video.Title = Path.GetFileNameWithoutExtension(dialog.FileName);
        Video.Source = dialog.FileName;
        VideoInfo.Text = "Opening...";
    }

    private void OnSampleVideo(object sender, RoutedEventArgs e)
    {
        Video.Title = "Windows sample video";
        Video.Source = SampleVideo;
        VideoInfo.Text = "Opening...";
    }

    private void OnSnapshot(object sender, RoutedEventArgs e)
    {
        var frame = Video.CaptureFrame();
        if (frame == null)
        {
            VideoInfo.Text = "There is no picture to take (open a video first).";
            return;
        }
        Viewer.Images.Add(frame);
        Viewer.SelectedIndex = Viewer.Images.Count - 1;
        VideoInfo.Text = $"Took a {frame.PixelWidth} × {frame.PixelHeight} picture of the video and added it to the image viewer above.";
    }

    #endregion

    #region Music

    private static string Wave(string path, double[] notes, double noteSeconds, int voices = 1)
    {
        const int rate = 22050;
        var perNote = (int)(rate * noteSeconds);
        var samples = new short[perNote * notes.Length];
        for (var n = 0; n < notes.Length; n++)
        {
            for (var i = 0; i < perNote; i++)
            {
                var t = (double)i / rate;
                var envelope = Math.Min(1, i / 400.0) * Math.Exp(-t * 3.2);
                var value = 0.0;
                for (var v = 0; v < voices; v++) value += Math.Sin(2 * Math.PI * notes[n] * (v + 1) * t) / (v + 1);
                samples[n * perNote + i] = (short)(value * envelope * 8500);
            }
        }
        using var stream = File.Create(path);
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8.ToArray());
        writer.Write(36 + samples.Length * 2);
        writer.Write("WAVEfmt "u8.ToArray());
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(rate);
        writer.Write(rate * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8.ToArray());
        writer.Write(samples.Length * 2);
        foreach (var sample in samples) writer.Write(sample);
        return path;
    }

    private static double Note(int semitonesFromA4) => 440 * Math.Pow(2, semitonesFromA4 / 12.0);

    private void BuildSampleMusic()
    {
        Directory.CreateDirectory(_folder);
        var pieces = new (string Title, string Artist, int Root, int[] Pattern, double Length, Color Color)[]
        {
            ("Morning Arpeggio", "Tessel Ensemble", -9, [0, 4, 7, 12, 7, 4, 0, 4, 7, 12, 16, 12, 7, 4, 0, -5], 0.34, Color.FromRgb(0xD9, 0x77, 0x06)),
            ("Rain on Glass", "Tessel Ensemble", -2, [0, 3, 7, 10, 12, 10, 7, 3, 5, 8, 12, 15, 12, 8, 5, 0], 0.4, Color.FromRgb(0x08, 0x91, 0xB2)),
            ("Little Waltz", "Ada Quartet", -12, [0, 7, 12, 0, 7, 12, 2, 9, 14, 2, 9, 14, 4, 11, 16, 7], 0.3, Color.FromRgb(0xDB, 0x27, 0x77)),
            ("Night Walk", "Ada Quartet", -14, [0, 0, 7, 7, 8, 8, 7, 5, 5, 3, 3, 2, 2, 0, 7, 0], 0.45, Color.FromRgb(0x4F, 0x46, 0xE5)),
            ("Spark", "Alan & The Machines", -5, [0, 12, 7, 12, 4, 12, 7, 12, 5, 12, 9, 12, 7, 12, 4, 12], 0.22, Color.FromRgb(0x05, 0x96, 0x69)),
        };

        OnClearMusic(this, null!);
        foreach (var piece in pieces)
        {
            var file = Path.Combine(_folder, piece.Title.Replace(' ', '_') + ".wav");
            if (!File.Exists(file)) Wave(file, piece.Pattern.Select(p => Note(piece.Root + p)).ToArray(), piece.Length, 3);
            Music.Tracks.Add(new MediaTrack(piece.Title, new Uri(file), piece.Artist)
            {
                Artwork = Draw(240, 240, piece.Color, Color.FromRgb(0x1E, 0x29, 0x3B), piece.Title.Split(' ')[0]),
                Duration = TimeSpan.FromSeconds(piece.Pattern.Length * piece.Length),
            });
        }
    }

    private void UpdateMusicInfo()
    {
        MusicInfo.Text = Music.CurrentTrack == null
            ? "Nothing playing"
            : $"{Music.State}: {Music.CurrentTrack.DisplayName} (track {Music.CurrentIndex + 1} of {Music.Tracks.Count})";
    }

    private void OnSampleMusic(object sender, RoutedEventArgs e) => BuildSampleMusic();

    private void OnClearMusic(object sender, RoutedEventArgs e)
    {
        Music.Stop();
        Music.Clear();
        UpdateMusicInfo();
    }

    private void OnAddMusic(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Add music",
            Multiselect = true,
            Filter = "Audio|*.mp3;*.wav;*.wma;*.m4a;*.aac;*.flac|All files|*.*",
        };
        if (dialog.ShowDialog() != true) return;
        Music.AddFiles(dialog.FileNames);
    }

    private void OnAddFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Add the music of a folder" };
        if (dialog.ShowDialog() != true) return;
        var count = Music.AddFolder(dialog.FolderName, recursive: true);
        MusicInfo.Text = $"Added {count} track(s) from {dialog.FolderName}";
    }

    #endregion
}
