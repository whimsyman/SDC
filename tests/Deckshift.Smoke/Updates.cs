using System.IO;
using Deckshift.Core;

internal static partial class Program
{
    // Public end-to-end check with a simulated older client. Never launches the downloaded setup.
    private static async Task VerifyUpdates()
    {
        using var client = ReleaseFeed.NewClient();
        var feed = new ReleaseFeed(client);
        var current = await feed.FindAsync(ReleaseVersion.Current, false, true, default);
        Console.WriteLine($"Running {ReleaseVersion.Current} sees {(current?.Tag ?? "no newer release")}.");
        var root = Directory.CreateTempSubdirectory("SDC-verify-");
        try
        {
            foreach (bool portable in new[] { false, true })
            {
                var store = new UpdateStore(root.FullName, portable, ReleaseVersion.Parse("0.1.0")!, feed);
                var check = await store.CheckAsync(false, null, default);
                var file = check?.Asset ?? throw new Exception("No public release found.");
                if (store.Last() != check || await store.CheckAsync(false, null, default) != check)
                    throw new Exception("Shared update cache failed.");
                await using var content = portable ? File.OpenRead(store.FileFor(file)) : await store.OpenInstallerAsync(file, default);
                if (!await ReleaseFeed.VerifyAsync(content, file, default)) throw new Exception("Downloaded file changed.");
                Console.WriteLine($"Verified public {file.Tag} {file.FileName} {file.Size} bytes, SHA-256 {file.Hash}.");
            }
        }
        finally { root.Delete(true); }
    }
}
