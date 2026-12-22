using System.Diagnostics;
using HidSharp;

namespace Deckshift.Windows;

internal interface IDeckConnection : IDisposable
{
    bool IsDeck => true;
    HapticDevice FeedbackDevice => IsDeck ? HapticDevice.SteamDeck : HapticDevice.None;
    void BeginFeedback() { }
    void EndFeedback() { }
    DeckState Read();
    void Write(byte[] feature);
    void SendFeedback(HapticCommand command)
    {
        if (IsDeck) Write(command.DeckReport());
    }
}

internal sealed class DeckTransport(HidStream stream, int length) : IDeckConnection
{
    private readonly byte[] _buffer = new byte[length];

    public static IDeckConnection? Open()
    {
        Exception? last = null;
        foreach (var device in DeviceList.Local.GetHidDevices(DeckProtocol.ValveId, DeckProtocol.DeckId))
        {
            HidStream? current = null;
            try
            {
                int length = device.GetMaxInputReportLength();
                if (length is not (64 or 65) || device.GetMaxFeatureReportLength() != DeckProtocol.FeatureSize)
                    continue;
                current = device.Open();
                current.ReadTimeout = 200;
                current.WriteTimeout = 200;
                var transport = new DeckTransport(current, length);
                // The mouse and keyboard share the Deck's VID/PID. Validate a complete
                // controller packet before allowing any firmware feature writes.
                transport.Read();
                return transport;
            }
            catch (Exception ex)
            {
                last = ex;
                current?.Dispose();
            }
        }
        if (last != null) throw new IOException("Deck input unavailable. Close other controller tools and retry.", last);
        return null;
    }

    public DeckState Read()
    {
        long start = Stopwatch.GetTimestamp();
        do
        {
            int n = stream.Read(_buffer, 0, _buffer.Length);
            if (n == 0) throw new EndOfStreamException("The Deck controller disconnected.");
            if (DeckProtocol.TryRead(_buffer.AsSpan(0, n), out var state)) return state;
        } while (Stopwatch.GetElapsedTime(start).TotalMilliseconds < 250);
        throw new IOException("No valid Steam Deck controller reports.");
    }

    public void Write(byte[] feature) => stream.SetFeature(feature);
    public void Dispose() => stream.Dispose();
}

// SendInput produces a single down event. Repeat directions inside the app UI
// without generating repeated clicks, confirmation or key presses in games.
internal sealed class NavigationRepeat
{
    private int _key;
    private long _next;
    public void Update(ref MappedFrame frame, long now)
    {
        int key = _key != 0 && frame.Keys.Has(_key) ? _key : 0;
        for (int direction = 0x25; direction <= 0x28; direction++)
        {
            if (!frame.Keys.Has(direction)) continue;
            if (key == 0) key = direction;
            else if (key != direction) frame.Keys.Remove(direction);
        }
        // Directions already repeat here at a pace suited to menus.
        if (key != 0) frame.RepeatKeys = false;
        if (key == 0 || key != _key)
        {
            _key = key; _next = now + 520;
        }
        else if (now >= _next)
        {
            frame.Keys.Remove(key);
            _next = now + 140;
        }
    }
}

internal sealed class PanelNavigator
{
    private readonly Func<Signal,bool> _send;
    public PanelNavigator(Func<Signal,bool>? send = null) => _send = send ?? Suite.Send;
    private DeckButton _previous;
    private DeckButton _arrow;
    private readonly DirectionFilter _dpad = new();
    private long _last;
    private long _repeat;
    public void Update(in DeckState state, long now)
    {
        var mask = _dpad.Step(state.Buttons, (now - _last) / 1000f, 20, true);
        _last = now;
        var direction = mask & DirectionFilter.Mask;
        _arrow = direction == 0 ? Mapper.ArrowDirection(state.LeftStick, _arrow) : 0;
        mask |= _arrow;
        direction |= _arrow;
        var rising = mask & ~_previous;
        if ((rising & DeckButton.B) != 0) _send(Signal.PanelBack);
        else if ((rising & DeckButton.A) != 0) _send(Signal.PanelAccept);
        else if ((rising & DeckButton.R1) != 0) _send(Signal.PanelNextTab);
        else if ((rising & DeckButton.L1) != 0) _send(Signal.PanelPreviousTab);
        else if (direction != 0 && ((rising & direction) != 0 || now >= _repeat))
        {
            _send((direction & DeckButton.Up) != 0 ? Signal.PanelUp :
                (direction & DeckButton.Down) != 0 ? Signal.PanelDown :
                (direction & DeckButton.Left) != 0 ? Signal.PanelLeft : Signal.PanelRight);
            _repeat = now + ((rising & direction) != 0 ? 520 : 140);
        }
        _previous = mask;
    }
}
