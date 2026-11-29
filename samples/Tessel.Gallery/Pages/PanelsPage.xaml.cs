using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Tessel.NET.Controls;

namespace Tessel.Gallery.Pages;

public partial class PanelsPage : UserControl
{
    private string _layout = string.Empty;
    private bool _ready;

    public PanelsPage()
    {
        InitializeComponent();
        foreach (var panel in Host.Panels)
        {
            var captured = panel;
            panel.Activated += (_, _) => ConsoleLog.WriteLine($"{captured.Title} is now in front", TerminalLineKind.Info);
            panel.Closed += (_, _) =>
            {
                ConsoleLog.WriteLine($"{captured.Title} closed", TerminalLineKind.Warning);
                UpdateInfo();
            };
            panel.StateChanged += (_, _) => UpdateInfo();
            panel.LocationChanged += (_, _) => UpdateInfo();
        }
        Console.CanClose = false;
        _ready = true;
        ConsoleLog.WriteLine("Drag a panel by its title bar, resize it at the edges, double click the bar to minimize.");
        UpdateInfo();
    }

    private void UpdateInfo()
    {
        if (!_ready) return;
        Info.Text = string.Join("   ", Host.Panels.Select(p => $"{p.Title}: " + (p.IsOpen ? (p.IsMaximized ? "maximized" : p.IsMinimized ? "minimized" : $"{p.X:0},{p.Y:0}") : "closed")))
                    + (_layout.Length > 0 ? "   (layout saved)" : string.Empty);
    }

    private void OnShowInspector(object sender, RoutedEventArgs e) => Host.Show(Inspector);

    private void OnShowHierarchy(object sender, RoutedEventArgs e) => Host.Show(Hierarchy);

    private void OnShowConsole(object sender, RoutedEventArgs e) => Host.Show(Console);

    private void OnCascade(object sender, RoutedEventArgs e)
    {
        Host.Cascade();
        UpdateInfo();
    }

    private void OnTile(object sender, RoutedEventArgs e)
    {
        Host.Tile();
        UpdateInfo();
    }

    private void OnSaveLayout(object sender, RoutedEventArgs e)
    {
        _layout = Host.SaveLayout();
        ConsoleLog.WriteLine("Layout saved: " + _layout, TerminalLineKind.Success);
        UpdateInfo();
    }

    private void OnRestoreLayout(object sender, RoutedEventArgs e)
    {
        if (_layout.Length == 0)
        {
            ConsoleLog.WriteLine("Save a layout first.", TerminalLineKind.Warning);
            return;
        }
        Host.RestoreLayout(_layout);
        UpdateInfo();
    }

    private void OnOptionsChanged(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        Host.SnapToEdges = SnapSwitch.IsChecked == true;
        Host.KeepPanelsInside = InsideSwitch.IsChecked == true;
    }
}
