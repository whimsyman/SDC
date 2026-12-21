using System.Numerics;

namespace Deckshift.Core;

/// <summary>Owned by one input thread. Reset on ownership, profile or focus changes.</summary>
public sealed class Mapper
{
    public bool Driving { get; private set; }
    public Mapper(bool driving = false) => Driving = driving;
    private DeckButton _previous, _consumed;
    private static readonly PointerSettings Defaults = new();
    private readonly PointerMotion _pointer = new();
    private readonly DirectionFilter _directions = new();
    public DeckButton FilteredButtons { get; private set; }
    public bool RejoinedDpad => _directions.Rejoined;
    private DeckButton _arrow;
    private DeckButton _digitalStick;
    private Vector2 _motion, _gyroMouse;
    private float _tap;
    private bool _chord, _wasSteaming, _precise;
    private MappedFrame _frame;
    private float _dt;

    public MappedFrame Map(in DeckState state, Profile p, float seconds, PointerSettings? pointer = null)
    {
        _frame = default;
        _gyroMouse = default;
        _precise = false;
        _dt = Math.Clamp(seconds, .0005f, .03f);
        FilteredButtons = _directions.Step(state.Buttons, seconds, p.DpadReleaseMs, p.FourWayDpad);
        var active = Tuning.WithThresholds(state with { Buttons = FilteredButtons }, p, _previous);
        bool steam = p.SteamShortcuts && state.Has(DeckButton.Steam);
        if (steam)
        {
            // Holding Steam temporarily turns the right side into a desktop mouse.
            const DeckButton layer = DeckButton.X | DeckButton.R1 | DeckButton.L2 | DeckButton.R2 |
                DeckButton.RightPadTouch | DeckButton.RightPadClick | DeckButton.Right | DeckButton.Left | DeckButton.Down;
            _chord |= (active & layer) != 0 || state.RightStick.LengthSquared() > .08f;
            _consumed |= active & layer;
            if (Down(active, DeckButton.X)) _frame.Commands |= Command.Keyboard;
            if (Down(active, DeckButton.R1)) _frame.Commands |= Command.Screenshot;
            if ((active & (DeckButton.R2 | DeckButton.RightPadClick)) != 0) _frame.Keys.Add(1);
            if ((active & DeckButton.L2) != 0) _frame.Keys.Add(2);
            if ((active & DeckButton.Right) != 0) Press(ActionId.Enter, false);
            if ((active & DeckButton.Left) != 0) Press(ActionId.Escape, false);
            if ((active & DeckButton.Down) != 0) Press(ActionId.Tab, false);
        }
        else
        {
            if (_wasSteaming)
            {
                if (!_chord) _tap = .08f;
                _chord = false;
            }
            if (_tap > 0)
            {
                Press(p.Binding(DeckButton.Steam), _tap == .08f);
                _tap -= _dt;
            }
        }

        _consumed &= active;
        if (p.ViceKeys && !steam)
        {
            foreach (var button in p.Buttons.Keys)
                if (Down(active, button) && p.Binding(button, Driving) is ActionId.EnterVehicle or ActionId.ToggleDriving)
                {
                    Driving = !Driving;
                    break;
                }
        }
        _frame.Driving = p.ViceKeys && Driving;
        foreach (var button in p.Buttons.Keys)
        {
            var binding = p.Binding(button, _frame.Driving);
            if (button == DeckButton.Steam && p.SteamShortcuts) continue;
            if (button is DeckButton.R2 or DeckButton.L2)
            {
                if (steam || (_consumed & button) != 0) continue;
                if (binding is ActionId.L2 or ActionId.R2)
                {
                    var value = button == DeckButton.L2 ? Tuning.Trigger(state.LeftTrigger, p.LeftTrigger)
                        : Tuning.Trigger(state.RightTrigger, p.RightTrigger);
                    if (binding == ActionId.L2)
                    {
                        _frame.LeftTrigger = Math.Max(_frame.LeftTrigger, value);
                        _frame.LeftTriggerPressed = _frame.LeftTriggerPressed == true || (active & button) != 0;
                    }
                    else
                    {
                        _frame.RightTrigger = Math.Max(_frame.RightTrigger, value);
                        _frame.RightTriggerPressed = _frame.RightTriggerPressed == true || (active & button) != 0;
                    }
                    continue;
                }
            }
            if ((active & button & ~_consumed) != 0) Press(binding, Down(active, button));
        }

        Stick(state.LeftStick, p.LeftStick, p.FourWayDpad);
        if (!steam) Stick(state.RightStick, p.RightStick, p.FourWayDpad);
        Pad(state.LeftPad, p, true, active);
        if (!steam && !_wasSteaming) Pad(state.RightPad, p, false, active);
        if (!steam && Tuning.GyroOn(p.Motion.Gate, active)) Gyro(state.Gyro, p.Motion);
        else _motion = default;

        if (p.Touchpad && p.Motion.NativeMotion)
        {
            _frame.Gyro = state.Gyro;
            _frame.Accel = state.Accel;
        }
        _frame.LeftStick = Tuning.Constrain(_frame.LeftStick);
        _frame.RightStick = Tuning.Constrain(_frame.RightStick);
        if (_frame.Has(PadButtons.Up | PadButtons.Down)) _frame.Buttons &= ~(PadButtons.Up | PadButtons.Down);
        if (_frame.Has(PadButtons.Left | PadButtons.Right)) _frame.Buttons &= ~(PadButtons.Left | PadButtons.Right);
        _pointer.Step(state, p, pointer ?? Defaults, active, _consumed, steam, seconds, _gyroMouse, _precise, ref _frame);

        _previous = active;
        _wasSteaming = steam;
        return _frame;
    }

