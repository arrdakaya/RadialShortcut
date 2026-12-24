using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RadialShortcut.Core;

namespace RadialShortcut.App.Tools;

/// <summary>
/// Turning an edit into a picture. First the pixels are developed (repairs, color), on any thread; then
/// they are composed with the turn, the crop and the layers. The window draws with the same code as
/// saving does, so what is seen is what is saved.
/// </summary>
internal sealed partial class ImageEditWindow
{
    /// <summary>Everything that decides the result, so the other pictures of a batch get the same.</summary>
    internal sealed record Edit(ImageTurn Turn, CropArea? Crop, double Ratio, double ScaleX, double ScaleY, int LongSide, Format Format, int Quality)
    {
        public PhotoAdjust Adjust { get; init; }

        /// <summary>Bottom to top.</summary>
        public IReadOnlyList<ImageLayer> Layers { get; init; } = [];

        /// <summary>Repairs, in the order made. Only for the picture they were made on.</summary>
        public IReadOnlyList<HealPatch> Patches { get; init; } = [];

        /// <summary>The picture with its background removed, in place of the file's. Only for the first picture.</summary>
        public BitmapSource? Cutout { get; init; }

        /// <summary>The color behind a see-through picture.</summary>
        public Color? Backdrop { get; init; }

        /// <summary>The size of the picture the layers were placed on; another picture gets them at the matching places.</summary>
        public Size PlacedOn { get; init; }
    }

    /// <summary>One picture through the whole edit.</summary>
    /// <param name="first">The picture the edit was made on; the others of a batch adapt the crop and layers to their shape.</param>
    internal static BitmapSource Render(BitmapSource image, Edit edit, bool first) =>
        Compose(Develop(image, edit, first).Image, edit, first);

    /// <summary>The picture's pixels with the repairs and colors of the edit, at its own size or a smaller copy's.</summary>
    /// <param name="patchScale">The size of this copy compared with the picture the repairs were made on.</param>
    internal static (BitmapSource Image, byte[]? Pixels) Develop(BitmapSource image, Edit edit, bool first, double patchScaleX = 1, double patchScaleY = 1, bool wantPixels = false)
    {
        if (first && patchScaleX == 1 && patchScaleY == 1 && edit.Cutout is { } cutout)
            image = cutout;
        var patches = first ? edit.Patches : [];
        if (edit.Adjust.KeepsPixels && patches.Count == 0 && !wantPixels)
            return (image, null);
        int w = image.PixelWidth, h = image.PixelHeight;
        var pixels = Bgra(image, new Int32Rect(0, 0, w, h));
        if (edit.Adjust.KeepsPixels && patches.Count == 0)
            return (image, pixels);
        foreach (var patch in patches)
            patch.PutInto(pixels, w, h, patchScaleX, patchScaleY);
        edit.Adjust.Apply(pixels, w, h);
        var result = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
        result.Freeze();
        return (result, pixels);
    }

    private static byte[] Bgra(BitmapSource image, Int32Rect part)
    {
        BitmapSource bgra = image.Format == PixelFormats.Bgra32 ? image : new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        var pixels = new byte[part.Width * part.Height * 4];
        bgra.CopyPixels(part, pixels, part.Width * 4, 0);
        return pixels;
    }

    /// <summary>The developed picture turned, cropped and scaled in a single draw, with the layers on it.</summary>
    internal static BitmapSource Compose(BitmapSource developed, Edit edit, bool first)
    {
        double sw = developed.PixelWidth, sh = developed.PixelHeight;
        var size = edit.Turn.Straightened(sw, sh);
        var crop = edit.Crop;
        // Another picture of the batch: a fixed shape is kept by fitting the same crop to its shape.
        // "Original" (negative) means each picture's own shape.
        if (!first && crop is { } c && edit.Ratio != 0)
            crop = CropMath.Fit(c, edit.Ratio < 0 ? size.W / size.H : edit.Ratio, size.W / size.H);
        if (!first && edit.Layers.Count > 0 && edit.PlacedOn is { Width: > 0, Height: > 0 } placed)
            edit = edit with { Layers = [.. edit.Layers.Select(l => Moved(l, placed, new Size(sw, sh)))] };
        var cropPx = CropPixels(size, crop);
        var output = OutputSize(cropPx, edit);
        if (TooBig(output))
            throw new InvalidOperationException(T("sonuç çok büyük olurdu.", "the result would be too big."));
        var kept = new Rect((crop?.X ?? 0) * size.W, (crop?.Y ?? 0) * size.H, cropPx.W, cropPx.H);

        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen())
        {
            var m = Matrix.Identity;
            m.Translate(-kept.X, -kept.Y);
            m.Scale(output.W / cropPx.W, output.H / cropPx.H);
            dc.PushTransform(new MatrixTransform(m));
            DrawScene(dc, developed, new Size(sw, sh), edit, kept, Mosaic(developed, new Size(sw, sh), edit));
        }
        var target = new RenderTargetBitmap(output.W, output.H, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        target.Freeze();
        return target;
    }

