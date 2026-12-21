using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace Deckshift.Windows;

// A temporary connection belongs to one SDC server, one bus ID and one hub port.
// Closing just the server is treated as a network error by USB/IP and queues reconnects.
internal sealed class UsbIpConnection : IDisposable
{
    private static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "USBip");
    private static readonly string Client = Path.Combine(Folder, "usbip.exe");
    private const string Host = "127.0.0.1";
    // Windows can remove an Xbox USB device without a HID device-list event.
    private const int VerifyInterval = 12000;
    private readonly string _service, _bus;
    private byte _hub;
    private readonly object _gate = new();
    private Timer? _verify;
    private int _checking;
    private bool _suspect;
    private volatile bool _lost;
    internal static bool Available => File.Exists(Client) &&
        Version.TryParse(FileVersionInfo.GetVersionInfo(Client).FileVersion, out var version) &&
        version >= new Version(0, 9, 8, 1);
    internal int Port { get; }

    // VIIPER's C API needs an explicit address to let the CLI manage this port.
    // NewUSBServer must bind successfully before issuing any attach command.
    internal static ushort SelectLoopbackPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return checked((ushort)((IPEndPoint)listener.LocalEndpoint).Port);
    }

    private UsbIpConnection(int port, uint bus)
    {
        if (port is < 1024 or > 65535 || bus == 0) throw new ArgumentOutOfRangeException();
        Port = port;
        _service = port.ToString(CultureInfo.InvariantCulture);
        _bus = FormattableString.Invariant($"{bus}-1");
    }

    public static UsbIpConnection Attach(int port, uint bus, CancellationToken cancellation)
    {
        if (!Available) throw new IOException("Install USB/IP 0.9.8.1 from Deck Manager in its default folder.");
        var connection = new UsbIpConnection(port, bus);
        string output = Run(45000, cancellation, "--tcp-port", connection._service, "attach", "-r", Host,
            "-b", connection._bus, "--once", "--terse", "--receive-mode", "low-latency");
        if (!byte.TryParse(output.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out connection._hub) || connection._hub == 0)
            throw new IOException("USB/IP returned an invalid port. Check the driver version in Deck Manager.");
        // The native device accepts state updates even after Windows has removed
        // its USB port. Verify the specific session following enumeration/removal
        // and infrequently thereafter. Never launch the CLI on the input thread.
        connection._verify = new Timer(connection.Inspect, null, 2400, VerifyInterval);
        HidSharp.DeviceList.Local.Changed += connection.DevicesChanged;
        return connection;
    }

    private void DevicesChanged(object? sender, EventArgs args)
    {
        lock (_gate) _verify?.Change(1000, VerifyInterval);
    }

    public void Check()
    {
        if (_lost) throw new IOException("Windows disconnected SDC’s virtual controller. Reconnecting…");
    }

    private void Inspect(object? _)
    {
        if (Interlocked.Exchange(ref _checking, 1) != 0) return;
        try
        {
            byte hub = _hub;
            if (hub == 0 || _lost) return;
            string listing = Run(2500, default, "port");
            if (Matches(listing, hub, Port, _bus)) { _suspect = false; return; }
            if (_suspect) _lost = true;
            else
            {
                _suspect = true;
                lock (_gate) _verify?.Change(750, VerifyInterval);
            }
        }
        catch (Exception) { /* A failed status query alone is not evidence of removal. */ }
        finally { Volatile.Write(ref _checking, 0); }
    }

    private static string Run(int milliseconds, CancellationToken cancellation, params string[] args)
    {
        var command = new ProcessStartInfo(Client)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Folder,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (string arg in args) command.ArgumentList.Add(arg);
        cancellation.ThrowIfCancellationRequested();
        using var process = Process.Start(command) ?? throw new IOException("Couldn’t start USB/IP.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(milliseconds);
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        try { process.WaitForExitAsync(deadline.Token).GetAwaiter().GetResult(); }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill();
            cancellation.ThrowIfCancellationRequested();
            throw new IOException("USB/IP timed out. Reconnect in Settings.");
        }
        if (process.ExitCode != 0)
        {
            Suite.Log("USB/IP client. " + errors.GetAwaiter().GetResult().Trim());
            throw new IOException("Check the USB/IP driver in Deck Manager.");
        }
        return output.GetAwaiter().GetResult();
    }

    internal static bool Matches(string listing, byte hub, int port, string bus)
    {
        bool found = false;
        string header = FormattableString.Invariant($"Port {hub:00}: ");
        string endpoint = FormattableString.Invariant($"-> usbip://{Host}:{port}/{bus}");
        foreach (var line in listing.AsSpan().EnumerateLines())
        {
            var text = line.Trim();
            if (text.StartsWith("Port ", StringComparison.Ordinal)) found = text.StartsWith(header, StringComparison.Ordinal);
            if (found && text.SequenceEqual(endpoint)) return true;
        }
        return false;
    }

    public void Dispose()
    {
        HidSharp.DeviceList.Local.Changed -= DevicesChanged;
        lock (_gate) { _verify?.Dispose(); _verify = null; }
        byte hub = _hub;
        _hub = 0;
        if (hub == 0) return;
        try
        {
            // Keep the loopback server alive while checking the exact mapping. A hub
            // number can be reused by another application after a manual disconnect.
            string number = hub.ToString(CultureInfo.InvariantCulture);
            string listing = Run(2000, default, "port", number);
            if (Matches(listing, hub, Port, _bus))
            {
                Run(10000, default, "detach", "--port", number);
                return;
            }
        }
        catch (Exception ex) { Suite.Log("USB/IP release. " + ex.Message); }

        // A lost transport can already have disappeared from the port list.
        // Only cancel retries for our specific loopback endpoint.
        try { Run(2000, default, "--tcp-port", _service, "attach", "-r", Host, "-b", _bus, "--stop"); }
        catch (Exception ex) { Suite.Log("USB/IP retry cleanup. " + ex.Message); }
    }
}
