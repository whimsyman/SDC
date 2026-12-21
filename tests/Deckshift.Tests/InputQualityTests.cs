using System.Numerics;
using System.Text.Json;

public sealed class InputQualityTests
{
    private const float Tick = .004f;

    [Fact]
    public void ChangingTouchStylePreservesHardwareOptionsAndMix()
    {
        var h = new HapticSettings { Left = 40, Right = 95, Game = 72, MotorTaps = true, PulseRumble = true };
        h.Apply(HapticPreset.DeckTouch);
        Assert.True(h.PadTexture && h.ScrollTicks && h.PadClicks && !h.TriggerClicks);
        Assert.Equal(ButtonFeedback.Off, h.Buttons);
        h.Apply(HapticPreset.GameOnly);
        Assert.False(h.PadTexture || h.ScrollTicks || h.PadClicks || h.TriggerClicks || h.BoostQuiet);
        Assert.Equal(ButtonFeedback.Off, h.Buttons);
        h.Apply(HapticPreset.Balanced);
        Assert.Equal(ButtonFeedback.Auto, h.Buttons);
        Assert.True(h.TriggerClicks && h.PadClicks && h.BoostQuiet && h.ScrollTicks);
        Assert.Equal((40, 95, 72, true, true), (h.Left, h.Right, h.Game, h.MotorTaps, h.PulseRumble));
    }

    [Theory]
    [InlineData(DeckButton.A)]
    [InlineData(DeckButton.B)]
    [InlineData(DeckButton.X)]
    [InlineData(DeckButton.Y)]
    [InlineData(DeckButton.L1)]
    [InlineData(DeckButton.R1)]
    [InlineData(DeckButton.L3)]
    [InlineData(DeckButton.R3)]
    [InlineData(DeckButton.Menu)]
    [InlineData(DeckButton.View)]
    [InlineData(DeckButton.L4)]
    [InlineData(DeckButton.R4)]
    [InlineData(DeckButton.L5)]
    [InlineData(DeckButton.R5)]
    [InlineData(DeckButton.Steam)]
    [InlineData(DeckButton.QuickAccess)]
    public void SingleContactBounceKeepsOneDownEdgeWithoutDelayingTheNextTap(DeckButton key)
    {
        var f = new ButtonFilter();
        DeckButton At(DeckButton held) => f.Step(held | DeckButton.Down, Tick, 12) & ~DeckButton.Down;
        Assert.Equal(key, At(key));
        Assert.Equal(key, At(0));
        Assert.Equal(key, At(0));
        Assert.Equal(key, At(key));
        Assert.Equal(1, f.Rejoined);
        for (int i = 0; i < 500; i++) Assert.Equal(key, At(key));
        Assert.Equal(0, f.Rejoined);
        At(0); At(0);
        Assert.Equal(DeckButton.None, At(0));
        Assert.Equal(key, At(key));
        Assert.Equal(0, f.Rejoined);
        Assert.Equal(DeckButton.None, f.Step(0, Tick, 0));
    }

    [Fact]
    public void RollsAreNotConvertedToChordsOrClicks()
    {
        var f = new ButtonFilter();
        Assert.Equal(DeckButton.A, f.Step(DeckButton.A, Tick, 20));
        Assert.Equal(DeckButton.X, f.Step(DeckButton.X, Tick, 20));
        Assert.Equal(DeckButton.L1 | DeckButton.X, f.Step(DeckButton.L1 | DeckButton.X, Tick, 20));
        Assert.Equal(DeckButton.None, f.Step(0, .07f, 20));
        f.Step(DeckButton.RightPadTouch | DeckButton.RightPadClick | DeckButton.L2, Tick, 20);
        Assert.Equal(DeckButton.None, f.Step(0, Tick, 20));
    }

