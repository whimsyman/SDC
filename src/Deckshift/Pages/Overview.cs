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
        var outputs = Segments(new[] { (OutputKind.Xbox360, "Xbox 360"), (OutputKind.XboxOne, "Xbox One"), (OutputKind.PlayStation2, "PS2"),
            (OutputKind.PlayStation3, "PS3"), (OutputKind.DualShock4, "PS4"), (OutputKind.DualSense, "PS5") },
            Profile.Output, SwitchOutput, 38);
        var emulation = Card(Stack(Sides(Row(Ui.Icon("game", 20, Accent).MarginOf(0, 0, 9), Text("Virtual controller", 15, High, true)),
            SmallLink(Profile.Virtual ? "Options" : Labels.Describe(Profile.Output), OutputDialog)).MarginOf(0, 0, 0, 11), outputs), 18);

        var bottom = new ContentControl();
        string? last = null;
        _status = () =>
        {
            var current = $"{_config.Paused}-{_state.Connected}-{_state.Active}-{_state.Connecting}-{_state.Error}-{_state.Backend}-{_drivers}-{_handoff}-{_steam.Open}-{_steam.DeckHidden}-{Effective.Id}-{_choice}";
            if (last == current) return;
            last = current;
            state.Content = _config.Paused ? Badge("Paused", "Low")
                : _state.Connected ? Badge("Connected", "Mint") : Badge(_config.Source.External ? "Waiting for pad" : "Waiting for Deck", "Gold");
            bottom.Content = HomeStatus();
        };
        _render = live => diagram.State = live.Raw;
        return Stack(art, Columns(active, emulation, 16, .62).MarginOf(0, 16), bottom.MarginOf(0, 16));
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
        else if ((_handoff || Effective.Output == OutputKind.SteamInput) && _steam.Open && _steam.DeckHidden)
            (title, detail, icon, button, action) = ("Steam can’t use the Deck", "Steam is set to ignore the built-in controls. Let Steam use them again or choose a gamepad profile.", "warning", "Change", SteamAccessDialog);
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
        else if (_choice is { } picked)
            (title, detail, icon, button, action) = ("Automatic  ·  " + (picked.Keys == KeyLayout.None ? Labels.Describe(picked.Output) : "Keyboard & mouse"),
                picked.Reason, "game", "Options", OutputDialog);
        else if (!_state.Connected)
            (title, detail, icon, button, action) = ("Looking for built-in controls", "Run SDC on your Deck or choose a wired PS3 controller or PS2 USB adapter.", "info", "Choose input", InputDialog);
        else if (Effective.ClassicPad || Effective.ViceKeys)
            (title, detail, icon, button, action) = (Labels.Describe(Effective.Output),
                Effective.ViceKeys ? "Y switches between walking and driving. Use R5 to correct the layout after a cutscene."
                : "Select Joypad in classic games. You can also use the Vice City PC keys profile.", "game", "Vice City", ViceCityDialog);
        else if (SharedWithSteam && _config.SteamGames && Effective.Virtual)
        {
            (title, detail, icon, button, action) = ("Steam also reads the Deck", "Steam games can follow Steam’s layout instead of yours. Let SDC run the controls everywhere.", "game", "Use SDC everywhere", SteamAccessDialog);
            primary = true;
        }
        else if (_steam.Open && Effective.Virtual)
            (title, detail, icon, button, action) = (_steam.DeckHidden ? "SDC runs the Deck in Steam" : "Steam is running", _steam.DeckHidden ?
                "Steam ignores the built-in controls and sees your virtual controller." :
                "If a press registers twice, check which controller is active for this game.", "game", "Input health", () => Navigate("health"));
        else
            (title, detail, icon, button, action) = (Effective.Name + "  ·  " + Labels.Describe(Effective.Output), "Select a control on the Deck to change its binding. Test your setup before launching a game.", "pulse", "Test inputs", () => Navigate("test"));
        var box = Card(Setting(title, detail, Btn(button, action, primary: primary), icon), 18);
        box.MinHeight = 84;
        box.Child.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        return box;
    }

    private DockPanel AutomaticSwitch() => Option("Fit every game automatically",
        "Pick your controller once. When a game can’t use it, SDC switches to one it can use, or to keyboard and mouse. Linked games keep their own profile.",
        _config.AutoController, on => { _config.AutoController = on; Changed(); });

    private void OutputDialog()
    {
        var body = Stack(AutomaticSwitch(), Divider(14),
            Note("Gamepad modes use the button layout in your current game profile. Desktop and Steam Input switch to their own profiles.", 14).MarginOf(0, 0, 0, 14));
        foreach (var (output, hint) in new[]
        {
            (OutputKind.Xbox360, "Works with most Windows games"),
            (OutputKind.XboxOne, "Same buttons as Xbox 360, shown as an Xbox One controller. Needs USB/IP"),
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

    private bool _installingUsb;

    private async void InstallGamepadDriver()
    {
        if (_installingUsb || _preview || _stopped) return;
        _installingUsb = true;
        try
        {
            Toast("Verifying the included USB/IP installer…");
            int code = await GamepadSetup.InstallLocalAsync();
            if (_stopped) return;
            _drivers = DriverProbe.Detect();
            ApplyPlan();
            if (!DialogOpen) RefreshPage();
            Toast(code switch
            {
                1641 or 3010 => "Restart Windows to finish driver setup.",
                0 when _drivers.UsbIp => "USB/IP detected. Check your controller in Input tester.",
                0 => "Setup finished. Restart if prompted, then check the driver again.",
                1602 => "Driver setup cancelled.",
                _ => $"Driver setup exited with code {code}. Check Gamepad drivers in Deck Manager."
            });
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        { if (!_stopped) Toast("Driver setup cancelled."); }
        catch (Exception ex) { if (!_stopped) Toast("Couldn’t start setup. " + ex.Message); }
        finally { _installingUsb = false; }
    }

    internal void DriverDialog()
    {
        var setup = Btn(_installingUsb ? "Setting up…" : "Install USB/IP", () =>
            Confirm("Install USB/IP?", "SDC will verify the included USB/IP 0.9.8.1 installer and ask for administrator approval. Review the publisher and keep the default folder. Cancel if asked to enable test signing or disable Windows security.",
                "Start setup", InstallGamepadDriver), "download", true);
        setup.IsEnabled = !_installingUsb && File.Exists(GamepadSetup.LocalPath) && !_preview;
        var actions = Row();
        if (!_drivers.UsbIp) actions.Children.Add(setup.MarginOf(0, 0, 8));
        actions.Children.Add(Btn("Deck Manager", () => { Dismiss(); Try(() => Suite.Request(Signal.OpenDrivers)); }, "driver", _drivers.UsbIp));
        actions.Children.Add(Btn("Check again", () => { _drivers = DriverProbe.Detect(); ApplyPlan(); DriverDialog(); }, "refresh", ghost: true).MarginOf(8));
        Sheet("Virtual controller setup", Stack(
            Note("One driver covers all five formats. SDC handles the mapping, mouse and vibration. No separate controller app is needed.", 14),
            Divider(16),
            Setting("USB/IP 0.9.8.1", "Xbox 360, PS2, PS3, PS4 and PS5", Badge(_drivers.UsbIp ? "Detected" : "Not found", _drivers.UsbIp ? "Mint" : "Low")),
            Divider(16),
            Setting("ViGEmBus", "Optional legacy driver for Xbox 360 and PS4", Badge(_drivers.ViGEm ? "Detected" : "Not found", _drivers.ViGEm ? "Mint" : "Low")),
            Divider(16),
            Note(_drivers.UsbIp ? "USB/IP is already installed. Choose your output on Overview and check it in Input tester." :
                !File.Exists(GamepadSetup.LocalPath) && !_preview ? "Included installer missing. Extract the entire release or use Deck Manager to restore USB/IP." :
                "Install the included USB/IP driver once. Keep the default folder and restart if prompted. You can leave ViGEmBus uninstalled.", 14),
            actions.MarginOf(0, 20)
        ), 566);
    }

    internal void SteamHelp()
    {
        Sheet("Play with Steam", Stack(
            Head("One controller per game", 16),
            Note("Steam and SDC can both read the Deck. Use SDC everywhere tells Steam to ignore it, so your layout stays the same in every game. Otherwise SDC steps aside in Steam’s menus and in games which use Steam Input.", 14).MarginOf(0, 6),
            Row(Btn("Steam and the Deck", SteamAccessDialog, "game", true)).MarginOf(0, 8),
            Divider(14), Head("A game shows no controller or different binds", 16),
            Note("Keep Fit every game automatically on and use SDC everywhere. SDC then picks an Xbox, PlayStation or keyboard layout the game can use. In Steam → Settings → Controller, leave the Xbox option off and set the PlayStation option to Enabled in Games w/o Support. If one game still ignores the controller, use Properties → Controller → Disable Steam Input for it and restart the game.", 14).MarginOf(0, 6),
            Divider(17), Head("Use Steam’s own layout", 16),
            Note("Choose the Steam Input profile to let Steam manage the Deck itself. You can also choose Prefer Steam in Input health. The virtual controller disconnects while Steam owns the Deck.", 14).MarginOf(0, 6),
            Divider(17), Note("A PlayStation profile can also appear as an audio device. Keep the Deck speakers selected in Windows sound settings.", 14),
            Row(Btn("Windows controllers", () => Try(() => Suite.Open("joy.cpl")), "game"),
                Btn("Open Steam", () => Try(() => Suite.Open("steam://open/settings/controller")), "out", ghost: true).MarginOf(8),
                Btn("Input health", () => Navigate("health"), ghost: true).MarginOf(8)).MarginOf(0, 18)
        ), 564);
    }
}
