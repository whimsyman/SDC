using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Deckshift.Core;

// C ABI used by libVIIPER 1.0.1. Keep natural alignment on Windows x64.
[StructLayout(LayoutKind.Sequential)]
public struct XboxReport
{
    public uint Buttons;
    public byte LT, RT;
    public short LX, LY, RX, RY;
    public ushort Reserved1, Reserved2, Reserved3;

    public static XboxReport From(in MappedFrame frame) => new()
    {
        Buttons = (uint)frame.Buttons, LT = Tuning.Byte(frame.LeftTrigger), RT = Tuning.Byte(frame.RightTrigger),
        LX = Tuning.Axis(frame.LeftStick.X), LY = Tuning.Axis(frame.LeftStick.Y),
        RX = Tuning.Axis(frame.RightStick.X), RY = Tuning.Axis(frame.RightStick.Y)
    };
}

[StructLayout(LayoutKind.Sequential)]
public struct DualSenseReport
{
    public sbyte LX, LY, RX, RY;
    public uint Buttons;
    public byte DPad, L2, R2;
    public ushort X1, Y1;
    public byte Touch1, Track1;
    public ushort X2, Y2;
    public byte Touch2, Track2;
    public short GX, GY, GZ, AX, AY, AZ;
}

[StructLayout(LayoutKind.Sequential)]
public struct DualShockReport
{
    public sbyte LX, LY, RX, RY;
    public ushort Buttons;
    public byte DPad, L2, R2;
    public ushort X1, Y1;
    public byte Touch1;
    public ushort X2, Y2;
    public byte Touch2;
    public short GX, GY, GZ, AX, AY, AZ;
}

public sealed class PlayStationReports
{
    private bool _left, _right;
    private byte _leftId, _rightId, _contactId, _sequence;
    private ushort _time;

    public DualSenseReport DualSense(in MappedFrame frame)
    {
        var result = new DualSenseReport
        {
            LX = Tuning.PsAxis(frame.LeftStick.X), LY = Tuning.PsAxis(-frame.LeftStick.Y),
            RX = Tuning.PsAxis(frame.RightStick.X), RY = Tuning.PsAxis(-frame.RightStick.Y),
            Buttons = EncodeButtons(frame), DPad = (byte)((int)frame.Buttons & 15),
            L2 = Tuning.Byte(frame.LeftTrigger), R2 = Tuning.Byte(frame.RightTrigger),
            GX = Scale(frame.Gyro.X, 16), GY = Scale(frame.Gyro.Y, 16), GZ = Scale(frame.Gyro.Z, 16),
            AX = Scale(frame.Accel.X, 8192), AY = Scale(frame.Accel.Y, 8192), AZ = Scale(frame.Accel.Z, 8192)
        };
        if (frame.LeftTouch is Vector2 l)
        {
            if (!_left) _leftId = NextContact();
            result.Touch1 = 1;
            result.X1 = Pixel(l.X, 1919); result.Y1 = Pixel(l.Y, 1079);
        }
        if (frame.RightTouch is Vector2 r)
        {
            if (!_right) _rightId = NextContact();
            result.Touch2 = 1;
            result.X2 = Pixel(r.X, 1919); result.Y2 = Pixel(r.Y, 1079);
        }
        result.Track1 = _leftId; result.Track2 = _rightId;
        _left = frame.LeftTouch.HasValue; _right = frame.RightTouch.HasValue;
        return result;
    }

    public DualShockReport DualShock(in MappedFrame frame)
    {
        var ps = DualSense(frame);
        return new DualShockReport
        {
            LX = ps.LX, LY = ps.LY, RX = ps.RX, RY = ps.RY,
            Buttons = (ushort)((ps.Buttons & 0xfff0) | ((ps.Buttons >> 16) & 3)),
            DPad = ps.DPad, L2 = ps.L2, R2 = ps.R2,
            X1 = ps.X1, Y1 = Pixel(frame.LeftTouch?.Y ?? 0, 941), Touch1 = ps.Touch1,
            X2 = ps.X2, Y2 = Pixel(frame.RightTouch?.Y ?? 0, 941), Touch2 = ps.Touch2,
            GX = ps.GX, GY = ps.GY, GZ = ps.GZ, AX = ps.AX, AY = ps.AY, AZ = ps.AZ
        };
    }

