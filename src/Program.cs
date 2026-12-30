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
            var settings = Settings.Load(Option("--settings"));
            settings.ImageForNow = Option("--image");
            string image = settings.Shared ?? "", folder = Option("--snapshot") ?? "";
            if (!File.Exists(image))
                throw new FileNotFoundException($"No picture to animate. Looked for: {settings.Shared ?? "your Windows wallpaper, but none is set"}");

            if (folder != "") return Snapshot(settings, image, folder, Option("--size") ?? "1920x1080", Option("--times") ?? "0", Option("--mouse") ?? "0,0");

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
    private static int Snapshot(Settings settings, string image, string folder, string size, string times, string mouse)
    {
        Directory.CreateDirectory(folder);
        int[] wh = size.Split('x').Select(int.Parse).ToArray();
        float[] xy = mouse.Split(',').Select(float.Parse).ToArray();
        Size[] monitors = [new(wh[0], wh[1])];
        using var renderer = new Renderer();
        using var wallpaper = renderer.Load(image, settings, monitors);
        using var view = wallpaper.CreateView(wh[0], wh[1]);
        double now = 0;
        foreach (string t in times.Split(','))
        {
            wallpaper.Advance(double.Parse(t) - now);
            now = double.Parse(t);
            using var frame = renderer.Snapshot(view, wh[0], wh[1], new PointF(xy[0], xy[1]));
            frame.Save(Path.Combine(folder, $"frame-{t}.png"), ImageFormat.Png);
        }

        var photo = PhotoLayers.Load(image, monitors);
        Save("plate.png", photo.PlateWidth, photo.PlateHeight, i => (photo.Plate[i * 4 + 2], photo.Plate[i * 4 + 1], photo.Plate[i * 4]));
        Save("sky.png", photo.Width, photo.Height, i => (photo.SkyMask[i], photo.SkyMask[i], photo.SkyMask[i]));
        Save("depth.png", photo.DepthWidth, photo.DepthHeight, i => (photo.Depth[i * 2], photo.Depth[i * 2 + 1], (byte)0));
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
