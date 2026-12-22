using System.Diagnostics;

namespace Deckshift.Windows;

internal enum FocusMode { Game, Settings, Tester, OriginalDesktop }
internal sealed record Plan(Profile Profile, Calibration Calibration, DriverProbe Drivers, bool Paused, bool Handoff, FocusMode Focus,
    PointerSettings? Pointer = null, InputRoute Route = InputRoute.Sdc, bool SteamContext = false, bool LocalOnly = false);
internal sealed record LiveState(bool Connected = false, bool Active = false, string? Backend = null, string? Error = null,
    int Rate = 0, DeckState Raw = default, MappedFrame Output = default, long Updated = 0,
    HapticStatus Feedback = default, GameFeedback RecentGame = default, long LastGameAt = 0, bool Connecting = false);

internal sealed class ControllerHost : IDisposable
{
    private static readonly DeckButton PhysicalPresses = Enum.GetValues<DeckButton>().Aggregate(DeckButton.None, (a,b) => a|b)
        & ~(DeckButton.LeftPadTouch | DeckButton.RightPadTouch | DeckButton.LeftStickTouch | DeckButton.RightStickTouch);
    private readonly Thread _worker;
    private readonly AutoResetEvent _wake = new(false);
    private readonly PanelLease _overlay = new();
    private readonly Func<IDeckConnection?> _open;
    private readonly Func<OutputKind, DriverProbe, CancellationToken, IVirtualPad> _create;
    private Task<IVirtualPad>? _attaching;
    private CancellationTokenSource? _attachStop;
    private Task _retiring = Task.CompletedTask;
    private readonly Func<MappedFrame, bool> _desktop;
    private readonly DesktopOutput _sender = new();
    private volatile Plan _plan;
    private volatile LiveState _live = new();
    private volatile bool _stop;
    private volatile bool _sleep;
    private int _rescan;
    private int _test;
    private InputMeter _meter = new();
    private sealed record Snapshot(InputHealth Health);
    private volatile Snapshot _health = new(default);
    private int _clearHealth;
    public InputHealth Health => _health.Health;
    private PressMeter _presses = new();
    public volatile bool CountPresses;
    public ControlUse PeekPresses() => _presses.Read();
    public ControlUse TakePresses() => Interlocked.Exchange(ref _presses, new()).Read();
    public bool PanelOpen => _panelOpen;
    private volatile bool _panelOpen;
    public void ClearHealth() { Interlocked.Exchange(ref _clearHealth, 1); _health = new(default); _wake.Set(); }
    // The desktop layout with the feedback of the selected profile, so the mouse feels the same everywhere.
    private Profile _navigation = Profile.Desktop();
    private Profile? _navigationFeel;
    private Profile Navigation(Profile profile)
    {
        if (_navigationFeel == profile) return _navigation;
        var next = Profile.Desktop();
        next.Id = _navigation.Id;
        (next.Haptics, next.Rumble, next.TapFeedback) = (profile.Haptics, profile.Rumble, profile.TapFeedback);
        _navigationFeel = profile;
        return _navigation = next;
    }
    public event Action<Command>? Requested;
    public LiveState Live => _live;

    public ControllerHost(Plan initial, Func<IDeckConnection?>? open = null,
        Func<OutputKind, DriverProbe, IVirtualPad>? create = null, Func<MappedFrame, bool>? desktop = null)
    {
        _plan = initial;
        _open = open ?? DeckTransport.Open;
        _create = create == null ? CreatePad : (mode, drivers, _) => create(mode, drivers);
        _desktop = desktop ?? (frame => _sender.Send(frame));
        _worker = new Thread(Work) { Name = "Deck input", IsBackground = true };
        _worker.Start();
    }

    private static bool _noXboxOne;

    internal static IVirtualPad CreatePad(OutputKind mode, DriverProbe drivers, CancellationToken cancellation)
    {
        if (mode == OutputKind.XboxOne)
        {
            // Games read both Xbox controllers the same way, so the older one can always stand in.
            if (!_noXboxOne)
                try { return new XboxOnePad(cancellation: cancellation); }
                // Switching profiles during setup also stops it. That says nothing about the controller.
                catch (Exception ex) when (ex is not OperationCanceledException && !cancellation.IsCancellationRequested)
                {
                    _noXboxOne = true;
                    Suite.Log("Xbox One controller unavailable. Using Xbox 360 until SDC restarts. " + ex.Message);
                }
            mode = OutputKind.Xbox360;
        }
        if (mode is OutputKind.PlayStation2 or OutputKind.PlayStation3) return new LegacyPad(mode, cancellation: cancellation);
        if (mode is OutputKind.Xbox360 or OutputKind.DualShock4 && drivers.ViGEm)
        {
            try { return new VigemPad(mode); }
            catch (Exception ex) when (drivers.UsbIp) { Suite.Log("ViGEmBus unavailable. Trying USB/IP. " + ex.Message); }
        }
        return new ViiperPad(mode, cancellation: cancellation);
    }

