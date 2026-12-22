using Deckshift.Windows;

namespace Deckshift;

internal sealed partial class ControllerWindow
{
    private enum Ownership { Automatic, Sdc, Steam }
    private Ownership OwnerChoice => _config.YieldToSteam ? Ownership.Steam :
        _config.SteamGames ? Ownership.Automatic : Ownership.Sdc;

    private void SetOwner(Ownership owner)
    {
        _config.YieldToSteam = owner == Ownership.Steam;
        _config.SteamGames = _config.SteamMenus = owner == Ownership.Automatic;
        Changed(true);
    }

    private FrameworkElement HealthPage()
    {
        Header(Head("Input health", 29), Row(
            Btn("Reset counts", () => { _host?.ClearHealth(); Toast("Session counters reset."); }, "refresh", ghost:true).MarginOf(0, 0, 9),
            Btn("Preview report", () => ReportPreview(), "out")));
        var face = Head("0   /   0", 25);
        var dpad = Head("0   /   0", 25);
        var steam = Head("0", 25);
        var hint = Note("", 14);
        var route = Text("No game input yet", 13, Mid, true);
        var counters = Text("", 13, Mid, false, true);
        var issue = Note("", 13);
        var toggle = Btn("Automatic reports", ReportSetup, "settings");
        var reportStatus = Text("", 14, Accent, true);
        var badge = Badge("This session", "Mint", false);
        Border Stats(string label, TextBlock value, string unit)
        {
            value.Foreground = Accent;
            return Box(Stack(Text(label, 14, High, true), value.MarginOf(0, 5), Note(unit).MarginOf(0, 2)),
                Paint("#10161F"), 10, 14, Line);
        }
        var dashboard = Card(Stack(Section("Game input", "pulse", route),
            Columns(Columns(Stats("Face buttons", face, "Physical / virtual"),
                Stats("D-pad", dpad, "Physical / virtual"), 12),
                Stats("Left to Steam", steam, "Presses with SDC inactive"), 12, 2.04).MarginOf(0, 14),
            hint.MarginOf(0, 12),
            Sides(counters, SmallLink("Details", SignalDetails)).MarginOf(0, 6)), 18);
        var choices = Segments(new[] { (Ownership.Automatic, "Automatic"), (Ownership.Sdc, "Prefer SDC"), (Ownership.Steam, "Prefer Steam") },
            OwnerChoice, SetOwner, 37);
        bool hidden = _steam.DeckHidden;
        var owner = Card(Stack(Section("Controller ownership", "game", SmallLink("Steam help", SteamHelp)),
            choices.MarginOf(0, 13),
            Note(OwnerChoice switch
            {
                Ownership.Steam when hidden => "Steam is set to ignore the Deck, so its layouts can’t work. Let Steam use the Deck or choose Automatic.",
                Ownership.Steam => "SDC releases the controller whenever Steam runs, including outside games. Steam handles mapping and vibration.",
                Ownership.Sdc => "SDC keeps the selected layout. Disable Steam Input in the game’s Steam properties if both apps are sending input.",
                _ when hidden => "SDC runs the Deck everywhere. Steam ignores the built-in controls and sees your virtual controller.",
                _ => "Steam handles its menus and Steam games with Steam Input on. SDC handles everything else, including games where Steam Input is off. Game links take priority."
            }, 14).MarginOf(0, 10), Divider(),
            Setting("Steam and the Deck", hidden ? "Steam ignores the built-in controls." : "Keep your SDC layout in every Steam game.",
                Btn(hidden ? "Change" : "Use SDC everywhere", SteamAccessDialog, primary: !hidden && _steam.Open)), Divider(),
            Setting("Per-game setup", "Use a specific preset for any game.", Btn("Link game", () => LinkGameDialog(Profile), "game"))), 18);
        var controls = Card(Stack(Section("Button response", "buttons", ProfilePicker(153)),
            Note("A press registers immediately. Short release gaps are filtered to stop a single press from firing twice.").MarginOf(0, 10),
            Divider(), Sides(Text("Buttons", 14, Mid), Text(DelayLabel(Profile.ButtonReleaseMs), 14, Accent, true)),
            Sides(Text("D-pad", 14, Mid), Text(DelayLabel(Profile.DpadReleaseMs) +
                (Profile.FourWayDpad ? "   ·   4-way" : "   ·   8-way"), 14, Accent, true)).MarginOf(0, 6),
            Btn("Tune buttons", TuneButtons, "sliders").MarginOf(0, 15)), 18);
        var sharing = Card(Stack(Section("Diagnostics & privacy", "info", reportStatus), Divider(),
            Setting("Automatic GitHub reports", "Opt in to post repeated problems as public issues on whimsyman/SDC using your account.", toggle),
            issue.MarginOf(0, 9),
            Row(SmallLink("Preview data", () => ReportPreview(ReportTopic.Automatic)),
                SmallLink("View issues", () => Try(() => Suite.Open(HealthReport.Issues))).MarginOf(10)).MarginOf(0, 6)), 18);
        long last = 0;
        _render = _ =>
        {
            long now = Environment.TickCount64;
            if (now - last < 180) return;
            last = now;
            var h = _host?.Health ?? default;
            face.Text = $"{h.RawFace:N0}  /  {h.SentFace:N0}";
            dpad.Text = $"{h.RawDpad:N0}  /  {h.SentDpad:N0}";
            steam.Text = $"{h.HandedPresses:N0}";
            route.Text = h.LastRoute switch
            {
                null => "No game input yet",
                InputRoute.Sdc => "Last output   ·   " + Labels.Describe(h.LastOutput),
                InputRoute.SteamMenu => "Steam menus   ·   SDC released",
                _ => "Steam Input   ·   SDC released"
            };
            hint.Text = HealthHint(h);
            counters.Text = $"Gaps merged   {h.MergedButtons + h.MergedDpad:N0}     ·     Jumps filtered   {h.Jumps:N0}     ·     Game rumbles   {h.GameRumbles:N0}";
            bool enabled = _reports?.Consent.Enabled == true;
            toggle.Content = enabled ? "Turn off" : "Set up";
            reportStatus.Text = enabled ? "On   ·   @" + _reports?.Consent.Account : "Off";
            issue.Text = _reports?.Message ?? (_reports?.Consent.Issue is int n ? $"Last public report   ·   #{n}" :
                "Reports contain counters and modes. Game names, raw input, logs and file paths stay private.");
        };
        return Stack(dashboard, Columns(owner, controls).MarginOf(0, 15), sharing.MarginOf(0, 15),
            Sides(Note("Physical / virtual counts cover SDC gamepad output. Remapping can change the totals."), badge).MarginOf(2, 13));
    }

