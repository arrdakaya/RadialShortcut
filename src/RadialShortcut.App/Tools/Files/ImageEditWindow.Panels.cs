using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using RadialShortcut.Core;
using ShapePath = System.Windows.Shapes.Path;

namespace RadialShortcut.App.Tools;

/// <summary>What surrounds the picture: the tool strip, the options bar, the three panels and the status bar.</summary>
internal sealed partial class ImageEditWindow
{
    /// <summary>Icons are drawn on a 20 by 20 field, in lines.</summary>
    private static readonly (EditorTool Tool, Key Key, string Name, string Hint, string Icon)[] Tools =
    [
        (EditorTool.Move, Key.V, T("Taşı", "Move"), T("Katmanı seç, taşı, köşesinden büyüt, üstteki daireden döndür. Boş yerden sürükleyince görünüm kayar.", "Pick a layer, move it, size it from a corner, turn it by the circle on top. Dragging anywhere else moves the view."), "M10,2 V18 M2,10 H18 M7.5,4.5 L10,2 L12.5,4.5 M7.5,15.5 L10,18 L12.5,15.5 M4.5,7.5 L2,10 L4.5,12.5 M15.5,7.5 L18,10 L15.5,12.5"),
        (EditorTool.Hand, Key.H, T("El", "Hand"), T("Görünümü kaydır (her araçta Boşluk tuşu ya da orta tuşla da olur). Tekerlek yakınlaştırır.", "Move the view (Space or the middle button do the same in any tool). The wheel zooms."), "M6,11 V5.5 a1.3,1.3 0 0 1 2.6,0 V9 V3.6 a1.3,1.3 0 0 1 2.6,0 V9 V4.6 a1.3,1.3 0 0 1 2.6,0 V10 V7 a1.3,1.3 0 0 1 2.6,0 V12.5 a5.5,5.5 0 0 1 -5.5,5.5 c-3,0 -4.2,-1.4 -5.4,-3.6 L3.4,11.6 a1.3,1.3 0 0 1 2.2,-1.3 Z"),
        (EditorTool.Crop, Key.C, T("Kırp ve döndür", "Crop and turn"), T("Alanı kenar ve köşelerden ayarla ya da yenisini çiz. Enter uygular.", "Set the area by its edges and corners, or draw a new one. Enter applies."), "M5.5,1.5 V14.5 H18.5 M1.5,5.5 H14.5 V18.5"),
        (EditorTool.Heal, Key.J, T("Leke sil", "Healing brush"), T("Lekenin, çizginin ya da küçük bir nesnenin üstünü boya: yeri çevresine uygun dokuyla dolar.", "Paint over a spot, scratch or small object: it is filled with matching texture from around it."), "M4,11 L11,4 a3.5,3.5 0 0 1 5,5 L9,16 a3.5,3.5 0 0 1 -5,-5 Z M7.5,7.5 L12.5,12.5 M10,9 V9.1 M9,11 V11.1 M11,11 V11.1"),
        (EditorTool.Brush, Key.B, T("Fırça", "Brush"), T("Serbest çiz. Shift düz çizgi yapar, [ ve ] boyutu değiştirir.", "Draw freely. Shift makes it straight, [ and ] change the size."), "M17.5,2.5 L9,11 M7,10 a3,3 0 0 1 3,3 c0,3.5 -4,4.5 -7.5,4 c1.8,-1 1.2,-2.2 1.5,-4 a3,3 0 0 1 3,-3 Z"),
        (EditorTool.Marker, Key.M, T("Fosforlu kalem", "Highlighter"), T("Yarı saydam, geniş kalem.", "A wide, see-through pen."), "M12,3 L17,8 L10,15 H6.5 L5,13.5 V10 Z M2.5,18 H17.5"),
        (EditorTool.Line, Key.L, T("Çizgi", "Line"), T("Shift 45 derecelik açılara oturtur.", "Shift keeps it at 45 degrees."), "M3,17 L17,3"),
        (EditorTool.Arrow, Key.A, T("Ok", "Arrow"), T("Gösterilecek yere doğru sürükle. Shift 45 derecelik açılara oturtur.", "Drag toward what it points at. Shift keeps it at 45 degrees."), "M3,17 L17,3 M9,3 H17 V11"),
        (EditorTool.Box, Key.U, T("Kutu", "Box"), T("Shift kare yapar.", "Shift makes it square."), "M3,4.5 H17 V15.5 H3 Z"),
        (EditorTool.Ellipse, Key.E, T("Elips", "Ellipse"), T("Shift daire yapar.", "Shift makes it a circle."), "M2.5,10 a7.5,6 0 1 0 15,0 a7.5,6 0 1 0 -15,0 Z"),
        (EditorTool.Text, Key.T, T("Metin", "Text"), T("Yazmak için tıkla; bitince Esc ya da başka yere tıkla. Var olan yazıya tıklayınca düzenlenir.", "Click to write; Esc or a click elsewhere finishes. Click a text to change it."), "M3.5,6 V3.5 H16.5 V6 M10,3.5 V17 M7,17 H13"),
        (EditorTool.Number, Key.N, T("Numara", "Number"), T("Her tıklama sıradaki numarayı koyar.", "Each click places the next number."), "M2.5,10 a7.5,7.5 0 1 0 15,0 a7.5,7.5 0 1 0 -15,0 Z M8.2,7.6 L10.5,6 V14"),
        (EditorTool.Mosaic, Key.X, T("Mozaik", "Mosaic"), T("Yüz, plaka, yazı gibi görünmemesi gereken yerleri kapat.", "Cover what shouldn't be seen: faces, plates, writing."), "M3,3 H17 V17 H3 Z M3,7.7 H17 M3,12.3 H17 M7.7,3 V17 M12.3,3 V17"),
        (EditorTool.Picker, Key.I, T("Renk al", "Pick color"), T("Resimden renk al; çizim araçları o rengi kullanır.", "Take a color from the picture for the drawing tools."), "M11,5.5 L14.5,9 M12.5,7 L5,14.5 L3,17 L5.5,15 L13,7.5 M12,4.5 L14,2.8 a2,2 0 0 1 3.2,3.2 L15.5,8"),
    ];