    private bool Down(DeckButton current, DeckButton key) => (current & ~_previous & key) != 0;

    private void Press(ActionId action, bool first)
    {
        if ((int)action >= 256)
        {
            _frame.Keys.Add((int)action - 256);
            return;
        }
        _frame.Buttons |= action switch
        {
            ActionId.A => PadButtons.A, ActionId.B => PadButtons.B,
            ActionId.X => PadButtons.X, ActionId.Y => PadButtons.Y,
            ActionId.L1 => PadButtons.L1, ActionId.R1 => PadButtons.R1,
            ActionId.L3 => PadButtons.L3, ActionId.R3 => PadButtons.R3,
            ActionId.Menu => PadButtons.Menu, ActionId.View => PadButtons.View,
            ActionId.Up => PadButtons.Up, ActionId.Down => PadButtons.Down,
            ActionId.Left => PadButtons.Left, ActionId.Right => PadButtons.Right,
            ActionId.Guide => PadButtons.Guide, _ => PadButtons.None
        };
        switch (action)
        {
            case ActionId.L2: _frame.LeftTrigger = 1; _frame.LeftTriggerPressed = true; break;
            case ActionId.R2: _frame.RightTrigger = 1; _frame.RightTriggerPressed = true; break;
            case ActionId.PadClick: _frame.TouchClick = true; break;
            case ActionId.Mic: _frame.Mic = true; break;
            case ActionId.PrimaryClick: _frame.Keys.Add(1); break;
            case ActionId.SecondaryClick: _frame.Keys.Add(2); break;
            case ActionId.MiddleClick: _frame.Keys.Add(4); break;
            case ActionId.Mouse4: _frame.Keys.Add(5); break;
            case ActionId.Mouse5: _frame.Keys.Add(6); break;
            case ActionId.Precision: _precise = true; break;
            case ActionId.EnterVehicle: _frame.Keys.Add(0x46); break;
        }
        if (!first) return;
        switch (action)
        {
            case ActionId.ScrollUp: _frame.Wheel++; break;
            case ActionId.ScrollDown: _frame.Wheel--; break;
            case ActionId.Overlay: _frame.Commands |= Command.Overlay; break;
            case ActionId.Keyboard: _frame.Commands |= Command.Keyboard; break;
            case ActionId.ShowController: _frame.Commands |= Command.ShowController; break;
            case ActionId.SwitchProfile: _frame.Commands |= Command.NextProfile; break;
            case ActionId.GameBar: _frame.Commands |= Command.GameBar; break;
            case ActionId.Screenshot: _frame.Commands |= Command.Screenshot; break;
        }
    }

