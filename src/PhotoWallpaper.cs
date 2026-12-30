namespace LocalWallpaper;

/// <summary>A still photo brought to life by shaders/photo.hlsl.</summary>
internal sealed class PhotoWallpaper : Wallpaper
{
    private const int MaxLights = 8, EffectsShrink = 4;

    private readonly Renderer renderer;
    private readonly Settings settings;
    private readonly Scene scene;
    private readonly float photoWidth, photoHeight;
    private readonly float[] constants = new float[Renderer.ConstantFloats];
    private nint photo, skyMask, plate, depth;

    // How far each movement has come. Each one wraps around at a point where the pattern repeats,
    // so running for weeks doesn't wear out the precision and make things jitter.
    private double cloud, swirl, shadow, breathe;
    private readonly double[] dust = new double[4], rain = new double[3];

    public PhotoWallpaper(Renderer renderer, PhotoLayers p, Settings settings)
    {
        (this.renderer, this.settings, scene) = (renderer, settings, p.Scene);
        (photoWidth, photoHeight) = (p.Width, p.Height);
        nint Upload(byte[] pixels, int w, int h, uint format, int bytes, bool mips = false) => D3D.CreateImage(renderer.Device, renderer.Context, pixels, w, h, format, bytes, mips);
        photo = Upload(p.Photo, p.Width, p.Height, D3D.FormatBgra8, 4);
        skyMask = Upload(p.SkyMask, p.Width, p.Height, D3D.FormatR8, 1);
        plate = Upload(p.Plate, p.PlateWidth, p.PlateHeight, D3D.FormatBgra8, 4, mips: true);
        depth = Upload(p.Depth, p.DepthWidth, p.DepthHeight, D3D.FormatRg8, 2);

        var c = constants;
        c[8] = scene.Sky?.Horizon ?? 1;
        (scene.Dust?.Color ?? [0, 0, 0]).AsSpan(0, 3).CopyTo(c.AsSpan(20));
        (scene.Lights?.Color ?? [1, 1, 1]).AsSpan(0, 3).CopyTo(c.AsSpan(24));
        float[][] points = scene.Lights?.Points ?? [];
        int count = Math.Min(points.Length, MaxLights);
        c[27] = BitConverter.Int32BitsToSingle(count);
        for (int i = 0; i < count; i++)
        {
            c[28 + i * 4] = points[i][0] * p.Scale / photoWidth;
            c[29 + i * 4] = points[i][1] * p.Scale / photoHeight;
            c[30 + i * 4] = points[i][2] * p.Scale / photoHeight;
        }
    }

    public override bool Advance(double seconds)
    {
        static void Add(ref double value, double amount, double wrap = 1) { value += amount; value -= Math.Floor(value / wrap) * wrap; }

        // Clouds go faster partly by reaching further and partly by cycling sooner; cycling alone would look like boiling.
        var (cloudReach, cloudPace, drift, haze) = settings.Motion switch { Motion.Calm => (1.0, 1.0, 1.0, 1.0), Motion.Strong => (2.3, 1.7, 2.6, 1.7), _ => (1.6, 1.35, 1.7, 1.35) };
        float wet = settings.Rain switch { Rain.Light => 0.55f, Rain.Heavy => 1f, _ => 0f };

        Add(ref cloud, seconds * scene.Clouds.Speed * cloudPace / 38);
        Add(ref swirl, seconds * 0.0006 * cloudPace);
        Add(ref shadow, seconds * 0.0042 * drift);
        Add(ref breathe, seconds * 0.75 / Math.Tau);
        Add(ref dust[0], seconds * 0.0105 * drift); Add(ref dust[1], seconds * 0.0008 * drift);
        Add(ref dust[2], seconds * 0.0190 * drift); Add(ref dust[3], seconds * -0.0011 * drift);
        if (wet > 0) for (int i = 0; i < 3; i++) Add(ref rain[i], seconds * (i switch { 0 => 9.5, 1 => 12.5, _ => 17 }), 256);

        var c = constants;
        c[9] = scene.Clouds.Amount; c[10] = scene.CloudShadows * (float)Math.Sqrt(haze); c[11] = Math.Min(0.8f, (scene.Dust?.Amount ?? 0) * (float)haze) * (1 - wet);
        c[12] = (float)cloud; c[13] = (float)swirl; c[14] = (float)shadow; c[15] = (float)(0.5 + 0.5 * Math.Sin(breathe * Math.Tau));
        for (int i = 0; i < 4; i++) c[16 + i] = (float)dust[i];
        c[23] = (scene.Lights?.Glow ?? 0) * (settings.BrightLights ? 1.5f : 1);
        c[60] = wet;
        for (int i = 0; i < 3; i++) c[61 + i] = (float)rain[i];
        c[66] = (float)cloudReach; c[67] = settings.BrightLights ? 1 : 0;
        return true;
    }

    public override View CreateView(int width, int height) => new PhotoView(this, width, height);

    public override void Dispose() { D3D.Release(ref depth); D3D.Release(ref plate); D3D.Release(ref skyMask); D3D.Release(ref photo); }

    private sealed class PhotoView : View
    {
        private readonly PhotoWallpaper owner;
        private readonly int width, height, smallWidth, smallHeight;
        private nint still, effects, effectsTarget;

        public PhotoView(PhotoWallpaper owner, int width, int height)
        {
            this.owner = owner;
            (this.width, this.height) = (width, height);
            (smallWidth, smallHeight) = ((width + EffectsShrink - 1) / EffectsShrink, (height + EffectsShrink - 1) / EffectsShrink);
            (still, nint stillTarget) = CreateLayer(width, height, D3D.FormatBgra8);
            (effects, effectsTarget) = CreateLayer(smallWidth, smallHeight, D3D.FormatRgba16Float);

            FillCrop(owner.constants, owner.photoWidth, owner.photoHeight, width, height);
            owner.renderer.Draw(owner.renderer.StillShader, stillTarget, width, height, owner.constants, [owner.photo, owner.skyMask, 0, 0, 0, 0, 0]);
            D3D.Release(ref stillTarget);
        }

        private (nint Read, nint Draw) CreateLayer(int w, int h, uint format)
        {
            nint device = owner.renderer.Device;
            nint texture = D3D.CreateTexture(device, new D3D.TextureDesc { Width = (uint)w, Height = (uint)h, Mips = 1, ArraySize = 1, Format = format, Samples = 1, Bind = D3D.BindRead | D3D.BindDraw });
            var views = (D3D.CreateReadView(device, texture), D3D.CreateTargetView(device, texture));
            D3D.Release(ref texture);
            return views;
        }

        public override void Draw(nint target, PointF mouse)
        {
            var (r, c) = (owner.renderer, owner.constants);
            FillCrop(c, owner.photoWidth, owner.photoHeight, width, height);
            const float shift = 0.012f; // of the photo's width, from the middle of the screen to its edge
            c[64] = owner.settings.Depth ? mouse.X * shift : 0;
            c[65] = owner.settings.Depth ? mouse.Y * shift * 0.4f * owner.photoWidth / owner.photoHeight : 0;
            r.Draw(r.EffectsShader, effectsTarget, smallWidth, smallHeight, c, [0, 0, 0, r.Noise, owner.depth, 0, 0]);
            r.Draw(r.PhotoShader, target, width, height, c, [0, 0, owner.plate, r.Noise, 0, still, effects]);
        }

        public override void Dispose() { D3D.Release(ref effectsTarget); D3D.Release(ref effects); D3D.Release(ref still); }
    }
}
