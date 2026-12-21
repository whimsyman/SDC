using System.IO.Compression;
using System.Security.Cryptography;

namespace Deckshift.Core;

public static class DriverFiles
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(25) };
    public static async Task VerifyAsync(Stream source, long bytes, string hash, CancellationToken token = default)
    {
        if (!source.CanSeek || source.Length != bytes)
            throw new InvalidDataException("Unexpected download size. The package might have changed.");
        source.Position = 0;
        var actual = await SHA256.HashDataAsync(source, token).ConfigureAwait(false);
        source.Position = 0;
        if (!Convert.ToHexString(actual).Equals(hash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("SHA-256 verification failed. This package won’t be installed.");
    }

    public static async Task<string> GetAsync(DriverPackage package, string directory, IProgress<long>? progress, CancellationToken token)
    {
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, package.FileName);
        if (File.Exists(path))
        {
            using var cached = File.OpenRead(path);
            try
            {
                await VerifyAsync(cached, package.Size, package.Hash, token).ConfigureAwait(false);
                progress?.Report(package.Size);
                return path;
            }
            catch (InvalidDataException)
            {
                throw new InvalidDataException($"An existing copy of {package.FileName} failed verification. Move it out of the folder, then retry.");
            }
        }

        string temp = path + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromMinutes(30));
            using var response = await Http.GetAsync(package.Source, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            if (response.RequestMessage?.RequestUri?.Scheme != "https") throw new InvalidDataException("The server requires an insecure redirect.");
            await using var input = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 131072, FileOptions.Asynchronous))
            {
                var buffer = new byte[131072];
                long next = 0;
                while (true)
                {
                    int n = await input.ReadAsync(buffer, timeout.Token).ConfigureAwait(false);
                    if (n == 0) break;
                    if (output.Position + n > package.Size) throw new InvalidDataException("The file is larger than expected.");
                    await output.WriteAsync(buffer.AsMemory(0, n), timeout.Token).ConfigureAwait(false);
                    if (output.Position >= next)
                    {
                        progress?.Report(output.Position);
                        next = output.Position + 1024 * 512;
                    }
                }
                await VerifyAsync(output, package.Size, package.Hash, timeout.Token).ConfigureAwait(false);
            }
            File.Move(temp, path);
            progress?.Report(package.Size);
            return path;
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public static async Task<string> ExtractVerifiedAsync(DriverPackage package, string path, string directory, CancellationToken token)
    {
        // Hold the exact verified archive open through extraction. Each job gets a private, empty directory.
        using var file = File.OpenRead(path);
        await VerifyAsync(file, package.Size, package.Hash, token).ConfigureAwait(false);
        using var zip = new ZipArchive(file, ZipArchiveMode.Read, true);
        CheckArchive(zip, package.Entry);
        Directory.CreateDirectory(directory);
        if (Directory.EnumerateFileSystemEntries(directory).Any()) throw new IOException("Staging directory must be empty.");
        var root = Path.GetFullPath(directory) + Path.DirectorySeparatorChar;
        foreach (var item in zip.Entries)
        {
            token.ThrowIfCancellationRequested();
            var relative = item.FullName.Replace('\\', '/');
            var target = Path.GetFullPath(Path.Combine(root, relative));
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Invalid package path.");
            if (relative.EndsWith('/')) { Directory.CreateDirectory(target); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var source = item.Open();
            await using var dest = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, FileOptions.Asynchronous);
            await source.CopyToAsync(dest, token).ConfigureAwait(false);
        }
        var installPath = Path.GetFullPath(Path.Combine(directory, package.Entry));
        if (!File.Exists(installPath)) throw new InvalidDataException("Installer missing from archive.");
        return installPath;
    }

    public static void CheckArchive(ZipArchive zip, string expected)
    {
        int found = 0;
        long size = 0;
        foreach (var entry in zip.Entries)
        {
            string path = entry.FullName.Replace('\\', '/');
            if (path.StartsWith('/') || path.Contains(':') || path.Split('/').Any(s => s is ".." or "." || s.EndsWith(' ') || s.EndsWith('.')))
                throw new InvalidDataException("Unsafe archive entry.");
            if (path.Equals(expected, StringComparison.OrdinalIgnoreCase)) found++;
            if (entry.Length > 2_500_000_000 - size) throw new InvalidDataException("Unpacked driver size exceeds 2.5 GB.");
            size += entry.Length;
        }
        if (found != 1) throw new InvalidDataException("The expected installer wasn’t found exactly once.");
    }
}
