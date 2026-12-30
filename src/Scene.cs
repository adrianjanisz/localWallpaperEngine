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

    /// <summary>Loads scenes/&lt;photo name&gt;.json, or null when the photo doesn't have one and has to be worked out.</summary>
    public static Scene? ForImage(string imagePath)
    {
        string file = Path.Combine(AppContext.BaseDirectory, "scenes", Path.GetFileNameWithoutExtension(imagePath) + ".json");
        return File.Exists(file) ? JsonSerializer.Deserialize<Scene>(File.ReadAllText(file), Settings.Json) : null;
    }
}
