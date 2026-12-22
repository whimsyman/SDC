using System.Net;
using System.Net.Sockets;
using HidSharp;
using static System.Buffers.Binary.BinaryPrimitives;

namespace Deckshift.Windows;

/// <summary>One local Xbox One controller. Windows runs it with the XInput driver it already has.</summary>
internal sealed class XboxOnePad : IVirtualPad
{
    private const int ReadyTimeout = 9000;
    private static readonly ulong Serial = (ulong)Random.Shared.NextInt64(1, 1L << 47);
    private readonly byte[] _report = new byte[XboxOneProtocol.ReportLength];
    private readonly GameMotors _motors = new();
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stopped = new();
    private readonly AutoResetEvent _changed = new(false);
    private readonly Lock _sync = new();
    // Reads that Windows has open. Like real USB, they stay open until there is something to say.
    private readonly List<(byte[] Id, int Length)> _reads = [];
    private readonly Task _server;
    private readonly UsbIpConnection? _connection;
    private volatile string? _failure;
    private volatile bool _disposed;
    // A new read gets the current state once, so a game that has just started knows it.
    private bool _dirty = true;

    public string Backend => "Xbox One · USB/IP";
    public int Motors => ReadFeedback(Environment.TickCount64).Levels.Packed;
    public GameFeedback ReadFeedback(long now) => _motors.Read(now);
    public void ClearFeedback() => _motors.Clear();
    internal int Port { get; }

    public XboxOnePad(bool attach = true, CancellationToken cancellation = default)
    {
        XboxOneProtocol.Encode(default, _report);
        _listener.Start(1);
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _server = Task.Run(Serve);
        if (!attach) return;
        try
        {
            int before = Shown();
            _connection = UsbIpConnection.Attach(Port, 1, cancellation);
            // Being connected isn't enough. Only a controller that Windows lists can be used by games.
            var time = System.Diagnostics.Stopwatch.StartNew();
            while (Shown() <= before)
            {
                if (_failure != null) throw new IOException(_failure);
                if (time.ElapsedMilliseconds > ReadyTimeout) throw new IOException("Windows didn’t show the Xbox One controller to games.");
                if (cancellation.WaitHandle.WaitOne(60)) throw new OperationCanceledException(cancellation);
            }
        }
        catch { Dispose(); throw; }
    }

    // A real Xbox One controller on Bluetooth has the same numbers, but a different path.
    internal static bool IsOwn(HidDevice device) => device.VendorID == XboxOneProtocol.Vendor && device.ProductID == XboxOneProtocol.Product &&
        device.DevicePath.Contains($"vid_{XboxOneProtocol.Vendor:x4}&pid_{XboxOneProtocol.Product:x4}", StringComparison.OrdinalIgnoreCase);
    internal static int Shown() => DeviceList.Local.GetHidDevices(XboxOneProtocol.Vendor, XboxOneProtocol.Product).Count(IsOwn);

