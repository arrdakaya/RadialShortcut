namespace RadialShortcut.Core;

/// <summary>A repaired piece of a picture: straight BGRA, where alpha only says which pixels were repaired (255) or not (0).</summary>
public sealed record HealPatch(int X, int Y, int Width, int Height, byte[] Bgra)
{
    /// <summary>
    /// Puts the piece into a picture (packed BGRA) that is scale times the size it was made for.
    /// Only colors are written; what is see-through stays so.
    /// </summary>
    public void PutInto(byte[] picture, int width, int height, double scaleX = 1, double scaleY = 1)
    {
        int left = Math.Max(0, (int)(X * scaleX)), right = Math.Min(width, (int)Math.Ceiling((X + Width) * scaleX));
        int top = Math.Max(0, (int)(Y * scaleY)), bottom = Math.Min(height, (int)Math.Ceiling((Y + Height) * scaleY));
        for (var y = top; y < bottom; y++)
        {
            var sy = (int)((y + 0.5) / scaleY) - Y;
            if (sy < 0 || sy >= Height)
                continue;
            for (var x = left; x < right; x++)
            {
                var sx = (int)((x + 0.5) / scaleX) - X;
                if (sx < 0 || sx >= Width)
                    continue;
                int from = (sy * Width + sx) * 4, to = (y * width + x) * 4;
                if (Bgra[from + 3] == 0)
                    continue;
                picture[to] = Bgra[from];
                picture[to + 1] = Bgra[from + 1];
                picture[to + 2] = Bgra[from + 2];
            }
        }
    }
}

/// <summary>
/// The healing brush. Looks around the painted spot for a place whose surroundings match best, copies
/// its texture over, and shifts the colors so they meet the spot's edge without a seam.
/// </summary>
public static class Healing
{
    /// <summary>The pixels within the radius of the line through the points.</summary>
    public static bool[] StrokeMask(IReadOnlyList<(double X, double Y)> points, double radius, int width, int height)
    {
        var mask = new bool[width * height];
        for (var n = 0; n < points.Count; n++)
        {
            var (ax, ay) = points[Math.Max(0, n - 1)];
            var (bx, by) = points[n];
            double dx = bx - ax, dy = by - ay, length = dx * dx + dy * dy;
            int x0 = Math.Max(0, (int)(Math.Min(ax, bx) - radius)), x1 = Math.Min(width - 1, (int)(Math.Max(ax, bx) + radius) + 1);
            int y0 = Math.Max(0, (int)(Math.Min(ay, by) - radius)), y1 = Math.Min(height - 1, (int)(Math.Max(ay, by) + radius) + 1);
            for (var y = y0; y <= y1; y++)
            {
                for (var x = x0; x <= x1; x++)
                {
                    double px = x + 0.5 - ax, py = y + 0.5 - ay;
                    var t = length == 0 ? 0 : Math.Clamp((px * dx + py * dy) / length, 0, 1);
                    double ex = px - t * dx, ey = py - t * dy;
                    if (ex * ex + ey * ey <= radius * radius)
                        mask[y * width + x] = true;
                }
            }
        }
        return mask;
    }

