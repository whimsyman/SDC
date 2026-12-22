using System.Numerics;

namespace Deckshift.Core;

public enum PointerPreset { Steady, Balanced, Fast }
public enum PointerSource { Idle, LeftPad, RightPad, Stick, Gyro, Glide }

public sealed class PointerSettings
{
    public int PadSpeed { get; set; } = 100;
    public int StickSpeed { get; set; } = 100;
    public int ScrollSpeed { get; set; } = 100;
    public int StickCenter { get; set; } = 16;
    public int Stability { get; set; } = 52;
    public int Smoothing { get; set; } = 46;
    public int PrecisionSpeed { get; set; } = 35;
    public int Acceleration { get; set; } = 58;
    public int Inertia { get; set; }
    public bool PixelPointer { get; set; } = true;
    public bool ClickGuard { get; set; } = true;
    public bool PadPriority { get; set; } = true;
    public bool RejectJumps { get; set; } = true;
    public bool TouchPrecision { get; set; } = true;
    public bool TapToClick { get; set; }
    public bool ReverseScroll { get; set; }
    internal static float NoiseRadius(int value) => value * (.000035f + .0000005f * value);

    public void Validate()
    {
        PadSpeed = Math.Clamp(PadSpeed, 20, 220);
        StickSpeed = Math.Clamp(StickSpeed, 20, 220);
        ScrollSpeed = Math.Clamp(ScrollSpeed, 20, 220);
        StickCenter = Math.Clamp(StickCenter, 0, 40);
        Stability = Math.Clamp(Stability, 0, 100);
        Smoothing = Math.Clamp(Smoothing, 0, 100);
        PrecisionSpeed = Math.Clamp(PrecisionSpeed, 10, 80);
        Acceleration = Math.Clamp(Acceleration, 0, 85);
        Inertia = Math.Clamp(Inertia, 0, 100);
    }

    public static PointerSettings Preset(PointerPreset preset) => preset switch
    {
        PointerPreset.Steady => new() { PadSpeed = 78, StickSpeed = 75, StickCenter = 20, Stability = 82, Smoothing = 75, ScrollSpeed = 80, Acceleration = 68 },
        PointerPreset.Fast => new() { PadSpeed = 130, StickSpeed = 125, StickCenter = 13, Stability = 33, Smoothing = 22, ScrollSpeed = 115, Acceleration = 35 },
        _ => new()
    };
}

// Each contact owns a position anchor. A small stationary finger can produce hundreds of
// alternating signed deltas. Distance from the anchor preserves deliberate sub-pixel travel.
internal sealed class ContactFilter
{
    private Vector2 _last, _smooth, _anchor;
    private bool _tracking, _suspect;
    public bool Rejected { get; private set; }
    private float _guard;
    private Vector2 _clickOrigin;

    public void Reset() { _tracking = _suspect = false; _guard = 0; }

    private void Anchor(Vector2 position)
    {
        _tracking = true;
        _suspect = false;
        _last = _anchor = _smooth = position;
    }

    public Vector2 Step(Vector2 position, bool touching, bool clickEdge, float dt, PointerSettings options)
    {
        Rejected = false;
        if (!touching) { Reset(); return default; }
        if (!_tracking) { Anchor(position); return default; }

        var step = position - _last;
        // Ignore an isolated zero or edge report. If the next report is also far away the
        // controller started a new contact without reporting a clean lift.
        float maxTravel = Math.Clamp(dt * 75, .30f, .82f);
        if (options.RejectJumps && step.LengthSquared() > maxTravel * maxTravel)
        {
            Rejected = true;
            if (_suspect) { Anchor(position); _guard = 0; }
            else _suspect = true;
            return default;
        }
        _suspect = false;
        if (options.ClickGuard && clickEdge)
        {
            _guard = .024f;
            _clickOrigin = _last;
        }
        if (_guard > 0)
        {
            _guard -= dt;
            if (Vector2.DistanceSquared(position, _clickOrigin) < .0009f)
            {
                Anchor(position);
                return default;
            }
            _guard = 0;
        }

        _last = position;
        // Longer smoothing for precise moves. A quick swipe reaches full bandwidth immediately.
        float speed = step.Length() / dt;
        float tau = options.Smoothing * .00027f * Math.Max(0, 1 - speed / 8);
        float alpha = tau < .0001f ? 1 : 1 - MathF.Exp(-dt / tau);
        _smooth = Vector2.Lerp(_smooth, position, alpha);
        float slop = PointerSettings.NoiseRadius(options.Stability);
        var distance = _smooth - _anchor;
        var delta = distance - Vector2.Clamp(distance, new Vector2(-slop), new Vector2(slop));
        _anchor += delta;
        return delta;
    }
}

internal sealed class PointerMotion
{
    private sealed class TapGesture
    {
        private bool _down, _eligible;
        private float _age, _hold;
        private Vector2 _start;

