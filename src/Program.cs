using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace LocalWallpaper;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        string? Option(string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }

        try
        {
            var settings = Settings.Load();
            settings.Image = Option("--image") ?? settings.Image;
            if (!File.Exists(settings.Image)) throw new FileNotFoundException($"No picture to animate. Looked for: {settings.Image}");

            if (Option("--snapshot") is { } folder) return Snapshot(settings, folder, Option("--size") ?? "1920x1080", Option("--times") ?? "0");

            using var single = new Mutex(true, "LocalWallpaper.Running", out bool first);
            if (!first) return 0;
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            var app = new WallpaperApp(settings, Option("--log"));
            if (Option("--seconds") is { } seconds)
            {
                var stop = new System.Windows.Forms.Timer { Interval = int.Parse(seconds) * 1000, Enabled = true };
                stop.Tick += (_, _) => { stop.Stop(); app.ExitThread(); };
            }
            Application.Run(app);
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e);
            if (args.Length == 0) MessageBox.Show(e.Message, "Local Wallpaper", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }

    /// <summary>Saves frames and the separated layers as PNGs, without touching the desktop.</summary>
    private static int Snapshot(Settings settings, string folder, string size, string times)
    {
        Directory.CreateDirectory(folder);
        var scene = Scene.ForImage(settings.Image!);
        var photo = PhotoLayers.Load(settings.Image!, scene);
        int[] wh = size.Split('x').Select(int.Parse).ToArray();
        using var renderer = new Renderer(photo, scene);
        foreach (string t in times.Split(','))
            using (var frame = renderer.Snapshot(wh[0], wh[1], float.Parse(t))) frame.Save(Path.Combine(folder, $"frame-{t}.png"), ImageFormat.Png);

        Save("plate.png", photo.PlateWidth, photo.PlateHeight, i => (photo.Plate[i * 4 + 2], photo.Plate[i * 4 + 1], photo.Plate[i * 4]));
        Save("masks.png", photo.Width, photo.Height, i => (photo.Masks[i * 2], photo.Masks[i * 2 + 1], (byte)0));
        return 0;

        void Save(string name, int w, int h, Func<int, (byte R, byte G, byte B)> pixel)
        {
            byte[] data = new byte[w * h * 4];
            for (int i = 0; i < w * h; i++) (data[i * 4 + 2], data[i * 4 + 1], data[i * 4]) = pixel(i);
            using var b = new Bitmap(w, h, PixelFormat.Format32bppRgb);
            var bits = b.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, b.PixelFormat);
            Marshal.Copy(data, 0, bits.Scan0, data.Length);
            b.UnlockBits(bits);
            b.Save(Path.Combine(folder, name), ImageFormat.Png);
        }
    }
}
