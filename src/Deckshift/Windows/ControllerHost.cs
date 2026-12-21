using System.Diagnostics;

namespace Deckshift.Windows;

internal enum FocusMode { Game, Settings, Tester }
internal sealed record Plan(Profile Profile, Calibration Calibration, DriverProbe Drivers, bool Paused, bool Handoff, FocusMode Focus);
internal sealed record LiveState(bool Connected = false, bool Active = false, string? Backend = null, string? Error = null,
    int Rate = 0, DeckState Raw = default, MappedFrame Output = default, long Updated = 0);

internal sealed class ControllerHost : IDisposable
{
    private static readonly DeckButton PhysicalPresses = Enum.GetValues<DeckButton>().Aggregate(DeckButton.None, (a,b) => a|b)
        & ~(DeckButton.LeftPadTouch | DeckButton.RightPadTouch | DeckButton.LeftStickTouch | DeckButton.RightStickTouch);
    private readonly Thread _worker;
    private readonly AutoResetEvent _wake = new(false);
    private readonly PanelLease _overlay = new();
    private readonly Func<IDeckConnection?> _open;
    private readonly Func<OutputKind, DriverProbe, IVirtualPad> _create;
    private readonly Func<MappedFrame, bool> _desktop;
    private readonly DesktopOutput _sender = new();
    private volatile Plan _plan;
    private volatile LiveState _live = new();
    private volatile bool _stop;
    private volatile bool _sleep;
    private int _rescan;
    private long _testUntil;
    private readonly Profile _navigation = Profile.Desktop();
    public event Action<Command>? Requested;
    public LiveState Live => _live;

    public ControllerHost(Plan initial, Func<IDeckConnection?>? open = null,
        Func<OutputKind, DriverProbe, IVirtualPad>? create = null, Func<MappedFrame, bool>? desktop = null)
    {
        _plan = initial;
        _open = open ?? DeckTransport.Open;
        _create = create ?? CreatePad;
        _desktop = desktop ?? (frame => _sender.Send(frame));
        _worker = new Thread(Work) { Name = "Deck input", IsBackground = true };
        _worker.Start();
    }

    private static IVirtualPad CreatePad(OutputKind mode, DriverProbe drivers)
    {
        if (mode is OutputKind.PlayStation2 or OutputKind.PlayStation3) return new LegacyPad(mode);
        if (mode is OutputKind.Xbox360 or OutputKind.DualShock4 && drivers.ViGEm)
        {
            try { return new VigemPad(mode); }
            catch (Exception ex) when (drivers.UsbIp) { Suite.Log("ViGEmBus unavailable. Trying USB/IP. " + ex.Message); }
        }
        return new ViiperPad(mode);
    }

    public void Apply(Plan plan)
    {
        _plan = plan;
        _wake.Set();
    }
    public void Reconnect() { Interlocked.Increment(ref _rescan); _wake.Set(); }
    public void Suspend(bool suspend) { _sleep = suspend; Reconnect(); }
    public void TestRumble() => Interlocked.Exchange(ref _testUntil, Environment.TickCount64 + 350);

    private void Work()
    {
        string? prior = null;
        while (!_stop)
        {
            if (_sleep || _plan.Paused)
            {
                _live = new();
                _wake.WaitOne();
                continue;
            }
            try
            {
                int scan = Volatile.Read(ref _rescan);
                using var device = _open();
                if (Volatile.Read(ref _rescan) != scan) continue;
                if (device != null)
                {
                    prior = null;
                    Session(device, scan);
                    continue;
                }
                _live = new();
            }
            catch (Exception ex)
            {
                _live = new(Error: ex.Message);
                if (prior != ex.Message) Suite.Log("Input stopped. " + ex);
                prior = ex.Message;
            }
            if (!_stop) _wake.WaitOne(2000);
        }
    }

