using System.Runtime.InteropServices;
using HidSharp;

namespace Deckshift.Windows;

// Use Windows' force-feedback interface only for the explicitly selected gamepad.
// Never guess a proprietary USB adapter command or select another device by its display name.
internal sealed class DirectInputForce : IDisposable
{
    [ComImport, Guid("BF798031-483A-4DA2-AA99-5D64ED369700"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IInput
    {
        [PreserveSig] int CreateDevice(in Guid id, out IDevice device, nint outer);
        [PreserveSig] int EnumDevices(uint type, [MarshalAs(UnmanagedType.FunctionPtr)] Enumerate callback, nint state, uint flags);
    }

    [ComImport, Guid("54D41081-DC15-4833-A41B-748F73A38179"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevice
    {
        void GetCapabilities();
        void EnumObjects();
        [PreserveSig] int GetProperty(nint name, nint data);
        void SetProperty();
        [PreserveSig] int Acquire();
        [PreserveSig] int Unacquire();
        void GetDeviceState();
        void GetDeviceData();
        [PreserveSig] int SetDataFormat(in DataFormat format);
        void SetEventNotification();
        [PreserveSig] int SetCooperativeLevel(nint window, uint flags);
        void GetObjectInfo();
        void GetDeviceInfo();
        void RunControlPanel();
        void InitializeDevice();
        [PreserveSig] int CreateEffect(in Guid id, in Effect data, out IEffect effect, nint outer);
        void EnumEffects();
        void GetEffectInfo();
        [PreserveSig] int GetForceFeedbackState(out uint state);
    }

    [ComImport, Guid("E7E1F7C0-88D2-11D0-9AD0-00A0C9A06E35"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEffect
    {
        void InitializeEffect();
        void GetEffectGuid();
        void GetParameters();
        [PreserveSig] int SetParameters(in Effect parameters, uint flags);
        [PreserveSig] int Start(uint iterations, uint flags);
        [PreserveSig] int Stop();
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int Enumerate(nint info, nint state);
    [DllImport("dinput8.dll", ExactSpelling = true)]
    private static extern int DirectInput8Create(nint instance, uint version, in Guid iid,
        [MarshalAs(UnmanagedType.Interface)] out IInput input, nint outer);
    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern nint GetModuleHandleW(nint module);

    [StructLayout(LayoutKind.Sequential)]
    private struct ObjectFormat { public nint Guid; public uint Offset, Type, Flags; }
    [StructLayout(LayoutKind.Sequential)]
    private struct DataFormat { public int Size, ObjectSize, Flags, DataSize, Count; public nint Objects; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Effect
    {
        public int Size, Flags, Duration, SamplePeriod, Gain, Trigger, Repeat, AxesCount;
        public nint Axes, Direction, Envelope;
        public int ParameterSize;
        public nint Parameters;
        public int Delay;
    }

    private readonly IInput _input;
    private readonly IDevice _device;
    private IEffect? _effect;
    private bool _sine;
    private static readonly Guid Constant = new("13541C20-8E33-11D0-9AD0-00A0C9A06E35");
    private static readonly Guid Sine = new("13541C23-8E33-11D0-9AD0-00A0C9A06E35");

    private DirectInputForce(IInput input, IDevice device)
    {
        _input = input;
        _device = device;
    }

    public static DirectInputForce? Open(HidDevice pad, nint hwnd)
    {
        if (hwnd == 0) return null;
        var iid = typeof(IInput).GUID;
        Marshal.ThrowExceptionForHR(DirectInput8Create(GetModuleHandleW(0), 0x0800, iid, out var input, 0));
        bool retained = false;
        try
        {
            List<Guid> ids = [];
            Marshal.ThrowExceptionForHR(input.EnumDevices(4, (info, _) =>
            {
                // Windows can label a six-axis pad as DI8DEVTYPE_1STPERSON.
                if (Marshal.ReadInt32(info) >= 40 && Marshal.ReadByte(info, 36) is 0x14 or 0x15 or 0x18 &&
                    (ushort)Marshal.ReadInt16(info, 20) == pad.VendorID && (ushort)Marshal.ReadInt16(info, 22) == pad.ProductID)
                    ids.Add(Marshal.PtrToStructure<Guid>(info + 4));
                return 1;
            }, 0, 0x101)); // attached + force feedback
            foreach (var id in ids)
            {
                if (input.CreateDevice(id, out var device, 0) < 0) continue;
                try
                {
                    if (!string.Equals(DevicePath(device), pad.DevicePath, StringComparison.OrdinalIgnoreCase)) continue;
                    SetFormat(device);
                    Marshal.ThrowExceptionForHR(device.SetCooperativeLevel(hwnd, 9)); // exclusive, background
                    Marshal.ThrowExceptionForHR(device.Acquire());
                    retained = true;
                    return new(input, device);
                }
                finally { if (!retained) Marshal.FinalReleaseComObject(device); }
            }
            return null;
        }
        finally { if (!retained) Marshal.FinalReleaseComObject(input); }
    }

    private static string? DevicePath(IDevice device)
    {
        const int size = 16 + 16 + 260 * 2;
        var data = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.WriteInt32(data, 0, size);
            Marshal.WriteInt32(data, 4, 16);
            Marshal.WriteInt64(data, 8, 0);
            if (device.GetProperty(12, data) < 0) return null; // DIPROP_GUIDANDPATH
            return Marshal.PtrToStringUni(data + 32, 260)?.Split('\0')[0];
        }
        finally { Marshal.FreeHGlobal(data); }
    }

    private static void SetFormat(IDevice device)
    {
        int size = Marshal.SizeOf<ObjectFormat>();
        var data = Marshal.AllocHGlobal(2 * size + 32);
        try
        {
            for (int i = 0; i < 2; i++)
            {
                var guid = data + 2 * size + i * 16;
                Marshal.StructureToPtr(new Guid($"A36D02E{i}-C9F3-11CF-BFC7-444553540000"), guid, false);
                Marshal.StructureToPtr(new ObjectFormat { Guid = guid, Offset = (uint)(i * 4), Type = 0x00ffff03 }, data + i * size, false);
            }
            var format = new DataFormat { Size = Marshal.SizeOf<DataFormat>(), ObjectSize = size, Flags = 1,
                DataSize = 8, Count = 2, Objects = data };
            Marshal.ThrowExceptionForHR(device.SetDataFormat(format));
        }
        finally { Marshal.FreeHGlobal(data); }
    }

    internal uint ReadState()
    {
        Marshal.ThrowExceptionForHR(_device.GetForceFeedbackState(out uint state));
        return state;
    }

    public void Play(MotorLevels levels, int durationMs = 320, bool periodic = false)
    {
        if (!levels.Active) { _effect?.Stop(); return; }
        if (_effect != null && periodic && !_sine)
        {
            _effect.Stop();
            Marshal.FinalReleaseComObject(_effect);
            _effect = null;
        }
        int peak = Math.Max(levels.Left, levels.Right);
        int direction = (int)Math.Round(Math.Asin((levels.Right - levels.Left) / (double)peak) * 18000 / Math.PI);
        int[] values = [0, 4, (direction + 36000) % 36000, 0, peak * 10000 / 255, 0, 0, 16000];
        var memory = GCHandle.Alloc(values, GCHandleType.Pinned);
        try
        {
            var data = memory.AddrOfPinnedObject();
            var parameters = new Effect { Size = Marshal.SizeOf<Effect>(), Flags = 0x22, Duration = Math.Clamp(durationMs, 20, 2000) * 1000,
                Gain = 10000, Trigger = -1, AxesCount = 2, Axes = data, Direction = data + 8,
                ParameterSize = _sine ? 16 : 4, Parameters = data + 16 };
            if (_effect == null)
            {
                _sine = periodic;
                if (periodic || _device.CreateEffect(Constant, parameters, out _effect, 0) < 0)
                {
                    _sine = true;
                    parameters.ParameterSize = 16;
                    Marshal.ThrowExceptionForHR(_device.CreateEffect(Sine, parameters, out _effect, 0));
                }
                Marshal.ThrowExceptionForHR(_effect.Start(1, 0));
            }
            else
            {
                // Duration + direction + type-specific parameters, restart with new values.
                Marshal.ThrowExceptionForHR(_effect.SetParameters(parameters, 0x20000141));
            }
        }
        finally { memory.Free(); }
    }

    public void Dispose()
    {
        if (_effect != null)
        {
            _effect.Stop();
            Marshal.FinalReleaseComObject(_effect);
        }
        _device.Unacquire();
        Marshal.FinalReleaseComObject(_device);
        Marshal.FinalReleaseComObject(_input);
    }
}
