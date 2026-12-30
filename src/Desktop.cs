namespace LocalWallpaper;

/// <summary>A window that sits between the desktop background and the desktop icons.</summary>
internal sealed class WallpaperWindow : NativeWindow, IDisposable
{
    public WallpaperWindow(nint layer, Rectangle screen)
    {
        var r = new RECT { Left = screen.Left, Top = screen.Top, Right = screen.Right, Bottom = screen.Bottom };
        Native.MapWindowPoints(0, layer, ref r, 2);
        CreateHandle(new CreateParams
        {
            Caption = "LocalWallpaper", Parent = layer, Style = Native.WS_CHILD, ExStyle = Native.WS_EX_NOACTIVATE,
            X = r.Left, Y = r.Top, Width = screen.Width, Height = screen.Height,
        });
    }

    public void Show() => Native.ShowWindow(Handle, 8 /* without activating */);

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_ERASEBKGND) { m.Result = 1; return; }
        base.WndProc(ref m);
    }

    public void Dispose() { if (Handle != 0) DestroyHandle(); }

    /// <summary>
    /// Asks Explorer to split the desktop into an icon layer and a background layer, then finds the background one.
    /// Undocumented, but it's how wallpaper apps have worked since Windows 8.
    /// </summary>
    public static nint FindLayer()
    {
        nint progman = Native.FindWindow("Progman", null);
        if (progman == 0) return 0;
        Native.SendMessageTimeout(progman, 0x052C, 0xD, 0x1, 0, 1000, out _);
        nint layer = 0;
        Native.EnumWindows((h, _) =>
        {
            if (Native.FindWindowEx(h, 0, "SHELLDLL_DefView", null) != 0) layer = Native.FindWindowEx(0, h, "WorkerW", null);
            return layer == 0;
        }, 0);
        return layer;
    }
}

/// <summary>Works out how much of each monitor's desktop can actually be seen.</summary>
internal static class Visibility
{
    public readonly record struct Cover(nint Window, Rectangle Bounds);

    /// <summary>Solid windows only. When unsure, a window doesn't count: drawing needlessly beats freezing in plain sight.</summary>
    public static List<Cover> FindCovers()
    {
        var covers = new List<Cover>();
        Native.EnumWindows((h, _) => { if (TryGetCover(h, out var r)) covers.Add(new Cover(h, r)); return true; }, 0);
        return covers;
    }

    private static bool TryGetCover(nint h, out Rectangle bounds)
    {
        bounds = default;
        if (!Native.IsWindowVisible(h) || Native.IsIconic(h)) return false;
        int ex = Native.GetWindowLong(h, Native.GWL_EXSTYLE);
        if ((ex & (Native.WS_EX_TRANSPARENT | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE)) != 0) return false; // overlays
        if ((ex & Native.WS_EX_LAYERED) != 0 &&
            !(Native.GetLayeredWindowAttributes(h, out _, out byte alpha, out uint flags) && flags == 2 && alpha == 255)) return false;
        const int cloaked = 14, frameBounds = 9;
        if (Native.DwmGetWindowAttribute(h, cloaked, out int hidden, 4) == 0 && hidden != 0) return false; // other virtual desktops
        if (Native.ClassName(h) is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return false;
        if (Native.DwmGetWindowAttribute(h, frameBounds, out RECT r, 16) != 0 && !Native.GetWindowRect(h, out r)) return false;
        bounds = r.ToRectangle();
        return bounds.Width > 0 && bounds.Height > 0;
    }

    /// <summary>Share of the area, 0 to 1, not hidden behind any of the windows.</summary>
    public static double VisibleShare(Rectangle area, IEnumerable<Rectangle> covers)
    {
        var open = new List<Rectangle> { area };
        foreach (var c in covers)
        {
            var next = new List<Rectangle>();
            foreach (var o in open)
            {
                var hit = Rectangle.Intersect(o, c);
                if (hit.Width <= 0 || hit.Height <= 0) { next.Add(o); continue; }
                if (hit.Top > o.Top) next.Add(Rectangle.FromLTRB(o.Left, o.Top, o.Right, hit.Top));
                if (hit.Bottom < o.Bottom) next.Add(Rectangle.FromLTRB(o.Left, hit.Bottom, o.Right, o.Bottom));
                if (hit.Left > o.Left) next.Add(Rectangle.FromLTRB(o.Left, hit.Top, hit.Left, hit.Bottom));
                if (hit.Right < o.Right) next.Add(Rectangle.FromLTRB(hit.Right, hit.Top, o.Right, hit.Bottom));
            }
            open = next;
            if (open.Count == 0) return 0;
        }
        return open.Sum(o => (double)o.Width * o.Height) / ((double)area.Width * area.Height);
    }

    /// <summary>
    /// True while a game or other full-screen program is up on any monitor. It counts even after clicking over to
    /// another monitor, because the game is still running and still needs the graphics card.
    /// </summary>
    public static bool FullScreenApp(List<Cover> covers)
    {
        const int exclusiveFullScreen = 3;
        if (Native.SHQueryUserNotificationState(out int state) == 0 && state == exclusiveFullScreen) return true;
        nint front = Native.GetForegroundWindow();
        foreach (var c in covers)
        {
            if (!c.Bounds.Contains(Screen.FromHandle(c.Window).Bounds)) continue;
            // Ordinary windows can fill a monitor too, when it has no taskbar. In front, only a maximized window with a title bar
            // is taken for one. In the background be stricter, or one left-open window would keep everything paused.
            bool titled = (Native.GetWindowLong(c.Window, Native.GWL_STYLE) & Native.WS_CAPTION) == Native.WS_CAPTION, maximized = Native.IsZoomed(c.Window);
            if (c.Window == front ? !(titled && maximized) : !titled && !maximized) return true;
        }
        return false;
    }
}
