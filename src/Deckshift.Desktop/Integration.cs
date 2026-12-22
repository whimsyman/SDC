using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Deckshift.Desktop;

public enum Signal
{
    ShowController, ShowManager, TogglePanel, OpenDrivers, NextProfile, TogglePause,
    PanelUp, PanelDown, PanelLeft, PanelRight, PanelAccept, PanelBack, ControllerSetup, PreviousProfile,
    QuitController, QuitManager, EditOverlay, OpenHaptics, HapticsDown, HapticsUp, OpenHealth, OpenProfiles,
    PanelNextTab, PanelPreviousTab, NextController, PreviousController, ToggleAutomatic, ToggleMouse, ReconnectController, ReportProblem, Screenshot
}

public static class Suite
{
    public const string Controller = "SDC", Manager = "DeckManager";
    public static string DataDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Deckshift");
    private static readonly string Prefix = @"Local\Deckshift." + WindowsIdentity.GetCurrent().User?.Value + ".";
    internal static string EventName(object name) => Prefix + name;
    public static string Executable(string name) => Path.Combine(AppContext.BaseDirectory, name + ".exe");
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private static string RunValue(string app) => $"\"{Executable(app)}\" --tray";

    public static bool StartsAtLogin(string app)
    {
        using var key = Registry.CurrentUser.OpenSubKey(Run);
        return string.Equals(key?.GetValue(app) as string, RunValue(app), StringComparison.OrdinalIgnoreCase);
    }

    public static void StartAtLogin(string app, bool enabled)
    {
        if (enabled && !File.Exists(Executable(app))) throw new FileNotFoundException($"Couldn’t find {app}.exe.");
        using var key = Registry.CurrentUser.CreateSubKey(Run);
        if (enabled) key.SetValue(app, RunValue(app));
        else key.DeleteValue(app, false);
    }

    public static void Open(string file, params string[] args)
    {
        var start = new ProcessStartInfo(file) { UseShellExecute = true };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        Process.Start(start)?.Dispose();
    }

    public static bool Send(Signal signal)
    {
        if (!EventWaitHandle.TryOpenExisting(EventName(signal), out var handle)) return false;
        using (handle) return handle.Set();
    }

    public static void Request(Signal signal)
    {
        if (Send(signal)) return;
        if (signal is Signal.QuitController or Signal.QuitManager) return;
        var app = signal is Signal.ShowController or Signal.ControllerSetup or Signal.NextProfile or Signal.PreviousProfile or Signal.TogglePause or Signal.EditOverlay
            or Signal.OpenHaptics or Signal.HapticsDown or Signal.HapticsUp or Signal.OpenHealth or Signal.OpenProfiles
            or >= Signal.NextController
            ? Controller : Manager;
        if (!File.Exists(Executable(app)))
            throw new FileNotFoundException($"Keep both apps together. {app}.exe is missing.");
        Open(Executable(app), "--" + signal);
    }

    public static Signal Requested(string[] args, Signal fallback)
    {
        foreach (string arg in args)
            if (arg.StartsWith("--") && Enum.TryParse<Signal>(arg[2..], true, out var signal) && Enum.IsDefined(signal))
                return signal;
        return fallback;
    }

    public static event Action<string>? Logged;
    public static void Log(string message)
    {
        Logged?.Invoke(message);
        try
        {
            Directory.CreateDirectory(DataDir);
            var path = Path.Combine(DataDir, AppDomain.CurrentDomain.FriendlyName + ".log");
            if (File.Exists(path) && new FileInfo(path).Length > 384 * 1024) File.Move(path, path + ".old", true);
            File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
        }
        catch (Exception) { /* Logging must never block input cleanup. */ }
    }

    private static ForegroundApp _app;
    private static long _checkedAt;
    public static ForegroundApp? Foreground()
    {
        nint window = GetForegroundWindow();
        uint id = WindowProcess(window);
        if (id == 0) return null;
        long time = Environment.TickCount64;
        if (_app.Id != id || time - _checkedAt >= 4000)
        {
            try { _app = Describe(id); }
            catch (Exception) { return null; }
            _checkedAt = time;
        }
        return _app with { Fullscreen = Fullscreen(window) };
    }

