using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using Deckshift.Core;
using Deckshift.Windows;
using HidSharp;

internal static partial class Program
{
    // Opt-in hardware test. Both temporary gamepads are removed by closing their loopback connections.
    private static void LegacyDevices()
    {
        foreach (var mode in new[] { OutputKind.PlayStation2, OutputKind.PlayStation3 })
        {
            var format = new LegacyReport(mode);
            HidDevice? Find() => DeviceList.Local.GetHidDevices(LegacyReport.Vendor, format.Product).FirstOrDefault();
            Require(Find() == null, "Close other test devices first.");
            using (var pad = new LegacyPad(mode))
            {
                Require(SpinWait.SpinUntil(() => Find() != null, 12000), "Windows did not enumerate " + format.Name);
                var device = Find()!;
                Console.WriteLine("Windows found " + device.GetProductName() + ", report size " + device.GetMaxInputReportLength());
                Require(device.GetProductName() == format.Name, "Wrong gamepad name");
                Require(SpinWait.SpinUntil(() => DirectInputSees(format), 5000), "DirectInput did not find " + format.Name);
                Require(!ExternalTransport.List().Any(d => d.Vendor == LegacyReport.Vendor), "A virtual gamepad was offered as physical input.");
                var parser = new HidPadParser(device.GetReportDescriptor(), new InputSource(InputLayout.PS2Circle));
                using var stream = device.Open();
                stream.ReadTimeout = 900;
                var actual = new byte[device.GetMaxInputReportLength()];
                var expected = new byte[format.Length];
                Require(actual.Length == format.Length + 1, "Missing Windows HID report ID");
                foreach (var frame in new MappedFrame[] { default,
                    new() { Buttons = PadButtons.X | PadButtons.Up | PadButtons.Left, LeftStick = new(.2f, .7f),
                        RightStick = new(-.8f, 0), LeftTrigger = .66f, RightTrigger = .12f }, default })
                {
                    format.Encode(frame, expected);
                    pad.Submit(frame, .004f);
                    var start = Stopwatch.StartNew();
                    bool found = false;
                    while (start.ElapsedMilliseconds < 1500 && !found)
                        found = stream.Read(actual) == actual.Length && actual.AsSpan(1).SequenceEqual(expected);
                    Require(found, "Could not read back expected HID input.");
                    Require(parser.Read(actual, actual.Length, out var decoded), "USB adapter parse failed.");
                    Require(decoded.Has(DeckButton.X) == frame.Has(PadButtons.X) &&
                        decoded.Has(DeckButton.Left | DeckButton.Up) == frame.Has(PadButtons.Left | PadButtons.Up) &&
                        Math.Abs(decoded.LeftStick.Y - frame.LeftStick.Y) < .015f &&
                        Math.Abs(decoded.RightStick.X - frame.RightStick.X) < .015f, "USB adapter buttons, POV or axes failed. " + decoded);
                }
                Console.WriteLine(OutputCheck.Inspect(mode) + ". Verified neutral, active and released input.");
            }
            Require(SpinWait.SpinUntil(() => Find() == null, 8000), "Device did not disconnect.");
            Console.WriteLine("Windows removed " + format.Name);
        }
    }

    private static void LegacyLoopback()
    {
        foreach (var mode in new[] { OutputKind.PlayStation2, OutputKind.PlayStation3 })
        {
            var format = new LegacyReport(mode);
            using var pad = new LegacyPad(mode, false);
            using var client = new TcpClient("127.0.0.1", pad.Port) { ReceiveTimeout = 3000, NoDelay = true };
            using var stream = client.GetStream();
            var import = new byte[40];
            BinaryPrimitives.WriteUInt32BigEndian(import, 0x01118003);
            "1-1"u8.CopyTo(import.AsSpan(8));
            stream.Write(import);
            var reply = new byte[320];
            stream.ReadExactly(reply);
            Require(BinaryPrimitives.ReadInt32BigEndian(reply) == 0x01110003 &&
                BinaryPrimitives.ReadUInt16BigEndian(reply.AsSpan(310)) == format.Product, "Local gamepad import failed.");
            int sequence = 0;
            byte[] ReadEndpoint(int endpoint, int descriptor = 0)
            {
                var header = new byte[48];
                BinaryPrimitives.WriteInt32BigEndian(header, 1);
                BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), ++sequence);
                BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(8), 0x10001);
                BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(12), 1);
                BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(16), endpoint);
                BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(24), 255);
                if (descriptor != 0)
                {
                    header[40] = 0x80; header[41] = 6; header[43] = (byte)descriptor; header[46] = 255;
                }
                stream.Write(header);
                stream.ReadExactly(header);
                Require(BinaryPrimitives.ReadInt32BigEndian(header) == 3 &&
                    BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(4)) == sequence &&
                    BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(20)) == 0, "Invalid USB/IP response.");
                var data = new byte[BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(24))];
                stream.ReadExactly(data);
                return data;
            }
            foreach (int type in new[] { 1, 2, 3, 0x21, 0x22 })
                Require(format.Descriptor(type, 0).SequenceEqual(ReadEndpoint(0, type)), "HID descriptor mismatch.");
            var expected = new byte[format.Length];
            for (int i = 0; i < 50; i++)
            {
                var frame = new MappedFrame { Buttons = i % 2 == 0 ? PadButtons.A : PadButtons.B, LeftTrigger = i / 50f };
                pad.Submit(frame, .004f);
                format.Encode(frame, expected);
                Require(expected.SequenceEqual(ReadEndpoint(1)), "Incorrect gamepad data.");
            }
            Console.WriteLine("Verified HID enumeration and 50 reports over loopback for " + format.Name + ".");
        }
    }
}
