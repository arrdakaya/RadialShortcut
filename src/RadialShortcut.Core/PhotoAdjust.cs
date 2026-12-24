namespace RadialShortcut.Core;

/// <summary>
/// The photo sliders, each from -100 to 100 with 0 leaving the picture alone; sharpness and vignette
/// only go up from 0. The vignette is not applied here: it follows the crop, not the pixels, so
/// whoever draws the picture draws it.
/// </summary>
public readonly record struct PhotoAdjust(
    double Brightness = 0, double Contrast = 0, double Highlights = 0, double Shadows = 0,
    double Temperature = 0, double Tint = 0, double Saturation = 0, double Vibrance = 0,
    double Sharpness = 0, double Vignette = 0)
{
    /// <summary>True when the pixels stay as they are (a vignette alone does not touch them).</summary>
    public bool KeepsPixels => (this with { Vignette = 0 }) == default;

    /// <summary>The tone sliders as one curve, from 0..1 to 0..1. It never turns back on itself.</summary>
    public double Tone(double v)
    {
        v = Math.Clamp(v, 0, 1);
        if (Brightness != 0)
            v = Math.Pow(v, Math.Pow(2, -Brightness / 100));
        if (Shadows != 0)
            v += Shadows / 100 * 0.14 * 6.75 * v * (1 - v) * (1 - v);
        if (Highlights != 0)
            v += Highlights / 100 * 0.14 * 6.75 * v * v * (1 - v);
        if (Contrast > 0)
            v += Contrast / 100 * (Smooth(Smooth(v)) - v);
        else if (Contrast < 0)
            v += -Contrast / 100 * 0.7 * (0.5 - v);
        return Math.Clamp(v, 0, 1);
    }

    private static double Smooth(double v) => v * v * (3 - 2 * v);

    /// <summary>Changes the pixels in place: straight (not premultiplied) BGRA, rows packed. Alpha is kept.</summary>
    public void Apply(byte[] bgra, int width, int height)
    {
        if (KeepsPixels)
            return;
        if (Sharpness > 0)
            Sharpen(bgra, width, height, Sharpness / 100 * 1.6);

        var tone = new float[256];
        for (var i = 0; i < 256; i++)
            tone[i] = (float)(Tone(i / 255.0) * 255);
        var saturation = (float)(1 + Saturation / 100);
        var vibrance = (float)(Vibrance / 100);
        var red = (float)(1 + 0.25 * Temperature / 100 + 0.06 * Tint / 100);
        var green = (float)(1 - 0.16 * Tint / 100);
        var blue = (float)(1 - 0.25 * Temperature / 100 + 0.06 * Tint / 100);

        Parallel.For(0, height, y =>
        {
            var end = (y + 1) * width * 4;
            for (var i = y * width * 4; i < end; i += 4)
            {
                float b = tone[bgra[i]], g = tone[bgra[i + 1]], r = tone[bgra[i + 2]];
                var luma = 0.114f * b + 0.587f * g + 0.299f * r;
                // Vibrance goes easy on colors that are strong already.
                var chroma = (Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b))) / 255f;
                var f = Math.Max(0, saturation + vibrance * (1 - chroma));
                bgra[i] = Byte((luma + (b - luma) * f) * blue);
                bgra[i + 1] = Byte((luma + (g - luma) * f) * green);
                bgra[i + 2] = Byte((luma + (r - luma) * f) * red);
            }
        });
    }

    private static byte Byte(float v) => v <= 0 ? (byte)0 : v >= 255 ? (byte)255 : (byte)(v + 0.5f);

    /// <summary>
    /// Unsharp mask on the brightness only, so edges get no color fringes. The radius follows the
    /// picture's size: a small preview and the full picture look alike.
    /// </summary>
    private static void Sharpen(byte[] bgra, int width, int height, double amount)
    {
        var radius = Math.Max(1, (int)Math.Round(Math.Max(width, height) / 1600.0));
        var luma = new byte[width * height];
        Parallel.For(0, height, y =>
        {
            for (int p = y * width, i = p * 4, end = p + width; p < end; p++, i += 4)
                luma[p] = (byte)((29 * bgra[i] + 150 * bgra[i + 1] + 77 * bgra[i + 2]) >> 8);
        });
        var blurred = new byte[luma.Length];
        BlurRows(luma, blurred, width, height, radius);
        var smooth = new byte[luma.Length];
        BlurColumns(blurred, smooth, width, height, radius);
        var k = (float)amount;
        Parallel.For(0, height, y =>
        {
            for (int p = y * width, i = p * 4, end = p + width; p < end; p++, i += 4)
            {
                var d = (luma[p] - smooth[p]) * k;
                bgra[i] = Byte(bgra[i] + d);
                bgra[i + 1] = Byte(bgra[i + 1] + d);
                bgra[i + 2] = Byte(bgra[i + 2] + d);
            }
        });
    }

    private static void BlurRows(byte[] from, byte[] to, int width, int height, int radius) => Parallel.For(0, height, y =>
    {
        int row = y * width, n = 2 * radius + 1, sum = 0;
        for (var x = -radius; x <= radius; x++)
            sum += from[row + Math.Clamp(x, 0, width - 1)];
        for (var x = 0; x < width; x++)
        {
            to[row + x] = (byte)((sum + radius) / n);
            sum += from[row + Math.Min(width - 1, x + radius + 1)] - from[row + Math.Max(0, x - radius)];
        }
    });

    private static void BlurColumns(byte[] from, byte[] to, int width, int height, int radius)
    {
        // Strips of columns: each walks down the rows in memory order.
        const int strip = 256;
        Parallel.For(0, (width + strip - 1) / strip, s =>
        {
            int left = s * strip, count = Math.Min(strip, width - left), n = 2 * radius + 1;
            var sums = new int[count];
            for (var y = -radius; y <= radius; y++)
            {
                var row = Math.Clamp(y, 0, height - 1) * width + left;
                for (var x = 0; x < count; x++)
                    sums[x] += from[row + x];
            }
            for (var y = 0; y < height; y++)
            {
                var row = y * width + left;
                var enter = Math.Min(height - 1, y + radius + 1) * width + left;
                var leave = Math.Max(0, y - radius) * width + left;
                for (var x = 0; x < count; x++)
                {
                    to[row + x] = (byte)((sums[x] + radius) / n);
                    sums[x] += from[enter + x] - from[leave + x];
                }
            }
        });
    }

    /// <summary>How many pixels have each value: [0] red, [1] green, [2] blue, [3] brightness. See-through pixels don't count.</summary>
    public static int[][] Histogram(byte[] bgra)
    {
        int[][] counts = [new int[256], new int[256], new int[256], new int[256]];
        var step = Math.Max(1, bgra.Length / 4 / 400_000) * 4;
        for (var i = 0; i + 3 < bgra.Length; i += step)
        {
            if (bgra[i + 3] < 8)
                continue;
            counts[0][bgra[i + 2]]++;
            counts[1][bgra[i + 1]]++;
            counts[2][bgra[i]]++;
            counts[3][(29 * bgra[i] + 150 * bgra[i + 1] + 77 * bgra[i + 2]) >> 8]++;
        }
        return counts;
    }

    /// <summary>
    /// The "Auto" button: brings the middle of the picture toward mid-gray, adds contrast when the
    /// tones are bunched together, and a touch of color.
    /// </summary>
    public static PhotoAdjust Auto(byte[] bgra)
    {
        var luma = Histogram(bgra)[3];
        var total = luma.Sum();
        if (total == 0)
            return default;
        double At(double share)
        {
            long seen = 0;
            for (var i = 0; i < 256; i++)
            {
                seen += luma[i];
                if (seen >= share * total)
                    return i / 255.0;
            }
            return 1;
        }
        double low = At(0.01), middle = Math.Clamp(At(0.5), 0.02, 0.98), high = At(0.99);
        // The brightness whose curve takes the middle to 0.5, only part of the way: a night stays a night.
        var brightness = -100 * Math.Log2(Math.Log(0.5) / Math.Log(middle)) * 0.5;
        return new PhotoAdjust(
            Brightness: Math.Round(Math.Clamp(brightness, -35, 45)),
            Contrast: Math.Round(Math.Clamp((0.92 - (high - low)) * 80, 0, 45)),
            Vibrance: 15);
    }
}