    // Only the input thread owns the pending operation. Driver calls can take seconds.
    // Keep reading the Deck, and never attach two pads at once during profile changes.
    private IVirtualPad? PollAttachment(OutputKind mode, DriverProbe drivers)
    {
        if (!_retiring.IsCompleted) return null;
        if (_attaching == null)
        {
            _attachStop = new();
            var token = _attachStop.Token;
            _attaching = Task.Factory.StartNew(() => _create(mode, drivers, token),
                token, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }
        if (!_attaching.IsCompleted) return null;
        var ready = _attaching;
        _attaching = null;
        _attachStop!.Dispose();
        _attachStop = null;
        return ready.GetAwaiter().GetResult();
    }

    private void CancelAttachment()
    {
        if (_attaching == null) return;
        var pending = _attaching;
        var stop = _attachStop!;
        _attachStop = null;
        _attaching = null;
        stop.Cancel();
        _retiring = Task.Run(async () =>
        {
            try
            {
                Release(await pending.ConfigureAwait(false));
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Suite.Log("Canceled controller setup. " + ex.Message); }
            finally { stop.Dispose(); }
        });
    }

    public void Apply(Plan plan)
    {
        _plan = plan;
        _wake.Set();
    }
    public void Reconnect() { Interlocked.Increment(ref _rescan); _wake.Set(); }
    public void Suspend(bool suspend) { _sleep = suspend; Reconnect(); }
    public void TestRumble(HapticSide side = HapticSide.Both)
    {
        if (_live.Active && _live.Feedback.Device != HapticDevice.None)
            Interlocked.Exchange(ref _test, 1 + (int)side);
    }

    private void Work()
    {
        Responsive.InputThread();
        string? prior = null;
        while (!_stop)
        {
            if (Interlocked.Exchange(ref _clearHealth, 0) != 0) _meter = new();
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
                _meter.Interrupted();
                _health = new(_meter.Totals);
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
        var feedback = new HapticMixer();
        var buttons = new ButtonFilter();
        _meter.BeginSession();
        long nextHealth = 0;
        FeedbackWriter? writer = null;
        GameFeedback recentGame = default;
        long lastGameAt = 0;
        bool wasPanel = false, heldQam = false;
        bool blockUntilUp = false;
        long lastWatchdog = 0, lastDisplay = 0, lastTime = Stopwatch.GetTimestamp();
        long retryAt = 0, rateStart = Environment.TickCount64;
        int count = 0, rate = 0;
        uint lastSequence = 0;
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
                bool gap = seconds > .055f;
                lastTime = time;
                // Neptune samples at 250 Hz. Queued reads after a Windows scheduling stall
                // can arrive back to back. Use the device clock to integrate stick velocity.
                if (device.IsDeck && lastSequence != 0 && seconds < .055f)
                {
                    var steps = unchecked(raw.Sequence - lastSequence);
                    if (steps is > 0 and <= 12) seconds = steps * .004f;
                    else if (steps > 12) seconds = .060f;
                }
                lastSequence = raw.Sequence;
                bool inPanel = _panelOpen = _overlay.IsOpen(now);
                if (CountPresses) Volatile.Read(ref _presses).Sample(raw, now, seconds);
                bool qam = raw.Has(DeckButton.QuickAccess);
                bool toggle = qam && !heldQam;
                heldQam = qam;
                var profile = plan.Profile;
                bool handoff = plan.Handoff || profile.Output == OutputKind.SteamInput;
                bool original = plan.Focus == FocusMode.OriginalDesktop && !inPanel;
                // Let users complete setup with the Deck itself before a virtual bus exists.
                OutputKind? desired = handoff ? null : plan.LocalOnly ? OutputKind.KeyboardMouse : plan.Drivers.CanOutput(profile.Output) ? profile.Output :
                    plan.Focus != FocusMode.Game || inPanel ? OutputKind.KeyboardMouse : null;
                bool wantsOutput = desired.HasValue;
                bool controlsChanged = previous != plan;
                // Steam starting or a driver appearing does not change what the buttons do.
                // Releasing held input for it would turn one press into two.
                bool remap = desired != connectedMode || previous == null ||
                    previous with { Drivers = plan.Drivers, Route = plan.Route, SteamContext = plan.SteamContext } != plan;
                if (controlsChanged || wasPanel != inPanel)
                {
                    if (previous?.Profile.Id != profile.Id || desired != connectedMode)
                    {
                        recentGame = default;
                        lastGameAt = 0;
                    }
                    if (previous?.Focus != plan.Focus || previous.Profile.Id != profile.Id || wasPanel != inPanel)
                    {
                        feedback.Cancel();
                        target?.ClearFeedback();
                        Interlocked.Exchange(ref _test, 0);
                    }
                    // A control change can rebuild a profile many times during one drag.
                    // Never release the primary button in the middle of a settings gesture.
                    bool continuingUi = previous?.Focus == FocusMode.Settings && plan.Focus == FocusMode.Settings;
                    if (wasPanel != inPanel || (remap && !continuingUi && !inPanel) || !wantsOutput)
                    {
                        _desktop(default);
                        mapper = new Mapper(mapper.Driving && previous?.Profile.Id == profile.Id && profile.ViceKeys);
                        buttons.Reset();
                        testerNavigation = new Mapper();
                        repeat = new NavigationRepeat();
                        panel = new PanelNavigator();
                    }
                    if (wasPanel && !inPanel || previous != null && (previous.Focus != plan.Focus || previous.Handoff != plan.Handoff ||
                        previous.Profile.Id != profile.Id && plan.Focus == FocusMode.Game))
                        blockUntilUp = true;
                    wasPanel = inPanel;
                    if (controlsChanged || desired != connectedMode)
                    {
                        if (!wantsOutput || desired != connectedMode)
                        {
                            retryAt = 0;
                            issue = null;
                            CancelAttachment();
                            if (claimed) { Restore(device, ref writer); claimed = false; }
                            Retire(ref target);
                            connectedMode = desired;
                            feedback = new HapticMixer();
                        }
                        previous = plan;
                    }
                }
                bool needsPad = wantsOutput && desired != OutputKind.KeyboardMouse;
                if (needsPad && target == null && now >= retryAt)
                {
                    try
                    {
                        target = PollAttachment(profile.Output, plan.Drivers);
                        if (retryAt != 0) { issue = null; retryAt = 0; }
                    }
                    catch (Exception ex)
                    {
                        issue = "Controller setup failed. " + ex.Message;
                        Suite.Log(issue);
                        retryAt = Environment.TickCount64 + 5000;
                    }
                }
                // Navigation, mouse and local haptics work during virtual device setup.
                // In a game leave firmware controls available until the output exists.
                bool mapInput = wantsOutput && !original && (!needsPad || target != null || plan.Focus != FocusMode.Game || inPanel);
                if (mapInput && !claimed)
                {
                    // A press which launched a game or was already handled by firmware
                    // must not be replayed through the newly attached controller.
                    blockUntilUp |= (raw.Buttons & PhysicalPresses) != 0 || raw.LeftTrigger > .15f || raw.RightTrigger > .15f;
                    claimed = true;
                    device.BeginFeedback();
                    lastWatchdog = 0;
                }
                else if (!mapInput && claimed)
                {
                    _desktop(default);
                    target?.Submit(default, .004f);
                    target?.ClearFeedback();
                    Restore(device, ref writer);
                    claimed = false;
                    feedback = new HapticMixer();
                }
                if (claimed && writer == null && device.FeedbackDevice != HapticDevice.None)
                {
                    writer = new FeedbackWriter(device);
                    lastWatchdog = now;
                }

                var corrected = plan.Calibration.Apply(raw);
                if (claimed && !blockUntilUp)
                    corrected = corrected with { Buttons = buttons.Step(raw.Buttons, seconds, profile.ButtonReleaseMs) };
                var mapped = default(MappedFrame);
                bool filtered = false, rumbling = false;
                if (inPanel)
                {
                    panel.Update(corrected, now);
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
                    if (plan.Focus == FocusMode.Tester)
                    {
                        mapped = mapper.Map(corrected, profile, seconds, plan.Pointer);
                        filtered = true;
                    }
                    if (toggle && (handoff || original || profile.Binding(DeckButton.QuickAccess) == ActionId.Overlay))
                        Requested?.Invoke(Command.Overlay);
                }
                else
                {
                    var current = plan.Focus == FocusMode.Settings ? Navigation(profile) : profile;
                    mapped = mapper.Map(corrected, current, seconds, plan.Pointer);
                    filtered = true;
                    if (plan.Focus == FocusMode.Settings) repeat.Update(ref mapped, now);
                    if (mapped.Commands != 0) Requested?.Invoke(mapped.Commands);
                }

                if (claimed)
                {
                    var output = mapped;
                    if (plan.Focus == FocusMode.Tester)
                    {
                        var nav = testerNavigation.Map(device.IsDeck ? corrected : corrected with
                            { Buttons = corrected.Buttons & ~DeckButton.View }, Navigation(profile), seconds, plan.Pointer);
                        output = !inPanel && raw.Has(device.IsDeck ? DeckButton.Steam : DeckButton.View) ? nav : default;
                    }
                    if (!_desktop(output)) issue = "Windows blocked keyboard or mouse output. Check the game’s privilege level.";
                    else if (issue?.StartsWith("Windows blocked") == true) issue = null;
                    if (target != null)
                    {
                        var pad = plan.Focus == FocusMode.Game && !inPanel ? output : default;
                        target.Submit(pad, seconds);
                    }
                    if (writer != null)
                    {
                        int test = Interlocked.Exchange(ref _test, 0);
                        if (test != 0) feedback.Test((HapticSide)(test - 1), now);
                        bool gameFocus = !inPanel && plan.Focus == FocusMode.Game && !blockUntilUp;
                        var game = gameFocus && target != null ? target.ReadFeedback(now) : default;
                        if (game.Levels.Active) { recentGame = game; lastGameAt = now; rumbling = true; }
                        feedback.PreferMotorTaps = writer.MotorFallback;
                        feedback.PreferPulseRumble = writer.PulseFallback;
                        var tactile = filtered ? corrected with { Buttons = mapper.FilteredButtons } : corrected;
                        // Clicks and ticks follow the layout which is moving the mouse right now.
                        var feel = plan.Focus == FocusMode.Settings ? Navigation(profile) : profile;
                        var command = feedback.Step(device.FeedbackDevice, feel, game, tactile, mapped, now,
                            !blockUntilUp || inPanel);
                        bool refresh = device.IsDeck && now - lastWatchdog >= 600;
                        writer.Post(command, refresh);
                        if (refresh) lastWatchdog = now;
                    }
                }

                if (Interlocked.Exchange(ref _clearHealth, 0) != 0) { _meter = new(); nextHealth = 0; }
                _meter.Sample(raw, mapped, profile, plan.Route,
                    claimed && target != null && !inPanel && !blockUntilUp && plan.Focus == FocusMode.Game,
                    plan.SteamContext, !device.IsDeck, gap || seconds > .055f,
                    filtered ? buttons.Rejoined : 0, filtered && mapper.RejoinedDpad, rumbling,
                    writer?.Error != null, issue?.StartsWith("Windows blocked") == true);
                if (now >= nextHealth || controlsChanged)
                {
                    _health = new(_meter.Totals);
                    nextHealth = now + 180;
                }
                count++;
                if (now - rateStart >= 1000)
                {
                    rate = (int)Math.Round(count * 1000.0 / (now - rateStart));
                    count = 0; rateStart = now;
                }
                if (now - lastDisplay >= 15 || controlsChanged)
                {
                    _live = new(true, claimed, target?.Backend ?? (claimed ? "Windows" : null), issue, rate, raw, mapped, now,
                        feedback.Status with { Error = writer?.Error }, recentGame, lastGameAt,
                        Connecting: needsPad && target == null && retryAt == 0);
                    lastDisplay = now;
                }
            }
        }
        finally
        {
            _health = new(_meter.Totals);
            _panelOpen = false;
            CancelAttachment();
            _desktop(default);
            if (claimed) Restore(device, ref writer);
            Retire(ref target);
            _live = new();
        }
    }

