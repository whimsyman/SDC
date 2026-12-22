using System.Diagnostics;
using System.Windows.Threading;
using Deckshift.Windows;

namespace Deckshift;

internal sealed partial class ControllerWindow : Shell
{
    private readonly AppSettings _config;
    private readonly string _settingsPath;
    private readonly ControllerHost? _host;
    private readonly IssueReports? _reports;
    private long _nextReportCheck;
    private readonly DispatcherTimer _ui = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly DispatcherTimer _environment = new() { Interval = TimeSpan.FromMilliseconds(160) };
    private readonly DispatcherTimer _save = new() { Interval = TimeSpan.FromMilliseconds(320) };
    private readonly Action _exit;
    private readonly bool _preview;
    private volatile AppSettings _snapshot;
    private DriverProbe _drivers;
    private LiveState _state = new();
    private string? _currentExe;
    private string? _skipExe;
    private readonly SteamClient _steam = new();
    internal SteamClient Steam => _steam;
    private ForegroundApp _app = new("");
    private string? _leaving;
    private bool _manager, _secure, _handoff, _dirty, _stopped;
    private long _lastPublish;
    private long _nextHardwareCheck;
    private Action<LiveState>? _render;
    private Action? _status;
    private Plan? _applied;
    private Profile Profile => Effective;
    private Profile Effective => _config.ForGame(_skipExe == _currentExe ? null : _currentExe);
    public event Action<string>? StatusText;
    public event Action<string,int?>? ProfileText;
    public event Action<string>? ProfileNotice;
    public event Action<string>? SteamNotice;

    public ControllerWindow(Action exit, bool preview = false) : this(exit, preview, preview ? new AppSettings()
        : SettingsFile.Load<AppSettings>(SettingsPath, s => s.Validate(), Suite.Log)) { }

    private static string SettingsPath => Path.Combine(Suite.DataDir, "controller.json");

    private ControllerWindow(Action exit, bool preview, AppSettings settings)
        : base("SDC", "Steam Deck Controls", "SDC;component/Assets/Deckshift.ico", () => settings.CloseToTray, exit)
    {
        _config = settings;
        _settingsPath = SettingsPath;
        _config.Validate();
        _snapshot = SettingsFile.Clone(_config);
        _preview = preview; _exit = exit;
        AddNav("home", "Overview", "dash");
        AddNav("mapping", "Button mapping", "buttons");
        AddNav("sticks", "Sticks & triggers", "sticks");
        AddNav("pads", "Trackpads & gyro", "pads");
        AddNav("feel", "Mouse & haptics", "vibe");
        AddNav("profiles", "Profiles", "profiles");
        AddNav("test", "Input tester", "pulse");
        AddNav("health", "Input health", "target");
        AddNav("settings", "Settings", "settings", true);
        AddNav("other", "Deck Manager", "sliders", true, () => Try(() => Suite.Request(Signal.ShowManager)));
        if (!_preview)
        {
            PollEnvironment();
            var window = new System.Windows.Interop.WindowInteropHelper(this).EnsureHandle();
            _host = new ControllerHost(PlanForWindow(), () => ExternalTransport.Open(_snapshot.Source, window));
            _reports = IssueReports.Load();
            _host.Requested += command => Dispatcher.InvokeAsync(() => Handle(command));
            _ui.Tick += (_, _) => RenderLive(_host.Live);
            _save.Tick += (_, _) => SaveNow();
            _environment.Tick += (_, _) => PollEnvironment();
            _environment.Start();
            IsVisibleChanged += (_, _) => { if (IsVisible) _ui.Start(); else _ui.Stop(); ApplyPlan(); };
            Activated += (_, _) => ApplyPlan(); Deactivated += (_, _) => ApplyPlan();
        }
        Navigate("home");
        ApplyPlan();
    }