    [Theory]
    [InlineData(DeckButton.Up, PadButtons.Up)]
    [InlineData(DeckButton.Down, PadButtons.Down)]
    [InlineData(DeckButton.Left, PadButtons.Left)]
    [InlineData(DeckButton.Right, PadButtons.Right)]
    public void DpadStartsImmediatelyMergesBounceAndHoldsWithoutGeneratingRepeats(DeckButton button, PadButtons output)
    {
        var mapper = new Mapper();
        var p = new Profile();
        PadButtons At(DeckButton key) => mapper.Map(new DeckState { Buttons = key }, p, Tick).Buttons;
        Assert.Equal(output, At(button));
        for (int i = 0; i < 4; i++) Assert.Equal(output, At(0));
        Assert.Equal(output, At(button));
        Assert.True(mapper.RejoinedDpad);
        for (int i = 0; i < 1000; i++) Assert.Equal(output, At(button));
        for (int i = 0; i < 4; i++) Assert.Equal(output, At(0));
        Assert.Equal(PadButtons.None, At(0));
        Assert.Equal(output, At(button));
        Assert.False(mapper.RejoinedDpad);
        p.DpadReleaseMs = 0;
        Assert.Equal(PadButtons.None, At(0));
    }

    [Fact]
    public void FourWayPreservesFirstDirectionAndEightWayAllowsDiagonals()
    {
        var f = new DirectionFilter();
        var pair = DeckButton.Right | DeckButton.Up;
        Assert.Equal(DeckButton.Right, f.Step(DeckButton.Right, Tick, 20, true));
        Assert.Equal(DeckButton.Right, f.Step(pair, Tick, 20, true));
        Assert.Equal(DeckButton.Left, f.Step(DeckButton.Left, Tick, 20, true));
        Assert.Equal(pair, f.Step(pair, Tick, 20, false));
        Assert.Equal(DeckButton.None, f.Step(0, .1f, 20, true));
    }

    [Theory]
    [InlineData(OutputKind.Xbox360)]
    [InlineData(OutputKind.PlayStation2)]
    [InlineData(OutputKind.PlayStation3)]
    public void DefaultPadsCannotGeneratePhantomStickOrDpadWhileExplicitMappingsWork(OutputKind mode)
    {
        var p = new Profile { Output = mode };
        var state = new DeckState { Buttons = DeckButton.LeftPadTouch | DeckButton.RightPadTouch,
            LeftPad = new(-.99f, 0), RightPad = new(.93f, 0) };
        var m = new Mapper();
        var guarded = m.Map(state, p, Tick);
        Assert.Equal(PadButtons.None, guarded.Buttons);
        Assert.Equal(Vector2.Zero, guarded.RightStick);
        p.LeftPad.Mode = PadMode.DPad;
        p.RightPad.Mode = PadMode.RightStick;
        var manual = m.Map(state, p, Tick);
        Assert.Equal(PadButtons.Left, manual.Buttons);
        Assert.Equal(.93f, manual.RightStick.X);
        Assert.Equal(PadButtons.Right, m.Map(state with { Buttons = state.Buttons | DeckButton.Right }, p, Tick).Buttons);
    }

    [Fact]
    public void ArrowNavigationHoldsTheSameAxisAroundTheDiagonalAndReleasesAtRest()
    {
        var dir = Mapper.ArrowDirection(new(.66f, .59f), 0);
        Assert.Equal(DeckButton.Right, dir);
        Assert.Equal(dir, Mapper.ArrowDirection(new(.6f, .62f), dir));
        Assert.Equal(dir, Mapper.ArrowDirection(new(.4f, 0), dir));
        Assert.Equal(DeckButton.None, Mapper.ArrowDirection(new(.32f, 0), dir));
        Assert.Equal(DeckButton.None, Mapper.ArrowDirection(new(.4f, 0), 0));
        var p = Profile.Desktop();
        var mapped = new Mapper().Map(new DeckState { LeftStick = Vector2.One, Buttons = DeckButton.Down }, p, Tick);
        Assert.True(mapped.Keys.Has(0x28));
        Assert.False(mapped.Keys.Has(0x26) || mapped.Keys.Has(0x27));
    }

