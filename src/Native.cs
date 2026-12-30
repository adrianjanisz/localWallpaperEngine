using System.Runtime.InteropServices;
using System.Text;

namespace LocalWallpaper;

[StructLayout(LayoutKind.Sequential)]
internal struct RECT
{
    public int Left, Top, Right, Bottom;
    public readonly Rectangle ToRectangle() => Rectangle.FromLTRB(Left, Top, Right, Bottom);
}

internal static class Native
{
    public delegate bool EnumWindowsProc(nint hwnd, nint lParam);
    public delegate void WinEventProc(nint hook, uint ev, nint hwnd, int obj, int child, uint thread, uint time);

    public const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
    public const int WS_CHILD = 0x40000000, WS_CAPTION = 0x00C00000;
    public const int WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x08000000;
    public const int WM_ERASEBKGND = 0x14, WM_SETTINGCHANGE = 0x1A, WM_DISPLAYCHANGE = 0x7E, WM_POWERBROADCAST = 0x218, WM_WTSSESSION_CHANGE = 0x2B1;

    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern nint FindWindow(string? cls, string? title);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern nint FindWindowEx(nint parent, nint after, string cls, string? title);
    [DllImport("user32")] public static extern nint SendMessageTimeout(nint h, uint msg, nint w, nint l, uint flags, uint ms, out nint result);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern int RegisterWindowMessage(string name);
    [DllImport("user32")] public static extern bool EnumWindows(EnumWindowsProc cb, nint l);
    [DllImport("user32")] public static extern bool IsWindow(nint h);
    [DllImport("user32")] public static extern bool IsWindowVisible(nint h);
    [DllImport("user32")] public static extern bool IsIconic(nint h);
    [DllImport("user32")] public static extern bool IsZoomed(nint h);
    [DllImport("user32")] public static extern nint GetForegroundWindow();
    [DllImport("user32")] public static extern int GetWindowLong(nint h, int index);
    [DllImport("user32")] public static extern bool GetWindowRect(nint h, out RECT r);
    [DllImport("user32")] public static extern bool GetLayeredWindowAttributes(nint h, out uint key, out byte alpha, out uint flags);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern int GetClassName(nint h, StringBuilder s, int max);
    [DllImport("user32")] public static extern uint GetWindowThreadProcessId(nint h, out uint pid);
    [DllImport("user32")] public static extern int MapWindowPoints(nint from, nint to, ref RECT r, uint points);
    [DllImport("user32")] public static extern bool ShowWindow(nint h, int cmd);
    [DllImport("user32")] public static extern bool RedrawWindow(nint h, nint rect, nint rgn, uint flags);
    [DllImport("user32")] public static extern nint SetWinEventHook(uint min, uint max, nint mod, WinEventProc cb, uint pid, uint tid, uint flags);
    [DllImport("user32")] public static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32")] public static extern nint RegisterPowerSettingNotification(nint h, ref Guid setting, uint flags);
    [DllImport("user32")] public static extern bool UnregisterPowerSettingNotification(nint handle);
    [DllImport("wtsapi32")] public static extern bool WTSRegisterSessionNotification(nint h, uint flags);
    [DllImport("wtsapi32")] public static extern bool WTSUnRegisterSessionNotification(nint h);
    [DllImport("dwmapi")] public static extern int DwmGetWindowAttribute(nint h, int attr, out int value, int size);
    [DllImport("dwmapi")] public static extern int DwmGetWindowAttribute(nint h, int attr, out RECT value, int size);
    [DllImport("shell32")] public static extern int SHQueryUserNotificationState(out int state);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] public static extern nint CreateWaitableTimerEx(nint attrs, string? name, uint flags, uint access);
    [DllImport("kernel32")] public static extern bool SetWaitableTimer(nint timer, ref long due, int period, nint cb, nint arg, bool resume);
    [DllImport("kernel32")] public static extern uint WaitForSingleObject(nint h, uint ms);

    [DllImport("user32")] public static extern bool PostMessage(nint h, int msg, nint w, nint l);
    [DllImport("user32")] public static extern bool AllowSetForegroundWindow(int process);

    public static string ClassName(nint h)
    {
        var s = new StringBuilder(128);
        GetClassName(h, s, s.Capacity);
        return s.ToString();
    }
}
