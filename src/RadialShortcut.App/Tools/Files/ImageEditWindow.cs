using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RadialShortcut.Core;
using IOPath = System.IO.Path;

namespace RadialShortcut.App.Tools;

/// <summary>
/// The photo editor, laid out like the big ones: tools on the left, the chosen tool's options on top,
/// colors, layers and output on the right, the picture in the middle to zoom and pan. Crop, turn and
/// straighten; light and color sliders and filters; a healing brush; brushes, shapes, text, mosaic and
/// other pictures as layers that can be changed any time; every step can be undone. The file itself is
/// never touched, saving makes a new one. With several pictures the first is shown and the same edit
/// goes to all of them.
/// This part holds the edit, its history, the keyboard and saving; the others the canvas, the panels
/// and the rendering.
/// </summary>
internal sealed partial class ImageEditWindow : Window
{
    private static readonly (string Label, double Ratio)[] Ratios =
    [
        (T("Serbest", "Free"), 0), (T("Orijinal", "Original"), -1), ("1:1", 1), ("4:3", 4.0 / 3), ("3:4", 3.0 / 4),
        ("3:2", 3.0 / 2), ("2:3", 2.0 / 3), ("16:9", 16.0 / 9), ("9:16", 9.0 / 16), ("4:5", 4.0 / 5), ("5:4", 5.0 / 4),
    ];

    private static readonly (string Label, int Percent, int LongSide)[] SizePresets =
    [
        ("%25", 25, 0), ("%50", 50, 0), ("%75", 75, 0), ("%100", 100, 0),
        ("3840", 0, 3840), ("1920", 0, 1920), ("1280", 0, 1280), ("800", 0, 800),
    ];

    /// <summary>Past this the bitmap to draw into would not fit in memory comfortably.</summary>
    private const int MaxSide = 16384;
    private const long MaxPixels = 120_000_000;
    private const int MostUndo = 200;

    internal enum Format { Same, Png, Jpg, Webp }

    internal static readonly Edit Untouched = new(default, null, 0, 1, 1, 0, Format.Same, 90);

    private readonly List<string> _files;
    private readonly BitmapSource _image;
    private readonly BitmapSource _preview;
    private readonly bool _seeThrough;

    private Edit _doc = Untouched;
    private readonly List<Edit> _undo = [];
    private readonly List<Edit> _redo = [];
    private string? _changeKey;
    private DateTime _changeTime;
    private Guid? _selected;
    private bool _quiet; // the controls are being filled in, not used
    private bool _leaving; // saved, or closing was agreed to
    private bool _closed;

