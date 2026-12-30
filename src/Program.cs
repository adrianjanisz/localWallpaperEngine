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
            // A chosen file that has since disappeared is no reason not to start: the Windows wallpaper steps in and the menu can fix it.
            if (!File.Exists(image) && (folder != "" || !File.Exists(Settings.WindowsWallpaper)))
                throw new FileNotFoundException($"No picture to animate. Looked for: {settings.Shared ?? "your Windows wallpaper, but none is set"}");

            if (folder != "") return Snapshot(settings, image, folder, Option("--size") ?? "1920x1080", Option("--times") ?? "0", Option("--mouse") ?? "0,0");

            using var single = new Mutex(true, "LocalWallpaper.Running", out bool first);
            if (!first) return 0;
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            var app = new WallpaperApp(settings, Option("--log"));
            if (Option("--do") is { } steps) Rehearse(app, steps);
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

    /// <summary>Runs a list of timed steps, such as "2 click Rain/Heavy; 5 pick C:\a.jpg; 9 quit", so a live run can be tested without touching the mouse.</summary>
    private static void Rehearse(WallpaperApp app, string steps)
    {
        foreach (string step in steps.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            string[] part = step.Split(' ', 3);
            var timer = new System.Windows.Forms.Timer { Interval = Math.Max(1, (int)(float.Parse(part[0]) * 1000)), Enabled = true };
            timer.Tick += (_, _) =>
            {
                timer.Dispose();
                if (part[1] == "quit") app.ExitThread();
                else if (part[1] == "click") app.Click(part[2]);
                else if (part[1] == "pick") app.Pick(null, part[2]);
                else if (part[1].StartsWith("pick@")) app.Pick(part[1][5..], part[2]);
            };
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
        bool video = VideoWallpaper.IsVideo(image);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        double now = 0;
        foreach (string t in times.Split(','))
        {
            if (video) while (!wallpaper.Advance(0) || clock.Elapsed.TotalSeconds < double.Parse(t)) Thread.Sleep(5); // a video keeps its own time
            else wallpaper.Advance(double.Parse(t) - now);
            now = double.Parse(t);
            using var frame = renderer.Snapshot(view, wh[0], wh[1], new PointF(xy[0], xy[1]));
            frame.Save(Path.Combine(folder, $"frame-{t}.png"), ImageFormat.Png);
        }
        if (video) return 0;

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
