using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;
using DragDropEffects = System.Windows.DragDropEffects;
using DragEventArgs = System.Windows.DragEventArgs;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;

namespace LocalWallpaper.Dashboard;

/// <summary>The dashboard. It only draws and passes clicks on; what they do is in DashboardModel.</summary>
internal sealed partial class DashboardWindow : Window
{
    private readonly DashboardModel model;

    private DashboardWindow(DashboardModel model)
    {
        this.model = model;
        DataContext = model;
        InitializeComponent();
        SourceInitialized += (_, _) => HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)!.AddHook(OnMessage);
        Loaded += (_, _) => Activate();
    }

    /// <summary>
    /// Shows the dashboard until it is closed. It runs as its own process, so once it is closed the wallpaper is alone again
    /// and none of this stays in memory.
    /// </summary>
    public static int Run(string? settingsFile)
    {
        using var single = new Mutex(true, "LocalWallpaper.Dashboard", out bool first);
        if (!first) { Link.Broadcast(Link.ShowDashboard); return 0; }

        var app = new System.Windows.Application();
        Theme.Apply(app.Resources);
        app.Resources["Shown"] = new System.Windows.Controls.BooleanToVisibilityConverter();
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/LocalWallpaper;component/src/Dashboard/Styles.xaml", UriKind.Relative) });
        SystemEvents.UserPreferenceChanged += (_, _) => app.Dispatcher.BeginInvoke(() => Theme.Apply(app.Resources));

        using var model = new DashboardModel(settingsFile);
        SystemEvents.DisplaySettingsChanged += (_, _) => app.Dispatcher.BeginInvoke(model.ReadMonitors);
        return app.Run(new DashboardWindow(model));
    }

    private nint OnMessage(nint window, int message, nint w, nint l, ref bool handled)
    {
        if (message == Link.Quit) Close();
        else if (message == Link.ShowDashboard)
        {
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
        }
        return 0;
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnPause(object sender, RoutedEventArgs e) => model.PauseOrResume();
    private void OnUseWindows(object sender, RoutedEventArgs e) => model.Show(null);
    private void OnMonitor(object sender, RoutedEventArgs e) => model.Target = model.SeveralMonitors ? model.Monitors.IndexOf(Tile(sender)) + 1 : 0;
    private static MonitorTile Tile(object sender) => (MonitorTile)((FrameworkElement)sender).DataContext;

    private void OnChoose(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Choose a picture or video",
            Filter = $"Pictures and videos|{FileKinds.Pictures};{FileKinds.Videos}|Pictures|{FileKinds.Pictures}|Videos|{FileKinds.Videos}",
        };
        if (dialog.ShowDialog(this) == true) model.Show(dialog.FileName);
    }

    private static string? Dragged(DragEventArgs e) =>
        e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] { Length: 1 } files && FileKinds.Known(files[0]) ? files[0] : null;

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = Dragged(e) != null ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    /// <summary>A file dropped on a monitor goes on that monitor.</summary>
    private void OnDrop(object sender, DragEventArgs e)
    {
        if (Dragged(e) is not { } file) return;
        OnMonitor(sender, e);
        model.Show(file);
    }
}
