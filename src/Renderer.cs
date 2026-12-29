using System.Drawing.Imaging;

namespace LocalWallpaper;

/// <summary>Draws the animated photo into any number of windows. Everything here runs on the main thread.</summary>
internal sealed unsafe class Renderer : IDisposable
{
    private const int ConstantFloats = 52, MaxLights = 8;

    private readonly Scene scene;
    private readonly int photoWidth, photoHeight;
    private readonly float[] constants = new float[ConstantFloats];
    private readonly nint[] images = new nint[4];
    private readonly nint[] samplers = new nint[2];
    private nint device, context, vertexShader, pixelShader, constantBuffer;

    public Renderer(PhotoLayers photo, Scene scene)
    {
        this.scene = scene;
        (photoWidth, photoHeight) = (photo.Width, photo.Height);
        (device, context) = D3D.CreateDevice();

        const string name = "photo.hlsl";
        string source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "shaders", name));
        vertexShader = D3D.CreateVertexShader(device, D3D.Compile(source, name, "vs", "vs_5_0"));
        pixelShader = D3D.CreatePixelShader(device, D3D.Compile(source, name, "ps", "ps_5_0"));
        constantBuffer = D3D.CreateConstantBuffer(device, ConstantFloats * sizeof(float));
        images[0] = D3D.CreateImage(device, context, photo.Photo, photo.Width, photo.Height, D3D.FormatBgra8, 4, mips: false);
        images[1] = D3D.CreateImage(device, context, photo.Plate, photo.PlateWidth, photo.PlateHeight, D3D.FormatBgra8, 4, mips: true);
        images[2] = D3D.CreateImage(device, context, photo.Masks, photo.Width, photo.Height, D3D.FormatRg8, 2, mips: false);
        images[3] = D3D.CreateImage(device, context, Noise.Create(), Noise.Size, Noise.Size, D3D.FormatBgra8, 4, mips: true);
        samplers[0] = D3D.CreateSampler(device, 2 /* mirror */);
        samplers[1] = D3D.CreateSampler(device, 1 /* wrap */);
        FillSceneConstants();
    }

    private void FillSceneConstants()
    {
        var c = constants;
        c[4] = photoWidth; c[5] = photoHeight; c[7] = scene.Sky?.Horizon ?? 1;
        c[8] = scene.Clouds.Speed; c[9] = scene.Clouds.Amount; c[10] = scene.CloudShadows; c[11] = scene.Dust?.Amount ?? 0;
        (scene.Dust?.Color ?? [0, 0, 0]).AsSpan(0, 3).CopyTo(c.AsSpan(12)); c[15] = scene.Lights?.Glow ?? 0;
        (scene.Lights?.Color ?? [0, 0, 0]).AsSpan(0, 3).CopyTo(c.AsSpan(16));
        float[][] points = scene.Lights?.Points ?? [];
        int count = Math.Min(points.Length, MaxLights);
        c[19] = BitConverter.Int32BitsToSingle(count);
        for (int i = 0; i < count; i++)
        {
            c[20 + i * 4] = points[i][0] / photoWidth;
            c[21 + i * 4] = points[i][1] / photoHeight;
            c[22 + i * 4] = points[i][2] / photoHeight;
        }
    }

    /// <summary>Centres the photo and crops whatever doesn't fit, the same as Windows' "Fill".</summary>
    private void Draw(nint target, int width, int height, float time)
    {
        float scale = Math.Max((float)width / photoWidth, (float)height / photoHeight);
        float sx = width / (photoWidth * scale), sy = height / (photoHeight * scale);
        constants[0] = sx; constants[1] = sy; constants[2] = (1 - sx) / 2; constants[3] = (1 - sy) / 2;
        constants[6] = time;
        fixed (float* p = constants) D3D.UpdateSubresource(context, constantBuffer, p, 0);
        D3D.BindPipeline(context, vertexShader, pixelShader, constantBuffer, images, samplers);
        D3D.DrawFullScreen(context, target, width, height);
    }

    public Surface CreateSurface(nint hwnd, int width, int height) => new(this, hwnd, width, height);

    /// <summary>Draws one frame to an image instead of the screen, for checking how a scene looks.</summary>
    public Bitmap Snapshot(int width, int height, float time)
    {
        var desc = new D3D.TextureDesc { Width = (uint)width, Height = (uint)height, Mips = 1, ArraySize = 1, Format = D3D.FormatBgra8, Samples = 1, Bind = 0x20 };
        nint texture = D3D.CreateTexture(device, desc);
        nint view = D3D.CreateTargetView(device, texture);
        nint staging = D3D.CreateTexture(device, desc with { Bind = 0, Usage = 3, Cpu = 0x20000 });
        Draw(view, width, height, time);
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
        for (int i = 0; i < images.Length; i++) D3D.Release(ref images[i]);
        for (int i = 0; i < samplers.Length; i++) D3D.Release(ref samplers[i]);
        D3D.Release(ref constantBuffer); D3D.Release(ref pixelShader); D3D.Release(ref vertexShader);
        D3D.Release(ref context); D3D.Release(ref device);
    }

    /// <summary>One monitor's worth of output.</summary>
    internal sealed class Surface : IDisposable
    {
        private readonly Renderer owner;
        private readonly int width, height;
        private nint chain, view;

        public Surface(Renderer owner, nint hwnd, int width, int height)
        {
            this.owner = owner;
            (this.width, this.height) = (width, height);
            chain = D3D.CreateSwapChain(owner.device, hwnd, width, height);
            nint buffer = D3D.BackBuffer(chain);
            view = D3D.CreateTargetView(owner.device, buffer);
            D3D.Release(ref buffer);
        }

        /// <summary>Returns false when the graphics driver restarted and everything has to be rebuilt.</summary>
        public bool Render(float time)
        {
            owner.Draw(view, width, height, time);
            return D3D.Present(chain) is not (D3D.DeviceRemoved or D3D.DeviceReset);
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
