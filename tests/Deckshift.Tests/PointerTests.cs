using System.Numerics;

public sealed class PointerTests
{
    private const DeckButton Touch = DeckButton.RightPadTouch;
    private readonly Profile _p = Profile.Desktop();
    private readonly Mapper _mapper = new();
    private MappedFrame At(float x, float y = 0, DeckButton buttons = Touch, float dt = .004f, PointerSettings? options = null) =>
        _mapper.Map(new DeckState { RightPad = new(x, y), Buttons = buttons }, _p, dt, options);

    [Fact]
    public void IdleNoiseStaysStillAndSubpixelTravelAccumulates()
    {
        var random = new Random(914);
        At(.28f, .4f);
        for (int i = 0; i < 1000; i++)
        {
            float Noise() => (random.NextSingle() - .5f) * .004f;
            var frame = At(.28f + Noise(), .4f + Noise());
            Assert.Equal((0, 0), (frame.MouseX, frame.MouseY));
        }
        int distance = 0;
        for (int i = 1; i <= 250; i++)
        {
            var frame = At(.28f + i * .0004f, .4f);
            Assert.InRange(frame.MouseX, 0, 1);
            distance += frame.MouseX;
        }
        Assert.InRange(distance, 25, 29);
        Assert.Equal(0, At(0, 0, 0).MouseX);
        Assert.Equal(0, At(-.99f).MouseX);
    }

    [Fact]
    public void AGlitchedCoordinateOrSampleGapDoesNotFlingTheCursor()
    {
        At(.96f);
        Assert.Equal(0, At(0).MouseX);
        Assert.Equal(0, At(.96f).MouseX);
        Assert.Equal(0, At(-.82f).MouseX);
        Assert.Equal(0, At(-.83f).MouseX);
        Assert.InRange(At(-.73f).MouseX, 64, 67);
        Assert.Equal(0, At(-.55f, dt: .09f).MouseX);
        Assert.InRange(At(-.65f).MouseX, -67, -64);
    }

    [Fact]
    public void ClickGuardAbsorbsPressureShiftAndLetsDragsThrough()
    {
        const DeckButton down = Touch | DeckButton.RightPadClick;
        At(0);
        var click = At(.018f, buttons: down);
        Assert.Equal(0, click.MouseX);
        Assert.True(click.Keys.Has(1));
        Assert.Equal(0, At(.02f, buttons: down).MouseX);
        var drag = At(.12f, buttons: down);
        Assert.True(drag.Keys.Has(1));
        Assert.InRange(drag.MouseX, 64, 67);
        var lift = At(.135f);
        Assert.Equal(0, lift.MouseX);
        Assert.False(lift.Keys.Has(1));
    }

    [Fact]
    public void TriggerAndPadClicksDoNotChatterAtTheThreshold()
    {
        _p.LeftTrigger = new() { Start = 0, End = 100, Press = 30 };
        _p.RightPad.ClickPressure = 40;
        HeldKeys Keys(float value) => _mapper.Map(new DeckState
            { Buttons = Touch, RightPressure = .40f + value, LeftTrigger = .30f + value }, _p, .004f).Keys;
        Assert.Equal(default, Keys(-.005f));
        var pressed = Keys(.001f);
        Assert.True(pressed.Has(1) && pressed.Has(2));
        Assert.Equal(pressed, Keys(-.015f));
        Assert.Equal(default, Keys(-.05f));
        Assert.Equal(default, Keys(-.005f));
    }

    [Fact]
    public void StickVelocityStopsAtCenterAndNeverMovesABusyTrackpad()
    {
        MappedFrame Stick(float x, DeckButton buttons = 0) => _mapper.Map(new DeckState
            { RightStick = new(x, 0), Buttons = buttons }, _p, .004f);
        for (int i = 0; i < 200; i++) Assert.Equal(0, Stick(.17f).MouseX);
        for (int i = 0; i < 10; i++) Stick(.95f);
        Assert.True(Stick(1).MouseX > 3);
        Assert.Equal(0, Stick(.1f).MouseX);
        for (int i = 0; i < 20; i++) Assert.Equal(0, Stick(1, Touch).MouseX);
        for (int i = 0; i < 10; i++) Assert.Equal(0, Stick(1).MouseX);
        for (int i = 0; i < 10; i++) Stick(1);
        Assert.True(Stick(1).MouseX > 2);
    }

    [Fact]
    public void ScrollRemainderIsLimitedToOneContact()
    {
        MappedFrame Scroll(float y, bool touch = true) => _mapper.Map(new DeckState
            { LeftPad = new(0, y), Buttons = touch ? DeckButton.LeftPadTouch : 0 }, _p, .004f);
        for (int i = 0; i < 12; i++)
        {
            Assert.Equal(0, Scroll(0).Wheel);
            Assert.Equal(0, Scroll(.10f).Wheel);
            Assert.Equal(0, Scroll(0, false).Wheel);
        }
        Scroll(0);
        Assert.Equal(1, Scroll(.16f).Wheel);
        Assert.Equal(-1, Scroll(-.05f).Wheel);
    }

