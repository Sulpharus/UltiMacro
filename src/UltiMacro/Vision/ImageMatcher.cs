namespace UltiMacro.Vision;

public static class ImageMatcher
{
    /// <summary>
    /// Finds the first place <paramref name="needle"/> appears in <paramref name="hay"/>.
    /// A pixel matches when every colour channel is within <paramref name="tolerance"/>;
    /// up to <paramref name="maxMismatch"/> of the pixels may differ. Returns the top-left corner in hay pixels.
    /// </summary>
    public static (int X, int Y)? Find(PixelBuffer hay, PixelBuffer needle, int tolerance, double maxMismatch = 0.02)
    {
        int W = hay.Width, H = hay.Height, w = needle.Width, h = needle.Height;
        if (w == 0 || h == 0 || w > W || h > H) return null;
        byte[] hp = hay.Data, np = needle.Data;
        int budget = (int)(w * h * maxMismatch);

        // Five probe pixels reject almost every position before the full comparison.
        int[] probes = { 0, w - 1, (h - 1) * w, (h - 1) * w + w - 1, (h / 2) * w + w / 2 };

        for (int y = 0; y <= H - h; y++)
        for (int x = 0; x <= W - w; x++)
        {
            bool candidate = true;
            foreach (int p in probes)
            {
                int px = p % w, py = p / w;
                if (!Close(hp, ((y + py) * W + x + px) * 4, np, p * 4, tolerance)) { candidate = false; break; }
            }
            if (!candidate) continue;

            int misses = 0;
            for (int ty = 0; ty < h && misses <= budget; ty++)
            {
                int hi = ((y + ty) * W + x) * 4, ni = ty * w * 4;
                for (int tx = 0; tx < w; tx++, hi += 4, ni += 4)
                    if (!Close(hp, hi, np, ni, tolerance) && ++misses > budget) break;
            }
            if (misses <= budget) return (x, y);
        }
        return null;
    }

    private static bool Close(byte[] a, int ai, byte[] b, int bi, int tol) =>
        Math.Abs(a[ai] - b[bi]) <= tol && Math.Abs(a[ai + 1] - b[bi + 1]) <= tol && Math.Abs(a[ai + 2] - b[bi + 2]) <= tol;
}
