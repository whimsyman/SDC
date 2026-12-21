using Deckshift.Controls;

namespace Deckshift;

internal sealed partial class ControllerWindow
{
    private bool _back;
    private FrameworkElement Home()
    {
        Header(Head("Overview", 30), Row(
            Btn("Input", InputDialog, "game", ghost: true).MarginOf(0, 0, 6),
            Btn("Quick settings", () => Try(() => Suite.Request(Signal.TogglePanel)), "panel", ghost: true).MarginOf(0, 0, 8),
            Btn(_config.Paused ? "Resume" : "Pause", TogglePause, _config.Paused ? "play" : "pause", _config.Paused)));
        var diagram = new DeckView { Back = _back, Selected = Rebind, Label = KeyHint };
        var state = new ContentControl { VerticalAlignment = VerticalAlignment.Center };
        var flip = Btn(_back ? "Front view" : "Rear view", () => { _back = !_back; RefreshPage(); }, "flip", ghost: true);
        flip.MinHeight = 36; flip.Padding = Space(10, 4); flip.FontSize = 13;
        var input = Head(_config.Source.External ? _config.Source.Name : "Steam Deck", 19);
        input.MaxWidth = 306;
        var head = Sides(Row(input.MarginOf(0, 0, 13), state), flip);
        head.VerticalAlignment = VerticalAlignment.Top;
        var hero = new Grid();
        hero.Children.Add(diagram.MarginOf(1, 40, 1, 4));
        hero.Children.Add(head.MarginOf(21, 11, 13));
        var art = Box(hero, Paint("#141B24"), 14, 0, Paint("#2B3844"));
        void Resize()
        {
            var factor = Math.Clamp(Math.Min((ActualWidth - 8) / 1040, (ActualHeight - 8) / 650), .68, 1);
            art.Height = Math.Clamp((ActualHeight > 0 ? ActualHeight : Height) / factor - 372, 274, 426);
        }
        Resize();
        void ResizeOnWindow(object sender, SizeChangedEventArgs args) => Resize();
        art.Loaded += (_, _) => { Resize(); SizeChanged += ResizeOnWindow; };
        art.Unloaded += (_, _) => SizeChanged -= ResizeOnWindow;
        var profile = ProfilePicker();
        profile.MinHeight = 46;
        var active = Card(Stack(Sides(Row(Ui.Icon("profiles", 18, Accent).MarginOf(0, 0, 9), Text(Profile == _config.Selected ? "Active profile" : "Game profile", 15, High, true)),
                SmallLink("Manage", () => Navigate("profiles"))).MarginOf(0, 0, 0, 11), profile), 18);
        var outputs = Segments(new[] { (OutputKind.Xbox360, "Xbox"), (OutputKind.PlayStation2, "PS2"),
            (OutputKind.PlayStation3, "PS3"), (OutputKind.DualShock4, "PS4"), (OutputKind.DualSense, "PS5") },
            Profile.Output, SwitchOutput, 38);
        var emulation = Card(Stack(Sides(Row(Ui.Icon("game", 20, Accent).MarginOf(0, 0, 9), Text("Virtual controller", 15, High, true)),
            SmallLink(Profile.Virtual ? "Options" : Labels.Describe(Profile.Output), OutputDialog)).MarginOf(0, 0, 0, 11), outputs), 18);

        var bottom = new ContentControl();
        string? last = null;
        _status = () =>
        {
            var current = $"{_config.Paused}-{_state.Connected}-{_state.Active}-{_state.Connecting}-{_state.Error}-{_state.Backend}-{_drivers}-{_handoff}-{_steam}-{Effective.Id}";
            if (last == current) return;
            last = current;
            state.Content = _config.Paused ? Badge("Paused", "Low")
                : _state.Connected ? Badge("Connected", "Mint") : Badge(_config.Source.External ? "Waiting for pad" : "Waiting for Deck", "Gold");
            bottom.Content = HomeStatus();
        };
        _render = live => diagram.State = live.Raw;
        return Stack(art, Columns(active, emulation, 16, .82).MarginOf(0, 16), bottom.MarginOf(0, 16));
    }

    private static Button SmallLink(string label, Action action)
    {
        var button = Btn(label, action, ghost: true);
        button.Foreground = Accent; button.MinHeight = 24; button.Padding = Space(5, 2); button.FontSize = 13;
        return button;
    }

