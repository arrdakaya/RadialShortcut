using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RadialShortcut.App.Tools;

internal enum LayerKind { Brush, Marker, Line, Arrow, Box, Ellipse, Text, Number, Mosaic, Image }

/// <summary>
/// Something put on top of the photo. It is drawn in coordinates of its own, and <see cref="ToSource"/>
/// takes those to the photo's own pixels, so it stays where it belongs however the photo is turned or
/// cropped later. Never changed, only replaced by a changed copy: that is what makes undo simple.
/// </summary>
internal sealed record ImageLayer(LayerKind Kind, Matrix ToSource)
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public bool Visible { get; init; } = true;
    public double Opacity { get; init; } = 1;
    public Color Color { get; init; } = Colors.Red;

    /// <summary>The stroke's thickness, the text's height or the numbered circle's diameter, in pixels.</summary>
    public double Size { get; init; } = 8;

    /// <summary>A filled box or ellipse; for text, an outline in a contrasting color.</summary>
    public bool Filled { get; init; }

    /// <summary>A stroke's points; the two ends of a line or arrow; the place of a number.</summary>
    public Point[] Points { get; init; } = [];

    /// <summary>The area of a box, ellipse, mosaic or picture; the top left corner of a text.</summary>
    public Rect Area { get; init; }

    public string Text { get; init; } = "";
    public string Font { get; init; } = "Segoe UI";
    public bool Bold { get; init; } = true;
    public BitmapSource? Picture { get; init; }

    /// <summary>Kinds whose sides can be dragged on their own.</summary>
    public bool Stretches => Kind is LayerKind.Box or LayerKind.Ellipse or LayerKind.Mosaic or LayerKind.Image;

    public string Name => Kind switch
    {
        LayerKind.Brush => T("Fırça", "Brush"),
        LayerKind.Marker => T("Fosforlu", "Marker"),
        LayerKind.Line => T("Çizgi", "Line"),
        LayerKind.Arrow => T("Ok", "Arrow"),
        LayerKind.Box => T("Kutu", "Box"),
        LayerKind.Ellipse => T("Elips", "Ellipse"),
        LayerKind.Number => T($"Numara {Text}", $"Number {Text}"),
        LayerKind.Mosaic => T("Mozaik", "Mosaic"),
        LayerKind.Image => T("Resim", "Image"),
        _ => Text.ReplaceLineEndings(" ") is { Length: > 22 } t ? t[..22] + "…" : Text.ReplaceLineEndings(" "),
    };

    // Kept beside the record, not in it: a "with" copy must not take the old drawing along.
    private static readonly ConditionalWeakTable<ImageLayer, DrawingGroup> Drawings = new();

    /// <summary>What the layer looks like, in its own coordinates. Empty for a mosaic, which is made of the photo under it.</summary>
    public DrawingGroup Drawing => Drawings.GetValue(this, layer => layer.Build());

    public Rect Bounds => Kind == LayerKind.Mosaic ? Area : Drawing.Bounds;

    /// <summary>True when a click at the point (in the layer's coordinates) means this layer.</summary>
    public bool Hit(Point p, double tolerance)
    {
        var near = Bounds;
        if (near.IsEmpty)
            return false;
        near.Inflate(tolerance, tolerance);
        if (!near.Contains(p))
            return false;
        if (Kind is not (LayerKind.Brush or LayerKind.Marker or LayerKind.Line or LayerKind.Arrow))
            return true;
        var width = (Kind == LayerKind.Marker ? Size * 3 : Size) + 2 * tolerance;
        return Stroke().StrokeContains(new Pen(Brushes.Black, width) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, p);
    }

    private Geometry Stroke() => Kind is LayerKind.Line or LayerKind.Arrow
        ? new LineGeometry(Points[0], Points[^1])
        : Curve(Points);

    private DrawingGroup Build()
    {
        var group = new DrawingGroup();
        using (var dc = group.Open())
            Draw(dc);
        group.Freeze();
        return group;
    }

    private void Draw(DrawingContext dc)
    {
        var brush = new SolidColorBrush(Color);
        switch (Kind)
        {
            case LayerKind.Brush or LayerKind.Marker when Points.Length == 1:
                var r = (Kind == LayerKind.Marker ? Size * 3 : Size) / 2;
                dc.DrawEllipse(Kind == LayerKind.Marker ? new SolidColorBrush(Color) { Opacity = 0.4 } : brush, null, Points[0], r, r);
                break;
            case LayerKind.Brush:
                dc.DrawGeometry(null, Round(brush, Size), Curve(Points));
                break;
            case LayerKind.Marker:
                // See-through and wide, like a highlighter pen over text.
                dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color) { Opacity = 0.4 }, Size * 3) { LineJoin = PenLineJoin.Round }, Curve(Points));
                break;
            case LayerKind.Line:
                dc.DrawLine(Round(brush, Size), Points[0], Points[^1]);
                break;
            case LayerKind.Arrow:
                DrawArrow(dc, brush);
                break;
            case LayerKind.Box:
                dc.DrawRectangle(Filled ? brush : null, Filled ? null : new Pen(brush, Size) { LineJoin = PenLineJoin.Round }, Area);
                break;
            case LayerKind.Ellipse:
                dc.DrawEllipse(Filled ? brush : null, Filled ? null : new Pen(brush, Size), new Point(Area.X + Area.Width / 2, Area.Y + Area.Height / 2), Area.Width / 2, Area.Height / 2);
                break;
            case LayerKind.Number:
                var number = Formatted(Text, "Segoe UI", bold: true, Size * 0.55, Light(Color) ? Brushes.Black : Brushes.White);
                dc.DrawEllipse(brush, new Pen(Brushes.White, Math.Max(1.5, Size / 14)), Points[0], Size / 2, Size / 2);
                dc.DrawText(number, new Point(Points[0].X - number.Width / 2, Points[0].Y - number.Height / 2));
                break;
            case LayerKind.Text:
                var text = Formatted(Text, Font, Bold, Size, brush);
                if (Filled)
                    dc.DrawGeometry(null, Round(Light(Color) ? Brushes.Black : Brushes.White, Size / 6), text.BuildGeometry(Area.TopLeft));
                dc.DrawText(text, Area.TopLeft);
                break;
            case LayerKind.Image:
                dc.DrawImage(Picture, Area);
                break;
        }
    }

    private void DrawArrow(DrawingContext dc, Brush brush)
    {
        Point from = Points[0], to = Points[^1];
        var v = to - from;
        if (v.Length < 1)
            return;
        var head = Math.Min(Math.Max(12, Size * 4.5), v.Length);
        v.Normalize();
        var side = new Vector(-v.Y, v.X) * head * 0.5;
        var neck = to - v * head;
        if ((neck - from).Length > 0.5)
            dc.DrawLine(new Pen(brush, Size) { StartLineCap = PenLineCap.Round }, from, neck + v * head * 0.2);
        var tip = new StreamGeometry();
        using (var ctx = tip.Open())
        {
            ctx.BeginFigure(to, true, true);
            ctx.LineTo(neck + side, true, true);
            ctx.LineTo(neck - side, true, true);
        }
        dc.DrawGeometry(brush, new Pen(brush, Size * 0.3) { LineJoin = PenLineJoin.Round }, tip);
    }

    private static Pen Round(Brush brush, double width) =>
        new(brush, width) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };

    /// <summary>A light color needs dark writing on it, and a dark outline around it.</summary>
    internal static bool Light(Color c) => c.R * 0.299 + c.G * 0.587 + c.B * 0.114 > 150;

    private static FormattedText Formatted(string text, string font, bool bold, double size, Brush brush) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily(font), FontStyles.Normal, bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal), Math.Max(1, size), brush, 1);

    /// <summary>The points as one smooth curve: each is a bend, the middles between them lie on the line.</summary>
    private static Geometry Curve(Point[] points)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(points[0], false, false);
            for (var i = 1; i < points.Length - 1; i++)
                ctx.QuadraticBezierTo(points[i], points[i] + (points[i + 1] - points[i]) / 2, true, true);
            ctx.LineTo(points[^1], true, true);
        }
        geometry.Freeze();
        return geometry;
    }
}
