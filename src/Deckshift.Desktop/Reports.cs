using System.Windows.Threading;
using static Deckshift.Desktop.Ui;

namespace Deckshift.Desktop;

public abstract partial class Shell
{
    public const int KeepDays = 180;
    private static readonly string[] Topics = ["Buttons", "Mouse", "Vibration", "A game", "Menu", "Other"];
    protected Diagnostics? Reports { get; private set; }

    // Adds what this app knows: games, settings and state.
    protected virtual DiagnosticReport Describe(DiagnosticReport report) => report;

    public void StartReports(Diagnostics reports)
    {
        Reports = reports;
        reports.Changed += () => Dispatcher.InvokeAsync(() => { if (Page is "settings" or "health" && !DialogOpen && IsVisible) RefreshPage(); });
        IsVisibleChanged += (_, _) => { if (IsVisible) Dispatcher.InvokeAsync(AskAboutReports, DispatcherPriority.ApplicationIdle); };
        if (IsVisible) Dispatcher.InvokeAsync(AskAboutReports, DispatcherPriority.ApplicationIdle);
    }

    private void AskAboutReports()
    {
        if (Reports?.Consent.Choice == ReportChoice.Unasked && IsVisible && !DialogOpen) ReportQuestion();
    }

    internal void ReportQuestion()
    {
        void Answer(bool on)
        {
            Dismiss();
            Try(() => Reports?.Choose(on));
            if (on) Toast("Thanks. You can turn this off in Settings.");
        }
        FrameworkElement Point(string icon, string text) => Sides(Text(text, 14, High, false, true), null, Ui.Icon(icon, 17, Accent).MarginOf(0, 1, 12)).MarginOf(0, 6);
        Sheet("Help fix SDC automatically?", Stack(
            Note("Say yes once and SDC reports its own errors from then on. The totals also show which controls need work.", 14),
            Divider(14), Head("What it sends", 16),
            Point("warning", "Errors and crashes, with personal details removed"),
            Point("buttons", "How often and how long each Deck control is pressed, and where the sticks rest"),
            Point("game", "Names of games you play with SDC, the controller used and your control settings"),
            Point("info", "SDC and Windows version, and which Deck you have"),
            Divider(14), Head("What it never sends", 16),
            Point("x", "What you type, the order of your presses, or the names of other apps"),
            Point("x", "Your name, accounts, files or address"),
            Note($"Reports go to a private page for the maker of SDC and are deleted after {KeepDays} days. They carry a random number, not your name.").MarginOf(0, 10),
            Row(Btn("Turn on", () => Answer(true), "check", true), Btn("No thanks", () => Answer(false), ghost: true).MarginOf(10)).MarginOf(0, 14)), 560);
    }

    protected FrameworkElement ReportsCard()
    {
        bool on = Reports?.On == true;
        int waiting = Reports?.Waiting().Length ?? 0;
        string state = !on ? "Off. Errors stay on this PC." : waiting > 0 ? $"On. {waiting} waiting to be sent." :
            Reports?.LastSent is { } sent ? $"On. Last sent at {sent.ToLocalTime():t}." : "On.";
        return Card(Stack(Head("Error reports"), Divider(14),
            Setting("Send errors and control totals", state, Switch("Send errors and control totals", on, value =>
            {
                Try(() => Reports?.Choose(value));
                RefreshPage();
            })), Divider(),
            Setting("Something not working?", "Say what went wrong in a few words. It is sent once, even when automatic reports are off.",
                Btn("Report a problem", ProblemDialog, "warning")),
            Row(Btn("See what is sent", ReportPreview, "info", ghost: true),
                Btn("Delete my reports", () => Confirm("Delete your reports?", "This removes every report from this PC, here and on the private page.", "Delete", ForgetReports), "x", ghost: true).MarginOf(8)).MarginOf(0, 10)));
    }

    private async void ForgetReports()
    {
        if (Reports == null) return;
        bool done = await Reports.Forget();
        Toast(done ? "Your reports are deleted." : "Deleted here. The online copy could not be reached, so try again later.", !done);
    }

    internal void ReportPreview()
    {
        var report = Describe(Reports?.Make(ReportKind.Usage) ?? new DiagnosticReport { App = "SDC", Version = ReleaseVersion.Current.ToString() });
        var text = new TextBox
        {
            Text = report.ToText(), IsReadOnly = true, FontFamily = new FontFamily("Consolas"), FontSize = 13, MaxHeight = 330,
            TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        }.Named("Report contents");
        Sheet("What a report contains", Stack(Note("The regular report, filled with what SDC has counted so far. Error reports add the error text.", 14), text.MarginOf(0, 14)), 640);
    }

    private string _topic = Topics[0];
    public void ProblemDialog() => ProblemDialog("");
    private void ProblemDialog(string written)
    {
        var note = new TextBox { Text = written, MaxLength = 600, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 104, MaxHeight = 160,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto }.Named("What went wrong");
        var send = Btn("Send", () => { }, "out", true);
        send.Click += async (_, _) =>
        {
            if (Reports == null) { Dismiss(); return; }
            send.IsEnabled = false;
            var report = Describe(Reports.Make(ReportKind.Problem)) with { Topic = _topic, Note = Diagnostics.Clean(note.Text) };
            bool sent = false;
            try { sent = await Reports.Send(report); }
            catch (Exception ex) { Suite.Log("Report. " + ex.Message); }
            Dismiss();
            Toast(sent ? "Sent. Thank you." : "Saved. SDC sends it as soon as it can.");
        };
        Sheet("Report a problem", Stack(
            Segments(Topics.Select(t => (t, t)), _topic, topic => { _topic = topic; ProblemDialog(note.Text); }, 36),
            Note("What happened? You can leave this empty.", 14).MarginOf(0, 14, 0, 7), note,
            Note("This goes to a private page with the game, your controller settings and recent totals. Don’t include passwords or personal details.").MarginOf(0, 10),
            Row(send, Glyph("keyboard", "On-screen keyboard", () => Try(() => Suite.Open("osk.exe"))).MarginOf(8),
                Btn("Cancel", Dismiss, ghost: true).MarginOf(8)).MarginOf(0, 14)), 610, note);
    }
}
