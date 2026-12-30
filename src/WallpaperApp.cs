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
        public required Wallpaper.View View;
        public PointF Mouse;
        public bool Active;
        public double Visible;
        public int Frames;
    }

    private readonly Settings settings;
    private readonly StreamWriter? log;
    private readonly List<Monitor> monitors = [];
    private readonly SystemWatcher watcher;
    private readonly NotifyIcon tray;
    private readonly FramePacer pacer;
    private readonly System.Windows.Forms.Timer checkTimer = new() { Interval = 400 };
    private readonly System.Windows.Forms.Timer rebuildTimer = new() { Interval = 700 };
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private Renderer? renderer;
    private Wallpaper? wallpaper;
    private nint layer;
    private double lastFrame, lastLog, slowestCheck, longestGap;
    private bool pausedByUser, fullScreenApp;

    public WallpaperApp(Settings settings, string? logPath)
    {
        this.settings = settings;
        if (logPath != null) log = new StreamWriter(logPath) { AutoFlush = true };

        var pause = new ToolStripMenuItem("Pause") { CheckOnClick = true };
        pause.CheckedChanged += (_, _) => { pausedByUser = pause.Checked; Check(); };
        var menu = new ContextMenuStrip();
        menu.Items.Add(pause);
        menu.Items.Add("Quit", null, (_, _) => ExitThread());
        tray = new NotifyIcon { Icon = SystemIcons.Application, Text = "Local Wallpaper", ContextMenuStrip = menu, Visible = true };

        watcher = new SystemWatcher();
        watcher.StateChanged += Check;
        watcher.Notified += Log;
        watcher.DesktopChanged += () => { rebuildTimer.Stop(); rebuildTimer.Start(); }; // several arrive at once
        rebuildTimer.Tick += (_, _) => { rebuildTimer.Stop(); Rebuild(); };
        checkTimer.Tick += (_, _) => Check();

        pacer = new FramePacer(settings.Fps, Frame);
        Rebuild();
        checkTimer.Start();
    }

    private void Rebuild()
    {
        TearDown();
        layer = WallpaperWindow.FindLayer();
        if (layer == 0) { Log("desktop layer not found, trying again"); rebuildTimer.Start(); return; }

        renderer ??= new Renderer();
        wallpaper ??= renderer.Load(settings.Shared!, settings, [.. Screen.AllScreens.Select(s => s.Bounds.Size)]);
        wallpaper.Advance(0);
        foreach (var screen in Screen.AllScreens)
        {
            var window = new WallpaperWindow(layer, screen.Bounds);
            var surface = new Renderer.Surface(renderer, window.Handle, screen.Bounds.Width, screen.Bounds.Height);
            var view = wallpaper.CreateView(screen.Bounds.Width, screen.Bounds.Height);
            surface.Render(view, default);
            window.Show();
            monitors.Add(new Monitor { Screen = screen, Window = window, Surface = surface, View = view });
        }
        Log($"built {monitors.Count} monitors");
        Check();
        // The decoded photo was only needed for the upload, so let it go right away.
        GC.Collect(2, GCCollectionMode.Aggressive, true, true);
    }

    private void TearDown()
    {
        pacer.Running = false;
        foreach (var m in monitors) { m.View.Dispose(); m.Surface.Dispose(); m.Window.Dispose(); }
        monitors.Clear();
    }

    /// <summary>Decides which monitors are worth drawing right now.</summary>
    private void Check()
    {
        if (monitors.Count == 0) return;
        if (!Native.IsWindow(layer)) { if (!rebuildTimer.Enabled) { Log("desktop layer is gone"); rebuildTimer.Start(); } return; }

        double started = clock.Elapsed.TotalMilliseconds;
        var covers = Visibility.FindCovers();
        fullScreenApp = Visibility.FullScreenApp(covers);
        bool stopAll = pausedByUser || fullScreenApp || watcher.Locked || watcher.DisplayOff;
        foreach (var m in monitors)
        {
            m.Visible = Visibility.VisibleShare(m.Screen.WorkingArea, covers.Select(c => c.Bounds));
            m.Active = !stopAll && m.Visible >= settings.PauseBelowVisible;
        }
        pacer.Running = monitors.Any(m => m.Active);

        double now = clock.Elapsed.TotalSeconds;
        slowestCheck = Math.Max(slowestCheck, now * 1000 - started);
        if (log != null && now - lastLog >= 2)
        {
            Log(string.Join("  ", monitors.Select(m => $"[{m.Screen.Bounds.Width}x{m.Screen.Bounds.Height}@{m.Screen.Bounds.X} visible={m.Visible:P0} fps={m.Frames / (now - lastLog):F1}]"))
                + (fullScreenApp ? " fullscreen" : "") + (watcher.Locked ? " locked" : "") + (watcher.DisplayOff ? " display-off" : "") + (pausedByUser ? " paused" : "") + $"  slowest check {slowestCheck:F1} ms, longest frame gap {longestGap * 1000:F0} ms");
            foreach (var m in monitors) m.Frames = 0;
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
        wallpaper!.Advance(step);

        var cursor = Cursor.Position;
        float follow = 1 - (float)Math.Exp(-step / 0.35); // the depth effect glides after the mouse
        foreach (var m in monitors)
        {
            if (!m.Active) continue;
            var b = m.Screen.Bounds;
            float x = Math.Clamp((cursor.X - b.X) * 2f / b.Width - 1, -1, 1), y = Math.Clamp((cursor.Y - b.Y) * 2f / b.Height - 1, -1, 1);
            m.Mouse = new PointF(m.Mouse.X + (x - m.Mouse.X) * follow, m.Mouse.Y + (y - m.Mouse.Y) * follow);
            if (m.Surface.Render(m.View, m.Mouse)) { m.Frames++; continue; }
            Log("graphics driver restarted");
            TearDown();
            wallpaper.Dispose();
            wallpaper = null;
            renderer?.Dispose();
            renderer = null;
            rebuildTimer.Start();
            return;
        }
    }

    private void Log(string text) => log?.WriteLine($"{DateTime.Now:HH:mm:ss.f} {text}");

    protected override void ExitThreadCore()
    {
        checkTimer.Stop();
        rebuildTimer.Stop();
        TearDown();
        pacer.Dispose();
        wallpaper?.Dispose();
        renderer?.Dispose();
        watcher.Dispose();
        tray.Visible = false;
        tray.Dispose();
        // Have Explorer paint the normal wallpaper back where our windows were.
        if (Native.IsWindow(layer)) Native.RedrawWindow(layer, 0, 0, 0x1 | 0x4 | 0x80);
        Log("closed");
        log?.Dispose();
        base.ExitThreadCore();
    }
}

