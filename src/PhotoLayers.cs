using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace LocalWallpaper;

/// <summary>The file is missing, damaged or of a kind Windows can't open.</summary>
internal sealed class UnreadableFileException(string path, Exception? inner = null) : Exception($"Couldn't open {path}", inner);

/// <summary>Splits a photo into the pieces the shader moves separately. Runs once, when a photo is loaded.</summary>
internal sealed class PhotoLayers
{
    public int Width { get; private init; }
    public int Height { get; private init; }
    /// <summary>Size compared with the file, for positions given in the file's own pixels.</summary>
    public float Scale { get; private init; }
    public required Scene Scene { get; init; }
    public byte[] Photo { get; private init; } = [];
    /// <summary>How much of each pixel is sky.</summary>
    public byte[] SkyMask { get; private init; } = [];
    public int PlateWidth { get; private init; }
    public int PlateHeight { get; private init; }
    /// <summary>Half-size sky with everything in front of it painted out.</summary>
    public byte[] Plate { get; private init; } = [];
    public int DepthWidth { get; private init; }
    public int DepthHeight { get; private init; }
    /// <summary>Two bytes per pixel at 1/8 size: how much is the subject, and how near it is.</summary>
    public byte[] Depth { get; private init; } = [];

    public static PhotoLayers Load(string path, IEnumerable<Size> monitors)
    {
        var (photo, w, h, scale) = ReadPhoto(path, monitors);
        byte[]? skyArea = null;
        if (Scene.ForImage(path) is not { } scene)
        {
            scene = new Scene();
            (scene.Sky, skyArea) = SkyFinder.Find(photo, w, h);
        }

        bool[] sky = scene.Sky != null ? FindSky(photo, w, h, scene.Sky, skyArea) : new bool[w * h];
        var (plate, pw, ph) = BuildPlate(photo, sky, w, h);
        byte[] mask = new byte[w * h];
        if (scene.Sky != null) FillSkyMask(mask, photo, sky, skyArea, plate, w, h, pw, ph, scene.Sky);
        var (depth, dw, dh) = BuildDepth(w, h, scene, scale);
        return new PhotoLayers
        {
            Width = w, Height = h, Scale = scale, Scene = scene, Photo = photo, SkyMask = mask,
            Plate = plate, PlateWidth = pw, PlateHeight = ph, Depth = depth, DepthWidth = dw, DepthHeight = dh,
        };
    }

    /// <summary>Opens the photo the right way up, and no bigger than the largest monitor can show.</summary>
    private static (byte[] Pixels, int W, int H, float Scale) ReadPhoto(string path, IEnumerable<Size> monitors)
    {
        try
        {
            using var source = new Bitmap(path);
            const int orientation = 0x112; // cameras and phones store photos unturned, with a note on how to hold them
            var turn = !source.PropertyIdList.Contains(orientation) ? RotateFlipType.RotateNoneFlipNone : source.GetPropertyItem(orientation)?.Value?[0] switch
            {
                2 => RotateFlipType.RotateNoneFlipX, 3 => RotateFlipType.Rotate180FlipNone, 4 => RotateFlipType.Rotate180FlipX, 5 => RotateFlipType.Rotate90FlipX,
                6 => RotateFlipType.Rotate90FlipNone, 7 => RotateFlipType.Rotate270FlipX, 8 => RotateFlipType.Rotate270FlipNone, _ => RotateFlipType.RotateNoneFlipNone,
            };
            bool sideways = turn is RotateFlipType.Rotate90FlipX or RotateFlipType.Rotate90FlipNone or RotateFlipType.Rotate270FlipX or RotateFlipType.Rotate270FlipNone;
            var (uprightW, uprightH) = sideways ? (source.Height, source.Width) : (source.Width, source.Height);
            float scale = monitors.Max(m => Math.Max((float)m.Width / uprightW, (float)m.Height / uprightH));
            if (scale > 0.9f) scale = 1;

            int w = Math.Max(1, (int)MathF.Ceiling(source.Width * scale)), h = Math.Max(1, (int)MathF.Ceiling(source.Height * scale));
            using var bitmap = new Bitmap(w, h, PixelFormat.Format32bppRgb);
            using (var g = Graphics.FromImage(bitmap))
            using (var edges = new ImageAttributes())
            {
                edges.SetWrapMode(WrapMode.TileFlipXY); // or the border would be blended with black
                if (scale < 1) (g.InterpolationMode, g.PixelOffsetMode) = (InterpolationMode.HighQualityBicubic, PixelOffsetMode.HighQuality);
                g.DrawImage(source, new Rectangle(0, 0, w, h), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel, edges);
            }
            bitmap.RotateFlip(turn);
            return (GetPixels(bitmap), bitmap.Width, bitmap.Height, scale);
        }
        catch (Exception e) when (e is ArgumentException or IOException or OutOfMemoryException or ExternalException or UnauthorizedAccessException)
        {
            throw new UnreadableFileException(path, e); // Windows' picture code reports a damaged file as any of these
        }
    }

