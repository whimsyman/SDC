using System.Buffers.Binary;

namespace Deckshift.Core;

/// <summary>
/// An Xbox One controller as Windows' XInput driver sees it, from the device's side. Windows also has a
/// newer driver for wired Xbox One controllers, but that one only shows licensed hardware to games. So this
/// uses the ID an Xbox One controller has over Bluetooth, which that driver leaves alone.
/// </summary>
public static class XboxOneProtocol
{
    public const ushort Vendor = 0x045e, Product = 0x02fd, Release = 0x0903;
    public const string Name = "Xbox One Controller";
    public const int ReportLength = 20;

    public static void Encode(in XboxReport r, Span<byte> report)
    {
        report[..ReportLength].Clear();
        report[1] = ReportLength;
        BinaryPrimitives.WriteUInt16LittleEndian(report[2..], (ushort)r.Buttons);
        report[4] = r.LT; report[5] = r.RT;
        BinaryPrimitives.WriteInt16LittleEndian(report[6..], r.LX);
        BinaryPrimitives.WriteInt16LittleEndian(report[8..], r.LY);
        BinaryPrimitives.WriteInt16LittleEndian(report[10..], r.RX);
        BinaryPrimitives.WriteInt16LittleEndian(report[12..], r.RY);
    }

    // Windows also sends the player light here. The Deck has none.
    public static bool Vibration(ReadOnlySpan<byte> packet, out MotorLevels motors)
    {
        bool found = packet.Length >= 5 && packet[0] == 0 && packet[1] == 8;
        motors = found ? new(packet[3], packet[4]) : default;
        return found;
    }

    // USB descriptors.
    public static readonly byte[] Device = [0x12, 1, 0, 2, 0xff, 0xff, 0xff, 0x40, 0x5e, 4, 0xfd, 2, 3, 9, 1, 2, 3, 1];
    public static readonly byte[] Configuration =
    [
        9, 2, 0x31, 0, 1, 1, 0, 0xa0, 0xfa,
        9, 4, 0, 0, 2, 0xff, 0x5d, 1, 0,
        0x11, 0x21, 0, 1, 1, 0x25, 0x81, 0x14, 0, 0, 0, 0, 0x13, 1, 8, 0, 0,
        7, 5, 0x81, 3, 0x20, 0, 4, 7, 5, 1, 3, 0x20, 0, 8
    ];
    public const byte VendorCode = 0x90;
    // Tells Windows to load its own XInput driver.
    public static readonly byte[] Compatible =
    [
        0x28, 0, 0, 0, 0, 1, 4, 0, 1, 0, 0, 0, 0, 0, 0, 0,
        0, 1, (byte)'X', (byte)'U', (byte)'S', (byte)'B', (byte)'1', (byte)'0', 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0
    ];

    public static byte[] Descriptor(int type, int index, ulong serial)
    {
        switch (type)
        {
            case 1: return Device;
            case 2: return Configuration;
            case 3 when index == 0: return [4, 3, 9, 4];
            case 3 when index == 0xee:
                byte[] system = [18, 3, .. System.Text.Encoding.Unicode.GetBytes("MSFT100"), VendorCode, 0];
                return system;
            case 3:
                string? text = index switch { 1 => "SDC", 2 => Name, 3 => serial.ToString("X12"), _ => null };
                if (text == null) return [];
                return [(byte)(2 + text.Length * 2), 3, .. System.Text.Encoding.Unicode.GetBytes(text)];
            default: return [];
        }
    }
}
