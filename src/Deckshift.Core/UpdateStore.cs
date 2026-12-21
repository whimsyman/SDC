using System.Text.Json;

namespace Deckshift.Core;

public sealed record UpdateCheck(string Version, bool Previews, DateTimeOffset Checked, ReleaseAsset? Asset);

/// <summary>Both tray apps share one download, its preferences and the last successful check.</summary>
public sealed class UpdateStore(string root, bool portable, ReleaseVersion current, ReleaseFeed feed)
{
    private string LastFile => Path.Combine(root, portable ? "portable.json" : "setup.json");
    public string FileFor(ReleaseAsset asset) => Path.Combine(root, asset.Tag, portable ? ReleaseAsset.Portable : ReleaseAsset.Setup);

    public bool Automatic
    {
        get => !File.Exists(Path.Combine(root, "manual"));
        set => Flag("manual", !value);
    }

    public bool Previews
    {
        get => !File.Exists(Path.Combine(root, "stable-only"));
        set => Flag("stable-only", !value);
    }

    private void Flag(string name, bool on)
    {
        Directory.CreateDirectory(root);
        var file = Path.Combine(root, name);
        if (on) File.WriteAllText(file, "");
        else File.Delete(file);
    }

    public UpdateCheck? Last()
    {
        try
        {
            if (!File.Exists(LastFile)) return null;
            var saved = SettingsFile.Read<UpdateCheck>(LastFile, _ => { });
            if (saved.Previews != Previews || saved.Version != current.ToString() || saved.Checked > DateTimeOffset.UtcNow) return null;
            if (saved.Asset is { } asset && (!asset.IsValid(portable, saved.Previews, current) ||
                new FileInfo(FileFor(asset)).Length != asset.Size)) return null;
            return saved;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException) { return null; }
    }

    private FileStream? Lock()
    {
        Directory.CreateDirectory(root);
        try { return File.Open(Path.Combine(root, "download.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException e) when ((e.HResult & 0xffff) is 32 or 33) { return null; }
    }

    public static bool Fresh(UpdateCheck? last) => last != null && DateTimeOffset.UtcNow - last.Checked < TimeSpan.FromMinutes(30);

    // A null result means the companion app is already updating or automatic checks were disabled.
    public async Task<UpdateCheck?> CheckAsync(bool manual, IProgress<int>? progress, CancellationToken ct)
    {
        using var gate = Lock();
        if (gate == null || (!manual && !Automatic)) return null;
        if (!manual && Last() is { } cached && Fresh(cached)) return cached;
        bool previews = Previews;
        var asset = await feed.FindAsync(current, portable, previews, ct).ConfigureAwait(false);
        if (previews != Previews || (!manual && !Automatic)) return null;
        if (asset != null)
            await feed.DownloadAsync(asset, root, progress, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        var result = new UpdateCheck(current.ToString(), previews, DateTimeOffset.UtcNow, asset);
        SettingsFile.Save(LastFile, result);
        return result;
    }

    // Never start an executable from local cache metadata alone. Fetch its digest again on consent
    // and keep the verified file read-locked until ShellExecute has been called.
    public async Task<FileStream> OpenInstallerAsync(ReleaseAsset asset, CancellationToken ct)
    {
        if (portable || !asset.IsValid(false, Previews, current) ||
            await feed.FindAsync(current, false, Previews, ct).ConfigureAwait(false) != asset)
            throw new InvalidDataException("The GitHub release changed. Check for updates again.");
        var file = File.OpenRead(FileFor(asset));
        try
        {
            if (!await ReleaseFeed.VerifyAsync(file, asset, ct).ConfigureAwait(false))
                throw new InvalidDataException("The installer changed. Check for updates to download it again.");
            return file;
        }
        catch { file.Dispose(); throw; }
    }
}