    public static byte[] GetPixels(Bitmap b)
    {
        var data = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        byte[] pixels = new byte[b.Width * b.Height * 4];
        Marshal.Copy(data.Scan0, pixels, 0, pixels.Length); // 32-bit rows have no padding
        b.UnlockBits(data);
        return pixels;
    }

    public static float Luma(byte[] p, int i) => p[i] * 0.114f + p[i + 1] * 0.587f + p[i + 2] * 0.299f;

    /// <summary>Spreads down from the top edge through bright, neutral pixels until something solid is hit.</summary>
    private static bool[] FindSky(byte[] p, int w, int h, Scene.SkyHint hint, byte[]? area)
    {
        var sky = new bool[w * h];
        var queue = new Queue<int>();
        int limit = (int)(h * hint.Horizon) * w;
        void Visit(int i)
        {
            if (sky[i] || area != null && area[i] < 255 || Luma(p, i * 4) < hint.MinLuma || p[i * 4 + 2] - p[i * 4] > hint.MaxWarmth) return;
            sky[i] = true;
            queue.Enqueue(i);
        }
        for (int x = 0; x < w; x++) Visit(x);
        while (queue.TryDequeue(out int i))
        {
            int x = i % w;
            if (x > 0) Visit(i - 1);
            if (x < w - 1) Visit(i + 1);
            if (i >= w) Visit(i - w);
            if (i + w < limit) Visit(i + w);
        }
        return sky;
    }

    /// <summary>Removes sky pixels that stand out from their surroundings.</summary>
    private static bool[] KeepSmooth(byte[] p, bool[] sky, int w, int h)
    {
        const int radius = 7;
        const float contrast = 9;
        var sums = new double[(w + 1) * (h + 1)];
        var counts = new int[(w + 1) * (h + 1)];
        for (int y = 0; y < h; y++)
        {
            double sum = 0; int count = 0;
            for (int x = 0; x < w; x++)
            {
                if (sky[y * w + x]) { sum += Luma(p, (y * w + x) * 4); count++; }
                int i = (y + 1) * (w + 1) + x + 1;
                sums[i] = sums[i - w - 1] + sum;
                counts[i] = counts[i - w - 1] + count;
            }
        }
        var smooth = new bool[w * h];
        Parallel.For(0, h, y =>
        {
            int top = Math.Max(0, y - radius) * (w + 1), low = Math.Min(h, y + radius + 1) * (w + 1);
            for (int x = 0; x < w; x++)
            {
                if (!sky[y * w + x]) continue;
                int left = Math.Max(0, x - radius), right = Math.Min(w, x + radius + 1);
                double sum = sums[low + right] - sums[low + left] - sums[top + right] + sums[top + left];
                int count = counts[low + right] - counts[low + left] - counts[top + right] + counts[top + left];
                smooth[y * w + x] = Math.Abs(Luma(p, (y * w + x) * 4) - sum / count) < contrast;
            }
        });
        return smooth;
    }

