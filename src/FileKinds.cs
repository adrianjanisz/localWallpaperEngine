namespace LocalWallpaper;

/// <summary>Which files can be a wallpaper.</summary>
internal static class FileKinds
{
    private static readonly string[] pictures = [".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff"];
    private static readonly string[] videos = [".mp4", ".m4v", ".mov", ".wmv", ".avi", ".mkv", ".webm"];

    /// <summary>For the file dialog, as "*.jpg;*.png".</summary>
    public static string Pictures => string.Join(";", pictures.Select(e => "*" + e));
    public static string Videos => string.Join(";", videos.Select(e => "*" + e));

    public static bool IsVideo(string path) => videos.Contains(Path.GetExtension(path).ToLowerInvariant());
    public static bool Known(string path) => IsVideo(path) || pictures.Contains(Path.GetExtension(path).ToLowerInvariant());
}
