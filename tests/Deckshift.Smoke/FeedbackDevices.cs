using System.Runtime.InteropServices;
using System.Net;
using System.Net.Sockets;
using System.Text;
using static System.Buffers.Binary.BinaryPrimitives;
using Deckshift.Core;
using Deckshift.Windows;
using HidSharp;

internal static partial class Program
{
    private static void DualSenseHaptics()
    {
        using var reserve = new TcpListener(IPAddress.Loopback, 0);
        reserve.Start();
        var port = (ushort)((IPEndPoint)reserve.LocalEndpoint).Port;
        reserve.Stop();
        using var pad = new ViiperPad(OutputKind.DualSense, false, port);
        using var client = new TcpClient("127.0.0.1", port) { ReceiveTimeout = 2600, NoDelay = true };
        using var stream = client.GetStream();
        var request = new byte[40];
        WriteUInt32BigEndian(request, 0x01118003);
        Encoding.ASCII.GetBytes($"{pad.Bus}-1", request.AsSpan(8));
        stream.Write(request);
        var reply = new byte[320];
        stream.ReadExactly(reply);
        Require(ReadUInt32BigEndian(reply) == 0x01110003 && ReadUInt16BigEndian(reply.AsSpan(310)) == 0x0ce6,
            "USB/IP test DualSense import failed.");
        int n = 0;
        void Send(short speaker, short left, short right)
        {
            byte[] header = new byte[48], buffer = new byte[384];
            WriteInt32BigEndian(header, 1);
            WriteInt32BigEndian(header.AsSpan(4), ++n);
            WriteUInt32BigEndian(header.AsSpan(8), (pad.Bus << 16) | 1);
            WriteInt32BigEndian(header.AsSpan(16), 1);
            WriteInt32BigEndian(header.AsSpan(24), buffer.Length);
            for (int i = 0; i < buffer.Length; i += 8)
            {
                WriteInt16LittleEndian(buffer.AsSpan(i), speaker);
                WriteInt16LittleEndian(buffer.AsSpan(i+2), speaker);
                WriteInt16LittleEndian(buffer.AsSpan(i+4), left);
                WriteInt16LittleEndian(buffer.AsSpan(i+6), right);
            }
            stream.Write(header);
            stream.Write(buffer);
            stream.ReadExactly(header);
            Require(ReadInt32BigEndian(header) == 3 && ReadInt32BigEndian(header.AsSpan(20)) == 0, "Haptics transfer failed.");
        }
        Send(32767, 0, 0);
        Thread.Sleep(15);
        Require(pad.Motors == 0, "Speaker audio leaked into haptics.");
        Send(0, 13000, 6500);
        Require(SpinWait.SpinUntil(() => pad.Motors == 0x64c8, 700), "No rear haptics from the native callback.");
        Require(SpinWait.SpinUntil(() => pad.Motors == 0, 220), "DualSense envelope did not end.");
        Console.WriteLine("DualSense loopback passed. Verified speaker isolation, rear voice-coil levels and decay.");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XMotors { public ushort Left, Right; }
    [StructLayout(LayoutKind.Sequential)]
    private struct XState
    {
        public uint Sequence;
        public ushort Buttons;
        public byte LT, RT;
        public short LX, LY, RX, RY;
    }

    [DllImport("xinput1_4.dll")] private static extern uint XInputGetState(uint index, out XState state);
    [DllImport("xinput1_4.dll")] private static extern uint XInputSetState(uint index, ref XMotors levels);

    // Explicit opt-in. Only address freshly attached virtual devices with no matching device present.
    private static void FeedbackDevices()
    {
        uint[] Slots() => Enumerable.Range(0, 4).Select(x => (uint)x).Where(i => XInputGetState(i, out _) == 0).ToArray();
        Require(Slots().Length == 0, "Disconnect XInput pads before running this test.");
        using (var pad = new ViiperPad(OutputKind.Xbox360))
        {
            if (pad.Port != 0) Console.WriteLine($"SDC temporary loopback device {pad.Port}/{pad.Bus}-1.");
            Require(SpinWait.SpinUntil(() => Slots().Length == 1, 12000), "XInput did not enumerate.");
            uint slot = Slots().Single();
            pad.Submit(new MappedFrame { LeftTrigger = 0.09f, RightTrigger = 0.06f }, .004f);
            Require(SpinWait.SpinUntil(() => XInputGetState(slot, out var s) == 0 && s.LT == 23 && s.RT == 15, 2500),
                "Could not identify SDC's new XInput slot.");
            pad.Submit(default, .004f);
            void Send(ushort left, ushort right, int expected)
            {
                XMotors levels = new() { Left = left, Right = right };
                Require(XInputSetState(slot, ref levels) == 0, "Windows XInputSetState failed.");
                Require(SpinWait.SpinUntil(() => pad.Motors == expected, 2000), $"Xbox feedback {pad.Motors:X4}, expected {expected:X4}");
            }
            Send(0x8080, 0, 0x0080);
            Send(0, 0xc0c0, 0xc000);
            Send(0, 0, 0);
            Console.WriteLine("Xbox 360: XInput readback and two-way motor routing passed.");
        }
        Require(SpinWait.SpinUntil(() => Slots().Length == 0, 8000), "Xbox 360 did not detach.");

        foreach (var mode in new[] { OutputKind.DualShock4, OutputKind.DualSense })
        {
            bool ps5 = mode == OutputKind.DualSense;
            HidDevice? Find() => DeviceList.Local.GetHidDevices(0x054c)
                .FirstOrDefault(d => (ps5 ? d.ProductID == 0x0ce6 : d.ProductID is 0x05c4 or 0x09cc) &&
                    d.GetMaxOutputReportLength() >= 32);
            Require(Find() == null, "Disconnect Sony pads before this test.");
            using (var pad = new ViiperPad(mode))
            {
                if (pad.Port != 0) Console.WriteLine($"SDC temporary loopback device {pad.Port}/{pad.Bus}-1.");
                Require(SpinWait.SpinUntil(() => Find() != null, 12000), "Missing virtual " + mode);
                var device = Find()!;
                using var hid = device.Open();
                hid.WriteTimeout = 1000;
                var data = new byte[device.GetMaxOutputReportLength()];
                Console.WriteLine($"{mode}: {device.GetProductName()} · USB output {data.Length} bytes");
                void Send(byte flags, byte left, byte right, int expected)
                {
                    data.AsSpan().Clear();
                    data[0] = ps5 ? (byte)2 : (byte)5;
                    data[1] = flags;
                    data[ps5 ? 3 : 4] = right;
                    data[ps5 ? 4 : 5] = left;
                    if (flags == 0)
                    {
                        if (ps5) data[2] = 4;
                        else data[1] = 2;
                    }
                    hid.Write(data);
                    if (flags == 0) Thread.Sleep(100);
                    Require(SpinWait.SpinUntil(() => pad.Motors == expected, 2000),
                        $"{mode} feedback {pad.Motors:X4}, expected {expected:X4}");
                }
                byte motorFlags = ps5 ? (byte)3 : (byte)1;
                Send(motorFlags, 201, 0, 201);
                Send(0, 0, 0, 201);
                Send(motorFlags, 0, 74, 74 << 8);
                Send(motorFlags, 0, 0, 0);
                Console.WriteLine($"{mode}: left, light-only update, right and stop passed.");
            }
            Require(SpinWait.SpinUntil(() => Find() == null, 8000), mode + " did not detach.");
        }
    }
}
