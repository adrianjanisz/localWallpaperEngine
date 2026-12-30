using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace LocalWallpaper;

internal enum Motion { Calm, Normal, Strong }
internal enum Rain { Off, Light, Heavy }

/// <summary>Everything the tray menu changes. Kept in settings.json next to the app.</summary>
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

    private string file = "";
    /// <summary>A picture given on the command line. Used for this run only, never saved.</summary>
    [JsonIgnore] public string? ImageForNow { get; set; }

    public static Settings Load(string? path = null)
    {
        string file = path ?? Path.Combine(AppContext.BaseDirectory, "settings.json");
        var s = File.Exists(file) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(file), Json) ?? new Settings() : new Settings();
        s.file = file;
        s.Fps = Math.Clamp(s.Fps, 1, 144);
        return s;
    }

    public void Save()
    {
        // Written beside the old file first, so a crash halfway can't leave a broken one.
        File.WriteAllText(file + ".new", JsonSerializer.Serialize(this, Json));
        File.Move(file + ".new", file, overwrite: true);
    }

    [JsonIgnore] public string? Shared => ImageForNow ?? Image ?? WindowsWallpaper;
    public string? For(string monitor) => Monitors.GetValueOrDefault(monitor) ?? Shared;

    public static string? WindowsWallpaper =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "Wallpaper", null) is string { Length: > 0 } path ? path : null;
}

/// <summary>The "Start with Windows" switch: one entry in the current user's startup list, off until asked for.</summary>
internal static class Startup
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "LocalWallpaper";
    private static string Command => $"\"{Environment.ProcessPath}\"";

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
