using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using DriveManager.Core;

namespace DriveManager;

/// <summary>
/// Rings of folders around the folder at the middle: each ring is one level deeper, and each
/// segment's angle is its share of the middle folder. Clicking a segment selects it and
/// highlights it in the tree; Ctrl-click adds it to the selection. Double-clicking a folder
/// puts it in the middle, and clicking the middle goes up one folder.
/// </summary>
internal sealed class SunburstView : FrameworkElement
{
    private static readonly double[] Hues = { 0.58, 0.47, 0.75, 0.08, 0.92, 0.33, 0.14, 0.66 };

    private readonly ScanModel model;
    private List<SunburstSegment> segments = new();
    private FileNode? segmentsCenter;
    private FileNode? hovered;

    public SunburstView(ScanModel model)
    {
        this.model = model;
        ClipToBounds = true;
        Focusable = false;
        Cursor = Cursors.Hand;
    }

    /// <summary>Recomputes the rings after the tree or the center changed.</summary>
    public void Refresh()
    {
        segmentsCenter = null;
        InvalidateVisual();
    }

    private List<SunburstSegment> Segments()
    {
        if (model.Center is not { } center) return new List<SunburstSegment>();
        if (segmentsCenter != center)
        {
            segments = SunburstLayout.Segments(center, ScanModel.Rings);
            segmentsCenter = center;
        }
        return segments;
    }

    private record struct Geometry(Point Center, double Outer, double Hole, double Ring);

    private Geometry Measure()
    {
        var size = RenderSize;
        var outer = Math.Max(20, Math.Min(size.Width, size.Height) / 2 - 12);
        var hole = outer * 0.3;
        return new Geometry(new Point(size.Width / 2, size.Height / 2), outer, hole, (outer - hole) / ScanModel.Rings);
    }

    protected override void OnRender(DrawingContext context)
    {
        context.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (model.Center is not { } center) return;
        var g = Measure();
        var background = TryFindResource("SolidBackgroundFillColorBaseBrush") as Brush ?? SystemColors.WindowBrush;
        var separator = new Pen(background, 0.75);
        var accent = TryFindResource("AccentFillColorDefaultBrush") as Brush ?? SystemColors.HighlightBrush;

        var all = Segments();
        foreach (var segment in all)
        {
            context.DrawGeometry(new SolidColorBrush(ColorFor(segment)), separator, Shape(segment, g));
        }
        // Outline selected items on top, so neighbours don't cover the outline.
        foreach (var segment in all.Where(s => model.IsSelected(s.Node)))
        {
            var shape = Shape(segment, g);
            context.DrawGeometry(null, new Pen(background, 5), shape);
            context.DrawGeometry(null, new Pen(accent, 2.5), shape);
        }
        var holeFill = TryFindResource("ControlFillColorSecondaryBrush") as Brush ?? new SolidColorBrush(Color.FromArgb(0x1F, 0x80, 0x80, 0x80));
        context.DrawEllipse(holeFill, null, g.Center, g.Hole, g.Hole);
        DrawLabel(context, hovered ?? model.Focus ?? center, g);
    }

