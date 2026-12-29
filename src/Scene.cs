using System.Text.Json;

namespace LocalWallpaper;

/// <summary>What to animate in one photo. Point positions are in the photo's own pixels.</summary>
internal sealed class Scene
{
    public SkyHint? Sky { get; set; }
    public CloudSettings Clouds { get; set; } = new();
    public float CloudShadows { get; set; } = 0.15f;
    public DustSettings? Dust { get; set; }
    public LightSettings? Lights { get; set; }
    /// <summary>Rough outline of the main subject, which dust passes behind.</summary>
    public float[][] Subject { get; set; } = [];

    public sealed class SkyHint { public float Horizon { get; set; } = 0.4f; public float MinLuma { get; set; } = 105; public float MaxWarmth { get; set; } = 22; }
    public sealed class CloudSettings { public float Speed { get; set; } = 1; public float Amount { get; set; } = 1; }
    public sealed class DustSettings { public float Amount { get; set; } = 0.3f; public float[] Color { get; set; } = [0.8f, 0.74f, 0.64f]; }
    public sealed class LightSettings { public float[] Color { get; set; } = [1, 1, 1]; public float Glow { get; set; } = 0.5f; public float[][] Points { get; set; } = []; }

    /// <summary>Loads scenes/&lt;photo name&gt;.json. A photo without one still gets gentle moving shadows.</summary>
    public static Scene ForImage(string imagePath)
    {
        string file = Path.Combine(AppContext.BaseDirectory, "scenes", Path.GetFileNameWithoutExtension(imagePath) + ".json");
        return File.Exists(file) ? JsonSerializer.Deserialize<Scene>(File.ReadAllText(file), Settings.Json) ?? new Scene() : new Scene();
    }
}

/// <summary>Optional settings.json in the project folder, copied next to the app when it is built. Without it, the current Windows wallpaper is animated at 30 fps.</summary>
internal sealed class Settings
{
    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
    };

    public string? Image { get; set; }
    public int Fps { get; set; } = 30;
    /// <summary>A monitor pauses when less than this share of it is visible.</summary>
    public double PauseBelowVisible { get; set; } = 0.05;

    public static Settings Load()
    {
        string file = Path.Combine(AppContext.BaseDirectory, "settings.json");
        var s = File.Exists(file) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(file), Json) ?? new Settings() : new Settings();
        s.Fps = Math.Clamp(s.Fps, 1, 144);
        s.Image ??= Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "Wallpaper", null) as string;
        return s;
    }
}
