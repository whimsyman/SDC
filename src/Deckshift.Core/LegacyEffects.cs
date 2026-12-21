using static System.Buffers.Binary.BinaryPrimitives;

namespace Deckshift.Core;

// Device-managed USB PID effects for the two legacy pads. Access is serialized by LegacyPad.
// Translate force amplitude, timing and direction to two motors rather than steering torque.
public sealed class LegacyEffects
{
    public const byte Capacity = 16, State = 2, Effect = 0x11, Envelope = 0x12, Periodic = 0x14, Constant = 0x15,
        Ramp = 0x16, Operation = 0x1a, Free = 0x1b, Control = 0x1c, Gain = 0x1d, Create = 0x30, Load = 0x31, Pool = 0x32;
    private const int SlotBytes = 128;
    private sealed class Slot
    {
        public int Type, Duration = 65535, Gain = 255, Delay, Angle, Axes, Trigger, Repeat, Sample;
        public int Magnitude, Offset, Phase, Period, End, Attack, AttackTime, Fade, FadeTime;
        public bool Playing, Armed;
        public int Loops;
        public long Started, LastTrigger, Updated;
    }
    private readonly Slot?[] _slots = new Slot?[Capacity + 1];
    private byte _loaded, _result = 3, _stateId;
    private bool _enabled = true, _paused, _changed;
    private int _gain = 255, _buttons;
    private long _pauseTime;

    public int Feature(byte id, Span<byte> data)
    {
        if (data.Length < 5) return -1;
        data[0] = id;
        if (id == Pool)
        {
            WriteUInt16LittleEndian(data[1..], Capacity * SlotBytes);
            data[3] = Capacity;
            data[4] = 1; // managed by the device
        }
        else if (id == Load)
        {
            data[1] = _loaded;
            data[2] = _result;
            int available = 0;
            for (int i = 1; i <= Capacity; i++) if (_slots[i] == null) available += SlotBytes;
            WriteUInt16LittleEndian(data[3..], (ushort)available);
        }
        else return -1;
        return 5;
    }

    public bool StateReport(Span<byte> data, bool force = false)
    {
        if (!force && !_changed || data.Length < 3) return false;
        _changed = false;
        data[0] = State;
        // The virtual pad has power and both switches on. DirectInput treats a
        // cleared user switch as feedback being unavailable even with motors enabled.
        data[1] = (byte)(0x1c | (_enabled ? 2 : 0) | (_paused ? 1 : 0));
        data[2] = (byte)((_stateId << 1) | (_slots[_stateId]?.Playing == true ? 1 : 0));
        return true;
    }

    private void Changed(byte id)
    {
        _changed = true;
        _stateId = id;
    }

    public void Stop()
    {
        foreach (var slot in _slots)
            if (slot != null) slot.Playing = slot.Armed = false;
        Changed(0);
    }

    public bool Write(ReadOnlySpan<byte> report, long now)
    {
        if (report.Length < 2) return false;
        byte id = report[1];
        switch (report[0])
        {
            case Create:
                _loaded = 0;
                _result = 3;
                if (id is < 1 or > 7) return true;
                for (byte i = 1; i <= Capacity; i++)
                {
                    if (_slots[i] != null) continue;
                    _slots[i] = new Slot { Type = id };
                    _loaded = i;
                    _result = 1;
                    return true;
                }
                _result = 2;
                return true;
            case Gain:
                _gain = id;
                return true;
            case Control:
                switch (id)
                {
                    case 1: _enabled = true; break;
                    case 2: _enabled = false; Stop(); break;
                    case 3: Stop(); break;
                    case 4:
                        Stop(); Array.Clear(_slots);
                        _enabled = true; _paused = false; _gain = 255; _loaded = 0; _result = 3;
                        break;
                    case 5: if (!_paused) _pauseTime = now;
                        _paused = true;
                        break;
                    case 6:
                        if (_paused)
                            foreach (var item in _slots)
                                if (item != null)
                                {
                                    item.Started += now - _pauseTime;
                                    item.LastTrigger += now - _pauseTime;
                                    item.Updated += now - _pauseTime;
                                }
                        _paused = false;
                        break;
                    default: return false;
                }
                Changed(0);
                return true;
        }
        if (id is 0 or > Capacity) return false;
        var slot = _slots[id];
        if (slot == null) return false;
        switch (report[0])
        {
            case Effect when report.Length >= 18:
                if (report[2] is < 1 or > 7) return false;
                slot.Type = report[2];
                slot.Duration = ReadUInt16LittleEndian(report[3..]);
                slot.Repeat = ReadUInt16LittleEndian(report[5..]);
                slot.Sample = ReadUInt16LittleEndian(report[7..]);
                slot.Gain = report[9];
                slot.Trigger = report[10] is >= 1 and <= 13 ? report[10] : 0;
                slot.Axes = report[11] & 7;
                slot.Angle = ReadUInt16LittleEndian(report[12..]);
                slot.Delay = ReadUInt16LittleEndian(report[16..]);
                break;
            case Constant when report.Length >= 4:
                slot.Magnitude = ReadInt16LittleEndian(report[2..]);
                break;
            case Ramp when report.Length >= 6:
                slot.Magnitude = ReadInt16LittleEndian(report[2..]);
                slot.End = ReadInt16LittleEndian(report[4..]);
                break;
            case Periodic when report.Length >= 10:
                slot.Magnitude = ReadUInt16LittleEndian(report[2..]);
                slot.Offset = ReadInt16LittleEndian(report[4..]);
                slot.Phase = ReadUInt16LittleEndian(report[6..]);
                slot.Period = ReadUInt16LittleEndian(report[8..]);
                break;
            case Envelope when report.Length >= 10:
                slot.Attack = ReadUInt16LittleEndian(report[2..]);
                slot.Fade = ReadUInt16LittleEndian(report[4..]);
                slot.AttackTime = ReadUInt16LittleEndian(report[6..]);
                slot.FadeTime = ReadUInt16LittleEndian(report[8..]);
                break;
            case Operation when report.Length >= 4:
                if (report[2] == 2) Stop();
                if (report[2] is 1 or 2)
                {
                    slot.Loops = report[3];
                    slot.Started = (_paused ? _pauseTime : now) + slot.Delay;
                    slot.Armed = slot.Trigger != 0;
                    slot.Playing = !slot.Armed;
                }
                else if (report[2] == 3) slot.Playing = slot.Armed = false;
                else return false;
                Changed(id);
                break;
            case Free:
                _slots[id] = null;
                Changed(id);
                break;
            default: return false;
        }
        slot.Updated = _paused ? _pauseTime : now;
        return true;
    }

