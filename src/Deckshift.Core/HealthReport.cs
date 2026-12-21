namespace Deckshift.Core;

public enum ReportTopic { Automatic, DoubleInput, Pointer, Vibration, Other }

// A report has no free text, profile, process, device or log fields. Keep the
// preview, the browser draft and the unattended payload on the same code path.
public sealed class HealthReport
{
    public const string Project = "whimsyman/SDC";
    public const string Issues = "https://github.com/" + Project + "/issues";
    public string Title { get; }
    public string Body { get; }
    public string Draft => Issues + "/new?title=" + Uri.EscapeDataString(Title) + "&body=" + Uri.EscapeDataString(Body);

    public static string Describe(InputFinding finding) => finding switch
    {
        InputFinding.Connection => "Repeated input interruptions",
        InputFinding.Feedback => "Haptic output errors",
        InputFinding.WindowsOutput => "Windows input delivery errors",
        InputFinding.ContactBounce => "Brief button dropouts",
        InputFinding.PointerJumps => "Trackpad jumps filtered",
        InputFinding.SampleGaps => "Input sampling gaps",
        InputFinding.MixedOutput => "Simultaneous keyboard and gamepad output",
        _ => "Input diagnostics"
    };

    public HealthReport(InputHealth h, ReportTopic topic)
    {
        string subject = topic switch
        {
            ReportTopic.DoubleInput => "Double input",
            ReportTopic.Pointer => "Pointer movement",
            ReportTopic.Vibration => "Vibration",
            _ => Describe(h.Finding)
        };
        string source = topic == ReportTopic.Automatic ? "Automatic" : "Manual";
        string path = h.LastRoute == null ? "No controller activity recorded" :
            $"{(h.External ? "External" : "Deck")} / {h.LastRoute} / {h.LastOutput} / Steam foreground {h.SteamContext}";
        Title = $"[SDC {ReleaseVersion.Current}] {subject}";
        Body = $"""
            {source} report from SDC {ReleaseVersion.Current} on Windows build {Environment.OSVersion.Version.Build}
            Last route: {path}

            | Session counter | Total |
            | --- | ---: |
            | Input samples | {h.Samples} |
            | Face presses in / virtual out | {h.RawFace} / {h.SentFace} |
            | D-pad presses in / virtual out | {h.RawDpad} / {h.SentDpad} |
            | Merged button / D-pad gaps | {h.MergedButtons} / {h.MergedDpad} |
            | Steam handoffs / presses left to Steam | {h.Handoffs} / {h.HandedPresses} |
            | Ignored automatic pad touches | {h.GuardedTouches} |
            | Trackpad jumps filtered | {h.Jumps} |
            | Sampling gaps over 55 ms | {h.Gaps} |
            | Input interruptions | {h.Interruptions} |
            | Mixed gamepad and keyboard or mouse | {h.Mixed} |
            | Windows delivery errors | {h.WindowsErrors} |
            | Game vibration starts / haptic errors | {h.GameRumbles} / {h.FeedbackErrors} |

            SDC measures its own output. Game-side events and Steam Input delivery are unknown.
            """;
    }
}

// Persist independently of profiles. Consent belongs to this Windows user,
// report format and GitHub account. A retry after an ambiguous POST could
// create duplicate public issues, so reserve the day before sending.
public sealed record ReportConsent
{
    public const int Schema = 1;
    public int Accepted { get; init; }
    public string? Account { get; init; }
    public DateTimeOffset? LastAttempt { get; init; }
    public int? Issue { get; init; }
    public string? LastRelease { get; init; }
    public InputFinding LastFinding { get; init; }
    public bool Enabled => Accepted == Schema && IsLogin(Account);

    public static bool IsLogin(string? name) => name is { Length: > 0 and <= 39 } &&
        name.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    public bool CanSend(InputFinding finding, DateTimeOffset now) => Enabled && finding != InputFinding.None &&
        (LastAttempt == null || now - LastAttempt >= TimeSpan.FromDays(1)) &&
        (LastRelease != ReleaseVersion.Current.ToString() || LastFinding != finding);

    public ReportConsent Disable() => this with { Accepted = 0, Account = null };
}
