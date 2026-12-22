using System.Runtime.InteropServices;

namespace DeckManager;

/// <summary>
/// Makes room for the menu over a game that keeps the whole screen to itself. Windows shows no other
/// window there: anything solid on top takes the keyboard from the game, and most games then minimize.
/// So the game is asked to leave that mode with Alt + Enter, the usual key for it, and its window is
/// stretched over the screen. It stays in front the whole time and looks the same. Nothing is loaded into it.
/// </summary>
internal static class GameScreen
{
    internal enum Result { AlreadyShared, Switched, Refused }

    // Windows reports this while a Direct3D game owns the whole screen.
    public static bool IsExclusive() => SHQueryUserNotificationState(out int state) >= 0 && state == 3;

    public static async Task<Result> Share(nint game)
    {
        if (game == 0 || HasProxy(game)) return Result.AlreadyShared;
        if (GetForegroundWindow() != game || !await PressAltEnter()) return Result.Refused;
        // The screen can go dark for a moment here when the game used its own resolution.
        int calm = 0;
        for (int i = 0; i < 50 && calm < 3; i++)
        {
            await Task.Delay(40);
            calm = !IsExclusive() && GetForegroundWindow() == game && !IsIconic(game) ? calm + 1 : 0;
        }
        if (calm < 3) return Result.Refused;
        // Games often go back to a small window with a title bar, and some move it once more afterwards.
        for (int i = 0; i < 4; i++)
        {
            Cover(game);
            await Task.Delay(60);
        }
        return Result.Switched;
    }

    // Windows runs some games, mostly older ones, in a full size window of its own on top of the game's
    // while they believe they own the screen. The menu shows over those by itself. Newer games can have
    // the same kind of window below them. That one is not in use.
    private static bool HasProxy(nint game)
    {
        GetWindowThreadProcessId(game, out uint process);
        var name = new char[32];
        nint window = game;
        for (int i = 0; i < 500 && (window = GetWindow(window, 3)) != 0; i++)
        {
            if (!IsWindowVisible(window)) continue;
            GetWindowThreadProcessId(window, out uint owner);
            if (owner == process && new string(name, 0, GetClassNameW(window, name, name.Length)) == "D3DProxyWindow") return true;
        }
        return false;
    }

    private static void Cover(nint game)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfoW(MonitorFromWindow(game, 2), ref info) || !GetWindowRect(game, out var now)) return;
        const int Frame = 0x00CF0000; // Title bar, border, menu and its buttons.
        int style = GetWindowLongW(game, -16);
        var screen = info.Bounds;
        if ((style & Frame) == 0 && now.Equals(screen)) return;
        if ((style & Frame) != 0) SetWindowLongW(game, -16, style & ~Frame);
        // Keep the order and focus, apply the new frame, and never wait for the game.
        SetWindowPos(game, 0, screen.Left, screen.Top, screen.Right - screen.Left, screen.Bottom - screen.Top, 0x4234);
    }

    private static async Task<bool> PressAltEnter()
    {
        bool sent = Key(0x12, 0x38, false) && Key(0x0D, 0x1C, false);
        // Long enough for games that look at the keyboard once per frame.
        await Task.Delay(50);
        Key(0x0D, 0x1C, true);
        Key(0x12, 0x38, true);
        return sent;
    }

    private static bool Key(ushort key, ushort scan, bool up)
    {
        var input = new KeyInput { Type = 1, Key = key, Scan = scan, Flags = up ? 2u : 0 };
        return SendInput(1, ref input, Marshal.SizeOf<KeyInput>()) == 1;
    }

    [StructLayout(LayoutKind.Sequential)] private record struct Area(int Left, int Top, int Right, int Bottom);
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public Area Bounds, Work; public uint Flags; }
    // INPUT with a KEYBDINPUT inside.
    [StructLayout(LayoutKind.Explicit, Size = 40)] private struct KeyInput
    { [FieldOffset(0)] public uint Type; [FieldOffset(8)] public ushort Key; [FieldOffset(10)] public ushort Scan; [FieldOffset(12)] public uint Flags; }
    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint process);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint hwnd, uint which);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern int GetClassNameW(nint hwnd, [Out] char[] name, int size);
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint hwnd, uint flags);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out Area area);
    [DllImport("user32.dll")] private static extern int GetWindowLongW(nint hwnd, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLongW(nint hwnd, int index, int value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, ref KeyInput input, int size);
}
