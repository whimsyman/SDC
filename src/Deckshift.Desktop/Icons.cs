using System.Windows.Shapes;
using System.Windows.Data;
using Path = System.Windows.Shapes.Path;

namespace Deckshift.Desktop;

public static partial class Ui
{
    private static readonly Dictionary<string, string> Paths = new()
    {
        ["dash"] = "M3,4 Q3,3 4,3 H9 Q10,3 10,4 V9 Q10,10 9,10 H4 Q3,10 3,9 Z M14,4 Q14,3 15,3 H20 Q21,3 21,4 V9 Q21,10 20,10 H15 Q14,10 14,9 Z M3,15 Q3,14 4,14 H9 Q10,14 10,15 V20 Q10,21 9,21 H4 Q3,21 3,20 Z M14,15 Q14,14 15,14 H20 Q21,14 21,15 V20 Q21,21 20,21 H15 Q14,21 14,20 Z",
        ["game"] = "M8,6 H16 C19,6 20.3,7.5 21,11 L22,16 Q22.7,21 19,19 L15.6,16 H8.4 L5,19 Q1,21 2,16 L3,11 Q4,6 8,6 Z M6,11.5 H10 M8,9.5 V13.5 M15,12.5 H15.3 M17.4,10.4 H17.7",
        ["buttons"] = "M12,2 A3,3 0 1 1 11.99,2 M5,9 A3,3 0 1 1 4.99,9 M19,9 A3,3 0 1 1 18.99,9 M12,16 A3,3 0 1 1 11.99,16",
        ["sticks"] = "M12,2 A4,4 0 1 1 11.99,2 M12,10 V16 M7,12 H5 L2,19 Q2,21 4,21 H20 Q22,21 22,19 L19,12 H17 M16,16 H17",
        ["gyro"] = "M2.5,12 A9.5,4.5 0 1 0 21.5,12 A9.5,4.5 0 1 0 2.5,12 M12,2 A4.5,10 32 1 0 12.1,2 M12,12 H12.1",
        ["pads"] = "M5,3 H19 Q21,3 21,5 V19 Q21,21 19,21 H5 Q3,21 3,19 V5 Q3,3 5,3 Z M3,15 H21 M12,15 V21 M8,10 L11,7 M13,11 L16,8",
        ["sliders"] = "M3,5 H8 M12,5 H21 M10,3 A2,2 0 1 1 9.99,3 M3,12 H14 M18,12 H21 M16,10 A2,2 0 1 1 15.99,10 M3,19 H6 M10,19 H21 M8,17 A2,2 0 1 1 7.99,17",
        ["profiles"] = "M2,7 L12,2 L22,7 L12,12 Z M2,12 L12,17 L22,12 M2,17 L12,22 L22,17",
        ["pulse"] = "M2,12 H7 L10,3 L14,21 L17,12 H22",
        ["settings"] = "M10,2 H14 L14.8,4.4 L17,5.4 L19.4,4.4 L21.7,8 L19.9,10 V14 L21.7,16 L19.4,19.6 L17,18.6 L14.8,19.6 L14,22 H10 L9.2,19.6 L7,18.6 L4.6,19.6 L2.3,16 L4.1,14 V10 L2.3,8 L4.6,4.4 L7,5.4 L9.2,4.4 Z M12,8.5 A3.5,3.5 0 1 0 12.01,8.5",
        ["driver"] = "M6,4 H18 L22,15 V19 Q22,21 20,21 H4 Q2,21 2,19 V15 Z M2,14 H22 M6,17.5 H6.1 M10,17.5 H10.1",
        ["chip"] = "M5,5 H19 V19 H5 Z M9,9 H15 V15 H9 Z M9,2 V5 M15,2 V5 M9,19 V22 M15,19 V22 M2,9 H5 M2,15 H5 M19,9 H22 M19,15 H22",
        ["volume"] = "M3,9 H7 L12,5 V19 L7,15 H3 Z M16,8 Q20,12 16,16 M19,5 Q25,12 19,19",
        ["light"] = "M12,7.5 A4.5,4.5 0 1 1 11.99,7.5 M12,2 V4 M12,20 V22 M2,12 H4 M20,12 H22 M5,5 L6.5,6.5 M17.5,17.5 L19,19 M5,19 L6.5,17.5 M17.5,6.5 L19,5",
        ["power"] = "M12,2 V12 M6.5,5 A9,9 0 1 0 17.5,5",
        ["bolt"] = "M13.5,2 L4,14 H11 L10,22 L20,9 H13 Z",
        ["speed"] = "M3,18 A10,10 0 1 1 21,18 H3 Z M12,14 L17,9 M5,12 H6 M12,6 V7 M18,12 H19",
        ["fan"] = "M12,9.6 A2.4,2.4 0 1 1 11.99,9.6 M10,10.5 C0,7 12,-3 14,4 Q14,7 12,9.6 M13.5,10 C17,0 27,12 20,14 Q17,14 14.4,12 M14,13.5 C24,17 12,27 10,20 Q10,17 12,14.4 M10.5,14 C7,24 -3,12 4,10 Q7,10 9.6,12",
        ["screen"] = "M4,3 H20 Q22,3 22,5 V15 Q22,17 20,17 H4 Q2,17 2,15 V5 Q2,3 4,3 M12,17 V21 M8,21 H16",
        ["panel"] = "M4,4 H20 Q22,4 22,6 V18 Q22,20 20,20 H4 Q2,20 2,18 V6 Q2,4 4,4 M14,4 V20 M17.5,8 H18.5 M17.5,12 H18.5",
        ["wifi"] = "M2,8 Q12,-1 22,8 M5,12 Q12,6 19,12 M8.5,16 Q12,13 15.5,16 M12,19 V19.2",
        ["bluetooth"] = "M5,6 L18,17 L11,22 V2 L18,7 L5,18",
        ["keyboard"] = "M3,5 H21 Q22,5 22,6 V18 Q22,19 21,19 H3 Q2,19 2,18 V6 Q2,5 3,5 M6,9 H6.1 M10,9 H10.1 M14,9 H14.1 M18,9 H18.1 M6,12 H6.1 M10,12 H10.1 M14,12 H14.1 M18,12 H18.1 M8,15 H16",
        ["download"] = "M12,3 V15 M7,10 L12,15 L17,10 M3,16 V20 H21 V16",
        ["upload"] = "M12,15 V3 M7,8 L12,3 L17,8 M3,16 V20 H21 V16",
        ["folder"] = "M2,5 H10 L12,8 H22 V20 H2 Z",
        ["copy"] = "M9,9 H21 V21 H9 Z M5,15 H3 V3 H15 V5",
        ["rename"] = "M3,21 L4,16 L17,3 Q18,2 19,3 L21,5 Q22,6 21,7 L8,20 Z M15,5 L19,9",
        ["trash"] = "M3,6 H21 M9,6 V3 H15 V6 M6,6 L7,21 H17 L18,6 M10,10 V17 M14,10 V17",
        ["refresh"] = "M4,10 A8,8 0 1 1 5,17 M4,4 V10 H10",
        ["vibe"] = "M9,5 H15 Q16,5 16,6 V18 Q16,19 15,19 H9 Q8,19 8,18 V6 Q8,5 9,5 M5,8 V16 M2,10 V14 M19,8 V16 M22,10 V14",
        ["check"] = "M4,12 L9,17 L20,6",
        ["left"] = "M15,5 L8,12 L15,19",
        ["right"] = "M9,5 L16,12 L9,19",
        ["down"] = "M5,9 L12,16 L19,9",
        ["out"] = "M6,18 L18,6 M7,6 H18 V17",
        ["arrow"] = "M4,12 H20 M13,5 L20,12 L13,19",
        ["pause"] = "M8,5 V19 M16,5 V19",
        ["play"] = "M6,4 V20 L20,12 Z",
        ["plus"] = "M12,4 V20 M4,12 H20",
        ["x"] = "M5,5 L19,19 M19,5 L5,19",
        ["min"] = "M4,12 H20",
        ["max"] = "M5,5 H19 V19 H5 Z",
        ["restore"] = "M4,8 H16 V20 H4 Z M8,8 V4 H20 V16 H16",
        ["info"] = "M12,2 A10,10 0 1 1 11.99,2 M12,11 V16 M12,7 V7.2",
        ["warning"] = "M10,4 Q12,1 14,4 L22,18 Q23,21 20,21 H4 Q1,21 2,18 Z M12,9 V13 M12,16 V16.2",
        ["target"] = "M12,4 A8,8 0 1 1 11.99,4 M12,1 V7 M12,17 V23 M1,12 H7 M17,12 H23 M12,12 V12.1",
        ["exit"] = "M10,4 H4 V20 H10 M9,12 H21 M16,7 L21,12 L16,17",
        ["flip"] = "M4,9 A9,6 0 0 1 20,9 M20,4 V9 H15 M20,15 A9,6 0 0 1 4,15 M4,20 V15 H9"
    };

    public static FrameworkElement Icon(string name, double size = 20, Brush? color = null, double stroke = 1.8)
    {
        var path = new Path
        {
            Data = Geometry.Parse(Paths[name]), StrokeThickness = stroke, StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
        };
        if (color != null) path.Stroke = color;
        else path.SetBinding(Shape.StrokeProperty, new Binding("(TextElement.Foreground)") { RelativeSource = RelativeSource.Self });
        return new Viewbox { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center,
            Child = new Canvas { Width = 24, Height = 24, Children = { path } } };
    }
}
