using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace DeckManager;

internal sealed class OverlayHotkey : IDisposable
{
    public static readonly string[] Choices = ["Ctrl + Alt + D", "Ctrl + Alt + Q", "Ctrl + Shift + F10", "Off"];
    private readonly HwndSource _source;
    private readonly Action _toggle;
    private const int Id = 0x5344;
    private bool _registered;
    private bool _disposed;
    public OverlayHotkey(Window owner, Action toggle)
    {
        _toggle = toggle;
        _source = HwndSource.FromHwnd(new WindowInteropHelper(owner).EnsureHandle())!;
        _source.AddHook(Hook);
    }

    public bool Register(int choice)
    {
        if (_registered) UnregisterHotKey(_source.Handle, Id);
        _registered = false;
        if (choice == 3) return true;
        (uint modifiers, uint key) = choice switch { 1 => (3u, 0x51u), 2 => (6u, 0x79u), _ => (3u, 0x44u) };
        return _registered = RegisterHotKey(_source.Handle, Id, 0x4000 | modifiers, key);
    }

    private nint Hook(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == 0x0312 && wParam == Id)
        {
            handled = true;
            _source.Dispatcher.InvokeAsync(_toggle);
        }
        return 0;
    }

    public void Dispose()
    {
        if (_disposed || _source.IsDisposed) return;
        _disposed = true;
        if (_registered) UnregisterHotKey(_source.Handle, Id);
        _source.RemoveHook(Hook);
    }
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint hwnd, int id);
}

internal abstract class FloatingWindow : Window
{
    private readonly bool _passClicks;
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private nint _previous, _display;
    private uint _previousProcess;
    private int _corner;
    private double _width, _height;
    private bool _follow;
    private Bounds _bounds;
    private bool _placed;
    internal readonly record struct Bounds(int X, int Y, int Width, int Height, uint Dpi);

    internal static Bounds Fit(int left, int top, int right, int bottom, uint dpi, int corner, double width, double height)
    {
        double scale = Math.Min(Math.Max(1, dpi / 96.0), Math.Min((bottom - top - 30) / height, (right - left - 30) / width));
        int w = Math.Max(1, (int)Math.Round(width * scale)), h = Math.Max(1, (int)Math.Round(height * scale));
        return new(corner is 0 or 2 ? left + 14 : right - w - 14, corner < 2 ? top + 14 : bottom - h - 14, w, h, dpi);
    }

    internal static bool FocusRequired(OverlayMode mode, bool exclusive) =>
        mode == OverlayMode.FocusPanel || mode == OverlayMode.Automatic && exclusive;

