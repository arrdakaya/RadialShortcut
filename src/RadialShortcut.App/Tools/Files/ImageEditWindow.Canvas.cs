using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using RadialShortcut.Core;

namespace RadialShortcut.App.Tools;

internal enum EditorTool { Move, Hand, Crop, Heal, Brush, Marker, Line, Arrow, Box, Ellipse, Text, Number, Mosaic, Picker }

/// <summary>The picture in the middle: showing it, zooming, and what the mouse does with each tool.</summary>
internal sealed partial class ImageEditWindow
{
    private enum Drag { None, Pan, Crop, Draw, Heal, Move, Scale, Side, Rotate, Pick }

    /// <summary>An element that draws itself with a callback.</summary>
    private sealed class Stage : FrameworkElement
    {
        public Action<DrawingContext>? Paint { get; init; }

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // so the mouse finds it everywhere
            Paint?.Invoke(dc);
        }
    }

    private Stage _stage = null!;
    private readonly Canvas _overlay = new() { ClipToBounds = true };
    private readonly DispatcherTimer _sharpTimer = new() { Interval = TimeSpan.FromMilliseconds(300) };

    private EditorTool _tool = EditorTool.Move;
    private double _zoom = 1; // screen DIPs per pixel of the turned picture
    private Vector _pan;
    private bool _fit = true;
    private bool _space, _comparing;
    private Point? _mouse;

    private Drag _drag;
    private Point _from; // where the drag began, in pixels of the turned picture
    private Point _fromScreen;
    private Vector _fromPan;
    private Edit _before = Untouched;
    private ImageLayer? _held; // the dragged layer as it was, or the one being drawn
    private CropEdges _edges;
    private Point _anchor;
    private Point _corner;
    private readonly List<Point> _trail = [];
    private bool _healing;

    private TextBox? _text;
    private ImageLayer? _writing; // the text layer in the box
    private bool _rewriting; // it was there before

    private BitmapSource _developed;
    private bool _developing, _developAgain;
    private Edit? _developedFor;
    private BitmapSource? _sharp;
    private Edit? _sharpFor;
    private bool _sharpening;
    private (BitmapSource Of, BitmapSource Small)? _cutoutPreview;
    private (BitmapSource Of, BitmapSource Blocks)? _mosaic;

    private void SetUpCanvas()
    {
        _stage = new Stage { Paint = Paint, ClipToBounds = true };
        _stage.MouseDown += OnDown;
        _stage.MouseMove += OnMove;
        _stage.MouseUp += (_, _) => EndDrag();
        _stage.LostMouseCapture += (_, _) => EndDrag();
        _stage.MouseLeave += (_, _) => { _mouse = null; _stage.InvalidateVisual(); };
        _stage.MouseWheel += (_, e) => ZoomAt(Math.Pow(1.0015, e.Delta), e.GetPosition(_stage));
        _stage.SizeChanged += (_, _) => ViewChanged();
        _sharpTimer.Tick += (_, _) => { _sharpTimer.Stop(); _ = SharpenViewAsync(); };
    }

    // ---- places ----

    /// <summary>The picture's own size in pixels.</summary>
    private Size Source => new(_image.PixelWidth, _image.PixelHeight);

    /// <summary>The turned and straightened picture's size, in the full picture's pixels.</summary>
    private (double W, double H) Base => _doc.Turn.Straightened(_image.PixelWidth, _image.PixelHeight);

    private double Aspect => Base.W / Base.H;

    /// <summary>The chosen crop ratio in pixels; 0 for free.</summary>
    private double RatioValue => _doc.Ratio < 0 ? Aspect : _doc.Ratio;

    private Rect Kept
    {
        get
        {
            var (w, h) = Base;
            return _doc.Crop is { } c ? new Rect(c.X * w, c.Y * h, c.Width * w, c.Height * h) : new Rect(0, 0, w, h);
        }
    }

    /// <summary>The crop tool shows the whole picture, the others only what is kept.</summary>
    private Rect Shown => _tool == EditorTool.Crop ? new Rect(0, 0, Base.W, Base.H) : Kept;

    private Matrix ToBase => TurnMatrix(_doc.Turn, Source);

    private Matrix FromBase
    {
        get
        {
            var m = ToBase;
            m.Invert();
            return m;
        }
    }

    private Matrix View => new(_zoom, 0, 0, _zoom, _pan.X, _pan.Y);

    private Point BasePoint(Point screen) => new((screen.X - _pan.X) / _zoom, (screen.Y - _pan.Y) / _zoom);

    internal Point ScreenPoint(Point p) => new(p.X * _zoom + _pan.X, p.Y * _zoom + _pan.Y);

    /// <summary>The layer's placement after a move given in the turned picture's pixels.</summary>
    private Matrix InBase(ImageLayer layer, Matrix by) => layer.ToSource * ToBase * by * FromBase;

    private double Dpi => VisualTreeHelper.GetDpi(this).DpiScaleX;

    // ---- zoom ----

    private void FitView()
    {
        _fit = true;
        ViewChanged();
    }

    private void ActualSize()
    {
        ZoomAt(1 / Dpi / _zoom, null);
    }

    private void ZoomAt(double factor, Point? at)
    {
        var p = at ?? new Point(_stage.ActualWidth / 2, _stage.ActualHeight / 2);
        var zoom = Math.Clamp(_zoom * factor, 0.01, 32 / Dpi);
        _pan = (Vector)p - ((Vector)p - _pan) * (zoom / _zoom);
        _zoom = zoom;
        _fit = false;
        ViewChanged();
    }

    private void ViewChanged()
    {
        if (_stage.ActualWidth < 1 || _stage.ActualHeight < 1)
            return;
        var shown = Shown;
        double width = _stage.ActualWidth, height = _stage.ActualHeight;
        if (_fit)
        {
            _zoom = Math.Min(4 / Dpi, Math.Min(Math.Max(40, width - 56) / shown.Width, Math.Max(40, height - 56) / shown.Height));
            _pan = new Vector(width / 2 - (shown.X + shown.Width / 2) * _zoom, height / 2 - (shown.Y + shown.Height / 2) * _zoom);
        }
        else
        {
            // Some of the picture always stays in sight.
            const double keep = 80;
            _pan.X = Math.Clamp(_pan.X, Math.Min(keep, width / 2) - shown.Right * _zoom, width - Math.Min(keep, width / 2) - shown.X * _zoom);
            _pan.Y = Math.Clamp(_pan.Y, Math.Min(keep, height / 2) - shown.Bottom * _zoom, height - Math.Min(keep, height / 2) - shown.Y * _zoom);
        }
        // Close up the pixels themselves are of interest, not a smooth guess between them.
        RenderOptions.SetBitmapScalingMode(_stage, _zoom * Dpi >= 4 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
        _zoomLabel.Text = T($"%{_zoom * Dpi * 100:0}", $"{_zoom * Dpi * 100:0}%");
        PlaceTextBox();
        _stage.InvalidateVisual();
        _sharpTimer.Stop();
        _sharpTimer.Start();
    }

    // ---- developing in the background ----

    /// <summary>True when both edits have the same pixels before turning and layers.</summary>
    private static bool SamePixels(Edit a, Edit b) => ReferenceEquals(a.Cutout, b.Cutout) && ReferenceEquals(a.Patches, b.Patches)
        && a.Adjust with { Vignette = 0 } == b.Adjust with { Vignette = 0 };

    private async void DevelopSoon()
    {
        _stage.InvalidateVisual();
        if (_developing)
        {
            _developAgain = true;
            return;
        }
        if (_developedFor is not null && SamePixels(_developedFor, _doc))
            return;
        _developing = true;
        do
        {
            _developAgain = false;
            var doc = _doc;
            var small = SmallSource(doc);
            var (image, pixels, histogram) = await Task.Run(() =>
            {
                var (image, pixels) = Develop(small, doc, first: true, _preview.PixelWidth / Source.Width, _preview.PixelHeight / Source.Height, wantPixels: true);
                return (image, pixels!, PhotoAdjust.Histogram(pixels!));
            });
            if (_closed)
                return;
            _developed = image;
            _developedFor = doc;
            _histogramCounts = histogram;
            _histogram.InvalidateVisual();
            _stage.InvalidateVisual();
        }
        while (_developAgain && !SamePixels(_developedFor!, _doc));
        _developing = false;
        _sharpTimer.Stop();
        _sharpTimer.Start();
    }

    private BitmapSource SmallSource(Edit doc)
    {
        if (doc.Cutout is not { } cutout)
            return _preview;
        if (_cutoutPreview is not { } known || !ReferenceEquals(known.Of, cutout))
            _cutoutPreview = known = (cutout, ReferenceEquals(_preview, _image) ? cutout : ImageIO.Resize(cutout, _preview.PixelWidth, _preview.PixelHeight));
        return known.Small;
    }

    /// <summary>Zoomed in past what the small copy holds, the full picture is developed and shown instead.</summary>
    private async Task SharpenViewAsync()
    {
        var wanted = !ReferenceEquals(_preview, _image) && _zoom * Dpi > _preview.PixelWidth / Source.Width * 1.1;
        if (!wanted)
        {
            (_sharp, _sharpFor) = (null, null);
            return;
        }
        if (_sharpening || _sharpFor is not null && SamePixels(_sharpFor, _doc))
            return;
        _sharpening = true;
        var doc = _doc;
        var image = await Task.Run(() => Develop(_image, doc, first: true).Image);
        _sharpening = false;
        if (_closed)
            return;
        (_sharp, _sharpFor) = (image, doc);
        _stage.InvalidateVisual();
        if (!SamePixels(doc, _doc))
            _sharpTimer.Start();
    }

    // ---- drawing ----

    private static readonly Brush Checkers = MakeCheckers();

    private static Brush MakeCheckers()
    {
        var tile = new DrawingGroup();
        tile.Children.Add(new GeometryDrawing(Brushes.White, null, new RectangleGeometry(new Rect(0, 0, 16, 16))));
        tile.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(0xCF, 0xCF, 0xCF)), null, Geometry.Parse("M0,0h8v8h-8z M8,8h8v8h-8z")));
        var brush = new DrawingBrush(tile) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 16, 16), ViewportUnits = BrushMappingMode.Absolute };
        brush.Freeze();
        return brush;
    }

    private void Paint(DrawingContext dc)
    {
        if (_stage.ActualWidth < 1)
            return;
        var doc = _doc;
        var picture = _sharp is not null && _sharpFor is not null && SamePixels(_sharpFor, doc) ? _sharp : _developed;
        if (_comparing)
        {
            doc = doc with { Adjust = default, Layers = [], Backdrop = null, Cutout = null };
            picture = _preview;
        }
        else if (_drag == Drag.Draw && _held is { } drawn)
        {
            doc = doc with { Layers = [.. doc.Layers, drawn] };
        }
        if (_rewriting && _writing is { } hidden)
            doc = doc with { Layers = [.. doc.Layers.Where(l => l.Id != hidden.Id)] };

        BitmapSource? blocks = null;
        if (doc.Layers.Any(l => l is { Kind: LayerKind.Mosaic, Visible: true }))
        {
            if (_mosaic is not { } known || !ReferenceEquals(known.Of, picture))
                _mosaic = known = (picture, Mosaic(picture, Source, doc)!);
            blocks = known.Blocks;
        }

        var shown = Shown;
        var area = new Rect(ScreenPoint(shown.TopLeft), ScreenPoint(shown.BottomRight));
        if (_seeThrough || doc.Cutout is not null)
            dc.DrawRectangle(Checkers, null, area);
        dc.PushClip(new RectangleGeometry(area));
        dc.PushTransform(new MatrixTransform(View));
        DrawScene(dc, picture, Source, doc, Kept, blocks);
        dc.Pop();
        if (_drag == Drag.Heal && _trail.Count > 0)
            PaintTrail(dc);
        dc.Pop();

        if (_tool == EditorTool.Crop)
            PaintCrop(dc, area);
        else if (_tool == EditorTool.Move && !_comparing && _text is null && Selected is { } selected)
            PaintSelection(dc, selected);
        if (_mouse is { } mouse && BrushWidth is > 0 and var brush && !Panning)
        {
            var r = brush * _zoom / 2;
            dc.DrawEllipse(null, new Pen(Brushes.Black, 2) { Brush = new SolidColorBrush(Color.FromArgb(0x90, 0, 0, 0)) }, mouse, r + 1, r + 1);
            dc.DrawEllipse(null, new Pen(Brushes.White, 1), mouse, r, r);
        }
    }

    private void PaintTrail(DrawingContext dc)
    {
        var line = new StreamGeometry();
        using (var ctx = line.Open())
        {
            ctx.BeginFigure(ScreenPoint(_trail[0]), false, false);
            ctx.PolyLineTo([.. _trail.Select(ScreenPoint), ScreenPoint(_trail[^1]) + new Vector(0.01, 0)], true, true);
        }
        var pen = new Pen(new SolidColorBrush(Color.FromArgb(0x80, 0x2F, 0x8C, 0xEB)), ToolSize * _zoom) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        dc.DrawGeometry(null, pen, line);
    }

    private void PaintCrop(DrawingContext dc, Rect all)
    {
        var kept = Kept;
        var r = new Rect(ScreenPoint(kept.TopLeft), ScreenPoint(kept.BottomRight));
        if (_doc.Crop is not null)
            dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(0xA0, 0, 0, 0)), null, new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(all), new RectangleGeometry(r)));

        // Thirds while cropping, a fine grid while straightening to line the horizon up against.
        var cells = _straightening ? 12 : 3;
        var thin = new Pen(new SolidColorBrush(Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF)), 1);
        var grid = _straightening ? all : r;
        for (var i = 1; i < cells; i++)
        {
            double x = grid.X + grid.Width * i / cells, y = grid.Y + grid.Height * i / cells;
            dc.DrawLine(thin, new Point(x, grid.Top), new Point(x, grid.Bottom));
            dc.DrawLine(thin, new Point(grid.Left, y), new Point(grid.Right, y));
        }
        dc.DrawRectangle(null, new Pen(Brushes.White, 1.5), r);

        const double len = 18, thick = 4;
        foreach (var (x, y, sx, sy) in new[] { (r.Left, r.Top, 1, 1), (r.Right, r.Top, -1, 1), (r.Left, r.Bottom, 1, -1), (r.Right, r.Bottom, -1, -1) })
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(x - (sx > 0 ? thick / 2 : len - thick / 2), y - thick / 2, len, thick));
            dc.DrawRectangle(Brushes.White, null, new Rect(x - thick / 2, y - (sy > 0 ? thick / 2 : len - thick / 2), thick, len));
        }
        foreach (var x in new[] { r.Left, r.Right })
            dc.DrawRectangle(Brushes.White, null, new Rect(x - 2, r.Y + r.Height / 2 - 10, 4, 20));
        foreach (var y in new[] { r.Top, r.Bottom })
            dc.DrawRectangle(Brushes.White, null, new Rect(r.X + r.Width / 2 - 10, y - 2, 20, 4));
    }

    /// <summary>The corners clockwise from the top left, the middles of the sides clockwise from the top, and the turning knob, on screen.</summary>
    private (Point[] Corners, Point[] Sides, Point Knob)? Handles(ImageLayer layer)
    {
        var b = layer.Bounds;
        if (b.IsEmpty)
            return null;
        var m = layer.ToSource * ToBase * View;
        Point[] corners = [m.Transform(b.TopLeft), m.Transform(b.TopRight), m.Transform(b.BottomRight), m.Transform(b.BottomLeft)];
        var sides = new Point[4];
        for (var i = 0; i < 4; i++)
            sides[i] = corners[i] + (corners[(i + 1) % 4] - corners[i]) / 2;
        var up = m.Transform(new Vector(0, -1));
        if (up.Length > 0)
            up.Normalize();
        return (corners, sides, sides[0] + up * 26);
    }

    private void PaintSelection(DrawingContext dc, ImageLayer layer)
    {
        if (Handles(layer) is not { } h)
            return;
        var pen = new Pen(EditorTheme.Accent, 1.5);
        for (var i = 0; i < 4; i++)
            dc.DrawLine(pen, h.Corners[i], h.Corners[(i + 1) % 4]);
        dc.DrawLine(pen, h.Sides[0], h.Knob);
        dc.DrawEllipse(Brushes.White, pen, h.Knob, 5, 5);
        foreach (var p in layer.Stretches ? h.Corners.Concat(h.Sides) : h.Corners)
            dc.DrawRectangle(Brushes.White, pen, new Rect(p.X - 4, p.Y - 4, 8, 8));
    }

    // ---- the mouse ----

    private bool Panning => _space || _tool == EditorTool.Hand || _drag == Drag.Pan;

    /// <summary>The width of the round brush under the mouse, for the tools that paint; 0 for the others.</summary>
    private double BrushWidth => _tool switch
    {
        EditorTool.Brush or EditorTool.Heal => ToolSize,
        EditorTool.Marker => ToolSize * 3,
        _ => 0,
    };

    private void UpdateCursor() => _stage.Cursor =
        Panning ? Cursors.Hand
        : _healing ? Cursors.Wait
        : _tool switch
        {
            EditorTool.Move => Cursors.Arrow,
            EditorTool.Text => Cursors.IBeam,
            _ => Cursors.Cross,
        };

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        Press(e.GetPosition(_stage), e.ChangedButton, e.ClickCount);
        e.Handled = true;
    }

    internal void Press(Point screen, MouseButton button = MouseButton.Left, int clicks = 1)
    {
        // A repair on its way must land on the edit it was painted on, not in the middle of another step.
        if (_drag != Drag.None || _healing && button == MouseButton.Left && !Panning)
            return;
        var wasWriting = _text is not null;
        CommitText();
        Focus();
        _fromScreen = screen;
        _from = BasePoint(screen);
        _fromPan = _pan;
        _before = _doc;

        if (button == MouseButton.Middle || button == MouseButton.Left && Panning)
        {
            Begin(Drag.Pan);
            return;
        }
        if (button != MouseButton.Left)
            return;

        switch (_tool)
        {
            case EditorTool.Move:
                GrabLayer(screen, clicks == 2);
                break;
            case EditorTool.Crop:
                _edges = HitCrop(screen);
                Begin(Drag.Crop);
                break;
            case EditorTool.Heal:
                _trail.Clear();
                _trail.Add(_from);
                Begin(Drag.Heal);
                break;
            case EditorTool.Picker:
                Begin(Drag.Pick);
                PickColorAt(_from);
                break;
            case EditorTool.Text:
                if (LayerAt(_from) is { Kind: LayerKind.Text } text)
                    Write(text, existing: true);
                else if (!wasWriting) // the first click elsewhere only finishes the text
                    Write(New(LayerKind.Text) with { Area = new Rect(_from.X, _from.Y - ToolSize * 0.65, 0, 0), Font = _font, Bold = _bold }, existing: false);
                break;
            case EditorTool.Number:
                // After the highest one: with 1 deleted from 1, 2, 3 comes 4, not another 3.
                var next = _doc.Layers.Where(l => l.Kind == LayerKind.Number).Select(l => int.TryParse(l.Text, out var n) ? n : 0).DefaultIfEmpty().Max() + 1;
                AddLayer(New(LayerKind.Number) with { Points = [_from], Text = next.ToString(System.Globalization.CultureInfo.CurrentCulture) });
                break;
            default:
                _held = New(KindOf(_tool)) with { Points = [_from], Area = new Rect(_from, _from) };
                Begin(Drag.Draw);
                break;
        }
    }

    private void Begin(Drag drag)
    {
        _drag = drag;
        _stage.CaptureMouse();
        UpdateCursor();
        _stage.InvalidateVisual();
    }

    private static LayerKind KindOf(EditorTool tool) => tool switch
    {
        EditorTool.Marker => LayerKind.Marker,
        EditorTool.Line => LayerKind.Line,
        EditorTool.Arrow => LayerKind.Arrow,
        EditorTool.Box => LayerKind.Box,
        EditorTool.Ellipse => LayerKind.Ellipse,
        EditorTool.Mosaic => LayerKind.Mosaic,
        EditorTool.Text => LayerKind.Text,
        EditorTool.Number => LayerKind.Number,
        _ => LayerKind.Brush,
    };

    private ImageLayer New(LayerKind kind) => new(kind, FromBase) { Color = _color, Size = ToolSize, Filled = kind == LayerKind.Text ? _outlined : _filled };

    private ImageLayer? LayerAt(Point p)
    {
        for (var i = _doc.Layers.Count - 1; i >= 0; i--)
        {
            var layer = _doc.Layers[i];
            var m = layer.ToSource * ToBase;
            if (!layer.Visible || !m.HasInverse)
                continue;
            m.Invert();
            // Six screen pixels, in the layer's own measure.
            if (layer.Hit(m.Transform(p), 6 / _zoom * Math.Sqrt(Math.Abs(m.Determinant))))
                return layer;
        }
        return null;
    }

    private void GrabLayer(Point screen, bool twice)
    {
        if (Selected is { } selected && Handles(selected) is { } h)
        {
            bool Near(Point p) => (p - screen).Length <= 9;
            _held = selected;
            if (Near(h.Knob))
            {
                var middle = h.Corners[0] + (h.Corners[2] - h.Corners[0]) / 2;
                _anchor = BasePoint(middle);
                Begin(Drag.Rotate);
                return;
            }
            for (var i = 0; i < 4; i++)
            {
                if (!Near(h.Corners[i]))
                    continue;
                _anchor = BasePoint(h.Corners[(i + 2) % 4]);
                _corner = BasePoint(h.Corners[i]);
                Begin(Drag.Scale);
                return;
            }
            for (var i = 0; i < 4 && selected.Stretches; i++)
            {
                if (!Near(h.Sides[i]))
                    continue;
                _edges = i switch { 0 => CropEdges.Top, 1 => CropEdges.Right, 2 => CropEdges.Bottom, _ => CropEdges.Left };
                Begin(Drag.Side);
                return;
            }
        }

        var hit = LayerAt(_from);
        Select(hit?.Id);
        if (hit is null)
        {
            Begin(Drag.Pan); // nothing here to move but the view
            return;
        }
        if (twice && hit.Kind == LayerKind.Text)
        {
            Write(hit, existing: true);
            return;
        }
        _held = hit;
        Begin(Drag.Move);
    }

    private CropEdges HitCrop(Point screen)
    {
        var (w, h) = Base;
        var p = BasePoint(screen);
        var whole = _doc.Crop is null;
        var area = _doc.Crop ?? new CropArea(0, 0, 1, 1);
        var hit = area.HitTest(p.X / w, p.Y / h, 10 / _zoom / w, 10 / _zoom / h);
        return whole && hit == CropEdges.Move ? CropEdges.None : hit;
    }

    private static bool ShiftDown => Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);

    private void OnMove(object sender, MouseEventArgs e) => DragTo(e.GetPosition(_stage));

    internal void DragTo(Point screen)
    {
        var p = BasePoint(screen);
        _mouse = screen;
        switch (_drag)
        {
            case Drag.None:
                Hover(screen);
                if (BrushWidth > 0)
                    _stage.InvalidateVisual();
                return;
            case Drag.Pan:
                _pan = _fromPan + (screen - _fromScreen);
                if (_pan != _fromPan)
                    _fit = false;
                ViewChanged();
                return;
            case Drag.Pick:
                PickColorAt(p);
                return;
            case Drag.Crop:
                DragCrop(p);
                return;
            case Drag.Heal:
                if ((p - _trail[^1]).Length * _zoom >= 1.5)
                    _trail.Add(p);
                break;
            case Drag.Draw:
                Draw(p);
                break;
            case Drag.Move or Drag.Scale or Drag.Rotate or Drag.Side when _held is { } held:
                var next = Reshape(held, p);
                _doc = _doc with { Layers = [.. _doc.Layers.Select(l => l.Id == held.Id ? next : l)] };
                break;
        }
        _stage.InvalidateVisual();
    }

    private void Hover(Point screen)
    {
        if (Panning || _healing)
            return;
        if (_tool == EditorTool.Crop)
        {
            _stage.Cursor = HitCrop(screen) switch
            {
                CropEdges.Move => Cursors.SizeAll,
                CropEdges.Left or CropEdges.Right => Cursors.SizeWE,
                CropEdges.Top or CropEdges.Bottom => Cursors.SizeNS,
                CropEdges.Left | CropEdges.Top or CropEdges.Right | CropEdges.Bottom => Cursors.SizeNWSE,
                CropEdges.None => Cursors.Cross,
                _ => Cursors.SizeNESW,
            };
        }
        else if (_tool == EditorTool.Move)
        {
            var onHandle = Selected is { } s && Handles(s) is { } h
                && h.Corners.Append(h.Knob).Concat(s.Stretches ? h.Sides : []).Any(c => (c - screen).Length <= 9);
            _stage.Cursor = onHandle ? Cursors.Cross : LayerAt(BasePoint(screen)) is not null ? Cursors.SizeAll : Cursors.Arrow;
        }
    }

    private void DragCrop(Point p)
    {
        var (w, h) = Base;
        double x = p.X / w, y = p.Y / h, x0 = _from.X / w, y0 = _from.Y / h;
        var ratio = _doc.Ratio == 0 ? 0 : RatioValue;
        var start = _before.Crop ?? new CropArea(0, 0, 1, 1);
        var crop = _edges switch
        {
            CropEdges.None => CropMath.Drawn(x0, y0, x, y, ratio, Aspect) ?? _before.Crop,
            CropEdges.Move => start.Moved(x - x0, y - y0),
            _ => ratio > 0 ? CropMath.DragHeld(start, _edges, x, y, ratio, Aspect) : start.Dragged(_edges, x, y),
        };
        _doc = _doc with { Crop = crop };
        Refresh();
        _stage.InvalidateVisual();
    }

    private void Draw(Point p)
    {
        if (_held is not { } held)
            return;
        if (held.Kind is LayerKind.Brush or LayerKind.Marker)
        {
            if (ShiftDown)
                _held = held with { Points = [_from, Snapped(p)] };
            else if ((p - held.Points[^1]).Length * _zoom >= 1.5)
                _held = held with { Points = [.. held.Points, p] };
        }
        else if (held.Kind is LayerKind.Line or LayerKind.Arrow)
        {
            _held = held with { Points = [_from, ShiftDown ? Snapped(p) : p] };
        }
        else
        {
            if (ShiftDown)
            {
                var side = Math.Max(Math.Abs(p.X - _from.X), Math.Abs(p.Y - _from.Y));
                p = new Point(_from.X + (p.X < _from.X ? -side : side), _from.Y + (p.Y < _from.Y ? -side : side));
            }
            _held = held with { Area = new Rect(_from, p) };
        }
    }

    /// <summary>With Shift, a line goes at the nearest 45 degrees.</summary>
    private Point Snapped(Point p)
    {
        var v = p - _from;
        var angle = Math.Round(Math.Atan2(v.Y, v.X) / (Math.PI / 4)) * (Math.PI / 4);
        return _from + new Vector(Math.Cos(angle), Math.Sin(angle)) * v.Length;
    }

    private ImageLayer Reshape(ImageLayer held, Point p)
    {
        var by = Matrix.Identity;
        switch (_drag)
        {
            case Drag.Move:
                var d = p - _from;
                if (ShiftDown)
                    d = Math.Abs(d.X) > Math.Abs(d.Y) ? new Vector(d.X, 0) : new Vector(0, d.Y);
                by.Translate(d.X, d.Y);
                break;
            case Drag.Scale:
                var across = _corner - _anchor;
                if (across.LengthSquared < 1e-6)
                    return held;
                var k = Math.Max(0.02, (p - _anchor) * across / across.LengthSquared);
                by.ScaleAt(k, k, _anchor.X, _anchor.Y);
                break;
            case Drag.Rotate:
                var angle = Vector.AngleBetween(_from - _anchor, p - _anchor);
                if (ShiftDown)
                    angle = Math.Round(angle / 15) * 15;
                by.RotateAt(angle, _anchor.X, _anchor.Y);
                break;
            case Drag.Side:
                var toLayer = held.ToSource * ToBase;
                if (!toLayer.HasInverse)
                    return held;
                toLayer.Invert();
                var move = toLayer.Transform(p - _from);
                double left = held.Area.Left, top = held.Area.Top, right = held.Area.Right, bottom = held.Area.Bottom;
                if (_edges == CropEdges.Left)
                    left = Math.Min(left + move.X, right - 1);
                else if (_edges == CropEdges.Right)
                    right = Math.Max(right + move.X, left + 1);
                else if (_edges == CropEdges.Top)
                    top = Math.Min(top + move.Y, bottom - 1);
                else
                    bottom = Math.Max(bottom + move.Y, top + 1);
                return held with { Area = new Rect(new Point(left, top), new Point(right, bottom)) };
        }
        return held with { ToSource = InBase(held, by) };
    }

    internal void EndDrag()
    {
        var drag = _drag;
        if (drag == Drag.None)
            return;
        _drag = Drag.None; // before letting go of the mouse, which calls this again
        if (_stage.IsMouseCaptured)
            _stage.ReleaseMouseCapture();
        UpdateCursor();

        var held = _held;
        _held = null;
        switch (drag)
        {
            case Drag.Draw when held is not null:
                var stroke = held.Kind is LayerKind.Brush or LayerKind.Marker;
                var line = held.Kind is LayerKind.Line or LayerKind.Arrow;
                if (stroke || line && (held.Points[^1] - held.Points[0]).Length * _zoom >= 3 || !stroke && !line && held.Area.Width * _zoom >= 3 && held.Area.Height * _zoom >= 3)
                    AddLayer(held);
                break;
            case Drag.Heal:
                _ = HealAsync([.. _trail]);
                break;
            case Drag.Crop or Drag.Move or Drag.Scale or Drag.Rotate or Drag.Side:
                // A crop that keeps (almost) everything is no crop.
                if (drag == Drag.Crop && _doc.Crop is { Width: > 0.995, Height: > 0.995 })
                    _doc = _doc with { Crop = null };
                if (_doc != _before)
                    Remember(_before);
                Refresh();
                break;
        }
        _stage.InvalidateVisual();
    }

    private void CancelDrag()
    {
        if (_drag is Drag.Crop or Drag.Move or Drag.Scale or Drag.Rotate or Drag.Side)
            _doc = _before;
        _drag = Drag.None;
        _held = null;
        if (_stage.IsMouseCaptured)
            _stage.ReleaseMouseCapture();
        UpdateCursor();
        Refresh();
        _stage.InvalidateVisual();
    }

    private void PickColorAt(Point p)
    {
        var at = FromBase.Transform(p);
        int x = (int)(at.X * _developed.PixelWidth / Source.Width), y = (int)(at.Y * _developed.PixelHeight / Source.Height);
        if (x < 0 || y < 0 || x >= _developed.PixelWidth || y >= _developed.PixelHeight)
            return;
        var px = Bgra(new CroppedBitmap(_developed, new Int32Rect(x, y, 1, 1)), new Int32Rect(0, 0, 1, 1));
        SetColor(Color.FromRgb(px[2], px[1], px[0]));
    }

    // ---- the healing brush ----

    private async Task HealAsync(List<Point> trail)
    {
        var toSource = FromBase;
        var points = trail.Select(toSource.Transform).ToList();
        var radius = Math.Max(1, ToolSize / 2);
        var spot = new Rect(points.Min(p => p.X) - radius, points.Min(p => p.Y) - radius, points.Max(p => p.X) - points.Min(p => p.X) + 2 * radius, points.Max(p => p.Y) - points.Min(p => p.Y) + 2 * radius);
        // The neighborhood to copy from: a good part around the spot, not the whole picture.
        var margin = Math.Clamp(Math.Max(spot.Width, spot.Height) * 1.5, 60, 1200);
        spot.Inflate(margin, margin);
        spot.Intersect(new Rect(Source));
        if (spot.IsEmpty || spot.Width < 2 || spot.Height < 2)
            return;
        int left = (int)spot.X, top = (int)spot.Y;
        var part = new Int32Rect(left, top, Math.Min((int)Math.Ceiling(spot.Right), _image.PixelWidth) - left, Math.Min((int)Math.Ceiling(spot.Bottom), _image.PixelHeight) - top);
        var doc = _doc;
        var image = doc.Cutout ?? _image;

        _healing = true;
        UpdateCursor();
        try
        {
            var patch = await Task.Run(() =>
            {
                var pixels = Bgra(image, part);
                foreach (var earlier in doc.Patches)
                    (earlier with { X = earlier.X - left, Y = earlier.Y - top }).PutInto(pixels, part.Width, part.Height);
                var mask = Healing.StrokeMask([.. points.Select(p => (p.X - left, p.Y - top))], radius, part.Width, part.Height);
                return Healing.Heal(pixels, part.Width, part.Height, mask);
            });
            if (patch is not null && !_closed)
                Change(_doc with { Patches = [.. _doc.Patches, patch with { X = patch.X + left, Y = patch.Y + top }] });
        }
        finally
        {
            _healing = false;
            UpdateCursor();
        }
    }

    // ---- writing ----

    /// <summary>A text box right on the picture, in the layer's own size, color and angle.</summary>
    private void Write(ImageLayer layer, bool existing)
    {
        _writing = layer;
        _rewriting = existing;
        if (existing)
            _selected = layer.Id;
        _text = new TextBox
        {
            Text = layer.Text,
            AcceptsReturn = true,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            MinWidth = 4,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
        };
        _text.TextChanged += (_, _) => _writing = _writing! with { Text = _text.Text };
        _overlay.Children.Add(_text);
        PlaceTextBox();
        BuildOptions();
        _stage.InvalidateVisual();
        var box = _text;
        Dispatcher.BeginInvoke(() => { box.Focus(); box.SelectAll(); }, DispatcherPriority.Input);
    }

    private void PlaceTextBox()
    {
        if (_text is null || _writing is not { } layer)
            return;
        _text.FontFamily = new FontFamily(layer.Font);
        _text.FontWeight = layer.Bold ? FontWeights.Bold : FontWeights.Normal;
        _text.FontSize = Math.Clamp(layer.Size, 1, 30000);
        _text.Foreground = _text.CaretBrush = new SolidColorBrush(layer.Color);
        var m = Matrix.Identity;
        m.Translate(layer.Area.X - 2, layer.Area.Y); // the box keeps 2 units free at its sides
        _text.RenderTransform = new MatrixTransform(m * layer.ToSource * ToBase * View);
    }

    private void CommitText()
    {
        if (_text is null || _writing is not { } layer)
            return;
        var existing = _rewriting;
        _overlay.Children.Remove(_text);
        (_text, _writing, _rewriting) = (null, null, false);
        if (string.IsNullOrWhiteSpace(layer.Text))
        {
            if (existing)
                DeleteSelected();
        }
        else if (!existing)
        {
            AddLayer(layer);
        }
        else if (_doc.Layers.FirstOrDefault(l => l.Id == layer.Id) is { } old && old != layer)
        {
            ChangeLayer(layer.Id, _ => layer);
        }
        BuildOptions();
        _stage.InvalidateVisual();
    }
}
