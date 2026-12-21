using System.Management;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace DeckManager;

internal enum PowerMode { Efficiency, Balanced, Performance }
internal record SystemReadings(int? Cpu = null, int? Memory = null, int? Battery = null, bool OnAc = false,
    int? Volume = null, bool Muted = false, int? Brightness = null, PowerMode? Power = null,
    FanState? Fan = null, int? Rpm = null, int? Temp = null, string AudioDevice = "", double TotalRam = 0);

internal sealed class Hardware
{
    private long _idle, _kernel, _user;
    private long _nextSensorRead;
    private int? _rpm, _temp;
    private int? _brightness;
    private long _nextBrightnessRead;
    private readonly object _audioLock = new();
    private static readonly Guid[] Modes =
    [
        new("961cc777-2547-4f9d-8174-7d86181b8a7a"), Guid.Empty,
        new("ded574b5-45a0-4f42-8737-46345c09c238")
    ];

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Size, Load;
        public ulong TotalPhysical, FreePhysical, TotalPage, FreePage, TotalVirtual, FreeVirtual, FreeExtra;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus
    {
        public byte LineStatus, BatteryFlag, BatteryPercent, Flags;
        public int LifeSeconds, BatteryFull;
    }
    [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MemoryStatus memory);
    [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out PowerStatus state);
    [DllImport("powrprof.dll")] private static extern uint PowerGetActualOverlayScheme(out Guid scheme);
    [DllImport("powrprof.dll")] private static extern uint PowerSetActiveOverlayScheme(ref Guid scheme);

    private int? ReadCpu()
    {
        if (!GetSystemTimes(out long idle, out long kernel, out long user)) return null;
        long total = kernel - _kernel + user - _user;
        long sleep = idle - _idle;
        bool valid = _kernel > 0 && total > 0;
        _idle = idle; _kernel = kernel; _user = user;
        return valid ? Math.Clamp((int)Math.Round(100 - 100.0 * sleep / total), 0, 100) : null;
    }

    private static PowerMode? GetMode()
    {
        try
        {
            if (PowerGetActualOverlayScheme(out var scheme) == 0 && Array.IndexOf(Modes, scheme) is int index && index >= 0)
                return (PowerMode)index;
        }
        catch (EntryPointNotFoundException) { }
        return null;
    }

    public static void SetPower(PowerMode mode)
    {
        var id = Modes[(int)mode];
        if (PowerSetActiveOverlayScheme(ref id) != 0 || GetMode() != mode)
            throw new InvalidOperationException("This power plan doesn’t support changing Windows power mode.");
    }

    private static T Audio<T>(Func<MMDevice, T> func)
    {
        using var enumerator = new MMDeviceEnumerator();
        using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        return func(device);
    }

    public void SetVolume(int? value, bool? muted)
    {
        lock (_audioLock)
        {
            Audio(device =>
            {
                if (value != null) device.AudioEndpointVolume.MasterVolumeLevelScalar = Math.Clamp(value.Value, 0, 100) / 100f;
                if (muted != null) device.AudioEndpointVolume.Mute = muted.Value;
                return true;
            });
        }
    }

    private static int? GetBrightness()
    {
        try
        {
            using var search = new ManagementObjectSearcher(@"root\wmi", "SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active=TRUE");
            using var displays = search.Get();
            foreach (ManagementObject display in displays) using (display) return Convert.ToInt32(display["CurrentBrightness"]);
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException) { }
        return null;
    }

    public void SetBrightness(int value)
    {
        using var search = new ManagementObjectSearcher(@"root\wmi", "SELECT * FROM WmiMonitorBrightnessMethods WHERE Active=TRUE");
        using var monitors = search.Get();
        foreach (ManagementObject monitor in monitors)
        {
            using (monitor)
            {
                byte level = (byte)Math.Clamp(value, 1, 100);
                var code = monitor.InvokeMethod("WmiSetBrightness", [0u, level]);
                if (Convert.ToUInt32(code) != 0) throw new IOException("Windows could not set brightness.");
                _brightness = level;
                return;
            }
        }
        throw new IOException("Windows did not report an adjustable built-in display.");
    }

    public SystemReadings Read()
    {
        int? cpu = ReadCpu();
        var memory = new MemoryStatus { Size = (uint)Marshal.SizeOf<MemoryStatus>() };
        bool mem = GlobalMemoryStatusEx(ref memory);
        bool ac = GetSystemPowerStatus(out var power);
        int? volume = null;
        bool muted = false;
        string output = "";
        try
        {
            lock (_audioLock)
            {
                (volume, muted, output) = Audio(d => ((int)Math.Round(d.AudioEndpointVolume.MasterVolumeLevelScalar * 100), d.AudioEndpointVolume.Mute, d.FriendlyName));
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException) { }
        long now = Environment.TickCount64;
        if (now >= _nextBrightnessRead)
        {
            _brightness = GetBrightness();
            _nextBrightnessRead = now + (_brightness.HasValue ? 2500 : 12000);
        }
        if (now >= _nextSensorRead)
        {
            (_temp, _rpm) = ReadSensors();
            _nextSensorRead = now + (_temp.HasValue || _rpm.HasValue ? 2500 : 25000);
        }
        return new SystemReadings(cpu, mem ? (int)memory.Load : null, ac && power.BatteryPercent <= 100 && power.BatteryFlag != 128 ? power.BatteryPercent : null,
            ac && power.LineStatus == 1, volume, muted, _brightness, GetMode(), Cooling.Read(), _rpm, _temp, output, memory.TotalPhysical / 1073741824.0);
    }

    // Optional existing LibreHardwareMonitor sensor provider. Never install a sensor driver here.
    private static (int? Temp, int? Rpm) ReadSensors()
    {
        int? temp = null, rpm = null;
        try
        {
            using var query = new ManagementObjectSearcher(@"root\LibreHardwareMonitor",
                "SELECT Identifier, SensorType, Value, Name FROM Sensor WHERE SensorType='Temperature' OR SensorType='Fan'");
            using var sensors = query.Get();
            foreach (ManagementObject sensor in sensors)
            {
                using (sensor)
                {
                    if (sensor["Value"] == null) continue;
                    string item = $"{sensor["Identifier"]} {sensor["Name"]}".ToLowerInvariant();
                    var value = (int)Math.Round(Convert.ToDouble(sensor["Value"]));
                    if (sensor["SensorType"]?.ToString() == "Temperature" && item.Contains("cpu") && value is >= 0 and <= 120)
                        temp = Math.Max(temp ?? 0, value);
                    if (sensor["SensorType"]?.ToString() == "Fan" && value is >= 0 and <= 12000
                        && (item.Contains("cpu") || item.Contains("deck") || item.Contains("system")))
                        rpm = Math.Max(rpm ?? 0, value);
                }
            }
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException) { }
        return (temp, rpm);
    }
}
