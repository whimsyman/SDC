using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using Deckshift.Core;
using Deckshift.Windows;
using static System.Buffers.Binary.BinaryPrimitives;

internal static partial class Program
{
    // Talks to the device over USB/IP the way the Windows driver does, without attaching anything.
    private static void XboxOneLoopback()
    {
        using var pad = new XboxOnePad(attach: false);
        using var client = new TcpClient("127.0.0.1", pad.Port) { NoDelay = true, ReceiveTimeout = 3000 };
        var stream = client.GetStream();
        var import = new byte[40];
        WriteUInt32BigEndian(import, 0x01118003);
        "1-1"u8.CopyTo(import.AsSpan(8));
        stream.Write(import);
        var reply = new byte[320];
        stream.ReadExactly(reply);
        Require(ReadUInt16BigEndian(reply.AsSpan(308)) == XboxOneProtocol.Vendor && ReadUInt16BigEndian(reply.AsSpan(310)) == XboxOneProtocol.Product &&
            reply.AsSpan(314, 3).SequenceEqual<byte>([0xff, 0x47, 0xd0]), "Xbox One USB identity.");
        int next = 1;
        int Send(int direction, int endpoint, int length, byte[]? setup = null, byte[]? data = null)
        {
            var header = new byte[48 + (data?.Length ?? 0)];
            WriteInt32BigEndian(header, 1); WriteInt32BigEndian(header.AsSpan(4), next);
            WriteInt32BigEndian(header.AsSpan(12), direction); WriteInt32BigEndian(header.AsSpan(16), endpoint);
            WriteInt32BigEndian(header.AsSpan(24), data?.Length ?? length);
            setup?.CopyTo(header, 40); data?.CopyTo(header, 48);
            stream.Write(header);
            return next++;
        }
        (int Id, int Kind, int Status, byte[] Data) Receive(bool input)
        {
            var header = new byte[48];
            stream.ReadExactly(header);
            int kind = ReadInt32BigEndian(header), id = ReadInt32BigEndian(header.AsSpan(4)), status = ReadInt32BigEndian(header.AsSpan(20)), length = ReadInt32BigEndian(header.AsSpan(24));
            var data = new byte[kind == 3 && input ? length : 0];
            stream.ReadExactly(data);
            return (id, kind, status, data);
        }
        byte[]? Ask(byte type, byte request, ushort value, ushort index, ushort length)
        {
            Send(1, 0, length, [type, request, (byte)value, (byte)(value >> 8), (byte)index, (byte)(index >> 8), (byte)length, (byte)(length >> 8)]);
            var answer = Receive(true);
            return answer.Status == 0 ? answer.Data : null;
        }
        Require(Ask(0x80, 6, 0x0100, 0, 18)!.SequenceEqual(XboxOneProtocol.Device), "Device descriptor.");
        Require(Ask(0x80, 6, 0x0200, 0, 9)!.Length == 9 && Ask(0x80, 6, 0x0200, 0, 255)!.Length == 32, "Configuration descriptor.");
        var system = Ask(0x80, 6, 0x03ee, 0, 18)!;
        Require(system.Length == 18 && system[2] == 'M' && system[16] == XboxOneProtocol.VendorCode, "Microsoft system descriptor.");
        var compatible = Ask(0xc0, XboxOneProtocol.VendorCode, 0, 4, 40)!;
        Require(compatible.Length == 40 && System.Text.Encoding.ASCII.GetString(compatible, 18, 6) == "XGIP10", "Windows driver name.");
        Require(Ask(0xc1, XboxOneProtocol.VendorCode, 0, 5, 255) == null && Ask(0x80, 6, 0x0600, 0, 10) == null, "Unknown requests must be refused.");
        Send(0, 0, 0, [0, 9, 1, 0, 0, 0, 0, 0]);
        Require(Receive(false).Status == 0, "Set configuration.");

        // One read stays open, then gets the first message.
        int read = Send(1, 1, 64);
        var hello = Receive(true);
        Require(hello.Id == read && hello.Data is [0x02, ..] && hello.Data.Length == 32, "First message.");
        read = Send(1, 1, 64);
        int stop = next++;
        var unlink = new byte[48];
        WriteInt32BigEndian(unlink, 2); WriteInt32BigEndian(unlink.AsSpan(4), stop); WriteInt32BigEndian(unlink.AsSpan(20), read);
        stream.Write(unlink);
        var cancelled = Receive(true);
        Require(cancelled is { Kind: 4, Status: -104 } && cancelled.Id == stop, "Cancelling an open read.");
        Send(0, 1, 0, data: [0x05, 0x20, 0x01, 0x01, 0x00]);
        Require(Receive(false).Status == 0, "Power on.");
        // The first two reads are the starting input and status.
        for (int i = 0; i < 2; i++) { Send(1, 1, 64); Receive(true); }
        var delays = new List<double>();
        for (int i = 0; i < 400; i++)
        {
            Send(1, 1, 64);
            var button = i % 2 == 0 ? PadButtons.A : default;
            long start = Stopwatch.GetTimestamp();
            pad.Submit(new MappedFrame { Buttons = button }, .004f);
            var answer = Receive(true).Data;
            delays.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            Require(answer[0] == 0x20 && (answer[4] & 0x10) != 0 == (button != 0), "Button " + i);
        }
        delays.Sort();
        Send(0, 1, 0, data: [0x09, 0, 2, 9, 0, 0x0f, 0, 0, 100, 40, 0xff, 0, 0xeb]);
        Receive(false);
        Require(pad.ReadFeedback(Environment.TickCount64).Levels is { Left: 255, Right: 102 }, "Vibration.");
        Require(delays[delays.Count / 2] < 3, "Input is slow: " + delays[delays.Count / 2]);
        Console.WriteLine($"Xbox One passed descriptors, first contact, cancelled reads, 400 button changes (median {delays[200]:0.00} ms) and vibration.");
    }

