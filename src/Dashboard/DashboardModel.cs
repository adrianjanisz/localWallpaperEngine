using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using System.Windows.Threading;

namespace LocalWallpaper.Dashboard;

/// <summary>One monitor in the overview.</summary>
internal sealed class MonitorTile : Notifier
{
    public required string Device { get; init; }
    public required string Name { get; init; }
    public double Left { get; init; }
    public double Top { get; init; }
    public double Width { get; init; }
    public double Height { get; init; }

    public string? Path { get; set { field = value; Changed(); Changed(nameof(FileName)); Changed(nameof(Spoken)); Changed(nameof(Missing)); } }
    public ImageSource? Picture { get; set { field = value; Changed(); } }
    public bool Picked { get; set { field = value; Changed(); } }
    public string FileName => Path != null ? System.IO.Path.GetFileName(Path) : "No wallpaper";
    public string Missing => Path == null ? FileName : File.Exists(Path) ? "" : "File not found";
    public string Spoken => $"{Name} monitor, {FileName}";
}

internal abstract class Notifier : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>What the dashboard shows and does. Every change is saved right away, and the running wallpaper is told to read it.</summary>
internal sealed class DashboardModel : Notifier, IDisposable
{
    private readonly string? settingsFile;
    private readonly Settings settings;
    private readonly DispatcherTimer watch = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly SemaphoreSlim oneAtATime = new(1);
    private WallpaperState state;

    public DashboardModel(string? settingsFile)
    {
        this.settingsFile = settingsFile;
        settings = Settings.Load(settingsFile);
        ReadMonitors();
        state = Link.State;
        watch.Tick += async (_, _) => SetState(await Task.Run(() => Link.State));
        watch.Start();
    }

    public void Dispose() => watch.Stop();

    // The overview

    public ObservableCollection<MonitorTile> Monitors { get; } = [];
    public double OverviewWidth { get; private set { field = value; Changed(); } }
    public double OverviewHeight { get; private set { field = value; Changed(); } }
    public string[] Targets { get; private set { field = value; Changed(); } } = [];
    public bool SeveralMonitors => Monitors.Count > 1;

    /// <summary>Which monitor the buttons are about: 0 for all of them, otherwise its place in the list.</summary>
    public int Target
    {
        get;
        set
        {
            if (value < 0) return; // the list clears its selection for a moment while it is refilled
            field = value;
            Problem = "";
            Changed();
            Refresh();
        }
    }

    public void ReadMonitors()
    {
        var screens = System.Windows.Forms.Screen.AllScreens.OrderBy(s => s.Bounds.X).ToArray();
        var whole = screens.Select(s => s.Bounds).Aggregate(System.Drawing.Rectangle.Union);
        const double widest = 704, tallest = 190, gap = 4;
        double scale = Math.Min(widest / whole.Width, tallest / whole.Height);
        Monitors.Clear();
        for (int i = 0; i < screens.Length; i++)
        {
            var b = screens[i].Bounds;
            Monitors.Add(new MonitorTile
            {
                Device = screens[i].DeviceName, Name = MonitorName(i, screens),
                Left = (b.X - whole.X) * scale + gap / 2, Top = (b.Y - whole.Y) * scale + gap / 2, Width = b.Width * scale - gap, Height = b.Height * scale - gap,
            });
        }
        (OverviewWidth, OverviewHeight) = (whole.Width * scale, whole.Height * scale);
        Targets = ["All monitors", .. Monitors.Select(m => m.Name)];
        Changed(nameof(SeveralMonitors));
        Target = 0;
    }

    private static string MonitorName(int index, System.Windows.Forms.Screen[] sorted)
    {
        bool sideBySide = sorted.Zip(sorted.Skip(1)).All(p => p.First.Bounds.Right <= p.Second.Bounds.Left);
        return (sorted.Length, index) switch
        {
            (2, 0) or (3, 0) when sideBySide => "Left", (2, 1) or (3, 2) when sideBySide => "Right", (3, 1) when sideBySide => "Middle",
            _ => $"Monitor {index + 1}",
        };
    }

    /// <summary>Brings the tiles in line with the settings.</summary>
    private async void Refresh()
    {
        for (int i = 0; i < Monitors.Count; i++)
        {
            var tile = Monitors[i];
            tile.Picked = SeveralMonitors && (Target == 0 || Target == i + 1);
            string? path = settings.For(tile.Device);
            if (path == tile.Path && tile.Picture != null) continue;
            tile.Path = path;
            tile.Picture = null;
        }
        Changed(nameof(CanUseWindows)); Changed(nameof(HasPhoto)); Changed(nameof(HasLights));
        foreach (var same in Monitors.Where(m => m.Picture == null && m.Path != null).GroupBy(m => m.Path!).ToArray())
        {
            var picture = await Task.Run(() => Thumbnail.Load(same.Key));
            foreach (var tile in same) if (tile.Path == same.Key) tile.Picture = picture;
        }
    }

