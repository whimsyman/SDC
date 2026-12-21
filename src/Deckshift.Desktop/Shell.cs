using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Shell;
using System.Windows.Threading;
using static Deckshift.Desktop.Ui;

namespace Deckshift.Desktop;

public abstract partial class Shell : Window
{
    private readonly Grid _layout = new();
    private readonly StackPanel _mainLinks = new(), _utilityLinks = new();
    private readonly Dictionary<string, (Button Button, string Label, string Symbol)> _nav = new();
    private readonly ContentControl _title = new(), _tools = new();
    private readonly ScrollViewer _scroll = Scroller(new Grid());
    private readonly Grid _sheet = new() { Background = Paint("#BA060910"), Visibility = Visibility.Collapsed };
    private readonly Border _toast = Box(new Grid(), Paint("#263141"), 10, 14, Paint("#46536B"));
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    private readonly Action _exit;
    private readonly Func<bool> _keep;
    private FrameworkElement? _previousFocus;
    private bool _allowClose;
    public string Page { get; private set; } = "";
    public bool DialogOpen => _sheet.Visibility == Visibility.Visible;
    protected virtual bool CanDismiss => true;
    protected ContentControl SidebarFooter { get; } = new();
    public event Action? SentToTray;

    protected Shell(string appName, string tagline, string icon, Func<bool> keep, Action exit)
    {
        _exit = exit; _keep = keep;
        Title = appName;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var work = SystemParameters.WorkArea;
        Width = Math.Min(1170, work.Width - (work.Width > 1240 ? 40 : 8));
        Height = Math.Min(744, work.Height - (work.Height > 800 ? 32 : 8));
        MinWidth = Math.Min(765, work.Width); MinHeight = Math.Min(465, work.Height);
        Background = ColorOf("Base"); Foreground = High;
        FontFamily = (FontFamily)Application.Current.FindResource("Body"); FontSize = 14;
        var logo = new System.Windows.Media.Imaging.IconBitmapDecoder(new Uri("pack://application:,,,/" + icon),
            System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
        Icon = logo.Frames.OrderByDescending(f => f.PixelWidth).First();
        _layout.Background = Background;
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 32, GlassFrameThickness = new Thickness(0), UseAeroCaptionButtons = false,
            CornerRadius = new CornerRadius(0), ResizeBorderThickness = new Thickness(5)
        });
        var nav = new DockPanel { Margin = new Thickness(15, 23, 15, 18) };
        var brandIcon = new Image { Source = Icon, Width = 45, Height = 45 }.MarginOf(0, 0, 9);
        RenderOptions.SetBitmapScalingMode(brandIcon, BitmapScalingMode.HighQuality);
        var brand = Row(brandIcon,
            Stack(Head(appName, appName.Length > 5 ? 19 : 24), Text(tagline, 12, Mid)));
        brand.Margin = new Thickness(5, 0, 0, 27);
        DockPanel.SetDock(brand, Dock.Top); nav.Children.Add(brand);
        var bottom = Stack(SidebarFooter, Divider(13), _utilityLinks);
        DockPanel.SetDock(bottom, Dock.Bottom); nav.Children.Add(bottom);
        nav.Children.Add(_mainLinks);
        var rail = Box(nav, ColorOf("Sidebar"), 0, 0, Line);
        rail.BorderThickness = new Thickness(0, 0, 1, 0); rail.Width = 215;
        var area = new DockPanel { Margin = new Thickness(30, 38, 16, 18) };
        _title.VerticalAlignment = _tools.VerticalAlignment = VerticalAlignment.Center;
        var top = Sides(_title, _tools).MarginOf(0, 0, 14, 19);
        top.MinHeight = 43;
        DockPanel.SetDock(top, Dock.Top); area.Children.Add(top); area.Children.Add(_scroll);
        _layout.Children.Add(Sides(area, null, rail));
        var min = Glyph("min", "Minimize", () => WindowState = WindowState.Minimized);
        var max = Glyph("max", "Maximize or restore", () => WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal : WindowState.Maximized);
        var close = Glyph("x", "Close", Close);
        foreach (var button in new[] { min, max, close })
        {
            button.Padding = new Thickness(6); button.Width = 44; button.MinHeight = 31; button.IsTabStop = false;
        }
        var controls = Row(min, max, close);
        controls.HorizontalAlignment = HorizontalAlignment.Right; controls.VerticalAlignment = VerticalAlignment.Top;
        WindowChrome.SetIsHitTestVisibleInChrome(controls, true);
        _layout.Children.Add(controls);
        _layout.Children.Add(_sheet);
        _sheet.MouseLeftButtonDown += (_, e) => { if (e.OriginalSource == _sheet) Dismiss(); };
        _toast.VerticalAlignment = VerticalAlignment.Bottom; _toast.HorizontalAlignment = HorizontalAlignment.Center;
        _toast.Margin = new Thickness(0, 0, 0, 28); _toast.MaxWidth = 610; _toast.Visibility = Visibility.Collapsed;
        _toast.MouseLeftButtonDown += (_, _) => _toast.Visibility = Visibility.Collapsed;
        _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); _toast.Visibility = Visibility.Collapsed; };
        _layout.Children.Add(_toast);
        Content = _layout;
        SizeChanged += (_, _) => Fit();
        StateChanged += (_, _) =>
        {
            _layout.Margin = new Thickness(WindowState == WindowState.Maximized ? 7 : 0);
            max.Content = Ui.Icon(WindowState == WindowState.Maximized ? "restore" : "max", 17, Mid);
        };
        Closing += (_, e) =>
        {
            if (_allowClose) return;
            e.Cancel = true;
            if (_keep()) { Hide(); SentToTray?.Invoke(); }
            else Dispatcher.InvokeAsync(_exit);
        };
        PreviewKeyDown += (_, e) => { if (RouteKey(e.Key, Keyboard.FocusedElement as FrameworkElement)) e.Handled = true; };
    }

    internal bool RouteKey(Key key, FrameworkElement? focus)
    {
        if (key == Key.Escape)
        {
            if (DialogOpen) Dismiss();
            else if (CanDismiss && Page != "home") { Navigate("home"); _nav["home"].Button.Focus(); }
            else if (CanDismiss) { Hide(); SentToTray?.Invoke(); }
            return true;
        }
        if (key == Key.Enter && focus is ButtonBase button && button.IsEnabled)
        {
            if (button is CheckBox toggle) toggle.IsChecked = toggle.IsChecked != true;
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            return true;
        }
        if (key is not (Key.Left or Key.Right or Key.Up or Key.Down)) return false;
        if (focus == null || focus == this || !focus.IsVisible || !IsAncestorOf(focus))
        {
            if (DialogOpen) return _sheet.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
            return _nav.TryGetValue(Page, out var entry) && entry.Button.Focus();
        }
        if (focus is Slider or TextBox && key is Key.Left or Key.Right) return false;
        var direction = key switch
        {
            Key.Left => FocusNavigationDirection.Left, Key.Right => FocusNavigationDirection.Right,
            Key.Up => FocusNavigationDirection.Up, _ => FocusNavigationDirection.Down
        };
        return focus.MoveFocus(new TraversalRequest(direction)) || focus is Slider;
    }

    private void Fit()
    {
        double scale = Math.Min(1, Math.Min((ActualWidth - 8) / 1040, (ActualHeight - 8) / 650));
        scale = Math.Max(.68, scale);
        _layout.LayoutTransform = Math.Abs(scale - 1) < .005 ? Transform.Identity : new ScaleTransform(scale, scale);
    }

    public void Reveal()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate(); Focus();
    }

    public void Finish()
    {
        _allowClose = true; _toastTimer.Stop(); Close();
    }

    // Validate the published WPF resources without opening a foreground window.
    public void CheckLayout(params string[] pages)
    {
        ShowActivated = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = Top = -20000;
        Opacity = 0;
        Width = 850; Height = 496;
        Show();
        foreach (string page in pages)
        {
            Navigate(page);
            UpdateLayout();
            if (_scroll.ActualWidth < 10 || _scroll.ActualHeight < 10 || Page != page)
                throw new InvalidOperationException("Page failed to load. " + page);
        }
        Hide();
    }

    protected void AddNav(string id, string label, string symbol, bool bottom = false, Action? action = null)
    {
        var btn = Btn(label, action ?? (() => Navigate(id)), ghost: true);
        btn.MinHeight = 45; btn.Padding = Space(14, 9);
        btn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        btn.Margin = new Thickness(0, 0, 0, 4);
        _nav[id] = (btn, label, symbol);
        (bottom ? _utilityLinks : _mainLinks).Children.Add(btn);
    }

    public void Navigate(string page, bool preserveScroll = false)
    {
        if (DialogOpen && !CanDismiss) return;
        Dismiss();
        double offset = preserveScroll && page == Page ? _scroll.VerticalOffset : 0;
        var old = Keyboard.FocusedElement as FrameworkElement;
        int keepIndex = preserveScroll && page == Page && old != null && _scroll.IsAncestorOf(old)
            ? FocusableElements(_scroll).ToList().IndexOf(old) : -1;
        Page = page;
        foreach (var (id, item) in _nav)
        {
            var btn = item.Button;
            bool selected = page == id;
            btn.Background = selected ? ColorOf("Tint") : Clear;
            btn.Foreground = selected ? Accent : Mid;
            btn.Content = Sides(Text(item.Label, 14.5, btn.Foreground, selected),
                id == "other" ? Ui.Icon("out", 15, Low) : null, Ui.Icon(item.Symbol, 20, btn.Foreground).MarginOf(0, 0, 12));
        }
        _title.Content = Head(_nav[page].Label, 29);
        _tools.Content = null;
        var body = BuildPage(page);
        _scroll.Content = Box(body, Clear, 0).MarginOf(0, 0, 14, 6);
        _scroll.ScrollToVerticalOffset(offset);
        if (keepIndex >= 0) Dispatcher.InvokeAsync(() =>
        {
            if (IsActive && !DialogOpen && body.IsVisible)
                FocusableElements(_scroll).ElementAtOrDefault(keepIndex)?.Focus();
        }, DispatcherPriority.Loaded);
    }

    private static IEnumerable<FrameworkElement> FocusableElements(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is Button or Slider or TextBox or CheckBox)
            {
                if (child is FrameworkElement { IsVisible:true, IsEnabled:true } item) yield return item;
                continue;
            }
            foreach (var next in FocusableElements(child)) yield return next;
        }
    }

    protected void Header(UIElement title, UIElement? actions = null)
    {
        _title.Content = title;
        _tools.Content = actions;
    }

    protected abstract FrameworkElement BuildPage(string page);
    public void RefreshPage() => Navigate(Page, true);

    public void Toast(string message, bool warning = false)
    {
        _toastTimer.Stop();
        _toast.Child = Sides(Text(message, 14, High, false, true), null, Ui.Icon(warning ? "warning" : "check", 19, warning ? Gold : Accent).MarginOf(0, 0, 11));
        _toast.Visibility = Visibility.Visible; _toastTimer.Start();
    }

    public void Try(Action action)
    {
        try { action(); }
        catch (Exception ex) { Suite.Log(ex.ToString()); Toast(ex.Message, true); }
    }

    public virtual void Dismiss()
    {
        if (!DialogOpen || !CanDismiss) return;
        _sheet.Children.Clear(); _sheet.Visibility = Visibility.Collapsed;
        if (_previousFocus?.IsVisible == true) _previousFocus.Focus();
        _previousFocus = null;
    }

    public void Sheet(string title, UIElement body, double width = 495, FrameworkElement? focus = null, bool closable = true)
    {
        if (!DialogOpen) _previousFocus = Keyboard.FocusedElement as FrameworkElement;
        _sheet.Children.Clear();
        var top = Sides(Head(title, 22), closable ? Glyph("x", "Close dialog", Dismiss) : null).MarginOf(0, 0, 0, 12);
        var dock = new DockPanel();
        DockPanel.SetDock(top, Dock.Top); dock.Children.Add(top);
        dock.Children.Add(Scroller(body));
        var dialog = Box(dock, ColorOf("Panel"), 16, 24, Paint("#394354"));
        dialog.MaxWidth = width;
        dialog.Margin = new Thickness(30, 44, 30, 38);
        dialog.VerticalAlignment = VerticalAlignment.Center;
        KeyboardNavigation.SetTabNavigation(dialog, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetDirectionalNavigation(dialog, KeyboardNavigationMode.Contained);
        _sheet.Children.Add(dialog);
        _sheet.Visibility = Visibility.Visible;
        Dispatcher.InvokeAsync(() =>
        {
            if (!dialog.IsVisible) return;
            if (focus != null) focus.Focus();
            else dialog.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        }, DispatcherPriority.Loaded);
    }

    public void Confirm(string title, string detail, string accept, Action proceed)
    {
        Sheet(title, Stack(Note(detail, 14), Row(Btn("Cancel", Dismiss).MarginOf(0, 0, 10),
            Btn(accept, () => { Dismiss(); Try(proceed); }, primary: true)).MarginOf(0, 22)));
    }

    public void Choose<T>(string title, IEnumerable<(T Value, string Label)> items, T selected,
        Action<T> changed, bool search = false)
    {
        var values = items.ToArray();
        var list = new StackPanel();
        var filter = new TextBox { ToolTip = "Filter the list" }.Named("Search options");
        void Fill(string match)
        {
            list.Children.Clear();
            foreach (var (value, label) in values)
            {
                if (!label.Contains(match.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
                var btn = Btn(label, () => { Dismiss(); Try(() => changed(value)); }, ghost: true);
                btn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                btn.Content = Sides(Text(label, 14, High), EqualityComparer<T>.Default.Equals(value, selected) ? Ui.Icon("check", 17, Accent) : null);
                btn.MinHeight = 43;
                if (EqualityComparer<T>.Default.Equals(value, selected)) btn.Background = ColorOf("Tint");
                list.Children.Add(btn);
            }
            if (list.Children.Count == 0) list.Children.Add(Note("No matching actions.").MarginOf(0, 16));
        }
        Fill("");
        if (search)
        {
            filter.TextChanged += (_, _) => Fill(filter.Text);
            var scroll = Scroller(list); scroll.MaxHeight = 332;
            Sheet(title, Stack(Note("Search actions").MarginOf(0, 0, 0, 6), filter.MarginOf(0, 0, 0, 10), scroll), 472, filter);
        }
        else Sheet(title, list, 445);
    }

    public void NameDialog(string title, string start, Action<string> save)
    {
        var input = new TextBox { Text = start, MaxLength = 40 }.Named("Profile name");
        input.SelectAll();
        void Apply()
        {
            if (string.IsNullOrWhiteSpace(input.Text) || input.Text.Any(char.IsControl)) { Toast("Enter a profile name.", true); return; }
            Dismiss();
            Try(() => save(input.Text.Trim()));
        }
        input.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Apply(); } };
        Sheet(title, Stack(Note("Profile name").MarginOf(0, 0, 0, 6), input, Row(Btn("Save", Apply, primary: true),
            Glyph("keyboard", "On-screen keyboard", () => Try(() => Suite.Open("osk.exe"))).MarginOf(6)).MarginOf(0, 16)), focus: input);
    }
}
