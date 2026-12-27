using Vector2 = System.Numerics.Vector2;

namespace Deckshift;

internal sealed class AxisGraph : FrameworkElement
{
    private Vector2 _raw, _mapped;
    private double _dead;
    public void Update(Vector2 raw, Vector2 mapped, double deadzone)
    {
        if (raw == _raw && mapped == _mapped && _dead == deadzone) return;
        _raw = raw; _mapped = mapped; _dead = deadzone; InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double r = Math.Min(ActualWidth, ActualHeight) / 2 - 6;
        if (r <= 0) return;
        Point c = new(ActualWidth/2, ActualHeight/2);
        dc.DrawEllipse(ColorOf("Field"), new Pen(ColorOf("Track"), 1.4), c, r, r);
        dc.DrawEllipse(null, new Pen(Line, 1), c, r/2, r/2);
        dc.DrawEllipse(ColorOf("Raised"), new Pen(Mid, 1), c, r * _dead, r * _dead);
        for (int i = 0; i < 32; i++)
        {
            double angle = i * Math.PI/16;
            var direction = new Vector(Math.Cos(angle), Math.Sin(angle));
            dc.DrawLine(new Pen(i % 8 == 0 ? Mid : Line, 1.2), c + direction * (r - 4), c + direction * r);
        }
        dc.DrawLine(new Pen(Line, 1), new Point(c.X-r,c.Y), new Point(c.X+r,c.Y));
        dc.DrawLine(new Pen(Line, 1), new Point(c.X,c.Y-r), new Point(c.X,c.Y+r));
        dc.DrawEllipse(null, new Pen(Mid, 1.5), new Point(c.X + _raw.X*r,c.Y - _raw.Y*r), 7.5, 7.5);
        var mapped = new Point(c.X + _mapped.X*r,c.Y - _mapped.Y*r);
        dc.DrawLine(new Pen(Accent, 1.5), c, mapped);
        dc.DrawEllipse(Accent, null, mapped, 5, 5);
    }
}
