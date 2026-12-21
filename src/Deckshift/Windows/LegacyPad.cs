using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using static System.Buffers.Binary.BinaryPrimitives;

namespace Deckshift.Windows;

/// <summary>One local HID gamepad, using the signed USB/IP client already supplied with Deck Manager.</summary>
internal sealed class LegacyPad : IVirtualPad
{
    private const string BusId = "1-1";
    private readonly LegacyReport _pad;
    private readonly LegacyEffects _effects = new();
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stopped = new();
    private readonly byte[] _report;
    private readonly Lock _sync = new();
    private readonly AutoResetEvent _changed = new(false);
    private readonly Task _server;
    private volatile string? _failure;
    private bool _disposed;
    public string Backend => "DirectInput · USB/IP";
    public int Motors => ReadFeedback(Environment.TickCount64).Levels.Packed;
    public GameFeedback ReadFeedback(long now)
    {
        lock (_sync) return new(_effects.Read(now, ReadUInt16LittleEndian(_report)), HapticSource.DirectInput);
    }
    public void ClearFeedback() { lock (_sync) _effects.Stop(); }
    internal int Port { get; }

    public LegacyPad(OutputKind kind, bool attach = true, CancellationToken cancellation = default)
    {
        _pad = new LegacyReport(kind);
        _report = new byte[_pad.Length];
        _pad.Encode(default, _report);
        _listener.Start(1);
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _server = Task.Run(Serve);
        try { if (attach) Attach(cancellation); }
        catch { Dispose(); throw; }
    }