    private static void Restore(IDeckConnection device, ref FeedbackWriter? writer)
    {
        writer?.Dispose();
        writer = null;
        if (device.FeedbackDevice != HapticDevice.None)
        {
            try { device.SendFeedback(new(FeedbackWrite.Rumble, default)); }
            catch (Exception ex) { Suite.Log("Stop feedback. " + ex.Message); }
        }
        try { device.EndFeedback(); }
        catch (Exception ex) { Suite.Log("Release feedback. " + ex.Message); }
        if (!device.IsDeck) return;
        foreach (var item in new[] { DeckProtocol.RestoreDesktopButtons(), DeckProtocol.RestoreDesktopSettings() })
        {
            try { device.Write(item); }
            catch (Exception ex) { Suite.Log("Controller restore. " + ex.Message); }
        }
    }

    private void Retire(ref IVirtualPad? target)
    {
        if (target == null) return;
        try { target.Submit(default, .004f); }
        catch (Exception ex) { Suite.Log("Neutral report. " + ex.Message); }
        var pad = target;
        target = null;
        _retiring = Task.Run(() => Release(pad));
    }

    private static void Release(IVirtualPad target)
    {
        try { target.Dispose(); }
        catch (Exception ex) { Suite.Log("Controller release. " + ex.Message); }
    }

    public void Dispose()
    {
        _stop = true;
        _wake.Set();
        if (_worker.Join(1800))
        {
            _retiring.Wait(2400);
            _wake.Dispose();
            _overlay.Dispose();
        }
    }
}