    /// <summary>From the picture's own pixels to the turned and straightened picture's.</summary>
    internal static Matrix TurnMatrix(ImageTurn turn, Size source)
    {
        var (w, h) = turn.Straightened(source.Width, source.Height);
        var m = Matrix.Identity;
        m.Translate(-source.Width / 2, -source.Height / 2);
        m.Scale(turn.FlipX ? -1 : 1, turn.FlipY ? -1 : 1);
        m.Rotate((turn.Quarters % 4 + 4) % 4 * 90 + turn.Angle);
        m.Translate(w / 2, h / 2);
        return m;
    }

    /// <summary>A layer for a picture of another size: its middle at the same share of the way across, sized to match.</summary>
    private static ImageLayer Moved(ImageLayer layer, Size from, Size to)
    {
        var bounds = layer.Bounds;
        if (bounds.IsEmpty)
            return layer;
        var middle = layer.ToSource.Transform(new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2));
        double kx = to.Width / from.Width, ky = to.Height / from.Height, k = Math.Min(kx, ky);
        var m = layer.ToSource;
        m.Translate(-middle.X, -middle.Y);
        m.Scale(k, k);
        m.Translate(middle.X * kx, middle.Y * ky);
        return layer with { ToSource = m };
    }

    /// <summary>The whole picture in big blocks, for the mosaic layers to show a part of; null when there are none.</summary>
    private static BitmapSource? Mosaic(BitmapSource developed, Size source, Edit edit)
    {
        if (!edit.Layers.Any(l => l is { Kind: LayerKind.Mosaic, Visible: true }))
            return null;
        // Counted from the full size, so a smaller preview shows the same blocks.
        var block = Math.Max(6, Math.Max(source.Width, source.Height) / 90);
        return ImageIO.Resize(developed, Math.Max(1, (int)Math.Round(source.Width / block)), Math.Max(1, (int)Math.Round(source.Height / block)));
    }

    /// <summary>
    /// The picture and everything on it, in pixels of the turned picture.
    /// </summary>
    /// <param name="source">The picture's full size; the developed copy may be smaller.</param>
    /// <param name="kept">The part that is kept: the vignette is centered on it.</param>
    private static void DrawScene(DrawingContext dc, BitmapSource developed, Size source, Edit edit, Rect kept, BitmapSource? mosaic)
    {
        var turn = TurnMatrix(edit.Turn, source);
        var all = new Rect(source);
        if (edit.Backdrop is { } color)
            dc.DrawRectangle(new SolidColorBrush(color), null, kept);

        dc.PushTransform(new MatrixTransform(turn));
        dc.DrawImage(developed, all);
        dc.Pop();

        if (edit.Adjust.Vignette > 0)
        {
            // Only over the picture itself, not over what is see-through around a cutout.
            var cut = edit.Backdrop is null;
            if (cut)
                dc.PushOpacityMask(new ImageBrush(developed) { ViewportUnits = BrushMappingMode.Absolute, Viewport = all, Stretch = Stretch.Fill, Transform = new MatrixTransform(turn) });
            dc.DrawRectangle(VignetteBrush(edit.Adjust.Vignette), null, kept);
            if (cut)
                dc.Pop();
        }

        foreach (var layer in edit.Layers)
        {
            if (!layer.Visible || layer.Opacity <= 0)
                continue;
            var place = layer.ToSource * turn;
            dc.PushOpacity(layer.Opacity);
            if (layer.Kind == LayerKind.Mosaic)
            {
                if (mosaic is not null)
                {
                    var blocks = new DrawingGroup();
                    RenderOptions.SetBitmapScalingMode(blocks, BitmapScalingMode.NearestNeighbor);
                    blocks.Children.Add(new ImageDrawing(mosaic, all));
                    dc.PushClip(new RectangleGeometry(layer.Area) { Transform = new MatrixTransform(place) });
                    dc.PushTransform(new MatrixTransform(turn));
                    dc.DrawDrawing(blocks);
                    dc.Pop();
                    dc.Pop();
                }
            }
            else
            {
                dc.PushTransform(new MatrixTransform(place));
                dc.DrawDrawing(layer.Drawing);
                dc.Pop();
            }
            dc.Pop();
        }
    }

    private static Brush VignetteBrush(double amount)
    {
        var brush = new RadialGradientBrush { RadiusX = 0.75, RadiusY = 0.75 };
        for (var i = 0; i <= 8; i++)
        {
            var t = Math.Clamp((i / 8.0 - 0.4) / 0.6, 0, 1);
            brush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(amount / 100 * 235 * t * t * (3 - 2 * t)), 0, 0, 0), i / 8.0));
        }
        brush.Freeze();
        return brush;
    }

    private static (double W, double H) CropPixels((double W, double H) size, CropArea? crop) =>
        crop is { } c ? (Math.Max(1, c.Width * size.W), Math.Max(1, c.Height * size.H)) : (Math.Max(1, size.W), Math.Max(1, size.H));

    private static (int W, int H) OutputSize((double W, double H) crop, Edit edit)
    {
        double kx = edit.ScaleX, ky = edit.ScaleY;
        if (edit.LongSide > 0)
            kx = ky = edit.LongSide / Math.Max(crop.W, crop.H);
        return (Math.Max(1, (int)Math.Round(crop.W * kx)), Math.Max(1, (int)Math.Round(crop.H * ky)));
    }

    private static bool TooBig((int W, int H) size) => size.W > MaxSide || size.H > MaxSide || (long)size.W * size.H > MaxPixels;
}
