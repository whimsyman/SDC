using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Deckshift.Windows;

internal interface IIssueClient
{
    Task<string> Account(CancellationToken stop);
    Task<int> Post(HealthReport report, CancellationToken stop);
}

// Use the user's own GitHub CLI installation. No bundled or exported tokens,
// anonymous collector, arbitrary target URL, free-form body or shell commands.
internal sealed class GitHubIssues : IIssueClient
{
    private static readonly string Executable = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "GitHub CLI", "gh.exe");
    public static bool Available => File.Exists(Executable);

    public static void Login()
    {
        if (!Available) throw new IOException("Install GitHub CLI first.");
        // Only called after the user clicks Sign in. The CLI handles the interactive flow.
        Process.Start(new ProcessStartInfo(Executable)
        {
            UseShellExecute = true, Arguments = "auth login --hostname github.com --web"
        })?.Dispose();
    }

    public async Task<string> Account(CancellationToken stop)
    {
        var name = await Api("user", ".login", null, stop);
        return ReportConsent.IsLogin(name) ? name : throw new IOException("Check GitHub sign-in.");
    }

    public async Task<int> Post(HealthReport report, CancellationToken stop)
    {
        string body = JsonSerializer.Serialize(new { title = report.Title, body = report.Body });
        string value = await Api("repos/" + HealthReport.Project + "/issues", ".number", body, stop);
        return int.TryParse(value, CultureInfo.InvariantCulture, out int number) && number > 0
            ? number : throw new IOException("GitHub did not confirm this report.");
    }

    private static async Task<string> Api(string endpoint, string selector, string? body, CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();
        if (!Available) throw new IOException("Install GitHub CLI first.");
        var info = new ProcessStartInfo(Executable)
        {
            UseShellExecute = false, CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(Executable)!,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false)
        };
        info.Environment["GH_PROMPT_DISABLED"] = "1";
        info.Environment["GH_NO_UPDATE_NOTIFIER"] = "1";
        info.Environment["GH_NO_EXTENSION_UPDATE_NOTIFIER"] = "1";
        info.Environment["GH_NO_TELEMETRY"] = "1";
        info.Environment.Remove("GH_TOKEN");
        info.Environment.Remove("GITHUB_TOKEN");
        info.Environment.Remove("GH_DEBUG");
        foreach (var arg in new[] { "api", "--hostname", "github.com", endpoint, "--jq", selector, "--method", body == null ? "GET" : "POST" })
            info.ArgumentList.Add(arg);
        if (body != null) { info.ArgumentList.Add("--input"); info.ArgumentList.Add("-"); }
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        using var process = Process.Start(info) ?? throw new IOException("Could not open GitHub CLI.");
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(deadline.Token);
            var errors = process.StandardError.ReadToEndAsync(deadline.Token);
            if (body != null) await process.StandardInput.WriteAsync(body.AsMemory(), deadline.Token);
            process.StandardInput.Close();
            await process.WaitForExitAsync(deadline.Token);
            await errors; // Never log CLI output or server messages.
            if (process.ExitCode != 0) throw new IOException("GitHub could not complete the request.");
            return (await output).Trim();
        }
        finally
        {
            if (!process.HasExited) { try { process.Kill(); } catch (Exception) { } }
        }
    }
}

// The dispatcher owns all state. Only a verified identity and a second,
// explicit consent action can enable unattended public reports.
internal sealed class IssueReports : IDisposable
{
    private readonly IIssueClient _client;
    private readonly Action<ReportConsent> _save;
    private CancellationTokenSource? _pending;
    private DateTimeOffset _backoff;
    public ReportConsent Consent { get; private set; }
    public string? Message { get; private set; }
    public bool Busy => _pending != null;

    public IssueReports(ReportConsent consent, IIssueClient client, Action<ReportConsent> save)
    {
        Consent = consent;
        _client = client;
        _save = save;
    }

    public static IssueReports Load()
    {
        string file = Path.Combine(Suite.DataDir, "reports.json");
        return new(SettingsFile.Load<ReportConsent>(file, _ => { }, Suite.Log),
            new GitHubIssues(), c => SettingsFile.Save(file, c));
    }

    public void Enable(string account)
    {
        if (!ReportConsent.IsLogin(account)) throw new InvalidDataException("Check the signed-in account.");
        var consent = Consent with { Accepted = ReportConsent.Schema, Account = account };
        _save(consent);
        Consent = consent;
        Message = null;
    }

    public void Disable()
    {
        _pending?.Cancel();
        Consent = Consent.Disable();
        Message = null;
        _save(Consent);
    }

    public async Task Check(InputHealth health, DateTimeOffset now)
    {
        if (Busy || now < _backoff || !Consent.CanSend(health.Finding, now)) return;
        using var active = new CancellationTokenSource();
        _pending = active;
        bool attempted = false;
        try
        {
            string name = await _client.Account(active.Token);
            active.Token.ThrowIfCancellationRequested();
            if (!string.Equals(name, Consent.Account, StringComparison.OrdinalIgnoreCase))
            {
                Disable();
                Message = "GitHub account changed. Turn reports on again to approve this account.";
                return;
            }
            var reserved = Consent with { LastAttempt = now, Issue = null };
            _save(reserved);
            Consent = reserved;
            attempted = true;
            var number = await _client.Post(new HealthReport(health, ReportTopic.Automatic), active.Token);
            active.Token.ThrowIfCancellationRequested();
            Consent = reserved with { Issue = number, LastRelease = ReleaseVersion.Current.ToString(), LastFinding = health.Finding };
            _save(Consent);
            Message = "Public report sent as issue #" + number + ".";
        }
        catch (Exception)
        {
            if (active.IsCancellationRequested) return;
            _backoff = now.AddMinutes(30);
            Message = attempted ? "Report unconfirmed. Check GitHub before posting manually. Automatic retries wait 24 hours."
                : "Report paused. Check your GitHub CLI sign-in and connection.";
        }
        finally { _pending = null; }
    }

    public void Dispose() => _pending?.Cancel();
}