    private void Session(IDeckConnection device, int scan)
    {
        IVirtualPad? target = null;
        OutputKind? connectedMode = null;
        bool claimed = false;
        Plan? previous = null;
        var mapper = new Mapper();
        var testerNavigation = new Mapper();
        var repeat = new NavigationRepeat();
        var panel = new PanelNavigator();
        var feedback = new Feedback();
        bool wasPanel = false, heldQam = false;
        bool blockUntilUp = false;
        long lastWatchdog = 0, lastDisplay = 0, lastTime = Stopwatch.GetTimestamp();
        long retryAt = 0, rateStart = Environment.TickCount64;
        int count = 0, rate = 0;
        string? issue = null;
        try
        {
            while (!_stop && !_sleep && Volatile.Read(ref _rescan) == scan)
            {
                var raw = device.Read();
                var plan = _plan;
                if (plan.Paused || _stop || _sleep || Volatile.Read(ref _rescan) != scan) break;
                long now = Environment.TickCount64;
                long time = Stopwatch.GetTimestamp();
                float seconds = (float)Stopwatch.GetElapsedTime(lastTime, time).TotalSeconds;
                lastTime = time;
                bool inPanel = _overlay.IsOpen(now);
                bool qam = raw.Has(DeckButton.QuickAccess);
                bool toggle = qam && !heldQam;
                heldQam = qam;
                var profile = plan.Profile;
                bool handoff = plan.Handoff || profile.Output == OutputKind.SteamInput;
                // Let users complete setup with the Deck itself before a virtual bus exists.
                OutputKind? desired = handoff ? null : plan.Drivers.CanOutput(profile.Output) ? profile.Output :
                    plan.Focus != FocusMode.Game || inPanel ? OutputKind.KeyboardMouse : null;
                bool wantsOutput = desired.HasValue;
                bool controlsChanged = previous != plan;
                if (controlsChanged || wasPanel != inPanel)
                {
                    // A control change can rebuild a profile many times during one drag.
                    // Never release the primary button in the middle of a settings gesture.
                    bool continuingUi = previous?.Focus == FocusMode.Settings && plan.Focus == FocusMode.Settings;
                    if (wasPanel != inPanel || (!continuingUi && !inPanel) || !wantsOutput)
                    {
                        _desktop(default);
                        mapper = new Mapper(mapper.Driving && previous?.Profile.Id == profile.Id && profile.ViceKeys);
                        testerNavigation = new Mapper();
                        repeat = new NavigationRepeat();
                        panel = new PanelNavigator();
                    }
                    if (wasPanel && !inPanel || previous != null && (previous.Focus != plan.Focus ||
                        previous.Profile.Id != profile.Id && plan.Focus == FocusMode.Game))
                        blockUntilUp = true;
                    wasPanel = inPanel;
                    if (controlsChanged || desired != connectedMode)
                    {
                        retryAt = 0;
                        issue = null;
                        if (!wantsOutput || desired != connectedMode)
                        {
                            if (claimed) { Restore(device); claimed = false; }
                            Release(ref target);
                            connectedMode = null;
                            feedback = new Feedback();
                        }
                        previous = plan;
                    }
                }
                if (wantsOutput && !claimed && now >= retryAt)
                {
                    try
                    {
                        if (desired != OutputKind.KeyboardMouse) target = _create(profile.Output, plan.Drivers);
                        connectedMode = desired;
                        claimed = true;
                        lastWatchdog = 0;
                        issue = null;
                    }
                    catch (Exception ex)
                    {
                        issue = "Controller setup failed. " + ex.Message;
                        Suite.Log(issue);
                        retryAt = now + 5000;
                    }
                }
                if (claimed && device.IsDeck && (lastWatchdog == 0 || now - lastWatchdog >= 600))
                {
                    device.Write(DeckProtocol.ClearDesktopButtons());
                    device.Write(DeckProtocol.DisableDesktopMouse());
                    lastWatchdog = now;
                }

                var corrected = plan.Calibration.Apply(raw);
                var mapped = default(MappedFrame);
                if (inPanel)
                {
                    panel.Update(raw, now);
                    if (toggle) Requested?.Invoke(Command.Overlay);
                }
                else if (blockUntilUp)
                {
                    blockUntilUp = (raw.Buttons & PhysicalPresses) != 0 || raw.LeftStick.Length() > .42f ||
                        raw.LeftTrigger > .15f || raw.RightTrigger > .15f;
                }
                else if (!claimed || plan.Focus == FocusMode.Tester)
                {
                    // The test page shows mapped values while sending neutral output.
                    if (plan.Focus == FocusMode.Tester) mapped = mapper.Map(corrected, profile, seconds);
                    if (toggle && (handoff || profile.Binding(DeckButton.QuickAccess) == ActionId.Overlay))
                        Requested?.Invoke(Command.Overlay);
                }
                else
                {
                    var current = plan.Focus == FocusMode.Settings ? _navigation : profile;
                    mapped = mapper.Map(corrected, current, seconds);
                    if (plan.Focus == FocusMode.Settings) repeat.Update(ref mapped, now);
                    if (mapped.Commands != 0) Requested?.Invoke(mapped.Commands);
                }

                if (claimed)
                {
                    var output = mapped;
                    if (plan.Focus == FocusMode.Tester)
                    {
                        var nav = testerNavigation.Map(device.IsDeck ? corrected : corrected with
                            { Buttons = corrected.Buttons & ~DeckButton.View }, _navigation, seconds);
                        output = !inPanel && raw.Has(device.IsDeck ? DeckButton.Steam : DeckButton.View) ? nav : default;
                    }
                    if (!_desktop(output)) issue = "Windows blocked keyboard or mouse output. Check the game’s privilege level.";
                    else if (issue?.StartsWith("Windows blocked") == true) issue = null;
                    if (target != null)
                    {
                        var pad = plan.Focus == FocusMode.Game && !inPanel ? output : default;
                        target.Submit(pad, seconds);
                    }
                    if (device.IsDeck) feedback.Pump(device, profile, inPanel || plan.Focus != FocusMode.Game ? 0 : target?.Motors ?? 0,
                        Tuning.WithThresholds(raw, profile), now, Interlocked.Read(ref _testUntil));
                }

                count++;
                if (now - rateStart >= 1000)
                {
                    rate = (int)Math.Round(count * 1000.0 / (now - rateStart));
                    count = 0; rateStart = now;
                }
                if (now - lastDisplay >= 15 || controlsChanged)
                {
                    _live = new(true, claimed, target?.Backend ?? (claimed ? "Windows" : null), issue, rate, raw, mapped, now);
                    lastDisplay = now;
                }
            }
        }
        finally
        {
            _desktop(default);
            if (claimed) Restore(device);
            Release(ref target);
            _live = new();
        }
    }

    private static void Restore(IDeckConnection device)
    {
        if (!device.IsDeck) return;
        foreach (var item in new[] { DeckProtocol.Rumble(0, 0), DeckProtocol.RestoreDesktopButtons(), DeckProtocol.RestoreDesktopSettings() })
        {
            try { device.Write(item); }
            catch (Exception ex) { Suite.Log("Controller restore. " + ex.Message); }
        }
    }

    private static void Release(ref IVirtualPad? target)
    {
        if (target == null) return;
        try { target.Submit(default, .004f); }
        catch (Exception ex) { Suite.Log("Neutral report. " + ex.Message); }
        try { target.Dispose(); }
        catch (Exception ex) { Suite.Log("Controller release. " + ex.Message); }
        target = null;
    }

    public void Dispose()
    {
        _stop = true;
        _wake.Set();
        if (_worker.Join(1800))
        {
            _wake.Dispose();
            _overlay.Dispose();
        }
    }
}
