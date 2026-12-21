using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

public sealed class UpdateTests : IDisposable
{
    private static readonly ReleaseVersion Current = ReleaseVersion.Parse("1.0.0")!;
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("SDC-tests-");
    private static readonly byte[] Payload = "Test update, never executed."u8.ToArray();
    private static readonly string Digest = "sha256:" + Convert.ToHexString(SHA256.HashData(Payload));
    public void Dispose() => _root.Delete(true);

    private static object Row(string tag = "v2.0.0", bool preview = false, bool draft = false, string? digest = null,
        string name = ReleaseAsset.Setup, string? url = null, string state = "uploaded", long size = -1) => new
    {
        tag_name = tag, prerelease = preview, draft, published_at = "2026-11-08T14:00:00Z",
        assets = new[] { new { name, state, size = size == -1 ? Payload.Length : size, digest = digest ?? Digest,
            browser_download_url = url ?? $"{ReleaseAsset.Releases}/download/{tag}/{name}" } }
    };

    private static ReleaseAsset? Latest(params object[] rows) =>
        ReleaseFeed.Latest(JsonSerializer.SerializeToElement(rows), Current, false, true);

    [Theory]
    [InlineData("v2.1.0", "V2.0.9")]
    [InlineData("1.0.0", "1.0.0-rc.7")]
    [InlineData("v1.10", "v1.9.0")]
    [InlineData("v1.0.1-beta.11", "1.0.1-beta.2")]
    [InlineData("2.0.0-rc", "2.0.0-beta.5")]
    [InlineData("1.0.0.1", "1.0.0")]
    public void VersionsAreNumericAndAccountForPrereleases(string newer, string older)
    {
        Assert.True(ReleaseVersion.Parse(newer)!.CompareTo(ReleaseVersion.Parse(older)) > 0);
        Assert.True(ReleaseVersion.Parse(older)!.CompareTo(ReleaseVersion.Parse(newer)) < 0);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("latest")]
    [InlineData("v2.0.0/../../other")]
    [InlineData(@"3.1.0\other")]
    [InlineData("v9.0.0-..")]
    [InlineData("v2.1.0:a")]
    [InlineData("v2.0.0 ")]
    public void UnsafeTagsAreIgnored(string? tag) => Assert.Null(ReleaseVersion.Parse(tag));

    [Fact]
    public void HighestCompatiblePublishedVersionWins()
    {
        Assert.Null(Latest(Row("1.0.0"), Row("v0.99.9"), Row("4.0", draft: true), Row("dev")));
        var rows = new[] { Row("v1.5", true), Row("v1.2.0"), Row("2.0.0-rc.3"), Row("v1.1"), Row("v7.0", draft: true) };
        Assert.Equal("2.0.0-rc.3", Latest(rows)!.Tag);
        Assert.Equal("v1.2.0", ReleaseFeed.Latest(JsonSerializer.SerializeToElement(rows), Current, false, false)!.Tag);
        Assert.Equal("v1.2.0", Latest(Row("v1.2.0"), Row("v1.9", name: "Source.zip"))!.Tag);
    }

    [Fact]
    public void SkipUnverifiedOrMisplacedDownloads()
    {
        foreach (var row in new[] { Row(digest: ""), Row(digest: "sha256:" + new string('z', 64)),
            Row(state: "starter"), Row(url: "https://github.com/other/repo/download/setup.exe"),
            Row(name: "SDC.exe"), Row(size: 0), Row(size: 2000000000), Row(name: ReleaseAsset.Portable) })
            Assert.Throws<InvalidDataException>(() => Latest(row));
    }

