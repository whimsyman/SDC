using System.Numerics;

public sealed class LibraryAndOwnershipTests
{
    [Theory]
    [InlineData("C:\\Steam\\steamapps\\common\\Game\\Run.exe", true)]
    [InlineData("D:\\Games\\SteamApps\\COMMON\\Game\\Bin\\Game.exe", true)]
    [InlineData("Y:/Games/steamapps/common/Action/action.exe", true)]
    [InlineData("C:\\Steam\\steamapps\\commonality\\Other.exe", false)]
    [InlineData("C:\\Othersteamapps\\common\\Game.exe", false)]
    [InlineData("D:\\Games\\Steam.exe", false)]
    public void OnlyClassifySteamLibraryFolders(string path, bool expected) =>
        Assert.Equal(expected, InputRouting.SteamLibrary(path));

    [Theory]
    [InlineData("t6sp.exe")]
    [InlineData("T6MP.EXE")]
    [InlineData("t6zm.exe")]
    public void KnownBlackOpsModesCanUseSteamEvenIfThePathIsUnavailable(string name)
    {
        Assert.True(InputRouting.BlackOpsII(name));
        Assert.False(InputRouting.BlackOpsII("renamed-" + name));
        var settings = new AppSettings();
        Assert.Equal(InputRoute.SteamGame, InputRouting.Choose(settings, settings.Selected,
            new() { SteamOpen = true, SteamGame = InputRouting.BlackOpsII(name) }));
    }

    [Fact]
    public void AutomaticHandsOffOnlyWhenNeededAndHonorsLinkedPresets()
    {
        var settings = new AppSettings();
        var profile = settings.Selected;
        InputRoute Route(bool steamOpen = true, bool menu = false, bool game = false, bool linked = false, bool local = false, bool shell = false) =>
            InputRouting.Choose(settings, profile, new() { SteamOpen = steamOpen, SteamMenu = menu, SteamGame = game,
                Linked = linked, Local = local, Desktop = shell });
        Assert.Equal(InputRoute.Sdc, Route());
        Assert.Equal(InputRoute.NativeDesktop, Route(shell: true));
        Assert.Equal(InputRoute.Sdc, Route(shell: true, local: true));
        Assert.Equal(InputRoute.SteamMenu, Route(menu: true));
        Assert.Equal(InputRoute.SteamGame, Route(game: true));
        Assert.Equal(InputRoute.Sdc, Route(game: true, linked: true));
        Assert.Equal(InputRoute.Sdc, Route(game: true, local: true));
        Assert.Equal(InputRoute.Sdc, Route(steamOpen: false, game: true));
        profile.Output = OutputKind.DualSense;
        Assert.Equal(InputRoute.Sdc, Route(game: true, linked: true));
        settings.SteamGames = false;
        settings.NativeDesktop = false;
        Assert.Equal(InputRoute.Sdc, Route(game: true));
        Assert.Equal(InputRoute.Sdc, Route(shell: true));
        settings.SteamGames = true;
        profile.Output = OutputKind.KeyboardMouse;
        Assert.Equal(InputRoute.Sdc, Route(game: true));
        profile.Output = OutputKind.Xbox360;
        settings.Source = new InputSource(InputLayout.PS3Usb);
        Assert.Equal(InputRoute.Sdc, Route(game: true));
        settings.YieldToSteam = true;
        Assert.Equal(InputRoute.SteamAlways, Route(game: true, linked: true));
        Assert.Equal(InputRoute.Sdc, Route(steamOpen: false, game: true));
        profile.Output = OutputKind.SteamInput;
        Assert.Equal(InputRoute.SteamProfile, Route(steamOpen: false));
    }

    [Theory]
    [InlineData("Steam.exe")]
    [InlineData("SteamWebHelper.exe")]
    [InlineData("gameoverlayui.exe")]
    public void RecognizesSteamWindowsOnlyByExactName(string name)
    {
        Assert.True(InputRouting.SteamInterface(name));
        Assert.False(InputRouting.SteamInterface("Other" + name));
    }

    [Theory]
    [InlineData(OutputKind.Xbox360)]
    [InlineData(OutputKind.DualSense)]
    [InlineData(OutputKind.DualShock4)]
    [InlineData(OutputKind.PlayStation3)]
    [InlineData(OutputKind.PlayStation2)]
    public void EveryPlayStyleIsEditableAndIndependentOnEveryGamepad(OutputKind output)
    {
        foreach (var style in Enum.GetValues<PlayStyle>())
        {
            var preset = PresetLibrary.Gamepad(output, style);
            preset.Games.Add("GameA.exe");
            preset.PointerOverride = new PointerSettings { PadSpeed = 52 };
            var copy = PresetLibrary.Copy(preset);
            copy.Validate();
            Assert.Empty(copy.Games);
            Assert.NotEqual(preset.Id, copy.Id);
            Assert.Equal(output, copy.Output);
            copy.PointerOverride!.PadSpeed = 180;
            copy.Buttons[DeckButton.A] = ActionId.None;
            Assert.Equal(52, preset.PointerOverride.PadSpeed);
            Assert.Equal(ActionId.A, preset.Binding(DeckButton.A));
            if (style == PlayStyle.Retro)
            {
                var result = new Mapper().Map(new DeckState { LeftStick = Vector2.One }, copy, .004f);
                Assert.Equal(PadButtons.Up, result.Buttons);
                Assert.Equal(Vector2.Zero, result.LeftStick);
            }
            if (style == PlayStyle.Gyro)
            {
                Assert.False(copy.Motion.NativeMotion);
                Assert.Equal(GyroMode.RightStick, copy.Motion.Mode);
            }
        }
    }

