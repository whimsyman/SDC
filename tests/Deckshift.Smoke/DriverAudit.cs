using System.IO;
using Deckshift.Core;

internal static partial class Program
{
    private static async Task VerifyDownload()
    {
        var package = DriverCatalog.For(DeckModel.Oled, true).Single(item=>item.Id=="codec");
        var stage=Directory.CreateTempSubdirectory("Deckshift-test-");
        try
        {
            var original=await DriverFiles.GetAsync(package,stage.FullName,null,default);
            var cached=await DriverFiles.GetAsync(package,stage.FullName,null,default);
            Require(original==cached && File.Exists(original),"Driver cache");
            string file=await DriverFiles.ExtractVerifiedAsync(package,original,Path.Combine(stage.FullName,"extracted"),default);
            Require(File.Exists(file),"Downloaded INF");
            Console.WriteLine("Downloaded, verified, reused and extracted the Valve AMD audio package. No installation.");
        }
        finally
        {
            if (stage.Parent?.FullName.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath())),StringComparison.OrdinalIgnoreCase)==true
                && stage.Name.StartsWith("Deckshift-test-",StringComparison.Ordinal)) stage.Delete(true);
        }
    }

    private static async Task ValidateCatalog(string folder)
    {
        foreach (var package in new[] { DeckModel.Lcd, DeckModel.Oled }
            .SelectMany(m => new[] { false, true }.SelectMany(os => DriverCatalog.For(m, os))).Distinct())
        {
            string path = Path.Combine(folder, package.FileName);
            if (!File.Exists(path)) path = Path.Combine(folder, package.Archive);
            var stage = Directory.CreateTempSubdirectory("Deckshift-test-");
            try
            {
                var installer = await DriverFiles.ExtractVerifiedAsync(package, path, stage.FullName, CancellationToken.None);
                if (!File.Exists(installer)) throw new Exception("Missing installer " + package.Entry);
                Console.WriteLine($"Verified {package.Id} {package.Version} · {Path.GetFileName(installer)}");
            }
            finally
            {
                if (stage.Parent?.FullName.Equals(Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase) == true
                    && stage.Name.StartsWith("Deckshift-test-", StringComparison.Ordinal))
                    stage.Delete(true);
            }
        }
    }
}
