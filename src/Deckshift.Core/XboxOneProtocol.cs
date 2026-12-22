using System.Buffers.Binary;

namespace Deckshift.Core;

/// <summary>
/// The wired Xbox One controller protocol, from the device's side. Windows has the driver built in.
/// Descriptor layout and metadata follow the MIT licensed GP2040-CE project, see Notices.
/// </summary>
public sealed class XboxOneProtocol(ulong serial)
{
    public const ushort Vendor = 0x045e, Product = 0x02ea, Release = 0x0408;
    private const byte Acknowledge = 0x01, Hello = 0x02, Status = 0x03, Metadata = 0x04, Power = 0x05, Security = 0x06,
        Guide = 0x07, Rumble = 0x09, Input = 0x20;
    private const byte Internal = 0x20, NeedsAck = 0x10, First = 0x40, Chunk = 0x80;
    private const int ChunkSize = 58;

    private readonly Queue<byte[]> _ready = new();
    private readonly byte[] _input = new byte[14];
    private byte[]? _chunks;
    private int _sent;
    private byte _chunkSequence, _sequence, _inputSequence;
    private bool _greeted, _waiting, _powered, _changed, _guide, _guideSent;
    private long _nextHello, _nextStatus;
    public MotorLevels Motors { get; private set; }
    public bool Powered => _powered;

    public void Submit(in XboxReport r)
    {
        Span<byte> next = stackalloc byte[14];
        uint b = r.Buttons;
        int Bit(int xinput, int bit) => (b >> xinput & 1) != 0 ? 1 << bit : 0;
        next[0] = (byte)(Bit(4, 2) | Bit(5, 3) | Bit(12, 4) | Bit(13, 5) | Bit(14, 6) | Bit(15, 7));
        next[1] = (byte)(Bit(0, 0) | Bit(1, 1) | Bit(2, 2) | Bit(3, 3) | Bit(8, 4) | Bit(9, 5) | Bit(6, 6) | Bit(7, 7));
        BinaryPrimitives.WriteUInt16LittleEndian(next[2..], (ushort)(r.LT * 1023 / 255));
        BinaryPrimitives.WriteUInt16LittleEndian(next[4..], (ushort)(r.RT * 1023 / 255));
        BinaryPrimitives.WriteInt16LittleEndian(next[6..], r.LX);
        BinaryPrimitives.WriteInt16LittleEndian(next[8..], r.LY);
        BinaryPrimitives.WriteInt16LittleEndian(next[10..], r.RX);
        BinaryPrimitives.WriteInt16LittleEndian(next[12..], r.RY);
        _guide = (b >> 10 & 1) != 0;
        if (next.SequenceEqual(_input)) return;
        next.CopyTo(_input);
        _changed = true;
    }

    // The next packet for Windows, or null while there is nothing to say.
    public byte[]? Next(long now)
    {
        if (_ready.TryDequeue(out var packet)) return packet;
        if (_chunks != null) return _waiting ? null : NextChunk();
        if (!_powered)
        {
            if (_greeted || now < _nextHello) return null;
            _nextHello = now + 500;
            return Message(Hello, Internal, Next(), Announcement());
        }
        if (_guide != _guideSent)
        {
            _guideSent = _guide;
            return Message(Guide, Internal, Next(), [_guide ? (byte)1 : (byte)0, 0x5b]);
        }
        if (_changed)
        {
            _changed = false;
            if (++_inputSequence == 0) _inputSequence = 1;
            return Message(Input, 0, _inputSequence, _input);
        }
        if (now < _nextStatus) return null;
        _nextStatus = now + 15000;
        return Message(Status, Internal, Next(), [0x80, 0, 0, 0]);
    }

    public void Receive(ReadOnlySpan<byte> packet)
    {
        if (packet.Length < 4) return;
        byte command = packet[0], options = packet[1], sequence = packet[2];
        int at = 3, length = Number(packet, ref at);
        if ((options & Chunk) != 0) Number(packet, ref at);
        if (length < 0 || at + length > packet.Length) return;
        var body = packet.Slice(at, length);
        if ((options & NeedsAck) != 0) _ready.Enqueue(Ack(command, sequence, length));
        switch (command)
        {
            case Acknowledge when _chunks != null && body.Length >= 2 && body[1] == Metadata:
                _waiting = false;
                break;
            case Metadata when (options & Internal) != 0:
                _greeted = true;
                _chunks = Description;
                _chunkSequence = sequence;
                _sent = 0;
                _waiting = false;
                break;
            case Power when body.Length > 0:
                // 0 turns the controller on. 4 and 7 switch it off or restart it.
                _powered = body[0] == 0;
                _greeted = _powered;
                _changed = _powered;
                _nextStatus = 0;
                Motors = default;
                break;
            case Rumble when body.Length >= 6:
                Motors = Vibration(body, Motors);
                break;
        }
    }

