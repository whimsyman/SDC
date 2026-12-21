using System.Numerics;

namespace Deckshift.Core;

public enum InputLayout { SteamDeck, PS2Triangle, PS2Square, PS2Circle, PS3Usb, PS3Buttons }

public sealed record InputSource(InputLayout Layout = InputLayout.SteamDeck, string Id = "", string Name = "Steam Deck",
    bool SwapRightAxes = false, bool Vibration = false)
{
    public bool External => Layout != InputLayout.SteamDeck;

    public void Validate()
    {
        if (!Enum.IsDefined(Layout) || string.IsNullOrWhiteSpace(Name) || Name.Length > 70 || Name.Any(char.IsControl) ||
            External && (Id is not { Length: 64 } || !Id.All(char.IsAsciiHexDigit)))
            throw new InvalidDataException("Select a connected gamepad.");
    }
}

/// <summary>Translate wired controllers into the same normalized input used by the built-in controls.</summary>
public static class ExternalInput
{
    public static bool IsWiredDualShock3(int vendor, int product, string manufacturer, string name,
        int outputLength, bool nativeReport) =>
        vendor == 0x054c && product == 0x0268 && outputLength == 49 && nativeReport &&
        (manufacturer.Trim().Equals("Sony", StringComparison.OrdinalIgnoreCase) ||
         manufacturer.Trim().Equals("Sony Computer Entertainment", StringComparison.OrdinalIgnoreCase) ||
         manufacturer.Trim().Equals("Sony Computer Entertainment Inc.", StringComparison.OrdinalIgnoreCase)) &&
        name.Trim().Equals("PLAYSTATION(R)3 Controller", StringComparison.OrdinalIgnoreCase);

    public static byte[] DualShock3Motors(MotorLevels levels)
    {
        // USB output report 1. The small motor is a switch. Always send finite durations
        // and refresh during sustained vibration, so a lost connection cannot latch it.
        var packet = new byte[49];
        packet[0] = packet[1] = 1;
        packet[2] = levels.Right == 0 ? (byte)0 : (byte)20;
        packet[3] = levels.Right == 0 ? (byte)0 : (byte)1;
        packet[4] = levels.Left == 0 ? (byte)0 : (byte)20;
        packet[5] = levels.Left;
        packet[10] = 2;
        for (int i = 11; i < 31; i += 5)
        {
            packet[i] = 0xff;
            packet[i + 1] = 0x27;
            packet[i + 2] = 0x10;
            packet[i + 4] = 0x32;
        }
        return packet;
    }

    private static readonly DeckButton[] Triangle =
        [DeckButton.Y, DeckButton.B, DeckButton.A, DeckButton.X, DeckButton.L2, DeckButton.R2, DeckButton.L1, DeckButton.R1,
         DeckButton.View, DeckButton.Menu, DeckButton.L3, DeckButton.R3, DeckButton.Up, DeckButton.Right, DeckButton.Down, DeckButton.Left];
    private static readonly DeckButton[] Square =
        [DeckButton.X, DeckButton.A, DeckButton.B, DeckButton.Y, DeckButton.L1, DeckButton.R1, DeckButton.L2, DeckButton.R2,
         DeckButton.View, DeckButton.Menu, DeckButton.L3, DeckButton.R3, DeckButton.Steam];
    private static readonly DeckButton[] Circle =
        [DeckButton.B, DeckButton.A, DeckButton.X, DeckButton.Y, DeckButton.L2, DeckButton.R2, DeckButton.L1, DeckButton.R1,
         DeckButton.View, DeckButton.Menu, DeckButton.L3, DeckButton.R3, DeckButton.Steam];
    private static readonly DeckButton[] PS3 =
        [DeckButton.View, DeckButton.L3, DeckButton.R3, DeckButton.Menu, DeckButton.Up, DeckButton.Right, DeckButton.Down, DeckButton.Left,
         DeckButton.L2, DeckButton.R2, DeckButton.L1, DeckButton.R1, DeckButton.Y, DeckButton.B, DeckButton.A, DeckButton.X, DeckButton.Steam];

    public static DeckState FromHid(InputLayout layout, uint buttons, int hat, Vector2 left, Vector2 right,
        float? l2 = null, float? r2 = null)
    {
        var table = layout switch
        {
            InputLayout.PS2Triangle => Triangle, InputLayout.PS2Square => Square, InputLayout.PS2Circle => Circle,
            InputLayout.PS3Usb or InputLayout.PS3Buttons => PS3, _ => throw new ArgumentOutOfRangeException(nameof(layout))
        };
        DeckButton state = hat switch
        {
            0 => DeckButton.Up, 1 => DeckButton.Up | DeckButton.Right, 2 => DeckButton.Right,
            3 => DeckButton.Right | DeckButton.Down, 4 => DeckButton.Down, 5 => DeckButton.Down | DeckButton.Left,
            6 => DeckButton.Left, 7 => DeckButton.Left | DeckButton.Up, _ => DeckButton.None
        };
        for (int i = 0; i < table.Length; i++)
            if ((buttons & (1u << i)) != 0) state |= table[i];

        // Buttons missing from a physical pad. Select + Start opens quick settings.
        // Select + L3 corrects the vehicle layer in the classic keyboard preset.
        if ((state & DeckButton.View) != 0)
        {
            if ((state & DeckButton.Menu) != 0)
                state = (state & ~(DeckButton.View | DeckButton.Menu)) | DeckButton.QuickAccess;
            else if ((state & DeckButton.L3) != 0)
                state = (state & ~(DeckButton.View | DeckButton.L3)) | DeckButton.R5;
        }
        return new DeckState
        {
            Buttons = state, LeftStick = left, RightStick = right,
            LeftTrigger = l2 ?? ((state & DeckButton.L2) == 0 ? 0 : 1),
            RightTrigger = r2 ?? ((state & DeckButton.R2) == 0 ? 0 : 1)
        };
    }

    public static bool TryPs3Usb(ReadOnlySpan<byte> packet, out DeckState state)
    {
        state = default;
        if (packet.Length < 49 || packet[0] != 1 || packet[1] == 0xff) return false;
        static float Axis(byte axis) => (axis - 128) / (axis < 128 ? 128f : 127f);
        uint bits = (uint)(packet[2] | packet[3] << 8 | (packet[4] & 1) << 16);
        state = FromHid(InputLayout.PS3Usb, bits, -1, new(Axis(packet[6]), -Axis(packet[7])),
            new(Axis(packet[8]), -Axis(packet[9])), packet[18] / 255f, packet[19] / 255f);
        return true;
    }
}