    private static readonly (string Name, PhotoAdjust Look)[] Looks =
    [
        (T("Özgün", "Original"), default),
        (T("Canlı", "Vivid"), new(Contrast: 22, Vibrance: 55, Saturation: 8, Sharpness: 15)),
        (T("Sıcak", "Warm"), new(Brightness: 5, Contrast: 10, Temperature: 32, Vibrance: 20)),
        (T("Soğuk", "Cool"), new(Contrast: 12, Temperature: -30, Vibrance: 12)),
        (T("Dramatik", "Dramatic"), new(Brightness: -8, Contrast: 50, Highlights: -40, Shadows: 25, Saturation: -20, Sharpness: 30, Vignette: 45)),
        (T("Soluk", "Faded"), new(Brightness: 10, Contrast: -32, Shadows: 35, Saturation: -22, Temperature: 8)),
        (T("Siyah beyaz", "Black & white"), new(Contrast: 25, Saturation: -100, Sharpness: 10)),
        (T("Sepya", "Sepia"), new(Contrast: 8, Saturation: -100, Temperature: 55, Vignette: 25)),
    ];

    private static readonly Color[] Swatches =
    [
        Rgb(0xE53935), Rgb(0xFB8C00), Rgb(0xFDD835), Rgb(0x43A047), Rgb(0x00ACC1), Rgb(0x1E88E5), Rgb(0x8E24AA), Rgb(0xEC407A), Rgb(0xFFFFFF), Rgb(0x808080), Rgb(0x111111),
    ];