    /// <summary>Halves the sky repeatedly, then fills each gap from the next smaller size up.</summary>
    private static (byte[] Pixels, int W, int H) BuildPlate(byte[] p, bool[] sky, int w, int h)
    {
        // Pixels right beside an object are tinted by it, so only trust smooth sky with smooth sky all around.
        // That also drops power lines, birds and the photo's own edges, which would otherwise drift with the clouds.
        const int margin = 4;
        bool[] smooth = KeepSmooth(p, sky, w, h);
        bool Trusted(int x, int y)
        {
            if (x < margin || y < margin || x >= w - margin || y >= h - margin || !smooth[y * w + x]) return false;
            for (int d = 1; d <= margin; d++)
                if (!smooth[y * w + x - d] || !smooth[y * w + x + d] || !smooth[(y - d) * w + x] || !smooth[(y + d) * w + x]) return false;
            return true;
        }

        var levels = new List<(float[] C, int W, int H)>();
        int lw = Math.Max(1, w / 2), lh = Math.Max(1, h / 2);
        var first = new float[lw * lh * 4];
        Parallel.For(0, lh, y =>
        {
            for (int x = 0; x < lw; x++)
                for (int k = 0; k < 4; k++)
                {
                    int sx = Math.Min(x * 2 + (k & 1), w - 1), sy = Math.Min(y * 2 + (k >> 1), h - 1);
                    if (!Trusted(sx, sy)) continue;
                    int s = (sy * w + sx) * 4, t = (y * lw + x) * 4;
                    first[t] += p[s]; first[t + 1] += p[s + 1]; first[t + 2] += p[s + 2]; first[t + 3] += 1;
                }
        });
        Normalize(first, 4);
        levels.Add((first, lw, lh));

        while (lw > 1 || lh > 1)
        {
            var (src, sw, sh) = levels[^1];
            lw = Math.Max(1, (sw + 1) / 2); lh = Math.Max(1, (sh + 1) / 2);
            var dst = new float[lw * lh * 4];
            for (int y = 0; y < sh; y++)
                for (int x = 0; x < sw; x++)
                {
                    int s = (y * sw + x) * 4, t = (y / 2 * lw + x / 2) * 4;
                    float a = src[s + 3];
                    dst[t] += src[s] * a; dst[t + 1] += src[s + 1] * a; dst[t + 2] += src[s + 2] * a; dst[t + 3] += a;
                }
            Normalize(dst, 1);
            levels.Add((dst, lw, lh));
        }

        for (int n = levels.Count - 2; n >= 0; n--)
        {
            var (dst, dw, dh) = levels[n];
            var (src, sw, sh) = levels[n + 1];
            Parallel.For(0, dh, y =>
            {
                float fy = Math.Clamp((y + 0.5f) / 2 - 0.5f, 0, sh - 1); int y0 = (int)fy, y1 = Math.Min(y0 + 1, sh - 1); fy -= y0;
                for (int x = 0; x < dw; x++)
                {
                    int t = (y * dw + x) * 4;
                    float a = dst[t + 3];
                    if (a >= 1) continue;
                    float fx = Math.Clamp((x + 0.5f) / 2 - 0.5f, 0, sw - 1); int x0 = (int)fx, x1 = Math.Min(x0 + 1, sw - 1); fx -= x0;
                    for (int c = 0; c < 3; c++)
                    {
                        float top = src[(y0 * sw + x0) * 4 + c] * (1 - fx) + src[(y0 * sw + x1) * 4 + c] * fx;
                        float low = src[(y1 * sw + x0) * 4 + c] * (1 - fx) + src[(y1 * sw + x1) * 4 + c] * fx;
                        dst[t + c] = dst[t + c] * a + (top * (1 - fy) + low * fy) * (1 - a);
                    }
                    dst[t + 3] = 1;
                }
            });
        }

        var (result, rw, rh) = levels[0];
        var bytes = new byte[rw * rh * 4];
        for (int i = 0; i < bytes.Length; i++) bytes[i] = (byte)Math.Clamp(result[i] + 0.5f, 0, 255);
        return (bytes, rw, rh);

        static void Normalize(float[] c, float full)
        {
            for (int i = 0; i < c.Length; i += 4)
            {
                float a = c[i + 3];
                if (a <= 0) continue;
                c[i] /= a; c[i + 1] /= a; c[i + 2] /= a;
                c[i + 3] = Math.Min(1, a / full);
            }
        }
    }

