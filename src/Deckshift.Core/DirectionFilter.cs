namespace Deckshift.Core;

// Never delay a leading edge. Bridge the short, fully neutral gaps a worn
// membrane or USB adapter can produce, without delaying a change of direction.
public sealed class DirectionFilter
{
    public const DeckButton Mask = DeckButton.Left | DeckButton.Right | DeckButton.Up | DeckButton.Down;
    private DeckButton _held;
    private float _neutralMs;
    public bool Rejoined { get; private set; }

    public DeckButton Step(DeckButton buttons, float seconds, int releaseMs, bool fourWay)
    {
        Rejoined = false;
        var raw = buttons & Mask;
        if (seconds > .055f) { _neutralMs = 0; _held = 0; }
        if (releaseMs == 0) _neutralMs = 0;
        if (raw == 0)
        {
            _neutralMs += seconds * 1000;
            if (_neutralMs + .001f >= releaseMs || seconds > .055f) _held = 0;
        }
        else
        {
            Rejoined = _neutralMs > 0 && (_held & raw) != 0 && seconds <= .055f;
            _neutralMs = 0;
            if (fourWay)
            {
                if ((raw & _held) == 0) _held = First(raw);
            }
            else _held = raw;
        }
        return (buttons & ~Mask) | _held;
    }

    public static DeckButton First(DeckButton directions) =>
        (directions & DeckButton.Up) != 0 ? DeckButton.Up :
        (directions & DeckButton.Down) != 0 ? DeckButton.Down :
        (directions & DeckButton.Left) != 0 ? DeckButton.Left : directions & DeckButton.Right;
}

// Filter independent physical contacts before mapping. Touch, analog triggers
// and pressure clicks have their own handling and must never inherit a hold.
public sealed class ButtonFilter
{
    public const DeckButton Face = DeckButton.A | DeckButton.B | DeckButton.X | DeckButton.Y;
    public const DeckButton Mask = Face | DeckButton.L1 | DeckButton.R1 | DeckButton.L3 | DeckButton.R3 |
        DeckButton.L4 | DeckButton.R4 | DeckButton.L5 | DeckButton.R5 | DeckButton.Menu | DeckButton.View |
        DeckButton.QuickAccess | DeckButton.Steam;
    private readonly float[] _released = new float[64];
    private DeckButton _held, _lastDirections;
    public int Rejoined { get; private set; }

    public DeckButton Step(DeckButton raw, float seconds, int releaseMs)
    {
        Rejoined = 0;
        if (releaseMs == 0 || seconds > .055f)
        {
            Reset();
            return raw;
        }
        // Do not invent a chord when the player rolls directly from one key to another.
        bool next = (raw & (Mask | DirectionFilter.Mask) & ~(_held | _lastDirections)) != 0;
        _lastDirections = raw & DirectionFilter.Mask;
        ulong pending = (ulong)_held;
        while (pending != 0)
        {
            int index = System.Numerics.BitOperations.TrailingZeroCount(pending);
            pending &= pending - 1;
            var key = (DeckButton)(1UL << index);
            if ((raw & key) != 0)
            {
                if (_released[index] > 0) Rejoined++;
                _released[index] = 0;
            }
            else
            {
                _released[index] += seconds * 1000;
                if (!next && _released[index] + .001f < releaseMs) raw |= key;
                else _released[index] = 0;
            }
        }
        _held = raw & Mask;
        return raw;
    }

    public void Reset()
    {
        Array.Clear(_released);
        _held = _lastDirections = 0;
        Rejoined = 0;
    }
}
