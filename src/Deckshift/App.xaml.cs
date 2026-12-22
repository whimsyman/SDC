using Microsoft.Win32;

namespace Deckshift;

public partial class App : Application
{
    private InstanceHub? _instance;
    private ControllerWindow? _controller;
    private Tray? _tray;
    private ProfileStatus? _summary;
    private Diagnostics? _reports;
    private bool _quitting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Contains("--quit")) { Suite.Send(Signal.QuitController); Shutdown(); return; }
        if (e.Args.Contains("--self-test"))
        {
            LoadTheme(false);
            _controller = new ControllerWindow(ExitApp, true);
            MainWindow = _controller;
            Dispatcher.InvokeAsync(() =>
            {
                try
                {
                    _controller.CheckLayout("home", "mapping", "sticks", "pads", "feel", "profiles", "test", "health", "settings");
                    _controller.ShowFeel(true);
                    foreach (var kind in new[] { OutputKind.Xbox360, OutputKind.DualShock4, OutputKind.DualSense })
                    {
                        using var pad = new Windows.ViiperPad(kind, false);
                        pad.Submit(default,.004f);
                    }
                    Shutdown(0);
                }
                catch (Exception ex) { Console.Error.WriteLine(ex); Shutdown(1); }
            });
            return;
        }
        _instance = new InstanceHub(Suite.Controller);
        var requested = Suite.Requested(e.Args, Signal.ShowController);
        bool hidden = e.Args.Contains("--tray");
        if (!_instance.Owner)
        {
            if (!hidden) Suite.Send(requested);
            Shutdown();
            return;
        }
        Responsive.Process(aboveGames: true);
        _reports = Diagnostics.Start("SDC");
        LoadTheme(false);
        _controller = new ControllerWindow(ExitApp);
        _controller.StartReports(_reports);
        MainWindow = _controller;
        _tray = new Tray("SDC", _controller.Reveal, ExitApp,
            ("Quick settings", () => _controller.Try(() => Suite.Request(Signal.TogglePanel))),
            ("Input health", () => { _controller.Reveal(); _controller.Navigate("health"); }),
            ("Mouse & haptics", () => { _controller.Reveal(); _controller.ShowFeel(false); }),
            ("Next profile", _controller.NextProfile),
            ("Pause / resume", _controller.TogglePause),
            ("Report a problem", () => { _controller.Reveal(); _controller.ProblemDialog(); }),
            ("App updates", _controller.OpenUpdates));
        _controller.StartUpdates(_tray, Signal.QuitManager);
        _controller.SentToTray += () => _tray.Hidden("SDC");
        _controller.StatusText += _tray.Update;
        _summary = new ProfileStatus();
        _controller.StatusChanged += _summary.Publish;
        _controller.ProfileNotice += name => _tray.Notify("SDC · Profile", name);
        _controller.SteamNotice += message => _tray.Notify("SDC · Steam", message);
        _instance.Listen([Signal.ShowController, Signal.NextProfile, Signal.PreviousProfile, Signal.TogglePause, Signal.ControllerSetup,
            Signal.QuitController, Signal.EditOverlay, Signal.OpenHaptics, Signal.HapticsDown, Signal.HapticsUp,
            Signal.OpenHealth, Signal.OpenProfiles, Signal.NextController, Signal.PreviousController,
            Signal.ToggleAutomatic, Signal.ToggleMouse, Signal.ReconnectController, Signal.ReportProblem, Signal.Screenshot], Handle);
        SystemEvents.PowerModeChanged += PowerChanged;
        SystemEvents.SessionSwitch += SessionChanged;
        if (!hidden) Handle(requested);
    }

    private void Handle(Signal action)
    {
        if (_quitting || _controller == null) return;
        switch (action)
        {
            case Signal.QuitController: ExitApp(); break;
            case Signal.EditOverlay: _controller.EditOverlay(); break;
            case Signal.OpenHaptics: _controller.Reveal(); _controller.ShowFeel(true); break;
            case Signal.OpenHealth: _controller.Reveal(); _controller.Navigate("health"); break;
            case Signal.OpenProfiles: _controller.Reveal(); _controller.Navigate("profiles"); break;
            case Signal.HapticsDown: _controller.AdjustHaptics(-5); break;
            case Signal.HapticsUp: _controller.AdjustHaptics(5); break;
            case Signal.TogglePause: _controller.TogglePause(); break;
            case Signal.NextProfile: _controller.NextProfile(); break;
            case Signal.NextController: _controller.NextController(1); break;
            case Signal.PreviousController: _controller.NextController(-1); break;
            case Signal.ToggleAutomatic: _controller.ToggleAutomatic(); break;
            case Signal.ToggleMouse: _controller.ToggleMouse(); break;
            case Signal.ReconnectController: _controller.Reconnect(); break;
            case Signal.ReportProblem: _controller.Reveal(); _controller.ProblemDialog(); break;
            case Signal.Screenshot: ControllerWindow.Screenshot(); break;
            case Signal.PreviousProfile: _controller.PreviousProfile(); break;
            case Signal.ControllerSetup: _controller.Reveal(); _controller.DriverDialog(); break;
            default: _controller.Reveal(); break;
        }
    }

    private void PowerChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode is PowerModes.Suspend or PowerModes.Resume)
            Dispatcher.InvokeAsync(() => _controller?.Suspend(e.Mode == PowerModes.Suspend));
    }

    private void SessionChanged(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.SessionUnlock)
            Dispatcher.InvokeAsync(() => _controller?.Suspend(e.Reason == SessionSwitchReason.SessionLock));
    }

    private void ExitApp()
    {
        if (_quitting) return;
        _quitting = true;
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.PowerModeChanged -= PowerChanged;
        SystemEvents.SessionSwitch -= SessionChanged;
        _controller?.Stop();
        _reports?.Dispose();
        _tray?.Dispose();
        _summary?.Dispose();
        _instance?.Dispose();
        _controller?.StopUpdates();
        _controller = null;
        base.OnExit(e);
    }
}
