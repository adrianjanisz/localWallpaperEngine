namespace LocalWallpaper;

/// <summary>The icon next to the clock. Everything else is in the dashboard.</summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon icon;
    private readonly ContextMenuStrip menu = new() { ShowImageMargin = false };

    public TrayIcon(Action showDashboard, Action quit)
    {
        menu.Items.Add("Show dashboard", null, (_, _) => showDashboard());
        menu.Items.Add("Quit", null, (_, _) => quit());
        icon = new NotifyIcon
        {
            Icon = Icon.ExtractIcon(Environment.ProcessPath!, 0, SystemInformation.SmallIconSize.Width) ?? SystemIcons.Application,
            Text = "Local Wallpaper", ContextMenuStrip = menu, Visible = true,
        };
        icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) showDashboard(); };
    }

    public void Warn(string text) => icon.ShowBalloonTip(6000, "Local Wallpaper", text, ToolTipIcon.Warning);

    public void Dispose()
    {
        icon.Visible = false;
        icon.Dispose();
        menu.Dispose();
    }
}