    public void Submit(in MappedFrame frame, float seconds)
    {
        if (_failure != null) throw new IOException(_failure);
        _connection?.Check();
        Span<byte> next = stackalloc byte[XboxOneProtocol.ReportLength];
        XboxOneProtocol.Encode(XboxReport.From(frame), next);
        lock (_sync)
        {
            if (next.SequenceEqual(_report)) return;
            next.CopyTo(_report);
            _dirty = true;
        }
        _changed.Set();
    }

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
            LegacyPad.Import(stream, XboxOneProtocol.Vendor, XboxOneProtocol.Product, XboxOneProtocol.Release, XboxOneProtocol.Device.AsSpan(4, 3));
            stream.ReadTimeout = Timeout.Infinite;
            var sender = Task.Factory.StartNew(() => Send(stream), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            Responsive.InputThread();
            try { Receive(stream); }
            finally
            {
                Responsive.InputThread(false);
                _stopped.Cancel();
                _changed.Set();
                await sender.ConfigureAwait(false);
            }
        }
        catch (Exception ex) { Fail(ex); }
    }

    private void Fail(Exception ex)
    {
        if (_disposed || _failure != null) return;
        _failure = "The local Xbox One connection closed. " + ex.Message;
        Suite.Log(_failure);
    }

    private void Send(NetworkStream stream)
    {
        Responsive.InputThread();
        try
        {
            while (!_stopped.IsCancellationRequested)
            {
                _changed.WaitOne(50);
                lock (_sync)
                    if (_reads.Count > 0 && _dirty)
                    {
                        _dirty = false;
                        var (id, length) = _reads[0];
                        _reads.RemoveAt(0);
                        Reply(stream, id, _report.AsSpan(0, Math.Min(length, _report.Length)));
                    }
            }
        }
        catch (Exception ex) { if (!_stopped.IsCancellationRequested) { Fail(ex); _stopped.Cancel(); } }
    }

    private void Receive(NetworkStream stream)
    {
        var header = new byte[48];
        var data = new byte[4096];
        while (!_stopped.IsCancellationRequested)
        {
            stream.ReadExactly(header);
            var id = header.AsSpan(4, 4).ToArray();
            int command = ReadInt32BigEndian(header);
            if (command == 2) { Cancel(stream, id, header.AsSpan(20, 4)); continue; }
            int direction = ReadInt32BigEndian(header.AsSpan(12)), endpoint = ReadInt32BigEndian(header.AsSpan(16)), length = ReadInt32BigEndian(header.AsSpan(24));
            if (command != 1 || direction is < 0 or > 1 || length < 0 || length > data.Length) throw new InvalidDataException("Unexpected USB/IP request.");
            if (direction == 0 && length != 0) stream.ReadExactly(data, 0, length);
            lock (_sync)
            {
                if (endpoint == 0)
                {
                    var answer = Control(header.AsSpan(40, 8));
                    if (answer == null) Reply(stream, id, default, -32);
                    else if (direction == 1) Reply(stream, id, answer.AsSpan(0, Math.Min(length, answer.Length)));
                    else Reply(stream, id, default, 0, length);
                }
                else if (endpoint == 1 && direction == 1)
                {
                    if (_reads.Count < 64) _reads.Add((id, length));
                    else Reply(stream, id, default, -32);
                }
                else if (endpoint == 1)
                {
                    if (XboxOneProtocol.Vibration(data.AsSpan(0, length), out var motors)) _motors.Xbox(motors.Left, motors.Right, Environment.TickCount64);
                    Reply(stream, id, default, 0, length);
                }
                else Reply(stream, id, default, -32);
            }
            _changed.Set();
        }
    }

    private void Cancel(NetworkStream stream, byte[] id, ReadOnlySpan<byte> target)
    {
        lock (_sync)
        {
            int found = -1;
            for (int i = 0; i < _reads.Count && found < 0; i++) if (target.SequenceEqual(_reads[i].Id)) found = i;
            if (found >= 0) _reads.RemoveAt(found);
            var reply = new byte[48];
            WriteInt32BigEndian(reply, 4);
            id.CopyTo(reply, 4);
            WriteInt32BigEndian(reply.AsSpan(20), found >= 0 ? -104 : 0);
            stream.Write(reply);
        }
    }

    // Always called while holding the lock, so two replies can't mix.
    private static void Reply(NetworkStream stream, byte[] id, ReadOnlySpan<byte> data, int status = 0, int written = -1)
    {
        var reply = new byte[48 + data.Length];
        WriteInt32BigEndian(reply, 3);
        id.CopyTo(reply, 4);
        WriteInt32BigEndian(reply.AsSpan(20), status);
        WriteInt32BigEndian(reply.AsSpan(24), written >= 0 ? written : data.Length);
        data.CopyTo(reply.AsSpan(48));
        stream.Write(reply);
    }

    private static byte[]? Control(ReadOnlySpan<byte> setup)
    {
        int length = ReadUInt16LittleEndian(setup[6..]);
        byte[]? answer = ReadUInt16BigEndian(setup) switch
        {
            0x8006 => XboxOneProtocol.Descriptor(setup[3], setup[2], Serial),
            0xc000 | XboxOneProtocol.VendorCode when setup[4] == 4 => XboxOneProtocol.Compatible,
            0x8000 or 0x8100 or 0x8200 => [0, 0],
            0x8008 => [1], 0x810a => [0],
            0x0005 or 0x0009 or 0x010b or 0x0100 or 0x0201 or 0x0003 or 0x0203 => [],
            _ => null
        };
        if (answer is { Length: 0 } && (setup[0] & 0x80) != 0) return null;
        return answer is { } full && full.Length > length ? full[..length] : answer;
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
