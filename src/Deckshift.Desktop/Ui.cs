using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Shapes;

namespace Deckshift.Desktop;

public static partial class Ui
{
    // Both apps and the quick settings menu use the same theme.
    public static void LoadTheme() => Application.Current.Resources.MergedDictionaries.Add(
        new ResourceDictionary { Source = new Uri("/Deckshift.Desktop;component/Theme.xaml", UriKind.Relative) });

    public static Brush ColorOf(string name) => (Brush)Application.Current.FindResource(name);
    public static Brush Faded(string name, double opacity)
    {
        var brush = ColorOf(name).Clone();
        brush.Opacity = opacity; brush.Freeze();
        return brush;
    }
    public static CornerRadius Corner => (CornerRadius)Application.Current.FindResource("Corner");
    public static CornerRadius DialogCorner => (CornerRadius)Application.Current.FindResource("DialogCorner");
    private static double Gap(string name) => (double)Application.Current.FindResource(name);
    public static Brush Accent => ColorOf("Accent");
    public static Brush Mid => ColorOf("Mid");
    public static Brush Low => ColorOf("Low");
    public static Brush High => ColorOf("High");
    public static Brush Line => ColorOf("Line");
    public static Brush Ink => ColorOf("Ink");
    public static Brush Gold => ColorOf("Gold");
    public static Brush Danger => ColorOf("Danger");
    public static Brush Clear => Brushes.Transparent;
    public static Thickness Space(double x, double y) => new(x, y, x, y);

    public static T MarginOf<T>(this T element, double l, double t = 0, double r = 0, double b = 0) where T : FrameworkElement
    { element.Margin = new Thickness(l, t, r, b); return element; }

    public static T Named<T>(this T element, string name) where T : FrameworkElement
    { AutomationProperties.SetName(element, name); return element; }

    public static TextBlock Text(string value, double size = 14, Brush? color = null, bool strong = false, bool wrap = false) =>
        new()
        {
            Text = value, FontSize = size, Foreground = color ?? High, FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal,
            TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, VerticalAlignment = VerticalAlignment.Center
        };

    public static TextBlock Head(string value, double size = 18) => new()
    {
        Text = value, FontSize = size, FontFamily = (FontFamily)Application.Current.FindResource("Display"),
        FontWeight = FontWeights.SemiBold, Foreground = High, TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center
    };
    public static TextBlock PageTitle(string value) => Head(value, 28);
    public static TextBlock Note(string value, double size = 13) => Text(value, size, Mid, false, true);
    // A state in words, such as Connected. The colour only backs up what the words say.
    public static TextBlock Status(string value, string tone) => Text(value, 14, ColorOf(tone), true);