        public void Reset() { _down = _eligible = false; _age = _hold = 0; }

        public bool Step(bool enabled, bool touch, Vector2 position, bool blocked, float dt, int key, ref HeldKeys keys)
        {
            if (!enabled || blocked)
            {
                Reset();
                _down = touch;
                return false;
            }
            bool tapped = false;
            if (touch)
            {
                if (!_down)
                {
                    _start = position;
                    _age = 0;
                    _eligible = true;
                }
                _age += dt;
                if (_age > .19f || Vector2.DistanceSquared(position, _start) > .0004f) _eligible = false;
            }
            else if (_down && _eligible && _age >= .016f)
            {
                _hold = .036f;
                tapped = true;
            }
            _down = touch;
            if (_hold > 0) { keys.Add(key); _hold -= dt; }
            return tapped;
        }
    }

    private readonly TapGesture _tapLeft = new(), _tapRight = new();
    private readonly ContactFilter _left = new(), _right = new();
    private Vector2 _fraction, _leftVelocity, _rightVelocity;
    private Vector2 _swipe, _glide;
    private float _contactTime, _glideTime;
    private float _wheelL, _wheelR, _padPriority;
    private PointerSource _lastSource;
    private int _clicks;
    private bool _wasSteam;

    public void Step(in DeckState state, Profile p, PointerSettings options, DeckButton active, DeckButton consumed,
        bool steam, float seconds, Vector2 gyro, bool precision, ref MappedFrame frame)
    {
        var dt = Math.Clamp(seconds, .0005f, .025f);
        bool changed = _wasSteam != steam || seconds > .055f;
        if (changed)
        {
            _left.Reset(); _right.Reset();
            _tapLeft.Reset(); _tapRight.Reset();
            _leftVelocity = _rightVelocity = _fraction = default;
            _wheelL = _wheelR = _padPriority = 0;
            _wasSteam = steam;
            if (seconds > .055f) dt = .004f;
        }
        int clicks = (frame.Keys.Has(1) ? 1 : 0) | (frame.Keys.Has(2) ? 2 : 0) | (frame.Keys.Has(4) ? 4 : 0) |
            ((active & DeckButton.LeftPadClick) != 0 ? 8 : 0) | ((active & DeckButton.RightPadClick) != 0 ? 16 : 0);
        int changes = clicks ^ _clicks;
        bool edge = changes != 0;
        _clicks = clicks;

        var leftMode = p.EffectivePad(true);
        var rightMode = steam ? PadMode.Mouse : p.EffectivePad(false);
        bool left = (active & ~consumed & DeckButton.LeftPadTouch) != 0 && leftMode is PadMode.Mouse or PadMode.Scroll;
        bool right = (active & DeckButton.RightPadTouch) != 0 && (steam || (consumed & DeckButton.RightPadTouch) == 0) &&
            rightMode is PadMode.Mouse or PadMode.Scroll;
        bool desktop = p.DesktopLayout && !steam;
        // Clicking a pad shifts the finger on it in every layout. Other buttons only need
        // a steady pointer on the desktop. In a game they would freeze aim on every shot.
        bool steady = edge && (desktop || steam);
        bool leftClick = steady || (changes & 8) != 0, rightClick = steady || (changes & 16) != 0;
        bool blocked = changed || clicks != 0 || (active & (DeckButton.LeftPadTouch | DeckButton.RightPadTouch)) ==
            (DeckButton.LeftPadTouch | DeckButton.RightPadTouch);
        if (_tapRight.Step(options.TapToClick && desktop && rightMode == PadMode.Mouse,
            right, state.RightPad, blocked, dt, 1, ref frame.Keys)) frame.Tap = DeckButton.RightPadClick;
        if (_tapLeft.Step(options.TapToClick && desktop && leftMode == PadMode.Scroll,
            left, state.LeftPad, blocked, dt, 2, ref frame.Keys)) frame.Tap = DeckButton.LeftPadClick;
        var leftDelta = _left.Step(state.LeftPad, left, leftClick && leftMode == PadMode.Mouse, dt, options);
        var rightDelta = _right.Step(state.RightPad, right, rightClick && rightMode == PadMode.Mouse, dt, options);
        frame.RejectedJump = _right.Rejected || _left.Rejected;

        if (p.LeftPad.InvertY) leftDelta.Y *= -1;
        if (p.RightPad.InvertY) rightDelta.Y *= -1;
        leftDelta *= p.LeftPad.Sensitivity / 100f;
        rightDelta *= p.RightPad.Sensitivity / 100f;
        float wheelScale = (options.ReverseScroll ? -9 : 9) * options.ScrollSpeed / 100f;
        if (left && leftMode == PadMode.Scroll) _wheelL += leftDelta.Y * wheelScale; else _wheelL = 0;
        if (right && rightMode == PadMode.Scroll) _wheelR += rightDelta.Y * wheelScale; else _wheelR = 0;
        frame.Wheel += (int)_wheelL + (int)_wheelR;
        _wheelL -= (int)_wheelL;
        _wheelR -= (int)_wheelR;

        PointerSource source = PointerSource.Idle;
        var pointer = Vector2.Zero;
        if (right && rightMode == PadMode.Mouse) { pointer = rightDelta; source = PointerSource.RightPad; }
        else if (left && leftMode == PadMode.Mouse) { pointer = leftDelta; source = PointerSource.LeftPad; }
        if (source != PointerSource.Idle) _padPriority = .060f;
        else _padPriority = Math.Max(0, _padPriority - dt);
        // Reduce gain for small movements, reaching the old full travel on a
        // quick swipe. Velocity is in pad units per second, not per USB packet.
        // Preserve raw relative motion in keyboard/mouse game layouts.
        bool accelerated = desktop || steam;
        float acceleration = accelerated ? options.Acceleration / 100f : 0;
        float speed = pointer.Length() / dt;
        float t = Math.Clamp((speed - .5f) / 9f, 0, 1);
        float gain = 1 - acceleration * (1 - t * t * (3 - 2 * t));
        pointer *= 670 * options.PadSpeed / 100f * gain;
        // The Steam layer uses the same cursor. Keep one feel while Steam is held on Desktop.
        frame.PixelPointer = p.DesktopLayout && options.PixelPointer;
        frame.RepeatKeys = desktop;
        frame.Precision = precision || options.TouchPrecision && state.Has(DeckButton.LeftStickTouch) &&
            (steam || desktop);
        // Momentum is opt-in, only for the desktop right pad. It cannot affect
        // aim, dragging, fine positioning or scrolling on the other pad.
        bool stop = !desktop || changed || options.Inertia == 0 || frame.Precision || frame.RejectedJump ||
            left || clicks != 0 || edge || frame.Keys != default || gyro != default || state.RightStick.LengthSquared() > .04f;
        if (stop)
        {
            _swipe = _glide = default;
            _contactTime = _glideTime = 0;
        }
        else if (source == PointerSource.RightPad)
        {
            _glide = default;
            _glideTime = 0;
            _contactTime += dt;
            _swipe = Vector2.Lerp(_swipe, pointer / dt, 1 - MathF.Exp(-dt / .014f));
            if (speed < .3f) _swipe = default;
        }
        else
        {
            if (_contactTime >= .024f && _swipe.LengthSquared() >= 650 * 650)
            {
                _glide = Vector2.Normalize(_swipe) * Math.Min(3600, _swipe.Length());
                _glideTime = 0;
            }
            _contactTime = 0;
            _swipe = default;
            if (_glide.LengthSquared() > 50 * 50 && _glideTime < .55f)
            {
                float tau = .02f + .0012f * options.Inertia;
                float decay = MathF.Exp(-dt / tau);
                pointer += _glide * (tau * (1 - decay));
                _glide *= decay;
                _glideTime += dt;
                source = PointerSource.Glide;
            }
            else _glide = default;
        }

        if (options.PadPriority && _padPriority > 0) _leftVelocity = _rightVelocity = default;
        else
        {
            var sticks = Vector2.Zero;
            if (p.LeftStick.Mode == StickMode.Mouse)
                sticks += Stick(state.LeftStick, p.LeftStick, options, dt, ref _leftVelocity);
            if (p.RightStick.Mode == StickMode.Mouse || steam)
                sticks += Stick(state.RightStick, p.RightStick, options, dt, ref _rightVelocity);
            if (sticks != Vector2.Zero && source == PointerSource.Idle) source = PointerSource.Stick;
            pointer += sticks * (options.StickSpeed / 100f * dt);
        }
        if (gyro != Vector2.Zero)
        {
            pointer += gyro;
            if (source == PointerSource.Idle) source = PointerSource.Gyro;
        }
        if (_lastSource != source) _fraction = default;
        _lastSource = frame.Pointer = source;
        if (frame.Precision) pointer *= options.PrecisionSpeed / 100f;
        _fraction += new Vector2(pointer.X, -pointer.Y);
        frame.MouseX = (int)_fraction.X;
        frame.MouseY = (int)_fraction.Y;
        _fraction -= new Vector2(frame.MouseX, frame.MouseY);
    }

    private static Vector2 Stick(Vector2 raw, StickSettings settings, PointerSettings options, float dt, ref Vector2 filtered)
    {
        float center = Math.Max(settings.Deadzone, options.StickCenter);
        if (raw.Length() * 100 <= center + (filtered == Vector2.Zero ? 1.5f : 0)) return filtered = default;
        var direction = Tuning.Stick(raw, settings, options.StickCenter);
        float tau = options.Smoothing * .00022f;
        float alpha = tau == 0 ? 1 : 1 - MathF.Exp(-dt / tau);
        filtered = Vector2.Lerp(filtered, direction, alpha);
        return filtered * (165 + 970 * filtered.Length());
    }
}
