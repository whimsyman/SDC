namespace Deckshift.Controls;

internal sealed partial class DeckView
{
    private static void DrawFront(DrawingContext dc)
    {
        dc.DrawRoundedRectangle(Fade("#05080D", "#161A20", 50), Stroke("#61666E", 1.5), new Rect(173, 25, 454, 284), 7, 7);
        dc.DrawRoundedRectangle(null, Stroke("#08090F", 2), new Rect(175, 27, 450, 280), 6, 6);
        dc.DrawEllipse(BrushOf("#20242A"), null, new Point(400, 32), 2, 2);
        foreach (double x in new[] { 232d, 568d })
            dc.DrawEllipse(BrushOf("#070808"), Stroke("#272A30"), new Point(x, 32), 1.6, 1.6);
        DrawDisplay(dc);
        foreach (bool left in new[] { true, false })
        {
            int x = left ? 137 : 663;
            dc.DrawEllipse(Fade("#13171F", "#747F8F"), null, new Point(x, 111), 31.5, 31.5);
            dc.DrawEllipse(BrushOf("#080B10"), Stroke("#11161C", 1.5), new Point(x, 111), 29, 29);
            dc.DrawEllipse(Fade("#43484F", "#11161D"), null, new Point(x, 111), 26, 26);
            int pad = left ? 77 : 641;
            dc.DrawRoundedRectangle(BrushOf("#090C10"), Stroke("#515963", 1.2), new Rect(pad - 2, 150, 86, 86), 9, 9);
            dc.DrawRoundedRectangle(Fade("#363B43", "#252B34", 66), Stroke("#515763", 1.1), new Rect(pad, 152, 82, 82), 7, 7);
            for (int i = 1; i < 20; i++)
                dc.DrawLine(Stroke("#1406080F", .65), new Point(pad + 4, 152 + i * 4), new Point(pad + 78, 152 + i * 4));
            int menu = left ? 128 : 643;
            dc.DrawRoundedRectangle(Fade("#383D45", "#161921"), Stroke("#07090D", 2), new Rect(menu, 34, 29, 17), 8, 8);
            if (left)
            {
                dc.DrawRectangle(null, Stroke("#CACFD5", 1.2), new Rect(136, 40, 8, 6));
                dc.DrawRectangle(BrushOf("#242932"), Stroke("#CACFD5", 1.2), new Rect(140, 38, 8, 6));
            }
            else for (int i = 0; i < 3; i++) dc.DrawLine(Stroke("#DDE5EC", 1.4), new Point(menu + 9, 39 + i*3.4), new Point(menu + 20, 39 + i*3.4));
            int bottom = left ? 96 : 641;
            dc.DrawRoundedRectangle(Fade("#363D48", "#1E242D"), Stroke("#0A0D12", 2), new Rect(bottom, 258, 63, 27), 13, 13);
            if (left) Letter(dc, "STEAM", 127, 271, 10.8, "#CFD5DE");
            else for (int i = -1; i <= 1; i++) dc.DrawEllipse(BrushOf("#D2DAE4"), null, new Point(672 + i * 10, 271), 2.8, 2.8);
            dc.PushTransform(new RotateTransform(left ? -7 : 7, left ? 60 : 740, 265));
            for (int i = 0; i < 6; i++)
            {
                double inset = Math.Abs(i - 2.5) * 1.45;
                dc.DrawRoundedRectangle(BrushOf("#0A0E14"), Stroke("#3C424B", .6), new Rect((left ? 43 : 725) + inset, 240 + i * 8.5, 32 - 2*inset, 4), 2, 2);
            }
            dc.Pop();
        }
        var dpad = Geometry.Parse("M53,51 H69 Q72,51 72,54 L72,75 H93 Q96,75 96,78 V94 Q96,97 93,97 H72 V118 Q72,121 69,121 H53 Q50,121 50,118 V97 H29 Q26,97 26,94 V78 Q26,75 29,75 H50 V54 Q50,51 53,51 Z");
        dc.DrawGeometry(Fade("#343A43","#11161C",68), Stroke("#080A0E",4.5), dpad);
        dc.DrawGeometry(null, Stroke("#515862",1.1), dpad);
        for (int i = 0; i < 4; i++)
        {
            dc.PushTransform(new RotateTransform(i * 90,61,86));
            dc.DrawGeometry(BrushOf("#5F6873"), null, Geometry.Parse("M56,65 L61,59 L66,65 Z"));
            dc.Pop();
        }
        foreach (var (x, y, button) in Faces)
        {
            dc.DrawEllipse(Fade("#07090E", "#47505A"), null, new Point(x, y + 1), 17.1, 17.1);
            dc.DrawEllipse(Fade("#3F4751", "#0D1016", 65), Stroke("#090B11",1.5), new Point(x, y), 15, 15);
            dc.DrawEllipse(null, Stroke("#53606D", .7), new Point(x, y - .5), 13.7, 13.7);
            Letter(dc, button.ToString(), x, y - 1, 15.5);
        }
    }

