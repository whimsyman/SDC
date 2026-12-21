using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Deckshift.Core;

// Tags are also directory names. Accept numeric releases with an optional v and SemVer prerelease.
public sealed partial record ReleaseVersion(Version Number, string Suffix) : IComparable<ReleaseVersion>
{
    public static ReleaseVersion Current { get; } = Parse(typeof(ReleaseVersion).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0])!;

    [GeneratedRegex(@"\A[vV]?([0-9]{1,5}(?:\.[0-9]{1,5}){1,3})(?:-([0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Tags();

    public static ReleaseVersion? Parse(string? tag)
    {
        if (tag == null || tag.Length is < 3 or > 64) return null;
        var match = Tags().Match(tag);
        if (!match.Success || !Version.TryParse(match.Groups[1].Value, out var v)) return null;
        return new(new Version(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision)), match.Groups[2].Value);
    }

    public int CompareTo(ReleaseVersion? other)
    {
        if (other is null) return 1;
        int difference = Number.CompareTo(other.Number);
        if (difference != 0) return difference;
        if (Suffix.Length == 0 || other.Suffix.Length == 0) return other.Suffix.Length.CompareTo(Suffix.Length);
        var a = Suffix.Split('.');
        var b = other.Suffix.Split('.');
        for (int i = 0; i < Math.Min(a.Length, b.Length); i++)
        {
            bool x = a[i].All(char.IsAsciiDigit), y = b[i].All(char.IsAsciiDigit);
            if (x != y) return x ? -1 : 1;
            if (x && a[i].Length != b[i].Length) return a[i].Length.CompareTo(b[i].Length);
            difference = string.CompareOrdinal(a[i], b[i]);
            if (difference != 0) return difference;
        }
        return a.Length.CompareTo(b.Length);
    }

    public override string ToString() => Number.ToString(Number.Revision == 0 ? 3 : 4) +
        (Suffix.Length == 0 ? "" : "-" + Suffix);
}

public sealed record ReleaseAsset(string Tag, bool Preview, string FileName, string Hash, long Size)
{
    public const string Setup = "SDC-Setup-x64.exe", Portable = "SDC-Portable-x64.zip";
    public const string Releases = "https://github.com/whimsyman/SDC/releases";
    public string Address() => $"{Releases}/download/{Tag}/{FileName}";

    public bool IsValid(bool portable, bool previews, ReleaseVersion current) =>
        ReleaseVersion.Parse(Tag) is { } version && version.CompareTo(current) > 0 &&
        (previews || (!Preview && version.Suffix.Length == 0)) &&
        FileName == (portable ? Portable : Setup) && Size is > 0 and <= 1024L * 1024 * 1024 &&
        Hash is { Length: 64 } && Hash.All(char.IsAsciiHexDigit);
}

