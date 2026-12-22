namespace Deckshift;

internal sealed partial class ControllerWindow
{
    private static readonly TimeSpan UsageEvery = TimeSpan.FromMinutes(15);
    private readonly UsageLog _usage = new();
    private UsagePlace? _place;
    private InputHealth _counted;
    private long _nextUsage = Environment.TickCount64 + (long)UsageEvery.TotalMilliseconds, _nextTotal;

    // Only names from game libraries. Every other program is just "Desktop".
    private UsagePlace Place()
    {
        string game = IsActive && IsVisible ? "SDC" : _app.SteamFolder.Length != 0 || _app.GameLibrary || _app.KnownGame ? GameTitle() ?? "Desktop" : "Desktop";
        var route = _applied?.Route ?? InputRoute.Sdc;
        return new(game, route.Steam() ? OutputKind.SteamInput : _applied?.Profile.Output ?? Profile.Output, route, _choice != null);
    }

    private void CountUsage(long now)
    {
        if (_host == null) return;
        _host.CountPresses = Reports?.On == true;
        if (!_host.CountPresses) { _place = null; return; }
        var place = Place();
        if (_place is not { } last) { _place = place; _counted = _host.Health; _nextTotal = now + 60000; return; }
        if (last == place && now < _nextTotal) return;
        AddUsage(last);
        _place = place;
        _nextTotal = now + 60000;
        if (now < _nextUsage) return;
        _nextUsage = now + (long)UsageEvery.TotalMilliseconds;
        SendUsage();
    }

    private void AddUsage(UsagePlace place)
    {
        var health = _host!.Health;
        _usage.Add(place, _host.TakePresses(), _counted, health);
        _counted = health;
    }

    private void SendUsage()
    {
        if (_usage.Empty || Reports == null) return;
        Reports.Add(Reports.Make(ReportKind.Usage) with { Games = _usage.Take(), Settings = Numbers() });
    }

    private void FinishUsage()
    {
        if (_host == null || _place is not { } last || Reports?.On != true) return;
        AddUsage(last);
        SendUsage();
    }

    protected override DiagnosticReport Describe(DiagnosticReport report)
    {
        var place = Place();
        var now = new UsageLog();
        if (_host != null) now.Add(place, _host.PeekPresses(), _counted, _host.Health);
        return report with
        {
            Games = now.Take(), Settings = Numbers(),
            State = $"{place.Game}, {place.Output}, {place.Route}, automatic {place.Automatic}, {(_config.Paused ? "paused" : _state.Connected ? "Deck connected" : "no Deck")}, " +
                $"{_state.Backend ?? "no output"}, {_state.Rate} Hz, Steam {(_steam.Open ? "open" : "closed")}, {_drivers}" +
                (_state.Error == null ? "" : ". " + Diagnostics.Clean(_state.Error))
        };
    }

    private Dictionary<string, double> Numbers()
    {
        var pointer = Profile.PointerOverride ?? _config.Pointer;
        static double Flag(bool on) => on ? 1 : 0;
        return new()
        {
            ["automaticController"] = Flag(_config.AutoController), ["sdcMouse"] = Flag(!_config.NativeDesktop || !_config.DesktopOnShell),
            ["steamGames"] = Flag(_config.SteamGames), ["steamFirst"] = Flag(_config.YieldToSteam),
            ["padSpeed"] = pointer.PadSpeed, ["stickSpeed"] = pointer.StickSpeed, ["scrollSpeed"] = pointer.ScrollSpeed, ["acceleration"] = pointer.Acceleration,
            ["smoothing"] = pointer.Smoothing, ["stability"] = pointer.Stability, ["stickCenter"] = pointer.StickCenter,
            ["vibration"] = Profile.Rumble, ["pointerTicks"] = Flag(Profile.Haptics.PointerTicks),
            ["buttonFilterMs"] = Profile.ButtonReleaseMs, ["dpadFilterMs"] = Profile.DpadReleaseMs, ["leftDeadzone"] = Profile.LeftStick.Deadzone, ["rightDeadzone"] = Profile.RightStick.Deadzone
        };
    }
}
