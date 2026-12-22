using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Deckshift.Windows;

internal sealed class DesktopOutput
{
    internal delegate uint Dispatch(uint total, Input[] events, int size);
    private readonly Dispatch _dispatch;
    private readonly Func<long> _clock;
    private readonly Func<(int Delay, int Interval)> _typing;
    public DesktopOutput(Dispatch? send = null, Func<long>? clock = null, Func<(int Delay, int Interval)>? typing = null)
    {
        _dispatch = send ?? SendInput;
        _clock = clock ?? (() => (long)Stopwatch.GetElapsedTime(0).TotalMilliseconds);
        _typing = typing ?? KeyboardTiming;
    }
    private HeldKeys _sent;
    private int _repeatKey, _repeatEvery;
    private long _repeatAt;
    private readonly Input[] _inputs = new Input[208];
    private int _count;

    [StructLayout(LayoutKind.Sequential)]
    internal struct Input { public uint Type; public Payload Payload; }
    [StructLayout(LayoutKind.Explicit)]
    internal struct Payload
    {
        [FieldOffset(0)] public MouseInput Mouse;
        [FieldOffset(0)] public KeyboardInput Keyboard;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct MouseInput { public int X, Y, Data; public uint Flags, Time; public nuint Extra; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct KeyboardInput { public ushort Key, Scan; public uint Flags, Time; public nuint Extra; }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint total, Input[] events, int size);
    [DllImport("user32.dll")] private static extern uint MapVirtualKeyW(uint code, uint mapType);
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);

    // Move to pixel centers on the full virtual desktop, including monitors
    // left of the primary. Windows mouse acceleration affects relative moves.
    internal static int Pixel(int current, int delta, int origin, int extent) =>
        (int)(((Math.Clamp((long)current + delta - origin, 0, extent - 1) * 2 + 1) * 32768) / extent);

    private void Move(int dx, int dy, bool pixels)
    {
        if (pixels && GetCursorPos(out var point))
        {
            int width = GetSystemMetrics(78), height = GetSystemMetrics(79);
            if (width > 0 && height > 0)
            {
                Mouse(0xC001, Pixel(point.X, dx, GetSystemMetrics(76), width),
                    Pixel(point.Y, dy, GetSystemMetrics(77), height));
                return;
            }
        }
        Mouse(1, dx, dy);
    }

    private void Mouse(uint flags, int x = 0, int y = 0, int data = 0)
    {
        _inputs[_count++] = new Input { Payload = new Payload
        { Mouse = new MouseInput { Flags = flags, X = x, Y = y, Data = data } } };
    }

    private void Key(int code, bool pressed)
    {
        if (code is 1 or 2 or 4 or 5 or 6)
        {
            uint flag = code switch { 1 => 2, 2 => 8, 4 => 32, _ => 128 };
            Mouse(pressed ? flag : flag * 2, data: code >= 5 ? code - 4 : 0);
            return;
        }
        uint flags = pressed ? 0u : 2u;
        if (code is >= 0x21 and <= 0x2E or 0x5B or >= 0xAD and <= 0xB3) flags |= 1;
        _inputs[_count++] = new Input { Type = 1, Payload = new Payload
        { Keyboard = new KeyboardInput { Key = (ushort)code, Scan = (ushort)MapVirtualKeyW((uint)code, 0), Flags = flags } } };
    }

    [DllImport("user32.dll")] private static extern bool SystemParametersInfoW(uint action, uint size, out int value, uint update);

    // The repeat delay and rate chosen in Windows keyboard settings.
    internal static (int Delay, int Interval) KeyboardTiming()
    {
        if (!SystemParametersInfoW(0x16, 0, out int delay, 0)) delay = 1;
        if (!SystemParametersInfoW(0x0A, 0, out int speed, 0)) speed = 31;
        return (250 * (Math.Clamp(delay, 0, 3) + 1), (int)(1000 / (2.5 + Math.Clamp(speed, 0, 31) * 27.5 / 31)));
    }

    // Backspace, Page Up and Down, Home, End, arrows, Delete and volume. Repeating Enter,
    // Space, media or shortcut keys from a held button would trigger actions many times.
    internal static bool Repeats(int code) => code is 0x08 or >= 0x21 and <= 0x28 or 0x2E or 0xAE or 0xAF;

    // Windows repeats a key held on a real keyboard, but not one held through SendInput.
    private void Repeat(in MappedFrame frame)
    {
        int pressed = 0;
        for (int i = 7; i < 192; i++) if (frame.Keys.Has(i) && !_sent.Has(i) && Repeats(i)) pressed = i;
        if (!frame.RepeatKeys || pressed == 0 && !frame.Keys.Has(_repeatKey)) { _repeatKey = 0; return; }
        if (pressed != 0)
        {
            var (delay, interval) = _typing();
            _repeatKey = pressed;
            _repeatEvery = interval;
            _repeatAt = _clock() + delay;
        }
        else if (_repeatKey != 0 && _clock() is var now && now >= _repeatAt)
        {
            Key(_repeatKey, true);
            _repeatAt = now + _repeatEvery;
        }
    }

    public bool Send(in MappedFrame frame)
    {
        _count = 0;
        Repeat(frame);
        if (_sent != frame.Keys)
        {
            // Lift old keys before pressing replacements. Put modifiers down first.
            for (int i = 191; i > 0; i--)
                if (_sent.Has(i) && !frame.Keys.Has(i)) Key(i, false);
            for (int i = 0x10; i <= 0x12; i++)
                if (!_sent.Has(i) && frame.Keys.Has(i)) Key(i, true);
            for (int i = 1; i < 192; i++)
                if (i is < 0x10 or > 0x12 && !_sent.Has(i) && frame.Keys.Has(i)) Key(i, true);
        }
        if (frame.MouseX != 0 || frame.MouseY != 0) Move(frame.MouseX, frame.MouseY, frame.PixelPointer);
        if (frame.Wheel != 0) Mouse(0x800, data: frame.Wheel * 120);
        if ((frame.Commands & Command.GameBar) != 0) Shortcut(0x5B, 0x47, frame.Keys);
        if ((frame.Commands & Command.Screenshot) != 0) Shortcut(0x5B, 0x2C, frame.Keys);
        if (_count == 0) return true;
        uint sent = _dispatch((uint)_count, _inputs, Marshal.SizeOf<Input>());
        if (sent == _count) { _sent = frame.Keys; return true; }
        // Keep track of any keys Windows might have accepted so the next release can lift them.
        if (sent > 0)
            for (int i = 1; i < 192; i++) if (frame.Keys.Has(i)) _sent.Add(i);
        return false;
    }

    private void Shortcut(int modifier, int key, HeldKeys held)
    {
        if (!held.Has(modifier)) Key(modifier, true);
        Key(key, true);
        if (!held.Has(key)) Key(key, false);
        if (!held.Has(modifier)) Key(modifier, false);
    }
}