    private static Color Rgb(int rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    private readonly List<ToggleButton> _toolButtons = [];
    private readonly StackPanel _options = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly List<Action> _optionSync = [];
    private (EditorTool, Guid?, LayerKind?)? _optionsFor;
    private readonly List<ToggleButton> _tabs = [];
    private readonly List<UIElement> _pages = [];
    private readonly List<Action> _adjustSync = [];
    private readonly StackPanel _layerList = new();
    private readonly StackPanel _layerTools = new() { Margin = new Thickness(0, 10, 0, 0) };
    private readonly Slider _opacity = new() { Maximum = 100, Value = 100 };
    private readonly TextBlock _opacityLabel = new();
    private object? _layersFor;
    private readonly TextBlock _zoomLabel = new() { MinWidth = 44, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _hint = new() { Foreground = Palette.Muted, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(12, 0, 12, 0) };
    private Stage _histogram = null!;
    private int[][]? _histogramCounts;
    private readonly WrapPanel _looks = new();
    private Button _undoButton = null!, _redoButton = null!, _save = null!;

    private readonly TextBox _width = new() { Width = 74 };
    private readonly TextBox _height = new() { Width = 74 };
    private TextBox? _typing;
    private readonly CheckBox _lock = new() { IsChecked = true, Content = T("Oranı koru", "Keep ratio") };
    private readonly ComboBox _format = new();
    private readonly Slider _quality = new() { Minimum = 40, Maximum = 100, Value = 90, TickFrequency = 1, IsSnapToTickEnabled = true };
    private readonly TextBlock _qualityLabel = new();
    private readonly StackPanel _qualityRow = new();
    private readonly TextBlock _info = new() { TextWrapping = TextWrapping.Wrap, LineHeight = 17 };
    private bool _straightening;

    // What the next thing drawn looks like.
    private Color _color = Swatches[0];
    private bool _filled;
    private bool _outlined;
    private string _font = "Segoe UI";
    private bool _bold = true;
    private readonly Dictionary<EditorTool, double> _sizes = [];

    private double ToolSize => _sizes.GetValueOrDefault(_tool, 10);

    /// <summary>Starting sizes that look right on this picture, a phone photo or a small icon.</summary>
    private void SetUpSizes()
    {
        var unit = Math.Max(_image.PixelWidth, _image.PixelHeight) / 1000.0;
        foreach (var (tool, _, _, _, _) in Tools)
        {
            _sizes[tool] = Math.Max(2, unit * tool switch
            {
                EditorTool.Text => 50,
                EditorTool.Number => 46,
                EditorTool.Heal => 36,
                EditorTool.Marker => 9,
                EditorTool.Brush => 8,
                _ => 6,
            });
        }
    }

    private double MostSize(LayerKind? kind) => Math.Max(4, Math.Max(_image.PixelWidth, _image.PixelHeight) / (kind is LayerKind.Text or LayerKind.Number ? 2.5 : 8));

    // ---- layout ----

    private Grid BuildLayout()
    {
        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        root.ColumnDefinitions.Add(new ColumnDefinition());
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(312) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(46) });
        root.RowDefinitions.Add(new RowDefinition());
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(32) });

        void Put(UIElement element, int column, int row, int columns = 1, int rows = 1)
        {
            Grid.SetColumn(element, column);
            Grid.SetRow(element, row);
            Grid.SetColumnSpan(element, columns);
            Grid.SetRowSpan(element, rows);
            root.Children.Add(element);
        }

        var middle = new Grid { Background = EditorTheme.Desk };
        middle.Children.Add(_stage);
        middle.Children.Add(_overlay);
        Put(middle, 1, 1);
        Put(TopBar(), 0, 0, columns: 3);
        Put(ToolStrip(), 0, 1);
        Put(SidePanel(), 2, 1, rows: 2);
        Put(StatusBar(), 0, 2, columns: 2);
        return root;
    }

    private Border TopBar()
    {
        var bar = new DockPanel { Margin = new Thickness(12, 0, 10, 0), LastChildFill = true };
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _undoButton = Glyph("\uE7A7", T("Geri al (Ctrl+Z)", "Undo (Ctrl+Z)"), Undo);
        _redoButton = Glyph("\uE7A6", T("Yinele (Ctrl+Y)", "Redo (Ctrl+Y)"), Redo);
        right.Children.Add(_undoButton);
        right.Children.Add(_redoButton);
        var compare = Push(T("Öncesi", "Before"), () => { }, T("Basılı tut: ayarsız, katmansız hâli", "Hold: without the colors and layers"));
        compare.PreviewMouseLeftButtonDown += (_, _) => Compare(true);
        compare.PreviewMouseLeftButtonUp += (_, _) => Compare(false);
        compare.LostMouseCapture += (_, _) => Compare(false);
        compare.Margin = new Thickness(6, 0, 0, 0);
        right.Children.Add(compare);
        DockPanel.SetDock(right, Dock.Right);
        bar.Children.Add(right);
        bar.Children.Add(new ScrollViewer { Content = _options, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false });
        return new Border { Background = EditorTheme.Bar, BorderBrush = EditorTheme.Edge, BorderThickness = new Thickness(0, 0, 0, 1), Child = bar };
    }

    private void Compare(bool on)
    {
        if (_comparing == on)
            return;
        _comparing = on;
        _stage.InvalidateVisual();
    }

    private Border ToolStrip()
    {
        var strip = new StackPanel { Margin = new Thickness(5, 6, 5, 6) };
        foreach (var (tool, key, name, hint, icon) in Tools)
        {
            var button = new ToggleButton
            {
                Width = 34,
                Height = 32,
                Padding = new Thickness(0),
                Margin = new Thickness(0, 0, 0, 2),
                ToolTip = new ToolTip { Content = new TextBlock { Text = $"{name} ({key})\n{hint}", MaxWidth = 280, TextWrapping = TextWrapping.Wrap } },
            };
            ToolTipService.SetPlacement(button, PlacementMode.Right);
            button.Content = LineIcon(icon, button);
            // Repairs are made of one picture's pixels; they mean nothing on another.
            button.IsEnabled = tool != EditorTool.Heal || _files.Count == 1;
            button.Click += (_, _) => PickTool(tool);
            _toolButtons.Add(button);
            strip.Children.Add(button);
        }
        return new Border
        {
            Background = EditorTheme.Bar,
            BorderBrush = EditorTheme.Edge,
            BorderThickness = new Thickness(0, 0, 1, 0),
            Child = new ScrollViewer { Content = strip, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false },
        };
    }

    private static Viewbox LineIcon(string data, Control owner)
    {
        var path = new ShapePath { Data = Geometry.Parse(data), StrokeThickness = 1.5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
        path.SetBinding(System.Windows.Shapes.Shape.StrokeProperty, new System.Windows.Data.Binding(nameof(Foreground)) { Source = owner });
        return new Viewbox { Width = 18, Height = 18, Child = new Canvas { Width = 20, Height = 20, Children = { path } } };
    }

    private Border StatusBar()
    {
        var bar = new DockPanel { Margin = new Thickness(8, 0, 8, 0) };
        var zoom = new StackPanel { Orientation = Orientation.Horizontal };
        zoom.Children.Add(Glyph("\uE71F", T("Uzaklaştır (Ctrl+-)", "Zoom out (Ctrl+-)"), () => ZoomAt(0.8, null)));
        zoom.Children.Add(_zoomLabel);
        zoom.Children.Add(Glyph("\uE8A3", T("Yakınlaştır (Ctrl++)", "Zoom in (Ctrl++)"), () => ZoomAt(1.25, null)));
        zoom.Children.Add(Quiet(T("Sığdır", "Fit"), FitView, "Ctrl+0"));
        zoom.Children.Add(Quiet(T("%100", "100%"), ActualSize, "Ctrl+1"));
        DockPanel.SetDock(zoom, Dock.Left);
        bar.Children.Add(zoom);
        bar.Children.Add(_hint);
        return new Border { Background = EditorTheme.Bar, BorderBrush = EditorTheme.Edge, BorderThickness = new Thickness(0, 1, 0, 0), Child = bar };
    }

    private void Tell(string message) => _hint.Text = message;

    private Border SidePanel()
    {
        var panel = new DockPanel();
        var tabs = new UniformGrid { Rows = 1, Margin = new Thickness(8, 8, 8, 4) };
        DockPanel.SetDock(tabs, Dock.Top);
        panel.Children.Add(tabs);

        var footer = Footer();
        DockPanel.SetDock(footer, Dock.Bottom);
        panel.Children.Add(footer);

        var pages = new Grid();
        foreach (var (name, page) in new (string, UIElement)[] { (T("Ayarlar", "Adjust"), AdjustPage()), (T("Katmanlar", "Layers"), LayersPage()), (T("Boyut", "Size"), SizePage()) })
        {
            var index = _tabs.Count;
            var tab = new ToggleButton { Content = name, Height = 28, Margin = new Thickness(1, 0, 1, 0) };
            tab.Click += (_, _) => PickTab(index);
            _tabs.Add(tab);
            tabs.Children.Add(tab);
            var scroll = new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
            _pages.Add(scroll);
            pages.Children.Add(scroll);
        }
        panel.Children.Add(pages);
        PickTab(0);
        return new Border { Background = EditorTheme.Panel, BorderBrush = EditorTheme.Edge, BorderThickness = new Thickness(1, 0, 0, 0), Child = panel };
    }

    internal void PickTab(int index)
    {
        for (var i = 0; i < _tabs.Count; i++)
        {
            _tabs[i].IsChecked = i == index;
            _pages[i].Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private Border Footer()
    {
        var panel = new StackPanel { Margin = new Thickness(14, 10, 14, 12) };
        panel.Children.Add(_info);
        var buttons = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        _save = Push(T("Kaydet", "Save"), Save, T("Yeni dosya olarak kaydeder, özgün dosya değişmez (Ctrl+S)", "Saves as a new file, the original stays (Ctrl+S)"));
        _save.Background = EditorTheme.Accent;
        _save.Foreground = Brushes.White;
        _save.FontWeight = FontWeights.SemiBold;
        var row = new List<Button> { Push(T("Sıfırla", "Reset"), Reset, T("Bütün değişiklikleri kaldır; geri alınabilir", "Drop every change; can be undone")) };
        if (_files.Count == 1)
            row.Add(Push(T("Kopyala", "Copy"), Copy, T("Sonucu panoya kopyala (Ctrl+C)", "Copy the result (Ctrl+C)")));
        row.Add(_save);
        for (var i = 0; i < row.Count; i++)
        {
            buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(row[i] == _save ? 1.5 : 1, GridUnitType.Star) });
            row[i].Height = 30;
            row[i].Margin = new Thickness(i == 0 ? 0 : 6, 0, 0, 0);
            Grid.SetColumn(row[i], i);
            buttons.Children.Add(row[i]);
        }
        panel.Children.Add(buttons);
        return new Border { Background = EditorTheme.Bar, BorderBrush = EditorTheme.Edge, BorderThickness = new Thickness(0, 1, 0, 0), Child = panel };
    }

    // ---- colors and light ----

    private StackPanel AdjustPage()
    {
        var page = new StackPanel { Margin = new Thickness(14, 6, 14, 14) };
        if (_files.Count > 1)
            page.Children.Add(Note(T($"{_files.Count} resim: ilki gösteriliyor, aynı düzenleme hepsine uygulanır.", $"{_files.Count} images: the first is shown, the same edit goes to all.")));

        _histogram = new Stage { Height = 64, Paint = PaintHistogram, ClipToBounds = true };
        page.Children.Add(new Border { Background = EditorTheme.Field, BorderBrush = EditorTheme.Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Child = _histogram, Margin = new Thickness(0, 4, 0, 8) });

        var auto = Push(T("Otomatik iyileştir", "Auto enhance"), AutoAdjust, T("Işığı ve kontrastı resme göre ayarlar", "Sets light and contrast from the picture"));
        var clear = Push(T("Ayarları sıfırla", "Clear"), () => Change(_doc with { Adjust = default }));
        clear.Margin = new Thickness(6, 0, 0, 0);
        page.Children.Add(Row(auto, clear));

        page.Children.Add(Heading(T("Filtreler", "Filters")));
        page.Children.Add(_looks);

        page.Children.Add(Heading(T("Işık", "Light")));
        page.Children.Add(Adjuster(T("Parlaklık", "Brightness"), -100, a => a.Brightness, (a, v) => a with { Brightness = v }));
        page.Children.Add(Adjuster(T("Kontrast", "Contrast"), -100, a => a.Contrast, (a, v) => a with { Contrast = v }));
        page.Children.Add(Adjuster(T("Açık tonlar", "Highlights"), -100, a => a.Highlights, (a, v) => a with { Highlights = v }));
        page.Children.Add(Adjuster(T("Gölgeler", "Shadows"), -100, a => a.Shadows, (a, v) => a with { Shadows = v }));

        page.Children.Add(Heading(T("Renk", "Color")));
        page.Children.Add(Adjuster(T("Sıcaklık", "Temperature"), -100, a => a.Temperature, (a, v) => a with { Temperature = v }, Gradient(0x3D8BFF, 0x9A9A9A, 0xFFA630)));
        page.Children.Add(Adjuster(T("Ton", "Tint"), -100, a => a.Tint, (a, v) => a with { Tint = v }, Gradient(0x3FBF5F, 0x9A9A9A, 0xD54FC4)));
        page.Children.Add(Adjuster(T("Doygunluk", "Saturation"), -100, a => a.Saturation, (a, v) => a with { Saturation = v }, Gradient(0x8A8A8A, 0xA08080, 0xE53935)));
        page.Children.Add(Adjuster(T("Canlılık", "Vibrance"), -100, a => a.Vibrance, (a, v) => a with { Vibrance = v }));

        page.Children.Add(Heading(T("Ayrıntı", "Detail")));
        page.Children.Add(Adjuster(T("Keskinlik", "Sharpness"), 0, a => a.Sharpness, (a, v) => a with { Sharpness = v }));
        page.Children.Add(Adjuster(T("Kenar karartma", "Vignette"), 0, a => a.Vignette, (a, v) => a with { Vignette = v }));

        if (_files.Count == 1)
        {
            page.Children.Add(Heading(T("Arka plan", "Background")));
            page.Children.Add(Row(Push(T("Arka planı sil", "Remove background"), RemoveBackground, T("Bu bilgisayarda çalışır, resim hiçbir yere gönderilmez", "Runs on this computer, the picture is sent nowhere"))));
            page.Children.Add(Note(T("Saydam yerlerin rengi:", "Color of the see-through parts:")));
            var none = Push(T("Saydam", "None"), () => Change(_doc with { Backdrop = null }));
            var colors = Row(none);
            foreach (var color in new[] { Rgb(0xFFFFFF), Rgb(0x111111) })
                colors.Children.Add(Swatch(color, () => Change(_doc with { Backdrop = color }), 26));
            colors.Children.Add(Push(T("Seçili renk", "Current color"), () => Change(_doc with { Backdrop = _color }), T("Çizim araçlarının rengi", "The drawing tools' color")));
            foreach (FrameworkElement child in colors.Children)
                child.Margin = new Thickness(0, 0, 5, 0);
            page.Children.Add(colors);
        }
        return page;
    }

    private void AutoAdjust()
    {
        var small = SmallSource(_doc);
        Change(_doc with { Adjust = PhotoAdjust.Auto(Bgra(small, new Int32Rect(0, 0, small.PixelWidth, small.PixelHeight))) });
    }

    private static LinearGradientBrush Gradient(params int[] colors)
    {
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        for (var i = 0; i < colors.Length; i++)
            brush.GradientStops.Add(new GradientStop(Rgb(colors[i]), i / (colors.Length - 1.0)));
        brush.Freeze();
        return brush;
    }

    private FrameworkElement Adjuster(string name, double least, Func<PhotoAdjust, double> get, Func<PhotoAdjust, double, PhotoAdjust> set, Brush? track = null)
    {
        var value = new TextBlock { Foreground = Palette.Muted };
        var slider = new Slider { Minimum = least, Maximum = 100, TickFrequency = 1, IsSnapToTickEnabled = true };
        if (track is not null)
            slider.Background = track;
        slider.ValueChanged += (_, _) =>
        {
            if (!_quiet)
                Change(_doc with { Adjust = set(_doc.Adjust, slider.Value) }, name);
        };
        _adjustSync.Add(() =>
        {
            var now = get(_doc.Adjust);
            slider.Value = now;
            value.Text = now.ToString("+0;-0;0", CultureInfo.CurrentCulture);
            value.Foreground = now == 0 ? Palette.Muted : EditorTheme.Accent;
        });
        var row = Labeled(name, value, slider);
        row.ToolTip = T("Sıfırlamak için adına çift tıkla", "Double-click the name to reset");
        row.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2)
                Change(_doc with { Adjust = set(_doc.Adjust, 0) });
        };
        return row;
    }

    private static Grid Labeled(string name, TextBlock value, Slider slider)
    {
        var row = new Grid { Margin = new Thickness(0, 0, 0, 3), Background = Brushes.Transparent };
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        row.Children.Add(new TextBlock { Text = name });
        value.HorizontalAlignment = HorizontalAlignment.Right;
        row.Children.Add(value);
        Grid.SetRow(slider, 1);
        slider.Margin = new Thickness(-6, 0, -6, 0);
        row.Children.Add(slider);
        return row;
    }

    private void PaintHistogram(DrawingContext dc)
    {
        if (_histogramCounts is not { } counts)
            return;
        double w = _histogram.ActualWidth, h = _histogram.ActualHeight;
        // The tallest columns (clipped black or white) would flatten the rest: scale to nearly the top.
        var top = Math.Max(1, counts.SelectMany(c => c.Skip(1).Take(254)).OrderDescending().ElementAt(8)) * 1.05;
        foreach (var (channel, color) in new[] { (3, Color.FromArgb(0x60, 0x9A, 0xA1, 0xAB)), (0, Color.FromArgb(0x70, 0xE5, 0x39, 0x35)), (1, Color.FromArgb(0x70, 0x43, 0xA0, 0x47)), (2, Color.FromArgb(0x80, 0x1E, 0x88, 0xE5)) })
        {
            var shape = new StreamGeometry();
            using (var ctx = shape.Open())
            {
                ctx.BeginFigure(new Point(0, h), true, true);
                for (var i = 0; i < 256; i++)
                    ctx.LineTo(new Point(w * i / 255, h - 3 - Math.Min(1, counts[channel][i] / top) * (h - 6)), false, false);
                ctx.LineTo(new Point(w, h), false, false);
            }
            dc.DrawGeometry(new SolidColorBrush(color), null, shape);
        }
    }

    /// <summary>The filters shown on this very picture.</summary>
    private void MakeThumbnails()
    {
        double k = 128.0 / Math.Max(_preview.PixelWidth, _preview.PixelHeight);
        var small = ImageIO.Resize(_preview, Math.Max(1, (int)(_preview.PixelWidth * k)), Math.Max(1, (int)(_preview.PixelHeight * k)));
        foreach (var (name, look) in Looks)
        {
            var image = Develop(small, Untouched with { Adjust = look }, first: false).Image;
            var content = new StackPanel();
            content.Children.Add(new Border { Width = 56, Height = 44, CornerRadius = new CornerRadius(3), Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill } });
            content.Children.Add(new TextBlock { Text = name, FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 56, Margin = new Thickness(0, 3, 0, 0) });
            var button = Push(name, () => Change(_doc with { Adjust = look }), name);
            button.Content = content;
            button.Padding = new Thickness(3);
            button.Margin = new Thickness(0, 0, 2, 4);
            button.Background = Brushes.Transparent;
            button.BorderThickness = new Thickness(1.5);
            _looks.Children.Add(button);
            void Mark() => button.BorderBrush = _doc.Adjust == look ? EditorTheme.Accent : Brushes.Transparent;
            _adjustSync.Add(Mark);
            Mark();
        }
    }

    // ---- layers ----

    private StackPanel LayersPage()
    {
        var page = new StackPanel { Margin = new Thickness(10, 6, 10, 14) };
        page.Children.Add(_layerList);

        _opacity.ValueChanged += (_, _) =>
        {
            _opacityLabel.Text = T($"%{_opacity.Value:0}", $"{_opacity.Value:0}%");
            if (_quiet)
                return;
            var opacity = _opacity.Value / 100;
            CommitText();
            if (_selected is { } id)
                ChangeLayer(id, l => l with { Opacity = opacity }, "opacity");
        };
        _layerTools.Children.Add(Labeled(T("Opaklık", "Opacity"), _opacityLabel, _opacity));
        var row = Row(
            Glyph("\uE70E", T("Öne getir (Ctrl+])", "Bring forward (Ctrl+])"), () => Restack(1)),
            Glyph("\uE70D", T("Arkaya gönder (Ctrl+[)", "Send backward (Ctrl+[)"), () => Restack(-1)),
            Glyph("\uE8C8", T("Çoğalt (Ctrl+J)", "Duplicate (Ctrl+J)"), DuplicateSelected),
            Glyph("\uE74D", T("Sil (Del)", "Delete (Del)"), DeleteSelected));
        _layerTools.Children.Add(row);
        page.Children.Add(_layerTools);

        var add = Push(T("Resim ekle…", "Add a picture…"), AddPictureFile, T("Logo, imza, başka bir fotoğraf. Pencereye sürükleyebilir ya da Ctrl+V ile yapıştırabilirsin.", "A logo, a signature, another photo. You can also drop it on the window or paste with Ctrl+V."));
        add.Margin = new Thickness(0, 12, 0, 0);
        page.Children.Add(add);
        return page;
    }

    private void BuildLayerList()
    {
        var state = (_doc.Layers, _selected);
        if (state.Equals(_layersFor))
            return;
        _layersFor = state;
        _layerList.Children.Clear();
        foreach (var layer in _doc.Layers.Reverse())
            _layerList.Children.Add(LayerRow(layer.Name, layer.Visible, layer.Id == _selected, LayerIcon(layer),
                () => { Select(layer.Id); if (_tool != EditorTool.Move) PickTool(EditorTool.Move); },
                () => { CommitText(); ChangeLayer(layer.Id, l => l with { Visible = !l.Visible }); }));
        _layerList.Children.Add(LayerRow(T("Fotoğraf", "Photo"), true, false, new Border { Width = 26, Height = 20, CornerRadius = new CornerRadius(2), Background = new ImageBrush(_developed) { Stretch = Stretch.UniformToFill } }, null, null));
        if (_doc.Layers.Count == 0)
            _layerList.Children.Add(Note(T("Çizdiğin, yazdığın ve eklediğin her şey burada ayrı bir katman olur; sonradan taşıyabilir, değiştirebilir ya da silebilirsin.", "Everything you draw, write and add becomes a layer here, to move, change or delete later.")));
    }

    private static UIElement LayerIcon(ImageLayer layer)
    {
        if (layer.Kind == LayerKind.Image)
            return new Border { Width = 26, Height = 20, CornerRadius = new CornerRadius(2), Background = new ImageBrush(layer.Picture) { Stretch = Stretch.UniformToFill } };
        // The tool's icon in the layer's color: a thin stroke shrunk to this size could not be seen.
        var color = new Control { Foreground = layer.Kind == LayerKind.Mosaic ? Palette.Text : new SolidColorBrush(layer.Color) };
        var icon = LineIcon(Tools.First(t => t.Tool is not (EditorTool.Move or EditorTool.Hand or EditorTool.Crop or EditorTool.Heal or EditorTool.Picker) && KindOf(t.Tool) == layer.Kind).Icon, color);
        icon.Width = icon.Height = 14;
        return new Border { Width = 26, Height = 20, CornerRadius = new CornerRadius(2), Background = EditorTheme.Desk, Child = icon };
    }

    private Border LayerRow(string name, bool visible, bool selected, UIElement icon, Action? select, Action? toggle)
    {
        var row = new DockPanel();
        var eye = Glyph(visible ? "\uE7B3" : "\uED1A", T("Göster / gizle", "Show / hide"), () => toggle?.Invoke());
        eye.IsEnabled = toggle is not null;
        row.Children.Add(eye);
        row.Children.Add(icon);
        row.Children.Add(new TextBlock { Text = name, Margin = new Thickness(8, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = selected ? Brushes.White : visible ? Palette.Text : Palette.Muted });
        if (selected)
            eye.Foreground = Brushes.White;
        var box = new Border { Child = row, Background = selected ? EditorTheme.Accent : EditorTheme.Bar, BorderBrush = EditorTheme.Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Height = 34, Margin = new Thickness(0, 0, 0, 3), Padding = new Thickness(2, 0, 4, 0) };
        if (select is not null)
            box.MouseLeftButtonDown += (_, _) => select();
        return box;
    }

    private void Select(Guid? id)
    {
        CommitText();
        if (_selected == id)
            return;
        _selected = id;
        Refresh();
        _stage.InvalidateVisual();
    }

    // ---- size and format ----

    private StackPanel SizePage()
    {
        var page = new StackPanel { Margin = new Thickness(14, 2, 14, 14) };
        page.Children.Add(Heading(T("Boyut", "Size")));
        _width.TextChanged += (_, _) => Typed(width: true);
        _height.TextChanged += (_, _) => Typed(width: false);
        _width.LostKeyboardFocus += (_, _) => Refresh();
        _height.LostKeyboardFocus += (_, _) => Refresh();
        TextBlock Between(string text) => new() { Text = text, Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = Palette.Muted };
        page.Children.Add(Row(_width, Between("×"), _height, Between("px")));
        _lock.Margin = new Thickness(0, 8, 0, 8);
        _lock.Click += (_, _) =>
        {
            if (_lock.IsChecked == true && _doc.ScaleX != _doc.ScaleY)
                Change(_doc with { ScaleY = _doc.ScaleX });
        };
        page.Children.Add(_lock);
        var presets = new UniformGrid { Columns = 4 };
        foreach (var (label, percent, longSide) in SizePresets)
        {
            var button = Push(percent > 0 ? T(label, $"{percent}%") : label, () => PresetSize(percent, longSide), longSide > 0 ? T($"Uzun kenar {longSide} px", $"Longest side {longSide} px") : null);
            button.Margin = new Thickness(0, 0, 4, 4);
            presets.Children.Add(button);
        }
        page.Children.Add(presets);

        page.Children.Add(Heading(T("Dosya biçimi", "File format")));
        var same = SameExtension(_files[0]).ToUpperInvariant();
        _format.ItemsSource = new[] { T($"Aynı ({same})", $"Same ({same})"), "PNG", "JPG", "WebP" };
        _format.SelectedIndex = 0;
        _format.Height = 28;
        _format.Margin = new Thickness(0, 0, 0, 10);
        _format.SelectionChanged += (_, _) => Refresh();
        page.Children.Add(_format);
        _quality.ValueChanged += (_, _) => Refresh();
        _qualityRow.Children.Add(Labeled(T("Kalite", "Quality"), _qualityLabel, _quality));
        page.Children.Add(_qualityRow);
        return page;
    }

    // ---- the options bar ----

    internal void PickTool(EditorTool tool)
    {
        CommitText();
        var cropping = _tool == EditorTool.Crop || tool == EditorTool.Crop;
        _tool = tool;
        for (var i = 0; i < _toolButtons.Count; i++)
            _toolButtons[i].IsChecked = Tools[i].Tool == tool;
        Tell(Tools.First(t => t.Tool == tool).Hint);
        UpdateCursor();
        Refresh();
        // In and out of the crop tool the picture shown changes size.
        if (cropping)
            FitView();
        _stage.InvalidateVisual();
    }

    /// <summary>The layer the options act on: the one being written or selected, else none and they set up the tool.</summary>
    private ImageLayer? Styled => _writing ?? (_tool == EditorTool.Move ? Selected : null);

    private void BuildOptions()
    {
        var target = Styled;
        LayerKind? kind = target?.Kind ?? (_tool is EditorTool.Move or EditorTool.Hand or EditorTool.Crop or EditorTool.Heal or EditorTool.Picker ? null : KindOf(_tool));
        var state = (_tool, target?.Id, kind);
        if (_optionsFor != state)
        {
            _optionsFor = state;
            _options.Children.Clear();
            _optionSync.Clear();
            var name = target is null ? Tools.First(t => t.Tool == _tool).Name : target.Kind == LayerKind.Text ? T("Metin", "Text") : target.Name;
            _options.Children.Add(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) });
            if (_tool == EditorTool.Crop)
                CropOptions();
            else if (_tool == EditorTool.Heal)
                SizeOption(null);
            else if (_tool == EditorTool.Picker)
                ColorOption();
            else if (kind is { } k)
                StyleOptions(k);
            if (_tool == EditorTool.Move && target is not null)
                Option(Push(T("Sil", "Delete"), DeleteSelected, "Del"));
        }
        // Filling a slider in must not count as moving it.
        var quiet = _quiet;
        _quiet = true;
        try
        {
            foreach (var sync in _optionSync)
                sync();
        }
        finally
        {
            _quiet = quiet;
        }
    }

    private void Option(FrameworkElement element, double gap = 10)
    {
        element.Margin = new Thickness(0, 0, gap, 0);
        element.VerticalAlignment = VerticalAlignment.Center;
        _options.Children.Add(element);
    }

    private void CropOptions()
    {
        var ratio = new ComboBox { Width = 96, Height = 28, ItemsSource = Ratios.Select(r => r.Label).ToList(), ToolTip = T("Kırpma oranı", "Crop ratio") };
        ratio.SelectionChanged += (_, _) => { if (!_quiet && ratio.SelectedIndex >= 0) PickRatio(ratio.SelectedIndex); };
        _optionSync.Add(() => ratio.SelectedIndex = Array.FindIndex(Ratios, r => Math.Abs(r.Ratio - _doc.Ratio) < 1e-6));
        Option(ratio);
        Option(Push("⟲", () => Turn(right: false), T("Sola döndür (Shift+R)", "Rotate left (Shift+R)")), 3);
        Option(Push("⟳", () => Turn(right: true), T("Sağa döndür (R)", "Rotate right (R)")), 3);
        Option(Push("⇆", () => Mirror(horizontal: true), T("Yatay çevir", "Flip horizontally")), 3);
        Option(Push("⇅", () => Mirror(horizontal: false), T("Dikey çevir", "Flip vertically")), 14);

        Option(new TextBlock { Text = T("Düzelt", "Straighten"), Foreground = Palette.Muted }, 6);
        var angle = new Slider { Width = 170, Minimum = -ImageTurn.MaxAngle, Maximum = ImageTurn.MaxAngle, TickFrequency = 0.1, IsSnapToTickEnabled = true, ToolTip = T("Eğik ufku düzelt; boş köşe kalmasın diye resim biraz kırpılır.", "Straighten a tilted horizon; the picture is cropped a little so no empty corners show.") };
        var label = new TextBlock { Width = 42 };
        angle.ValueChanged += (_, _) => { if (!_quiet) Change(_doc with { Turn = _doc.Turn with { Angle = Math.Round(angle.Value, 1) } }, "angle"); };
        angle.PreviewMouseLeftButtonDown += (_, _) => { _straightening = true; _stage.InvalidateVisual(); };
        angle.PreviewMouseLeftButtonUp += (_, _) => { _straightening = false; _stage.InvalidateVisual(); };
        _optionSync.Add(() => { angle.Value = _doc.Turn.Angle; label.Text = _doc.Turn.Angle.ToString("+0.0;-0.0;0", CultureInfo.CurrentCulture) + "°"; });
        Option(angle, 4);
        Option(label, 2);
        Option(Push("0°", () => Change(_doc with { Turn = _doc.Turn with { Angle = 0 } }), T("Eğimi sıfırla", "No tilt")), 14);

        Option(Push(T("Ortala", "Center"), CenterCrop), 4);
        Option(Push(T("Kırpmayı kaldır", "Clear crop"), ClearCrop, "Del"), 4);
        var done = Push(T("Uygula", "Apply"), () => PickTool(EditorTool.Move), "Enter");
        done.Background = EditorTheme.Accent;
        done.Foreground = Brushes.White;
        Option(done);
    }

    private void StyleOptions(LayerKind kind)
    {
        if (kind is LayerKind.Image or LayerKind.Mosaic)
            return;
        ColorOption();
        if (kind == LayerKind.Text)
        {
            var fonts = new ComboBox { Width = 160, Height = 28, MaxDropDownHeight = 420, ItemsSource = Fonts.SystemFontFamilies.Select(f => f.Source).Order(StringComparer.CurrentCultureIgnoreCase).ToList(), ToolTip = T("Yazı tipi", "Font") };
            fonts.SelectionChanged += (_, _) =>
            {
                if (_quiet || fonts.SelectedItem is not string font)
                    return;
                _font = font;
                Restyle(l => l with { Font = font }, "font");
            };
            _optionSync.Add(() => fonts.SelectedItem = Styled?.Font ?? _font);
            Option(fonts, 6);
            Check(T("Kalın", "Bold"), () => Styled?.Bold ?? _bold, on => { _bold = on; Restyle(l => l with { Bold = on }); });
        }
        SizeOption(kind);
        if (kind is LayerKind.Box or LayerKind.Ellipse or LayerKind.Text)
        {
            var text = kind == LayerKind.Text;
            Check(text ? T("Dış çizgi", "Outline") : T("Dolu", "Filled"), () => Styled?.Filled ?? (text ? _outlined : _filled), on =>
            {
                if (text)
                    _outlined = on;
                else
                    _filled = on;
                Restyle(l => l with { Filled = on });
            });
        }
    }

    private void Check(string name, Func<bool> get, Action<bool> set)
    {
        var box = new CheckBox { Content = name };
        box.Click += (_, _) => set(box.IsChecked == true);
        _optionSync.Add(() => box.IsChecked = get());
        Option(box, 14);
    }

    /// <summary>Applies a look to the text being written or the selected layer; without either only the tool's own setting changed.</summary>
    private void Restyle(Func<ImageLayer, ImageLayer> change, string? key = null)
    {
        if (_writing is not null)
        {
            _writing = change(_writing);
            PlaceTextBox();
            BuildOptions();
            _text?.Focus();
        }
        else if (Styled is { } layer)
        {
            ChangeLayer(layer.Id, change, key);
        }
        else
        {
            Refresh();
            _stage.InvalidateVisual();
        }
    }

    private void SizeOption(LayerKind? kind)
    {
        Option(new TextBlock { Text = kind is LayerKind.Brush or LayerKind.Marker or LayerKind.Line or LayerKind.Arrow or LayerKind.Box or LayerKind.Ellipse ? T("Kalınlık", "Thickness") : T("Boyut", "Size"), Foreground = Palette.Muted }, 6);
        // Squared, so small sizes are as easy to hit as big ones.
        var most = MostSize(kind);
        var slider = new Slider { Width = 130, Maximum = 1, SmallChange = 0.02, LargeChange = 0.05 };
        var label = new TextBlock { Width = 48 };
        slider.ValueChanged += (_, _) => { if (!_quiet) SetSize(1 + slider.Value * slider.Value * (most - 1)); };
        _optionSync.Add(() =>
        {
            var size = Styled?.Size ?? ToolSize;
            slider.Value = Math.Sqrt(Math.Clamp((size - 1) / Math.Max(1, most - 1), 0, 1));
            label.Text = $"{size:0} px";
        });
        Option(slider, 4);
        Option(label);
    }

    private void SetSize(double size)
    {
        if (Styled is null)
            _sizes[_tool] = size;
        else if (_tool == EditorTool.Text)
            _sizes[EditorTool.Text] = size;
        Restyle(l => l with { Size = size }, "thickness");
    }

    internal void StepSize(int by)
    {
        if (_tool is EditorTool.Crop or EditorTool.Hand or EditorTool.Picker or EditorTool.Mosaic || _tool == EditorTool.Move && Styled is null)
            return;
        var size = Styled?.Size ?? ToolSize;
        SetSize(Math.Clamp(size + by * Math.Max(1, size * 0.12), 1, MostSize(Styled?.Kind ?? KindOf(_tool))));
    }

    internal void SetColor(Color color)
    {
        _color = color;
        Restyle(l => l with { Color = color }, "color");
    }

    // ---- choosing a color ----

    private static Button Swatch(Color color, Action onClick, double size = 20)
    {
        var button = Push("", onClick, $"#{color.R:X2}{color.G:X2}{color.B:X2}");
        button.Width = button.Height = size;
        button.MinHeight = 0;
        button.Padding = new Thickness(0);
        button.Background = new SolidColorBrush(color);
        return button;
    }

    private void ColorOption()
    {
        var current = Swatch(_color, () => { }, 28);
        current.ToolTip = T("Başka renk seç", "Choose another color");
        var popup = new Popup { PlacementTarget = current, Placement = PlacementMode.Bottom, VerticalOffset = 6, StaysOpen = false, AllowsTransparency = true };
        current.Click += (_, _) =>
        {
            popup.Child = new Border { Background = EditorTheme.Bar, BorderBrush = EditorTheme.Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(10), Child = ColorField(Styled?.Color ?? _color) };
            popup.IsOpen = true;
        };
        _optionSync.Add(() => current.Background = new SolidColorBrush(Styled?.Color ?? _color));
        Option(current, 8);
        _options.Children.Add(popup);
        foreach (var color in Swatches)
            Option(Swatch(color, () => SetColor(color)), 3);
        ((FrameworkElement)_options.Children[^1]).Margin = new Thickness(0, 0, 14, 0);
    }

    /// <summary>Saturation across, brightness down, the hue below, and the code to type or copy.</summary>
    private StackPanel ColorField(Color start)
    {
        const double width = 220, height = 140;
        var (hue, saturation, value) = ToHsv(start);
        var plain = new SolidColorBrush();
        var ring = new System.Windows.Shapes.Ellipse { Width = 12, Height = 12, Stroke = Brushes.White, StrokeThickness = 2, IsHitTestVisible = false, Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 3, ShadowDepth = 0 } };
        var marks = new Canvas { Children = { ring } };
        var field = new Grid { Width = width, Height = height, ClipToBounds = true, Cursor = Cursors.Cross, Background = plain };
        field.Children.Add(new Border { Background = new LinearGradientBrush(Colors.White, Color.FromArgb(0, 255, 255, 255), 0) });
        field.Children.Add(new Border { Background = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Colors.Black, 90) });
        field.Children.Add(marks);
        var hues = new Slider { Maximum = 360, Value = hue, Margin = new Thickness(-6, 8, -6, 6), Background = Gradient(0xFF0000, 0xFFFF00, 0x00FF00, 0x00FFFF, 0x0000FF, 0xFF00FF, 0xFF0000) };
        var code = new TextBox { Width = 90, HorizontalAlignment = HorizontalAlignment.Left };
        var filling = false;

        void Show(bool withCode = true)
        {
            filling = true;
            plain.Color = FromHsv(hue, 1, 1);
            Canvas.SetLeft(ring, saturation * width - 6);
            Canvas.SetTop(ring, (1 - value) * height - 6);
            hues.Value = hue;
            var c = FromHsv(hue, saturation, value);
            if (withCode)
                code.Text = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
            filling = false;
        }
        void Pick(Point p)
        {
            saturation = Math.Clamp(p.X / width, 0, 1);
            value = 1 - Math.Clamp(p.Y / height, 0, 1);
            Show();
            SetColor(FromHsv(hue, saturation, value));
        }
        field.MouseLeftButtonDown += (_, e) => { field.CaptureMouse(); Pick(e.GetPosition(field)); };
        field.MouseMove += (_, e) => { if (field.IsMouseCaptured) Pick(e.GetPosition(field)); };
        field.MouseLeftButtonUp += (_, _) => field.ReleaseMouseCapture();
        hues.ValueChanged += (_, _) =>
        {
            if (filling)
                return;
            hue = hues.Value;
            Show();
            SetColor(FromHsv(hue, saturation, value));
        };
        code.TextChanged += (_, _) =>
        {
            var hex = code.Text.Trim().TrimStart('#');
            if (filling || hex.Length != 6 || !int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
                return;
            (hue, saturation, value) = ToHsv(Rgb(rgb));
            Show(withCode: false);
            SetColor(Rgb(rgb));
        };
        Show();
        return new StackPanel { Children = { field, hues, code } };
    }

    internal static (double H, double S, double V) ToHsv(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        var h = d == 0 ? 0 : max == r ? (g - b) / d + 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        return (h % 6 * 60, max == 0 ? 0 : d / max, max);
    }

    internal static Color FromHsv(double h, double s, double v)
    {
        byte Channel(double n)
        {
            var k = (n + h / 60) % 6;
            return (byte)Math.Round(255 * (v - v * s * Math.Clamp(Math.Min(k, 4 - k), 0, 1)));
        }
        return Color.FromRgb(Channel(5), Channel(3), Channel(1));
    }

    // ---- filling the controls in ----

    /// <summary>Brings every control in line with the edit.</summary>
    private void Refresh()
    {
        if (!IsLoaded || _quiet)
            return;
        var edit = Current;
        var crop = CropPixels(Base, edit.Crop);
        var size = OutputSize(crop, edit);
        _quiet = true;
        try
        {
            if (_typing != _width)
                _width.Text = size.W.ToString(CultureInfo.CurrentCulture);
            if (_typing != _height)
                _height.Text = size.H.ToString(CultureInfo.CurrentCulture);
            foreach (var sync in _adjustSync)
                sync();
            _undoButton.IsEnabled = _undo.Count > 0;
            _redoButton.IsEnabled = _redo.Count > 0;
            _layerTools.IsEnabled = Selected is not null;
            _layerTools.Opacity = Selected is null ? 0.45 : 1;
            _opacity.Value = (Selected?.Opacity ?? 1) * 100;
            _opacityLabel.Text = T($"%{_opacity.Value:0}", $"{_opacity.Value:0}%");
            BuildLayerList();
            BuildOptions();
        }
        finally
        {
            _quiet = false;
        }

        var format = OutputExtension(_files[0], edit.Format);
        _qualityRow.Visibility = format is "jpg" or "webp" ? Visibility.Visible : Visibility.Collapsed;
        _qualityLabel.Text = edit.Quality.ToString(CultureInfo.CurrentCulture);

        var percent = 100.0 * size.W / crop.W;
        var lines = new List<string>
        {
            T($"Kaynak: {_image.PixelWidth} × {_image.PixelHeight} px", $"Source: {_image.PixelWidth} × {_image.PixelHeight} px"),
            T($"Sonuç: {size.W} × {size.H} px (%{percent:0}) · {format.ToUpperInvariant()}", $"Result: {size.W} × {size.H} px ({percent:0}%) · {format.ToUpperInvariant()}"),
        };
        if (percent > 100.5)
            lines.Add(T("Büyütülüyor: ayrıntı eklenmez, resim yumuşar.", "Enlarging: no detail is added, the picture gets softer."));
        if (edit.Cutout is not null && edit.Backdrop is null && format is "jpg" or "bmp")
            lines.Add(T("Bu biçimde saydamlık olmaz, arka plan beyaz olur. Saydam kalsın dersen Boyut sekmesinden PNG seç.", "This format has no transparency, the background turns white. For a transparent one pick PNG under Size."));
        var tooBig = TooBig(size);
        if (tooBig)
            lines.Add(T($"Çok büyük: en fazla {MaxSide} px kenar ve {MaxPixels / 1_000_000} megapiksel.", $"Too big: at most {MaxSide} px a side and {MaxPixels / 1_000_000} megapixels."));
        _info.Text = string.Join("\n", lines);
        _info.Foreground = tooBig ? Brushes.IndianRed : Palette.Muted;
        var unchanged = _files.Count == 1 && !Touched(edit) && edit.Format == Format.Same && size.W == _image.PixelWidth && size.H == _image.PixelHeight;
        _save.IsEnabled = !tooBig && !unchanged;

        if (_fit)
            ViewChanged();
        else
            PlaceTextBox();
    }

    // ---- small parts ----

    private static TextBlock Heading(string text) =>
        new() { Text = text, FontWeight = FontWeights.SemiBold, FontSize = 12.5, Margin = new Thickness(0, 14, 0, 7) };

    private static TextBlock Note(string text) =>
        new() { Text = text, Foreground = Palette.Muted, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 6) };

    private static StackPanel Row(params UIElement[] children)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var child in children)
            row.Children.Add(child);
        return row;
    }

    private static Button Push(string label, Action onClick, string? tip = null)
    {
        var button = new Button { Content = label, ToolTip = tip, MinHeight = 26 };
        button.Click += (_, _) => onClick();
        return button;
    }

    private static Button Quiet(string label, Action onClick, string? tip = null)
    {
        var button = Push(label, onClick, tip);
        button.Background = button.BorderBrush = Brushes.Transparent;
        button.Padding = new Thickness(7, 2, 7, 2);
        return button;
    }

    private static Button Glyph(string glyph, string tip, Action onClick)
    {
        var button = Quiet(glyph, onClick, tip);
        button.FontFamily = EditorTheme.Icons;
        button.FontSize = 14;
        return button;
    }
}
