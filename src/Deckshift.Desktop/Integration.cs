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
    QuitController, QuitManager, EditOverlay, OpenHaptics, HapticsDown, HapticsUp, OpenHealth, OpenProfiles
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

    public static void Log(string message)
    {
        try
        {
            Directory.CreateDirectory(DataDir);
            var path = Path.Combine(DataDir, AppDomain.CurrentDomain.FriendlyName + ".log");
            if (File.Exists(path) && new FileInfo(path).Length > 384 * 1024) File.Move(path, path + ".old", true);
            File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
        }
        catch (Exception) { /* Logging must never block input cleanup. */ }
    }

    private static uint _cachedId;
    private static string? _cachedName;
    private static bool _cachedLibrary;
    private static long _checkedAt;
    public static string? Foreground(out bool inSteamLibrary)
    {
        inSteamLibrary = false;
        uint id = WindowProcess(GetForegroundWindow());
        if (id == 0) return null;
        long time = Environment.TickCount64;
        if (_cachedId == id && time - _checkedAt < 4000)
        {
            inSteamLibrary = _cachedLibrary;
            return _cachedName;
        }
        try
        {
            using var process = Process.GetProcessById((int)id);
            _cachedName = process.ProcessName + ".exe";
            // Retain only the classification. Never persist image paths or send them in reports.
            using var handle = OpenProcess(0x1000, false, id); // PROCESS_QUERY_LIMITED_INFORMATION
            var path = new char[1024];
            int size = path.Length;
            _cachedLibrary = inSteamLibrary = !handle.IsInvalid && QueryFullProcessImageNameW(handle, 0, path, ref size)
                && InputRouting.SteamLibrary(path.AsSpan(0, size));
            _cachedId = id;
            _checkedAt = time;
            return _cachedName;
        }
        catch (Exception) { return null; }
    }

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
