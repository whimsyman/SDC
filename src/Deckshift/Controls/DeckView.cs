using System.Globalization;
using System.Windows.Input;

namespace Deckshift.Controls;

// The same coordinate system drives rendering, live input and the remapping hit regions.
internal sealed partial class DeckView : FrameworkElement
{
    private static readonly Color Mint = C("#5CF6D0");
    private static readonly Brush Lit = Frozen(new SolidColorBrush(Mint));
    private static readonly DrawingGroup Face = CreateShell(false);
    private static readonly DrawingGroup Rear = CreateShell(true);
    private static readonly DrawingBrush Dots = CreateGrid();
    private static readonly RadialGradientBrush Halo = Glow("#242A7068", "#004BFFFF");
    private readonly record struct Hit(DeckButton Button, Rect Bounds, bool Circle = false);
    private readonly List<Hit> _hits = [];
    private DeckButton _hot;
    private Matrix _matrix;
    private DeckState _state;
    private bool _back;
    public bool Back
    {
        get => _back;
        set { _back = value; _hot = DeckButton.None; InvalidateVisual(); }
    }
    public DeckState State
    {
        get => _state;
        set
        {
            bool changed = value.Buttons != _state.Buttons || value.LeftStick != _state.LeftStick ||
                value.RightStick != _state.RightStick || value.LeftPad != _state.LeftPad ||
                value.RightPad != _state.RightPad || value.LeftTrigger != _state.LeftTrigger || value.RightTrigger != _state.RightTrigger;
            _state = value;
            if (changed) InvalidateVisual();
        }
    }
    public Action<DeckButton>? Selected { get; set; }
    public Func<DeckButton, string>? Label { get; set; }
    public bool ShowGrid { get; init; } = true;
    public double MaxDrawingWidth { get; init; } = 725;

    public DeckView()
    {
        MouseMove += (_, e) =>
        {
            var next = Find(e.GetPosition(this));
            if (_hot == next || Selected == null) return;
            _hot = next; Cursor = _hot == DeckButton.None ? Cursors.Arrow : Cursors.Hand;
            ToolTip = _hot == DeckButton.None ? null : Label?.Invoke(_hot) ?? _hot.ToString();
            InvalidateVisual();
        };
        MouseLeave += (_, _) => { _hot = DeckButton.None; InvalidateVisual(); };
        MouseLeftButtonUp += (_, e) =>
        {
            var target = Find(e.GetPosition(this));
            if (target != DeckButton.None) Selected?.Invoke(target);
        };
    }

    internal DeckButton Find(Point point)
    {
        if (!_matrix.HasInverse) return DeckButton.None;
        var inverse = _matrix; inverse.Invert(); point = inverse.Transform(point);
        return HitAt(point);
    }

