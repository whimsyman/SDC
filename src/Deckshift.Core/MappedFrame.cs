using System.Numerics;

namespace Deckshift.Core;

[Flags]
public enum PadButtons : ushort
{
    None = 0, Up = 1, Down = 2, Left = 4, Right = 8, Menu = 16, View = 32, L3 = 64, R3 = 128,
    L1 = 256, R1 = 512, Guide = 1024, A = 4096, B = 8192, X = 16384, Y = 32768
}

[Flags]
public enum Command
{
    None = 0, Overlay = 1, Keyboard = 2, NextProfile = 4, GameBar = 8, ShowController = 16, Screenshot = 32
}

// One bit per Windows virtual key. Multiple bindings to a key must release as a group.
public record struct HeldKeys
{
    private ulong _low, _mid, _high;
    public void Remove(int vk)
    {
        var mask = ~(1UL << (vk & 63));
        switch (vk >> 6)
        {
            case 0: _low &= mask; break;
            case 1: _mid &= mask; break;
            case 2: _high &= mask; break;
        }
    }
    public void Add(int vk)
    {
        var mask = 1UL << (vk & 63);
        switch (vk >> 6)
        {
            case 0: _low |= mask; break;
            case 1: _mid |= mask; break;
            case 2: _high |= mask; break;
        }
    }
    public readonly bool Has(int vk) =>
        (((vk >> 6) switch { 0 => _low, 1 => _mid, 2 => _high, _ => 0UL }) & (1UL << (vk & 63))) != 0;
}

public struct MappedFrame
{
    public PadButtons Buttons;
    public Vector2 LeftStick, RightStick;
    public float LeftTrigger, RightTrigger;
    public bool? LeftTriggerPressed, RightTriggerPressed;
    public Vector2? LeftTouch, RightTouch;
    public bool TouchClick, Mic, Driving;
    public Vector3 Gyro, Accel;
    public HeldKeys Keys;
    public int MouseX, MouseY, Wheel;
    public PointerSource Pointer;
    public DeckButton Tap;
    public bool Precision;
    public bool PixelPointer;
    public bool RepeatKeys; // Desktop layout: held keys repeat like a real keyboard
    public bool RejectedJump;
    public Command Commands;
    public readonly bool Has(PadButtons mask) => (Buttons & mask) == mask;
}

public static class Tuning
{
    public static float Trigger(float position, TriggerSettings settings)
    {
        float linear = Math.Clamp((position * 100 - settings.Start) / (settings.End - settings.Start), 0f, 1f);
        return settings.HairTrigger && linear > 0 ? 1 : linear;
    }

    public static Vector2 Stick(Vector2 raw, StickSettings settings, int minimumDeadzone = 0)
    {
        var length = raw.Length();
        int deadzone = Math.Max(settings.Deadzone, minimumDeadzone);
        if (length * 100 <= deadzone) return Vector2.Zero;
        float unit = Math.Clamp((length * 100 - deadzone) / (settings.Outer - deadzone), 0, 1);
        unit = settings.Curve switch
        {
            Curve.Precise => unit * unit,
            Curve.Gentle => unit * (.65f + .35f * unit),
            Curve.Cubic => unit * unit * unit,
            Curve.Quick => MathF.Sqrt(unit),
            _ => unit
        };
        unit = settings.AntiDeadzone / 100f + (1 - settings.AntiDeadzone / 100f) * unit;
        unit = Math.Min(1, unit * settings.Sensitivity / 100f);
        if (settings.InvertX) raw.X = -raw.X;
        if (settings.InvertY) raw.Y = -raw.Y;
        return raw * (unit / length);
    }

    public static Vector2 Constrain(Vector2 value) => value.LengthSquared() > 1 ? Vector2.Normalize(value) : value;
    public static short Axis(float value) => (short)Math.Clamp(MathF.Round(value * (value < 0 ? 32768 : 32767)), -32768, 32767);
    public static sbyte PsAxis(float value) => (sbyte)Math.Clamp(MathF.Round(value * (value < 0 ? 128 : 127)), -128, 127);
    public static byte Byte(float value) => (byte)Math.Clamp(MathF.Round(value * 255), 0, 255);

    public static DeckButton WithThresholds(in DeckState state, Profile p, DeckButton previous = DeckButton.None)
    {
        // Separate press and release thresholds keep a held trigger from double-clicking.
        float At(DeckButton button, int percent, int margin) =>
            (previous & button) == 0 ? percent : Math.Max(percent / 2f, percent - margin);
        DeckButton active = state.Buttons;
        active = Set(active, DeckButton.L2, Trigger(state.LeftTrigger, p.LeftTrigger) * 100 >= At(DeckButton.L2, p.LeftTrigger.Press, 4));
        active = Set(active, DeckButton.R2, Trigger(state.RightTrigger, p.RightTrigger) * 100 >= At(DeckButton.R2, p.RightTrigger.Press, 4));
        if (p.LeftPad.ClickPressure != 0)
            active = Set(active, DeckButton.LeftPadClick, state.Has(DeckButton.LeftPadTouch) &&
                state.LeftPressure * 100 >= At(DeckButton.LeftPadClick, p.LeftPad.ClickPressure, 3));
        if (p.RightPad.ClickPressure != 0)
            active = Set(active, DeckButton.RightPadClick, state.Has(DeckButton.RightPadTouch) &&
                state.RightPressure * 100 >= At(DeckButton.RightPadClick, p.RightPad.ClickPressure, 3));
        return active;
    }

    private static DeckButton Set(DeckButton mask, DeckButton flag, bool on) => on ? mask | flag : mask & ~flag;

    public static bool GyroOn(GyroGate gate, DeckButton buttons) => gate switch
    {
        GyroGate.Always => true,
        GyroGate.LeftTrigger => (buttons & DeckButton.L2) != 0,
        GyroGate.RightTrigger => (buttons & DeckButton.R2) != 0,
        GyroGate.RightTouch => (buttons & (DeckButton.RightStickTouch | DeckButton.RightPadTouch)) != 0,
        GyroGate.LeftBumper => (buttons & DeckButton.L1) != 0,
        GyroGate.L4 => (buttons & DeckButton.L4) != 0,
        GyroGate.R4 => (buttons & DeckButton.R4) != 0,
        _ => false
    };
}