    public static async Task OpenAsync(List<string> files, Int32Rect anchor)
    {
        BitmapSource image;
        try
        {
            image = await FileTools.LoadAnyAsync(files[0], CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        var window = new ImageEditWindow(files, image);
        window.Show();
        window.Activate();
    }

    internal ImageEditWindow(List<string> files, BitmapSource image)
    {
        _files = files;
        _image = (BitmapSource)image.GetAsFrozen();
        // The sliders redo every pixel: a smaller copy keeps that live. Zooming in brings the full one.
        var longest = Math.Max(image.PixelWidth, image.PixelHeight);
        _preview = longest > 2000 ? ImageIO.Resize(image, Math.Max(1, image.PixelWidth * 2000 / longest), Math.Max(1, image.PixelHeight * 2000 / longest)) : _image;
        _developed = _preview;
        _seeThrough = ImageIO.HasAlpha(_preview);

        Title = $"{T("Fotoğraf editörü", "Photo editor")} · {(files.Count == 1 ? IOPath.GetFileName(files[0]) : T($"{files.Count} resim", $"{files.Count} images"))}";
        Resources.MergedDictionaries.Add(EditorTheme.Styles());
        Background = EditorTheme.Panel;
        Foreground = Palette.Text;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        FontSize = 12;
        UseLayoutRounding = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var work = SystemParameters.WorkArea;
        Width = Math.Min(work.Width * 0.94, 1440);
        Height = Math.Min(work.Height * 0.94, 900);
        MinWidth = Math.Min(work.Width, 1060); // the crop options need this much
        MinHeight = 600;
        AllowDrop = true;

        SetUpSizes();
        SetUpCanvas();
        Content = BuildLayout();

        PreviewKeyDown += OnKey;
        PreviewKeyUp += OnKeyUp;
        Drop += OnDrop;
        Deactivated += (_, _) => { _space = false; UpdateCursor(); }; // its release goes to another window
        SourceInitialized += (_, _) => EditorTheme.DarkTitle(this);
        Closing += OnClosing;
        Closed += (_, _) => { _closed = true; _sharpTimer.Stop(); };
        Loaded += (_, _) => { PickTool(EditorTool.Move); Refresh(); DevelopSoon(); MakeThumbnails(); };
    }

    // ---- the edit and its history ----

    internal Edit Current => _doc with
    {
        Format = (Format)Math.Max(0, _format.SelectedIndex),
        Quality = (int)_quality.Value,
        PlacedOn = Source,
    };

    private ImageLayer? Selected => _selected is { } id ? _doc.Layers.FirstOrDefault(l => l.Id == id) : null;

    /// <summary>One step of work. Steps with the same key in quick succession (a slider on the move) are undone as one.</summary>
    internal void Change(Edit next, string? key = null)
    {
        if (next == _doc)
            return;
        var now = DateTime.UtcNow;
        if (key is null || key != _changeKey || now - _changeTime > TimeSpan.FromSeconds(1))
            Remember(_doc);
        _changeKey = key;
        _changeTime = now;
        Show(next);
    }

    private void Remember(Edit before)
    {
        _undo.Add(before);
        if (_undo.Count > MostUndo)
            _undo.RemoveAt(0);
        _redo.Clear();
        _changeKey = null;
    }

    private void Show(Edit doc)
    {
        _doc = doc;
        if (Selected is null)
            _selected = null;
        Refresh();
        DevelopSoon();
    }

    internal void Undo() => Step(_undo, _redo);

    internal void Redo() => Step(_redo, _undo);

    private void Step(List<Edit> from, List<Edit> to)
    {
        if (_text is not null)
            CommitText();
        if (from.Count == 0 || _drag != Drag.None)
            return;
        var doc = from[^1];
        from.RemoveAt(from.Count - 1);
        to.Add(_doc);
        _changeKey = null;
        Show(doc);
    }

    internal void AddLayer(ImageLayer layer)
    {
        _selected = layer.Id;
        Change(_doc with { Layers = [.. _doc.Layers, layer] });
    }

    private void ChangeLayer(Guid id, Func<ImageLayer, ImageLayer> change, string? key = null) =>
        Change(_doc with { Layers = [.. _doc.Layers.Select(l => l.Id == id ? change(l) : l)] }, key);

    private void DeleteSelected()
    {
        CommitText();
        if (_selected is not { } id)
            return;
        _selected = null;
        Change(_doc with { Layers = [.. _doc.Layers.Where(l => l.Id != id)] });
    }

    private void DuplicateSelected()
    {
        CommitText();
        if (Selected is not { } layer)
            return;
        var m = layer.ToSource;
        var step = Math.Max(Source.Width, Source.Height) / 50;
        m.Translate(step, step);
        AddLayer(layer with { Id = Guid.NewGuid(), ToSource = m });
    }

    /// <summary>Up means closer to the viewer.</summary>
    private void Restack(int by)
    {
        CommitText();
        if (Selected is not { } layer)
            return;
        var layers = _doc.Layers.ToList();
        var at = layers.IndexOf(layer);
        var to = Math.Clamp(at + by, 0, layers.Count - 1);
        if (to == at)
            return;
        layers.RemoveAt(at);
        layers.Insert(to, layer);
        Change(_doc with { Layers = layers });
    }

    private void Reset()
    {
        CommitText();
        _selected = null;
        _format.SelectedIndex = 0;
        _quality.Value = 90;
        _lock.IsChecked = true;
        Change(Untouched);
    }

    // ---- crop, turn and size ----

    private void PickRatio(int index)
    {
        var ratio = Ratios[index].Ratio;
        var next = _doc with { Ratio = ratio };
        var value = ratio < 0 ? Aspect : ratio;
        if (ratio > 0 || ratio < 0 && _doc.Crop is not null)
            next = next with { Crop = _doc.Crop is { } crop ? CropMath.Fit(crop, value, Aspect) : CropMath.Largest(value, Aspect) };
        Change(next);
    }

    private void ClearCrop() => Change(_doc with { Crop = null, Ratio = 0 });

    private void CenterCrop()
    {
        if (_doc.Crop is { } c)
            Change(_doc with { Crop = c with { X = (1 - c.Width) / 2, Y = (1 - c.Height) / 2 } });
    }

    internal void Turn(bool right)
    {
        CommitText();
        Change(_doc with
        {
            Turn = right ? _doc.Turn.TurnedRight() : _doc.Turn.TurnedLeft(),
            Crop = _doc.Crop is { } c ? right ? CropMath.TurnRight(c) : CropMath.TurnLeft(c) : null,
            Ratio = _doc.Ratio > 0 ? 1 / _doc.Ratio : _doc.Ratio,
            ScaleX = _doc.ScaleY,
            ScaleY = _doc.ScaleX,
        });
    }

    private void Mirror(bool horizontal)
    {
        CommitText();
        Change(_doc with
        {
            Turn = horizontal ? _doc.Turn.MirroredOnScreen() : _doc.Turn.FlippedOnScreen(),
            Crop = _doc.Crop is { } c ? horizontal ? CropMath.MirrorX(c) : CropMath.MirrorY(c) : null,
        });
    }

    private void PresetSize(int percent, int longSide)
    {
        _lock.IsChecked = true;
        var next = _doc with { LongSide = longSide };
        Change(percent > 0 ? next with { ScaleX = percent / 100.0, ScaleY = percent / 100.0 } : next);
    }

    private void Typed(bool width)
    {
        if (_quiet || !int.TryParse((width ? _width : _height).Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var value) || value <= 0)
            return;
        var (cw, ch) = CropPixels(Base, _doc.Crop);
        // Coming from a "longest side" size, the other side starts from what it is now.
        var (nowW, nowH) = OutputSize((cw, ch), _doc);
        double sx = nowW / cw, sy = nowH / ch;
        if (width)
            sx = value / cw;
        else
            sy = value / ch;
        if (_lock.IsChecked == true)
            sx = sy = width ? sx : sy;
        _typing = width ? _width : _height;
        Change(_doc with { LongSide = 0, ScaleX = sx, ScaleY = sy }, "size");
        _typing = null;
    }

    // ---- the background ----

    private async void RemoveBackground()
    {
        if (_healing)
            return; // the repair on its way belongs to the picture as it is now
        CommitText();
        IsEnabled = false;
        try
        {
            var before = _doc;
            var image = before.Cutout ?? _image;
            if (before.Patches.Count > 0)
                image = await Task.Run(() => Develop(image, before with { Adjust = default }, first: true).Image);
            if (await BackgroundRemover.RemoveOneAsync(image, Anchor) is { } cutout && !_closed)
                Change(_doc with { Cutout = cutout, Patches = [] });
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            ResultCard.ForMessage(T("Arka plan silinemedi", "Couldn't remove the background"), e.Message, Anchor).ShowNear();
        }
        finally
        {
            IsEnabled = true;
            if (!_closed)
                Activate();
        }
    }

    // ---- other pictures as layers ----

    private void AddPictureFile()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = T("Katman olarak eklenecek resmi seç", "Choose a picture to add as a layer"),
            Filter = $"{T("Resimler", "Images")}|*.png;*.jpg;*.jpeg;*.jfif;*.webp;*.bmp;*.gif;*.tif;*.tiff;*.heic;*.avif|{T("Tüm dosyalar", "All files")}|*.*",
        };
        if (dialog.ShowDialog(this) == true)
            AddPictures([dialog.FileName]);
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            e.Handled = true;
            AddPictures(files.Where(f => MediaKinds.Of(f) == MediaKind.Image));
        }
    }

    private async void AddPictures(IEnumerable<string> files)
    {
        foreach (var file in files.ToList())
        {
            try
            {
                var picture = await FileTools.LoadAnyAsync(file, CancellationToken.None);
                if (_closed)
                    return;
                AddPicture(picture);
            }
            catch (Exception e) when (e is IOException or NotSupportedException or InvalidOperationException or UnauthorizedAccessException or OperationCanceledException)
            {
                Tell($"{IOPath.GetFileName(file)}: {e.Message}");
            }
        }
    }

    /// <summary>In the middle of what is shown, at most half its size, upright whichever way the photo is turned.</summary>
    internal void AddPicture(BitmapSource picture)
    {
        CommitText();
        var room = Kept;
        var k = Math.Min(1, Math.Min(room.Width * 0.5 / picture.PixelWidth, room.Height * 0.5 / picture.PixelHeight));
        double w = picture.PixelWidth * k, h = picture.PixelHeight * k;
        AddLayer(new ImageLayer(LayerKind.Image, FromBase)
        {
            Picture = (BitmapSource)picture.GetAsFrozen(),
            Area = new Rect(room.X + (room.Width - w) / 2, room.Y + (room.Height - h) / 2, w, h),
        });
        PickTool(EditorTool.Move);
    }

    private void Paste()
    {
        try
        {
            if (Clipboard.ContainsFileDropList())
            {
                AddPictures(Clipboard.GetFileDropList().Cast<string>().Where(f => MediaKinds.Of(f) == MediaKind.Image));
            }
            else if (Clipboard.GetImage() is { } image)
            {
                AddPicture(Visible(image));
            }
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            Tell(T("Pano şu an başka bir programda, tekrar dene.", "Another program is using the clipboard, try again."));
        }
    }

    /// <summary>Many programs leave a copied picture's alpha channel at zero, meaning "none" rather than "invisible".</summary>
    internal static BitmapSource Visible(BitmapSource image)
    {
        var pixels = Bgra(image, new Int32Rect(0, 0, image.PixelWidth, image.PixelHeight));
        var blank = true;
        for (var i = 3; i < pixels.Length && blank; i += 4)
            blank = pixels[i] == 0;
        return BitmapSource.Create(image.PixelWidth, image.PixelHeight, 96, 96, blank ? PixelFormats.Bgr32 : PixelFormats.Bgra32, null, pixels, image.PixelWidth * 4);
    }

    // ---- the keyboard ----

    private void OnKey(object sender, KeyEventArgs e)
    {
        var shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        if (Keyboard.FocusedElement is TextBox box)
        {
            var writing = ReferenceEquals(box, _text);
            if (e.Key == Key.Escape || e.Key == Key.Enter && (!writing || ctrl))
            {
                if (writing)
                    CommitText();
                Focus();
                Refresh();
                e.Handled = true;
            }
            else if (writing && ctrl && e.Key == Key.S)
            {
                Save();
                e.Handled = true;
            }
            return;
        }

        e.Handled = true;
        // While the mouse holds something, a change from the keyboard would get mixed into that step.
        if (_drag != Drag.None && e.Key != Key.Escape)
            return;
        if (ctrl && Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
        {
            // AltGr: on a Turkish keyboard [ and ] are typed with 8 and 9.
            if (e.Key is Key.D8 or Key.D9)
                StepSize(e.Key == Key.D8 ? -1 : 1);
            else
                e.Handled = false;
            return;
        }
        if (ctrl)
        {
            switch (e.Key)
            {
                case Key.Z when shift: Redo(); break;
                case Key.Z: Undo(); break;
                case Key.Y: Redo(); break;
                case Key.S: Save(); break;
                case Key.C when _files.Count == 1: Copy(); break;
                case Key.V: Paste(); break;
                case Key.J: DuplicateSelected(); break;
                case Key.D0 or Key.NumPad0: FitView(); break;
                case Key.D1 or Key.NumPad1: ActualSize(); break;
                case Key.D4 when shift: ZoomAt(1.25, null); break; // where a Turkish keyboard has the plus
                case Key.OemPlus or Key.Add: ZoomAt(1.25, null); break;
                case Key.OemMinus or Key.Subtract: ZoomAt(0.8, null); break;
                case Key.OemCloseBrackets: Restack(1); break;
                case Key.OemOpenBrackets: Restack(-1); break;
                default: e.Handled = false; break;
            }
            return;
        }
        switch (e.Key)
        {
            case Key.Escape when _drag != Drag.None: CancelDrag(); break;
            case Key.Escape when _tool == EditorTool.Crop: PickTool(EditorTool.Move); break;
            case Key.Escape when _selected is not null: Select(null); break;
            case Key.Escape: Close(); break;
            case Key.Enter when _tool == EditorTool.Crop: PickTool(EditorTool.Move); break;
            case Key.Enter: Save(); break;
            case Key.Space: _space = true; UpdateCursor(); break;
            case Key.R: Turn(right: !shift); break;
            case Key.OemOpenBrackets: StepSize(-1); break;
            case Key.OemCloseBrackets: StepSize(1); break;
            case Key.Delete or Key.Back when _tool == EditorTool.Crop: ClearCrop(); break;
            case Key.Delete or Key.Back: DeleteSelected(); break;
            case Key.Left: Nudge(-1, 0, shift); break;
            case Key.Right: Nudge(1, 0, shift); break;
            case Key.Up: Nudge(0, -1, shift); break;
            case Key.Down: Nudge(0, 1, shift); break;
            default:
                var tool = Array.FindIndex(Tools, t => t.Key == e.Key);
                if (tool >= 0 && _toolButtons[tool].IsEnabled)
                    PickTool(Tools[tool].Tool);
                else
                    e.Handled = false;
                break;
        }
    }

    private void OnKeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space || !_space)
            return;
        _space = false;
        UpdateCursor();
    }

    private void Nudge(double dx, double dy, bool far)
    {
        if (Selected is not { } layer)
            return;
        var step = Math.Max(1, Math.Max(Source.Width, Source.Height) / 1000) * (far ? 10 : 1);
        var by = Matrix.Identity;
        by.Translate(dx * step, dy * step);
        ChangeLayer(layer.Id, l => l with { ToSource = InBase(l, by) }, "nudge");
    }

    // ---- making the result ----

    /// <summary>The input's own format when it can be written, otherwise a sensible one.</summary>
    private static string SameExtension(string input) => MediaKinds.Extension(input) switch
    {
        "jpeg" or "jfif" => "jpg",
        "webp" => "webp",
        var e when MediaKinds.NativeImages.Contains(e) => e,
        _ => "jpg", // HEIC, AVIF and the like: JPG opens everywhere
    };

    private static string OutputExtension(string input, Format format) => format switch
    {
        Format.Png => "png",
        Format.Jpg => "jpg",
        Format.Webp => "webp",
        _ => SameExtension(input),
    };

    /// <summary>True when more than the size or format is changed.</summary>
    private static bool Touched(Edit e) => !e.Turn.IsNone || e.Crop is not null || e.Adjust != default
        || e.Layers.Count > 0 || e.Patches.Count > 0 || e.Cutout is not null || e.Backdrop is not null;

    private Int32Rect Anchor => new((int)Left, (int)Top, (int)ActualWidth, (int)ActualHeight);

    private void Copy()
    {
        CommitText();
        try
        {
            ToolRunner.CopyImage(Render(_image, Current, first: true));
            Tell(T("Panoya kopyalandı.", "Copied to the clipboard."));
        }
        catch (InvalidOperationException e)
        {
            Tell(e.Message);
        }
    }

    private void Save()
    {
        CommitText();
        if (!_save.IsEnabled)
            return;
        _leaving = true;
        StartSaving();
        Close();
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        CommitText();
        if (_leaving || !Touched(_doc))
            return;
        var answer = MessageBox.Show(this, T("Değişiklikler kaydedilsin mi?", "Save your changes?"), T("Fotoğraf editörü", "Photo editor"), MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (answer == MessageBoxResult.Cancel || answer == MessageBoxResult.Yes && !_save.IsEnabled)
            e.Cancel = true;
        else if (answer == MessageBoxResult.Yes)
            StartSaving();
    }

    private void StartSaving() => _ = SaveAsync(_files, _image, Current, Anchor);

    private static async Task SaveAsync(List<string> files, BitmapSource first, Edit edit, Int32Rect anchor)
    {
        try
        {
            await SaveFilesAsync(files, first, edit, anchor);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            ResultCard.ForMessage(T("Kaydedilemedi", "Couldn't save"), e.Message, anchor).ShowNear();
        }
    }

    private static async Task SaveFilesAsync(List<string> files, BitmapSource first, Edit edit, Int32Rect anchor)
    {
        var needsFfmpeg = files.Any(f => OutputExtension(f, edit.Format) == "webp" || !MediaKinds.NativeImages.Contains(MediaKinds.Extension(f)));
        if (needsFfmpeg && !await ToolDeps.EnsureAsync(anchor, ToolDeps.Ffmpeg))
            return;

        var touched = Touched(edit);
        await FileJobs.RunAsync(touched ? "edit" : "resize", T("Kaydediliyor", "Saving"), files, anchor, async (input, progress, cancel) =>
        {
            var isFirst = input == files[0];
            var image = isFirst ? first : (BitmapSource)(await FileTools.LoadAnyAsync(input, cancel)).GetAsFrozen();
            return await SaveOneAsync(input, image, edit, isFirst, progress, cancel);
        });
    }

    /// <summary>Renders one picture and writes it beside its file; the new file's path.</summary>
    internal static async Task<string> SaveOneAsync(string input, BitmapSource image, Edit edit, bool isFirst, Action<double> progress, CancellationToken cancel)
    {
        var developed = await Task.Run(() => Develop(image, edit, isFirst).Image, cancel);
        var result = Compose(developed, edit, isFirst);
        var ext = OutputExtension(input, edit.Format);
        var tag = Touched(edit) ? T(" (düzenlendi)", " (edited)") : $" ({result.PixelWidth}x{result.PixelHeight})";
        var output = FileJobs.OutputFor(input, tag, ext);
        if (ext == "webp")
        {
            var temp = IOPath.Combine(IOPath.GetTempPath(), $"rs-{Guid.NewGuid():N}.png");
            try
            {
                ImageIO.Save(result, temp);
                await Ffmpeg.RunAsync(temp, ["-c:v", "libwebp", "-quality", edit.Quality.ToString(CultureInfo.InvariantCulture), "-frames:v", "1"], output, progress, cancel);
            }
            finally
            {
                ToolRunner.TryDelete(temp);
            }
        }
        else
        {
            ImageIO.Save(result, output, edit.Quality);
        }
        progress(100);
        return output;
    }
}
