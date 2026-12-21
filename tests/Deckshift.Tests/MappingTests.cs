using System.Numerics;

public class MappingTests
{
    private const float Dt = .004f;

    [Theory]
    [InlineData(Curve.Linear,.5f)] [InlineData(Curve.Precise,.25f)]
    [InlineData(Curve.Cubic,.125f)] [InlineData(Curve.Quick,.7071068f)]
    public void StickDeadzoneAndCurve(Curve curve,float output)
    {
        var settings = new StickSettings { Curve=curve,Deadzone=10,Outer=90,InvertY=true };
        Assert.Equal(Vector2.Zero,Tuning.Stick(new(.04f,.06f),settings));
        Assert.Equal(-output,Tuning.Stick(new(0,.5f),settings).Y,5);
        Assert.Equal(1,Tuning.Stick(new(-1,1),settings).Length(),5);
        settings.InvertX=true; settings.AntiDeadzone=20;
        Assert.Equal(-(.2f+.8f*output),Tuning.Stick(new(.5f,0),settings).X,5);
    }

    [Fact]
    public void TriggerStartEndDigitalHairAndRebind()
    {
        var p = new Profile { RightTrigger = new TriggerSettings { Start=10,End=90,Press=60 } };
        var mapper = new Mapper();
        MappedFrame At(float n) => mapper.Map(new DeckState { RightTrigger=n },p,Dt);
        Assert.Equal(0,At(.09f).RightTrigger);
        Assert.Equal(.5f,At(.5f).RightTrigger,4);
        Assert.Equal(1,At(.95f).RightTrigger);
        p.Buttons[DeckButton.R2]=ActionId.L2;
        Assert.Equal(.5f,At(.5f).LeftTrigger,4);
        Assert.Equal(0,At(.5f).RightTrigger);
        p.Buttons[DeckButton.R2]=ActionId.PrimaryClick;
        Assert.False(At(.55f).Keys.Has(1));
        Assert.True(At(.61f).Keys.Has(1));
        p.RightTrigger.HairTrigger=true;
        Assert.True(At(.11f).Keys.Has(1));
        Assert.False(At(.09f).Keys.Has(1));
    }

    [Fact]
    public void LeftAndRightClickShareBindingsWithoutEarlyRelease()
    {
        var mapper=new Mapper(); var p=Profile.Desktop();
        MappedFrame At(float l, float r, DeckButton b=0) =>
            mapper.Map(new DeckState {Buttons=b,LeftTrigger=l,RightTrigger=r},p,Dt);
        var primary=At(0,1); var secondary=At(1,0);
        Assert.True(primary.Keys.Has(1)); Assert.False(primary.Keys.Has(2));
        Assert.True(secondary.Keys.Has(2)); Assert.False(secondary.Keys.Has(1));
        Assert.True(At(1,1, DeckButton.RightPadClick).Keys.Has(1));
        Assert.True(At(0,0, DeckButton.RightPadClick).Keys.Has(1));
        Assert.True(At(0,0, DeckButton.LeftPadClick).Keys.Has(2));
        Assert.Equal(default,At(0,0).Keys);
        Assert.True(At(0,0, DeckButton.R3).Keys.Has(4));
    }

    [Fact]
    public void PressureOverridesClickOnlyWithTouch()
    {
        var p = Profile.Desktop();
        p.RightPad.ClickPressure = 50;
        var sample=new DeckState { RightPressure=.7f,Buttons=DeckButton.RightPadClick };
        Assert.False(new Mapper().Map(sample,p,Dt).Keys.Has(1));
        sample=sample with { Buttons=DeckButton.RightPadTouch };
        Assert.True(new Mapper().Map(sample,p,Dt).Keys.Has(1));
        Assert.False(new Mapper().Map(sample with { RightPressure=.49f },p,Dt).Keys.Has(1));
    }

    [Fact]
    public void TrackpadsMoveAndScrollWithNoTouchdownJump()
    {
        var mapper=new Mapper(); var p=Profile.Desktop();
        var raw=new PointerSettings { RejectJumps=false, Stability=0, Smoothing=0 };
        MappedFrame At(float x, float y) => mapper.Map(new DeckState
        {
            Buttons=DeckButton.RightPadTouch | DeckButton.LeftPadTouch,LeftPad=new(x,y),RightPad=new(x,y)
        },p,Dt,raw);
        var first=At(-1,-1);
        Assert.Equal(0,first.MouseX); Assert.Equal(0,first.MouseY); Assert.Equal(0,first.Wheel);
        var second=At(0,0);
        Assert.Equal(670,second.MouseX); Assert.Equal(-670,second.MouseY); Assert.Equal(9,second.Wheel);
        mapper.Map(default,p,Dt);
        Assert.Equal(0,At(1,1).MouseX);
        p.LeftPad.InvertY=true; p.RightPad.InvertY=true;
        var third=At(0,0); Assert.Equal(-670,third.MouseY); Assert.Equal(9,third.Wheel);
    }

