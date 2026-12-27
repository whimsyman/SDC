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
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private nint _previous, _display;
    private uint _previousProcess;
    // The game lost the keyboard to the panel, and may have minimized.
    protected bool SteppedAside { get; private set; }
    private int _corner;
    private double _width, _height;
    private bool _follow;
    private Bounds _bounds;
    private bool _placed;
    internal readonly record struct Bounds(int X, int Y, int Width, int Height, uint Dpi);

    // The normal size of the desktop on this display. A game which picks a lower resolution gets
    // a panel with fewer pixels, so it takes up the same part of the screen as before.
    internal readonly record struct Desk(int Height, uint Dpi);

    internal static Bounds Fit(int left, int top, int right, int bottom, uint dpi, int corner, double width, double height, Desk desk = default)
    {
        double shrink = desk.Height > 0 ? (double)(bottom - top) / desk.Height : 1;
        double wanted = Math.Max(1, (desk.Height > 0 ? desk.Dpi : dpi) / 96.0) * shrink;
        int gap = Math.Max(4, (int)Math.Round(14 * shrink));
        double scale = Math.Min(wanted, Math.Min((bottom - top - 2 * gap) / height, (right - left - 2 * gap) / width));
        int w = Math.Max(1, (int)Math.Round(width * scale)), h = Math.Max(1, (int)Math.Round(height * scale));
        return new(corner is 0 or 2 ? left + gap : right - w - gap, corner < 2 ? top + gap : bottom - h - gap, w, h, dpi);
    }

    private static readonly Dictionary<string, Desk> Desks = [];
    private static Desk DeskOf(string display, int height, uint dpi)
    {
        var mode = new DisplayMode { Size = (short)Marshal.SizeOf<DisplayMode>() };
        // -2 is the mode saved for the desktop. Games change only the current one.
        if (!EnumDisplaySettingsW(display, -2, ref mode) || mode.Height <= 0) return default;
        if (mode.Height == height) Desks[display] = new(height, dpi);
        return Usual(mode.Height, height, dpi, Desks.GetValueOrDefault(display));
    }

    // While a screen drops out for a moment, Windows can report a small desktop which nobody chose, and
    // the panel would grow. A desktop smaller than the picture counts only if it was really in use.
    internal static Desk Usual(int saved, int height, uint dpi, Desk known) =>
        saved < height && known.Height != saved ? new(height, dpi) : new(saved, known.Dpi > 0 ? known.Dpi : dpi);

    internal static bool IsExclusive() => GameScreen.IsExclusive();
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
        Closed += (_, _) => { _watch.Stop(); _solid?.Dispose(); };
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            var flags = GetWindowLongW(hwnd, -20);
            // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW. HUD is additionally click-through.
            SetWindowLongW(hwnd, -20, flags | 0x08000080 | (_passClicks ? 0x20 : 0));
        };
    }

    protected void Place(int corner, double width, double height, bool follow)
    {
        var foreground = GetForegroundWindow();
        _display = MonitorFromWindow(foreground, 1);
        _corner = corner; _width = width; _height = height; _follow = follow;
        _previous = 0;
        new WindowInteropHelper(this).EnsureHandle();
        if (!Position(true)) throw new IOException("Could not locate the game display.");
        Show();
        Position(true);
        _placed = true;
        _watch.Start();
    }

    // The game keeps the keyboard and stays in front.
    protected async Task<GameScreen.Result> ShareScreen()
    {
        var result = await GameScreen.Share(GetForegroundWindow());
        // The screen can have a new size now.
        if (result == GameScreen.Result.Switched && IsVisible) Position(true);
        return result;
    }

    // The last resort, for a game that ignores Alt + Enter. Windows hides see-through windows, such as
    // this panel, while a game owns the whole screen, but it does make room for an ordinary solid window.
    // The game loses the keyboard and may minimize. It is brought back when the panel closes.
    private HwndSource? _solid;
    protected async Task<bool> AppearOverGame()
    {
        nint game = GetForegroundWindow(), hwnd = new WindowInteropHelper(this).Handle;
        if (game == 0 || game == hwnd) return true;
        _previous = game;
        GetWindowThreadProcessId(game, out _previousProcess);
        _solid ??= new HwndSource(new HwndSourceParameters("Quick settings background")
        {
            // WS_POPUP, then WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST.
            WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = 0x08000088, Width = 1, Height = 1
        });
        _solid.CompositionTarget.BackgroundColor = ((SolidColorBrush)ColorOf("Base")).Color;
        bool shown = false;
        for (int i = 0; i < 30 && IsVisible; i++)
        {
            var area = _bounds;
            int inset = Math.Max(2, area.Width / 20);
            SetWindowPos(_solid.Handle, hwnd, area.X + inset, area.Y + inset, area.Width - 2 * inset, area.Height - 2 * inset, 0x0050);
            await Task.Delay(50);
            if (!(shown = !IsExclusive())) continue;
            await Task.Delay(60);
            break;
        }
        ShowWindowAsync(_solid.Handle, 0);
        if (!IsVisible) return shown;
        // The game let go of the keyboard too, and Windows may have handed it to any other window.
        // Hold it here so typing reaches none of them.
        SteppedAside = shown && GetForegroundWindow() != game;
        if (SteppedAside) GiveFocus(hwnd);
        Position(true);
        return shown;
    }

    protected void HidePanel(bool restore)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        nint front = GetForegroundWindow();
        var previous = _previous;
        _previous = 0;
        // Do not take focus back from an app the user switched to themselves. Ask before hiding,
        // because Windows only lets the program in front hand the focus on.
        bool aside = SteppedAside && IsIconic(previous);
        SteppedAside = false;
        if (restore && previous != 0 && (front == hwnd || front == 0 || aside) && IsWindowVisible(previous))
        {
            GetWindowThreadProcessId(previous, out uint process);
            if (process == _previousProcess)
            {
                if (IsIconic(previous)) ShowWindowAsync(previous, 9);
                GiveFocus(previous);
            }
        }
        Hide();
    }

    // Windows often refuses this to a program that has been running in the background, even while
    // no window has the keyboard. An empty mouse event, which does nothing, makes it allowed.
    private static void GiveFocus(nint window)
    {
        SetForegroundWindow(window);
        if (GetForegroundWindow() == window) return;
        var nothing = default(MouseEvent);
        SendInput(1, ref nothing, Marshal.SizeOf<MouseEvent>());
        SetForegroundWindow(window);
    }

    private bool Position(bool force)
    {
        var foreground = GetForegroundWindow();
        var hwnd = new WindowInteropHelper(this).Handle;
        if (_follow && foreground != 0 && foreground != hwnd) _display = MonitorFromWindow(foreground, 1);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>(), Device = "" };
        if (!GetMonitorInfoW(_display, ref info))
        {
            _display = MonitorFromWindow(foreground, 1);
            if (!GetMonitorInfoW(_display, ref info)) return false;
        }
        GetDpiForMonitor(_display, 0, out uint dpi, out _);
        var r = info.Bounds;
        var area = Fit(r.Left, r.Top, r.Right, r.Bottom, dpi, _corner, _width, _height, DeskOf(info.Device, r.Bottom - r.Top, dpi));
        // Windows can also resize the panel by itself when a screen comes back.
        bool resized = GetWindowRect(hwnd, out var real) &&
            (Math.Abs(real.Right - real.Left - area.Width) > 3 || Math.Abs(real.Bottom - real.Top - area.Height) > 3);
        if (force || resized || area != _bounds)
        {
            double magnification = dpi / 96.0;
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

    [DllImport("user32.dll")] private static extern nint GetWindow(nint hwnd, uint command);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out RectI bounds);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hwnd);
    // INPUT with type 0, a mouse event.
    [StructLayout(LayoutKind.Explicit, Size = 40)] private struct MouseEvent { [FieldOffset(0)] public uint Type; }
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, ref MouseEvent input, int size);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint hwnd, int command);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [StructLayout(LayoutKind.Sequential)] private struct RectI { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct MonitorInfo
    { public int Size; public RectI Bounds, Work; public uint Flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device; }
    // DEVMODEW. Only the size of the picture is read.
    [StructLayout(LayoutKind.Explicit, Size = 220)] private struct DisplayMode
    { [FieldOffset(68)] public short Size; [FieldOffset(172)] public int Width; [FieldOffset(176)] public int Height; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool EnumDisplaySettingsW(string display, int mode, ref DisplayMode settings);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint hwnd, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern bool GetMonitorInfoW(nint hMonitor, ref MonitorInfo info);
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
        var box = Box(_label, Faded("Base", .92), Corner, 0, ColorOf("Track"));
        _label.HorizontalAlignment = HorizontalAlignment.Center;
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
