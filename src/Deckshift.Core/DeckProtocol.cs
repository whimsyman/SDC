using System.Buffers.Binary;
using System.Numerics;

namespace Deckshift.Core;

// Bit positions in the little-endian button field at byte 8 of a Neptune report.
[Flags]
public enum DeckButton : ulong
{
    None = 0, R2 = 1UL << 0, L2 = 1UL << 1, R1 = 1UL << 2, L1 = 1UL << 3,
    Y = 1UL << 4, B = 1UL << 5, X = 1UL << 6, A = 1UL << 7,
    Up = 1UL << 8, Right = 1UL << 9, Left = 1UL << 10, Down = 1UL << 11,
    View = 1UL << 12, Steam = 1UL << 13, Menu = 1UL << 14,
    L5 = 1UL << 15, R5 = 1UL << 16,
    LeftPadClick = 1UL << 17, RightPadClick = 1UL << 18,
    LeftPadTouch = 1UL << 19, RightPadTouch = 1UL << 20,
    L3 = 1UL << 22, R3 = 1UL << 26, L4 = 1UL << 41, R4 = 1UL << 42,
    LeftStickTouch = 1UL << 46, RightStickTouch = 1UL << 47, QuickAccess = 1UL << 50
}

public readonly record struct DeckState
{
    public uint Sequence { get; init; }
    public DeckButton Buttons { get; init; }
    public Vector2 LeftStick { get; init; }
    public Vector2 RightStick { get; init; }
    public Vector2 LeftPad { get; init; }
    public Vector2 RightPad { get; init; }
    public float LeftPressure { get; init; }
    public float RightPressure { get; init; }
    public float LeftTrigger { get; init; }
    public float RightTrigger { get; init; }
    // Device axes converted to SDL coordinates. Units are degrees/second and g.
    public Vector3 Gyro { get; init; }
    public Vector3 Accel { get; init; }
    public bool Has(DeckButton flag) => (Buttons & flag) == flag;
}

public static class DeckProtocol
{
    public const int ValveId = 0x28DE;
    public const int DeckId = 0x1205;
    public const int ReportSize = 64;
    public const int FeatureSize = 65;

    public static bool TryRead(ReadOnlySpan<byte> report, out DeckState state)
    {
        state = default;
        // Windows adds a zero report ID for a device without numbered reports.
        if (report.Length == ReportSize + 1 && report[0] == 0) report = report[1..];
        if (report.Length != ReportSize || report[0] != 1 || report[1] != 0 ||
            report[2] != 9 || report[3] != ReportSize) return false;

        state = new DeckState
        {
            Sequence = BinaryPrimitives.ReadUInt32LittleEndian(report[4..]),
            Buttons = (DeckButton)BinaryPrimitives.ReadUInt64LittleEndian(report[8..]),
            LeftPad = Pair(report[16..]),
            RightPad = Pair(report[20..]),
            Accel = Axes(report[24..]) * (2f / 32768),
            Gyro = Axes(report[30..]) * (2000f / 32768),
            LeftTrigger = Level(report[44..]),
            RightTrigger = Level(report[46..]),
            LeftStick = Pair(report[48..]),
            RightStick = Pair(report[52..]),
            LeftPressure = Level(report[56..]),
            RightPressure = Level(report[58..])
        };
        return true;
    }

    private static float Level(ReadOnlySpan<byte> bytes) =>
        Math.Min(1, BinaryPrimitives.ReadUInt16LittleEndian(bytes) / 32767f);
    private static float Signed(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadInt16LittleEndian(bytes);
    private static Vector2 Pair(ReadOnlySpan<byte> bytes) =>
        new(Math.Max(-1, Signed(bytes) / 32767f), Math.Max(-1, Signed(bytes[2..]) / 32767f));
    private static Vector3 Axes(ReadOnlySpan<byte> bytes) =>
        new(Signed(bytes), Signed(bytes[4..]), -Signed(bytes[2..]));

    // Keep the firmware watchdog enabled. If our process dies, desktop mode can recover.
    // Preserve click pressure settings so hardware pad click bits are still usable.
    public static byte[] ClearDesktopButtons() => Feature(0x81);
    public static byte[] DisableDesktopMouse() => Feature(0x87, 9, 24, 0, 0, 7, 7, 0, 8, 7, 0);
    // Volatile SET_SETTINGS only. Never save to flash or disable the firmware watchdog.
    public static byte[] EnableHaptics() => Feature(0x87, 3, 70, 1, 0);
    public static byte[] RestoreDesktopButtons() => Feature(0x85);
    public static byte[] RestoreDesktopSettings() => Feature(0x8E);

    private static byte[] Feature(params byte[] data)
    {
        var report = new byte[FeatureSize];
        data.CopyTo(report, 1);
        return report;
    }

    public static byte[] Rumble(ushort left, ushort right) =>
        Feature(0xEB, 9, 0, 0, 0, (byte)left, (byte)(left >> 8), (byte)right, (byte)(right >> 8), 2, 0);

    public static byte[] Pulse(HapticSide side, byte level, bool tick = false, bool burst = false)
    {
        if (level == 0) throw new ArgumentOutOfRangeException(nameof(level));
        // The legacy pulse command reverses the side IDs. Durations are microseconds.
        byte pad = side switch { HapticSide.Left => 1, HapticSide.Right => 0, HapticSide.Both => 2,
            _ => throw new ArgumentOutOfRangeException(nameof(side)) };
        int on = (tick ? 310 : 510) + level * 2;
        int off = tick ? 1150 : 1420;
        int gain = -23 + (level * 27 + 127) / 255;
        return Feature(0x8F, 8, pad, (byte)on, (byte)(on >> 8), (byte)off, (byte)(off >> 8),
            (byte)(burst ? 17 : tick ? 2 : 4), 0, unchecked((byte)gain));
    }
}