    // Choosing a wallpaper

    public bool Ready { get; private set { field = value; Changed(); } } = true;
    public string Problem { get; private set { field = value; Changed(); } } = "";
    private IEnumerable<MonitorTile> Targeted => Target == 0 ? Monitors : [Monitors[Target - 1]];
    public bool CanUseWindows => Settings.WindowsWallpaper is { } windows && Targeted.Any(m => settings.For(m.Device) != windows);

    /// <summary>Puts a file on the picked monitors, or Windows' own wallpaper when there is no file. Goes back if it can't be opened.</summary>
    public async void Show(string? file)
    {
        var (oldImage, oldMonitors) = (settings.Image, new Dictionary<string, string>(settings.Monitors));
        if (Target == 0) { settings.Image = file; settings.Monitors.Clear(); }
        else if (file == null && settings.Image == null) settings.Monitors.Remove(Monitors[Target - 1].Device);
        else settings.Monitors[Monitors[Target - 1].Device] = file ?? Settings.WindowsWallpaper!;

        (Ready, Problem) = (false, "");
        Refresh();
        if (!await Save())
        {
            (settings.Image, settings.Monitors) = (oldImage, oldMonitors);
            Refresh();
            await Save();
            if (Problem == "") Problem = $"{System.IO.Path.GetFileName(file ?? Settings.WindowsWallpaper)} couldn't be opened, so nothing was changed.";
        }
        Ready = true;
    }

    // Everything else

    public string[] MotionChoices { get; } = Enum.GetNames<Motion>();
    public string[] RainChoices { get; } = Enum.GetNames<Rain>();
    public int Motion { get => (int)settings.Motion; set { settings.Motion = (Motion)value; Change(); } }
    public int Rain { get => (int)settings.Rain; set { settings.Rain = (Rain)value; Change(); } }
    public bool BrightLights { get => settings.BrightLights; set { settings.BrightLights = value; Change(); } }
    public bool Depth { get => settings.Depth; set { settings.Depth = value; Change(); } }
    public bool Smooth { get => settings.Fps >= 60; set { settings.Fps = value ? 60 : 30; Change(); } }
    public bool StartWithWindows { get => Startup.Enabled; set { Startup.Enabled = value; Changed(); } }

    /// <summary>The effects do nothing for videos, and the lights only work where a scene file says where they are.</summary>
    public bool HasPhoto => Monitors.Any(m => m.Path != null && !FileKinds.IsVideo(m.Path));
    public bool HasLights => Monitors.Any(m => m.Path != null && !FileKinds.IsVideo(m.Path) && Scene.ForImage(m.Path)?.Lights != null);

    private async void Change([CallerMemberName] string? name = null)
    {
        Changed(name);
        await Save();
    }

    private async Task<bool> Save()
    {
        await oneAtATime.WaitAsync();
        try
        {
            settings.Save();
            return await Task.Run(Link.ApplySettings);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Problem = $"The settings couldn't be saved. {e.Message}";
            return false;
        }
        finally { oneAtATime.Release(); }
    }

    // Running or not

    public string Status => state switch
    {
        WallpaperState.Running => "Running",
        WallpaperState.Paused => "Paused",
        WallpaperState.FullScreen => "Resting during a full-screen app",
        WallpaperState.Covered => "Resting while windows cover it",
        WallpaperState.Nothing => "No wallpaper to show",
        WallpaperState.Starting => "Starting",
        _ => "Turned off",
    };

    public string PauseText => state switch { WallpaperState.Off => "Turn on", WallpaperState.Paused => "Resume", _ => "Pause" };

    public async void PauseOrResume()
    {
        if (state == WallpaperState.Off)
        {
            Process.Start(Environment.ProcessPath!, Program.QuietStart(settingsFile));
            SetState(WallpaperState.Starting);
            return;
        }
        await Task.Run(() => Link.Pause(state != WallpaperState.Paused));
        SetState(await Task.Run(() => Link.State));
    }

    private void SetState(WallpaperState now)
    {
        if (now == state) return;
        state = now;
        Changed(nameof(Status)); Changed(nameof(PauseText));
    }
}
