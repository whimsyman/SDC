using System.Numerics;

public sealed class BindingRegressionTests
{
    private const float Tick = .004f;
    private static readonly DeckButton[] Buttons = Enum.GetValues<DeckButton>().Where(b => b != 0).ToArray();

    private static DeckState Holding(DeckButton button) => new()
    {
        Buttons = button, LeftTrigger = button == DeckButton.L2 ? 1 : 0, RightTrigger = button == DeckButton.R2 ? 1 : 0
    };

    [Theory]
    [InlineData(OutputKind.Xbox360)] [InlineData(OutputKind.DualShock4)] [InlineData(OutputKind.DualSense)]
    [InlineData(OutputKind.PlayStation2)] [InlineData(OutputKind.PlayStation3)] [InlineData(OutputKind.KeyboardMouse)]
    public void EveryActionWorksFromEveryButtonAndReleases(OutputKind output)
    {
        // Vehicle and precision actions only change how other inputs behave.
        ActionId[] modifiers = [ActionId.None, ActionId.EnterVehicle, ActionId.ToggleDriving, ActionId.Precision];
        foreach (var button in Buttons)
        foreach (var action in Enum.GetValues<ActionId>().Except(modifiers))
        {
            var p = output == OutputKind.KeyboardMouse ? Profile.Desktop() : new Profile { Output = output };
            p.SteamShortcuts = false;
            p.LeftPad.Mode = p.RightPad.Mode = PadMode.Off;
            p.Buttons[button] = action;
            var mapper = new Mapper();
            mapper.Map(default, p, Tick);
            var f = mapper.Map(Holding(button), p, Tick);
            Assert.True(f.Buttons != 0 || f.Keys != default || f.Commands != 0 || f.Wheel != 0 || f.TouchClick || f.Mic ||
                f.LeftTrigger > 0 || f.RightTrigger > 0, $"{button} -> {action} did nothing");
            for (int i = 0; i < 30; i++) f = mapper.Map(default, p, Tick);
            Assert.True(f.Buttons == 0 && f.Keys == default && f.LeftTrigger == 0 && f.RightTrigger == 0 && !f.TouchClick && !f.Mic,
                $"{button} -> {action} stayed held");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReboundDpadDoesNotInterruptStickOrPadDirections(bool fourWay)
    {
        var p = new Profile { FourWayDpad = fourWay };
        p.LeftStick.Mode = StickMode.DPad;
        p.LeftPad.Mode = PadMode.DPad;
        p.Buttons[DeckButton.Up] = ActionId.KeyF;
        var stick = new DeckState { LeftStick = new(1, 0), Buttons = DeckButton.Up };
        var f = new Mapper().Map(stick, p, Tick);
        Assert.Equal(PadButtons.Right, f.Buttons);
        Assert.True(f.Keys.Has('F'));
        var pad = new DeckState { LeftPad = new(1, 0), Buttons = DeckButton.Up | DeckButton.LeftPadTouch };
        Assert.Equal(PadButtons.Right, new Mapper().Map(pad, p, Tick).Buttons);

        // A D-pad press which still sends a direction keeps priority over both.
        Assert.Equal(PadButtons.Left, new Mapper().Map(stick with { Buttons = DeckButton.Left }, p, Tick).Buttons);
        Assert.Equal(PadButtons.Left, new Mapper().Map(pad with { Buttons = DeckButton.Left | DeckButton.LeftPadTouch }, p, Tick).Buttons);
    }

    [Fact]
    public void ReboundDpadDoesNotInterruptArrowKeys()
    {
        var p = Profile.Desktop();
        p.Buttons[DeckButton.Up] = ActionId.VolumeUp;
        var f = new Mapper().Map(new DeckState { LeftStick = new(1, 0), Buttons = DeckButton.Up }, p, Tick);
        Assert.True(f.Keys.Has(0x27) && f.Keys.Has(0xAF));
        f = new Mapper().Map(new DeckState { LeftStick = new(1, 0), Buttons = DeckButton.Down }, p, Tick);
        Assert.True(f.Keys.Has(0x28) && !f.Keys.Has(0x27));
    }

    [Fact]
    public void AnyButtonPressedWithSteamCancelsGuide()
    {
        var p = new Profile();
        foreach (var button in Buttons.Where(b => b is not (DeckButton.Steam or
            DeckButton.LeftPadTouch or DeckButton.LeftStickTouch or DeckButton.RightStickTouch)))
        {
            var mapper = new Mapper();
            mapper.Map(new DeckState { Buttons = DeckButton.Steam }, p, Tick);
            var held = Holding(button);
            for (int i = 0; i < 10; i++) mapper.Map(held with { Buttons = held.Buttons | DeckButton.Steam }, p, Tick);
            mapper.Map(new DeckState { Buttons = DeckButton.Steam }, p, Tick);
            Assert.False(mapper.Map(default, p, Tick).Has(PadButtons.Guide), button + " still opened Guide");
        }
    }

    [Fact]
    public void SteamTapWorksWithRestingThumbsAndPointerUseCancelsIt()
    {
        const DeckButton rest = DeckButton.RightPadTouch | DeckButton.LeftStickTouch | DeckButton.RightStickTouch;
        var p = new Profile();
        var mapper = new Mapper();
        MappedFrame At(DeckButton buttons, float x = 0) =>
            mapper.Map(new DeckState { Buttons = buttons | rest, RightPad = new(x, 0) }, p, Tick);
        At(0);
        for (int i = 0; i < 20; i++) At(DeckButton.Steam);
        Assert.True(At(0).Has(PadButtons.Guide));
        for (int i = 0; i < 30; i++) At(0);
        for (int i = 0; i < 40; i++) At(DeckButton.Steam, i * .01f);
        Assert.False(At(0, .4f).Has(PadButtons.Guide));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReleasingASteamLayerTriggerDoesNotPullItInTheGame(bool left)
    {
        var p = new Profile();
        var mapper = new Mapper();
        MappedFrame At(float pull, DeckButton buttons = 0) => mapper.Map(new DeckState
            { Buttons = buttons, LeftTrigger = left ? pull : 0, RightTrigger = left ? 0 : pull }, p, Tick);
        float Output(MappedFrame f) => left ? f.LeftTrigger : f.RightTrigger;
        At(1, DeckButton.Steam);
        // The last 2% ends the hold, so a trigger that never rests at exactly zero can't stay off.
        for (float pull = 1; pull > 0; pull -= .01f) Assert.InRange(Output(At(pull)), 0, .02f);
        At(0);
        Assert.InRange(Output(At(.1f)), .05f, .1f);

        // Pulling again before a full release must still work.
        At(1, DeckButton.Steam);
        At(.1f);
        Assert.Equal(1, Output(At(1)));
    }

    private static int AimWhileFiring(Profile p, Func<bool, DeckState> hold)
    {
        var mapper = new Mapper();
        int total = 0;
        for (int i = 0; i < 100; i++)
        {
            var s = hold(i / 12 % 2 == 1);
            total += mapper.Map(s with { Buttons = s.Buttons | DeckButton.RightPadTouch, RightPad = new(-.4f + i * .004f, 0) }, p, Tick).MouseX;
        }
        return total;
    }

    [Fact]
    public void FiringDoesNotFreezeAimInGameLayouts()
    {
        var p = Profile.Desktop(true);
        int idle = AimWhileFiring(p, _ => default);
        Assert.InRange(idle, 200, 300);
        Assert.Equal(idle, AimWhileFiring(p, down => new() { RightTrigger = down ? 1 : 0 }));
        Assert.Equal(idle, AimWhileFiring(p, down => new() { LeftTrigger = down ? 1 : 0 }));
        Assert.Equal(idle, AimWhileFiring(p, down => new() { Buttons = down ? DeckButton.LeftPadClick : 0 }));
        // Pressing the pad you aim with moves the finger. That guard stays.
        Assert.True(AimWhileFiring(p, down => new() { Buttons = down ? DeckButton.RightPadClick : 0 }) < idle);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DirectionsHoldSteadyAtTheirBorders(bool fourWay)
    {
        int Changes(Action<Profile> setup, Func<Vector2, DeckState> at, Vector2 center)
        {
            var p = new Profile { FourWayDpad = fourWay };
            setup(p);
            var random = new Random(7);
            var mapper = new Mapper();
            int changes = 0;
            (PadButtons, HeldKeys)? last = null;
            for (int i = 0; i < 500; i++)
            {
                var noise = new Vector2(random.NextSingle() - .5f, random.NextSingle() - .5f) * .02f;
                var f = mapper.Map(at(center + noise), p, Tick);
                if (last is { } old && old != (f.Buttons, f.Keys)) changes++;
                last = (f.Buttons, f.Keys);
            }
            return changes;
        }
        foreach (var center in new Vector2[] { new(.62f, .62f), new(.36f, .825f), new(.825f, -.36f), new(0, .4f), new(0, .54f) })
        {
            Assert.InRange(Changes(p => p.LeftStick.Mode = StickMode.DPad, v => new() { LeftStick = v }, center), 0, 2);
            Assert.InRange(Changes(p => p.LeftStick.Mode = p.RightStick.Mode = StickMode.DPad, v => new() { LeftStick = v }, center), 0, 2);
            Assert.InRange(Changes(p => p.LeftStick.Mode = StickMode.Wasd, v => new() { LeftStick = v }, center), 0, 2);
            Assert.InRange(Changes(p => p.LeftPad.Mode = PadMode.DPad,
                v => new() { LeftPad = v, Buttons = DeckButton.LeftPadTouch }, center), 0, 2);
        }
    }

    [Fact]
    public void DesktopKeepsItsPointerAndOnlyDesktopRepeatsKeys()
    {
        MappedFrame At(Profile p, DeckButton buttons) => new Mapper().Map(new DeckState { Buttons = buttons }, p, Tick);
        var desktop = Profile.Desktop();
        Assert.True(At(desktop, DeckButton.RightPadTouch).PixelPointer);
        Assert.True(At(desktop, DeckButton.RightPadTouch | DeckButton.Steam).PixelPointer);
        Assert.False(At(new Profile(), DeckButton.RightPadTouch | DeckButton.Steam).PixelPointer);
        Assert.True(At(desktop, DeckButton.Down).RepeatKeys);
        Assert.False(At(desktop, DeckButton.Down | DeckButton.Steam).RepeatKeys);
        Assert.False(At(Profile.Desktop(true), DeckButton.Down).RepeatKeys);
        Assert.False(At(new Profile(), DeckButton.Down).RepeatKeys);
    }
}