    private byte NextContact() => (byte)(++_contactId & 127);
    private static short Scale(float value, float scale) =>
        (short)Math.Clamp(MathF.Round(value * scale), short.MinValue, short.MaxValue);
    private static ushort Pixel(float value, int max) => (ushort)MathF.Round(Math.Clamp(value, 0, 1) * max);

    private static uint EncodeButtons(in MappedFrame frame)
    {
        uint result = 0;
        if (frame.Has(PadButtons.X)) result |= 0x10;
        if (frame.Has(PadButtons.A)) result |= 0x20;
        if (frame.Has(PadButtons.B)) result |= 0x40;
        if (frame.Has(PadButtons.Y)) result |= 0x80;
        if (frame.Has(PadButtons.L1)) result |= 0x100;
        if (frame.Has(PadButtons.R1)) result |= 0x200;
        if (frame.LeftTrigger > .01f) result |= 0x400;
        if (frame.RightTrigger > .01f) result |= 0x800;
        if (frame.Has(PadButtons.View)) result |= 0x1000;
        if (frame.Has(PadButtons.Menu)) result |= 0x2000;
        if (frame.Has(PadButtons.L3)) result |= 0x4000;
        if (frame.Has(PadButtons.R3)) result |= 0x8000;
        if (frame.Has(PadButtons.Guide)) result |= 0x10000;
        if (frame.TouchClick) result |= 0x20000;
        if (frame.Mic) result |= 0x40000;
        return result;
    }

    // ViGEm's extended DS4 input report excludes the USB report ID.
    public void WriteDualShockUsb(in MappedFrame frame, Span<byte> report, float seconds)
    {
        if (report.Length != 63) throw new ArgumentException("A DS4 payload needs 63 bytes.", nameof(report));
        var state = DualShock(frame);
        report.Clear();
        report[0] = (byte)(state.LX + 128); report[1] = (byte)(state.LY + 128);
        report[2] = (byte)(state.RX + 128); report[3] = (byte)(state.RY + 128);
        report[4] = (byte)((state.Buttons & 0xF0) | Hat(state.DPad));
        report[5] = (byte)(state.Buttons >> 8);
        report[6] = (byte)((state.Buttons & 3) | (++_sequence << 2));
        report[7] = state.L2; report[8] = state.R2;
        _time += (ushort)Math.Clamp((int)(seconds * 187500), 1, 65535);
        BinaryPrimitives.WriteUInt16LittleEndian(report[9..], _time);
        report[11] = 0xff;
        BinaryPrimitives.WriteInt16LittleEndian(report[12..], state.GX);
        BinaryPrimitives.WriteInt16LittleEndian(report[14..], state.GY);
        BinaryPrimitives.WriteInt16LittleEndian(report[16..], state.GZ);
        BinaryPrimitives.WriteInt16LittleEndian(report[18..], state.AX);
        BinaryPrimitives.WriteInt16LittleEndian(report[20..], state.AY);
        BinaryPrimitives.WriteInt16LittleEndian(report[22..], state.AZ);
        report[29] = 0x1b;
        report[32] = 1;
        report[33] = _sequence;
        PutContact(report[34..], _leftId, _left, state.X1, state.Y1);
        PutContact(report[38..], _rightId, _right, state.X2, state.Y2);
    }

    private static int Hat(int mask) => mask switch
    {
        1 => 0, 9 => 1, 8 => 2, 10 => 3, 2 => 4, 6 => 5, 4 => 6, 5 => 7, _ => 8
    };

    private static void PutContact(Span<byte> target, byte id, bool active, int x, int y)
    {
        target[0] = active ? id : (byte)(id | 128);
        target[1] = (byte)x;
        target[2] = (byte)((x >> 8) | (y << 4));
        target[3] = (byte)(y >> 4);
    }
}
