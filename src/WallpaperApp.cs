using System.Diagnostics;
using System.Runtime.InteropServices;

namespace LocalWallpaper;

/// <summary>Ties it together: one animated window per monitor, each drawing only while it can be seen.</summary>
internal sealed class WallpaperApp : ApplicationContext
{
    private sealed class Monitor
    {
        public required Screen Screen;
        public required WallpaperWindow Window;
        public required Renderer.Surface Surface;
        public Wallpaper? Wallpaper;
        public Wallpaper.View? View;
        public PointF Mouse;
        public bool Active, Stale;
        public double Visible;
        public int Frames, Skipped;
    }

    private readonly Settings settings;
    private readonly StreamWriter? log;
    private readonly List<Monitor> monitors = [];
    private readonly Dictionary<string, Wallpaper> wallpapers = []; // open files, shared by every monitor that shows them
    private readonly HashSet<string> warned = [], unopened = []; // files that failed: ever, and in the last try
    private readonly SystemWatcher watcher;
    private readonly TrayIcon tray;
    private readonly SynchronizationContext main = SynchronizationContext.Current!;
    private readonly FramePacer pacer;
    private readonly System.Windows.Forms.Timer checkTimer = new() { Interval = 400 };
    private readonly System.Windows.Forms.Timer rebuildTimer = new() { Interval = FirstRetry };
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private const int FirstRetry = 700, SlowestRetry = 30_000;
    private Renderer? renderer;
    private nint layer;
    private double lastFrame, lastLog, slowestCheck, longestGap;
    private bool fullScreenApp, paused, applying, unreadable;

    public WallpaperApp(Settings settings, string? logPath)
    {
        this.settings = settings;
        if (logPath != null) log = new StreamWriter(logPath) { AutoFlush = true };

        tray = new TrayIcon(ShowDashboard, ExitThread);
        watcher = new SystemWatcher();
        watcher.StateChanged += Check;
        watcher.Notified += Log;
        watcher.Asked += Answer;
        watcher.DesktopChanged += () => RebuildSoon(FirstRetry); // several arrive at once
        watcher.WallpaperChanged += () => { if (monitors.Count > 0) Try(ShowWallpapers); };
        rebuildTimer.Tick += (_, _) => { rebuildTimer.Stop(); Rebuild(); };
        checkTimer.Tick += (_, _) => Check();

        pacer = new FramePacer(settings.Fps, Frame);
        Rebuild();
        checkTimer.Start();
    }

    private void RebuildSoon(int delay)
    {
        rebuildTimer.Stop();
        rebuildTimer.Interval = delay;
        rebuildTimer.Start();
    }

    /// <summary>Starts over with fresh windows. When Windows or the graphics driver isn't ready yet, keeps trying at longer and longer intervals.</summary>
    private void Rebuild()
    {
        TearDown();
        layer = WallpaperWindow.FindLayer();
        if (layer == 0) { Log("desktop layer not found"); Retry(); return; }
        Try(() =>
        {
            renderer ??= new Renderer();
            foreach (var screen in Screen.AllScreens)
            {
                var window = new WallpaperWindow(layer, screen.Bounds);
                monitors.Add(new Monitor { Screen = screen, Window = window, Surface = new Renderer.Surface(renderer, window.Handle, screen.Bounds.Width, screen.Bounds.Height) });
            }
            ShowWallpapers();
            rebuildTimer.Interval = FirstRetry;
            Log($"built {monitors.Count} monitors");
        });
    }

    public void ShowDashboard() => Process.Start(Environment.ProcessPath!, $"--dashboard --settings \"{settings.File}\"");

    /// <summary>Replies to the dashboard.</summary>
    private nint Answer(int message, nint value)
    {
        if (message == Link.SetPaused)
        {
            paused = value != 0;
            Check();
        }
        else if (message == Link.SettingsChanged && !applying)
        {
            // Opening a file can take a moment and shouldn't happen while the dashboard is waiting for this reply.
            applying = true;
            main.Post(_ => { try { ApplySettings(); } finally { applying = false; } }, null);
        }
        return Link.Answer(State, applying, unreadable);
    }

    private WallpaperState State =>
        monitors.Count == 0 ? WallpaperState.Starting : paused ? WallpaperState.Paused : fullScreenApp ? WallpaperState.FullScreen
        : monitors.All(m => m.View == null) ? WallpaperState.Nothing : monitors.Any(m => m.Active) ? WallpaperState.Running : WallpaperState.Covered;

