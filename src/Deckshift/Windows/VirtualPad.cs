using System.Runtime.InteropServices;
using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Targets;

namespace Deckshift.Windows;

internal interface IVirtualPad : IDisposable
{
    string Backend { get; }
    int Motors { get; }
    GameFeedback ReadFeedback(long now) => new(MotorLevels.From(Motors));
    void ClearFeedback() { }
    void Submit(in MappedFrame frame, float seconds);
}

internal sealed class ViiperPad : IVirtualPad
{
    private const string Library = "libVIIPER.dll";
    private readonly OutputKind _mode;
    private readonly PlayStationReports _ps = new();
    private nuint _server, _pad;
    private uint _bus;
    private readonly UsbIpConnection? _connection;
    private readonly GameMotors _motors = new();
    private bool _haptics;
    public string Backend => "USB/IP";
    public int Motors => ReadFeedback(Environment.TickCount64).Levels.Packed;
    public GameFeedback ReadFeedback(long now) => _motors.Read(now);
    public void ClearFeedback() => _motors.Clear();

    // Static roots keep native callback delegates valid for late notifications during teardown.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<nuint, ViiperPad> Live = new();
    private static readonly XboxFeedback XboxCallback = (handle, left, right) =>
    {
        if (Live.TryGetValue(handle, out var pad)) pad._motors.Xbox(left, right, Environment.TickCount64);
    };
    private static readonly Ps4Feedback Ps4Callback = (handle, flags, small, large, _, _, _, _, _) =>
    {
        if ((flags & 1) != 0) Forward(handle, large, small);
    };
    private static readonly Ps5Feedback Ps5Callback = (handle, output) =>
    {
        if (output != 0 && Live.TryGetValue(handle, out var pad))
            pad._motors.DualSense(Marshal.ReadByte(output, 0), Marshal.ReadByte(output, 38),
                Marshal.ReadByte(output, 3), Marshal.ReadByte(output, 2), Environment.TickCount64);
    };
    [ThreadStatic] private static byte[]? _samples;
    private static readonly Ps5Haptics HapticsCallback = (handle, pcm, length) =>
    {
        if (pcm == 0 || length is 0 or > 392 || !Live.TryGetValue(handle, out var pad)) return;
        byte[] samples = _samples ??= new byte[392];
        Marshal.Copy(pcm, samples, 0, (int)length);
        pad._motors.VoiceCoils(samples.AsSpan(0, (int)length), Environment.TickCount64);
    };
    private static void Forward(nuint handle, byte left, byte right)
    {
        if (Live.TryGetValue(handle, out var target)) target._motors.Set(left, right, Environment.TickCount64);
    }

    internal uint Bus => _bus;