    internal DeckButton HitAt(Point point)
    {
        var hit = _hits.Where(h =>
        {
            var bounds = h.Bounds;
            if (h.Circle)
            {
                double radius = bounds.Width / 2;
                var center = bounds.TopLeft + new Vector(radius, radius);
                double hitRadius = radius + (radius < 20 ? 4 : 1);
                return (point - center).LengthSquared <= hitRadius * hitRadius;
            }
            if (bounds.Height < 40) bounds.Inflate(4, 6);
            return bounds.Contains(point);
        }).OrderBy(h => (new Point(h.Bounds.X + h.Bounds.Width / 2, h.Bounds.Y + h.Bounds.Height / 2) - point).LengthSquared);
        return hit.FirstOrDefault().Button;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var area = new Rect(0, 0, ActualWidth, ActualHeight);
        if (area.IsEmpty || ActualWidth < 1 || ActualHeight < 1) return;
        if (ShowGrid)
        {
            dc.DrawRectangle(Halo, null, area);
            dc.DrawRectangle(Dots, null, area);
        }
        double scale = Math.Min(Math.Min(MaxDrawingWidth, ActualWidth - 8) / 800, ActualHeight / 342);
        if (scale <= 0) return;
        _matrix = new Matrix(scale, 0, 0, scale, (ActualWidth - 800 * scale) / 2, (ActualHeight - 342 * scale) / 2);
        dc.PushTransform(new MatrixTransform(_matrix));
        dc.DrawDrawing(Back ? Rear : Face);
        _hits.Clear();
        if (Back)
        {
            foreach (bool left in new[] { true, false })
            {
                double x = left ? 646 : 67;
                Add(left ? DeckButton.L4 : DeckButton.R4, x, 124, 87, 47);
                Add(left ? DeckButton.L5 : DeckButton.R5, x, 183, 87, 47);
                Add(left ? DeckButton.L2 : DeckButton.R2, left ? 674 : 37, 34, 89, 62);
                Add(left ? DeckButton.L1 : DeckButton.R1, left ? 570 : 143, 31, 87, 30);
            }
        }
        else
        {
            Add(DeckButton.View, 128, 34, 29, 17); Add(DeckButton.Menu, 643, 34, 29, 17);
            Add(DeckButton.Steam, 96, 258, 63, 27); Add(DeckButton.QuickAccess, 641, 258, 63, 27);
            Add(DeckButton.LeftPadClick, 77, 152, 82, 82);
            Add(DeckButton.RightPadClick, 641, 152, 82, 82);
            Add(DeckButton.Up, 50, 51, 22, 25); Add(DeckButton.Down, 50, 96, 22, 25);
            Add(DeckButton.Left, 26, 75, 25, 22); Add(DeckButton.Right, 71, 75, 25, 22);
            foreach (var (x, y, button) in Faces)
                Add(button, x - 15.8, y - 15.8, 31.6, 31.6, true);
            Stick(dc, true); Stick(dc, false);
            Finger(dc, true); Finger(dc, false);
        }
        foreach (var hit in _hits)
        {
            bool down = _state.Has(hit.Button);
            if (hit.Button == DeckButton.L2 && _state.LeftTrigger > .08f) down = true;
            if (hit.Button == DeckButton.R2 && _state.RightTrigger > .08f) down = true;
            if (!down && _hot != hit.Button) continue;
            var fill = BrushOf(down ? "#8754FFDC" : "#3841E7CE");
            var pen = new Pen(Lit, 2.1);
            double radius = hit.Circle ? hit.Bounds.Width / 2 : 7;
            dc.DrawRoundedRectangle(fill, pen, hit.Bounds, radius, radius);
        }
        dc.Pop();
    }

    private void Add(DeckButton button, double x, double y, double width, double height, bool round = false) =>
        _hits.Add(new(button, new Rect(x, y, width, height), round));

    private void Finger(DrawingContext dc, bool left)
    {
        if (!_state.Has(left ? DeckButton.LeftPadTouch : DeckButton.RightPadTouch)) return;
        var offset = left ? _state.LeftPad : _state.RightPad;
        var p = new Point((left ? 118 : 682) + offset.X * 35, 193 - offset.Y * 35);
        dc.DrawEllipse(BrushOf("#584CECCB"), null, p, 12, 12);
        dc.DrawEllipse(Lit, null, p, 5, 5);
    }

    private void Stick(DrawingContext dc, bool left)
    {
        double x = left ? 137 : 663;
        Add(left ? DeckButton.L3 : DeckButton.R3, x - 31, 80, 62, 62, true);
        var axis = left ? _state.LeftStick : _state.RightStick;
        var offset = Tuning.Constrain(axis);
        var point = new Point(x + 8 * offset.X, 111 - 8 * offset.Y);
        dc.DrawEllipse(BrushOf("#A6000000"), null, point + new Vector(0, 2.5), 24, 24);
        dc.DrawEllipse(Fade("#59616C", "#1D222A"), Stroke("#080B10", 1.2), point, 23.6, 23.6);
        dc.DrawEllipse(Fade("#1F242B", "#434952"), Stroke("#13161B", 1.7), point, 20.1, 20.1);
        dc.DrawEllipse(Glow("#2B3037", "#262B32"), Stroke("#161D23", 1), point, 17.7, 17.7);
        if (_state.Has(left ? DeckButton.LeftStickTouch : DeckButton.RightStickTouch) || axis.Length() > .12f)
            dc.DrawEllipse(null, new Pen(Lit, 2), point, 22, 22);
    }