    public MotorLevels Read(long now, int buttons = 0)
    {
        if (_paused || !_enabled) return default;
        float left = 0, right = 0;
        for (byte id = 1; id <= Capacity; id++)
        {
            if (_slots[id] is not { } s) continue;
            if (s.Armed && s.Trigger != 0)
            {
                int bit = 1 << (s.Trigger - 1);
                if ((buttons & bit) != 0 && ((_buttons & bit) == 0 || s.Repeat > 0 && now - s.LastTrigger >= s.Repeat))
                {
                    s.Updated = s.LastTrigger = now;
                    s.Started = now + s.Delay;
                    s.Playing = true;
                    Changed(id);
                }
            }
            if (!s.Playing || now < s.Started) continue;
            long elapsed = now - s.Started;
            bool infinite = s.Duration == 65535;
            bool abandoned = (infinite || s.Loops is 0 or 255) && now - Math.Max(s.Updated, s.Started) >= 12000;
            if (abandoned || !infinite && (s.Duration == 0 || s.Loops is > 0 and < 255 && elapsed >= (long)s.Duration * s.Loops))
            {
                s.Playing = false;
                Changed(id);
                continue;
            }
            long t = infinite ? elapsed : elapsed % s.Duration;
            if (s.Sample > 1) t -= t % s.Sample;
            float value = Magnitude(s, t);
            if (t < s.AttackTime) value = float.Lerp(s.Attack, value, t / (float)s.AttackTime);
            if (!infinite && s.Duration - t < s.FadeTime) value = float.Lerp(s.Fade, value, (s.Duration - t) / (float)s.FadeTime);
            float level = Math.Clamp(value / 10000, 0, 1) * s.Gain / 255f;
            // A horizontal force is biased to the matching grip. Vertical forces use both.
            float pan = (s.Axes & 4) != 0 ? MathF.Sin(s.Angle * (MathF.PI / 1800)) : 0;
            if (s.Magnitude < 0) pan = -pan;
            left += level * Math.Min(1, 1 - pan);
            right += level * Math.Min(1, 1 + pan);
        }
        _buttons = buttons;
        return new((byte)MathF.Round(_gain * Math.Min(1, left)), (byte)MathF.Round(_gain * Math.Min(1, right)));
    }

    private static float Magnitude(Slot s, long time)
    {
        if (s.Type == 1) return Math.Abs(s.Magnitude);
        if (s.Type == 2) return MathF.Abs(float.Lerp(s.Magnitude, s.End, time / (float)Math.Max(1, s.Duration)));
        // Fast vibration is represented by the motors' own carrier. Sampling a high frequency
        // waveform directly at the firmware write rate can alias the entire effect to zero.
        if (s.Period < 100) return Math.Abs(s.Offset) + s.Magnitude;
        float phase = (time % s.Period / (float)s.Period + s.Phase / 3600f) % 1;
        float wave = s.Type switch
        {
            3 => phase < .5f ? 1 : -1,
            4 => MathF.Sin(phase * MathF.Tau),
            5 => 1 - 4 * MathF.Abs(phase - .5f),
            6 => 2 * phase - 1,
            _ => 1 - 2 * phase
        };
        return MathF.Abs(s.Offset + wave * s.Magnitude);
    }
}