    public static StackPanel Stack(params UIElement[] elements)
    {
        var box = new StackPanel();
        foreach (var element in elements) box.Children.Add(element);
        return box;
    }
    public static StackPanel Row(params UIElement[] elements)
    {
        var box = Stack(elements);
        box.Orientation = Orientation.Horizontal; box.VerticalAlignment = VerticalAlignment.Center;
        return box;
    }
    public static Grid Columns(UIElement left, UIElement right, double? between = null, double ratio = 1)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ratio, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(between ?? Gap("ColumnGap")) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.Children.Add(left); Grid.SetColumn(right, 2); grid.Children.Add(right);
        return grid;
    }
    public static DockPanel Sides(UIElement center, UIElement? right = null, UIElement? left = null)
    {
        var grid = new DockPanel();
        if (right != null) { DockPanel.SetDock(right, Dock.Right); grid.Children.Add(right); }
        if (left != null) { DockPanel.SetDock(left, Dock.Left); grid.Children.Add(left); }
        grid.Children.Add(center);
        return grid;
    }
    public static Border Box(UIElement child, Brush background, CornerRadius radius = default, double padding = 0, Brush? stroke = null) =>
        new()
        {
            Background = background, Child = child, Padding = new Thickness(padding),
            CornerRadius = radius, BorderBrush = stroke, BorderThickness = new Thickness(stroke == null ? 0 : 1)
        };
    public static Border Divider(double? margin = null)
    {
        double gap = margin ?? Gap("RowGap");
        return new() { Background = Line, Height = 1, Margin = new Thickness(0, gap, 0, gap) };
    }

    // Settings, one under the other with a thin line between them.
    public static StackPanel Rows(params UIElement[] rows)
    {
        var box = new StackPanel();
        foreach (var row in rows)
        {
            if (box.Children.Count > 0) box.Children.Add(Divider());
            box.Children.Add(row);
        }
        return box;
    }
    // One part of a page. A line across the top and space around it do the job a box would.
    public static Border Section(string? title, UIElement body, UIElement? right = null)
    {
        // One height for the headings, so columns side by side stay level when only one has a link.
        DockPanel Heading() { var row = Sides(Head(title!, 17), right).MarginOf(0, 0, 0, 9); row.MinHeight = 28; return row; }
        var content = title == null ? body : Stack(Heading(), body);
        return new() { BorderBrush = Line, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 14, 0, 0), Child = content };
    }
    public static StackPanel Sections(params FrameworkElement?[] sections)
    {
        var box = new StackPanel();
        foreach (var section in sections.OfType<FrameworkElement>())
        {
            if (box.Children.Count > 0) section.Margin = new Thickness(0, Gap("SectionGap"), 0, 0);
            box.Children.Add(section);
        }
        return box;
    }

    public static Button Btn(string label, Action action, bool primary = false, bool ghost = false, string? icon = null)
    {
        var button = new Button { Foreground = High }.Named(label);
        if (primary) { button.Background = Accent; button.Foreground = Ink; }
        if (ghost) { button.Background = Clear; button.Foreground = Mid; }
        if (icon == null) button.Content = label;
        else button.Content = Row(Icon(icon, 17, button.Foreground, icon == "pause" ? 2.6 : 1.9).MarginOf(0, 0, 9), Inherit(label));
        button.Click += (_, _) => action();
        return button;
    }

    // A small action beside a heading.
    public static Button TextLink(string label, Action action)
    {
        var button = Btn(label, action, ghost: true);
        button.Content = new TextBlock { Text = label, TextDecorations = TextDecorations.Underline };
        button.Foreground = High; button.FontWeight = FontWeights.Normal; button.FontSize = 13;
        button.MinHeight = 28; button.Padding = new Thickness(5, 3, 1, 3);
        return button;
    }

    // One line of a list to pick from. The current one has a tick.
    public static Button Choice(string title, string? detail, bool selected, Action action)
    {
        var button = Btn(title, action, ghost: true);
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.MinHeight = 43; button.Padding = Space(12, 8);
        if (selected) button.Background = ColorOf("Raised");
        var name = Text(title, 15, High, detail != null);
        button.Content = Sides(detail == null ? name : Stack(name, Note(detail).MarginOf(0, 3)),
            selected ? Icon("check", 17, High).MarginOf(12) : null);
        return button;
    }

    public static TextBlock Inherit(string value) => new()
    { Text = value, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };

    public static Button Glyph(string icon, string hint, Action action, bool ghost = true)
    {
        var btn = Btn(hint, action, ghost: ghost);
        btn.Content = Icon(icon, 18, btn.Foreground);
        btn.Padding = new Thickness(7);
        btn.ToolTip = hint;
        btn.MinWidth = 38;
        return btn;
    }

    public static DockPanel Setting(string title, string? hint, FrameworkElement action, Brush? ink = null)
    {
        action.VerticalAlignment = VerticalAlignment.Center;
        action.Margin = new Thickness(18, 0, 0, 0);
        var label = Stack(Text(title, 15, ink));
        if (!string.IsNullOrWhiteSpace(hint)) label.Children.Add(Note(hint).MarginOf(0, 3));
        label.VerticalAlignment = VerticalAlignment.Center;
        return Sides(label, action);
    }

    public static CheckBox Switch(string name, bool enabled, Action<bool> changed)
    {
        var toggle = new CheckBox { IsChecked = enabled }.Named(name);
        toggle.Click += (_, _) => changed(toggle.IsChecked == true);
        return toggle;
    }

    public static StackPanel Range(string label, int value, int lo, int hi, Action<int> change,
        string unit = "%", Func<int, string>? format = null)
    {
        string Format(int i) => format?.Invoke(i) ?? i + unit;
        var number = Text(Format(value), 14, High, true);
        var slider = new Slider { Minimum = lo, Maximum = hi, Value = value, SmallChange = 1, LargeChange = 5 }.Named(label);
        slider.ValueChanged += (_, args) => { int n = (int)Math.Round(args.NewValue); number.Text = Format(n); change(n); };
        return Stack(Sides(Text(label, 14, Mid), number), slider);
    }

    public static Border Segments<T>(IEnumerable<(T Value, string Label)> items, T selected, Action<T> choose, double minHeight = 38)
    {
        var grid = new UniformGrid { Rows = 1 };
        foreach (var (value, label) in items)
        {
            bool active = EqualityComparer<T>.Default.Equals(value, selected);
            var btn = Btn(label, () => choose(value), ghost: true);
            if (active) { btn.Foreground = Ink; btn.Background = ColorOf("Picked"); }
            btn.Padding = Space(6, 5); btn.MinWidth = 62; btn.MinHeight = minHeight;
            grid.Children.Add(btn);
        }
        return Box(grid, ColorOf("Field"), Corner);
    }

    public static Button Pick(string heading, string value, Action<Button> choose, double width = 182)
    {
        var btn = new Button { HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = Space(12, 8) }
            .Named(heading + " · " + value);
        if (width > 0) btn.Width = width;
        btn.Content = Sides(Inherit(value), Icon("down", 15, Mid).MarginOf(9));
        btn.Click += (_, _) => choose(btn);
        return btn;
    }

    public static ScrollViewer Scroller(UIElement content) => new()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        PanningMode = PanningMode.VerticalOnly, Content = content, CanContentScroll = false, Focusable = false
    };
}