    protected override FrameworkElement BuildPage(string page)
    {
        _render = null; _status = null;
        if (page is "mapping" or "sticks" or "pads")
            Header(Head(page switch { "mapping" => "Button mapping", "sticks" => "Sticks & triggers", _ => "Trackpads & gyro" }, 29),
                ProfilePicker(222));
        ApplyPlan();
        var body = page switch
        {
            "home" => Home(), "mapping" => Mapping(), "sticks" => Sticks(), "pads" => Pads(),
            "profiles" => Profiles(), "test" => Tester(), "settings" => Settings(), "feel" => Feel(), "health" => HealthPage(),
            _ => throw new ArgumentOutOfRangeException(nameof(page))
        };
        _status?.Invoke();
        _render?.Invoke(_state);
        return body;
    }

    internal void RenderLive(LiveState current)
    {
        bool status = _state.Connected != current.Connected || _state.Active != current.Active ||
            _state.Error != current.Error || _state.Backend != current.Backend || _state.Connecting != current.Connecting;
        _state = current;
        if (status) _status?.Invoke();
        _render?.Invoke(_state);
    }

    private void PollEnvironment()
    {
        long now = Environment.TickCount64;
        var oldProfile = Effective.Id;
        // A null foreground during an exclusive fullscreen transition must not
        // briefly reconnect SDC's controller in a Steam-owned game.
        if (Suite.Foreground() is { } active)
        {
            _manager = string.Equals(active.Name, Suite.Manager + ".exe", StringComparison.OrdinalIgnoreCase);
            if (!_manager && !IsActive && active.Name != "SDC.exe" && !InputRouting.Overlay(active.Name)) Enter(active);
        }
        _secure = Suite.SecureDesktop();

        bool update = false;
        if (now > _nextHardwareCheck || _steam.GameChanged)
        {
            var (open, hidden) = (_steam.Open, _steam.DeckHidden);
            _steam.Refresh();
            update = open != _steam.Open || hidden != _steam.DeckHidden;
            var drivers = DriverProbe.Detect();
            update |= _drivers != drivers;
            _drivers = drivers;
            _nextHardwareCheck = now + 4000;
        }
        bool handoff = _config.YieldToSteam && _steam.Open;
        update |= handoff != _handoff;
        _handoff = handoff;
        ApplyPlan();
        TellAboutSteam();
        if (_host != null && _reports?.Consent.Enabled == true && !_config.Paused && now >= _nextReportCheck)
        {
            _nextReportCheck = now + 30000;
            _ = _reports.Check(_host.Health, DateTimeOffset.UtcNow);
        }
        if (Page.Length != 0 && !DialogOpen && (Effective.Id != oldProfile || update && Page is "home" or "settings" or "test"))
            RefreshPage();
        if (!update && now - _lastPublish < 600) return;
        _lastPublish = now;
        _status?.Invoke();
        PublishProfile();
        StatusText?.Invoke("SDC · " + (_config.Paused ? "Paused" : _applied?.Route.Steam() == true ? "Steam Input" :
            _applied?.Route == InputRoute.NativeDesktop ? "Original desktop controls" :
            _host?.Live.Connecting == true ? "Connecting " + Labels.Describe(Effective.Output) :
            _host?.Live.Connected == true ? Effective.Name + " · " + Labels.Describe(Effective.Output) : "Waiting for " + _config.Source.Name));
    }

    // Launchers, notifications and resolution changes can take the foreground for a moment.
    // Keep a game's controls until something else has stayed in front for a second look.
    internal void Enter(in ForegroundApp next)
    {
        bool leaving = InputRouting.SurfaceOf(_app, Linked(_app.Name)) != Surface.Desktop &&
            (_app.Name != next.Name || _app.Fullscreen && !next.Fullscreen);
        if (leaving && _leaving != next.Name) { _leaving = next.Name; return; }
        _leaving = null;
        _app = next;
        if (next.Name != _currentExe) _skipExe = null;
        _currentExe = next.Name;
    }

    private bool Linked(string? game) => _snapshot.LinkGames && game != null && _skipExe != game &&
        _snapshot.ForGame(game).Games.Contains(game, StringComparer.OrdinalIgnoreCase);

