using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Deckshift.Core;

public enum ReportKind { Usage, Error, Crash, Problem }

public sealed record ReportedError(string Text, int Count, DateTimeOffset First, DateTimeOffset Last);

/// <summary>Everything a report can hold. The person using SDC can read each one before it leaves the PC.</summary>
public sealed record DiagnosticReport
{
    public const int Limit = 48 * 1024;
    public int V { get; init; } = 1;
    // Random, made on this PC, and not based on anything about it.
    public string Id { get; init; } = "";
    public ReportKind Kind { get; init; }
    public string App { get; init; } = "";
    public string Version { get; init; } = "";
    public int Windows { get; init; }
    public string Device { get; init; } = "";
    public DateTimeOffset Time { get; init; }
    public string? Topic { get; init; }
    public string? Note { get; init; }
    public string? State { get; init; }
    public List<GameUse>? Games { get; init; }
    public List<ReportedError>? Errors { get; init; }
    public Dictionary<string, double>? Settings { get; init; }

    private static readonly JsonSerializerOptions Format = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };
    private static readonly JsonSerializerOptions Readable = new(Format) { WriteIndented = true };

    public byte[] ToBytes() => JsonSerializer.SerializeToUtf8Bytes(this, Format);
    public string ToText() => JsonSerializer.Serialize(this, Readable);
    public static DiagnosticReport? Read(byte[] bytes)
    {
        try { return JsonSerializer.Deserialize<DiagnosticReport>(bytes, Format); }
        catch (JsonException) { return null; }
    }
}

/// <summary>Takes personal details out of error text.</summary>
public static partial class Scrubber
{
    public const int Limit = 3000;

    public static string Clean(string? text, string? user = null, string? pc = null)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        if (text.Length > Limit * 3) text = text[..(Limit * 3)];
        text = UserFolder().Replace(text, "$1[user]");
        text = Email().Replace(text, "[email]");
        text = Device().Replace(text, "[device]");
        text = Account().Replace(text, "[account]");
        text = Query().Replace(text, "$1");
        text = Address().Replace(text, m => m.Value.StartsWith("127.", StringComparison.Ordinal) ? m.Value : "[address]");
        // Short names, such as "Al", would match inside ordinary words.
        foreach (var (name, label) in new[] { (user, "[user]"), (pc, "[pc]") })
            if (name is { Length: > 2 }) text = Regex.Replace(text, @"(?<![\p{L}\p{N}])" + Regex.Escape(name) + @"(?![\p{L}\p{N}])", label, RegexOptions.IgnoreCase);
        text = new string([.. text.Where(c => c is '\n' or '\t' || !char.IsControl(c))]).Trim();
        return text.Length > Limit ? text[..Limit] + "…" : text;
    }

    // Any profile folder, with either slash, on any drive.
    [GeneratedRegex(@"([a-z]:[\\/]+(?:users|documents and settings)[\\/]+)[^\\/:*?""<>|\r\n]+", RegexOptions.IgnoreCase)] private static partial Regex UserFolder();
    [GeneratedRegex(@"[\p{L}\p{N}._%+-]+@[\p{L}\p{N}-]+(?:\.[\p{L}\p{N}-]+)+")] private static partial Regex Email();
    [GeneratedRegex(@"\\\\[?.]\\[^\s""']+|\b(?:HID|USB|BTHENUM|BTHLE)\\[^\s""']+", RegexOptions.IgnoreCase)] private static partial Regex Device();
    // Windows account numbers and Steam ids.
    [GeneratedRegex(@"\bS-1-5-21(?:-\d+)+|\b7656119\d{10}\b")] private static partial Regex Account();
    [GeneratedRegex(@"(https?://[^\s?#""']+)[?#][^\s""']*", RegexOptions.IgnoreCase)] private static partial Regex Query();
    [GeneratedRegex(@"\b(?:25[0-5]|2[0-4]\d|1?\d?\d)(?:\.(?:25[0-5]|2[0-4]\d|1?\d?\d)){3}\b(?!\.\d)")] private static partial Regex Address();
}

/// <summary>Repeated errors become one line with a count.</summary>
public sealed class ErrorLog
{
    private readonly Dictionary<string, ReportedError> _errors = [];
    private readonly Lock _sync = new();
    private bool _news;

    public void Add(string text, DateTimeOffset now)
    {
        lock (_sync)
        {
            if (_errors.TryGetValue(text, out var old)) { _errors[text] = old with { Count = old.Count + 1, Last = now }; return; }
            if (_errors.Count >= 30) return;
            _errors[text] = new(text, 1, now, now);
            _news = true;
        }
    }

    // An error nobody has seen yet should not wait for the next regular report.
    public bool News { get { lock (_sync) return _news; } }

    public List<ReportedError> Take()
    {
        lock (_sync)
        {
            var all = _errors.Values.Where(e => e.Count > 0).ToList();
            // Keep the text, so the same error only adds to a count next time.
            foreach (var error in all) _errors[error.Text] = error with { Count = 0 };
            _news = false;
            return all;
        }
    }
}
