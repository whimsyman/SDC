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
    private readonly UsbIpConnection? _connection;
    private volatile bool _disposed;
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
        try { if (attach) _connection = UsbIpConnection.Attach(Port, 1, cancellation); }
        catch { Dispose(); throw; }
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
            Import(stream, LegacyReport.Vendor, _pad.Product, 0x0100);
            var request = new byte[48];
            stream.ReadTimeout = Timeout.Infinite;
            var response = new byte[48 + 4096];
            var discard = new byte[4096];
            Responsive.InputThread();
            try
            {
                while (!_stopped.IsCancellationRequested)
                {
                    stream.ReadExactly(request);
                    int count = Respond(request, response, stream, discard);
                    stream.Write(response, 0, count);
                }
            }
            finally { Responsive.InputThread(false); }
        }
        catch (Exception ex)
        {
            if (!_stopped.IsCancellationRequested && !_disposed)
            {
                _failure = "The local DirectInput connection closed. " + ex.Message;
                Suite.Log(_failure);
            }
        }
    }

    internal static void Import(Stream stream, ushort vendor, ushort product, ushort release, ReadOnlySpan<byte> kind = default)
    {
        var request = new byte[40];
        stream.ReadExactly(request);
        if (ReadUInt32BigEndian(request) != 0x01118003 || !request.AsSpan(8, 4).SequenceEqual("1-1\0"u8))
            throw new InvalidDataException("Invalid local USB/IP import.");
        var reply = new byte[320];
        WriteUInt32BigEndian(reply, 0x01110003);
        Encoding.ASCII.GetBytes("/sys/devices/virtual/sdc/" + BusId, reply.AsSpan(8));
        Encoding.ASCII.GetBytes(BusId, reply.AsSpan(264));
        WriteInt32BigEndian(reply.AsSpan(296), 1);
        WriteInt32BigEndian(reply.AsSpan(300), 1);
        WriteInt32BigEndian(reply.AsSpan(304), 2); // full speed
        WriteUInt16BigEndian(reply.AsSpan(308), vendor);
        WriteUInt16BigEndian(reply.AsSpan(310), product);
        WriteUInt16BigEndian(reply.AsSpan(312), release);
        kind.CopyTo(reply.AsSpan(314));
        reply[317] = reply[318] = reply[319] = 1;
        stream.Write(reply);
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
        _connection?.Dispose();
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
