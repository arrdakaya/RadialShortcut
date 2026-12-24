using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using RadialShortcut.App.Tools;
using RadialShortcut.Core;
using Edit = RadialShortcut.App.Tools.ImageEditWindow.Edit;
using Format = RadialShortcut.App.Tools.ImageEditWindow.Format;

namespace RadialShortcut.App.Tests;

public class ImageEditRenderTests
{
    /// <summary>40×20: the left half red, the right half blue.</summary>
    private static BitmapSource Halves()
    {
        const int w = 40, h = 20;
        var pixels = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var i = (y * w + x) * 4;
                pixels[i + (x < w / 2 ? 2 : 0)] = 255; // BGRA
                pixels[i + 3] = 255;
            }
        var image = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
        image.Freeze();
        return image;
    }

    private static Color At(BitmapSource image, int x, int y)
    {
        var px = new byte[4];
        new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0).CopyPixels(new System.Windows.Int32Rect(x, y, 1, 1), px, 4, 0);
        return Color.FromRgb(px[2], px[1], px[0]);
    }

    private static bool Red(Color c) => c.R > 200 && c.B < 60;

    private static bool Blue(Color c) => c.B > 200 && c.R < 60;

    private static Edit Plain => new(default, null, 0, 1, 1, 0, Format.Png, 90);

    private static void OnSta(Action body)
    {
        Exception? failure = null;
        var thread = new Thread(() => { try { body(); } catch (Exception e) { failure = e; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null)
            throw failure;
    }

    [Fact]
    public void Untouched_keeps_size_and_sides() => OnSta(() =>
    {
        var result = ImageEditWindow.Render(Halves(), Plain, first: true);
        Assert.Equal((40, 20), (result.PixelWidth, result.PixelHeight));
        Assert.True(Red(At(result, 5, 10)));
        Assert.True(Blue(At(result, 35, 10)));
    });

    [Fact]
    public void Turning_right_puts_the_left_side_on_top() => OnSta(() =>
    {
        var result = ImageEditWindow.Render(Halves(), Plain with { Turn = new ImageTurn().TurnedRight() }, first: true);
        Assert.Equal((20, 40), (result.PixelWidth, result.PixelHeight));
        Assert.True(Red(At(result, 10, 5)));
        Assert.True(Blue(At(result, 10, 35)));
    });

    [Fact]
    public void Mirroring_swaps_the_sides() => OnSta(() =>
    {
        var result = ImageEditWindow.Render(Halves(), Plain with { Turn = new ImageTurn().MirroredOnScreen() }, first: true);
        Assert.True(Blue(At(result, 5, 10)));
        Assert.True(Red(At(result, 35, 10)));
    });

    [Fact]
    public void Crop_and_scale_keep_only_the_chosen_part() => OnSta(() =>
    {
        var edit = Plain with { Crop = new CropArea(0.5, 0, 0.5, 1), ScaleX = 0.5, ScaleY = 0.5 };
        var result = ImageEditWindow.Render(Halves(), edit, first: true);
        Assert.Equal((10, 10), (result.PixelWidth, result.PixelHeight));
        Assert.True(Blue(At(result, 0, 5)));
        Assert.True(Blue(At(result, 9, 5)));
    });

    [Fact]
    public void Long_side_preset_sets_the_longest_edge() => OnSta(() =>
    {
        var result = ImageEditWindow.Render(Halves(), Plain with { LongSide = 10 }, first: true);
        Assert.Equal((10, 5), (result.PixelWidth, result.PixelHeight));
    });

    [Fact]
    public void Original_ratio_follows_each_picture_of_a_batch() => OnSta(() =>
    {
        // The crop was drawn as a square on another picture; this 2:1 one keeps its own shape.
        var edit = Plain with { Crop = new CropArea(0.25, 0, 0.5, 1), Ratio = -1 };
        var result = ImageEditWindow.Render(Halves(), edit, first: false);
        Assert.Equal(2.0, (double)result.PixelWidth / result.PixelHeight, 1);
    });

    private static ImageLayer Filled(Rect area) => new(LayerKind.Box, Matrix.Identity) { Area = area, Filled = true, Color = Colors.Lime };

    private static bool Green(Color c) => c.G > 200 && c.R < 60 && c.B < 60;

    [Fact]
    public void Layers_stay_on_their_spot_when_the_picture_turns() => OnSta(() =>
    {
        var edit = Plain with { Layers = [Filled(new Rect(0, 0, 10, 10))] };
        Assert.True(Green(At(ImageEditWindow.Render(Halves(), edit, first: true), 5, 5)));
        // Top left goes to the top right with a turn to the right.
        var turned = ImageEditWindow.Render(Halves(), edit with { Turn = new ImageTurn().TurnedRight() }, first: true);
        Assert.True(Green(At(turned, 15, 5)));
        Assert.True(Red(At(turned, 5, 5)));
    });

    [Fact]
    public void Hidden_layers_are_not_saved() => OnSta(() =>
    {
        var edit = Plain with { Layers = [Filled(new Rect(0, 0, 10, 10)) with { Visible = false }] };
        Assert.True(Red(At(ImageEditWindow.Render(Halves(), edit, first: true), 5, 5)));
    });

    [Fact]
    public void Layers_go_to_the_matching_place_on_another_picture() => OnSta(() =>
    {
        // Placed at the bottom right of a picture twice this size.
        var edit = Plain with { Layers = [Filled(new Rect(60, 20, 20, 20))], PlacedOn = new Size(80, 40) };
        var result = ImageEditWindow.Render(Halves(), edit, first: false);
        Assert.True(Green(At(result, 35, 15)));
        Assert.True(Blue(At(result, 35, 5)));
        Assert.True(Blue(At(result, 25, 15)));
    });

    [Fact]
    public void Mosaic_hides_what_is_under_it_and_nothing_else() => OnSta(() =>
    {
        var edit = Plain with { Layers = [new ImageLayer(LayerKind.Mosaic, Matrix.Identity) { Area = new Rect(14, 0, 12, 20) }] };
        var result = ImageEditWindow.Render(Halves(), edit, first: true);
        Assert.True(Red(At(result, 5, 10)));
        Assert.True(Blue(At(result, 35, 10)));
        var middle = At(result, 20, 10);
        Assert.True(middle.R > 20 && middle.B > 20, middle.ToString());
    });

    [Fact]
    public void Colors_change_every_picture_but_repairs_only_the_first() => OnSta(() =>
    {
        var edit = Plain with { Adjust = new PhotoAdjust(Saturation: -100), Patches = [new HealPatch(0, 0, 1, 1, [255, 255, 255, 255])] };
        var first = ImageEditWindow.Render(Halves(), edit, first: true);
        var other = ImageEditWindow.Render(Halves(), edit, first: false);
        Assert.True(At(first, 0, 0).R > 240);
        Assert.True(At(other, 0, 0).R < 120);
        var gray = At(other, 5, 10);
        Assert.True(Math.Abs(gray.R - gray.B) <= 1);
    });

    [Fact]
    public void Backdrop_fills_a_cutout() => OnSta(() =>
    {
        var clear = BitmapSource.Create(40, 20, 96, 96, PixelFormats.Bgra32, null, new byte[40 * 20 * 4], 160);
        clear.Freeze();
        var result = ImageEditWindow.Render(Halves(), Plain with { Cutout = clear, Backdrop = Colors.Lime }, first: true);
        Assert.True(Green(At(result, 20, 10)));
    });

    [Fact]
    public void Color_codes_survive_the_round_trip()
    {
        foreach (var c in new[] { Colors.Red, Colors.White, Colors.Black, Color.FromRgb(12, 200, 99), Color.FromRgb(140, 36, 170) })
        {
            var (h, s, v) = ImageEditWindow.ToHsv(c);
            Assert.Equal(c, ImageEditWindow.FromHsv(h, s, v));
        }
    }

    private static void InWindow(Action<ImageEditWindow> body) => OnSta(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var window = new ImageEditWindow(["test.png"], ImageIO.Resize(Halves(), 400, 200)) { ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -6000 };
        window.Show();
        Settle();
        body(window);
        // Back to the start, or closing would ask about the changes.
        for (var i = 0; i < 50; i++)
            window.Undo();
        window.Close();
        Settle();
    });

    private static void Settle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);

    private static void Drag(ImageEditWindow window, Point from, Point to)
    {
        window.Press(window.ScreenPoint(from));
        window.DragTo(window.ScreenPoint(to));
        window.EndDrag();
    }

    [Fact]
    public void Drawing_moving_and_undoing_a_box() => InWindow(window =>
    {
        window.PickTool(EditorTool.Box);
        Drag(window, new Point(100, 50), new Point(200, 100));
        var box = Assert.Single(window.Current.Layers);
        Assert.Equal(100, box.Area.X, 3);
        Assert.Equal(50, box.Area.Height, 3);

        window.PickTool(EditorTool.Move);
        Drag(window, new Point(150, 75), new Point(180, 95));
        var moved = window.Current.Layers[0].ToSource;
        Assert.Equal(30, moved.OffsetX, 3);
        Assert.Equal(20, moved.OffsetY, 3);

        // Its bottom right corner, stroke included, dragged away from the opposite one: twice as big.
        var bounds = window.Current.Layers[0].Bounds;
        bounds.Offset(30, 20);
        Drag(window, bounds.BottomRight, bounds.BottomRight + (bounds.BottomRight - bounds.TopLeft));
        Assert.Equal(2, window.Current.Layers[0].ToSource.M11, 3);

        window.Undo();
        window.Undo();
        Assert.Equal(0, window.Current.Layers[0].ToSource.OffsetX, 3);
        window.Undo();
        Assert.Empty(window.Current.Layers);
        window.Redo();
        Assert.Single(window.Current.Layers);
    });

    [Fact]
    public void A_slider_on_the_move_is_one_undo_step() => InWindow(window =>
    {
        for (var i = 1; i <= 20; i++)
            window.Change(window.Current with { Adjust = new PhotoAdjust(Brightness: i) }, "Brightness");
        window.Undo();
        Assert.Equal(default, window.Current.Adjust);
    });

    [Fact]
    public void Cropping_with_the_mouse_keeps_the_drawn_area() => InWindow(window =>
    {
        window.PickTool(EditorTool.Crop);
        Drag(window, new Point(100, 50), new Point(300, 150));
        var crop = window.Current.Crop!.Value;
        Assert.Equal(0.25, crop.X, 3);
        Assert.Equal(0.5, crop.Width, 3);
        window.Undo();
        Assert.Null(window.Current.Crop);
    });

    [Fact]
    public void Numbers_go_on_after_the_highest() => InWindow(window =>
    {
        window.PickTool(EditorTool.Number);
        window.Press(window.ScreenPoint(new Point(50, 50)));
        window.Press(window.ScreenPoint(new Point(120, 50)));
        window.Change(window.Current with { Layers = [window.Current.Layers[1]] });
        window.Press(window.ScreenPoint(new Point(200, 50)));
        Assert.Equal(["2", "3"], window.Current.Layers.Select(l => l.Text));
    });

    [Fact]
    public void Showing_a_layers_settings_does_not_change_it() => InWindow(window =>
    {
        var layer = new ImageLayer(LayerKind.Text, Matrix.Identity) { Text = "abc", Size = 5000, Area = new Rect(10, 10, 0, 0) };
        window.AddLayer(layer);
        window.PickTool(EditorTool.Move);
        var middle = new Point(layer.Bounds.X + 40, layer.Bounds.Y + 40);
        window.Press(window.ScreenPoint(middle), clicks: 2); // opens it for writing
        window.PickTool(EditorTool.Move);
        Assert.Equal(5000, window.Current.Layers[0].Size);
    });

    [Fact]
    public void A_copied_picture_without_alpha_is_visible() => OnSta(() =>
    {
        var bare = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 0, 0, 255, 0 }, 4);
        Assert.True(Red(At(ImageEditWindow.Visible(bare), 0, 0)));
        Assert.False(ImageIO.HasAlpha(ImageEditWindow.Visible(bare)));
    });

    [Theory]
    [InlineData("a.png", false, ".png")]
    [InlineData("a.png", true, ".jpg")]
    [InlineData("a.bmp", false, ".bmp")]
    public void Saving_writes_a_new_file_and_leaves_the_original(string name, bool jpg, string extension) => OnSta(() =>
    {
        SynchronizationContext.SetSynchronizationContext(null);
        var folder = Directory.CreateTempSubdirectory("rs-test-").FullName;
        try
        {
            var input = Path.Combine(folder, name);
            ImageIO.Save(Halves(), input);
            var before = File.ReadAllBytes(input);
            var clear = BitmapSource.Create(40, 20, 96, 96, PixelFormats.Bgra32, null, new byte[40 * 20 * 4], 160);
            clear.Freeze();
            var edit = Plain with { Format = jpg ? Format.Jpg : Format.Same, Cutout = clear, Layers = [Filled(new Rect(0, 0, 10, 20))] };
            var output = Task.Run(() => ImageEditWindow.SaveOneAsync(input, Halves(), edit, true, _ => { }, default)).GetAwaiter().GetResult();
            Assert.Equal(extension, Path.GetExtension(output));
            Assert.Equal(before, File.ReadAllBytes(input));
            var saved = ImageIO.TryLoad(output)!;
            Assert.True(At(saved, 3, 10).G > 200);
            // See-through stays so in PNG and turns white where there is no transparency.
            Assert.Equal(extension == ".png", ImageIO.HasAlpha(saved));
            if (extension != ".png")
                Assert.True(At(saved, 35, 10) is { R: > 240, G: > 240, B: > 240 });
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    });

    [Fact]
    public void Brush_size_keys_work_on_a_tiny_picture() => OnSta(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var window = new ImageEditWindow(["t.png"], ImageIO.Resize(Halves(), 5, 4)) { ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -6000 };
        window.Show();
        Settle();
        window.PickTool(EditorTool.Brush);
        window.StepSize(1);
        window.StepSize(-1);
        window.Close();
        Settle();
    });
}
