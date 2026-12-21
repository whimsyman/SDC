using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Shapes;

namespace Deckshift.Desktop;

public static partial class Ui
{
    public static void LoadTheme(bool manager)
    {
        var resources = Application.Current.Resources;
        resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Deckshift.Desktop;component/Theme.xaml", UriKind.Relative) });
        if (manager)
        {
            resources["Accent"] = Paint("#B3A5FF");
            resources["Ink"] = Paint("#19142B");
            resources["Tint"] = Paint("#2A2544");
        }
    }

    public static SolidColorBrush Paint(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
    public static Brush ColorOf(string name) => (Brush)Application.Current.FindResource(name);
    public static Brush Accent => ColorOf("Accent");
    public static Brush Mid => ColorOf("Mid");
    public static Brush Low => ColorOf("Low");
    public static Brush High => ColorOf("High");
    public static Brush Line => ColorOf("Line");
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
    public static TextBlock Note(string value, double size = 13) => Text(value, size, Mid, false, true);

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
    public static Grid Columns(UIElement left, UIElement right, double between = 16, double ratio = 1)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ratio, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(between) });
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
    public static Border Box(UIElement child, Brush? background = null, double radius = 12, double padding = 0, Brush? stroke = null) =>
        new()
        {
            Background = background ?? ColorOf("Panel"), Child = child, Padding = new Thickness(padding),
            CornerRadius = new CornerRadius(radius), BorderBrush = stroke, BorderThickness = new Thickness(stroke == null ? 0 : 1)
        };
    public static Border Card(UIElement child, double padding = 20) => Box(child, null, 13, padding, Line);
    public static Border Divider(double margin = 12) =>
        new() { Background = Line, Height = 1, Margin = new Thickness(0, margin, 0, margin) };

    public static Button Btn(string label, Action action, string? icon = null, bool primary = false, bool ghost = false)
    {
        var button = new Button { Foreground = High }.Named(label);
        if (primary) { button.Background = Accent; button.Foreground = ColorOf("Ink"); button.BorderBrush = Accent; }
        if (ghost) { button.Background = Clear; button.Foreground = Mid; button.BorderBrush = Clear; }
        if (icon == null) button.Content = label;
        else button.Content = Row(Icon(icon, 17, button.Foreground, icon == "pause" ? 2.6 : 1.9).MarginOf(0, 0, 9), Inherit(label));
        button.Click += (_, _) => action();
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

    public static Border Badge(string text, string tone, bool dot = true)
    {
        var ink = ColorOf(tone);
        var background = ink.Clone();
        background.Opacity = .11;
        var content = Row(Text(text, 12.5, ink, true));
        if (dot) content.Children.Insert(0, new Ellipse { Fill = ink, Width = 7, Height = 7 }.MarginOf(0, 1, 7));
        var badge = Box(content, background, 14);
        badge.Padding = Space(11, 5);
        badge.VerticalAlignment = VerticalAlignment.Center; badge.HorizontalAlignment = HorizontalAlignment.Left;
        return badge;
    }

    public static Border Tile(string icon, double size = 38, Brush? brush = null)
    {
        var box = Box(Icon(icon, size * .54, brush ?? Accent), ColorOf("Tint"), 9);
        box.Width = box.Height = size;
        box.VerticalAlignment = VerticalAlignment.Center;
        return box;
    }

    public static DockPanel Setting(string title, string? hint, FrameworkElement action, string? icon = null)
    {
        action.VerticalAlignment = VerticalAlignment.Center;
        action.Margin = new Thickness(14, 0, 0, 0);
        var label = Stack(Text(title, 15, High, true));
        if (!string.IsNullOrWhiteSpace(hint)) label.Children.Add(Note(hint).MarginOf(0, 3));
        label.VerticalAlignment = VerticalAlignment.Center;
        return Sides(label, action, icon == null ? null : Tile(icon).MarginOf(0, 0, 14));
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
        var number = Text(Format(value), 14, Accent, true);
        var slider = new Slider { Minimum = lo, Maximum = hi, Value = value, SmallChange = 1, LargeChange = 5 }.Named(label);
        slider.ValueChanged += (_, args) => { int n = (int)Math.Round(args.NewValue); number.Text = Format(n); change(n); };
        return Stack(Sides(Text(label, 14, Mid), number), slider);
    }

    public static Grid Segments<T>(IEnumerable<(T Value, string Label)> items, T selected, Action<T> choose, double minHeight = 36)
    {
        var root = new Grid();
        var grid = new UniformGrid { Rows = 1 };
        foreach (var (value, label) in items)
        {
            bool active = EqualityComparer<T>.Default.Equals(value, selected);
            var btn = Btn(label, () => choose(value), ghost: true);
            btn.Foreground = active ? Accent : Mid; btn.Background = active ? ColorOf("Tint") : Clear;
            btn.Padding = Space(9, 5); btn.MinHeight = minHeight;
            btn.BorderBrush = active ? new SolidColorBrush(((SolidColorBrush)Accent).Color) { Opacity = .27 } : Clear;
            grid.Children.Add(btn);
        }
        root.Children.Add(Box(grid, Paint("#0F131B"), 10, 3, Line));
        return root;
    }

    public static Button Pick(string heading, string value, Action<Button> choose, string? icon = null, double width = 182)
    {
        var btn = new Button { HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = Space(12, 8) }
            .Named(heading + " · " + value);
        if (width > 0) btn.Width = width;
        btn.Content = Sides(Inherit(value), Icon("down", 15, Mid).MarginOf(9), icon == null ? null : Icon(icon, 18, Mid).MarginOf(0, 0, 10));
        btn.Click += (_, _) => choose(btn);
        return btn;
    }

    public static ScrollViewer Scroller(UIElement content) => new()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        PanningMode = PanningMode.VerticalOnly, Content = content, CanContentScroll = false, Focusable = false
    };
}
