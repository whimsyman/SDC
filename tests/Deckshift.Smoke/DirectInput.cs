using System.Runtime.InteropServices;
using Deckshift.Core;

internal static partial class Program
{
    [ComImport, Guid("BF798031-483A-4DA2-AA99-5D64ED369700"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDirectInput8W
    {
        [PreserveSig] int CreateDevice(in Guid id, out nint device, nint outer);
        [PreserveSig] int EnumDevices(uint type, [MarshalAs(UnmanagedType.FunctionPtr)] EnumGamepad callback, nint state, uint flags);
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int EnumGamepad(nint info, nint state);

    [DllImport("dinput8.dll", ExactSpelling = true)]
    private static extern int DirectInput8Create(nint inst, uint version, in Guid iid,
        [MarshalAs(UnmanagedType.Interface)] out IDirectInput8W input, nint outer);
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern nint GetModuleHandleW(nint module);

    private static bool DirectInputSees(LegacyReport expected)
    {
        var iid = typeof(IDirectInput8W).GUID;
        Marshal.ThrowExceptionForHR(DirectInput8Create(GetModuleHandleW(0), 0x0800, iid, out var di, 0));
        bool found = false;
        try
        {
            // DIDEVICEINSTANCEW starts with size, instance GUID, product GUID and type.
            Marshal.ThrowExceptionForHR(di.EnumDevices(4, (info, _) =>
            {
                if (Marshal.ReadInt32(info) < 40 || (ushort)Marshal.ReadInt16(info, 20) != LegacyReport.Vendor ||
                    (ushort)Marshal.ReadInt16(info, 22) != expected.Product) return 1;
                found = true;
                Console.WriteLine("DirectInput 8 reports " + Marshal.PtrToStringUni(info + 40) + " as an attached game controller.");
                return 0;
            }, 0, 0x101)); // attached gamepads with force feedback
        }
        finally { Marshal.FinalReleaseComObject(di); }
        return found;
    }
}
