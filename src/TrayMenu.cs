using System.Drawing.Drawing2D;

namespace LocalWallpaper;

/// <summary>The icon next to the clock and its menu. It only edits the settings; the app applies them.</summary>
internal sealed class TrayMenu : IDisposable
{
    private readonly Settings settings;
    private readonly NotifyIcon icon;
    private readonly ContextMenuStrip menu = new();

    public bool Paused { get; private set; }
    public event Action? PauseChanged, LookChanged, SpeedChanged, QuitRequested;
    /// <summary>Asks the app to show a file on one monitor, or on all of them when the monitor is null. A null file means "back to the default".</summary>
    public event Action<string?, string?>? WallpaperPicked;

    public TrayMenu(Settings settings)
    {
        this.settings = settings;
        // Built each time it opens, so the ticks and the list of monitors are always current.
        menu.Opening += (_, e) => { Fill(); e.Cancel = false; };
        icon = new NotifyIcon { Icon = DrawIcon(), Text = "Local Wallpaper", ContextMenuStrip = menu, Visible = true };
    }

    public void Warn(string title, string text) => icon.ShowBalloonTip(6000, title, text, ToolTipIcon.Warning);

    public void Fill()
    {
        while (menu.Items.Count > 0) menu.Items[0].Dispose();

        Add(menu.Items, "Pause", () => { Paused = !Paused; PauseChanged?.Invoke(); }, Paused);
        menu.Items.Add(new ToolStripSeparator());

        var wallpaper = Submenu("Wallpaper");
        Add(wallpaper, "Choose a picture or video...", () => Pick(null));
        Add(wallpaper, "Use my Windows wallpaper", () => WallpaperPicked?.Invoke(null, null), settings.ImageForNow == null && settings.Image == null);
        var screens = Screen.AllScreens.OrderBy(s => s.Bounds.X).ToArray();
        if (screens.Length > 1)
        {
            wallpaper.Add(new ToolStripSeparator());
            for (int i = 0; i < screens.Length; i++)
            {
                var screen = screens[i];
                bool own = settings.Monitors.ContainsKey(screen.DeviceName);
                var item = new ToolStripMenuItem($"{MonitorName(i, screens)} ({screen.Bounds.Width} x {screen.Bounds.Height})");
                wallpaper.Add(item);
                Add(item.DropDownItems, "Choose a picture or video...", () => Pick(screen.DeviceName), own);
                Add(item.DropDownItems, "Same as the others", () => WallpaperPicked?.Invoke(screen.DeviceName, null), !own);
            }
        }

        Choices("Motion", settings.Motion, m => settings.Motion = m);
        Choices("Rain", settings.Rain, r => settings.Rain = r);
        Add(menu.Items, "Bright lights", () => Change(() => settings.BrightLights = !settings.BrightLights), settings.BrightLights);
        Add(menu.Items, "Depth follows the mouse", () => Change(() => settings.Depth = !settings.Depth), settings.Depth);
        Add(menu.Items, "Smoother motion (60 fps)", () => { settings.Fps = settings.Fps == 60 ? 30 : 60; SpeedChanged?.Invoke(); }, settings.Fps == 60);

        menu.Items.Add(new ToolStripSeparator());
        Add(menu.Items, "Start with Windows", () => Startup.Enabled = !Startup.Enabled, Startup.Enabled);
        Add(menu.Items, "Quit", () => QuitRequested?.Invoke());
    }

    /// <summary>Clicks an item by its path, such as "Rain/Heavy", for testing without a mouse.</summary>
    public bool Click(string path)
    {
        Fill();
        ToolStripItemCollection items = menu.Items;
        ToolStripItem? found = null;
        foreach (string name in path.Split('/'))
        {
            found = items.Cast<ToolStripItem>().FirstOrDefault(i => i.Text!.StartsWith(name));
            if (found is not ToolStripMenuItem next) return false;
            items = next.DropDownItems;
        }
        found!.PerformClick();
        return true;
    }

    private void Change(Action change) { change(); LookChanged?.Invoke(); }

    private ToolStripItemCollection Submenu(string text)
    {
        var item = new ToolStripMenuItem(text);
        menu.Items.Add(item);
        return item.DropDownItems;
    }

    private static void Add(ToolStripItemCollection items, string text, Action click, bool ticked = false) =>
        items.Add(new ToolStripMenuItem(text, null, (_, _) => click()) { Checked = ticked });

    private void Choices<T>(string text, T current, Action<T> set) where T : struct, Enum
    {
        var items = Submenu(text);
        foreach (T value in Enum.GetValues<T>()) Add(items, value.ToString(), () => Change(() => set(value)), value.Equals(current));
    }

    private static string MonitorName(int index, Screen[] sorted)
    {
        bool sideBySide = sorted.Zip(sorted.Skip(1)).All(p => p.First.Bounds.Right <= p.Second.Bounds.Left);
        return (sorted.Length, index) switch
        {
            (2, 0) or (3, 0) when sideBySide => "Left monitor", (2, 1) or (3, 2) when sideBySide => "Right monitor", (3, 1) when sideBySide => "Middle monitor",
            _ => $"Monitor {index + 1}",
        };
    }

    private void Pick(string? monitor)
    {
        const string pictures = "*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff";
        using var dialog = new OpenFileDialog
        {
            Title = "Choose a picture or video",
            Filter = $"Pictures and videos|{pictures};{VideoWallpaper.FileFilter}|Pictures|{pictures}|Videos|{VideoWallpaper.FileFilter}",
        };
        if (dialog.ShowDialog() == DialogResult.OK) WallpaperPicked?.Invoke(monitor, dialog.FileName);
    }

    /// <summary>A small landscape: hills and a sun.</summary>
    private static Icon DrawIcon()
    {
        using var bitmap = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            using var frame = new GraphicsPath();
            frame.AddArc(1, 3, 8, 8, 180, 90); frame.AddArc(23, 3, 8, 8, 270, 90); frame.AddArc(23, 21, 8, 8, 0, 90); frame.AddArc(1, 21, 8, 8, 90, 90);
            frame.CloseFigure();
            using var sky = new LinearGradientBrush(new Rectangle(0, 2, 32, 28), Color.FromArgb(70, 130, 200), Color.FromArgb(170, 210, 240), 90);
            using var far = new SolidBrush(Color.FromArgb(60, 100, 120));
            using var near = new SolidBrush(Color.FromArgb(30, 55, 70));
            g.FillPath(sky, frame);
            g.SetClip(frame);
            g.FillEllipse(Brushes.White, 19, 7, 7, 7);
            g.FillPolygon(far, [new Point(8, 30), new Point(22, 14), new Point(38, 30)]);
            g.FillPolygon(near, [new Point(-6, 30), new Point(10, 16), new Point(24, 30)]);
        }
        return Icon.FromHandle(bitmap.GetHicon());
    }

    public void Dispose()
    {
        icon.Visible = false;
        nint handle = icon.Icon!.Handle;
        icon.Dispose();
        Native.DestroyIcon(handle); // an icon made from a drawing isn't freed by itself
        menu.Dispose();
    }
}