    /// <summary>The repaired spot, or null when nothing is painted or nothing is left to repair it from.</summary>
    public static HealPatch? Heal(byte[] bgra, int width, int height, bool[] mask)
    {
        int minX = width, minY = height, maxX = -1, maxY = -1;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                if (!mask[y * width + x])
                    continue;
                minX = Math.Min(minX, x);
                maxX = Math.Max(maxX, x);
                minY = Math.Min(minY, y);
                maxY = Math.Max(maxY, y);
            }
        }
        if (maxX < 0)
            return null;

        // The rim: untouched pixels up to 3 away from the spot. They judge the match and anchor the colors.
        const int rimWidth = 3;
        var rim = new List<(int X, int Y)>();
        var inside = new List<(int X, int Y)>();
        for (var y = Math.Max(0, minY - rimWidth); y <= Math.Min(height - 1, maxY + rimWidth); y++)
        {
            for (var x = Math.Max(0, minX - rimWidth); x <= Math.Min(width - 1, maxX + rimWidth); x++)
            {
                if (mask[y * width + x])
                    inside.Add((x, y));
                else if (NearMask(x, y))
                    rim.Add((x, y));
            }
        }
        if (rim.Count == 0)
            return null;

        bool NearMask(int x, int y)
        {
            for (var dy = -rimWidth; dy <= rimWidth; dy++)
            {
                for (var dx = -rimWidth; dx <= rimWidth; dx++)
                {
                    int nx = x + dx, ny = y + dy;
                    if (nx >= 0 && ny >= 0 && nx < width && ny < height && mask[ny * width + nx])
                        return true;
                }
            }
            return false;
        }

        var source = FindSource(bgra, width, height, mask, Sample(rim, 300), Sample(inside, 300), inside, (minX, minY, maxX, maxY));

        // The color shift known on the rim (or, with nowhere to copy from, the rim's own colors), spread inward.
        int left = Math.Max(0, minX - rimWidth), top = Math.Max(0, minY - rimWidth);
        int w = Math.Min(width - 1, maxX + rimWidth) - left + 1, h = Math.Min(height - 1, maxY + rimWidth) - top + 1;
        var field = new float[w * h * 4]; // b, g, r, weight
        foreach (var (x, y) in rim)
        {
            int at = ((y - top) * w + x - left) * 4, i = (y * width + x) * 4;
            var from = -1;
            if (source is { } s)
            {
                int sx = x + s.Dx, sy = y + s.Dy;
                if (sx < 0 || sy < 0 || sx >= width || sy >= height || mask[sy * width + sx])
                    continue;
                from = (sy * width + sx) * 4;
            }
            for (var c = 0; c < 3; c++)
                field[at + c] = bgra[i + c] - (from < 0 ? 0 : bgra[from + c]);
            field[at + 3] = 1;
        }
        Spread(field, w, h);

        int pw = maxX - minX + 1, ph = maxY - minY + 1;
        var patch = new byte[pw * ph * 4];
        foreach (var (x, y) in inside)
        {
            int to = ((y - minY) * pw + x - minX) * 4, at = ((y - top) * w + x - left) * 4;
            var from = source is { } s
                ? (Math.Clamp(y + s.Dy, 0, height - 1) * width + Math.Clamp(x + s.Dx, 0, width - 1)) * 4
                : -1;
            for (var c = 0; c < 3; c++)
                patch[to + c] = (byte)Math.Clamp(field[at + c] + (from < 0 ? 0 : bgra[from + c]) + 0.5f, 0, 255);
            patch[to + 3] = 255;
        }
        return new HealPatch(minX, minY, pw, ph, patch);
    }

    private static List<(int X, int Y)> Sample(List<(int X, int Y)> all, int most)
    {
        if (all.Count <= most)
            return all;
        var some = new List<(int, int)>(most);
        for (var i = 0; i < most; i++)
            some.Add(all[(int)((long)i * all.Count / most)]);
        return some;
    }

    /// <summary>The offset whose rim looks most like the spot's own, near ones first among equals.</summary>
    private static (int Dx, int Dy)? FindSource(byte[] bgra, int width, int height, bool[] mask,
        List<(int X, int Y)> rim, List<(int X, int Y)> inside, List<(int X, int Y)> all, (int MinX, int MinY, int MaxX, int MaxY) box)
    {
        double Cost(int dx, int dy, double best)
        {
            if (box.MinX + dx < 0 || box.MinY + dy < 0 || box.MaxX + dx >= width || box.MaxY + dy >= height)
                return double.MaxValue;
            foreach (var (x, y) in inside)
            {
                if (mask[(y + dy) * width + x + dx])
                    return double.MaxValue;
            }
            var cost = 0.02 * (dx * dx + dy * dy) / ((double)width * width + (double)height * height) * rim.Count * 3 * 255;
            foreach (var (x, y) in rim)
            {
                int sx = x + dx, sy = y + dy;
                if (sx < 0 || sy < 0 || sx >= width || sy >= height || mask[sy * width + sx])
                {
                    cost += 3 * 60 * 60;
                    continue;
                }
                int a = (y * width + x) * 4, b = (sy * width + sx) * 4;
                for (var c = 0; c < 3; c++)
                {
                    var d = bgra[a + c] - bgra[b + c];
                    cost += d * d;
                }
                if (cost >= best)
                    return double.MaxValue;
            }
            return cost;
        }

        var bestCost = double.MaxValue;
        (int Dx, int Dy)? found = null;
        void Try(int dx, int dy)
        {
            var cost = Cost(dx, dy, bestCost);
            // The samples can miss a sliver of the spot itself: check all of it before settling on a place.
            if (cost < bestCost && all.TrueForAll(p => !mask[(p.Y + dy) * width + p.X + dx]))
                (bestCost, found) = (cost, (dx, dy));
        }

        int stepX = Math.Max(1, width / 48), stepY = Math.Max(1, height / 48);
        for (var dy = -box.MinY; dy <= height - 1 - box.MaxY; dy += stepY)
        {
            for (var dx = -box.MinX; dx <= width - 1 - box.MaxX; dx += stepX)
                Try(dx, dy);
        }
        // Then closer and closer around the best of the coarse grid.
        while (found is { } f && (stepX > 1 || stepY > 1))
        {
            stepX = Math.Max(1, stepX / 2);
            stepY = Math.Max(1, stepY / 2);
            for (var j = -2; j <= 2; j++)
            {
                for (var i = -2; i <= 2; i++)
                    Try(f.Dx + i * stepX, f.Dy + j * stepY);
            }
        }
        return found;
    }

    /// <summary>
    /// Fills the cells of weight 0 smoothly from the known ones: averaged down to ever smaller grids
    /// until every cell knows something, then blended back up.
    /// </summary>
    private static void Spread(float[] field, int w, int h)
    {
        if (w <= 1 && h <= 1)
            return;
        int hw = (w + 1) / 2, hh = (h + 1) / 2;
        var half = new float[hw * hh * 4];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4, j = (y / 2 * hw + x / 2) * 4;
                if (field[i + 3] <= 0)
                    continue;
                for (var c = 0; c < 3; c++)
                    half[j + c] += field[i + c];
                half[j + 3]++;
            }
        }
        for (var j = 0; j < half.Length; j += 4)
        {
            if (half[j + 3] <= 0)
                continue;
            for (var c = 0; c < 3; c++)
                half[j + c] /= half[j + 3];
            half[j + 3] = 1;
        }
        Spread(half, hw, hh);

        var known = new bool[w * h];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var i = (y * w + x) * 4;
                if (known[y * w + x] = field[i + 3] > 0)
                    continue;
                double fx = Math.Clamp((x + 0.5) / 2 - 0.5, 0, hw - 1), fy = Math.Clamp((y + 0.5) / 2 - 0.5, 0, hh - 1);
                int x0 = (int)fx, y0 = (int)fy, x1 = Math.Min(hw - 1, x0 + 1), y1 = Math.Min(hh - 1, y0 + 1);
                float tx = (float)(fx - x0), ty = (float)(fy - y0);
                for (var c = 0; c < 3; c++)
                {
                    var upper = half[(y0 * hw + x0) * 4 + c] * (1 - tx) + half[(y0 * hw + x1) * 4 + c] * tx;
                    var lower = half[(y1 * hw + x0) * 4 + c] * (1 - tx) + half[(y1 * hw + x1) * 4 + c] * tx;
                    field[i + c] = upper * (1 - ty) + lower * ty;
                }
                field[i + 3] = 1;
            }
        }
        // A few rounds of averaging take the grid's steps out.
        for (var round = 0; round < 6; round++)
        {
            for (var y = 0; y < h; y++)
            {
                for (var x = 0; x < w; x++)
                {
                    if (known[y * w + x])
                        continue;
                    int i = (y * w + x) * 4;
                    int l = (y * w + Math.Max(0, x - 1)) * 4, r = (y * w + Math.Min(w - 1, x + 1)) * 4;
                    int u = (Math.Max(0, y - 1) * w + x) * 4, d = (Math.Min(h - 1, y + 1) * w + x) * 4;
                    for (var c = 0; c < 3; c++)
                        field[i + c] = (field[l + c] + field[r + c] + field[u + c] + field[d + c]) / 4;
                }
            }
        }
    }
}