    private void ApplySettings()
    {
        var before = monitors.Select(m => settings.For(m.Screen.DeviceName)).ToHashSet();
        try { settings.Reload(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { Log($"settings not read: {e.Message}"); return; }
        Log($"settings: {settings}");
        warned.Clear();
        pacer.Fps = settings.Fps;
        if (monitors.Count > 0) Try(ShowWallpapers);
        unreadable = unopened.Except(before).Any(); // a file that was already missing is no reason to refuse this change
    }

    private void Retry() => RebuildSoon(Math.Min(rebuildTimer.Interval * 2, SlowestRetry));

    /// <summary>Runs something that needs the graphics card, and starts over if the card lets us down.</summary>
    private void Try(Action action)
    {
        try { action(); }
        catch (Exception e)
        {
            Log($"failed, will retry: {e.GetType().Name} {e.Message}");
            DropRenderer();
            Retry();
        }
    }

    /// <summary>Gives every monitor the wallpaper the settings ask for, and closes the ones no longer used.</summary>
    private void ShowWallpapers()
    {
        unopened.Clear();
        foreach (var m in monitors)
        {
            var wallpaper = OpenOrWarn(settings.For(m.Screen.DeviceName)) ?? m.Wallpaper ?? OpenOrWarn(settings.Shared) ?? OpenOrWarn(Settings.WindowsWallpaper);
            if (wallpaper == m.Wallpaper) continue;
            m.View?.Dispose();
            m.Wallpaper = wallpaper;
            m.View = wallpaper?.CreateView(m.Screen.Bounds.Width, m.Screen.Bounds.Height);
            if (wallpaper == null) continue;
            wallpaper.Advance(0);
            m.Stale = m.Surface.Render(m.View!, m.Mouse) != Renderer.Result.Shown;
            m.Window.Show(); // not before there is something in it, so a monitor without a wallpaper keeps the normal one
        }
        foreach (var (key, unused) in wallpapers.Where(w => monitors.All(m => m.Wallpaper != w.Value)).ToArray())
        {
            wallpapers.Remove(key);
            unused.Dispose();
        }
        Check();
        // The decoded photos were only needed for the upload, so let them go right away.
        GC.Collect(2, GCCollectionMode.Aggressive, true, true);
    }

    private Wallpaper Open(string path)
    {
        // The date is part of the name because Windows reuses one file for its own wallpaper slideshow.
        string key = $"{path}|{File.GetLastWriteTimeUtc(path).Ticks}";
        if (!wallpapers.TryGetValue(key, out var w))
            wallpapers[key] = w = renderer!.Load(path, settings, [.. Screen.AllScreens.Select(s => s.Bounds.Size)]);
        return w;
    }

    private Wallpaper? OpenOrWarn(string? path)
    {
        if (path == null) return null;
        try { return Open(path); }
        catch (UnreadableFileException e)
        {
            Log(e.Message);
            unopened.Add(path);
            if (!applying && warned.Add(path)) tray.Warn(e.Message); // the dashboard shows it itself
            return null;
        }
    }

    private void TearDown()
    {
        pacer.Running = false;
        foreach (var m in monitors) { m.View?.Dispose(); m.Surface.Dispose(); m.Window.Dispose(); }
        monitors.Clear();
    }

    private void DropRenderer()
    {
        TearDown();
        foreach (var w in wallpapers.Values) w.Dispose();
        wallpapers.Clear();
        renderer?.Dispose();
        renderer = null;
    }

    /// <summary>Decides which monitors are worth drawing right now.</summary>
    private void Check()
    {
        if (monitors.Count == 0) return;
        if (!Native.IsWindow(layer)) { if (!rebuildTimer.Enabled) { Log("desktop layer is gone"); RebuildSoon(FirstRetry); } return; }

        double started = clock.Elapsed.TotalMilliseconds;
        var covers = Visibility.FindCovers();
        fullScreenApp = Visibility.FullScreenApp(covers);
        bool stopAll = paused || fullScreenApp || watcher.Locked || watcher.DisplayOff;
        foreach (var m in monitors)
        {
            m.Visible = Visibility.VisibleShare(m.Screen.WorkingArea, covers.Select(c => c.Bounds));
            bool active = !stopAll && m.View != null && m.Visible >= settings.PauseBelowVisible;
            if (active && !m.Active) m.Stale = true;
            m.Active = active;
        }
        foreach (var w in wallpapers.Values) w.Playing = monitors.Any(m => m.Active && m.Wallpaper == w);
        pacer.Running = monitors.Any(m => m.Active);

        double now = clock.Elapsed.TotalSeconds;
        slowestCheck = Math.Max(slowestCheck, now * 1000 - started);
        if (log != null && now - lastLog >= 2)
        {
            Log(string.Join("  ", monitors.Select(m => $"[{m.Screen.Bounds.Width}x{m.Screen.Bounds.Height}@{m.Screen.Bounds.X} visible={m.Visible:P0} fps={m.Frames / (now - lastLog):F1}{(m.Skipped > 0 ? $" skipped={m.Skipped}" : "")}]"))
                + (fullScreenApp ? " fullscreen" : "") + (watcher.Locked ? " locked" : "") + (watcher.DisplayOff ? " display-off" : "") + (paused ? " paused" : "") + $"  slowest check {slowestCheck:F1} ms, longest frame gap {longestGap * 1000:F0} ms");
            foreach (var m in monitors) m.Frames = m.Skipped = 0;
            lastLog = now;
            slowestCheck = longestGap = 0;
        }
    }

    private void Frame()
    {
        // Time only moves while something is drawn, so a paused scene picks up where it stopped.
        double now = clock.Elapsed.TotalSeconds, step = Math.Min(now - lastFrame, 0.1);
        longestGap = Math.Max(longestGap, now - lastFrame);
        lastFrame = now;

        var cursor = Cursor.Position;
        float follow = 1 - (float)Math.Exp(-step / 0.35); // the depth effect glides after the mouse
        foreach (var group in monitors.Where(m => m.Active).GroupBy(m => m.Wallpaper!))
        {
            bool fresh = group.Key.Advance(step);
            foreach (var m in group)
            {
                if (!fresh && !m.Stale) continue;
                var b = m.Screen.Bounds;
                float x = Math.Clamp((cursor.X - b.X) * 2f / b.Width - 1, -1, 1), y = Math.Clamp((cursor.Y - b.Y) * 2f / b.Height - 1, -1, 1);
                m.Mouse = new PointF(m.Mouse.X + (x - m.Mouse.X) * follow, m.Mouse.Y + (y - m.Mouse.Y) * follow);
                var result = m.Surface.Render(m.View!, m.Mouse);
                if (result == Renderer.Result.DriverRestarted)
                {
                    Log("graphics driver restarted");
                    DropRenderer();
                    RebuildSoon(FirstRetry);
                    return;
                }
                m.Stale = result == Renderer.Result.Skipped; // then try again next time, even if a video has nothing new by then
                if (m.Stale) m.Skipped++; else m.Frames++;
            }
        }
    }

    private void Log(string text) => log?.WriteLine($"{DateTime.Now:HH:mm:ss.f} {text}");

    protected override void ExitThreadCore()
    {
        Link.Broadcast(Link.Quit); // takes the dashboard along
        checkTimer.Stop();
        rebuildTimer.Stop();
        DropRenderer();
        pacer.Dispose();
        watcher.Dispose();
        tray.Dispose();
        // Have Explorer paint the normal wallpaper back where our windows were.
        if (Native.IsWindow(layer)) Native.RedrawWindow(layer, 0, 0, 0x1 | 0x4 | 0x80);
        Log("closed");
        log?.Dispose();
        base.ExitThreadCore();
    }
}

/// <summary>Listens for locking, screens turning off, monitor or wallpaper changes, Explorer restarts and the dashboard.</summary>
internal sealed class SystemWatcher : NativeWindow, IDisposable
{
    private readonly int taskbarCreated = Native.RegisterWindowMessage("TaskbarCreated");
    private readonly Native.WinEventProc onWinEvent;
    private readonly nint foregroundHook, minimizeHook, powerNotification;

    public event Action? StateChanged, DesktopChanged, WallpaperChanged;
    public event Action<string>? Notified;
    public event Func<int, nint, nint>? Asked;
    public bool Locked { get; private set; }
    public bool DisplayOff { get; private set; }

    public SystemWatcher()
    {
        CreateHandle(new CreateParams { Caption = Link.WatcherTitle }); // never shown, but top level so it hears broadcasts
        Native.WTSRegisterSessionNotification(Handle, 0);
        var displayState = new Guid("6fe69556-704a-47a0-8f24-c28d936fda47");
        powerNotification = Native.RegisterPowerSettingNotification(Handle, ref displayState, 0);
        onWinEvent = (_, _, _, _, _, _, _) => StateChanged?.Invoke();
        foregroundHook = Native.SetWinEventHook(0x3, 0x3, 0, onWinEvent, 0, 0, 0);
        minimizeHook = Native.SetWinEventHook(0x16, 0x17, 0, onWinEvent, 0, 0, 0);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Link.Status || m.Msg == Link.SettingsChanged || m.Msg == Link.SetPaused) { m.Result = Asked?.Invoke(m.Msg, m.WParam) ?? 0; return; }
        if (m.Msg == taskbarCreated || m.Msg == Native.WM_DISPLAYCHANGE) DesktopChanged?.Invoke();
        else if (m.Msg == Native.WM_SETTINGCHANGE && m.WParam == 0x14 /* desktop wallpaper */) WallpaperChanged?.Invoke();
        else if (m.Msg == Native.WM_WTSSESSION_CHANGE && m.WParam is 7 or 8) 
        {
            Locked = m.WParam == 7;
            Notified?.Invoke(Locked ? "locked" : "unlocked");
            StateChanged?.Invoke();
        }
        else if (m.Msg == Native.WM_POWERBROADCAST && m.WParam == 0x8013)
        {
            DisplayOff = Marshal.ReadInt32(m.LParam, 20) == 0; // after the setting's GUID and its length
            Notified?.Invoke(DisplayOff ? "screens off" : "screens on");
            StateChanged?.Invoke();
        }
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        Native.UnhookWinEvent(foregroundHook);
        Native.UnhookWinEvent(minimizeHook);
        Native.UnregisterPowerSettingNotification(powerNotification);
        Native.WTSUnRegisterSessionNotification(Handle);
        DestroyHandle();
    }
}
