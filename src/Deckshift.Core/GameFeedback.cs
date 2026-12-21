using System.Buffers.Binary;

namespace Deckshift.Core;

public readonly record struct MotorLevels(byte Left, byte Right)
{
    public bool Active => Left != 0 || Right != 0;
    public int Packed => Left | (Right << 8);
    public static MotorLevels From(int value) => new((byte)value, (byte)(value >> 8));
    public static MotorLevels Max(MotorLevels a, MotorLevels b) => new(Math.Max(a.Left, b.Left), Math.Max(a.Right, b.Right));
}

public enum HapticSource { Idle, Game, DualSense, DirectInput, PadClick, Scroll, Trigger, Button, Texture, Test }
public readonly record struct GameFeedback(MotorLevels Levels, HapticSource Source = HapticSource.Game);

// Native callbacks can arrive on separate threads. Store the level and timestamp in a single
// atomic word per lane. No device I/O, blocking calls or retained audio buffers on callbacks.
public sealed class GameMotors
{
    private long _rumble, _leftCoil, _rightCoil, _xboxPulse;
    private const int XboxPulseMs = 40;
    private const int SafetyMs = 12000;
    private const int ReleaseMs = 75;
    private static long Encode(MotorLevels value, long now) => (now << 16) | (uint)value.Packed;
    private static MotorLevels Levels(long entry) => MotorLevels.From((int)entry);
    private static long Age(long entry, long now) => Math.Max(0, now - (entry >> 16));

    public void Clear()
    {
        Interlocked.Exchange(ref _xboxPulse, 0);
        Interlocked.Exchange(ref _rumble, 0);
        Interlocked.Exchange(ref _leftCoil, 0);
        Interlocked.Exchange(ref _rightCoil, 0);
    }

    public void Set(byte left, byte right, long now) =>
        Interlocked.Exchange(ref _rumble, Encode(new(left, right), now));

    // XInput can send a zero immediately after a short effect, before the Deck's
    // next input report. Retain the latest nonzero pair for one brief pulse.
    // Further stops do not renew it. A new effect replaces both sides at once.
    public void Xbox(byte left, byte right, long now)
    {
        if ((left | right) != 0)
            Interlocked.Exchange(ref _xboxPulse, Encode(new(left, right), now));
        Set(left, right, now);
    }

    public void DualSense(byte flags0, byte flags3, byte large, byte small, long now)
    {
        // A light, mic or adaptive trigger update must not erase a motor command.
        if ((flags0 & 1) != 0 || (flags3 & 4) != 0) Set(large, small, now);
        else if ((flags0 & 2) != 0) Set(0, 0, now);
    }

    // VIIPER's dedicated haptics lane is interleaved, signed 16-bit stereo, 48 kHz.
    // Only the two voice coils reach us. Estimate each motor's envelope independently.
    public void VoiceCoils(ReadOnlySpan<byte> pcm, long now)
    {
        if (pcm.IsEmpty || pcm.Length > 392 || pcm.Length % 4 != 0) return;
        long left = 0, right = 0;
        for (int i = 0; i < pcm.Length; i += 4)
        {
            int l = BinaryPrimitives.ReadInt16LittleEndian(pcm[i..]);
            int r = BinaryPrimitives.ReadInt16LittleEndian(pcm[(i + 2)..]);
            left += l * l;
            right += r * r;
        }
        int count = pcm.Length / 4;
        byte Magnitude(long sum)
        {
            double rms = Math.Sqrt(sum / count);
            return rms < 48 ? (byte)0 : (byte)Math.Min(255, Math.Round(rms / 65));
        }
        var levels = new MotorLevels(Magnitude(left), Magnitude(right));
        if (!levels.Active) return;
        // Capture peaks narrower than one Deck input interval. Never prop up the opposite
        // side indefinitely with new samples. Each channel has its own release clock.
        Peak(ref _leftCoil, levels.Left, now);
        Peak(ref _rightCoil, levels.Right, now);
    }

    private static void Peak(ref long lane, byte level, long now)
    {
        if (level == 0) return;
        long prior = Interlocked.Read(ref lane);
        if (level >= Envelope(prior, now))
            Interlocked.Exchange(ref lane, Encode(new(level, 0), now));
    }

    private static byte Envelope(long entry, long now) =>
        (byte)(Levels(entry).Left * Math.Clamp((ReleaseMs - Age(entry, now)) / 50f, 0, 1));

    public GameFeedback Read(long now)
    {
        long rumble = Interlocked.Read(ref _rumble);
        var motors = Age(rumble, now) < SafetyMs ? Levels(rumble) : default;
        if (!motors.Active)
        {
            long last = Interlocked.Read(ref _xboxPulse);
            if (Age(last, now) < XboxPulseMs) motors = Levels(last);
        }
        var voice = new MotorLevels(Envelope(Interlocked.Read(ref _leftCoil), now),
            Envelope(Interlocked.Read(ref _rightCoil), now));
        return new(MotorLevels.Max(motors, voice), voice.Active ? HapticSource.DualSense : HapticSource.Game);
    }
}