    [Fact]
    public void PrecisionIsHoldOnlyAndHasNoEffectOnVirtualSticks()
    {
        _p.Buttons[DeckButton.L4] = ActionId.Precision;
        At(0);
        var touch = At(.1f, buttons: Touch | DeckButton.LeftStickTouch);
        Assert.True(touch.Precision);
        Assert.InRange(touch.MouseX, 22, 24);
        Assert.InRange(At(.2f, buttons: Touch | DeckButton.L4).MouseX, 22, 25);
        Assert.InRange(At(.3f).MouseX, 66, 68);
        var game = new Profile();
        var normal = new DeckState { RightStick = new(.6f, .5f), Buttons = DeckButton.LeftStickTouch };
        var controller = new Mapper().Map(normal, game, .004f, PointerSettings.Preset(PointerPreset.Steady));
        Assert.False(controller.Precision);
        Assert.Equal(Tuning.Stick(normal.RightStick, game.RightStick), controller.RightStick);
        Assert.Equal(0, controller.MouseX);
    }

    [Fact]
    public void SteamLayerStartsWithCleanAnchorAndCannotLeakThroughOnRelease()
    {
        var profile = new Profile();
        MappedFrame Steam(float x, bool held) => _mapper.Map(new DeckState
            { RightPad = new(x, 0), Buttons = Touch | (held ? DeckButton.Steam : 0) }, profile, .004f);
        Steam(0, false);
        Assert.Equal(0, Steam(.18f, true).MouseX);
        Assert.InRange(Steam(.28f, true).MouseX, 64, 67);
        Assert.Equal(0, Steam(.38f, false).MouseX);
        Assert.Equal(Vector2.Zero, Steam(.48f, false).RightStick);
    }

    [Fact]
    public void TimingIsStableAcrossCommonReportRates()
    {
        int Distance(int hz, int acceleration = 58)
        {
            var mapper = new Mapper();
            var settings = new PointerSettings { Acceleration = acceleration };
            return Enumerable.Range(0, hz).Sum(i => mapper.Map(new DeckState
                { Buttons = Touch, RightPad = new(i / (float)hz, 0) }, _p, 1f / hz, settings).MouseX);
        }
        int normal = Distance(250);
        Assert.InRange(Distance(250, 0), 655, 669);
        Assert.InRange(normal, 275, 285);
        Assert.InRange(Distance(125), normal - 5, normal + 5);
        Assert.InRange(Distance(500), normal - 5, normal + 5);
    }

    [Theory]
    [InlineData(DeckButton.RightPadTouch, 1)]
    [InlineData(DeckButton.LeftPadTouch, 2)]
    public void TapToClickRequiresIntentAndReleasesAfterOneHold(DeckButton side, int key)
    {
        var options = new PointerSettings { TapToClick = true };
        MappedFrame Press(float value = 0, DeckButton extra = 0) => _mapper.Map(new DeckState
            { Buttons = side | extra, LeftPad = new(value, 0), RightPad = new(value, 0) }, _p, .004f, options);
        MappedFrame Lift() => _mapper.Map(default, _p, .004f, options);
        for (int i = 0; i < 20; i++) Assert.False(Press().Keys.Has(key));
        var tap = Lift();
        Assert.True(tap.Keys.Has(key));
        Assert.NotEqual(DeckButton.None, tap.Tap);
        Assert.True(Lift().Keys.Has(key));
        for (int i = 0; i < 10; i++) Assert.Equal(DeckButton.None, Lift().Tap);
        Assert.False(Lift().Keys.Has(key));
        for (int i = 0; i < 10; i++) Press(i * .01f);
        Assert.False(Lift().Keys.Has(key));
        for (int i = 0; i < 70; i++) Press();
        Assert.False(Lift().Keys.Has(key));
        for (int i = 0; i < 5; i++) Press(extra: DeckButton.RightPadClick);
        Assert.False(Lift().Keys.Has(key));
        for (int i = 0; i < 8; i++) Press(extra: DeckButton.LeftPadTouch | DeckButton.RightPadTouch);
        Assert.Equal(default, Lift().Keys);
        _p.LeftStick.Mode = StickMode.Wasd;
        for (int i = 0; i < 8; i++) Press();
        Assert.False(Lift().Keys.Has(key));
    }

    [Fact]
    public void ReverseScrollDoesNotAffectRemappedWheelButtons()
    {
        var options = new PointerSettings { ReverseScroll = true };
        var frame = new DeckState { Buttons = DeckButton.LeftPadTouch };
        _mapper.Map(frame, _p, .004f, options);
        var scrolled = _mapper.Map(frame with { LeftPad = new(0, .2f) }, _p, .004f, options);
        Assert.Equal(-1, scrolled.Wheel);
        _p.Buttons[DeckButton.X] = ActionId.ScrollUp;
        Assert.Equal(1, _mapper.Map(new DeckState { Buttons = DeckButton.X }, _p, .004f, options).Wheel);
    }

    [Fact]
    public void NoiseSamplerRejectsMovementAndIgnoresOutliers()
    {
        var sampler = new PointerCalibration();
        var drift = new PointerCalibration();
        var rest = new DeckState { Buttons = Touch, RightStick = new(.14f, 0) };
        Assert.Null(sampler.Measure());
        for (int i = 0; i < 68; i++)
        {
            sampler.Add(rest with { RightPad = new(i == 55 ? 1 : i % 2 == 0 ? .003f : -.003f, .23f) });
            drift.Add(rest with { RightPad = new(i * .001f, 0) });
        }
        var result = sampler.Measure();
        Assert.NotNull(result);
        Assert.Equal(18, result.Value.StickCenter);
        Assert.InRange(result.Value.Stability, 64, 70);
        Assert.Equal(.006f, result.Value.Noise, 5);
        Assert.Null(drift.Measure());
    }
}