    private bool _toldGame, _toldHidden;
    private void TellAboutSteam()
    {
        if (_config.Paused || _config.Source.External || _applied == null) return;
        if (_applied.Route == InputRoute.SteamGame && !_toldGame)
        {
            _toldGame = true;
            SteamNotice?.Invoke("Steam runs the controls in this game. Open SDC to use your own layout in Steam games.");
        }
        else if (_applied.Route.Steam() && _steam.Open && _steam.DeckHidden && !_toldHidden)
        {
            _toldHidden = true;
            SteamNotice?.Invoke("Steam is set to ignore the Deck, so its layout can’t work here. Open SDC to change that.");
        }
    }

    private void PublishProfile() => ProfileText?.Invoke(_config.Paused ? "Paused" :
        _applied?.Route.Steam() == true ? "Steam Input" : Effective.Name,
        _config.Paused || _applied?.Route.Steam() == true ? null : Effective.Rumble);

    public void AdjustHaptics(int delta)
    {
        if (_config.Paused || _applied?.Route.Steam() == true || Effective.Output == OutputKind.SteamInput) return;
        Effective.Rumble = Math.Clamp(Effective.Rumble + delta, 0, 100);
        Changed(Page is "feel" or "settings");
        PublishProfile();
        if (Effective.Rumble > 0) _host?.TestRumble();
    }

    internal Plan PlanForWindow()
    {
        var effective = _snapshot.ForGame(_skipExe == _currentExe ? null : _currentExe);
        bool local = IsActive && IsVisible && WindowState != WindowState.Minimized;
        bool linked = Linked(_currentExe);
        var surface = InputRouting.SurfaceOf(_app, linked);
        bool desktop = surface == Surface.Desktop && _snapshot.DesktopOnShell;
        var now = new RouteContext
        {
            SteamOpen = _steam.Open, DeckHidden = _steam.DeckHidden, SteamInputOff = _steam.SteamInputOff,
            SteamMenu = InputRouting.SteamInterface(_app.Name),
            SteamGame = _app.SteamLibrary || InputRouting.BlackOpsII(_app.Name),
            Desktop = desktop, Linked = linked, Local = local || _manager,
            Protected = _secure || _app.Elevated && surface == Surface.Desktop && !local && !_manager &&
                (desktop || effective.Output == OutputKind.KeyboardMouse)
        };
        var route = InputRouting.Choose(_snapshot, effective, now);
        var focus = route == InputRoute.NativeDesktop ? FocusMode.OriginalDesktop
            : local ? Page == "test" && !DialogOpen ? FocusMode.Tester : FocusMode.Settings
            : _manager || desktop && (effective.Virtual || effective.ViceKeys) ? FocusMode.Settings : FocusMode.Game;
        bool localOnly = now.Local && InputRouting.Choose(_snapshot, effective, now with { Local = false }).Steam();
        if (surface == Surface.Mixed && _snapshot.DesktopOnShell && focus == FocusMode.Game) effective = WithMouse(effective);
        return new Plan(effective, _snapshot.Source.External ? _snapshot.ExternalZero : _snapshot.Zero, _drivers,
            _snapshot.Paused, route.Steam(), focus, effective.PointerOverride ?? _snapshot.Pointer, route,
            now.SteamOpen && (now.SteamGame || now.SteamMenu), localOnly);
    }

    // The same object must come back while nothing changes, or every check would release held buttons.
    private Profile? _mouseSource, _mouseProfile;
    private Profile WithMouse(Profile profile)
    {
        if (_mouseSource != profile) (_mouseSource, _mouseProfile) = (profile, profile.WithTrackpadMouse());
        return _mouseProfile!;
    }

    private void ApplyPlan()
    {
        if (_host == null || _stopped) return;
        var next = PlanForWindow();
        if (_applied == next) return;
        if (_config.NotifyChanges && _applied != null && _applied.Profile.Id != next.Profile.Id)
            ProfileNotice?.Invoke(next.Profile.Name);
        _applied = next;
        _host.Apply(next);
    }

    private void Changed(bool rebuild = false)
    {
        _config.Validate();
        _snapshot = SettingsFile.Clone(_config);
        _handoff = _config.YieldToSteam && _steam.Open;
        ApplyPlan();
        if (!_preview)
        {
            _dirty = true; _save.Stop(); _save.Start();
        }
        if (rebuild) RefreshPage();
        else _status?.Invoke();
    }