    private void Attach(CancellationToken cancellation)
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "USBip");
        var exe = Path.Combine(folder, "usbip.exe");
        if (!File.Exists(exe)) throw new IOException("Install USB/IP 0.9.8.1 from Deck Manager in its default folder.");
        var command = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = folder,
            RedirectStandardOutput = true, RedirectStandardError = true,
            ArgumentList = { "--tcp-port", Port.ToString(), "attach", "-r", "127.0.0.1", "-b", BusId,
                "--once", "--terse", "--receive-mode", "low-latency" }
        };
        cancellation.ThrowIfCancellationRequested();
        using var process = Process.Start(command) ?? throw new IOException("Couldn’t start USB/IP.");
        // The signed client may pause before opening its loopback connection.
        // This runs off the input thread and can be interrupted on handoff or exit.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        try { process.WaitForExitAsync(deadline.Token).GetAwaiter().GetResult(); }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill();
            cancellation.ThrowIfCancellationRequested();
            throw new IOException("USB/IP didn’t attach in time. Reconnect in Settings.");
        }
        if (process.ExitCode != 0)
        {
            Suite.Log("Local DirectInput attach failed. " + process.StandardError.ReadToEnd());
            throw new IOException(_failure ?? "USB/IP could not attach the gamepad. Check the driver in Deck Manager.");
        }
    }

    public void Submit(in MappedFrame frame, float seconds)
    {
        if (_failure != null) throw new IOException(_failure);
        Span<byte> next = stackalloc byte[_pad.Length];
        _pad.Encode(frame, next);
        lock (_sync)
        {
            if (next.SequenceEqual(_report)) return;
            next.CopyTo(_report);
        }
        _changed.Set();
    }

    // Only accept one local import. There's no device discovery, persistent attachment or remote interface.
    private async Task Serve()
    {
        try
        {
            using var client = await _listener.AcceptTcpClientAsync(_stopped.Token).ConfigureAwait(false);
            _listener.Stop();
            using var close = _stopped.Token.Register(client.Dispose);
            client.NoDelay = true;
            using var stream = client.GetStream();
            stream.ReadTimeout = stream.WriteTimeout = 5000;
            var request = new byte[48];
            stream.ReadExactly(request, 0, 40);
            if (ReadUInt32BigEndian(request) != 0x01118003 || !request.AsSpan(8, 4).SequenceEqual("1-1\0"u8))
                throw new InvalidDataException("Invalid local USB/IP import.");
            stream.Write(ImportResponse());
            stream.ReadTimeout = Timeout.Infinite;
            var response = new byte[48 + 4096];
            var discard = new byte[4096];
            while (!_stopped.IsCancellationRequested)
            {
                stream.ReadExactly(request);
                int count = Respond(request, response, stream, discard);
                stream.Write(response, 0, count);
            }
        }
        catch (Exception ex)
        {
            if (!_stopped.IsCancellationRequested)
            {
                _failure = "The local DirectInput connection closed. " + ex.Message;
                Suite.Log(_failure);
            }
        }
    }

    private byte[] ImportResponse()
    {
        var reply = new byte[320];
        WriteUInt32BigEndian(reply, 0x01110003);
        Encoding.ASCII.GetBytes("/sys/devices/virtual/sdc/" + BusId, reply.AsSpan(8));
        Encoding.ASCII.GetBytes(BusId, reply.AsSpan(264));
        WriteInt32BigEndian(reply.AsSpan(296), 1);
        WriteInt32BigEndian(reply.AsSpan(300), 1);
        WriteInt32BigEndian(reply.AsSpan(304), 2); // full speed
        WriteUInt16BigEndian(reply.AsSpan(308), LegacyReport.Vendor);
        WriteUInt16BigEndian(reply.AsSpan(310), _pad.Product);
        WriteUInt16BigEndian(reply.AsSpan(312), 0x0100);
        reply[317] = reply[318] = reply[319] = 1;
        return reply;
    }

    // USB/IP has big-endian headers and little-endian USB setup packets.
    private int Respond(ReadOnlySpan<byte> header, Span<byte> response, Stream stream, byte[] discard)
    {
        response[..48].Clear();
        int command = ReadInt32BigEndian(header);
        header[4..8].CopyTo(response[4..]);
        if (command == 2)
        {
            // Submits are synchronous and have all been completed by the time we receive an unlink.
            WriteInt32BigEndian(response, 4);
            return 48;
        }
        int direction = ReadInt32BigEndian(header[12..]);
        int endpoint = ReadInt32BigEndian(header[16..]);
        int length = ReadInt32BigEndian(header[24..]);
        if (command != 1 || direction is < 0 or > 1 || length < 0 || length > discard.Length)
            throw new InvalidDataException("Unexpected USB/IP request.");
        if (direction == 0 && length != 0) stream.ReadExactly(discard, 0, length);
        WriteInt32BigEndian(response, 3);
        var data = response[48..];
        int size = -1;
        if (endpoint == 0)
            size = Control(header[40..], data, direction == 0 ? discard.AsSpan(0, length) : default);
        else if (endpoint == 2 && direction == 0)
            size = WriteEffect(discard.AsSpan(0, length));
        else if (endpoint == 1 && direction == 1)
        {
            // Wake on change for low latency. Pace idle reads so they can't spin a CPU core.
            _changed.WaitOne(12);
            lock (_sync)
                size = _effects.StateReport(data) ? 3 : Input(data);
        }
        if (size < 0)
        {
            WriteInt32BigEndian(response[20..], -32); // unsupported request, USB stall
            return 48;
        }
        int actual = direction == 1 ? Math.Min(length, size) : length;
        WriteInt32BigEndian(response[24..], actual);
        return direction == 1 ? 48 + actual : 48;
    }

    private int Input(Span<byte> data)
    {
        data[0] = 1;
        lock (_sync) _report.CopyTo(data[1..]);
        return _report.Length + 1;
    }

    private int WriteEffect(ReadOnlySpan<byte> report)
    {
        lock (_sync)
            if (!_effects.Write(report, Environment.TickCount64)) return -1;
        // Send the next status report without waiting for an idle input poll.
        _changed.Set();
        return 0;
    }

    private int Control(ReadOnlySpan<byte> setup, Span<byte> data, ReadOnlySpan<byte> payload)
    {
        int code = ReadUInt16BigEndian(setup);
        switch (code)
        {
            case 0x8006: case 0x8106:
                var descriptor = _pad.Descriptor(setup[3], setup[2]);
                if (descriptor.IsEmpty) return -1;
                descriptor.CopyTo(data);
                return Math.Min(descriptor.Length, ReadUInt16LittleEndian(setup[6..]));
            case 0x8000: case 0x8100: case 0x8200: data[0] = data[1] = 0; return 2;
            case 0x8008: case 0xa103: data[0] = 1; return 1;
            case 0x810a: case 0xa102: data[0] = 0; return 1;
            case 0xa101:
                lock (_sync)
                {
                    if (setup[3] == 3) return _effects.Feature(setup[2], data);
                    if (setup[2] == LegacyEffects.State) return _effects.StateReport(data, true) ? 3 : -1;
                    return Input(data);
                }
            case 0x2109: return WriteEffect(payload);
            case 0x0005: case 0x0009: case 0x010b: case 0x0201:
            case 0x210a: case 0x210b: return 0;
            default: return -1;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _stopped.Cancel();
        _listener.Stop();
        _changed.Set();
        if (_server.Wait(700))
        {
            _changed.Dispose();
            _stopped.Dispose();
        }
    }
}