    internal static bool IsExclusive() => SHQueryUserNotificationState(out int state) >= 0 && state == 3;
    protected FloatingWindow(bool passClicks)
    {
        _passClicks = passClicks;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        ShowActivated = false; ShowInTaskbar = false;
        AllowsTransparency = true; Topmost = true; Background = Clear;
        Foreground = High; FontSize = 14;
        FontFamily = (FontFamily)Application.Current.FindResource("Body");
        _watch.Tick += (_, _) => { if (_placed && IsVisible) Position(false); };
        IsVisibleChanged += (_, _) => { if (!IsVisible) { _watch.Stop(); _placed = false; } };
        Closed += (_, _) => _watch.Stop();
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            var flags = GetWindowLongW(hwnd, -20);
            // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW. HUD is additionally click-through.
            SetWindowLongW(hwnd, -20, flags | 0x08000080 | (_passClicks ? 0x20 : 0));
        };
    }

    protected bool Place(int corner, double width, double height, bool follow, bool focus = false)
    {
        var foreground = GetForegroundWindow();
        _display = MonitorFromWindow(foreground, 1);
        _corner = corner; _width = width; _height = height; _follow = follow;
        _previous = focus ? foreground : 0;
        if (_previous != 0) GetWindowThreadProcessId(_previous, out _previousProcess);
        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        int flags = GetWindowLongW(hwnd, -20);
        SetWindowLongW(hwnd, -20, focus ? flags & ~0x08000000 : flags | 0x08000000);
        ShowActivated = focus;
        if (!Position(true)) throw new IOException("Could not locate the game display.");
        Show();
        Position(true);
        _placed = true;
        _watch.Start();
        if (!focus) return false;
        Activate();
        return GetForegroundWindow() == hwnd;
    }

    protected void HidePanel(bool restore)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        bool ours = GetForegroundWindow() == hwnd;
        var previous = _previous;
        _previous = 0;
        Hide();
        // Do not take focus back from an app the user switched to themselves.
        if (!restore || !ours || previous == 0 || !IsWindowVisible(previous)) return;
        GetWindowThreadProcessId(previous, out uint process);
        if (process != _previousProcess) return;
        if (IsIconic(previous)) ShowWindowAsync(previous, 9);
        SetForegroundWindow(previous);
    }

    private bool Position(bool force)
    {
        var foreground = GetForegroundWindow();
        var hwnd = new WindowInteropHelper(this).Handle;
        if (_follow && foreground != 0 && foreground != hwnd) _display = MonitorFromWindow(foreground, 1);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfoW(_display, ref info))
        {
            _display = MonitorFromWindow(foreground, 1);
            if (!GetMonitorInfoW(_display, ref info)) return false;
        }
        GetDpiForMonitor(_display, 0, out uint dpi, out _);
        var r = info.Bounds;
        var area = Fit(r.Left, r.Top, r.Right, r.Bottom, dpi, _corner, _width, _height);
        if (force || area != _bounds)
        {
            double magnification = Math.Max(1, dpi / 96.0);
            Width = area.Width / magnification; Height = area.Height / magnification;
            _bounds = area;
            return SetWindowPos(hwnd, -1, area.X, area.Y, area.Width, area.Height, 0x0010);
        }
        // Reassert only when a fullscreen foreground window actually moved above
        // us. Avoid a constant z-order fight with unrelated windows and the HUD.
        if (foreground == 0 || foreground == hwnd || !GetWindowRect(foreground, out var front) ||
            front.Left > r.Left + 2 || front.Top > r.Top + 2 || front.Right < r.Right - 2 || front.Bottom < r.Bottom - 2)
            return true;
        var above = hwnd;
        for (int i = 0; i < 32 && (above = GetWindow(above, 3)) != 0; i++)
            if (above == foreground) return SetWindowPos(hwnd, -1, 0, 0, 0, 0, 0x0013);
        return true;
    }

    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint hwnd, uint command);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out RectI bounds);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint hwnd, int command);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [StructLayout(LayoutKind.Sequential)] private struct RectI { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public RectI Bounds, Work; public uint Flags; }
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint hwnd, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfoW(nint hMonitor, ref MonitorInfo info);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(nint monitor, int kind, out uint x, out uint y);
    [DllImport("user32.dll")] private static extern int GetWindowLongW(nint hwnd, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLongW(nint hwnd, int index, int value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
}

internal sealed class MiniStats : FloatingWindow
{
    private readonly ManagerState _model;
    private readonly TextBlock _label = Text("", 14, High, true);
    public MiniStats(ManagerState model) : base(true)
    {
        _model = model;
        var box = Box(Row(Ui.Icon("pulse", 18, Accent).MarginOf(0, 0, 12), _label), Paint("#E612151E"), 9, 11, Line);
        box.Width = 460; box.Height = 48;
        Content = new Viewbox { Child = box };
        _model.Updated += Update;
    }
    private void Update()
    {
        var s = _model.Current;
        _label.Text = $"CPU  {s.Cpu?.ToString() ?? "–"}%     RAM  {s.Memory?.ToString() ?? "–"}%     " +
            (s.Temp != null ? $"{s.Temp} °C     " : "") +
            (s.Rpm != null ? $"{s.Rpm} RPM     " : "") +
            (s.Battery != null ? $"Battery  {s.Battery}%" : s.OnAc ? "AC power" : DateTime.Now.ToString("HH:mm"));
    }
    public void Toggle()
    {
        if (IsVisible) Hide();
        else { Update(); Place(_model.Settings.HudCorner, 460, 48, _model.Settings.FollowDisplay); _model.Poll(); }
    }
}

internal sealed class QuickPanel : FloatingWindow
{
    private readonly PanelLease _lease = new();
    private readonly ManagerState _model;
    private readonly MiniStats _hud;
    private readonly Action<string> _open;
    private readonly List<(Button Button, TextBlock Value, Action<int> Adjust)> _rows = [];
    private readonly List<ProgressBar> _bars = [];
    private readonly TextBlock _subtitle = Text("", 13, Mid);
    private readonly TextBlock _hint = Text("", 13, Mid, false, true);
    private int _index;
    private long _hintUntil;
    private const int BaseWidth = 372, BaseHeight = 638;

    public QuickPanel(ManagerState model, MiniStats hud, Action<string> open) : base(false)
    {
        _model = model; _hud = hud; _open = open;
        Title = "Deck Manager quick settings";
        PreviewKeyDown += (_, e) =>
        {
            Signal? key = e.Key switch
            {
                Key.Up => Signal.PanelUp, Key.Down => Signal.PanelDown, Key.Left => Signal.PanelLeft,
                Key.Right => Signal.PanelRight, Key.Enter => Signal.PanelAccept, Key.Escape => Signal.PanelBack, _ => null
            };
            if (key.HasValue) { e.Handled = true; if (!e.IsRepeat || e.Key != Key.Enter) Navigate(key.Value); }
        };
        var content = Stack(Sides(Stack(Head("Quick settings", 23), _subtitle.MarginOf(0, 4)),
            Glyph("x", "Close quick settings", DismissPanel)), Divider(15));
        void Add(string icon, string label, Action<int> adjust, bool meter = false)
        {
            int index = _rows.Count;
            var value = Text("—", 14, Accent, true);
            value.MaxWidth = 153;
            var row = Stack(Sides(Text(label, 15, High, true),
                Row(value, Ui.Icon("right", 14, Mid).MarginOf(8)), Ui.Icon(icon, 18, Mid).MarginOf(0, 0, 11)));
            if (meter)
            {
                var bar = new ProgressBar { Height = 5 };
                _bars.Add(bar); row.Children.Add(bar.MarginOf(0, 14, 0, 0));
            }
            var button = Btn(label, () => { Select(index); adjust(0); }, ghost: true);
            button.MinHeight = meter ? 64 : 44;
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Content = row;
            if (meter)
            {
                button.PreviewMouseLeftButtonDown += (_, e) =>
                {
                    var pos = e.GetPosition(button);
                    if (pos.Y < 35) return;
                    Select(index);
                    int pct = (int)Math.Round(Math.Clamp((pos.X - 14) / (button.ActualWidth - 28), 0, 1) * 100);
                    if (index == 0) _model.ChangeVolume(pct, false);
                    else _model.ChangeBrightness(Math.Max(1, pct));
                    e.Handled = true;
                };
            }
            _rows.Add((button, value, adjust));
            content.Children.Add(button.MarginOf(0, 0, 0, 3));
        }
        Add("volume", "Volume", d =>
        {
            if (model.Current.Volume == null) { Hint("Check the Windows audio device."); return; }
            if (d == 0) model.ChangeVolume(null, !model.Current.Muted);
            else model.ChangeVolume(Math.Clamp(model.Current.Volume.Value + d * model.Settings.Step, 0, 100), false);
        }, true);
        Add("light", "Brightness", d =>
        {
            if (model.Current.Brightness == null) { Hint("No adjustable screen detected."); return; }
            model.ChangeBrightness(Math.Clamp(model.Current.Brightness.Value + (d == 0 ? 1 : d) * model.Settings.Step, 1, 100));
        }, true);
        Add("bolt", "Power", d =>
        {
            if (model.Current.Power is not PowerMode mode) { Hint("Windows power modes unavailable."); return; }
            model.ChangePower((PowerMode)(((int)mode + (d < 0 ? 2 : 1)) % 3));
        });
        Add("fan", "Fan mode", d =>
        {
            if (model.Current.Fan is not FanState fan || !model.IsDeck) { OpenPage("fans"); return; }
            var modes = new[] { FanMode.Firmware, FanMode.SteamOS, FanMode.Maximum };
            var next = modes[(Array.IndexOf(modes, fan.Mode) + (d < 0 ? 2 : 1)) % 3];
            if (next != FanMode.Firmware && !FanAcknowledged) { OpenPage("fans"); return; }
            model.ChangeFan(next);
        });
        Add("game", "SDC profile", d =>
        {
            try
            {
                if (model.Profile == null || d == 0) { DismissPanel(); Suite.Request(Signal.OpenProfiles); return; }
                Suite.Request(d < 0 ? Signal.PreviousProfile : Signal.NextProfile);
            }
            catch (Exception ex) { Hint(ex.Message); }
        });
        Add("pulse", "Stats overlay", d =>
        {
            if (d == 0 || _hud.IsVisible != (d > 0)) _hud.Toggle();
            Update();
        });
        Add("vibe", "Haptics", d =>
        {
            try
            {
                if (d == 0 || _model.Haptics == null)
                {
                    DismissPanel();
                    Suite.Request(Signal.OpenHaptics);
                    return;
                }
                if (!Suite.Send(d < 0 ? Signal.HapticsDown : Signal.HapticsUp)) Hint("Open SDC to adjust feedback.");
            }
            catch (Exception ex) { Hint(ex.Message); }
        });
        Add("target", "Input health", d =>
        {
            if (d != 0) return;
            try { DismissPanel(); Suite.Request(Signal.OpenHealth); }
            catch (Exception ex) { Hint(ex.Message); }
        });
        Add("sliders", "Deck Manager", d => { if (d == 0) OpenPage("home"); });
        content.Children.Add(Divider(11));
        content.Children.Add(_hint);
        var card = Box(content, Paint("#11151E"), 17, 21, Paint("#45435E"));
        card.Width = BaseWidth; card.Height = BaseHeight;
        Content = new Viewbox { Child = card };
        _model.Updated += Update;
        Closed += (_, _) => { if (!model.Preview) _lease.Set(false); _lease.Dispose(); };
        Select(0); Update();
    }

    public bool FanAcknowledged { get; set; }
    public void Hint(string text) { _hint.Text = text; _hintUntil = Environment.TickCount64 + 4500; }
    private void OpenPage(string page) { DismissPanel(); _open(page); }

    public void Toggle(bool direct = false)
    {
        if (IsVisible) { DismissPanel(); return; }
        var mode = _model.Settings.OverlayMode;
        if (!direct && mode == OverlayMode.XboxGameBar)
        {
            Suite.Open("ms-gamebar://launch/");
            return;
        }
        Opacity = _model.Settings.Opacity / 100.0;
        Select(0); Update();
        bool focus = !direct && FocusRequired(mode, IsExclusive());
        bool activated = Place(_model.Settings.OnLeft ? 0 : 1, BaseWidth, BaseHeight, _model.Settings.FollowDisplay, focus);
        if (focus) Hint(activated ? "B closes quick settings and returns to the game." :
            "Windows kept the game active. Try borderless mode.");
        _lease.Set(true);
        _model.Poll();
    }

    public void DismissPanel() => DismissPanel(true);

    public void DismissPanel(bool restore)
    {
        if (!_model.Preview) _lease.Set(false);
        if (IsVisible) HidePanel(restore);
    }

    private void Select(int index)
    {
        _index = (index + _rows.Count) % _rows.Count;
        for (int i = 0; i < _rows.Count; i++)
        {
            _rows[i].Button.Background = i == _index ? ColorOf("Tint") : ColorOf("Panel");
            _rows[i].Button.BorderBrush = i == _index ? Accent : Line;
        }
    }

    public void Navigate(Signal command)
    {
        if (!IsVisible) return;
        switch (command)
        {
            case Signal.PanelBack: DismissPanel(); break;
            case Signal.PanelUp: Select(_index - 1); break;
            case Signal.PanelDown: Select(_index + 1); break;
            case Signal.PanelLeft: _rows[_index].Adjust(-1); break;
            case Signal.PanelRight: _rows[_index].Adjust(1); break;
            case Signal.PanelAccept: _rows[_index].Adjust(0); break;
        }
    }

    private void Update()
    {
        var value = _model.Current;
        _subtitle.Text = DateTime.Now.ToString("t") + (value.Battery == null ? "" : "    ·    " + value.Battery + "% battery");
        _rows[0].Value.Text = value.Volume == null ? "Unavailable" : value.Muted ? "Muted" : value.Volume + "%";
        _rows[1].Value.Text = value.Brightness == null ? "Unavailable" : value.Brightness + "%";
        _bars[0].Value = value.Volume ?? 0; _bars[1].Value = value.Brightness ?? 0;
        _rows[2].Value.Text = value.Power?.ToString() ?? "Unavailable";
        _rows[3].Value.Text = _model.FanPending ? "Applying…" : value.Fan == null ? "Set up" : ManagerState.FanName(value.Fan.Value.Mode);
        _rows[4].Value.Text = _model.Profile ?? "Open SDC";
        _rows[5].Value.Text = _hud.IsVisible ? "On" : "Off";
        _rows[6].Value.Text = _model.Haptics is int level ? level == 0 ? "Muted" : level + "%" : "Open SDC";
        _rows[7].Value.Text = "Open";
        _rows[8].Value.Text = "Open";
        if (Environment.TickCount64 > _hintUntil)
            _hint.Text = "↑ ↓  Move      ← →  Adjust      A  Select      B  Close";
    }
}