    private static (int X, int Y, DeckButton Button)[] Faces =>
        [(737, 47, DeckButton.Y), (708, 76, DeckButton.X), (766, 76, DeckButton.B), (737, 105, DeckButton.A)];

    private static DrawingGroup CreateShell(bool back)
    {
        var result = new DrawingGroup();
        using (var dc = result.Open())
        {
            var body = Geometry.Parse("M85,20 Q35,17 20,54 Q7,96 12,173 L18,248 Q23,310 86,315 L713,315 Q777,310 782,248 L788,173 Q793,96 780,54 Q765,17 715,20 L620,20 L595,25 L205,25 L180,20 Z");
            dc.DrawEllipse(Glow("#B0000000", "#00000000"), null, new Point(400, 311), 400, 32);
            for (var i = 18; i > 0; i -= 2)
            {
                dc.PushTransform(new TranslateTransform(0, 8));
                dc.DrawGeometry(null, Stroke("#09000000", i + 3), body); dc.Pop();
            }
            dc.DrawRoundedRectangle(BrushOf("#2C313A"), Stroke("#646A75", 1), new Rect(65, 13, 89, 22), 8, 8);
            dc.DrawRoundedRectangle(BrushOf("#2C313A"), Stroke("#646A75", 1), new Rect(646, 13, 89, 22), 8, 8);
            dc.DrawRoundedRectangle(BrushOf("#DC6A39"), null, new Rect(back ? 192 : 588, 18, 20, 8), 4, 4);
            dc.DrawRoundedRectangle(BrushOf("#555C69"), null, new Rect(back ? 553 : 206, 19, 41, 9), 4, 4);
            dc.DrawGeometry(Fade("#424956", "#161B24"), new Pen(Fade("#83909E", "#06090E"), 2), body);
            dc.PushClip(body);
            var highlights = new LinearGradientBrush
            {
                StartPoint = new Point(0,0), EndPoint = new Point(1,0), GradientStops = new()
                {
                    new(C("#48010305"),0), new(C("#48B9CEDB"),.023), new(C("#00779095"),.1),
                    new(C("#23020204"),.38), new(C("#00779095"),.9), new(C("#42B9CEDB"),.979), new(C("#48010305"),1)
                }
            };
            dc.DrawRectangle(highlights, null, new Rect(11, 13, 778, 302));
            dc.DrawRoundedRectangle(null, Stroke("#3A0B111B", 8), new Rect(15, 14, 770, 297), 63, 63);
            dc.Pop();
            if (back) DrawBack(dc);
            else DrawFront(dc);
        }
        result.Freeze();
        return result;
    }

    private static Color C(string color) => (Color)ColorConverter.ConvertFromString(color);
    private static T Frozen<T>(T item) where T : Freezable { item.Freeze(); return item; }
    private static Brush BrushOf(string hex) => Frozen(new SolidColorBrush(C(hex)));
    private static Pen Stroke(string hex, double width = 1) => Frozen(new Pen(BrushOf(hex), width));
    private static LinearGradientBrush Fade(string a, string b, double angle = 90) => Frozen(new LinearGradientBrush(C(a), C(b), angle));
    private static RadialGradientBrush Glow(string a, string b) => Frozen(new RadialGradientBrush(C(a), C(b)));
    private static DrawingBrush CreateGrid() => Frozen(new DrawingBrush(new GeometryDrawing(
        BrushOf("#1A92ACBB"), null, new EllipseGeometry(new Point(9,9), .9, .9)))
    {
        TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, 18, 18),
        ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0,0,18,18)
    });

    private static void Letter(DrawingContext dc, string label, double x, double y, double size, string color = "#F9FAFC")
    {
        var text = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
            size, BrushOf(color), 1);
        dc.DrawText(text, new Point(x - text.Width / 2, y - text.Height / 2));
    }
}
