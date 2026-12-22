using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Win32;

namespace Deckshift.Desktop;

public enum ReportChoice { Unasked, On, Off }

public sealed record ReportConsent
{
    public ReportChoice Choice { get; init; }
    public string Id { get; init; } = "";
}

/// <summary>
/// Saves reports on this PC and sends them to the address the project site names. Both apps share one
/// choice. Until someone says yes, nothing is saved or sent, except a problem they send themselves.
/// </summary>
public sealed class Diagnostics : IDisposable
{
    public const string Site = "https://sdc.justloofy.dev", Settings = Site + "/app.json";
    private const int KeepFiles = 40;
    private static readonly TimeSpan Regular = TimeSpan.FromMinutes(15);
    private readonly string _app, _folder, _file;
    private readonly HttpClient _http;
    private readonly ErrorLog _errors = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _sending = new(1, 1);
    private DateTimeOffset _nextErrors, _retry;
    private Uri? _address;
    public ReportConsent Consent { get; private set; } = null!;
    public bool On => Consent.Choice == ReportChoice.On;
    public DateTimeOffset? LastSent { get; private set; }
    public event Action? Changed;

    internal Diagnostics(string app, string folder, HttpClient http)
    {
        (_app, _folder, _http) = (app, Path.Combine(folder, "Reports"), http);
        _file = Path.Combine(folder, "diagnostics.json");
        Consent = Load();
    }

    public static Diagnostics Start(string app)
    {
        var made = new Diagnostics(app, Suite.DataDir, ReleaseFeed.NewClient());
        Suite.Logged += made.Error;
        AppDomain.CurrentDomain.UnhandledException += (_, e) => made.Crash(e.ExceptionObject);
        _ = made.Loop();
        return made;
    }

    // A damaged file means asking again, never a silent yes.
    private ReportConsent Load()
    {
        if (!File.Exists(_file)) return new();
        try
        {
            return SettingsFile.Read<ReportConsent>(_file, saved =>
            {
                if (!Enum.IsDefined(saved.Choice) || saved.Choice == ReportChoice.On && !Guid.TryParse(saved.Id, out _)) throw new InvalidDataException();
            });
        }
        // The other app may be writing it right now.
        catch (IOException) when (Consent != null) { return Consent; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException) { return new(); }
    }

    private void Save(ReportConsent consent)
    {
        SettingsFile.Save(_file, consent);
        Consent = consent;
        Changed?.Invoke();
    }

    public void Choose(bool on)
    {
        if (!on) Clear();
        Save(new() { Choice = on ? ReportChoice.On : ReportChoice.Off, Id = Consent.Id.Length > 0 ? Consent.Id : Guid.NewGuid().ToString("N") });
    }

    // The other app can change the shared choice.
    private void Reload()
    {
        var saved = Load();
        if (saved == Consent) return;
        Consent = saved;
        Changed?.Invoke();
    }

    public DiagnosticReport Make(ReportKind kind) => new()
    {
        Id = Consent.Id, Kind = kind, App = _app, Version = ReleaseVersion.Current.ToString(),
        Windows = Environment.OSVersion.Version.Build, Device = Device, Time = DateTimeOffset.UtcNow
    };

    private static string? _device;
    private static string Device
    {
        get
        {
            if (_device != null) return _device;
            using var bios = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
            return _device = (bios?.GetValue("SystemProductName") as string) switch
            { "Jupiter" => "Steam Deck LCD", "Galileo" => "Steam Deck OLED", _ => "Windows PC" };
        }
    }

    public static string Clean(string? text) => Scrubber.Clean(text, Environment.UserName, Environment.MachineName);

    // Regular reports only exist after a yes.
    public void Add(DiagnosticReport report) { if (On) Store(report); }

    // Something the person sends themselves. Pressing Send is the yes for that one report.
    public async Task<bool> Send(DiagnosticReport report)
    {
        if (report.Id.Length == 0)
        {
            Save(Consent with { Id = Guid.NewGuid().ToString("N") });
            report = report with { Id = Consent.Id };
        }
        Store(report);
        _retry = default;
        return await Deliver();
    }

    internal void Error(string message)
    {
        if (On) _errors.Add(Clean(message), DateTimeOffset.UtcNow);
    }

    private void Crash(object? problem)
    {
        if (!On) return;
        var now = DateTimeOffset.UtcNow;
        // The app is closing. Save it now and send it the next time SDC starts.
        Store(Make(ReportKind.Crash) with { Errors = [new(Clean(problem?.ToString()), 1, now, now)] });
    }