    // Attaches the real controller for a few seconds and reads it back like a game.
    private static void XboxOneDevice()
    {
        bool Used(uint slot) => XInputGetState(slot, out _) == 0;
        var before = Enumerable.Range(0, 4).Select(i => Used((uint)i)).ToArray();
        var time = Stopwatch.StartNew();
        using (var pad = new XboxOnePad())
        {
            Console.WriteLine($"Windows switched the Xbox One controller on after {time.ElapsedMilliseconds} ms.");
            int slot = -1;
            SpinWait.SpinUntil(() => (slot = Enumerable.Range(0, 4).FirstOrDefault(i => !before[i] && Used((uint)i), -1)) >= 0, 8000);
            Require(slot >= 0, "Games can't see the Xbox One controller.");
            foreach (var (frame, check) in new (MappedFrame, Func<XState, bool>)[]
            {
                (new() { Buttons = PadButtons.A | PadButtons.Up, LeftTrigger = 1, LeftStick = new(1, 0) }, s => s.Buttons == 0x1001 && s.LT > 250 && s.LX > 32000),
                (new() { Buttons = PadButtons.Y | PadButtons.R1, RightStick = new(0, -1) }, s => s.Buttons == 0x8200 && s.RY < -32000 && s.LT == 0),
                (default, s => s.Buttons == 0 && s.LT == 0 && Math.Abs(s.RY) < 200)
            })
            {
                pad.Submit(frame, .004f);
                XState last = default;
                Require(SpinWait.SpinUntil(() => XInputGetState((uint)slot, out last) == 0 && check(last), 1500), $"Wrong input: {last.Buttons:x} {last.LT} {last.LX} {last.RY}");
            }
            var rumble = new XMotors { Left = 65535, Right = 32768 };
            XInputSetState((uint)slot, ref rumble);
            Require(SpinWait.SpinUntil(() => pad.ReadFeedback(Environment.TickCount64).Levels is { Left: > 240, Right: > 90 and < 160 }, 1500), "Vibration did not arrive.");
            rumble = default;
            XInputSetState((uint)slot, ref rumble);
            Require(SpinWait.SpinUntil(() => !pad.ReadFeedback(Environment.TickCount64).Levels.Active, 1500), "Vibration did not stop.");
            Console.WriteLine($"Xbox One controller works in games on slot {slot + 1}: buttons, sticks, triggers and vibration.");
        }
        Require(SpinWait.SpinUntil(() => Enumerable.Range(0, 4).All(i => before[i] || !Used((uint)i)), 8000), "The controller stayed behind.");
        Console.WriteLine("Removed cleanly.");
    }
}
