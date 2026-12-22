using System.Runtime.InteropServices;

namespace Deckshift.Desktop;

public readonly record struct DriverProbe(bool UsbIp, bool ViGEm)
{
    public bool CanOutput(OutputKind mode) => mode switch
    {
        OutputKind.DualSense or OutputKind.PlayStation2 or OutputKind.PlayStation3 or OutputKind.XboxOne => UsbIp,
        OutputKind.DualShock4 or OutputKind.Xbox360 => UsbIp || ViGEm,
        _ => true
    };

    public static DriverProbe Detect() => new(
        IsPresent(new("B4030C06-DC5F-4FCC-87EB-E5515A0935C0")),
        IsPresent(new("96E42B22-F5E9-42F8-B043-ED0F932F014F")));

    private static bool IsPresent(Guid guid)
    {
        nint set = SetupDiGetClassDevsW(ref guid, null, 0, 0x12);
        if (set == -1) return false;
        try
        {
            var item = new DeviceInterface { Size = (uint)Marshal.SizeOf<DeviceInterface>() };
            return SetupDiEnumDeviceInterfaces(set, 0, ref guid, 0, ref item);
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInterface { public uint Size; public Guid Guid; public uint Flags; public nint Reserved; }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint SetupDiGetClassDevsW(ref Guid guid, string? enumerator, nint parent, uint flags);
    [DllImport("setupapi.dll")]
    private static extern bool SetupDiEnumDeviceInterfaces(nint set, nint device, ref Guid guid, uint index, ref DeviceInterface item);
    [DllImport("setupapi.dll")]
    private static extern bool SetupDiDestroyDeviceInfoList(nint set);
}