    [Fact]
    public void SteamChordSuppressesShortcutButtonsAndGuide()
    {
        var p=new Profile(); var mapper=new Mapper();
        MappedFrame At(DeckButton b,float trigger=0) => mapper.Map(new DeckState { Buttons=b, RightTrigger=trigger },p,Dt);
        var frame=At(DeckButton.Steam | DeckButton.X,1);
        Assert.Equal(Command.Keyboard,frame.Commands);
        Assert.Equal(PadButtons.None,frame.Buttons);
        Assert.Equal(0,frame.RightTrigger); Assert.True(frame.Keys.Has(1));
        Assert.Equal(Command.None,At(DeckButton.Steam | DeckButton.X).Commands);
        Assert.Equal(PadButtons.None,At(DeckButton.X).Buttons);
        Assert.Equal(PadButtons.None,At(0).Buttons);
        Assert.Equal(PadButtons.X,At(DeckButton.X).Buttons);
        At(0); At(DeckButton.Steam);
        Assert.True(At(0).Has(PadButtons.Guide));
        for(int i=0;i<24;i++) At(0);
        Assert.Equal(PadButtons.None,At(0).Buttons);
        p.SteamShortcuts=false;
        Assert.True(At(DeckButton.Steam | DeckButton.X).Has(PadButtons.Guide|PadButtons.X));
    }

    [Fact]
    public void OverlayAndSwitchFireOncePerPress()
    {
        var p=new Profile(); var mapper=new Mapper();
        p.Buttons[DeckButton.L4]=ActionId.SwitchProfile;
        var both=new DeckState { Buttons=DeckButton.QuickAccess|DeckButton.L4 };
        Assert.Equal(Command.Overlay|Command.NextProfile,mapper.Map(both,p,Dt).Commands);
        for(int i=0;i<50;i++) Assert.Equal(Command.None,mapper.Map(both,p,Dt).Commands);
        mapper.Map(default,p,Dt);
        Assert.Equal(Command.Overlay|Command.NextProfile,mapper.Map(both,p,Dt).Commands);
    }

    [Fact]
    public void GyroRequiresGateAndCanPassThroughNatively()
    {
        var p = new Profile { Output=OutputKind.DualSense };
        p.Motion.Mode=GyroMode.RightStick; p.Motion.Smoothing=0;
        var m = new Mapper();
        var sample = new DeckState { Gyro = new(70,-70,140), Accel=Vector3.UnitY };
        var idle=m.Map(sample,p,Dt);
        Assert.Equal(Vector2.Zero,idle.RightStick); Assert.Equal(sample.Gyro,idle.Gyro);
        var active=m.Map(sample with{ LeftTrigger=1 },p,Dt);
        Assert.Equal(new Vector2(.5f,.5f),active.RightStick);
        p.Motion.Gate=GyroGate.RightTouch; p.Motion.NativeMotion=false;
        p.Motion.Mode=GyroMode.Mouse; p.Motion.InvertX=true;
        var mouse=m.Map(sample with{ Buttons=DeckButton.RightStickTouch },p,Dt);
        Assert.Equal(-5,mouse.MouseX); Assert.Equal(-5,mouse.MouseY);
        Assert.Equal(Vector3.Zero,mouse.Accel); Assert.Equal(Vector3.Zero,mouse.Gyro);
        var released=m.Map(sample,p,Dt);
        Assert.Equal(0,released.MouseX);
    }

    [Theory]
    [InlineData(GyroGate.LeftTrigger,DeckButton.L2)]
    [InlineData(GyroGate.RightTrigger,DeckButton.R2)]
    [InlineData(GyroGate.LeftBumper,DeckButton.L1)]
    [InlineData(GyroGate.RightTouch,DeckButton.RightPadTouch)]
    [InlineData(GyroGate.RightTouch,DeckButton.RightStickTouch)]
    [InlineData(GyroGate.L4,DeckButton.L4)]
    [InlineData(GyroGate.R4,DeckButton.R4)]
    public void GyroGateHonorsButton(GyroGate gate,DeckButton button)
    {
        Assert.False(Tuning.GyroOn(gate,DeckButton.None));
        Assert.True(Tuning.GyroOn(gate,button));
        Assert.True(Tuning.GyroOn(GyroGate.Always,0));
    }

