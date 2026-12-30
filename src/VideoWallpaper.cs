using System.Diagnostics;
using System.Runtime.InteropServices;

namespace LocalWallpaper;

/// <summary>
/// A looping, silent video, played by the Media Foundation that ships with Windows. The graphics card's video chip does the decoding.
/// The numbers are each method's position in its COM interface, as in D3D.cs.
/// </summary>
internal sealed unsafe class VideoWallpaper : Wallpaper
{
    private static readonly string[] Extensions = [".mp4", ".m4v", ".mov", ".wmv", ".avi", ".mkv", ".webm"];
    public static bool IsVideo(string path) => Extensions.Contains(Path.GetExtension(path).ToLowerInvariant());
    public static string FileFilter => string.Join(";", Extensions.Select(e => "*" + e));

    [DllImport("mfplat")] private static extern int MFStartup(uint version, uint flags);
    [DllImport("mfplat")] private static extern int MFCreateAttributes(nint* attributes, uint size);
    [DllImport("mfplat")] private static extern int MFCreateDXGIDeviceManager(uint* token, nint* manager);
    [DllImport("ole32")] private static extern int CoCreateInstance(Guid* cls, nint outer, uint context, Guid* iid, nint* obj);

    [ComImport, Guid("fee7c112-e776-42b5-9bbf-0048524e2bd5"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEngineNotify { [PreserveSig] int EventNotify(uint what, nuint detail, uint code); }

    /// <summary>Called on one of Windows' own threads, so it only takes notes.</summary>
    [ClassInterface(ClassInterfaceType.None)]
    private sealed class Notify : IEngineNotify
    {
        public volatile bool Ready, Failed;
        public int EventNotify(uint what, nuint detail, uint code)
        {
            if (what == 5 /* error */) Failed = true;
            if (what is 11 or 14 /* first frame loaded, can play */) Ready = true;
            return 0;
        }
    }

    private readonly Renderer renderer;
    private readonly float[] constants = new float[Renderer.ConstantFloats];
    private readonly Notify notify = new();
    private readonly int width, height;
    private readonly double length;
    private nint engine, manager, texture, image;
    private bool playing = true;

    public VideoWallpaper(Renderer renderer, string path, IReadOnlyCollection<Size> monitors)
    {
        this.renderer = renderer;
        nint factory = 0, attributes = 0, callback = 0, source = 0;
        try
        {
            D3D.Check(MFStartup(0x20070, 0));
            uint token;
            nint created;
            D3D.Check(MFCreateDXGIDeviceManager(&token, &created));
            manager = created;
            D3D.Check(((delegate* unmanaged<nint, nint, uint, int>)D3D.Method(manager, 7))(manager, renderer.Device, token));

            D3D.Check(MFCreateAttributes(&created, 3));
            attributes = created;
            callback = Marshal.GetComInterfaceForObject<Notify, IEngineNotify>(notify);
            SetObject(new("c60381b8-83a4-41f8-a3d0-de05076849a9"), callback);
            SetObject(new("065702da-1094-486d-8617-ee7cc4ee4648"), manager);
            Guid outputFormat = new("5066893c-8cf9-42bc-8b8a-472212e52726");
            D3D.Check(((delegate* unmanaged<nint, Guid*, uint, int>)D3D.Method(attributes, 21))(attributes, &outputFormat, D3D.FormatBgra8));
            void SetObject(Guid key, nint value) => D3D.Check(((delegate* unmanaged<nint, Guid*, nint, int>)D3D.Method(attributes, 27))(attributes, &key, value));

            Guid cls = new("b44392da-499b-446b-a4cb-005fead0e6d5"), iid = new("4d645ace-26aa-4688-9be1-df3516990b93"); // IMFMediaEngineClassFactory
            D3D.Check(CoCreateInstance(&cls, 0, 1, &iid, &created));
            factory = created;
            const uint muted = 0x4;
            D3D.Check(((delegate* unmanaged<nint, uint, nint, nint*, int>)D3D.Method(factory, 3))(factory, muted, attributes, &created));
            engine = created;

            Set(31 /* loop */, 1); // only a safety net, see Advance
            Set(29 /* play when ready */, 1);
            source = Marshal.StringToBSTR(new Uri(Path.GetFullPath(path)).AbsoluteUri);
            D3D.Check(((delegate* unmanaged<nint, nint, int>)D3D.Method(engine, 6))(engine, source));

            var wait = Stopwatch.StartNew();
            while (!notify.Ready && !notify.Failed && wait.ElapsedMilliseconds < 8000) Thread.Sleep(5);
            uint w = 0, h = 0;
            if (!notify.Ready || ((delegate* unmanaged<nint, uint*, uint*, int>)D3D.Method(engine, 40))(engine, &w, &h) < 0 || w == 0 || h == 0)
                throw new UnreadableFileException(path); // damaged, sound only, or a format this PC has no decoder for

            length = ((delegate* unmanaged<nint, double>)D3D.Method(engine, 19))(engine);
            float fullWidth = w, fullHeight = h;
            float scale = Math.Min(1, monitors.Max(m => Math.Max(m.Width / fullWidth, m.Height / fullHeight)));
            (width, height) = (Math.Max(2, (int)(w * scale)), Math.Max(2, (int)(h * scale)));
            texture = D3D.CreateTexture(renderer.Device, new D3D.TextureDesc
            {
                Width = (uint)width, Height = (uint)height, Mips = 1, ArraySize = 1, Format = D3D.FormatBgra8, Samples = 1, Bind = D3D.BindRead | D3D.BindDraw,
            });
            image = D3D.CreateReadView(renderer.Device, texture);
        }
        catch (Exception e)
        {
            Dispose();
            // Some editions of Windows come without a video player, so any failure here only means this file can't be shown.
            throw e as UnreadableFileException ?? new UnreadableFileException(path, e);
        }
        finally
        {
            if (source != 0) Marshal.FreeBSTR(source);
            if (callback != 0) Marshal.Release(callback);
            D3D.Release(ref factory); D3D.Release(ref attributes);
        }
    }

    private int Set(int method, int on) => ((delegate* unmanaged<nint, int, int>)D3D.Method(engine, method))(engine, on);

    /// <summary>Picks up the next frame when the video has one, so a 24 fps video is only drawn 24 times a second.</summary>
    public override bool Advance(double seconds)
    {
        // Windows freezes for a second when it loops a video by itself. Jumping back just before the end takes only a frame or two.
        double now = ((delegate* unmanaged<nint, double>)D3D.Method(engine, 16))(engine);
        if (length > 0.5 && now > length - 0.05)
            ((delegate* unmanaged<nint, double, int>)D3D.Method(engine, 17))(engine, 0);

        long time;
        if (((delegate* unmanaged<nint, long*, int>)D3D.Method(engine, 44))(engine, &time) != 0) return false;
        var whole = new RECT { Right = width, Bottom = height };
        uint border = 0xFF000000;
        return ((delegate* unmanaged<nint, nint, void*, RECT*, uint*, int>)D3D.Method(engine, 43))(engine, texture, null, &whole, &border) >= 0;
    }

    public override bool Playing
    {
        set
        {
            if (value == playing) return;
            playing = value;
            ((delegate* unmanaged<nint, int>)D3D.Method(engine, value ? 32 : 33))(engine);
        }
    }

    public override View CreateView(int width, int height) => new VideoView(this, width, height);

    public override void Dispose()
    {
        if (engine != 0) ((delegate* unmanaged<nint, int>)D3D.Method(engine, 42))(engine); // shut down, or its threads live on
        D3D.Release(ref engine); D3D.Release(ref image); D3D.Release(ref texture); D3D.Release(ref manager);
    }

    private sealed class VideoView(VideoWallpaper owner, int width, int height) : View
    {
        public override void Draw(nint target, PointF mouse)
        {
            FillCrop(owner.constants, owner.width, owner.height, width, height);
            owner.renderer.Draw(owner.renderer.VideoShader, target, width, height, owner.constants, [owner.image, 0, 0, 0, 0, 0, 0]);
        }
    }
}