    /// <summary>
    /// Compares each pixel with the painted-out sky behind it. That gives soft edges and also catches
    /// sky showing through railings and mesh, which spreading from the top can't reach.
    /// </summary>
    private static void FillSkyMask(byte[] mask, byte[] p, bool[] sky, byte[]? area, byte[] plate, int w, int h, int pw, int ph, Scene.SkyHint hint)
    {
        const int reach = 48;
        int bottom = (int)(h * hint.Horizon);
        bool[] near = Spread(sky, w, h, reach);
        Parallel.For(0, bottom, y =>
        {
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                if (!near[i]) continue;
                float behind = Luma(plate, (Math.Min(y / 2, ph - 1) * pw + Math.Min(x / 2, pw - 1)) * 4);
                float light = Smooth(behind * 0.62f, behind * 0.90f, Luma(p, i * 4));
                float neutral = 1 - Smooth(hint.MaxWarmth * 0.6f, hint.MaxWarmth * 1.3f, p[i * 4 + 2] - p[i * 4]);
                mask[i] = (byte)((area?[i] ?? 255) * light * neutral + 0.5f);
            }
        });
    }

    private static bool[] Spread(bool[] on, int w, int h, int reach)
    {
        var across = new bool[on.Length];
        var both = new bool[on.Length];
        Parallel.For(0, h, y =>
        {
            for (int x = 0, last = -reach - 1; x < w; x++) { if (on[y * w + x]) last = x; across[y * w + x] |= x - last <= reach; }
            for (int x = w - 1, last = w + reach; x >= 0; x--) { if (on[y * w + x]) last = x; across[y * w + x] |= last - x <= reach; }
        });
        Parallel.For(0, w, x =>
        {
            for (int y = 0, last = -reach - 1; y < h; y++) { if (across[y * w + x]) last = y; both[y * w + x] |= y - last <= reach; }
            for (int y = h - 1, last = h + reach; y >= 0; y--) { if (across[y * w + x]) last = y; both[y * w + x] |= last - y <= reach; }
        });
        return both;
    }

    /// <summary>
    /// A rough guess at distance: far above the horizon, nearer towards the bottom edge, and the subject all at one distance.
    /// Kept small and soft, because a hard edge would tear when near and far move apart.
    /// </summary>
    private static (byte[] Pixels, int W, int H) BuildDepth(int w, int h, Scene scene, float scale)
    {
        const int shrink = 8;
        int dw = Math.Max(1, w / shrink), dh = Math.Max(1, h / shrink);
        var subject = new float[dw * dh];
        float horizon = scene.Sky?.Horizon ?? 0.35f, subjectDepth = 0;
        float Ground(float y) => Math.Clamp((y - horizon) / (1 - horizon), 0, 1);
        if (scene.Subject.Length > 2)
        {
            using var shape = new Bitmap(dw, dh, PixelFormat.Format32bppRgb);
            using (var g = Graphics.FromImage(shape))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.FillPolygon(Brushes.White, scene.Subject.Select(q => new PointF(q[0] * scale / shrink, q[1] * scale / shrink)).ToArray());
            }
            byte[] pixels = GetPixels(shape);
            for (int i = 0; i < subject.Length; i++) subject[i] = pixels[i * 4] / 255f;
            subjectDepth = Ground(scene.Subject.Max(q => q[1]) * scale / h);
        }
        float[] soft = Blur(Blur(subject, dw, dh, 3), dw, dh, 3);
        var result = new byte[dw * dh * 2];
        for (int i = 0; i < subject.Length; i++)
        {
            float ground = Ground((i / dw + 0.5f) / dh);
            result[i * 2] = (byte)(subject[i] * 255 + 0.5f);
            result[i * 2 + 1] = (byte)((ground + (subjectDepth - ground) * soft[i]) * 255 + 0.5f);
        }
        return (result, dw, dh);
    }

    public static float[] Blur(float[] from, int w, int h, int radius)
    {
        var to = new float[from.Length];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float sum = 0;
                for (int dy = -radius; dy <= radius; dy++)
                    for (int dx = -radius; dx <= radius; dx++) sum += from[Math.Clamp(y + dy, 0, h - 1) * w + Math.Clamp(x + dx, 0, w - 1)];
                to[y * w + x] = sum / ((2 * radius + 1) * (2 * radius + 1));
            }
        return to;
    }

    private static float Smooth(float from, float to, float v)
    {
        float t = Math.Clamp((v - from) / (to - from), 0, 1);
        return t * t * (3 - 2 * t);
    }
}

/// <summary>Soft random clouds that repeat seamlessly, one independent pattern per colour channel.</summary>
internal static class Noise
{
    public const int Size = 256;

    public static byte[] Create()
    {
        var random = new Random(7);
        var pixels = new byte[Size * Size * 4];
        for (int channel = 0; channel < 4; channel++)
        {
            var sum = new float[Size * Size];
            float weight = 1;
            for (int cells = 4; cells <= 64; cells *= 2, weight *= 0.5f)
            {
                var grid = new float[cells * cells];
                for (int i = 0; i < grid.Length; i++) grid[i] = random.NextSingle();
                for (int y = 0; y < Size; y++)
                    for (int x = 0; x < Size; x++)
                    {
                        float fx = (float)x * cells / Size, fy = (float)y * cells / Size;
                        int x0 = (int)fx, y0 = (int)fy, x1 = (x0 + 1) % cells, y1 = (y0 + 1) % cells;
                        fx -= x0; fy -= y0;
                        fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy);
                        float top = grid[y0 * cells + x0] * (1 - fx) + grid[y0 * cells + x1] * fx;
                        float low = grid[y1 * cells + x0] * (1 - fx) + grid[y1 * cells + x1] * fx;
                        sum[y * Size + x] += (top * (1 - fy) + low * fy) * weight;
                    }
            }
            float min = sum.Min(), max = sum.Max();
            for (int i = 0; i < sum.Length; i++) pixels[i * 4 + channel] = (byte)(255 * (sum[i] - min) / (max - min));
        }
        return pixels;
    }
}