    [Fact]
    public void MultipleGameLinksMoveAtomicallyAndReturnToPreferredProfile()
    {
        var settings = new AppSettings();
        var defaultProfile = settings.Selected;
        var racer = PresetLibrary.Gamepad(OutputKind.DualSense, PlayStyle.Racing);
        settings.Profiles.Add(racer);
        PresetLibrary.Assign(settings, racer, ["racer", "racer.exe", "Racer.EXE", "race_online.exe"]);
        Assert.Equal(2, racer.Games.Count);
        Assert.Same(racer, settings.ForGame("RACER.EXE"));
        Assert.Same(defaultProfile, settings.ForGame("unknown.exe"));
        PresetLibrary.Assign(settings, defaultProfile, ["Racer.exe"]);
        Assert.Same(defaultProfile, settings.ForGame("racer.exe"));
        Assert.Single(racer.Games);
        Assert.Throws<InvalidDataException>(() => PresetLibrary.Assign(settings, defaultProfile, ["race_online.exe", "invalid/name.exe"]));
        Assert.Same(racer, settings.ForGame("race_online.exe"));
        var copy = SettingsFile.Clone(settings);
        copy.Validate();
        Assert.Equal(OutputKind.DualSense, copy.ForGame("race_online.exe").Output);
    }

    [Theory]
    [InlineData("SDC.exe")]
    [InlineData("DeckManager")]
    [InlineData(@"C:\Users\private\game.exe")]
    [InlineData(".exe")]
    [InlineData("*.exe")]
    [InlineData("bad|name.exe")]
    public void LinksRejectPathsAndSuiteExecutables(string file) =>
        Assert.Throws<InvalidDataException>(() => PresetLibrary.Executable(file));

    [Fact]
    public void NoNamesKeysLogsIdentifiersOrGameTitlesAppearInPublicData()
    {
        var meter = new InputMeter();
        var profile = new Profile { Name = "PERSONAL_NAME", Games = ["PRIVATE_GAME.exe"] };
        var raw = new DeckState { Buttons = DeckButton.Up | DeckButton.X };
        var frame = new Mapper().Map(raw, profile, .004f);
        for (int i=0; i<100; i++)
            meter.Sample(raw, frame, profile, InputRoute.Sdc, true, true, false, false, 0, false, true, false, false);
        var totals = meter.Totals;
        Assert.Equal(1, totals.RawFace);
        Assert.Equal(1, totals.SentFace);
        Assert.Equal(1, totals.RawDpad);
        Assert.Equal(1, totals.SentDpad);
        Assert.Equal(1, totals.GameRumbles);
        Assert.Equal(InputFinding.None, totals.Finding);
        var report = new HealthReport(totals, ReportTopic.DoubleInput);
        Assert.StartsWith("https://github.com/whimsyman/SDC/issues/new?", report.Draft);
        Assert.DoesNotContain("PRIVATE_GAME", report.Body);
        Assert.DoesNotContain("PERSONAL_NAME", report.Body);
        Assert.DoesNotContain("DeckButton", report.Body);
        Assert.DoesNotContain(Environment.UserName + "\\", report.Body);
        Assert.True(report.Draft.Length < 2000);
    }

    [Fact]
    public void SteamPressesHaveNoVirtualOutputAndConsentIsExplicit()
    {
        var meter = new InputMeter();
        for (int i=0; i<3; i++)
        {
            meter.Sample(new DeckState { Buttons = DeckButton.A }, default, new(), InputRoute.SteamGame, false, true, false,
                false, 0, false, false, false, false);
            meter.Sample(default, default, new(), InputRoute.SteamGame, false, true, false,
                false, 0, false, false, false, false);
        }
        var totals = meter.Totals;
        Assert.Equal(3, totals.HandedPresses);
        Assert.Equal(1, totals.Handoffs);
        Assert.Equal(0, totals.SentFace);
        Assert.Equal(0, totals.RawFace);
        var now = DateTimeOffset.UtcNow;
        var finding = InputFinding.ContactBounce;
        Assert.False(new ReportConsent().CanSend(finding, now));
        var consent = new ReportConsent { Accepted = ReportConsent.Schema, Account = "test-user" };
        Assert.False(consent.CanSend(InputFinding.None, now));
        Assert.True(consent.CanSend(finding, now));
        Assert.False((consent with { LastAttempt = now.AddHours(-23) }).CanSend(finding, now));
        Assert.False((consent with { LastRelease = ReleaseVersion.Current.ToString(), LastFinding = finding }).CanSend(finding, now));
        Assert.False((consent with { Accepted = 0 }).CanSend(finding, now));
        Assert.False(consent.Disable().CanSend(finding, now));
    }
}
