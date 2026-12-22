using Microsoft.Win32;

namespace DeckManager;

public partial class App : Application
{
    private InstanceHub? _instance;
    private ManagerWindow? _manager;
    private Tray? _tray;
    private Diagnostics? _reports;
    private bool _quitting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Contains("--quit")) { Suite.Send(Signal.QuitManager); Shutdown(); return; }
        if (e.Args.Contains("--self-test"))
        {
            LoadTheme(true);
            _manager = new ManagerWindow(ExitApp, true);
            MainWindow = _manager;
            Dispatcher.InvokeAsync(() =>
            {
                try
                {
                    _manager.CheckLayout("home", "drivers", "controllers", "fans", "overlay", "settings");
                    Shutdown(0);
                }
                catch (Exception ex) { Console.Error.WriteLine(ex); Shutdown(1); }
            });
            return;
        }
        _instance = new InstanceHub(Suite.Manager);
        var requested = Suite.Requested(e.Args, Signal.ShowManager);
        bool hidden = e.Args.Contains("--tray");
        if (!_instance.Owner)
        {
            if (!hidden) Suite.Send(requested);
            Shutdown();
            return;
        }
        Responsive.Process(aboveGames: false);
        _reports = Diagnostics.Start("DeckManager");
        LoadTheme(true);
        _manager = new ManagerWindow(ExitApp);
        _manager.StartReports(_reports);
        MainWindow = _manager;
        _tray = new Tray("Deck Manager", _manager.Reveal, ExitApp,
            ("Quick settings", _manager.TogglePanel), ("Stats overlay", _manager.ToggleHud),
            ("Driver setup", () => _manager.OpenPage("drivers")),
            ("App updates", _manager.OpenUpdates));
        _manager.StartUpdates(_tray, Signal.QuitController);
        _manager.SentToTray += () => _tray.Hidden("Deck Manager");
        _instance.Listen([Signal.ShowManager, Signal.TogglePanel, Signal.OpenDrivers, Signal.PanelUp, Signal.PanelDown,
            Signal.PanelLeft, Signal.PanelRight, Signal.PanelAccept, Signal.PanelBack, Signal.PanelNextTab, Signal.PanelPreviousTab,
            Signal.QuitManager], Handle);
        SystemEvents.SessionSwitch += SessionChanged;
        if (!hidden) Handle(requested);
    }

    private void SessionChanged(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionLock)
            Dispatcher.InvokeAsync(() => _manager?.HideOverlays());
    }

    private void Handle(Signal action)
    {
        if (_quitting || _manager == null) return;
        switch (action)
        {
            case Signal.QuitManager: ExitApp(); break;
            case Signal.OpenDrivers: _manager.OpenPage("controllers"); break;
            case Signal.TogglePanel: _manager.TogglePanel(); break;
            case >= Signal.PanelUp and <= Signal.PanelBack or Signal.PanelNextTab or Signal.PanelPreviousTab: _manager.Panel.Navigate(action); break;
            default: _manager.Reveal(); break;
        }
    }

    private void ExitApp()
    {
        if (_quitting) return;
        if (_manager?.Busy == true) { _manager.Reveal(); _manager.Toast("Wait for setup or cancel it before exiting.", true); return; }
        _quitting = true; Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.SessionSwitch -= SessionChanged;
        _manager?.Stop();
        _reports?.Dispose();
        _tray?.Dispose(); _instance?.Dispose();
        _manager?.StopUpdates();
        _manager = null;
        base.OnExit(e);
    }
}
