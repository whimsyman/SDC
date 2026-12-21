using System.Buffers.Binary;

public sealed class HapticTests
{
    private readonly HapticMixer _mixer = new();
    private readonly Profile _p = new() { Rumble = 100, Haptics = new() { Touch = 100, BoostQuiet = false } };
    private HapticCommand At(long now, DeckButton buttons = 0, byte left = 0, byte right = 0, int wheel = 0,
        HapticDevice device = HapticDevice.SteamDeck) =>
        _mixer.Step(device, _p, new(new(left, right)), new DeckState { Buttons = buttons }, new MappedFrame { Wheel = wheel }, now);

    [Theory]
    [InlineData(DeckButton.LeftPadClick, 1)]
    [InlineData(DeckButton.RightPadClick, 0)]
    [InlineData(DeckButton.LeftPadClick | DeckButton.RightPadClick, 2)]
    public void NativePulseGoesToTheCorrectPadAndReleaseCannotCancelIt(DeckButton buttons, byte side)
    {
        var pulse = At(100, buttons);
        Assert.Equal(FeedbackWrite.Pulse, pulse.Write);
        Assert.Equal(HapticSource.PadClick, pulse.Source);
        var packet = pulse.DeckReport();
        Assert.Equal(65, packet.Length);
        Assert.Equal(new byte[] { 0, 0x8f, 8, side }, packet[..4]);
        Assert.Equal(1020, BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(4)));
        Assert.Equal(1420, BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(6)));
        Assert.Equal(4, BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(8)));
        Assert.Equal(4, packet[10]);
        Assert.All(packet[11..], x => Assert.Equal(0, x));
        Assert.Equal(default, At(104));
        Assert.Equal(HapticSource.PadClick, _mixer.Status.Source);
        Assert.Equal(default, At(211));
        Assert.Equal(HapticSource.Idle, _mixer.Status.Source);
    }

    [Theory]
    [InlineData(OutputKind.Xbox360)] [InlineData(OutputKind.DualShock4)] [InlineData(OutputKind.DualSense)]
    [InlineData(OutputKind.PlayStation2)] [InlineData(OutputKind.PlayStation3)] [InlineData(OutputKind.KeyboardMouse)]
    public void LocalFeedbackWorksEvenIfTheGameNeverSendsRumble(OutputKind kind)
    {
        _p.Output = kind;
        Assert.Equal(HapticSource.Button, At(1, DeckButton.A).Source);
        Assert.Equal(default, At(5, DeckButton.A));
        Assert.Equal(HapticSource.Scroll, At(45, wheel: 1).Source);
        var trigger = _mixer.Step(HapticDevice.SteamDeck, _p, default, new DeckState { LeftTrigger = .5f }, default, 200);
        Assert.Equal(HapticSource.Trigger, trigger.Source);
        Assert.True(trigger.Levels.Left > 0 && trigger.Levels.Right == 0);
        Assert.Equal(default, At(240));
        _p.TapFeedback = false;
        Assert.Equal(default, At(300, DeckButton.RightPadClick));
        Assert.Equal(HapticSource.Game, At(400, left: 160).Source);
    }

    [Fact]
    public void MotorPriorityRefreshStopAndAutomaticLocalFallback()
    {
        Assert.Equal(new MotorLevels(25, 92), At(100, DeckButton.LeftPadClick, 25, 92).Levels);
        Assert.Equal(default, At(115, right: 200));
        Assert.Equal(new MotorLevels(0, 200), At(150, right: 200).Levels);
        Assert.Equal(default, At(201, right: 200));
        Assert.Equal(FeedbackWrite.Rumble, At(330, right: 200).Write);
        Assert.Equal(new HapticCommand(FeedbackWrite.Rumble, default), At(334));
        Assert.Equal(default, At(338, DeckButton.X));
        At(342);
        Assert.Equal(HapticSource.Button, At(1850, DeckButton.X).Source);
    }

    [Fact]
    public void PerSideGainsMasterAndGameGainAreIndependent()
    {
        _p.Haptics.Left = 0;
        _p.Haptics.Right = 50;
        _p.Haptics.Game = 50;
        _p.Rumble = 80;
        var command = At(100, left: 255, right: 200);
        Assert.Equal(new MotorLevels(0, 40), command.Levels);
        Assert.Equal(new MotorLevels(255, 200), _mixer.Status.Game);
        var report = command.DeckReport();
        Assert.Equal(0xeb, report[1]);
        Assert.Equal(0, BinaryPrimitives.ReadUInt16LittleEndian(report.AsSpan(6)));
        Assert.Equal(40 * 257, BinaryPrimitives.ReadUInt16LittleEndian(report.AsSpan(8)));
        _p.Rumble = 0;
        Assert.Equal(new HapticCommand(FeedbackWrite.Rumble, default), At(104, right: 255));
        _mixer.Test(HapticSide.Both, 110);
        Assert.Equal(default, At(112, DeckButton.A));
    }

    [Fact]
    public void MotorFallbackFinishesAReleasedClickAndStops()
    {
        _p.Haptics.MotorTaps = true;
        var first = At(10, DeckButton.RightPadClick);
        Assert.Equal(FeedbackWrite.Rumble, first.Write);
        Assert.Equal(new MotorLevels(0, 255), first.Levels);
        Assert.Equal(default, At(14));
        Assert.Equal(new HapticCommand(FeedbackWrite.Rumble, default), At(58));
        Assert.Equal(default, At(62));
        _p.Haptics.MotorTaps = false;
        _mixer.PreferMotorTaps = true;
        Assert.Equal(FeedbackWrite.Rumble, At(72, DeckButton.LeftPadClick).Write);
    }

    [Theory]
    [InlineData(HapticSide.Left, 220, 0)] [InlineData(HapticSide.Right, 0, 220)] [InlineData(HapticSide.Both, 220, 220)]
    public void UserTestsWorkWithoutGameOutputAndCancelOnHandoff(HapticSide side, byte left, byte right)
    {
        _p.TapFeedback = false;
        _mixer.Test(side, 1500);
        Assert.Equal(new MotorLevels(left, right), At(1501).Levels);
        Assert.Equal(HapticSource.Test, _mixer.Status.Source);
        _mixer.Cancel();
        Assert.Equal(new HapticCommand(FeedbackWrite.Rumble, default), At(1510));
        Assert.Equal(default, At(1514, DeckButton.LeftPadClick, 245, device: HapticDevice.None));
    }

    [Fact]
    public void ShortXboxEffectsSurviveResetsBetweenDeckSamples()
    {
        var game = new GameMotors();
        game.Xbox(165, 70, 990);
        game.Xbox(0, 0, 991);
        game.Xbox(0, 0, 1004);
        Assert.Equal(new MotorLevels(165, 70), game.Read(1006).Levels);
        Assert.Equal(new MotorLevels(165, 70), game.Read(1029).Levels);
        Assert.False(game.Read(1030).Levels.Active);
        game.Xbox(180, 0, 1100);
        game.Xbox(0, 210, 1103);
        game.Xbox(0, 0, 1104);
        Assert.Equal(new MotorLevels(0, 210), game.Read(1110).Levels);
        game.Clear();
        Assert.False(game.Read(1111).Levels.Active);
        game.Xbox(11, 61, 1200);
        Assert.Equal(new MotorLevels(11, 61), game.Read(1500).Levels);
        game.Xbox(0, 0, 1501);
        Assert.False(game.Read(1501).Levels.Active);
    }

    [Fact]
    public void DualSenseLedUpdateDoesNotStopVibrationAndStaleCommandsExpire()
    {
        var feed = new GameMotors();
        feed.DualSense(3, 0, 213, 57, 1000);
        feed.DualSense(0, 0, 0, 0, 1100);
        Assert.Equal(new MotorLevels(213, 57), feed.Read(1190).Levels);
        feed.DualSense(0, 4, 96, 88, 1200);
        Assert.Equal(new MotorLevels(96, 88), feed.Read(1300).Levels);
        Assert.False(feed.Read(13300).Levels.Active);
        feed.Set(255, 255, 13400);
        feed.Clear();
        Assert.False(feed.Read(13401).Levels.Active);
    }

    [Fact]
    public void DualSenseVoiceCoilPeaksReachTheCorrectSideWithoutSticking()
    {
        var feed = new GameMotors();
        feed.VoiceCoils([0, 128, 0, 0, 0, 128, 1, 0], 500);
        Assert.Equal(new GameFeedback(new(255, 0), HapticSource.DualSense), feed.Read(500));
        feed.VoiceCoils([1, 0, 0, 64], 508);
        Assert.Equal(new MotorLevels(255, 252), feed.Read(510).Levels);
        feed.VoiceCoils([0, 0, 0, 0], 515);
        feed.VoiceCoils([0, 0, 255], 524);
        Assert.InRange(feed.Read(550).Levels.Left, 126, 128);
        Assert.Equal(0, feed.Read(575).Levels.Left);
        Assert.True(feed.Read(575).Levels.Right > 0);
        Assert.False(feed.Read(583).Levels.Active);
    }

    [Fact]
    public void NewSettingsWorkOnOldProfilesAndClampCorruptValues()
    {
        var p = System.Text.Json.JsonSerializer.Deserialize<Profile>("""{"Rumble":61,"TapFeedback":false}""")!;
        p.Validate();
        Assert.Equal(61, p.Rumble);
        Assert.False(p.TapFeedback);
        Assert.Equal(100, p.Haptics.Game);
        p.Haptics.Left = -100;
        p.Haptics.Touch = 150;
        p.Haptics.Buttons = (ButtonFeedback)99;
        var config = new AppSettings { Profiles = [p], Pointer = new() { StickCenter = 90, Smoothing = -1, PadSpeed = -1 } };
        config.Validate();
        Assert.Equal((0, 100, ButtonFeedback.Auto), (p.Haptics.Left, p.Haptics.Touch, p.Haptics.Buttons));
        Assert.Equal((40, 0, 20), (config.Pointer.StickCenter, config.Pointer.Smoothing, config.Pointer.PadSpeed));
    }

    [Fact]
    public void WiredDs3RequiresFullIdentificationAndOnlyUsesTimedMotors()
    {
        const string name = "PLAYSTATION(R)3 Controller";
        bool Selected(string manufacturer, int length = 49, bool native = true) =>
            ExternalInput.IsWiredDualShock3(0x054c, 0x0268, manufacturer, name, length, native);
        Assert.True(Selected("Sony"));
        Assert.False(Selected("ShanWan"));
        Assert.False(Selected("Sony", 64));
        Assert.False(Selected("Sony", native: false));
        Assert.False(ExternalInput.IsWiredDualShock3(0x1234, 0x0268, "Sony", name, 49, true));
        var data = ExternalInput.DualShock3Motors(new(123, 55));
        Assert.Equal(49, data.Length);
        Assert.Equal(new byte[] { 1, 1, 20, 1, 20, 123 }, data[..6]);
        Assert.Equal(new byte[4], ExternalInput.DualShock3Motors(default)[2..6]);
    }

    [Fact]
    public void VibrationCanUseBoundedPulseTrainsWithIndependentMotorLevels()
    {
        _p.Haptics.PulseRumble = true;
        var command = At(100, left: 177);
        Assert.Equal(FeedbackWrite.Pulse, command.Write);
        Assert.Equal(HapticSource.Game, command.Source);
        Assert.Equal(17, command.DeckReport()[8]);
        Assert.Equal(default, At(149, left: 188));
        Assert.Equal(new MotorLevels(0, 99), At(150, right: 99).Levels);
        Assert.Equal(default, At(154));
        Assert.Equal(default, At(254));
        Assert.Equal(FeedbackWrite.Rumble, At(299, left: 177, device: HapticDevice.DirectInput).Write);
    }
}
