namespace LocalWallpaper;

internal enum WallpaperState { Off, Starting, Running, Paused, FullScreen, Covered, Nothing }

/// <summary>
/// How the dashboard and the running wallpaper talk. They are separate processes, so the settings travel through settings.json
/// and these window messages only say "read it again" or ask how things are going.
/// </summary>
internal static class Link
{
    public const string WatcherTitle = "LocalWallpaper.Watcher";
    public static readonly int SettingsChanged = Register("SettingsChanged"), Status = Register("Status"), SetPaused = Register("SetPaused"),
        ShowDashboard = Register("ShowDashboard"), Quit = Register("Quit");

    private const int Applying = 0x100, Unreadable = 0x200, Busy = -1;
    private static int Register(string name) => Native.RegisterWindowMessage("LocalWallpaper." + name);

    /// <summary>The wallpaper's reply: its state, whether it is still working on new settings, and whether a file in them couldn't be opened.</summary>
    public static nint Answer(WallpaperState state, bool applying, bool unreadable) => (int)state | (applying ? Applying : 0) | (unreadable ? Unreadable : 0);

    public static WallpaperState State => Ask(Status) is var answer and not Busy ? (WallpaperState)(answer & 0xFF) : WallpaperState.Starting;

    /// <summary>Returns false when a file in the new settings couldn't be opened. Waits until the wallpaper has tried.</summary>
    public static bool ApplySettings()
    {
        for (int answer = Ask(SettingsChanged), tries = 0; tries < 500; answer = Ask(Status), tries++)
        {
            if (answer != Busy && (answer & Applying) == 0) return (answer & Unreadable) == 0;
            Thread.Sleep(40);
        }
        return true;
    }

    public static void Pause(bool on) => Ask(SetPaused, on ? 1 : 0);

    /// <summary>Tells every LocalWallpaper window. The others ignore it.</summary>
    public static void Broadcast(int message)
    {
        const int everyone = 0xFFFF, anyone = -1;
        Native.AllowSetForegroundWindow(anyone); // or Windows wouldn't let the dashboard come to the front
        Native.PostMessage(everyone, message, 0, 0);
    }

    private static int Ask(int message, nint value = 0)
    {
        nint wallpaper = Native.FindWindow(null, WatcherTitle);
        if (wallpaper == 0) return (int)WallpaperState.Off;
        return Native.SendMessageTimeout(wallpaper, (uint)message, value, 0, 0, 2000, out nint answer) != 0 ? (int)answer : Busy;
    }
}