    private void DrawLabel(DrawingContext context, FileNode node, Geometry g)
    {
        var primary = TryFindResource("TextFillColorPrimaryBrush") as Brush ?? SystemColors.ControlTextBrush;
        var secondary = TryFindResource("TextFillColorSecondaryBrush") as Brush ?? SystemColors.GrayTextBrush;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var width = Math.Max(10, g.Hole * 1.7);
        var face = new Typeface("Segoe UI Variable Text, Segoe UI");
        var bold = new Typeface(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

        FormattedText Make(string text, Typeface typeface, double size, Brush brush, int lines) => new(text, CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight, typeface, size, brush, dpi)
        { MaxTextWidth = width, MaxLineCount = lines, Trimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center };

        var lines = new List<FormattedText>
        {
            Make(node.Name, bold, 14, primary, 2),
            Make(Format.Bytes(node.Size), face, 18, primary, 1),
        };
        if (node.IsDirectory) lines.Add(Make(Ui.Plural(node.FileCount, "file", "files"), face, 12, secondary, 1));
        var height = lines.Sum(l => l.Height);
        var y = g.Center.Y - height / 2;
        foreach (var line in lines)
        {
            context.DrawText(line, new Point(g.Center.X - width / 2, y));
            y += line.Height;
        }
    }

    private static StreamGeometry Shape(SunburstSegment segment, Geometry g)
    {
        var inner = g.Hole + (segment.Depth - 1) * g.Ring;
        var outer = inner + g.Ring;
        var span = segment.End - segment.Start;
        var geometry = new StreamGeometry();
        using (var draw = geometry.Open())
        {
            if (span >= 0.9999)
            {
                // A full ring: two half arcs on each side, as one arc cannot close a circle.
                draw.BeginFigure(Point(g, 0, outer), true, true);
                draw.ArcTo(Point(g, 0.5, outer), new Size(outer, outer), 0, false, SweepDirection.Clockwise, true, false);
                draw.ArcTo(Point(g, 0, outer), new Size(outer, outer), 0, false, SweepDirection.Clockwise, true, false);
                draw.BeginFigure(Point(g, 0, inner), true, true);
                draw.ArcTo(Point(g, 0.5, inner), new Size(inner, inner), 0, false, SweepDirection.Counterclockwise, true, false);
                draw.ArcTo(Point(g, 0, inner), new Size(inner, inner), 0, false, SweepDirection.Counterclockwise, true, false);
            }
            else
            {
                var large = span > 0.5;
                draw.BeginFigure(Point(g, segment.Start, outer), true, true);
                draw.ArcTo(Point(g, segment.End, outer), new Size(outer, outer), 0, large, SweepDirection.Clockwise, true, false);
                draw.LineTo(Point(g, segment.End, inner), true, false);
                draw.ArcTo(Point(g, segment.Start, inner), new Size(inner, inner), 0, large, SweepDirection.Counterclockwise, true, false);
            }
        }
        geometry.Freeze();
        return geometry;
    }

    /// <summary>The point at a fraction of a turn, clockwise from 12 o'clock.</summary>
    private static Point Point(Geometry g, double fraction, double radius)
    {
        var angle = -Math.PI / 2 + fraction * 2 * Math.PI;
        return new Point(g.Center.X + radius * Math.Cos(angle), g.Center.Y + radius * Math.Sin(angle));
    }

    private SunburstSegment? SegmentAt(Point location)
    {
        var g = Measure();
        var dx = location.X - g.Center.X;
        var dy = location.Y - g.Center.Y;
        var radius = Math.Sqrt(dx * dx + dy * dy);
        if (radius < g.Hole || radius >= g.Outer) return null;
        var depth = (int)((radius - g.Hole) / g.Ring) + 1;
        var fraction = (Math.Atan2(dy, dx) + Math.PI / 2) / (2 * Math.PI);
        if (fraction < 0) fraction += 1;
        return Segments().FirstOrDefault(s => s.Depth == depth && fraction >= s.Start && fraction < s.End);
    }

    private bool IsInHole(Point location)
    {
        var g = Measure();
        return (location - g.Center).Length < g.Hole;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var node = SegmentAt(e.GetPosition(this))?.Node;
        if (node != hovered)
        {
            hovered = node;
            ToolTip = node == null ? null : $"{node.Name}\n{Format.Bytes(node.Size)}";
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        hovered = null;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        var location = e.GetPosition(this);
        if (e.ClickCount == 2)
        {
            if (SegmentAt(location) is { } segment) model.ZoomInto(segment.Node);
        }
        else if (IsInHole(location))
        {
            model.GoUp();
        }
        else if (SegmentAt(location) is { } segment)
        {
            var adding = Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
            model.Select(segment.Node, adding);
        }
        e.Handled = true;
    }

    private Color ColorFor(SunburstSegment segment)
    {
        var hue = Hues[segment.Branch % Hues.Length];
        var depth = segment.Depth - 1.0;
        var saturation = Math.Max(0.25, 0.7 - depth * 0.12);
        var brightness = Math.Min(0.95, 0.75 + depth * 0.06);
        if (!segment.Node.IsDirectory) saturation *= 0.45;
        if (segment.Node == hovered || model.IsSelected(segment.Node))
        {
            saturation = Math.Min(1, saturation + 0.2);
            brightness = 1;
        }
        return FromHsv(hue, saturation, brightness);
    }

    private static Color FromHsv(double hue, double saturation, double value)
    {
        var h = hue * 6;
        var i = (int)Math.Floor(h) % 6;
        var f = h - Math.Floor(h);
        var p = value * (1 - saturation);
        var q = value * (1 - f * saturation);
        var t = value * (1 - (1 - f) * saturation);
        var (r, g, b) = i switch
        {
            0 => (value, t, p),
            1 => (q, value, p),
            2 => (p, value, t),
            3 => (p, q, value),
            4 => (t, p, value),
            _ => (value, p, q),
        };
        return Color.FromRgb((byte)(r * 255), (byte)(g * 255), (byte)(b * 255));
    }
}