    private void Stick(Vector2 raw, StickSettings settings, bool fourWay)
    {
        var direction = Tuning.Stick(raw, settings);
        switch (settings.Mode)
        {
            case StickMode.LeftStick: _frame.LeftStick += direction; break;
            case StickMode.RightStick: _frame.RightStick += direction; break;
            case StickMode.DPad:
                if ((FilteredButtons & DirectionFilter.Mask) != 0) { _digitalStick = 0; break; }
                if (!fourWay) Directions(direction);
                else
                {
                    _digitalStick = ArrowDirection(direction, _digitalStick);
                    Cardinal(_digitalStick);
                }
                break;
            case StickMode.Wasd:
                if (_frame.Driving) direction.Y = 0;
                Directions(direction, ActionId.KeyW, ActionId.KeyA, ActionId.KeyS, ActionId.KeyD);
                break;
            case StickMode.Arrows:
                if ((FilteredButtons & DirectionFilter.Mask) != 0) { _arrow = 0; break; }
                _arrow = ArrowDirection(direction, _arrow);
                if (_arrow != 0) Press(_arrow switch
                {
                    DeckButton.Left => ActionId.ArrowLeft, DeckButton.Right => ActionId.ArrowRight,
                    DeckButton.Up => ActionId.ArrowUp, _ => ActionId.ArrowDown
                }, false);
                break;
        }
    }

    private void Cardinal(DeckButton direction)
    {
        if (direction == 0) return;
        Press(direction switch
        {
            DeckButton.Left => ActionId.Left, DeckButton.Right => ActionId.Right,
            DeckButton.Up => ActionId.Up, _ => ActionId.Down
        }, false);
    }

    public static DeckButton ArrowDirection(Vector2 value, DeckButton last)
    {
        if (last == DeckButton.Up && value.Y > .34f && Math.Abs(value.X) < value.Y + .15f ||
            last == DeckButton.Down && value.Y < -.34f && Math.Abs(value.X) < -value.Y + .15f ||
            last == DeckButton.Right && value.X > .34f && Math.Abs(value.Y) < value.X + .15f ||
            last == DeckButton.Left && value.X < -.34f && Math.Abs(value.Y) < -value.X + .15f)
            return last;
        if (value.LengthSquared() < .52f * .52f) return 0;
        return Math.Abs(value.X) > Math.Abs(value.Y)
            ? value.X > 0 ? DeckButton.Right : DeckButton.Left
            : value.Y > 0 ? DeckButton.Up : DeckButton.Down;
    }

    private void Directions(Vector2 value, ActionId up = ActionId.Up, ActionId left = ActionId.Left,
        ActionId down = ActionId.Down, ActionId right = ActionId.Right)
    {
        if (value.LengthSquared() < .12f) return;
        var dir = Vector2.Normalize(value);
        if (dir.Y > .4f) Press(up, false);
        if (dir.Y < -.4f) Press(down, false);
        if (dir.X > .4f) Press(right, false);
        if (dir.X < -.4f) Press(left, false);
    }

    private void Pad(Vector2 position, Profile profile, bool left, DeckButton active)
    {
        var touch = left ? DeckButton.LeftPadTouch : DeckButton.RightPadTouch;
        if ((touch & active & ~_consumed) == 0) return;
        var settings = left ? profile.LeftPad : profile.RightPad;
        if (settings.InvertY) position.Y *= -1;
        float gain = settings.Sensitivity / 100f;
        switch (profile.EffectivePad(left))
        {
            case PadMode.LeftStick: _frame.LeftStick += position * gain; break;
            case PadMode.RightStick: _frame.RightStick += position * gain; break;
            case PadMode.DPad:
                if ((active & DirectionFilter.Mask) == 0)
                {
                    if (profile.FourWayDpad) Cardinal(ArrowDirection(position * gain, 0));
                    else Directions(position * gain);
                }
                break;
            case PadMode.Touchpad:
                float x = .5f + position.X / 2;
                if (profile.EffectivePad(!left) == PadMode.Touchpad) x = x * .5f + (left ? 0 : .5f);
                var contact = new Vector2(x, .5f - position.Y / 2);
                if (left) _frame.LeftTouch = contact;
                else _frame.RightTouch = contact;
                break;
        }
    }

    private void Gyro(Vector3 gyro, MotionSettings s)
    {
        if (s.Mode == GyroMode.Off) return;
        float horizontal = s.Axis switch
        {
            GyroAxis.Roll => gyro.Z, GyroAxis.Blended => (gyro.Y + gyro.Z) * .7071f, _ => gyro.Y
        };
        var velocity = new Vector2(s.InvertX ? horizontal : -horizontal, s.InvertY ? -gyro.X : gyro.X);
        if (velocity.Length() < s.Threshold / 10f) velocity = default;
        _motion = Vector2.Lerp(_motion, velocity, 1 - MathF.Pow(s.Smoothing / 100f, _dt * 250));
        float gain = s.Sensitivity / 100f;
        if (s.Mode == GyroMode.Mouse) _gyroMouse = _motion * (gain * 18 * _dt);
        else _frame.RightStick += _motion * (gain / 140);
    }
}