    [Fact]
    public void AutomaticPlayStationPadSplitAndFullSingleSurface()
    {
        var p=new Profile { Output=OutputKind.DualShock4 };
        var sample=new DeckState {Buttons=DeckButton.RightPadTouch|DeckButton.LeftPadTouch|DeckButton.RightPadClick};
        var mapper=new Mapper();
        var contacts=mapper.Map(sample,p,Dt);
        Assert.Equal(new Vector2(.25f,.5f),contacts.LeftTouch);
        Assert.Equal(new Vector2(.75f,.5f),contacts.RightTouch);
        Assert.True(contacts.TouchClick); Assert.False(contacts.Has(PadButtons.R3));
        p.LeftPad.Mode=PadMode.Off;
        var right=mapper.Map(sample,p,Dt);
        Assert.Null(right.LeftTouch); Assert.Equal(new Vector2(.5f,.5f),right.RightTouch);
        p.Output=OutputKind.Xbox360;
        var xbox=mapper.Map(sample,p,Dt);
        Assert.Null(xbox.RightTouch); Assert.True(xbox.Has(PadButtons.R3));
    }

    [Fact]
    public void OppositeDirectionsCancelAndShooterUsesWasd()
    {
        var p=new Profile();
        var frame=new Mapper().Map(new DeckState { Buttons = DeckButton.Up|DeckButton.Down|DeckButton.Right|DeckButton.Left },p,Dt);
        Assert.Equal(PadButtons.None,frame.Buttons);
        var shooter = Profile.Desktop(true);
        frame = new Mapper().Map(new DeckState {LeftStick = new(-1,1),Buttons=DeckButton.A|DeckButton.Y},shooter,Dt);
        Assert.True(frame.Keys.Has('W')); Assert.True(frame.Keys.Has('A')); Assert.True(frame.Keys.Has('E'));
        Assert.True(frame.Keys.Has(32)); Assert.False(frame.Keys.Has('D')); Assert.False(frame.Keys.Has('S'));
        Assert.Equal(Vector2.Zero,frame.LeftStick);
    }

    [Fact]
    public void CalibrationUsesStillSamplesAndRejectsMotion()
    {
        var samples=new CalibrationSampler();
        var state = new DeckState { LeftStick = new(.04f,-.04f), RightStick = new(-.05f,.01f), Gyro = new(1,2,-3) };
        for(int i=0;i<59;i++) samples.Add(state);
        Assert.Null(samples.Result());
        samples.Add(state);
        var cal=Assert.IsType<Calibration>(samples.Result());
        Assert.True(cal.Valid);
        var corrected=cal.Apply(state);
        Assert.InRange(corrected.LeftStick.Length(),0,.0001);
        Assert.InRange(corrected.RightStick.Length(),0,.0001);
        Assert.Equal(Vector3.Zero,corrected.Gyro);
        samples.Add(state with { Gyro = new(19,0,0) });
        Assert.True(samples.Rejected);
        Assert.Null(samples.Result());
    }

    [Fact]
    public void RandomSamplesStayBounded()
    {
        Random rand=new(9081);
        float Value() => 2 * rand.NextSingle()-1;
        var mapper = new Mapper(); var p = new Profile();
        p.Motion.Mode = GyroMode.RightStick;
        for(int i=0;i<5000;i++)
        {
            var sample=new DeckState
            {
                LeftStick=new(Value(),Value()),RightStick=new(Value(),Value()),LeftPad=new(Value(),Value()),
                RightPad=new(Value(),Value()),LeftTrigger=rand.NextSingle(),RightTrigger=rand.NextSingle(),
                Buttons=(DeckButton)(ulong)rand.NextInt64(),Gyro=new(1500*Value(),1500*Value(),1500*Value())
            };
            var result=mapper.Map(sample,p,rand.NextSingle());
            Assert.InRange(result.LeftStick.Length(),0,1.00001f);
            Assert.InRange(result.RightStick.Length(),0,1.00001f);
            Assert.InRange(result.LeftTrigger,0,1);
            Assert.InRange(result.RightTrigger,0,1);
            Assert.False(result.Has(PadButtons.Up|PadButtons.Down));
            Assert.False(result.Has(PadButtons.Left|PadButtons.Right));
        }
    }
}
