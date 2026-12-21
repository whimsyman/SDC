namespace DeckManager;

internal sealed partial class ManagerWindow : Shell
{
    private readonly ManagerState _state;
    private readonly Action _exit;
    private readonly MiniStats _hud;
    private readonly OverlayHotkey? _hotkey;
    private Action<SystemReadings>? _update;
    private bool _shortcutAvailable = true;
    public bool Busy { get; private set; }
    protected override bool CanDismiss => !Busy;
    internal QuickPanel Panel { get; }

    public ManagerWindow(Action exit, bool preview = false) : this(exit, new ManagerState(preview)) { }

    internal ManagerWindow(Action exit, ManagerState state)
        : base("Deck Manager", "Windows tools", "DeckManager;component/Assets/DeckManager.ico", () => state.Settings.CloseToTray, exit)
    {
        _state = state; _exit = exit;
        _hud = new MiniStats(state);
        Panel = new QuickPanel(state, _hud, OpenPage);
        state.Visible = () => IsVisible && WindowState != WindowState.Minimized || _hud.IsVisible || Panel.IsVisible;
        state.Updated += () => { if (IsVisible || state.Preview) _update?.Invoke(_state.Current); };
        state.Notice += message => { if (Panel.IsVisible) Panel.Hint(message); else Toast(message); };
        state.Error += message => { if (Panel.IsVisible) Panel.Hint(message); else Toast(message, true); };
        AddNav("home", "Overview", "dash");
        AddNav("drivers", "Deck drivers", "driver");
        AddNav("controllers", "Gamepad drivers", "game");
        AddNav("fans", "Cooling", "fan");
        AddNav("overlay", "Overlay", "panel");
        AddNav("settings", "Settings", "settings", true);
        AddNav("other", "SDC Controller", "game", true, () => Try(() => Suite.Request(Signal.ShowController)));
        Navigate("home");
        if (!state.Preview)
        {
            _hotkey = new OverlayHotkey(this, TogglePanel);
            _shortcutAvailable = _hotkey.Register(state.Settings.Shortcut);
            Closed += (_, _) => _hotkey.Dispose();
            IsVisibleChanged += (_, _) => { if (IsVisible) state.Poll(); };
        }
    }

    public void Stop()
    {
        _hotkey?.Dispose();
        _state.Dispose();
        Panel.Close(); _hud.Close();
    }

    public void HideOverlays()
    {
        Panel.DismissPanel(false);
        _hud.Hide();
    }

    public void OpenPage(string page)
    {
        Reveal(); Navigate(page);
    }

    public void TogglePanel() => Try(() => Panel.Toggle());
    public void ToggleHud()
    {
        Try(_hud.Toggle);
        if (Page == "overlay" && !DialogOpen) RefreshPage();
    }

    protected override FrameworkElement BuildPage(string page)
    {
        _update = null;
        var content = page switch
        {
            "home" => Home(),
            "drivers" => Drivers(),
            "controllers" => Controllers(),
            "fans" => Fans(),
            "overlay" => OverlaySettings(),
            "settings" => Settings(),
            _ => throw new ArgumentOutOfRangeException(nameof(page))
        };
        _update?.Invoke(_state.Current);
        return content;
    }

    private FrameworkElement Settings()
    {
        return Stack(UpdateCard().MarginOf(0, 0, 0, 16), Card(Stack(
            Head("Startup & background"), Divider(14),
            Setting("Launch Deck Manager at sign-in", "Run quietly in the tray for the overlay shortcut.",
                Switch("Launch Deck Manager at sign-in", Suite.StartsAtLogin(Suite.Manager), v => { Try(() => Suite.StartAtLogin(Suite.Manager, v)); RefreshPage(); })),
            Divider(), Setting("Launch SDC at sign-in", "Receive input from the Deck’s ••• button.",
                Switch("Launch SDC at sign-in", Suite.StartsAtLogin(Suite.Controller), v => { Try(() => Suite.StartAtLogin(Suite.Controller, v)); RefreshPage(); })),
            Divider(), Setting("Close to tray", "Keep quick settings available after you close the window.",
                Switch("Close to tray", _state.Settings.CloseToTray, v => { _state.Settings.CloseToTray = v; _state.Changed(); })))),
            Card(Stack(Head("Windows settings"), Divider(14),
                Setting("Sound", "Choose speakers, headset or microphone.", SettingsButton("ms-settings:sound")),
                Divider(), Setting("Display", "Resolution, orientation, scaling and refresh rate.", SettingsButton("ms-settings:display")),
                Divider(), Setting("Power & battery", "Configure Windows battery and sleep options.", SettingsButton("ms-settings:powersleep")),
                Divider(), Setting("Bluetooth", "Pair headphones, a keyboard or a mouse.", SettingsButton("ms-settings:bluetooth")),
                Divider(), Setting("Windows Update", "Check Windows for additional device drivers.", SettingsButton("ms-settings:windowsupdate")))).MarginOf(0, 16),
            Card(Setting("Deck Manager " + ReleaseVersion.Current, "Profiles, driver cache and local logs.",
                Row(Btn("Open folder", () => Try(() => { Directory.CreateDirectory(Suite.DataDir); Suite.Open(Suite.DataDir); }), "folder"),
                Btn("Exit", _exit, "exit", ghost:true).MarginOf(8)))).MarginOf(0,16));
    }

