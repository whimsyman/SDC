using Deckshift.Windows;

namespace Deckshift;

internal sealed partial class ControllerWindow
{
    private CancellationTokenSource? _accountCheck;

    internal void ReportPreview(ReportTopic topic = ReportTopic.DoubleInput)
    {
        var report = new HealthReport(_host?.Health ?? default, topic);
        var body = Stack(Note("GitHub issues on whimsyman/SDC are public and show your GitHub username. Review these totals before sharing.", 14));
        if (topic != ReportTopic.Automatic)
            body.Children.Add(Segments(new[] { (ReportTopic.DoubleInput, "Double input"), (ReportTopic.Pointer, "Mouse"),
                (ReportTopic.Vibration, "Vibration"), (ReportTopic.Other, "Other") }, topic, ReportPreview, 34).MarginOf(0, 13));
        body.Children.Add(Box(Stack(Text(report.Title, 15, Accent, true, true),
            Text(report.Body, 13, Mid, false, true).MarginOf(0, 9)), Paint("#10161F"), 10, 14, Line).MarginOf(0, 13));
        if (topic != ReportTopic.Automatic)
        {
            body.Children.Add(Note("Opening the draft sends these details to GitHub in a browser URL. You decide whether to submit the issue.").MarginOf(0, 12));
            body.Children.Add(Row(Btn("Open GitHub draft", () => Try(() => Suite.Open(report.Draft)), "out", true),
                Btn("Copy details", () => Try(() => { Clipboard.SetText(report.Body); Toast("Copied diagnostic summary."); }),
                    "copy", ghost:true).MarginOf(9)).MarginOf(0, 14));
        }
        else body.Children.Add(Note("Automatic reports use this format with the detected problem and counters at send time.").MarginOf(0, 12));
        Sheet(topic == ReportTopic.Automatic ? "Automatic report preview" : "Report preview", body, 630);
    }

    internal void ReportSetup()
    {
        if (_reports?.Consent.Enabled == true)
        {
            Try(() => { _reports.Disable(); RefreshPage(); Toast("Automatic reports are off."); });
            return;
        }
        var status = Note(GitHubIssues.Available ?
            "Use Check account to verify the signed-in GitHub CLI account before deciding." :
            "Automatic reports require GitHub CLI for Windows. You can always open a draft manually without it.", 14);
        var check = Btn("Check account", () => { }, "check", true);
        check.IsEnabled = GitHubIssues.Available && !_preview;
        check.Click += async (_, _) =>
        {
            check.IsEnabled = false;
            status.Text = "Checking your GitHub account…";
            using var stop = new CancellationTokenSource();
            _accountCheck = stop;
            try
            {
                var name = await new GitHubIssues().Account(stop.Token);
                if (stop.IsCancellationRequested || _stopped || !DialogOpen) return;
                Confirm("Allow public reports?", $"SDC will post public issues as @{name} on {HealthReport.Project} when problems recur. " +
                    "Anyone can see the report and username. Counts start over now. Turning this off stops future reports and leaves existing issues public.",
                    "Enable reports", () =>
                    {
                        _reports!.Enable(name);
                        _host?.ClearHealth();
                        _nextReportCheck = Environment.TickCount64 + 30000;
                        RefreshPage();
                        Toast("Automatic public reports enabled for @" + name + ".");
                    });
            }
            catch (Exception)
            {
                if (!stop.IsCancellationRequested) status.Text = "Couldn’t verify the account. Check your connection and sign in through GitHub CLI.";
            }
            finally { check.IsEnabled = true; _accountCheck = null; }
        };
        var setup = GitHubIssues.Available ? Btn("Sign in", () => Try(GitHubIssues.Login), "out", ghost:true) :
            Btn("Get GitHub CLI", () => Try(() => Suite.Open("https://cli.github.com/")), "out");
        Sheet("Automatic reports", Stack(
            Sides(Head("Public GitHub issues", 17), Badge("Off", "Low")),
            Note("After you opt in, SDC can open an issue under your GitHub account on whimsyman/SDC. Anyone can see it.", 14).MarginOf(0, 7),
            Divider(15),
            Head("What triggers a report", 16),
            Note("Repeated contact dropouts, pointer spikes, sampling gaps, connection failures, mixed output or feedback errors. At most one automatic attempt every 24 hours.", 14).MarginOf(0, 5),
            Divider(15),
            Head("What gets shared", 16),
            Note("SDC version, Windows build, controller mode and session counters. No game names, raw button presses, log files, paths or hardware IDs.", 14).MarginOf(0, 5),
            SmallLink("Preview automatic report", () => ReportPreview(ReportTopic.Automatic)).MarginOf(0, 7),
            Divider(15), status, Row(check, setup.MarginOf(8),
                Btn("Cancel", Dismiss, ghost:true).MarginOf(7)).MarginOf(0, 15)), 590);
    }
}
