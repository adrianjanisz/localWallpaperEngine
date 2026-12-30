using System.Drawing.Imaging;

namespace LocalWallpaper;

/// <summary>Owns the graphics card connection and everything the wallpapers share. All drawing happens on the main thread.</summary>
internal sealed unsafe class Renderer : IDisposable
{
    public const int ConstantFloats = 72;

    private readonly nint[] samplers = new nint[2];
    private nint device, context, vertexShader, constantBuffer;
    private nint still, effects, photo, video, noise;

    public nint Device => device;
    public nint Context => context;
    public nint StillShader => still;
    public nint EffectsShader => effects;
    public nint PhotoShader => photo;
    public nint VideoShader => video;
    /// <summary>Soft random clouds, used by everything that drifts.</summary>
    public nint Noise => noise;

    public Renderer()
    {
        (device, context) = D3D.CreateDevice();
        const string name = "photo.hlsl";
        string source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "shaders", name));
        vertexShader = D3D.CreateVertexShader(device, D3D.Compile(source, name, "vs", "vs_5_0"));
        nint Pixel(string entry) => D3D.CreatePixelShader(device, D3D.Compile(source, name, entry, "ps_5_0"));
        (still, effects, photo, video) = (Pixel("still"), Pixel("effects"), Pixel("ps"), Pixel("video"));
        constantBuffer = D3D.CreateConstantBuffer(device, ConstantFloats * sizeof(float));
        noise = D3D.CreateImage(device, context, LocalWallpaper.Noise.Create(), LocalWallpaper.Noise.Size, LocalWallpaper.Noise.Size, D3D.FormatBgra8, 4, mips: true);
        samplers[0] = D3D.CreateSampler(device, 2 /* mirror */);
        samplers[1] = D3D.CreateSampler(device, 1 /* wrap */);
    }

    /// <summary>Opens a picture or a video. The monitor sizes tell it how much detail is worth keeping.</summary>
    public Wallpaper Load(string path, Settings settings, IReadOnlyCollection<Size> monitors)
    {
        if (!File.Exists(path)) throw new UnreadableFileException(path);
        return FileKinds.IsVideo(path) ? new VideoWallpaper(this, path, monitors) : new PhotoWallpaper(this, PhotoLayers.Load(path, monitors), settings);
    }

    public void Draw(nint shader, nint target, int width, int height, float[] constants, ReadOnlySpan<nint> images)
    {
        fixed (float* p = constants) D3D.UpdateSubresource(context, constantBuffer, p, 0);
        D3D.SetTarget(context, target, width, height);
        D3D.BindPipeline(context, vertexShader, shader, constantBuffer, images, samplers);
        D3D.DrawFullScreen(context);
    }

    /// <summary>Draws one frame to an image instead of the screen, for checking how a scene looks.</summary>
    public Bitmap Snapshot(Wallpaper.View scene, int width, int height, PointF mouse)
    {
        var desc = new D3D.TextureDesc { Width = (uint)width, Height = (uint)height, Mips = 1, ArraySize = 1, Format = D3D.FormatBgra8, Samples = 1, Bind = D3D.BindDraw };
        nint texture = D3D.CreateTexture(device, desc);
        nint view = D3D.CreateTargetView(device, texture);
        nint staging = D3D.CreateTexture(device, desc with { Bind = 0, Usage = 3, Cpu = 0x20000 });
        scene.Draw(view, mouse);
        D3D.CopyResource(context, staging, texture);
        var mapped = D3D.MapForReading(context, staging);
        var bitmap = new Bitmap(width, height, PixelFormat.Format32bppRgb);
        var bits = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
        for (int y = 0; y < height; y++)
            Buffer.MemoryCopy(mapped.Data + y * mapped.RowPitch, (byte*)bits.Scan0 + y * bits.Stride, bits.Stride, width * 4);
        bitmap.UnlockBits(bits);
        D3D.Unmap(context, staging);
        D3D.Release(ref staging); D3D.Release(ref view); D3D.Release(ref texture);
        return bitmap;
    }

    public void Dispose()
    {
        if (context != 0) D3D.ClearAndFlush(context);
        for (int i = 0; i < samplers.Length; i++) D3D.Release(ref samplers[i]);
        D3D.Release(ref noise); D3D.Release(ref video); D3D.Release(ref photo); D3D.Release(ref effects); D3D.Release(ref still);
        D3D.Release(ref constantBuffer); D3D.Release(ref vertexShader);
        D3D.Release(ref context); D3D.Release(ref device);
    }

    /// <summary>What became of a frame. A skipped one was refused because the graphics card was still busy with the last.</summary>
    internal enum Result { Shown, Skipped, DriverRestarted }

    /// <summary>One monitor's worth of output.</summary>
    internal sealed class Surface : IDisposable
    {
        private readonly Renderer owner;
        private nint chain, view;

        public Surface(Renderer owner, nint hwnd, int width, int height)
        {
            this.owner = owner;
            chain = D3D.CreateSwapChain(owner.device, hwnd, width, height);
            nint buffer = D3D.BackBuffer(chain);
            view = D3D.CreateTargetView(owner.device, buffer);
            D3D.Release(ref buffer);
        }

        public Result Render(Wallpaper.View scene, PointF mouse)
        {
            scene.Draw(view, mouse);
            return D3D.Present(chain) switch { D3D.DeviceRemoved or D3D.DeviceReset => Result.DriverRestarted, < 0 => Result.Skipped, _ => Result.Shown };
        }

        public void Dispose()
        {
            D3D.ClearAndFlush(owner.context);
            D3D.Release(ref view);
            D3D.Release(ref chain);
            D3D.ClearAndFlush(owner.context);
        }
    }
}

/// <summary>A picture or video that can be shown on any number of monitors.</summary>
internal abstract class Wallpaper : IDisposable
{
    /// <summary>Moves time forward. Returns false when there is nothing new to draw.</summary>
    public abstract bool Advance(double seconds);
    /// <summary>False while no monitor shows it, so it can stop working entirely.</summary>
    public virtual bool Playing { set { } }
    public abstract View CreateView(int width, int height);
    public abstract void Dispose();

    /// <summary>What one monitor needs to show it.</summary>
    internal abstract class View : IDisposable
    {
        /// <param name="mouse">Where the mouse is, from -1 to 1 across the monitor.</param>
        public abstract void Draw(nint target, PointF mouse);
        public virtual void Dispose() { }
    }

    /// <summary>Centres the content and crops whatever doesn't fit, the same as Windows' "Fill".</summary>
    protected static void FillCrop(float[] constants, float contentWidth, float contentHeight, int width, int height)
    {
        float scale = Math.Max(width / contentWidth, height / contentHeight);
        float sx = width / (contentWidth * scale), sy = height / (contentHeight * scale);
        (constants[0], constants[1], constants[2], constants[3]) = (sx, sy, (1 - sx) / 2, (1 - sy) / 2);
        (constants[4], constants[5], constants[6], constants[7]) = (contentWidth, contentHeight, width, height);
    }
}
