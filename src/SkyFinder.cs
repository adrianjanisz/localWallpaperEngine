namespace LocalWallpaper;

/// <summary>
/// Looks for a sky in a photo nobody has described yet: a large, smooth, bright area hanging from the top edge.
/// When unsure it finds nothing, because a still sky looks better than a sliding building.
/// </summary>
internal static class SkyFinder
{
    /// <returns>Settings for the fine search, and per pixel how much it may count as sky, from 0 to 255.</returns>
    public static (Scene.SkyHint? Hint, byte[]? Area) Find(byte[] p, int w, int h)
    {
        // Work on small blocks, so grain doesn't matter and texture shows up as unevenness within a block.
        int block = Math.Max(4, w / 320), bw = w / block, bh = h / block;
        if (bw < 8 || bh < 8) return (null, null);
        var luma = new float[bw * bh]; var warmth = new float[bw * bh]; var rough = new float[bw * bh];
        Parallel.For(0, bh, y =>
        {
            for (int x = 0; x < bw; x++)
            {
                float sum = 0, squares = 0, warm = 0;
                for (int dy = 0; dy < block; dy++)
                    for (int dx = 0; dx < block; dx++)
                    {
                        int i = ((y * block + dy) * w + x * block + dx) * 4;
                        float l = PhotoLayers.Luma(p, i);
                        sum += l; squares += l * l; warm += p[i + 2] - p[i];
                    }
                int n = block * block, b = y * bw + x;
                luma[b] = sum / n; warmth[b] = warm / n; rough[b] = MathF.Sqrt(Math.Max(0, squares / n - luma[b] * luma[b]));
            }
        });

        const float darkest = 60, roughest = 7, step = 9;
        var sky = new bool[bw * bh];
        var queue = new Queue<int>();
        void Visit(int b, int from)
        {
            if (sky[b] || luma[b] < darkest || rough[b] > roughest || Math.Abs(luma[b] - luma[from]) > step || Math.Abs(warmth[b] - warmth[from]) > step) return;
            sky[b] = true;
            queue.Enqueue(b);
        }
        for (int x = 0; x < bw; x++) Visit(x, x);
        int top = sky.Take(bw).Count(s => s);
        while (queue.TryDequeue(out int b))
        {
            int x = b % bw;
            if (x > 0) Visit(b - 1, b);
            if (x < bw - 1) Visit(b + 1, b);
            if (b >= bw) Visit(b - bw, b);
            if (b < bw * (bh - 1)) Visit(b + bw, b);
        }

        // Clouds with hard edges stop the search. Any gap that sky surrounds completely is one of those (or a bird), so fill it in.
        var open = new bool[bw * bh];
        void Flood(int b) { if (!sky[b] && !open[b]) { open[b] = true; queue.Enqueue(b); } }
        for (int x = 0; x < bw; x++) Flood(bw * (bh - 1) + x);
        for (int y = 0; y < bh; y++) { Flood(y * bw); Flood(y * bw + bw - 1); }
        while (queue.TryDequeue(out int b))
        {
            int x = b % bw;
            if (x > 0) Flood(b - 1);
            if (x < bw - 1) Flood(b + 1);
            if (b >= bw) Flood(b - bw);
            if (b < bw * (bh - 1)) Flood(b + bw);
        }

        // A sky covers most of the top edge and a fair part of the picture, but never reaches the bottom.
        int size = sky.Count(s => s);
        int last = Enumerable.Range(0, bh).LastOrDefault(y => sky.AsSpan(y * bw, bw).Count(true) >= bw * 0.06f);
        if (top < bw * 0.5f || size < bw * bh * 0.08f || last > bh * 0.85f) return (null, null);

        // Dim and blurry is more likely a close-up's background than a sky.
        float[] lumas = [.. luma.Where((_, b) => sky[b]).Order()], warmths = [.. warmth.Where((_, b) => sky[b]).Order()];
        if (lumas[size / 2] < 100) return (null, null);
        for (int b = 0; b < sky.Length; b++) sky[b] |= !open[b];
        var hint = new Scene.SkyHint
        {
            Horizon = Math.Min(1, (last + 2f) / bh), MinLuma = lumas[size / 50] - 10, MaxWarmth = Math.Max(22, warmths[size - 1 - size / 50] + 10),
        };

        // The fine search may go a little past the blocks, and no further, so it can't spill into a bright building.
        // Beyond that the area fades out, because a sudden stop would show as a step in the moving clouds.
        const int slack = 4, fade = 2;
        float[] weight = PhotoLayers.Blur(Grow(sky, bw, bh, slack), bw, bh, fade);
        var area = new byte[w * h];
        Parallel.For(0, h, y =>
        {
            float fy = Math.Clamp((y + 0.5f) / block - 0.5f, 0, bh - 1); int y0 = (int)fy, y1 = Math.Min(y0 + 1, bh - 1); fy -= y0;
            for (int x = 0; x < w; x++)
            {
                float fx = Math.Clamp((x + 0.5f) / block - 0.5f, 0, bw - 1); int x0 = (int)fx, x1 = Math.Min(x0 + 1, bw - 1); fx -= x0;
                float top = weight[y0 * bw + x0] * (1 - fx) + weight[y0 * bw + x1] * fx, low = weight[y1 * bw + x0] * (1 - fx) + weight[y1 * bw + x1] * fx;
                area[y * w + x] = (byte)((top * (1 - fy) + low * fy) * 255 + 0.5f);
            }
        });
        return (hint, area);
    }

    private static float[] Grow(bool[] on, int w, int h, int reach)
    {
        var grown = new float[on.Length];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                for (int dy = -reach; dy <= reach && grown[y * w + x] == 0; dy++)
                    for (int dx = -reach; dx <= reach; dx++)
                        if (y + dy >= 0 && y + dy < h && x + dx >= 0 && x + dx < w && on[(y + dy) * w + x + dx]) { grown[y * w + x] = 1; break; }
        return grown;
    }
}