    private void Store(DiagnosticReport report)
    {
        try
        {
            var bytes = report.ToBytes();
            if (bytes.Length > DiagnosticReport.Limit) return;
            Directory.CreateDirectory(_folder);
            foreach (var old in Waiting().SkipLast(KeepFiles - 1)) File.Delete(old);
            string name = Path.Combine(_folder, $"{_app}-{DateTime.UtcNow:yyyyMMddHHmmssfff}-{Guid.NewGuid().ToString("N")[..6]}");
            File.WriteAllBytes(name + ".tmp", bytes);
            File.Move(name + ".tmp", name + ".json");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* A report is never worth stopping the controls. */ }
    }

    // Each app sends only its own files, so nothing goes out twice.
    public string[] Waiting()
    {
        try { return Directory.Exists(_folder) ? [.. Directory.GetFiles(_folder, _app + "-*.json").Order(StringComparer.Ordinal)] : []; }
        catch (IOException) { return []; }
    }

    private async Task Loop()
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
            while (await timer.WaitForNextTickAsync(_stop.Token).ConfigureAwait(false))
            {
                Reload();
                FlushErrors(false);
                await Deliver().ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
    }

    internal void FlushErrors(bool now)
    {
        if (!On || !now && !_errors.News && DateTimeOffset.UtcNow < _nextErrors) return;
        _nextErrors = DateTimeOffset.UtcNow + Regular;
        if (_errors.Take() is { Count: > 0 } errors) Store(Make(ReportKind.Error) with { Errors = errors });
    }

    internal async Task<bool> Deliver()
    {
        if (DateTimeOffset.UtcNow < _retry || Waiting().Length == 0) return false;
        await _sending.WaitAsync(_stop.Token).ConfigureAwait(false);
        try
        {
            if (await Address().ConfigureAwait(false) is not { } address) { _retry = DateTimeOffset.UtcNow + Regular; return false; }
            foreach (string file in Waiting())
            {
                var bytes = await File.ReadAllBytesAsync(file, _stop.Token).ConfigureAwait(false);
                using var body = new ByteArrayContent(bytes);
                body.Headers.ContentType = new MediaTypeHeaderValue("application/json");
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                limit.CancelAfter(TimeSpan.FromSeconds(20));
                using var answer = await _http.PostAsync(new Uri(address, "/report"), body, limit.Token).ConfigureAwait(false);
                int code = (int)answer.StatusCode;
                // A refused report would be refused again. Anything else is worth another try later.
                if (!answer.IsSuccessStatusCode && code is not (400 or 413 or 415)) { _retry = DateTimeOffset.UtcNow + Regular; return false; }
                File.Delete(file);
                if (answer.IsSuccessStatusCode) LastSent = DateTimeOffset.UtcNow;
            }
            Changed?.Invoke();
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException or JsonException)
        {
            _retry = DateTimeOffset.UtcNow + Regular;
            return false;
        }
        finally { _sending.Release(); }
    }

    // The site says where reports go, so the address can change without a new version of SDC.
    private async Task<Uri?> Address()
    {
        if (_address != null) return _address;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        limit.CancelAfter(TimeSpan.FromSeconds(20));
        using var answer = await _http.GetAsync(Settings, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
        if (!answer.IsSuccessStatusCode) return null;
        await answer.Content.LoadIntoBufferAsync(8192, limit.Token).ConfigureAwait(false);
        using var data = JsonDocument.Parse(await answer.Content.ReadAsByteArrayAsync(limit.Token).ConfigureAwait(false));
        return _address = data.RootElement.TryGetProperty("reports", out var value) ? Trusted(value.GetString()) : null;
    }

    internal static Uri? Trusted(string? address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
        (uri.Host.EndsWith(".workers.dev", StringComparison.Ordinal) || uri.Host.EndsWith(".justloofy.dev", StringComparison.Ordinal)) ? uri : null;

    private void Clear()
    {
        foreach (string file in Directory.Exists(_folder) ? Directory.GetFiles(_folder, "*.json") : [])
            try { File.Delete(file); } catch (IOException) { }
        _errors.Take();
    }

    /// <summary>Removes this PC's reports here and online, and starts over with a new random id.</summary>
    public async Task<bool> Forget()
    {
        string id = Consent.Id;
        Clear();
        if (id.Length == 0) return true;
        try
        {
            if (await Address() is not { } address) return LastSent == null && Fresh(id);
            using var body = new StringContent(JsonSerializer.Serialize(new { id }), System.Text.Encoding.UTF8, "application/json");
            using var answer = await _http.PostAsync(new Uri(address, "/forget"), body, _stop.Token);
            return answer.IsSuccessStatusCode && Fresh(id);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException) { return false; }
    }

    private bool Fresh(string id)
    {
        if (Consent.Id == id) Save(Consent with { Id = Guid.NewGuid().ToString("N") });
        return true;
    }

    public void Dispose()
    {
        Suite.Logged -= Error;
        FlushErrors(true);
        _stop.Cancel();
        _http.Dispose();
    }
}
