using System.Numerics;

namespace Deckshift.Core;

public enum HapticSide { Left, Right, Both }
public enum HapticDevice { None, SteamDeck, DualShock3, DirectInput }
public enum ButtonFeedback { Off, Auto, Always }
public enum HapticPreset { DeckTouch, Balanced, GameOnly }
public enum FeedbackWrite { None, Rumble, Pulse }

public sealed class HapticSettings
{
    public int Left { get; set; } = 100;
    public int Right { get; set; } = 100;
    public int Game { get; set; } = 100;
    public int Touch { get; set; } = 80;
    public ButtonFeedback Buttons { get; set; } = ButtonFeedback.Auto;
    public bool TriggerClicks { get; set; } = true;
    public bool PadClicks { get; set; } = true;
    public bool ScrollTicks { get; set; } = true;
    public bool PadTexture { get; set; }
    public bool PointerTicks { get; set; } = true;
    public bool MotorTaps { get; set; }
    public bool PulseRumble { get; set; }
    public bool BoostQuiet { get; set; } = true;

    // Keep master, actuator balance, driver workarounds and game mix intact.
    public void Apply(HapticPreset preset)
    {
        Buttons = preset == HapticPreset.Balanced ? ButtonFeedback.Auto : ButtonFeedback.Off;
        Touch = preset == HapticPreset.DeckTouch ? 58 : 80;
        TriggerClicks = preset == HapticPreset.Balanced;
        ScrollTicks = PadClicks = PointerTicks = preset != HapticPreset.GameOnly;
        PadTexture = preset == HapticPreset.DeckTouch;
        BoostQuiet = preset == HapticPreset.Balanced;
    }

    public void Validate()
    {
        Left = Math.Clamp(Left, 0, 100);
        Right = Math.Clamp(Right, 0, 100);
        Game = Math.Clamp(Game, 0, 100);
        Touch = Math.Clamp(Touch, 0, 100);
        if (!Enum.IsDefined(Buttons)) Buttons = ButtonFeedback.Auto;
    }
}

public readonly record struct HapticCommand(FeedbackWrite Write, MotorLevels Levels, HapticSource Source = HapticSource.Idle)
{
    public bool Tick => Source is HapticSource.Scroll or HapticSource.Texture or HapticSource.Button;

    public byte[] DeckReport()
    {
        if (Write == FeedbackWrite.Rumble)
            return DeckProtocol.Rumble((ushort)(Levels.Left * 257), (ushort)(Levels.Right * 257));
        if (Write != FeedbackWrite.Pulse || !Levels.Active) throw new InvalidOperationException("No feedback requested.");
        var side = Levels.Left == 0 ? HapticSide.Right : Levels.Right == 0 ? HapticSide.Left : HapticSide.Both;
        return DeckProtocol.Pulse(side, Math.Max(Levels.Left, Levels.Right), Tick,
            Source is HapticSource.Game or HapticSource.DirectInput or HapticSource.DualSense or HapticSource.Test);
    }
}

public readonly record struct HapticStatus(HapticDevice Device, MotorLevels Game, MotorLevels Sent,
    HapticSource Source, string? Error = null);

// One mixer per claimed input. Native, finite trackpad pulses do not need a release report.
// Continuous motors are coalesced at 20 Hz, including game output and the motor tap fallback.
public sealed class HapticMixer
{
    private const DeckButton LeftKeys = DeckButton.Up | DeckButton.Down | DeckButton.Left | DeckButton.Right |
        DeckButton.L1 | DeckButton.L3 | DeckButton.L4 | DeckButton.L5 | DeckButton.View | DeckButton.Steam;
    private const DeckButton RightKeys = DeckButton.A | DeckButton.B | DeckButton.X | DeckButton.Y | DeckButton.R1 |
        DeckButton.R3 | DeckButton.R4 | DeckButton.R5 | DeckButton.Menu | DeckButton.QuickAccess;

    private DeckButton _held;
    private Vector2 _leftAnchor, _rightAnchor;
    private MotorLevels _motors, _tap, _test, _display;
    private HapticSource _tapSource, _displaySource;
    private long _lastWrite, _tapUntil, _testUntil, _displayUntil, _quietAfter, _nextTick;
    private long _nextBurst;
    public HapticStatus Status { get; private set; }
    public bool PreferMotorTaps { get; set; }
    public bool PreferPulseRumble { get; set; }

    public void Test(HapticSide side, long now)
    {
        _test = new(side == HapticSide.Right ? (byte)0 : (byte)220, side == HapticSide.Left ? (byte)0 : (byte)220);
        _testUntil = now + 320;
    }

    public void Cancel()
    {
        // Keep _motors so the next update can explicitly stop either motor.
        _testUntil = _tapUntil = _displayUntil = _quietAfter = _nextTick = _nextBurst = 0;
    }

