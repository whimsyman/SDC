using Deckshift.Core;

namespace Deckshift.Controls;

// Replay a deterministic slow move, stop and return through the real mapper. This is an
// example rather than a device reading. It updates only when a tuning slider changes.
internal sealed class PointerPreview(PointerSettings options) : FrameworkElement
{
    public static readonly Brush RawInk = Paint("#83A4D5");
    private static readonly Brush GridInk = Paint("#26303E");
    private readonly Profile _desktop = Profile.Desktop();

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 40 || h < 24) return;
        dc.DrawRoundedRectangle(Paint("#0F151F"), new Pen(Line, 1), new Rect(0, 0, w, h), 10, 10);
        for (double x = 11; x < w - 6; x += 13)
            for (double y = 10; y < h - 4; y += 13) dc.DrawEllipse(GridInk, null, new Point(x, y), 1, 1);
        const int count = 136;
        var raw = new Point[count];
        var filtered = new Point[count];
        var mapper = new Mapper();
        int moved = 0;
        for (int i = 0; i < count; i++)
        {
            double t = i / (count - 1d);
            double arc = t < .15 ? 0 : t < .42 ? .5 - .5 * Math.Cos((t - .15) * Math.PI / .27)
                : t < .67 ? 1 : t < .9 ? .64 + .36 * Math.Cos((t - .67) * Math.PI / .23) : .28;
            double jitter = .0037 * Math.Sin(i * 1.7) + .0026 * Math.Sin(i * 3.47) + .0019 * Math.Cos(i * .8);
            double sample = .042 * arc + (i == 0 ? 0 : jitter);
            var frame = mapper.Map(new DeckState { Buttons = DeckButton.RightPadTouch,
                RightPad = new((float)sample, 0) }, _desktop, .004f, options);
            moved += frame.MouseX;
            double x = 12 + (w - 24) * t;
            double scale = (h - 26) / Math.Max(34, options.PadSpeed * .34);
            raw[i] = new Point(x, h - 16 - sample * 670 * scale);
            filtered[i] = new Point(x, Math.Clamp(h - 16 - moved * scale, 6, h - 6));
        }
        void Plot(Point[] points, Brush brush, double thickness, bool fill)
        {
            var line = new StreamGeometry();
            using (var ctx = line.Open())
            {
                ctx.BeginFigure(points[0], fill, false);
                for (int i = 1; i < count; i++) ctx.LineTo(points[i], true, true);
                if (fill)
                {
                    ctx.LineTo(new(points[^1].X, h - 4), false, false);
                    ctx.LineTo(new(points[0].X, h - 4), false, false);
                }
            }
            line.Freeze();
            Brush? area = fill ? new LinearGradientBrush(Color.FromArgb(48, 85, 229, 192), Color.FromArgb(0, 85, 229, 192), 90) : null;
            dc.DrawGeometry(area, new Pen(brush, thickness) { LineJoin = PenLineJoin.Round }, line);
        }
        Plot(raw, RawInk, 1.25, false);
        Plot(filtered, Accent, 2.3, true);
        dc.DrawEllipse(Accent, new Pen(Paint("#102E2C"), 2), filtered[^1], 4.6, 4.6);
    }
}

internal sealed class LevelMeter : FrameworkElement
{
    private byte _level;
    public byte Level
    {
        get => _level;
        set { if (_level == value) return; _level = value; InvalidateVisual(); }
    }

    protected override void OnRender(DrawingContext dc)
    {
        const int n = 32;
        double w = ActualWidth / n;
        if (w <= 2) return;
        for (int i = 0; i < n; i++)
        {
            bool active = i * 255 < _level * n;
            dc.DrawRoundedRectangle(active ? Accent : Line, null, new Rect(i * w, 0, w - 2, ActualHeight), 2, 2);
        }
    }
}
