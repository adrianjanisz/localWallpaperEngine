using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;

namespace LocalWallpaper.Dashboard;

/// <summary>Light or dark, and the highlight colour, as chosen in Windows' own settings.</summary>
internal static class Theme
{
    public static void Apply(ResourceDictionary to)
    {
        bool dark = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0;
        void Set(string name, string light, string night) => to[name] = Brush((Color)ColorConverter.ConvertFromString(dark ? night : light));
        Set("Window", "#FAFAFA", "#1F1F1F");
        Set("Text", "#1A1A1A", "#F3F3F3");
        Set("Quiet", "#616161", "#ABABAB");
        Set("Control", "#FFFFFF", "#2E2E2E");
        Set("Track", "#ECECEC", "#2B2B2B");
        Set("Picked", "#FFFFFF", "#464646");
        Set("Line", "#D6D6D6", "#4A4A4A");
        Set("Knob", "#6E6E6E", "#9A9A9A");
        Set("Warning", "#B3261E", "#F2A49E");

        // Any highlight colour is allowed in Windows, so nudge it until it stands out from the window, then pick readable text for it.
        Color accent = SystemParameters.WindowGlassColor, paper = ((SolidColorBrush)to["Window"]).Color;
        accent.A = 255;
        for (int i = 0; i < 20 && Contrast(accent, paper) < 3.5; i++) accent = Mix(accent, dark ? Colors.White : Colors.Black, 0.08f);
        to["Accent"] = Brush(accent);
        to["OnAccent"] = Brush(Contrast(accent, Colors.White) >= 4 ? Colors.White : Color.FromRgb(0x12, 0x12, 0x12));
    }

    private static SolidColorBrush Brush(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    private static Color Mix(Color a, Color b, float share) => Color.FromRgb((byte)(a.R + (b.R - a.R) * share), (byte)(a.G + (b.G - a.G) * share), (byte)(a.B + (b.B - a.B) * share));

    private static double Contrast(Color a, Color b)
    {
        static double Light(Color c) => 0.2126 * c.ScR + 0.7152 * c.ScG + 0.0722 * c.ScB;
        double x = Light(a) + 0.05, y = Light(b) + 0.05;
        return Math.Max(x, y) / Math.Min(x, y);
    }
}