    [Fact]
    public void FactoryRevisionSlowsCenterAndPreservesUserTuningAndFullRange()
    {
        var config = new AppSettings();
        var profile = config.Selected;
        var original = new StickSettings { Mode = StickMode.RightStick };
        profile.RightStick = original;
        profile.LeftStick = new StickSettings { Mode = StickMode.LeftStick, Sensitivity = 85 };
        config.Validate();
        Assert.Equal(85, profile.LeftStick.Sensitivity);
        Assert.Equal(Curve.Linear, profile.LeftStick.Curve);
        Assert.Equal(Curve.Gentle, profile.RightStick.Curve);
        Assert.True(Tuning.Stick(new(.5f, 0), profile.RightStick).X < Tuning.Stick(new(.5f, 0), original).X);
        Assert.Equal(Vector2.UnitX, Tuning.Stick(Vector2.UnitX, profile.RightStick));
        profile.RightStick = original;
        config.Validate();
        Assert.Same(original, profile.RightStick);
    }

    [Fact]
    public void PointerGlideNeedsIntentAndStopsOnTouchClickOrFocusGap()
    {
        var options = new PointerSettings { Inertia = 60 };
        var p = Profile.Desktop();
        var m = new Mapper();
        MappedFrame At(float x, DeckButton buttons = DeckButton.RightPadTouch, float dt = Tick) =>
            m.Map(new DeckState { RightPad = new(x, 0), Buttons = buttons }, p, dt, options);
        void Flick()
        {
            for (int i = 0; i < 12; i++) At(i * .03f);
            var glide = At(0, 0);
            Assert.Equal(PointerSource.Glide, glide.Pointer);
            Assert.True(glide.MouseX > 0);
        }
        Flick();
        Assert.Equal(0, At(.8f).MouseX);
        Assert.Equal(0, At(0, 0).MouseX);
        Flick();
        Assert.Equal(0, At(0, DeckButton.RightPadClick).MouseX);
        Assert.Equal(0, At(0, 0).MouseX);
        Flick();
        Assert.Equal(0, At(0, 0, .08f).MouseX);
        Flick();
        int coast = Enumerable.Range(0, 200).Sum(_ => At(0, 0).MouseX);
        Assert.InRange(coast, 20, 330);
        Assert.Equal(0, At(0, 0).MouseX);
    }

    [Fact]
    public void DesktopSpeedDependsOnVelocityAndGamesRemainRelative()
    {
        (int pixels, MappedFrame last) Move(Profile p, int samples)
        {
            var mapper = new Mapper();
            int pixels = 0;
            MappedFrame last = default;
            for (int i = 0; i <= samples; i++)
            {
                last = mapper.Map(new DeckState { Buttons = DeckButton.RightPadTouch, RightPad = new(i * .8f / samples, 0) }, p, Tick);
                pixels += last.MouseX;
            }
            return (pixels, last);
        }
        var fine = Move(Profile.Desktop(), 200);
        var quick = Move(Profile.Desktop(), 10);
        var shooter = Move(Profile.Desktop(true), 200);
        Assert.True(fine.last.PixelPointer);
        Assert.False(shooter.last.PixelPointer);
        Assert.InRange(fine.pixels, 214, 233);
        Assert.InRange(quick.pixels, 526, 536);
        Assert.InRange(shooter.pixels, 515, 536);
    }

    [Fact]
    public void TuningAndUnknownOldSettingsValidateBeforeUse()
    {
        var profile = JsonSerializer.Deserialize<Profile>("{}")!;
        var pointer = new PointerSettings { Acceleration = 100, Inertia = -100 };
        profile.DpadReleaseMs = 999;
        profile.ButtonReleaseMs = -123;
        profile.PointerOverride = pointer;
        profile.Validate();
        Assert.Equal((60, 0, 85, 0), (profile.DpadReleaseMs, profile.ButtonReleaseMs, pointer.Acceleration, pointer.Inertia));
    }
}