    // Strength runs from 0 to 100. The Deck has no trigger motors, so those effects go to the same side.
    private static MotorLevels Vibration(ReadOnlySpan<byte> body, MotorLevels last)
    {
        byte mask = body[1];
        static int Level(byte value) => Math.Min(255, value * 255 / 100);
        int left = (mask & 2) != 0 ? Level(body[4]) : last.Left, right = (mask & 1) != 0 ? Level(body[5]) : last.Right;
        if ((mask & 8) != 0) left = Math.Max(left, Level(body[2]) / 2);
        if ((mask & 4) != 0) right = Math.Max(right, Level(body[3]) / 2);
        bool silent = body.Length >= 9 && body[6] == 0;
        return silent ? default : new((byte)left, (byte)right);
    }

    private byte Next()
    {
        if (++_sequence == 0) _sequence = 1;
        return _sequence;
    }

    private static byte[] Message(byte command, byte options, byte sequence, ReadOnlySpan<byte> body)
    {
        var packet = new byte[4 + body.Length];
        (packet[0], packet[1], packet[2], packet[3]) = (command, options, sequence, (byte)body.Length);
        body.CopyTo(packet.AsSpan(4));
        return packet;
    }

    private static byte[] Ack(byte command, byte sequence, int length) =>
        Message(Acknowledge, Internal, sequence, [0, command, Internal, (byte)length, (byte)(length >> 8), 0, 0, 0, 0]);

    // Long messages go out in pieces. Windows confirms the first and last one, then gets an empty piece.
    private byte[] NextChunk()
    {
        int total = _chunks!.Length, size = Math.Min(ChunkSize, total - _sent);
        bool first = _sent == 0, last = size > 0 && _sent + size == total;
        byte options = (byte)(Internal | Chunk | (first ? First | NeedsAck : last ? NeedsAck : 0));
        var offset = Number(first ? total : _sent);
        bool pad = (4 + offset.Length & 1) != 0;
        var packet = new byte[4 + (pad ? 1 : 0) + offset.Length + size];
        (packet[0], packet[1], packet[2], packet[3]) = (Metadata, options, _chunkSequence, (byte)(size | (pad ? 0x80 : 0)));
        offset.CopyTo(packet, pad ? 5 : 4);
        _chunks.AsSpan(_sent, size).CopyTo(packet.AsSpan(packet.Length - size));
        _sent += size;
        _waiting = first || last;
        if (size == 0) _chunks = null;
        return packet;
    }

    private static byte[] Number(int value)
    {
        var bytes = new List<byte>();
        do { bytes.Add((byte)(value & 0x7f | (value > 0x7f ? 0x80 : 0))); value >>= 7; } while (value != 0);
        return [.. bytes];
    }

    private static int Number(ReadOnlySpan<byte> packet, ref int at)
    {
        int value = 0;
        for (int shift = 0; shift < 28 && at < packet.Length; shift += 7)
        {
            byte part = packet[at++];
            value |= (part & 0x7f) << shift;
            if ((part & 0x80) == 0) return value;
        }
        return -1;
    }

    private byte[] Announcement()
    {
        var body = new byte[28];
        BinaryPrimitives.WriteUInt64LittleEndian(body, serial & 0xffffffffffff);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(8), Vendor);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(10), Product);
        body[12] = 1; body[14] = 2;
        body[20] = body[22] = body[24] = body[26] = 1;
        return body;
    }

    // Says it is a Windows.Xbox.Input.Gamepad with one input and one vibration message.
    private static readonly byte[] Description = Convert.FromHexString(
        "1000010000000000000000000000B600770016001B001C0023002900460000000000000000000101" +
        "000200000601020304060705010405060A011A0057696E646F77732E58626F782E496E7075742E47" +
        "616D657061640356FF7697FD9B8145AD45B645BBA526D62C402E08DF07E145A5ABA3127AF197B5E7" +
        "1FF3B88673E940A9F82F21263ACFB7021700200E0001001000000000000000000000000000000017" +
        "00093C00010008000000000000000000000000000000");

    // USB descriptors.
    public static readonly byte[] Device = [0x12, 1, 0, 2, 0xff, 0x47, 0xd0, 0x40, 0x5e, 4, 0xea, 2, 8, 4, 1, 2, 3, 1];
    public static readonly byte[] Configuration =
    [
        9, 2, 0x20, 0, 1, 1, 0, 0xa0, 0xfa,
        9, 4, 0, 0, 2, 0xff, 0x47, 0xd0, 0,
        7, 5, 0x81, 3, 0x40, 0, 4, 7, 5, 1, 3, 0x40, 0, 4
    ];
    public const byte VendorCode = 0x90;
    // Tells Windows to load its own Xbox One driver.
    public static readonly byte[] Compatible =
    [
        0x28, 0, 0, 0, 0, 1, 4, 0, 1, 0, 0, 0, 0, 0, 0, 0,
        0, 1, (byte)'X', (byte)'G', (byte)'I', (byte)'P', (byte)'1', (byte)'0', 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0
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
                string? text = index switch { 1 => "Microsoft", 2 => "Controller", 3 => serial.ToString("X12"), _ => null };
                if (text == null) return [];
                return [(byte)(2 + text.Length * 2), 3, .. System.Text.Encoding.Unicode.GetBytes(text)];
            default: return [];
        }
    }
}