/// <summary>Listens for locking, screens turning off, monitor changes and Explorer restarts.</summary>
internal sealed class SystemWatcher : NativeWindow, IDisposable
{
    private readonly int taskbarCreated = Native.RegisterWindowMessage("TaskbarCreated");
    private readonly Native.WinEventProc onWinEvent;
    private readonly nint foregroundHook, minimizeHook, powerNotification;

    public event Action? StateChanged, DesktopChanged;
    public event Action<string>? Notified;
    public bool Locked { get; private set; }
    public bool DisplayOff { get; private set; }

    public SystemWatcher()
    {
        CreateHandle(new CreateParams { Caption = "LocalWallpaper.Watcher" }); // never shown, but top level so it hears broadcasts
        Native.WTSRegisterSessionNotification(Handle, 0);
        var displayState = new Guid("6fe69556-704a-47a0-8f24-c28d936fda47");
        powerNotification = Native.RegisterPowerSettingNotification(Handle, ref displayState, 0);
        onWinEvent = (_, _, _, _, _, _, _) => StateChanged?.Invoke();
        foregroundHook = Native.SetWinEventHook(0x3, 0x3, 0, onWinEvent, 0, 0, 0);
        minimizeHook = Native.SetWinEventHook(0x16, 0x17, 0, onWinEvent, 0, 0, 0);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == taskbarCreated || m.Msg == Native.WM_DISPLAYCHANGE) DesktopChanged?.Invoke();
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
