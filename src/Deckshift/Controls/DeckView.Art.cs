namespace Deckshift.Controls;

internal sealed partial class DeckView
{
    private static void DrawFront(DrawingContext dc)
    {
        dc.DrawRoundedRectangle(Fade("#070809", "#191A1B", 50), Stroke("#656667", 1.5), new Rect(173, 25, 454, 284), 7, 7);
        dc.DrawRoundedRectangle(null, Stroke("#09090A", 2), new Rect(175, 27, 450, 280), 6, 6);
        dc.DrawEllipse(BrushOf("#232425"), null, new Point(400, 32), 2, 2);
        foreach (double x in new[] { 232d, 568d })
            dc.DrawEllipse(BrushOf("#080808"), Stroke("#292A2B"), new Point(x, 32), 1.6, 1.6);
        DrawDisplay(dc);
        foreach (bool left in new[] { true, false })
        {
            int x = left ? 137 : 663;
            dc.DrawEllipse(Fade("#161719", "#7C7E82"), null, new Point(x, 111), 31.5, 31.5);
            dc.DrawEllipse(BrushOf("#0A0B0C"), Stroke("#141617", 1.5), new Point(x, 111), 29, 29);
            dc.DrawEllipse(Fade("#464849", "#141617"), null, new Point(x, 111), 26, 26);
            int pad = left ? 77 : 641;
            dc.DrawRoundedRectangle(BrushOf("#0B0C0D"), Stroke("#56585A", 1.2), new Rect(pad - 2, 150, 86, 86), 9, 9);
            dc.DrawRoundedRectangle(Fade("#3A3B3C", "#292B2C", 66), Stroke("#555759", 1.1), new Rect(pad, 152, 82, 82), 7, 7);
            for (int i = 1; i < 20; i++)
                dc.DrawLine(Stroke("#1408080A", .65), new Point(pad + 4, 152 + i * 4), new Point(pad + 78, 152 + i * 4));
            int menu = left ? 128 : 643;
            dc.DrawRoundedRectangle(Fade("#3C3D3E", "#18191B"), Stroke("#08090A", 2), new Rect(menu, 34, 29, 17), 8, 8);
            if (left)
            {
                dc.DrawRectangle(null, Stroke("#CDCFD0", 1.2), new Rect(136, 40, 8, 6));
                dc.DrawRectangle(BrushOf("#28292B"), Stroke("#CDCFD0", 1.2), new Rect(140, 38, 8, 6));
            }
            else for (int i = 0; i < 3; i++) dc.DrawLine(Stroke("#E2E4E6", 1.4), new Point(menu + 9, 39 + i*3.4), new Point(menu + 20, 39 + i*3.4));
            int bottom = left ? 96 : 641;
            dc.DrawRoundedRectangle(Fade("#3B3C3F", "#222425"), Stroke("#0C0D0E", 2), new Rect(bottom, 258, 63, 27), 13, 13);
            if (left) Letter(dc, "STEAM", 127, 271, 10.8, "#D3D5D6");
            else for (int i = -1; i <= 1; i++) dc.DrawEllipse(BrushOf("#D7D9DB"), null, new Point(672 + i * 10, 271), 2.8, 2.8);
            dc.PushTransform(new RotateTransform(left ? -7 : 7, left ? 60 : 740, 265));
            for (int i = 0; i < 6; i++)
            {
                double inset = Math.Abs(i - 2.5) * 1.45;
                dc.DrawRoundedRectangle(BrushOf("#0D0E0F"), Stroke("#404243", .6), new Rect((left ? 43 : 725) + inset, 240 + i * 8.5, 32 - 2*inset, 4), 2, 2);
            }
            dc.Pop();
        }
        var dpad = Geometry.Parse("M53,51 H69 Q72,51 72,54 L72,75 H93 Q96,75 96,78 V94 Q96,97 93,97 H72 V118 Q72,121 69,121 H53 Q50,121 50,118 V97 H29 Q26,97 26,94 V78 Q26,75 29,75 H50 V54 Q50,51 53,51 Z");
        dc.DrawGeometry(Fade("#383A3B","#141617",68), Stroke("#090A0B",4.5), dpad);
        dc.DrawGeometry(null, Stroke("#56575A",1.1), dpad);
        for (int i = 0; i < 4; i++)
        {
            dc.PushTransform(new RotateTransform(i * 90,61,86));
            dc.DrawGeometry(BrushOf("#65676A"), null, Geometry.Parse("M56,65 L61,59 L66,65 Z"));
            dc.Pop();
        }
        foreach (var (x, y, button) in Faces)
        {
            dc.DrawEllipse(Fade("#09090A", "#4D4F51"), null, new Point(x, y + 1), 17.1, 17.1);
            dc.DrawEllipse(Fade("#444648", "#0F1011", 65), Stroke("#0B0B0C",1.5), new Point(x, y), 15, 15);
            dc.DrawEllipse(null, Stroke("#5C5F61", .7), new Point(x, y - .5), 13.7, 13.7);
            Letter(dc, button.ToString(), x, y - 1, 15.5);
        }
    }

