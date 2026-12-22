using System.Numerics;

public sealed class SteamAndDesktopTests
{
    private static InputRoute Route(RouteContext now, Action<AppSettings>? change = null)
    {
        var settings = new AppSettings();
        change?.Invoke(settings);
        return InputRouting.Choose(settings, settings.Selected, now with { SteamOpen = true });
    }

    [Fact]
    public void AGameAlwaysHasExactlyOneController()
    {
        // Steam Input on: Steam supplies the controller.
        Assert.Equal(InputRoute.SteamGame, Route(new() { SteamGame = true }));
        // Steam Input off for this game: SDC must not step aside, or nothing supplies one.
        Assert.Equal(InputRoute.Sdc, Route(new() { SteamGame = true, SteamInputOff = true }));
        // Steam ignores the Deck: SDC runs its menus and every game.
        Assert.Equal(InputRoute.Sdc, Route(new() { SteamGame = true, DeckHidden = true }));
        Assert.Equal(InputRoute.Sdc, Route(new() { SteamMenu = true, DeckHidden = true }));
        Assert.Equal(InputRoute.NativeDesktop, Route(new() { SteamMenu = true, DeckHidden = true, Desktop = true }));
        // The gamepad has to exist while the game starts from Steam's window, not just afterwards.
        Assert.False(Route(new() { SteamMenu = true, SteamInputOff = true, Desktop = true }).Steam());
        // Choosing Steam stays a choice.
        Assert.Equal(InputRoute.SteamAlways, Route(new() { SteamGame = true, DeckHidden = true }, s => s.YieldToSteam = true));
        Assert.Equal(InputRoute.SteamProfile, Route(new() { DeckHidden = true }, s => s.Selected.Output = OutputKind.SteamInput));
    }

    [Fact]
    public void ProtectedWindowsUseTheDecksOwnMouseInEveryProfile()
    {
        foreach (var output in Enum.GetValues<OutputKind>().Where(o => o != OutputKind.SteamInput))
            foreach (bool local in new[] { false, true })
                Assert.Equal(InputRoute.NativeDesktop, Route(new() { Protected = true, Local = local, Desktop = true },
                    s => { s.Selected.Output = output; s.NativeDesktop = false; }));
        Assert.Equal(InputRoute.Sdc, Route(new() { Protected = true }, s => s.Source = new InputSource(InputLayout.PS3Usb)));
    }

    [Theory]
    [InlineData("explorer.exe", true, Surface.Desktop)]
    [InlineData("Taskmgr.exe", false, Surface.Desktop)]
    [InlineData("notepad.exe", false, Surface.Desktop)]
    [InlineData("chrome.exe", false, Surface.Desktop)]
    [InlineData("msedge.exe", true, Surface.Mixed)] // Cloud games run here.
    [InlineData("vlc.exe", true, Surface.Desktop)]
    [InlineData("steamwebhelper.exe", false, Surface.Desktop)]
    [InlineData("steamwebhelper.exe", true, Surface.Game)] // Big Picture
    [InlineData("indie.exe", true, Surface.Game)]
    [InlineData("indie.exe", false, Surface.Desktop)]
    public void MouseControlsReachEveryWindowedApp(string name, bool fullscreen, Surface expected) =>
        Assert.Equal(expected, InputRouting.SurfaceOf(new(name, Fullscreen: fullscreen), false));

    [Fact]
    public void KnownGamesKeepTheirGamepadInAWindow()
    {
        Assert.Equal(Surface.Mixed, InputRouting.SurfaceOf(new("game.exe", SteamLibrary: true), false));
        Assert.Equal(Surface.Mixed, InputRouting.SurfaceOf(new("game.exe", GameLibrary: true), false));
        Assert.Equal(Surface.Mixed, InputRouting.SurfaceOf(new("javaw.exe", KnownGame: true), false));
        Assert.Equal(Surface.Game, InputRouting.SurfaceOf(new("game.exe", SteamLibrary: true, Fullscreen: true), false));
        Assert.Equal(Surface.Game, InputRouting.SurfaceOf(new("indie.exe"), true));
        Assert.Equal(Surface.Game, InputRouting.SurfaceOf(new("t6mp.exe"), false));
    }

    [Theory]
    [InlineData(@"C:\Program Files\Epic Games\Fortnite\Game.exe", true)]
    [InlineData(@"C:\Program Files (x86)\Epic Games\Launcher\Portal\Binaries\Win64\EpicGamesLauncher.exe", false)]
    [InlineData(@"D:\XboxGames\Halo\Content\Halo.exe", true)]
    [InlineData(@"C:\GOG Games\Old\old.exe", true)]
    [InlineData(@"C:\Steam\steamapps\common\Game\Run.exe", true)]
    [InlineData(@"C:\Program Files\Notepad++\notepad++.exe", false)]
    [InlineData("", false)]
    public void RecognizesGameStoreFolders(string path, bool expected) => Assert.Equal(expected, InputRouting.GameLibrary(path));