    // Retain only the classification. Never persist image paths or send them in reports.
    internal static ForegroundApp Describe(uint id)
    {
        using var process = Process.GetProcessById((int)id);
        string name = process.ProcessName + ".exe";
        using var handle = OpenProcess(0x1000, false, id); // PROCESS_QUERY_LIMITED_INFORMATION
        var buffer = new char[1024];
        int size = buffer.Length;
        var path = !handle.IsInvalid && QueryFullProcessImageNameW(handle, 0, buffer, ref size) ? buffer.AsSpan(0, size) : default;
        bool same = _app.Id == id && _app.Name == name;
        return new(name, id, InputRouting.SteamLibrary(path), InputRouting.GameLibrary(path),
            same ? _app.KnownGame : WindowsKnowsGame(path, name),
            Elevated: !Environment.IsPrivilegedProcess && Elevated(handle),
            SteamFolder: InputRouting.SteamFolder(path),
            PlayStationFiles: same ? _app.PlayStationFiles : ReadsPlayStationPads(Path.GetDirectoryName(path).ToString()));
    }

    // Sony's controller library, or SDL, sits next to games which read PlayStation controllers themselves.
    internal static bool ReadsPlayStationPads(string folder)
    {
        if (folder.Length == 0) return false;
        try
        {
            return File.Exists(Path.Combine(folder, "SDL3.dll")) || File.Exists(Path.Combine(folder, "SDL2.dll")) ||
                Directory.EnumerateFiles(folder, "libScePad*.dll").Any();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    // Windows keeps a list of programs it treats as games. Game Bar adds to it.
    private static bool WindowsKnowsGame(ReadOnlySpan<char> path, string name)
    {
        using var games = Registry.CurrentUser.OpenSubKey(@"System\GameConfigStore\Children");
        if (games == null) return false;
        foreach (string id in games.GetSubKeyNames())
        {
            using var game = games.OpenSubKey(id);
            if (game?.GetValue("MatchedExeFullPath") is not string known) continue;
            if (path.IsEmpty ? Path.GetFileName(known.AsSpan()).Equals(name, StringComparison.OrdinalIgnoreCase)
                : path.Equals(known, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    // Windows discards simulated mouse and keyboard input aimed at a program running as
    // administrator, without reporting an error. A program which refuses the question is one of those.
    private static bool Elevated(Microsoft.Win32.SafeHandles.SafeProcessHandle process)
    {
        if (process.IsInvalid || !OpenProcessToken(process, 8, out var token)) return true;
        using (token) return !GetTokenInformation(token, 20, out int elevated, 4, out _) || elevated != 0;
    }

    // Permission prompts and the sign-in screen run on a separate desktop which apps cannot reach.
    public static bool SecureDesktop()
    {
        nint desktop = OpenInputDesktop(0, false, 1);
        if (desktop == 0) return Marshal.GetLastPInvokeError() == 5;
        CloseDesktop(desktop);
        return false;
    }

    internal static bool Fullscreen(nint window)
    {
        var screen = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetClientRect(window, out var area) || !GetMonitorInfoW(MonitorFromWindow(window, 2), ref screen)) return false;
        var corner = new Corner();
        ClientToScreen(window, ref corner);
        // A maximized window with a title bar can cover the screen when the taskbar hides itself.
        bool maximized = IsZoomed(window) && (GetWindowLongW(window, -16) & 0xC00000) == 0xC00000;
        return !maximized && Covers(new(corner.X, corner.Y, corner.X + area.Right, corner.Y + area.Bottom), screen.Monitor);
    }

    // Games which ignore display scaling can round to a pixel or two short of the edge.
    internal static bool Covers(in Edges window, in Edges screen) => window.Left <= screen.Left + 2 && window.Top <= screen.Top + 2 &&
        window.Right >= screen.Right - 2 && window.Bottom >= screen.Bottom - 2;

    internal readonly record struct Edges(int Left, int Top, int Right, int Bottom);
    [StructLayout(LayoutKind.Sequential)] private struct Corner { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public Edges Monitor, Work; public int Flags; }

    // Windows Settings, Store apps and Store games sit inside a frame which belongs to
    // ApplicationFrameHost. The window inside the frame belongs to the actual app.
    internal static uint WindowProcess(nint window)
    {
        if (window == 0 || GetWindowThreadProcessId(window, out uint id) == 0) return 0;
        nint content = FindWindowExW(window, 0, "Windows.UI.Core.CoreWindow", null);
        return content != 0 && GetWindowThreadProcessId(content, out uint app) != 0 && app != 0 ? app : id;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint FindWindowExW(nint parent, nint after, string? type, string? title);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint h, out uint processId);
    [DllImport("kernel32.dll")] private static extern Microsoft.Win32.SafeHandles.SafeProcessHandle OpenProcess(
        uint access, bool inheritHandle, uint id);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool QueryFullProcessImageNameW(Microsoft.Win32.SafeHandles.SafeProcessHandle handle,
        int flags, [Out] char[] buffer, ref int size);
    [DllImport("advapi32.dll")] private static extern bool OpenProcessToken(
        Microsoft.Win32.SafeHandles.SafeProcessHandle process, uint access, out Microsoft.Win32.SafeHandles.SafeAccessTokenHandle token);
    [DllImport("advapi32.dll")] private static extern bool GetTokenInformation(
        Microsoft.Win32.SafeHandles.SafeAccessTokenHandle token, int kind, out int value, int size, out int needed);
    [DllImport("user32.dll", SetLastError = true)] private static extern nint OpenInputDesktop(uint flags, bool inherit, uint access);
    [DllImport("user32.dll")] private static extern bool CloseDesktop(nint desktop);
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint window, uint fallback);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint window, out Edges area);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(nint window, ref Corner point);
    [DllImport("user32.dll")] private static extern bool IsZoomed(nint window);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern int GetWindowLongW(nint window, int index);
}

// Signals are scoped to the current Windows user and login session. There is no arbitrary command channel.
public sealed class InstanceHub : IDisposable
{
    private readonly Mutex _mutex;
    private readonly Mutex? _setupGuard;
    private readonly List<(EventWaitHandle Handle, RegisteredWaitHandle Wait)> _events = [];
    public bool Owner { get; }
    public InstanceHub(string app)
    {
        _mutex = new Mutex(false, Suite.EventName("Instance." + app));
        try { Owner = _mutex.WaitOne(0); }
        catch (AbandonedMutexException) { Owner = true; }
        if (Owner) _setupGuard = new Mutex(false, @"Local\Deckshift.Running." + app);
    }

    public void Listen(IEnumerable<Signal> signals, Action<Signal> action)
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        foreach (var signal in signals)
        {
            var handle = new EventWaitHandle(false, EventResetMode.AutoReset, Suite.EventName(signal));
            var wait = ThreadPool.RegisterWaitForSingleObject(handle,
                (_, _) => dispatcher.InvokeAsync(() => action(signal)), null, Timeout.Infinite, false);
            _events.Add((handle, wait));
        }
    }

    public void Dispose()
    {
        foreach (var item in _events) { item.Wait.Unregister(null); item.Handle.Dispose(); }
        if (Owner) _mutex.ReleaseMutex();
        _mutex.Dispose();
        _setupGuard?.Dispose();
    }
}

// A short lease prevents a crashed manager from leaving game input suppressed.
public sealed class PanelLease : IDisposable
{
    private readonly EventWaitHandle _visible = new(false, EventResetMode.ManualReset, Suite.EventName("PanelOpen"));
    private long _lastCheck;
    private bool _open;

    public void Set(bool visible)
    {
        if (visible) _visible.Set();
        else _visible.Reset();
    }

    public bool IsOpen(long now)
    {
        if (!_visible.WaitOne(0)) return _open = false;
        if (!_open || now - _lastCheck > 400)
        {
            _lastCheck = now;
            if (!EventWaitHandle.TryOpenExisting(Suite.EventName(Signal.TogglePanel), out var handle))
            {
                _visible.Reset();
                return _open = false;
            }
            handle.Dispose();
            _open = true;
        }
        return _open;
    }

    public void Dispose() => _visible.Dispose();
}
