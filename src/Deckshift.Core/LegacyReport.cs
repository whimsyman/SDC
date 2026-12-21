using System.Buffers.Binary;
using System.Text;

namespace Deckshift.Core;

// Local HID gamepads for legacy PC titles. They have their own identity, not Sony USB IDs.
// Joy 1-6 follow Vice City's original fire, run, jump, enter and weapon bindings.
public sealed class LegacyReport
{
    public const ushort Vendor = 0xF0D1;
    public ushort Product { get; }
    public string Name { get; }
    public int Length { get; }
    private readonly byte[] _hid, _device, _config, _report;
    public LegacyReport(OutputKind mode)
    {
        bool ps3 = mode == OutputKind.PlayStation3;
        if (!ps3 && mode != OutputKind.PlayStation2) throw new ArgumentOutOfRangeException(nameof(mode));
        Product = ps3 ? (ushort)0x5DC3 : (ushort)0x5DC2;
        Name = ps3 ? "SDC PS3 Gamepad" : "SDC PS2 Gamepad";
        Length = ps3 ? 9 : 7;
        _report =
        [
            0x05, 0x01, 0x09, 0x05, 0xa1, 0x01,                // Generic Desktop, Game Pad
            0x85, 0x01,                                        // Input report 1
            0x05, 0x09, 0x19, 0x01, 0x29, 0x0d,                // Buttons 1..13
            0x15, 0x00, 0x25, 0x01, 0x75, 0x01, 0x95, 0x0d, 0x81, 0x02,
            0x95, 0x03, 0x81, 0x03,                            // 3 bits padding
            0x05, 0x01, 0x09, 0x39, 0x15, 0x00, 0x25, 0x07,    // POV hat with null state
            0x35, 0x00, 0x46, 0x3b, 0x01, 0x65, 0x14,
            0x75, 0x04, 0x95, 0x01, 0x81, 0x42, 0x81, 0x03,
            0x65, 0x00, 0x35, 0x00, 0x45, 0x00,
            0x09, 0x30, 0x09, 0x31, 0x09, 0x32, 0x09, 0x35,    // X, Y, Z, Rz
            .. (ps3 ? new byte[] { 0x09, 0x33, 0x09, 0x34 } : []), // independent trigger axes
            0x15, 0x00, 0x26, 0xff, 0x00, 0x75, 0x08, 0x95, (byte)(Length - 3), 0x81, 0x02,
            .. ForceDescriptor.Build(), 0xc0
        ];
        _device = [18, 1, 0, 2, 0, 0, 0, 64, 0, 0, 0, 0, 0, 1, 1, 2, 3, 1];
        BinaryPrimitives.WriteUInt16LittleEndian(_device.AsSpan(8), Vendor);
        BinaryPrimitives.WriteUInt16LittleEndian(_device.AsSpan(10), Product);
        _hid = [9, 0x21, 0x11, 0x01, 0, 1, 0x22, (byte)_report.Length, (byte)(_report.Length >> 8)];
        _config = [9, 2, 41, 0, 1, 1, 0, 0x80, 50, 9, 4, 0, 0, 2, 3, 0, 0, 0,
                   .. _hid, 7, 5, 0x81, 3, 16, 0, 4, 7, 5, 0x02, 3, 64, 0, 4];
    }

    public ReadOnlySpan<byte> Descriptor(int type, int index) => type switch
    {
        1 => _device, 2 => _config, 0x21 => _hid, 0x22 => _report,
        3 => index switch
        {
            0 => [4, 3, 9, 4], 1 => StringDescriptor("Deckshift"), 2 => StringDescriptor(Name),
            3 => StringDescriptor($"SDC{Product:X4}"), _ => []
        },
        _ => []
    };

    private static byte[] StringDescriptor(string value) =>
        [(byte)(2 + 2 * value.Length), 3, .. Encoding.Unicode.GetBytes(value)];

    public void Encode(in MappedFrame frame, Span<byte> report)
    {
        if (report.Length < Length) throw new ArgumentException("HID report buffer is too small.");
        int buttons = 0;
        if (frame.Has(PadButtons.B)) buttons |= 1;
        if (frame.Has(PadButtons.A)) buttons |= 2;
        if (frame.Has(PadButtons.X)) buttons |= 4;
        if (frame.Has(PadButtons.Y)) buttons |= 8;
        if (frame.LeftTriggerPressed ?? frame.LeftTrigger >= .2f) buttons |= 16;
        if (frame.RightTriggerPressed ?? frame.RightTrigger >= .2f) buttons |= 32;
        if (frame.Has(PadButtons.L1)) buttons |= 64;
        if (frame.Has(PadButtons.R1)) buttons |= 128;
        if (frame.Has(PadButtons.View)) buttons |= 256;
        if (frame.Has(PadButtons.Menu)) buttons |= 512;
        if (frame.Has(PadButtons.L3)) buttons |= 1024;
        if (frame.Has(PadButtons.R3)) buttons |= 2048;
        if (frame.Has(PadButtons.Guide)) buttons |= 4096;
        BinaryPrimitives.WriteUInt16LittleEndian(report, (ushort)buttons);
        report[2] = (frame.Buttons & (PadButtons)15) switch
        {
            PadButtons.Up => 0, PadButtons.Up | PadButtons.Right => 1, PadButtons.Right => 2,
            PadButtons.Right | PadButtons.Down => 3, PadButtons.Down => 4, PadButtons.Down | PadButtons.Left => 5,
            PadButtons.Left => 6, PadButtons.Left | PadButtons.Up => 7, _ => 8
        };
        report[3] = (byte)(128 + Tuning.PsAxis(frame.LeftStick.X));
        report[4] = (byte)(128 + Tuning.PsAxis(-frame.LeftStick.Y));
        report[5] = (byte)(128 + Tuning.PsAxis(frame.RightStick.X));
        report[6] = (byte)(128 + Tuning.PsAxis(-frame.RightStick.Y));
        if (Length == 9)
        {
            report[7] = Tuning.Byte(frame.LeftTrigger);
            report[8] = Tuning.Byte(frame.RightTrigger);
        }
    }
}