    [Fact]
    public void TrackpadMouseLeavesTheGamepadAlone()
    {
        var game = new Profile();
        var mixed = game.WithTrackpadMouse();
        Assert.NotSame(game, mixed);
        Assert.Equal(game.Id, mixed.Id);
        foreach (var button in Enum.GetValues<DeckButton>().Where(b => b is not (DeckButton.None or DeckButton.RightPadClick)))
        {
            var raw = new DeckState { Buttons = button, LeftStick = new(.6f, -.4f), RightStick = new(.3f, .7f), LeftTrigger = .5f };
            var (before, after) = (new Mapper().Map(raw, game, .004f), new Mapper().Map(raw, mixed, .004f));
            Assert.Equal(before.Buttons, after.Buttons);
            Assert.Equal((before.LeftStick, before.RightStick, before.LeftTrigger, before.RightTrigger),
                (after.LeftStick, after.RightStick, after.LeftTrigger, after.RightTrigger));
        }
        int Travel(Profile p)
        {
            var mapper = new Mapper();
            int x = 0;
            for (int i = 0; i < 60; i++)
                x += mapper.Map(new DeckState { Buttons = DeckButton.RightPadTouch, RightPad = new Vector2(-.5f + i * .015f, 0) }, p, .004f).MouseX;
            return x;
        }
        Assert.Equal(0, Travel(game));
        Assert.True(Travel(mixed) > 50);
        Assert.True(new Mapper().Map(new DeckState { Buttons = DeckButton.RightPadClick }, mixed, .004f).Keys.Has(1));
        // Anything chosen by the user stays exactly as it was.
        game.RightPad.Mode = PadMode.Off;
        Assert.Same(game, game.WithTrackpadMouse());
        foreach (var output in new[] { OutputKind.DualSense, OutputKind.KeyboardMouse })
            Assert.Equal(output, new Profile { Output = output }.WithTrackpadMouse().Output);
        var custom = new Profile();
        custom.Buttons[DeckButton.RightPadClick] = ActionId.A;
        Assert.Equal(ActionId.A, custom.WithTrackpadMouse().Binding(DeckButton.RightPadClick));
    }

    private const string Steam = "\"InstallConfigStore\"\n{\n\t\"Software\"\n\t{\n\t\t\"Valve\"\n\t\t{\n\t\t\t\"Name\"\t\t\"J\\\"o{\\\\\"\n" +
        "\t\t\t\"controller_blacklist\"\t\t\"28de/1205\"\n\t\t}\n\t}\n\t\"Music\"\t\t\"1\"\n}\n";

    [Fact]
    public void HidingTheDeckChangesOneLineAndCanBeUndone()
    {
        // A setting with the same name deeper in the file is not Steam's list.
        Assert.False(SteamConfig.HidesDeck(Steam));
        var hidden = SteamConfig.HideDeck(Steam, true);
        Assert.True(SteamConfig.HidesDeck(hidden));
        Assert.EndsWith("\t\"Music\"\t\t\"1\"\n\t\"controller_blacklist\"\t\t\"28de/1205\"\n}\n", hidden);
        Assert.Equal(Steam, hidden.Replace("\t\"controller_blacklist\"\t\t\"28de/1205\"\n}\n", "}\n"));
        Assert.Same(hidden, SteamConfig.HideDeck(hidden, true));
        Assert.Equal(Steam, SteamConfig.HideDeck(hidden, false));
        var windows = Steam.Replace("\n", "\r\n");
        Assert.Equal(windows, SteamConfig.HideDeck(SteamConfig.HideDeck(windows, true), false));
        Assert.DoesNotContain("\n", SteamConfig.HideDeck(windows, true).Replace("\r\n", ""));
    }

    [Theory]
    [InlineData("54c/ce6", "54c/ce6,28de/1205")]
    [InlineData("45e/2e0,54c/ce6", "45e/2e0,54c/ce6,28de/1205")]
    [InlineData("", "28de/1205")]
    public void OtherHiddenControllersStayHidden(string before, string after)
    {
        string text = Steam.Replace("\t\"Music\"", $"\t\"Controller_Blacklist\"\t\t\"{before}\"\n\t\"Music\"");
        var hidden = SteamConfig.HideDeck(text, true);
        Assert.Equal(after, SteamConfig.Value(hidden, "InstallConfigStore", "controller_blacklist"));
        var shown = SteamConfig.HideDeck(hidden, false);
        Assert.False(SteamConfig.HidesDeck(shown));
        if (before.Length > 0) Assert.Equal(text, shown);
        Assert.True(SteamConfig.HidesDeck(text.Replace($"\"{before}\"\n\t\"Music", "\"0x28DE/0x1205\"\n\t\"Music")));
    }

    [Theory]
    [InlineData("")]
    [InlineData("\"InstallConfigStore\"\n{\n")]
    [InlineData("\"InstallConfigStore\"\n{\n\t\"A\"\n}\n")]
    [InlineData("\"InstallConfigStore\"\n{\n}\n}\n")]
    [InlineData("\"InstallConfigStore\"\n{\n\t\"A\"\t\t\"1\n}\n")]
    [InlineData("\"InstallConfigStore\"\n{\n\tplain\t\t\"1\"\n}\n")]
    [InlineData("\"InstallConfigStore\"{\"A\" \"1\"}")]
    [InlineData("\"SomethingElse\"\n{\n\t\"A\"\t\t\"1\"\n}\n")]
    public void DamagedOrUnknownSteamFilesAreNeverWritten(string text) =>
        Assert.Throws<InvalidDataException>(() => SteamConfig.HideDeck(text, true));

    [Theory]
    [InlineData("0", true)]
    [InlineData("1", false)]
    [InlineData("2", false)]
    public void ReadsSteamInputChoicePerGame(string value, bool off)
    {
        string text = "\"UserLocalConfigStore\"\n{\n\t\"apps\"\n\t{\n\t\t\"220\"\n\t\t{\n\t\t\t\"UseSteamControllerConfig\"\t\t\"" + value +
            "\"\n\t\t}\n\t\t\"440\"\n\t\t{\n\t\t\t\"Other\"\t\t\"0\"\n\t\t}\n\t}\n}\n";
        Assert.Equal(off, SteamConfig.SteamInputOff(text, 220));
        Assert.False(SteamConfig.SteamInputOff(text, 440));
        Assert.False(SteamConfig.SteamInputOff(text, 22));
        Assert.False(SteamConfig.SteamInputOff(text, 0));
    }
}