    private static void DrawDisplay(DrawingContext dc)
    {
        var canvas = new Rect(196, 39, 408, 255);
        dc.PushClip(new RectangleGeometry(canvas, 4, 4));
        dc.DrawRectangle(Fade("#082125", "#091029", 37), null, canvas);
        dc.DrawEllipse(Glow("#CE007671", "#00020021"), null, new Point(202, 251), 284, 244);
        dc.DrawEllipse(Glow("#BF194B9D", "#00010015"), null, new Point(552, 72), 236, 161);
        dc.DrawEllipse(Glow("#8D005757", "#00000112"), null, new Point(509, 277), 245, 170);
        // Flowing contour lines are drawn once, then cached with the shell.
        for (int i = 0; i < 78; i++)
        {
            var g = new StreamGeometry();
            double phase = i / 77.0;
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(new Point(168, 54 + phase * 230), false, false);
                ctx.BezierTo(new Point(284, 49 + phase * 137), new Point(295, 315 - phase * 52),
                    new Point(414, 245 - phase * 126), true, false);
                ctx.BezierTo(new Point(525, 180 - phase * 192), new Point(536, 61 + phase * 105),
                    new Point(652, 44 + phase * 254), true, false);
            }
            var ink = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0), EndPoint = new Point(1, 0),
                GradientStops = new() { new(C("#09FDCA"), .04), new(C("#008C9F"), .35), new(C("#28B9E8"), .72), new(C("#4C7EFF"), 1) },
                Opacity = .15 + .68 * Math.Pow(Math.Sin(phase * Math.PI * 2.35), 6)
            };
            dc.DrawGeometry(null, new Pen(ink, .9), g);
        }
        for (int i = 0; i < 36; i++)
        {
            var path = new StreamGeometry();
            using (var ctx = path.Open())
            {
                ctx.BeginFigure(new Point(148, 104 + i * 4), false, false);
                ctx.BezierTo(new Point(285, 367 + i * 2), new Point(419, 75 + i * 5), new Point(631, 316 + i * 2), true, false);
            }
            dc.DrawGeometry(null, Stroke("#422DEBCB", .95), path);
        }
        dc.DrawEllipse(Glow("#D60A1524", "#0006101E"), null, new Point(400, 166), 136, 112);
        dc.PushTransform(new TranslateTransform(350, 116));
        dc.DrawGeometry(Fade("#FAFFFF", "#BAF9EE"), null,
            Geometry.Parse("M26 21 H57 C99 21 91 79 50 79 H14 L21 65 H50 C71 65 78 35 55 35 H19 Z"));
        dc.DrawGeometry(Lit, null, Geometry.Parse("M19,43 H53 L46,57 H12 Z"));
        dc.Pop();
        dc.Pop();
    }

    private static void DrawBack(DrawingContext dc)
    {
        foreach (bool left in new[] { true, false })
        {
            int x = left ? 646 : 67;
            dc.PushTransform(new TranslateTransform(left ? 800 : 0, 0));
            if (left) dc.PushTransform(new ScaleTransform(-1, 1));
            dc.DrawGeometry(Fade("#545B69", "#161B24", 24), Stroke("#111721", 2),
                Geometry.Parse("M44,58 Q80,18 162,42 L201,58 C211,144 168,151 180,240 L188,312 H85 Q21,315 17,229 Z"));
            dc.DrawGeometry(Fade("#1A2028", "#333944", 110), Stroke("#0F131A", 2),
                Geometry.Parse("M114,106 L157,93 C190,111 151,219 157,249 L107,252 Q73,246 73,210 L92,129 Z"));
            if (left) dc.Pop();
            dc.Pop();
            for (int i = 0; i < 2; i++)
            {
                var rect = new Rect(x, 124 + 59*i, 87, 47);
                dc.DrawRoundedRectangle(Fade("#545D68", "#262D36"), Stroke("#0B0F15",2.6), rect, 13, 13);
                Letter(dc, $"{(left ? "L" : "R")}{4+i}", x + 43, 147 + 59*i, 15, "#D8DFE6");
            }
            var trigger = new Rect(left ? 674 : 37, 34, 89, 62);
            dc.DrawRoundedRectangle(Fade("#1C222D", "#454D57"), Stroke("#15191E",2), trigger, 19, 19);
            Letter(dc, left ? "L2" : "R2", trigger.X + 44, 63, 16);
            var shoulder = new Rect(left ? 570 : 143, 31, 87, 30);
            dc.DrawRoundedRectangle(Fade("#444C55","#1C222D"), Stroke("#0F131A",1.8), shoulder, 8,8);
            Letter(dc, left ? "L1" : "R1", shoulder.X+43, 45, 13);
            foreach (int y in new[] { 45, 287 })
                dc.DrawEllipse(BrushOf("#090B0E"), Stroke("#505762"), new Point(left ? 542 : 258, y), 5, 5);
        }
        for (int i = 0; i < 8; i++)
            dc.DrawRoundedRectangle(BrushOf("#0B0E13"), Stroke("#50545D", .65), new Rect(457, 158 + i*11, 129, 6), 3, 3);
        Letter(dc, "S D C", 400, 124, 24, "#555D69");
    }
}