    internal int Port => _connection?.Port ?? 0;
    public ViiperPad(OutputKind mode, bool attach = true, ushort loopbackTestPort = 0, CancellationToken cancellation = default)
    {
        _mode = mode;
        // Keep VIIPER's native route for existing installs without the bundled CLI.
        bool managed = attach && UsbIpConnection.Available;
        ushort port = managed ? UsbIpConnection.SelectLoopbackPort() : attach ? (ushort)0 : loopbackTestPort;
        var server = new ServerConfig { Address = $"127.0.0.1:{port}", Timeout = 5000, HandlerTimeout = 5000, Flush = 1 };
        byte connect = attach && !managed ? (byte)1 : (byte)0;
        try
        {
            if (NewUSBServer(ref server, out _server, 0) == 0) throw new IOException("Couldn’t start the local USB bus.");
            uint bus = 0;
            if (CreateUSBBus(_server, ref bus) == 0) throw new IOException("Couldn’t create a virtual USB port.");
            _bus = bus;
            byte ok = mode switch
            {
                OutputKind.Xbox360 => CreateXbox360Device(_server, out _pad, bus, connect, 0, 0, 1),
                OutputKind.DualShock4 => CreateDS4Device(_server, out _pad, bus, connect, 0, 0, 0),
                OutputKind.DualSense => CreateDualSenseDevice(_server, out _pad, bus, connect, 0, 0, 0),
                _ => throw new ArgumentOutOfRangeException(nameof(mode))
            };
            if (ok == 0 || _pad == 0) throw new IOException("USB/IP could not attach the controller. Check the signed 0.9.8.1 driver and restart Windows.");
            Live[_pad] = this;
            ok = mode switch
            {
                OutputKind.Xbox360 => SetXbox360RumbleCallback(_pad, XboxCallback),
                OutputKind.DualShock4 => SetDS4OutputCallback(_pad, Ps4Callback),
                _ => SetDualSenseOutputCallback(_pad, Ps5Callback)
            };
            if (ok == 0) throw new IOException("Couldn’t set up game feedback.");
            if (mode == OutputKind.DualSense)
            {
                _haptics = SetDualSenseRealtimeHapticsCallback(_pad, HapticsCallback) != 0;
                if (!_haptics) Suite.Log("DualSense haptic channel unavailable. Standard rumble is still active.");
            }
            Submit(default, .004f);
            if (managed) _connection = UsbIpConnection.Attach(port, bus, cancellation);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Submit(in MappedFrame frame, float seconds)
    {
        _connection?.Check();
        byte ok = _mode switch
        {
            OutputKind.Xbox360 => SetXbox360DeviceState(_pad, XboxReport.From(frame)),
            OutputKind.DualShock4 => SetDS4DeviceState(_pad, _ps.DualShock(frame)),
            _ => SetDualSenseDeviceState(_pad, _ps.DualSense(frame))
        };
        if (ok == 0) throw new IOException("The virtual controller stopped accepting input.");
    }

    public void Dispose()
    {
        if (_pad != 0)
        {
            Live.TryRemove(_pad, out _);
            if (_haptics) SetDualSenseRealtimeHapticsCallback(_pad, null);
            _pad = 0;
        }
        if (_server != 0)
        {
            _connection?.Dispose();
            // Version 1.0.1 only closes the listener in CloseUSBServer. Release the
            // process-wide bus ID and attached device contexts before closing it.
            if (_bus != 0) RemoveUSBBus(_server, _bus);
            CloseUSBServer(_server);
            _server = 0; _bus = 0;
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void XboxFeedback(nuint pad, byte left, byte right);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void Ps4Feedback(nuint pad,
        byte flags, byte small, byte large, byte red, byte green, byte blue, byte flashOn, byte flashOff);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void Ps5Feedback(nuint pad, nint output);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void Ps5Haptics(nuint pad, nint pcm, nuint length);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    private struct ServerConfig
    {
        public string Address;
        public ulong Timeout, HandlerTimeout;
        public uint Flush;
    }

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern byte NewUSBServer(ref ServerConfig config, out nuint handle, nint log);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern byte CreateUSBBus(nuint server, ref uint id);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern byte RemoveUSBBus(nuint server, uint id);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern byte CloseUSBServer(nuint server);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern byte CreateXbox360Device(nuint server, out nuint device, uint bus, byte attach, ushort vid, ushort pid, byte type);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern byte CreateDS4Device(nuint server, out nuint device, uint bus, byte attach, ushort vid, ushort pid, nint meta);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern byte CreateDualSenseDevice(nuint server, out nuint device, uint bus, byte attach, ushort vid, ushort pid, nint meta);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern byte SetXbox360DeviceState(nuint handle, XboxReport state);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern byte SetDS4DeviceState(nuint handle, DualShockReport state);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern byte SetDualSenseDeviceState(nuint handle, DualSenseReport state);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern byte SetXbox360RumbleCallback(nuint handle, XboxFeedback callback);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern byte SetDS4OutputCallback(nuint handle, Ps4Feedback callback);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern byte SetDualSenseOutputCallback(nuint handle, Ps5Feedback callback);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern byte SetDualSenseRealtimeHapticsCallback(nuint handle, Ps5Haptics? callback);
}

// Existing ViGEmBus installations can also supply Xbox 360 or DS4 output.
internal sealed class VigemPad : IVirtualPad
{
    private readonly ViGEmClient _client = new();
    private readonly IVirtualGamepad _pad;
    private readonly PlayStationReports _ps = new();
    private readonly byte[] _report = new byte[63];
    private readonly GameMotors _motors = new();
    public int Motors => ReadFeedback(Environment.TickCount64).Levels.Packed;
    public GameFeedback ReadFeedback(long now) => _motors.Read(now);
    public void ClearFeedback() => _motors.Clear();
    public string Backend => "ViGEmBus";

    public VigemPad(OutputKind mode)
    {
        _pad = mode == OutputKind.Xbox360 ? _client.CreateXbox360Controller() : _client.CreateDualShock4Controller();
        try
        {
            _pad.AutoSubmitReport = false;
            if (_pad is IXbox360Controller xbox)
                xbox.FeedbackReceived += (_, e) => _motors.Xbox(e.LargeMotor, e.SmallMotor, Environment.TickCount64);
#pragma warning disable CS0618 // ViGEm's legacy callback provides rumble without a second blocking reader.
            else if (_pad is IDualShock4Controller ps)
                ps.FeedbackReceived += (_, e) => _motors.Set(e.LargeMotor, e.SmallMotor, Environment.TickCount64);
#pragma warning restore CS0618
            _pad.Connect();
            Submit(default, .004f);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Submit(in MappedFrame frame, float seconds)
    {
        if (_pad is IXbox360Controller xbox)
        {
            var r = XboxReport.From(frame);
            xbox.ButtonState = (ushort)r.Buttons;
            xbox.LeftThumbX = r.LX; xbox.LeftThumbY = r.LY;
            xbox.RightThumbX = r.RX; xbox.RightThumbY = r.RY;
            xbox.LeftTrigger = r.LT; xbox.RightTrigger = r.RT;
            xbox.SubmitReport();
        }
        else
        {
            _ps.WriteDualShockUsb(frame, _report, seconds);
            ((IDualShock4Controller)_pad).SubmitRawReport(_report);
        }
    }

    public void Dispose()
    {
        try { _pad.Disconnect(); }
        catch (Exception) { /* The device may have been removed on suspend. */ }
        finally { (_pad as IDisposable)?.Dispose(); _client.Dispose(); }
    }
}