    private sealed class Fake(Func<HttpRequestMessage, HttpResponseMessage> serve) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Assert.NotEmpty(request.Headers.UserAgent);
            return Task.FromResult(serve(request));
        }
    }
    private static HttpResponseMessage Bytes(byte[] bytes) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
    private static HttpResponseMessage Feed(params object[] rows) => Bytes(JsonSerializer.SerializeToUtf8Bytes(rows));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChecksShareOneVerifiedDownload(bool portable)
    {
        int checks = 0, downloads = 0;
        using var client = new HttpClient(new Fake(request =>
        {
            if (request.RequestUri!.AbsoluteUri == ReleaseFeed.Api)
            {
                checks++; return Feed(Row(name: portable ? ReleaseAsset.Portable : ReleaseAsset.Setup));
            }
            downloads++;
            return Bytes(Payload);
        }));
        var feed = new ReleaseFeed(client);
        var first = new UpdateStore(_root.FullName, portable, Current, feed);
        var other = new UpdateStore(_root.FullName, portable, Current, feed);
        Assert.True(first.Automatic && other.Previews);
        var result = await first.CheckAsync(false, null, default);
        Assert.NotNull(result?.Asset);
        Assert.Equal(result, await other.CheckAsync(false, null, default));
        Assert.Equal(1, checks);
        Assert.Equal(1, downloads);
        Assert.Equal(Payload, await File.ReadAllBytesAsync(first.FileFor(result.Asset)));
        if (OperatingSystem.IsWindows())
            Assert.Contains("ZoneId=3", File.ReadAllText(first.FileFor(result.Asset) + ":Zone.Identifier"));
        await other.CheckAsync(true, null, default);
        Assert.Equal(2, checks);
        Assert.Equal(1, downloads);
        first.Automatic = false;
        Assert.False(other.Automatic);
        Assert.Null(await other.CheckAsync(false, null, default));
        var broken = Payload.ToArray();
        broken[0]++;
        await File.WriteAllBytesAsync(first.FileFor(result.Asset), broken);
        await Assert.ThrowsAsync<InvalidDataException>(() => other.OpenInstallerAsync(result.Asset, default));
        await first.CheckAsync(true, null, default);
        Assert.Equal(2, downloads);
        if (!portable)
        {
            await using var verified = await other.OpenInstallerAsync(result.Asset, default);
            Assert.True(await ReleaseFeed.VerifyAsync(verified, result.Asset, default));
        }
        other.Previews = false;
        Assert.Null(first.Last());
        Assert.False(first.Previews);
    }

    [Fact]
    public async Task LockPreventsConcurrentTransfers()
    {
        using var client = new HttpClient(new Fake(_ => throw new Exception("Unexpected network access.")));
        var store = new UpdateStore(_root.FullName, false, Current, new ReleaseFeed(client));
        using var gate = File.Open(Path.Combine(_root.FullName, "download.lock"), FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        Assert.Null(await store.CheckAsync(true, null, default));
    }

    [Fact]
    public async Task DiscardUntrustedRedirectsAndCorruptDownloads()
    {
        var bad = new[] { Bytes(new byte[Payload.Length]), Bytes(Payload[1..]), Bytes([.. Payload, 1]),
            Redirect("http://release-assets.githubusercontent.com/file"), Redirect("https://github.com.attacker.test/file"),
            Redirect("https://objects.githubusercontent.com:1234/file"), Redirect("https://untrusted.test/file") };
        foreach (var response in bad)
        {
            using var client = new HttpClient(new Fake(_ => response));
            var feed = new ReleaseFeed(client);
            await Assert.ThrowsAsync<InvalidDataException>(() => feed.DownloadAsync(Latest(Row())!, _root.FullName, null, default));
            Assert.Empty(_root.GetFiles("*", SearchOption.AllDirectories));
        }
    }

    private static HttpResponseMessage Redirect(string url) => new(HttpStatusCode.Redirect) { Headers = { Location = new Uri(url) } };

    [Fact]
    public async Task FollowsGitHubAssetHostAndRejectsWithdrawal()
    {
        bool removed = false;
        using var client = new HttpClient(new Fake(request => request.RequestUri!.Host switch
        {
            "api.github.com" => removed ? Feed() : Feed(Row()),
            "github.com" => Redirect("https://release-assets.githubusercontent.com/file"),
            "release-assets.githubusercontent.com" => Bytes(Payload),
            _ => throw new Exception("Unexpected host.")
        }));
        var store = new UpdateStore(_root.FullName, false, Current, new ReleaseFeed(client));
        var check = await store.CheckAsync(false, null, default);
        removed = true;
        await Assert.ThrowsAsync<InvalidDataException>(() => store.OpenInstallerAsync(check!.Asset!, default));
    }

    [Fact]
    public async Task CancelDoesNotLeaveAPackage()
    {
        using var cancel = new CancellationTokenSource();
        using var client = new HttpClient(new Fake(_ => { cancel.Cancel(); return Bytes(Payload); }));
        var feed = new ReleaseFeed(client);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            feed.DownloadAsync(Latest(Row())!, _root.FullName, null, cancel.Token));
        Assert.Empty(_root.GetFiles("*", SearchOption.AllDirectories));
    }
}