    public HapticCommand Step(HapticDevice device, Profile p, GameFeedback game, in DeckState input,
        in MappedFrame mapped, long now, bool allowLocal = true)
    {
        var settings = p.Haptics;
        var pointer = mapped.Pointer;
        // Moving the mouse ticks like the Deck's own mouse. Other swipes tick only when asked to.
        bool Ticks(bool moved, PointerSource pad) => moved && (settings.PadTexture || settings.PointerTicks && pointer == pad);
        var active = Tuning.WithThresholds(input, p, _held);
        var rising = active & ~_held | mapped.Tap;
        bool textureL = Moved(active, DeckButton.LeftPadTouch, input.LeftPad, ref _leftAnchor) &&
            (mapped.Pointer == PointerSource.LeftPad || p.EffectivePad(true) != PadMode.Off);
        bool textureR = Moved(active, DeckButton.RightPadTouch, input.RightPad, ref _rightAnchor) &&
            (mapped.Pointer == PointerSource.RightPad || p.EffectivePad(false) != PadMode.Off);
        _held = active;

        var levels = default(MotorLevels);
        var source = HapticSource.Idle;
        bool pulse = false;
        if (device != HapticDevice.None && p.Rumble > 0)
        {
            if (now < _testUntil)
            {
                levels = Scale(_test, p, 100);
                source = HapticSource.Test;
            }
            else if (game.Levels.Active && settings.Game > 0)
            {
                _quietAfter = now + 1500;
                levels = Scale(game.Levels, p, settings.Game, settings.BoostQuiet);
                source = game.Source;
            }
            else if (allowLocal && p.TapFeedback && settings.Touch > 0)
            {
                bool buttons = settings.Buttons == ButtonFeedback.Always ||
                    settings.Buttons == ButtonFeedback.Auto && now >= _quietAfter;
                if (settings.PadClicks && (rising & (DeckButton.LeftPadClick | DeckButton.RightPadClick)) != 0)
                {
                    levels = Sides((rising & DeckButton.LeftPadClick) != 0, (rising & DeckButton.RightPadClick) != 0, 255);
                    source = HapticSource.PadClick;
                }
                else if (settings.TriggerClicks && (rising & (DeckButton.L2 | DeckButton.R2)) != 0)
                {
                    levels = Sides((rising & DeckButton.L2) != 0, (rising & DeckButton.R2) != 0, 225);
                    source = HapticSource.Trigger;
                }
                else if (buttons && (rising & (LeftKeys | RightKeys)) != 0)
                {
                    levels = Sides((rising & LeftKeys) != 0, (rising & RightKeys) != 0, 205);
                    source = HapticSource.Button;
                }
                else if (settings.ScrollTicks && mapped.Wheel != 0 && now >= _nextTick)
                {
                    bool right = (active & DeckButton.RightPadTouch) != 0 && mapped.Pointer != PointerSource.RightPad
                        && p.EffectivePad(false) == PadMode.Scroll;
                    levels = Sides(!right, right, 185);
                    source = HapticSource.Scroll;
                }
                else if (!mapped.RejectedJump && now >= _nextTick && (Ticks(textureL, PointerSource.LeftPad) || Ticks(textureR, PointerSource.RightPad)))
                {
                    levels = Sides(Ticks(textureL, PointerSource.LeftPad), Ticks(textureR, PointerSource.RightPad), 165);
                    source = HapticSource.Texture;
                }
                levels = Scale(levels, p, settings.Touch);
                if (levels.Active)
                {
                    _nextTick = now + (source == HapticSource.Texture ? 36 : 26);
                    if (device == HapticDevice.SteamDeck && !settings.MotorTaps && !PreferMotorTaps) pulse = true;
                    else
                    {
                        _tapUntil = now + (source is HapticSource.PadClick or HapticSource.Trigger ? 48 : 32);
                        _tap = levels;
                        _tapSource = source;
                    }
                }
                else if (now < _tapUntil) { levels = _tap; source = _tapSource; }
            }
        }
        bool continuous = source is HapticSource.Game or HapticSource.DualSense or HapticSource.DirectInput or HapticSource.Test;
        if (continuous)
        {
            _tapUntil = 0;
            if (levels.Active && device == HapticDevice.SteamDeck && !PreferMotorTaps && (settings.PulseRumble || PreferPulseRumble))
            {
                if (now < _nextBurst)
                {
                    Status = new(device, game.Levels, _display, _displaySource);
                    return default;
                }
                pulse = true;
                if (!_motors.Active) _nextBurst = now + 50;
            }
        }
        else _nextBurst = 0;

        HapticCommand command = default;
        if (pulse && !_motors.Active)
        {
            command = new(FeedbackWrite.Pulse, levels, source);
            _display = levels;
            _displaySource = source;
            _displayUntil = now + 110;
        }
        else
        {
            // A pulse cannot replace a stop. End a previous sustained effect before returning to clicks.
            if (pulse) levels = default;
            bool stop = !levels.Active && _motors.Active;
            bool start = levels.Active && !_motors.Active;
            bool refresh = levels.Active && now - _lastWrite >= (device == HapticDevice.DualShock3 ? 90 : 180);
            bool change = levels != _motors && now - _lastWrite >= 50;
            if (stop || start || refresh || change)
            {
                _motors = _display = levels;
                _lastWrite = now;
                _displaySource = levels.Active ? source : HapticSource.Idle;
                _displayUntil = 0;
                command = new(FeedbackWrite.Rumble, levels, _displaySource);
            }
        }
        bool show = _motors.Active || now < _displayUntil;
        Status = new(device, game.Levels, show ? _display : default, show ? _displaySource : HapticSource.Idle);
        return command;
    }

    private bool Moved(DeckButton current, DeckButton flag, Vector2 position, ref Vector2 anchor)
    {
        if ((current & flag) == 0) return false;
        if ((_held & flag) == 0) { anchor = position; return false; }
        float travel = Vector2.DistanceSquared(anchor, position);
        if (travel < .0081f) return false;
        anchor = position;
        return travel < .25f;
    }

    private static MotorLevels Sides(bool left, bool right, byte strength) =>
        new(left ? strength : (byte)0, right ? strength : (byte)0);

    private static MotorLevels Scale(MotorLevels value, Profile p, int amount, bool boost = false)
    {
        float gain = p.Rumble * amount / 10000f;
        byte Level(byte v, int side)
        {
            float shaped = boost ? MathF.Sqrt(v / 255f) * 255 : v;
            return (byte)Math.Clamp(MathF.Round(shaped * gain * side / 100f), 0, 255);
        }
        return new(Level(value.Left, p.Haptics.Left), Level(value.Right, p.Haptics.Right));
    }
}