    private FrameworkElement HomeStatus()
    {
        string title, detail, icon, button;
        Action action;
        bool primary = false;
        if (_config.Paused)
            (title, detail, icon, button, action) = ("Output paused", "SDC has released the controller. Resume to use your profiles.", "pause", "Resume", TogglePause);
        else if (_handoff || Effective.Output == OutputKind.SteamInput)
            (title, detail, icon, button, action) = ("Steam Input handoff", "SDC leaves the Deck controls to Steam. Choose a gamepad profile to emulate a controller.", "game", "Settings", () => Navigate("settings"));
        else if (_state.Error != null)
            (title, detail, icon, button, action) = ("Check the controller", _state.Error, "warning", "Reconnect", () => _host?.Reconnect());
        else if (_state.Connecting)
            (title, detail, icon, button, action) = ("Connecting " + Labels.Describe(Effective.Output),
                "Windows is setting up the gamepad. You can still use the pointer and test buttons.", "game", "Test inputs", () => Navigate("test"));
        else if (!_state.Connected && _config.Source.External)
            (title, detail, icon, button, action) = ("Waiting for the selected gamepad", "Reconnect it in the same USB port or switch back to the built-in controls.", "game", "Choose input", InputDialog);
        else if (!_drivers.CanOutput(Effective.Output))
        {
            (title, detail, icon, button, action) = ("Set up virtual controllers", "Install the USB/IP driver for Xbox and PlayStation gamepads.", "download", "Set up driver", DriverDialog);
            primary = true;
        }
        else if (!_state.Connected)
            (title, detail, icon, button, action) = ("Looking for built-in controls", "Run SDC on your Deck or choose a wired PS3 controller or PS2 USB adapter.", "info", "Choose input", InputDialog);
        else if (Effective.ClassicPad || Effective.ViceKeys)
            (title, detail, icon, button, action) = (Labels.Describe(Effective.Output),
                Effective.ViceKeys ? "Y switches between walking and driving. Use R5 to correct the layout after a cutscene."
                : "Select Joypad in classic games. You can also use the Vice City PC keys profile.", "game", "Vice City", ViceCityDialog);
        else if (_steam && Effective.Virtual)
            (title, detail, icon, button, action) = ("Steam is running", _config.SteamGames && Effective.Output == OutputKind.Xbox360 ?
                "Double input protection is on. Steam takes over detected Steam games unless a preset is linked." :
                "When using SDC Xbox, disable Steam Input for that game.", "game", "Settings", () => Navigate("settings"));
        else
            (title, detail, icon, button, action) = (Effective.Name + "  ·  " + Labels.Describe(Effective.Output), "Select a control on the Deck to change its binding. Test your setup before launching a game.", "pulse", "Test inputs", () => Navigate("test"));
        var box = Card(Setting(title, detail, Btn(button, action, primary: primary), icon), 18);
        box.MinHeight = 84;
        box.Child.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        return box;
    }

    private void OutputDialog()
    {
        var body = Stack(Note("Gamepad modes use the button layout in your current game profile. Desktop and Steam Input switch to their own profiles.", 14).MarginOf(0, 0, 0, 14));
        foreach (var (output, hint) in new[]
        {
            (OutputKind.Xbox360, "XInput for most Windows games"),
            (OutputKind.PlayStation2, "Classic gamepad with digital L2 and R2"),
            (OutputKind.PlayStation3, "Classic gamepad with extra analog trigger axes"),
            (OutputKind.DualShock4, "PS4 buttons, motion and touch"),
            (OutputKind.DualSense, "PS5 buttons, motion and touch"),
            (OutputKind.KeyboardMouse, "Cursor, clicks, keyboard and scroll"),
            (OutputKind.SteamInput, "Release the controller to Steam")
        })
        {
            var btn = Btn(Labels.Describe(output), () => { Dismiss(); SwitchOutput(output); }, ghost: true);
            btn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            btn.Content = Sides(Stack(Text(Labels.Describe(output), 15, High, true), Note(hint).MarginOf(0, 3)),
                Ui.Icon(output == Profile.Output ? "check" : "right", 18, output == Profile.Output ? Accent : Low));
            if (output == Profile.Output) btn.Background = ColorOf("Tint");
            body.Children.Add(btn.MarginOf(0, 0, 0, 4));
        }
        body.Children.Add(Note("PS2 and PS3 use DirectInput. They need USB/IP, as does PS5. SDC converts supported game effects to vibration. Deck triggers have no adaptive resistance.").MarginOf(0, 12));
        Sheet("Controller output", body, 514);
    }

    internal void DriverDialog()
    {
        Sheet("Virtual controller setup", Stack(
            Note("Choose USB/IP for all five formats. Leave its install folder at the default for PS2 and PS3. Existing ViGEmBus installations can handle Xbox 360 and PS4.", 14),
            Divider(16),
            Setting("USB/IP 0.9.8.1", "Xbox 360, PS2, PS3, PS4 and PS5", Badge(_drivers.UsbIp ? "Detected" : "Not found", _drivers.UsbIp ? "Mint" : "Low")),
            Divider(16),
            Setting("ViGEmBus", "Optional legacy driver for Xbox 360 and PS4", Badge(_drivers.ViGEm ? "Detected" : "Not found", _drivers.ViGEm ? "Mint" : "Low")),
            Divider(16),
            Note("Deck Manager includes the signed driver installers. Review Windows prompts before installing. Leave test signing and Windows security settings unchanged.", 14),
            Row(Btn("Open driver setup", () => { Dismiss(); Try(() => Suite.Request(Signal.OpenDrivers)); }, "driver", true),
                Btn("Check again", () => { _drivers = DriverProbe.Detect(); ApplyPlan(); DriverDialog(); }, "refresh", ghost: true).MarginOf(10)).MarginOf(0, 20)
        ), 566);
    }

    private void SteamHelp()
    {
        Sheet("Play with Steam", Stack(
            Head("Use SDC’s virtual controller", 16),
            Note("Select an output before starting the game. Check Steam → Settings → Controller and Windows Game Controllers. PS2 and PS3 appear as generic SDC gamepads. For duplicate input, set the game’s Properties → Controller override to Disable Steam Input.", 14).MarginOf(0, 6),
            Divider(17), Head("Use Steam’s own layout", 16),
            Note("Choose the Steam Input profile to let Steam manage the Deck itself. You can also turn on automatic handoff in Settings. The virtual controller disconnects while Steam owns the Deck.", 14).MarginOf(0, 6),
            Divider(17), Note("Some games only accept XInput. A PlayStation profile can also appear as an audio device. Keep the Deck speakers selected in Windows sound settings.", 14),
            Row(Btn("Windows controllers", () => Try(() => Suite.Open("joy.cpl")), "game"),
                Btn("Open Steam", () => Try(() => Suite.Open("steam://open/settings/controller")), "out", ghost: true).MarginOf(8)).MarginOf(0, 18)
        ), 564);
    }
}