    private void SaveNow()
    {
        _save.Stop();
        if (!_dirty || _preview) return;
        Try(() => { SettingsFile.Save(_settingsPath, _config); _dirty = false; });
    }

    public void Suspend(bool paused) { if (!_stopped) _host?.Suspend(paused); }

    public void Stop()
    {
        if (_stopped) return;
        _stopped = true;
        _ui.Stop(); _environment.Stop(); _accountCheck?.Cancel(); _reports?.Dispose(); SaveNow(); _host?.Dispose();
    }

    private void Select(Profile profile)
    {
        _config.SelectedId = profile.Id;
        _skipExe = _currentExe;
        Changed(true);
    }

    public void NextProfile() => Cycle(1);
    public void PreviousProfile() => Cycle(-1);
    private void Cycle(int step)
    {
        var current = _config.Profiles.IndexOf(Effective);
        var next = _config.Profiles[(current + step + _config.Profiles.Count) % _config.Profiles.Count];
        Select(next); Toast("Profile switched to " + next.Name);
    }

    public void TogglePause()
    {
        _config.Paused = !_config.Paused;
        Changed(true);
        Toast(_config.Paused ? "SDC is paused. Control returned to the Deck." : "SDC resumed.");
    }

    private void Handle(Command cmd)
    {
        if (_stopped) return;
        Try(() =>
        {
            if (cmd.HasFlag(Command.Overlay)) Suite.Request(Signal.TogglePanel);
            if (cmd.HasFlag(Command.NextProfile)) NextProfile();
            if (cmd.HasFlag(Command.ShowController)) Reveal();
            if (cmd.HasFlag(Command.Keyboard)) Suite.Open("osk.exe");
        });
    }

    private Button ProfilePicker(double width = 0) => Pick("Profile", Profile.Name, _ =>
        Choose("Select a profile", _config.Profiles.Select(p => (p, p.Name)), Profile, Select), "profiles", width);

    private Button Selector<T>(string label, T current, Action<T> apply, double width = 175) where T : struct, Enum =>
        Pick(label, Labels.Describe(current), _ => Choose(label, Enum.GetValues<T>().Select(v => (v, Labels.Describe(v))),
            current, v => { apply(v); Changed(true); }), width: width);

    private void SwitchOutput(OutputKind output)
    {
        if (output == Profile.Output) return;
        if (Profile.ViceCity is VicePreset.PS2 or VicePreset.PS3 or VicePreset.PcKeys &&
            output is OutputKind.PlayStation2 or OutputKind.PlayStation3)
        {
            LinkViceCity(output == OutputKind.PlayStation2 ? VicePreset.PS2 : VicePreset.PS3);
            return;
        }
        if (output == OutputKind.SteamInput || output == OutputKind.KeyboardMouse)
        {
            var existing = _config.Profiles.FirstOrDefault(p => p.Output == output && !p.ViceKeys);
            if (existing == null)
            {
                if (_config.Profiles.Count == 128) { Toast("Remove a profile before adding more.", true); return; }
                existing = output == OutputKind.KeyboardMouse ? Profile.Desktop() : new Profile { Name = "Steam Input", Output = output };
                _config.Profiles.Add(existing);
            }
            Select(existing);
            return;
        }
        if (!Profile.Virtual || Profile.ViceCity != VicePreset.None)
        {
            var target = _config.Profiles.FirstOrDefault(p => p.Output == output && p.Games.Count == 0 && p.ViceCity == VicePreset.None) ??
                _config.Profiles.FirstOrDefault(p => p.Virtual && p.Games.Count == 0 && p.ViceCity == VicePreset.None);
            if (target == null && _config.Profiles.Count == 128) { Toast("Remove a profile before adding more.", true); return; }
            target ??= new Profile { Name = UniqueName("Standard") };
            if (!_config.Profiles.Contains(target)) _config.Profiles.Add(target);
            _skipExe = _currentExe;
            _config.SelectedId = target.Id;
        }
        Profile.Output = output;
        Changed(true);
    }
}