public sealed class ReleaseFeed(HttpClient http)
{
    public const string Api = "https://api.github.com/repos/whimsyman/SDC/releases?per_page=50";
    public static HttpClient NewClient() => new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(15),
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    });

    public async Task<ReleaseAsset?> FindAsync(ReleaseVersion current, bool portable, bool previews, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(35));
        using var request = Request(new Uri(Api), "application/vnd.github+json");
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(4 * 1024 * 1024, timeout.Token).ConfigureAwait(false);
        using var data = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(timeout.Token).ConfigureAwait(false));
        return Latest(data.RootElement, current, portable, previews);
    }

    private static HttpRequestMessage Request(Uri address, string accept)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, address);
        request.Headers.UserAgent.ParseAdd("SDC-Updater/" + ReleaseVersion.Current);
        request.Headers.Accept.ParseAdd(accept);
        return request;
    }

    private static string? Field(JsonElement item, string key) =>
        item.TryGetProperty(key, out var field) && field.ValueKind == JsonValueKind.String ? field.GetString() : null;

    public static ReleaseAsset? Latest(JsonElement items, ReleaseVersion current, bool portable, bool previews)
    {
        if (items.ValueKind != JsonValueKind.Array) throw new InvalidDataException("Unexpected release list.");
        string file = portable ? ReleaseAsset.Portable : ReleaseAsset.Setup;
        ReleaseAsset? newest = null;
        var high = current;
        bool incomplete = false;
        foreach (var row in items.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty("draft", out var draft) ||
                draft.ValueKind != JsonValueKind.False || Field(row, "published_at") is not { Length: > 0 } ||
                !row.TryGetProperty("prerelease", out var preview) ||
                preview.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) continue;
            var tag = Field(row, "tag_name");
            var version = ReleaseVersion.Parse(tag);
            if (version == null || version.CompareTo(high) <= 0) continue;
            bool isPreview = preview.GetBoolean() || version.Suffix.Length > 0;
            if (isPreview && !previews) continue;
            incomplete = true;
            if (!row.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) continue;
            foreach (var asset in assets.EnumerateArray())
            {
                if (asset.ValueKind != JsonValueKind.Object || Field(asset, "name") != file ||
                    Field(asset, "state") != "uploaded" || !asset.TryGetProperty("size", out var length) ||
                    length.ValueKind != JsonValueKind.Number || !length.TryGetInt64(out long size) ||
                    Field(asset, "digest") is not { } digest || !digest.StartsWith("sha256:", StringComparison.Ordinal)) continue;
                var update = new ReleaseAsset(tag!, isPreview, file, digest[7..].ToLowerInvariant(), size);
                if (!update.IsValid(portable, previews, current) || Field(asset, "browser_download_url") != update.Address()) continue;
                newest = update;
                high = version;
                break;
            }
        }
        if (newest == null && incomplete)
            throw new InvalidDataException($"A newer release needs a verified {file} on GitHub. Try again later.");
        return newest;
    }

    private async Task<HttpResponseMessage> OpenAsync(ReleaseAsset asset, CancellationToken ct)
    {
        var url = new Uri(asset.Address());
        for (int i = 0; i < 4; i++)
        {
            using var request = Request(url, "application/octet-stream");
            var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.OK) return response;
            using (response)
            {
                if ((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308))
                {
                    response.EnsureSuccessStatusCode();
                    throw new InvalidDataException("Unexpected package response.");
                }
                if (response.Headers.Location is not { IsAbsoluteUri: true, Scheme: "https", IsDefaultPort: true } next ||
                    next.UserInfo.Length != 0 || next.Host is not ("release-assets.githubusercontent.com" or "objects.githubusercontent.com" or "github-releases.githubusercontent.com"))
                    throw new InvalidDataException("GitHub redirected to an unexpected download host.");
                url = next;
            }
        }
        throw new InvalidDataException("Too many download redirects.");
    }

    public static async Task<bool> VerifyAsync(Stream stream, ReleaseAsset asset, CancellationToken ct)
    {
        if (stream.Length != asset.Size) return false;
        stream.Position = 0;
        var digest = await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
        return Convert.ToHexString(digest).Equals(asset.Hash, StringComparison.OrdinalIgnoreCase);
    }

    // The caller holds the cross-process update lock for this entire operation.
    public async Task<string> DownloadAsync(ReleaseAsset asset, string root, IProgress<int>? progress, CancellationToken ct)
    {
        if (!asset.IsValid(asset.FileName == ReleaseAsset.Portable, true, ReleaseVersion.Parse("0.0.0")!))
            throw new InvalidDataException("Invalid package.");
        string directory = Path.Combine(root, asset.Tag);
        Directory.CreateDirectory(directory);
        string target = Path.Combine(directory, asset.FileName);
        if (File.Exists(target))
        {
            await using var existing = File.OpenRead(target);
            if (await VerifyAsync(existing, asset, ct).ConfigureAwait(false)) return target;
        }
        string partial = target + ".part";
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(40));
        var token = timeout.Token;
        try
        {
            using var response = await OpenAsync(asset, token).ConfigureAwait(false);
            if (response.Content.Headers.ContentLength is long size && size != asset.Size)
                throw new InvalidDataException("The package size differs from the GitHub release.");
            await using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[81920];
            long total = 0;
            int previous = -1;
            File.Delete(partial);
            await using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
            {
                while (true)
                {
                    int read = await input.ReadAsync(buffer, token).ConfigureAwait(false);
                    if (read == 0) break;
                    total += read;
                    if (total > asset.Size) throw new InvalidDataException("The download is larger than expected.");
                    hash.AppendData(buffer, 0, read);
                    await output.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
                    int percent = (int)(total * 100 / asset.Size);
                    if (previous != percent) { previous = percent; progress?.Report(percent); }
                }
                if (total != asset.Size || !Convert.ToHexString(hash.GetHashAndReset()).Equals(asset.Hash, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("The download failed its SHA-256 check. Discarded the incomplete or changed file.");
            }
            token.ThrowIfCancellationRequested();
            if (OperatingSystem.IsWindows())
                await File.WriteAllTextAsync(partial + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n", token).ConfigureAwait(false);
            File.Move(partial, target, true);
            return target;
        }
        finally
        {
            try { File.Delete(partial); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
