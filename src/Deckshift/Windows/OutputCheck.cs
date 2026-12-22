using System.Runtime.InteropServices;
using HidSharp;

namespace Deckshift.Windows;

internal static class OutputCheck
{
    [StructLayout(LayoutKind.Sequential)]
    private struct State { public uint Packet; public ushort Buttons; public byte LT, RT; public short LX, LY, RX, RY; }
    [DllImport("xinput1_4.dll")] private static extern uint XInputGetState(uint index, out State state);

    public static string Inspect(OutputKind kind)
    {
        if (kind is OutputKind.Xbox360 or OutputKind.XboxOne)
        {
            var active = new List<int>();
            for (uint i = 0; i < 4; i++) if (XInputGetState(i, out _) == 0) active.Add((int)i + 1);
            return active.Count == 0 ? "No XInput slot responding" : "XInput detected on slot " + string.Join(", ", active);
        }
        if (kind is OutputKind.PlayStation2 or OutputKind.PlayStation3)
        {
            var pad = new LegacyReport(kind);
            return pad.Name + (DeviceList.Local.GetHidDevices(LegacyReport.Vendor, pad.Product).Any() ? " detected" : " not detected");
        }
        if (kind is OutputKind.DualSense or OutputKind.DualShock4)
        {
            int[] ids = kind == OutputKind.DualSense ? [0x0ce6] : [0x05c4, 0x09cc];
            bool found = ids.Any(id => DeviceList.Local.GetHidDevices(0x054c, id).Any());
            return (kind == OutputKind.DualSense ? "DualSense" : "DualShock 4") + (found ? " HID detected" : " HID not detected");
        }
        return "No virtual gamepad requested";
    }
}