    private static string HealthHint(InputHealth h)
    {
        if (h.LastRoute?.Steam() == true)
            return "SDC stopped sending controller input during the last Steam handoff. Check the Steam layout if presses still double.";
        if (h.LastRoute == null)
            return "Play briefly, then come back to compare presses. These counts cover SDC’s output, not what a game receives.";
        if (h.SteamContext)
            return "SDC sent gamepad input in a Steam window. If a single press moves twice, open Steam help and turn off Steam Input for Xbox controllers.";
        if (h.SentFace > h.RawFace || h.SentDpad > h.RawDpad)
            return "Extra output can come from a mapped grip, stick or pad. Check the active profile and its trackpad behavior.";
        if (h.MergedButtons + h.MergedDpad > 0)
            return "SDC merged brief release gaps. If genuine fast taps go missing, lower the delay under Tune buttons.";
        return "If counts match but the game responds twice, check Steam Input and any other controller software.";
    }

    internal void SignalDetails()
    {
        var h = _host?.Health ?? default;
        DockPanel LineItem(string name, int value) => Sides(Text(name, 14, Mid), Text(value.ToString("N0"), 14, High, true)).MarginOf(0, 8);
        Sheet("Session details", Stack(
            Note("Snapshot since launch or reset. These counters describe the input SDC sees and sends.", 14),
            Divider(), Head("Input", 16),
            LineItem("Button dropouts merged", h.MergedButtons), LineItem("D-pad dropouts merged", h.MergedDpad),
            LineItem("Automatic pad touches ignored", h.GuardedTouches), LineItem("Trackpad position spikes rejected", h.Jumps),
            LineItem("Sampling gaps over 55 ms", h.Gaps), LineItem("Input interruptions", h.Interruptions),
            Divider(), Head("Output", 16),
            LineItem("Steam handoffs", h.Handoffs), LineItem("Mixed gamepad and keyboard or mouse", h.Mixed),
            LineItem("Windows delivery errors", h.WindowsErrors), LineItem("Game vibration starts", h.GameRumbles),
            LineItem("Haptic output errors", h.FeedbackErrors), Divider(),
            Note(h.Finding == InputFinding.None ? "No recurring fault detected by SDC." : HealthReport.Describe(h.Finding), 14),
            Row(Btn("Refresh", SignalDetails, "refresh"), Btn("Preview report", () => ReportPreview(), "out").MarginOf(10)).MarginOf(0, 16)), 535);
    }

    private static string DelayLabel(int n) => n == 0 ? "Off" : n + " ms";

    internal void TuneButtons()
    {
        var p = Profile;
        var body = Stack(Head(p.Name, 17),
            Note("These settings apply to this profile when SDC is in control. Zero turns filtering off.").MarginOf(0, 5),
            Divider(14),
            Range("Button release filter", p.ButtonReleaseMs, 0, 40, v => { p.ButtonReleaseMs = v; Changed(); }, format: DelayLabel),
            Note("For face buttons, bumpers, grips, stick clicks, menu and shortcut buttons.").MarginOf(0, 3, 0, 13),
            Range("D-pad release filter", p.DpadReleaseMs, 0, 60, v => { p.DpadReleaseMs = v; Changed(); }, format: DelayLabel),
            Note("Keeps a brief drop in contact from registering a second step. A change of direction responds immediately.").MarginOf(0, 3),
            Divider(14), Option("Four-way D-pad", "Keep one direction during diagonals. Leave off for games that need diagonal moves.",
                p.FourWayDpad, on => { p.FourWayDpad = on; Changed(); }));
        if (p.Virtual && !p.Touchpad)
            body.Children.Add(Option("Ignore stray pad touches", "Keep automatic pads from adding directions or stick movement. Clicks and explicit mappings still work.",
                p.GuardPadTouches, on => { p.GuardPadTouches = on; Changed(); }).MarginOf(0, 16));
        body.Children.Add(Divider(14));
        body.Children.Add(Row(Btn("Done", () => { Dismiss(); RefreshPage(); }, "check", true),
            Btn("Restore defaults", () =>
            {
                p.ButtonReleaseMs = 12; p.DpadReleaseMs = 20; p.FourWayDpad = false; p.GuardPadTouches = true;
                Changed(); TuneButtons();
            }, ghost:true).MarginOf(10)));
        Sheet("Button response", body, 552);
    }
}