    private Button SettingsButton(string uri) => Btn("Open", () => Try(() => Suite.Open(uri)), "out");

    private FrameworkElement OverlaySettings()
    {
        var prefs = _state.Settings;
        Header(Head("Overlay", 29), Btn("Open quick settings", () => Try(() => Panel.Toggle(true)), "panel", true));
        var mode = Segments(new[] { (OverlayMode.Automatic, "Automatic"), (OverlayMode.StayInGame, "Stay in game"),
            (OverlayMode.FocusPanel, "Focus panel"), (OverlayMode.XboxGameBar, "Xbox Game Bar") },
            prefs.OverlayMode, value => { prefs.OverlayMode = value; _state.Changed(); RefreshPage(); }, 38);
        var fullscreen = Card(Stack(Sides(Head("Fullscreen games"), Badge("••• shortcut", "Mint", false)),
            mode.MarginOf(0, 14),
            Note(prefs.OverlayMode switch
            {
                OverlayMode.StayInGame => "Keep the game in focus. Best for borderless fullscreen and games using Windows fullscreen optimizations.",
                OverlayMode.FocusPanel => "Request focus when quick settings opens. The game may pause or minimize. Press B to return.",
                OverlayMode.XboxGameBar => "Open Microsoft’s overlay with ••• or the keyboard shortcut. Use Open quick settings above for Deck Manager controls.",
                _ => "Keep the game active when possible. If Windows reports exclusive Direct3D fullscreen, request focus for the panel and return to the game on close."
            }, 14).MarginOf(0, 10), Divider(),
            Setting("Follow the active display", "Move the panel and stats when the active monitor or resolution changes.",
                Switch("Follow the active display", prefs.FollowDisplay, on => { prefs.FollowDisplay = on; _state.Changed(); }))));
        var key = Pick("Keyboard shortcut", OverlayHotkey.Choices[prefs.Shortcut], _ =>
            Choose("Keyboard shortcut", OverlayHotkey.Choices.Select((s, i) => (i, s)), prefs.Shortcut, index =>
            {
                _shortcutAvailable = _hotkey?.Register(index) ?? true;
                prefs.Shortcut = index; _state.Changed(); RefreshPage();
            }), width: 196);
        var panel = Card(Stack(Head("Quick settings"), Divider(14),
            Setting("Deck shortcut", "Press ••• while SDC is running. Use the D-pad or left stick, A to select and B to close.",
                Btn("Edit in SDC", () => Try(() => Suite.Request(Signal.EditOverlay)), "game")),
            Divider(), Setting("Keyboard shortcut", _shortcutAvailable ? "Works when the main window is hidden." : "That shortcut is already in use. Choose another.", key),
            Divider(), Setting("Panel position", "Opens on the active display.",
                Segments(new[] { (true,"Left"), (false,"Right") }, prefs.OnLeft, value => { prefs.OnLeft = value; _state.Changed(); RefreshPage(); })),
            Divider(), Columns(Range("Panel opacity", prefs.Opacity, 70, 100, v => { prefs.Opacity = v; _state.Changed(); if (Panel.IsVisible) Panel.Opacity = v/100.0; }),
                Range("Volume & brightness step", prefs.Step, 1, 10, v => { prefs.Step = v; _state.Changed(); }), 34)));
        string[] corners = ["Top left", "Top right", "Bottom left", "Bottom right"];
        return Stack(fullscreen, panel.MarginOf(0, 16), Card(Stack(Setting("Stats overlay", "Pin a click-through strip with CPU, memory and available sensors.", Switch("Stats overlay", _hud.IsVisible, _ => ToggleHud())),
            Divider(), Setting("Position", "Applies when you reopen the stats strip.",
            Pick("Overlay corner", corners[prefs.HudCorner], _ => Choose("Overlay corner", corners.Select((s,i) => (i,s)), prefs.HudCorner, index =>
            { prefs.HudCorner = index; _state.Changed(); RefreshPage(); }))))).MarginOf(0, 16),
            Card(Setting("If an overlay stays hidden", "Choose borderless fullscreen in the game. Some exclusive modes prevent Windows overlays. Xbox Game Bar is a separate Microsoft overlay.",
                Btn("Open Game Bar", () => Try(() => Suite.Open("ms-gamebar://launch/")), "out"), "info"), 17).MarginOf(0,16));
    }
}
