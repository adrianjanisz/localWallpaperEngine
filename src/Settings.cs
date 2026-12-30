using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace LocalWallpaper;

internal enum Motion { Calm, Normal, Strong }
internal enum Rain { Off, Light, Heavy }

/// <summary>Everything the dashboard changes. Kept in settings.json next to the app.</summary>
internal sealed class Settings
{
    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
        WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    /// <summary>Picture or video for every monitor. Empty means whatever Windows uses as its wallpaper.</summary>
    public string? Image { get; set; }
    /// <summary>Monitors that show something else, by Windows' name for them.</summary>
    public Dictionary<string, string> Monitors { get; set; } = [];
    public int Fps { get; set; } = 30;
    public Motion Motion { get; set; } = Motion.Normal;
    public Rain Rain { get; set; } = Rain.Off;
    public bool BrightLights { get; set; }
    /// <summary>Near and far parts of the photo shift slightly as the mouse moves.</summary>
    public bool Depth { get; set; } = true;
    /// <summary>A monitor pauses when less than this share of it is visible.</summary>
    public double PauseBelowVisible { get; set; } = 0.05;

    [JsonIgnore] public string File { get; private set; } = "";
    /// <summary>A picture given on the command line. Used for this run only, never saved.</summary>
    [JsonIgnore] public string? ImageForNow { get; set; }

    public static Settings Load(string? path = null)
    {
        string file = path ?? Path.Combine(AppContext.BaseDirectory, "settings.json");
        var s = System.IO.File.Exists(file) ? JsonSerializer.Deserialize<Settings>(System.IO.File.ReadAllText(file), Json) ?? new Settings() : new Settings();
        s.File = file;
        s.Fps = Math.Clamp(s.Fps, 1, 144);
        return s;
    }

    public void Save()
    {
        // Written beside the old file first, so a crash halfway can't leave a broken one.
        System.IO.File.WriteAllText(File + ".new", JsonSerializer.Serialize(this, Json));
        System.IO.File.Move(File + ".new", File, overwrite: true);
    }

    /// <summary>Takes over whatever the file says now, in place, because the open wallpapers look at this very object.</summary>
    public void Reload()
    {
        var s = Load(File);
        bool samePictures = s.Image == Image && s.Monitors.Count == Monitors.Count && !s.Monitors.Except(Monitors).Any();
        if (!samePictures) ImageForNow = null;
        (Image, Monitors, Fps, Motion, Rain, BrightLights, Depth, PauseBelowVisible) = (s.Image, s.Monitors, s.Fps, s.Motion, s.Rain, s.BrightLights, s.Depth, s.PauseBelowVisible);
    }

    public override string ToString() => $"{Fps} fps, motion {Motion}, rain {Rain}, bright lights {BrightLights}, depth {Depth}, {Shared}" + string.Concat(Monitors.Select(m => $", {m.Key}: {m.Value}"));

    [JsonIgnore] public string? Shared => ImageForNow ?? Image ?? WindowsWallpaper;
    public string? For(string monitor) => Monitors.GetValueOrDefault(monitor) ?? Shared;

    public static string? WindowsWallpaper =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "Wallpaper", null) is string { Length: > 0 } path ? path : null;
}

/// <summary>The "Start with Windows" switch: one entry in the current user's startup list, off until asked for.</summary>
internal static class Startup
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "LocalWallpaper";
    private static string Command => $"\"{Environment.ProcessPath}\" {Program.QuietStart(null)}";

    public static bool Enabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            return string.Equals(key?.GetValue(Name) as string, Command, StringComparison.OrdinalIgnoreCase);
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(Key);
            if (value) key.SetValue(Name, Command); else key.DeleteValue(Name, throwOnMissingValue: false);
        }
    }
}
