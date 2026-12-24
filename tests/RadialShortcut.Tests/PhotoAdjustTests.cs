using RadialShortcut.Core;

namespace RadialShortcut.Tests;

public class PhotoAdjustTests
{
    private static byte[] Filled(int w, int h, Func<int, int, (byte R, byte G, byte B)> color)
    {
        var px = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var (r, g, b) = color(x, y);
                var i = (y * w + x) * 4;
                (px[i], px[i + 1], px[i + 2], px[i + 3]) = (b, g, r, 255);
            }
        return px;
    }

    [Fact]
    public void NothingSetChangesNothing()
    {
        var px = Filled(16, 8, (x, y) => ((byte)(x * 16), (byte)(y * 30), 90));
        var before = px.ToArray();
        new PhotoAdjust(Vignette: 50).Apply(px, 16, 8);
        Assert.Equal(before, px);
        for (var i = 0; i <= 10; i++)
            Assert.Equal(i / 10.0, new PhotoAdjust().Tone(i / 10.0), 9);
    }

    [Theory]
    [InlineData(100, 100, 100, 100)]
    [InlineData(-100, -100, -100, -100)]
    [InlineData(0, 0, 100, -100)]
    [InlineData(-100, 100, -100, 100)]
    public void ToneNeverTurnsBack(double brightness, double contrast, double highlights, double shadows)
    {
        var adjust = new PhotoAdjust(brightness, contrast, highlights, shadows);
        var last = -1.0;
        for (var i = 0; i <= 255; i++)
        {
            var v = adjust.Tone(i / 255.0);
            Assert.True(v >= last - 1e-9 && v <= 1, $"at {i}");
            last = v;
        }
    }

    [Fact]
    public void NoSaturationIsGrayAndWarmthTintsIt()
    {
        var px = Filled(4, 4, (_, _) => (200, 80, 40));
        new PhotoAdjust(Saturation: -100).Apply(px, 4, 4);
        Assert.True(Math.Abs(px[0] - px[2]) <= 1 && Math.Abs(px[0] - px[1]) <= 1);
        new PhotoAdjust(Temperature: 60).Apply(px, 4, 4);
        Assert.True(px[2] > px[1] && px[1] > px[0]);
        Assert.Equal(255, px[3]);
    }

    [Fact]
    public void SharpnessWidensAnEdgeButLeavesFlatAreas()
    {
        var px = Filled(40, 20, (x, _) => x < 20 ? ((byte)80, (byte)80, (byte)80) : ((byte)160, (byte)160, (byte)160));
        new PhotoAdjust(Sharpness: 100).Apply(px, 40, 20);
        int At(int x) => px[(10 * 40 + x) * 4];
        Assert.True(At(19) < 80 && At(20) > 160);
        Assert.InRange(At(5), 79, 81);
        Assert.InRange(At(35), 159, 161);
    }

    [Fact]
    public void AutoBrightensTheDarkAndSparesTheGood()
    {
        var dark = PhotoAdjust.Auto(Filled(64, 4, (x, _) => ((byte)x, (byte)x, (byte)x)));
        Assert.True(dark.Brightness > 20 && dark.Contrast > 20);
        var good = PhotoAdjust.Auto(Filled(256, 4, (x, _) => ((byte)x, (byte)x, (byte)x)));
        Assert.InRange(good.Brightness, -5, 5);
        Assert.InRange(good.Contrast, 0, 2);
    }

    [Fact]
    public void HealingRemovesASpotWithoutASeam()
    {
        // A slope of color with a black blot on it.
        const int w = 120, h = 90;
        (byte, byte, byte) Clean(int x, int y) => ((byte)(60 + x), (byte)(90 + y), 120);
        bool Blot(int x, int y) => (x - 60) * (x - 60) + (y - 40) * (y - 40) < 64;
        var px = Filled(w, h, (x, y) => Blot(x, y) ? ((byte)0, (byte)0, (byte)0) : Clean(x, y));
        var mask = Healing.StrokeMask([(60.5, 40.5)], 11, w, h);
        var patch = Healing.Heal(px, w, h, mask);
        Assert.NotNull(patch);
        patch!.PutInto(px, w, h);
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var (r, g, b) = Clean(x, y);
                var i = (y * w + x) * 4;
                Assert.True(Math.Abs(px[i + 2] - r) < 8 && Math.Abs(px[i + 1] - g) < 8 && Math.Abs(px[i] - b) < 8, $"{x},{y}: {px[i + 2]},{px[i + 1]},{px[i]}");
            }
    }

    [Fact]
    public void HealingNeedsSomethingAroundTheSpot()
    {
        var px = Filled(10, 10, (_, _) => (1, 2, 3));
        Assert.Null(Healing.Heal(px, 10, 10, new bool[100]));
        Assert.Null(Healing.Heal(px, 10, 10, Enumerable.Repeat(true, 100).ToArray()));
        // Too big to copy from elsewhere: the rim's colors fill it.
        var mask = Healing.StrokeMask([(5, 5)], 4, 10, 10);
        var patch = Healing.Heal(px, 10, 10, mask);
        Assert.NotNull(patch);
        Assert.Contains(patch!.Bgra.Chunk(4), p => p is [3, 2, 1, 255]);
    }
}