    // The Deck's screen, switched off apart from the SDC mark.
    private static void DrawDisplay(DrawingContext dc)
    {
        dc.DrawRoundedRectangle(BrushOf("#131415"), null, new Rect(196, 39, 408, 255), 3, 3);
        dc.PushTransform(new TranslateTransform(350, 116));
        dc.DrawGeometry(BrushOf("#8E9092"), null, Geometry.Parse("M26 21 H57 C99 21 91 79 50 79 H14 L21 65 H50 C71 65 78 35 55 35 H19 Z"));
        dc.DrawGeometry(Lit, null, Geometry.Parse("M19,43 H53 L46,57 H12 Z"));
        dc.Pop();
    }

    private static void DrawBack(DrawingContext dc)
    {
        foreach (bool left in new[] { true, false })
        {
            int x = left ? 646 : 67;
            dc.PushTransform(new TranslateTransform(left ? 800 : 0, 0));
            if (left) dc.PushTransform(new ScaleTransform(-1, 1));
            dc.DrawGeometry(Fade("#595B5E", "#1A1B1D", 24), Stroke("#151719", 2),
                Geometry.Parse("M44,58 Q80,18 162,42 L201,58 C211,144 168,151 180,240 L188,312 H85 Q21,315 17,229 Z"));
            dc.DrawGeometry(Fade("#1E1F21", "#37393B", 110), Stroke("#121314", 2),
                Geometry.Parse("M114,106 L157,93 C190,111 151,219 157,249 L107,252 Q73,246 73,210 L92,129 Z"));
            if (left) dc.Pop();
            dc.Pop();
            for (int i = 0; i < 2; i++)
            {
                var rect = new Rect(x, 124 + 59*i, 87, 47);
                dc.DrawRoundedRectangle(Fade("#5A5C5F", "#2B2C2E"), Stroke("#0E0F10",2.6), rect, 13, 13);
                Letter(dc, $"{(left ? "L" : "R")}{4+i}", x + 43, 147 + 59*i, 15, "#DDDEE0");
            }
            var trigger = new Rect(left ? 674 : 37, 34, 89, 62);
            dc.DrawRoundedRectangle(Fade("#202224", "#4A4C4E"), Stroke("#18191A",2), trigger, 19, 19);
            Letter(dc, left ? "L2" : "R2", trigger.X + 44, 63, 16);
            var shoulder = new Rect(left ? 570 : 143, 31, 87, 30);
            dc.DrawRoundedRectangle(Fade("#494B4D","#202224"), Stroke("#121314",1.8), shoulder, 8,8);
            Letter(dc, left ? "L1" : "R1", shoulder.X+43, 45, 13);
            foreach (int y in new[] { 45, 287 })
                dc.DrawEllipse(BrushOf("#0A0B0B"), Stroke("#555659"), new Point(left ? 542 : 258, y), 5, 5);
        }
        for (int i = 0; i < 8; i++)
            dc.DrawRoundedRectangle(BrushOf("#0D0E0F"), Stroke("#535456", .65), new Rect(457, 158 + i*11, 129, 6), 3, 3);
        Letter(dc, "S D C", 400, 124, 24, "#5B5C5F");
    }
}
