using System.Diagnostics;
using System.Management;
using System.Net.Http;
using Microsoft.Win32;

namespace DeckManager;

internal static class MachineInfo
{
    public static DeckModel LocalModel
    {
        get
        {
            using var bios = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
            string Read(string key) => bios?.GetValue(key) as string ?? "";
            return Machine.Model(Read("SystemManufacturer") + " " + Read("BaseBoardManufacturer"),
                Read("SystemProductName"), Read("BaseBoardProduct"));
        }
    }

    public static bool IsWindows11 => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000);
    public static string Os => IsWindows11 ? "Windows 11" : "Windows 10";
    public static string ModelName(DeckModel model) => model switch
    {
        DeckModel.Lcd => "Steam Deck LCD", DeckModel.Oled => "Steam Deck OLED", _ => "Windows PC"
    };

    public static Dictionary<string, string> DriverVersions(DeckModel model)
    {
        var packages = DriverCatalog.For(model, IsWindows11);
        var results = new Dictionary<string, string>();
        if (packages.Length == 0) return results;
        using var query = new ManagementObjectSearcher("SELECT DeviceID, DeviceClass, DriverVersion, DriverProviderName FROM Win32_PnPSignedDriver");
        using var drivers = query.Get();
        foreach (ManagementObject driver in drivers)
        {
            using (driver)
            {
                if (driver["DeviceID"] is not string id || driver["DeviceClass"] is not string group ||
                    driver["DriverVersion"] is not string version || driver["DriverProviderName"] is not string maker ||
                    maker.Equals("Microsoft", StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var package in packages)
                    if (package.Matches(id, group)) results[package.Id] = version;
            }
        }
        return results;
    }
}

internal sealed record Installer(string Name, string FileName, long Size, string Hash, string Source)
{
    public static readonly Installer UsbIp = new("USB/IP", "USBip-0.9.8.1-x64.exe", 26083632,
        "38CAD6D4432B52D5BB9409D9AD03B72FDFFC4ADA4CD3A48FBECA1A2752A8518A",
        "https://github.com/vadimgrn/usbip-win2/releases/download/v.0.9.8.1/USBip-0.9.8.1-x64.exe");
    public static readonly Installer Vigem = new("ViGEmBus", "ViGEmBus_1.22.0_x64_x86_arm64.exe", 6278576,
        "89220A7865076B342892F98865F3499FB7C4CFD673159E89D352C360FD014C6A",
        "https://github.com/nefarius/ViGEmBus/releases/download/v1.22.0/ViGEmBus_1.22.0_x64_x86_arm64.exe");
    public static readonly Installer Fan = new("Steam Deck Tools", "SteamDeckTools-0.7.4-setup.exe", 11613518,
        "F80B8F4652DA75B4E08B01640BC47DEFB31BB33FB3C9B7A106E048CD1D713C32",
        "https://github.com/ayufan/steam-deck-tools/releases/download/0.7.4/SteamDeckTools-0.7.4-setup.exe");

    public async Task<int> LaunchAsync(CancellationToken token)
    {
        if (this == Fan && MachineInfo.LocalModel == DeckModel.Unknown) throw new InvalidOperationException("Fan control needs a Steam Deck.");
        string path = Path.Combine(AppContext.BaseDirectory, "Drivers", FileName);
        if (!File.Exists(path))
        {
            string directory = Path.Combine(Suite.DataDir, "Installers");
            Directory.CreateDirectory(directory);
            path = Path.Combine(directory, FileName);
            if (!File.Exists(path))
            {
                using var http = new HttpClient { MaxResponseContentBufferSize = Size + 1, Timeout = TimeSpan.FromMinutes(5) };
                var bytes = await http.GetByteArrayAsync(Source, token);
                using var source = new MemoryStream(bytes);
                await DriverFiles.VerifyAsync(source, Size, Hash, token);
                await File.WriteAllBytesAsync(path, bytes, token);
            }
        }
        using var file = File.OpenRead(path);
        await DriverFiles.VerifyAsync(file, Size, Hash, token);
        token.ThrowIfCancellationRequested();
        return await DriverService.LaunchAsync(path, false);
    }
}

internal static class DriverService
{
    public static string Downloads(DeckModel model) => Path.Combine(Suite.DataDir, "Drivers", model.ToString());

    public static async Task<int> InstallAsync(DriverPackage package, string archive, CancellationToken token)
    {
        var trusted = DriverCatalog.For(MachineInfo.LocalModel, MachineInfo.IsWindows11);
        if (!trusted.Contains(package)) throw new InvalidOperationException("This driver doesn’t match the detected Steam Deck.");
        string stage = Directory.CreateTempSubdirectory("SDC-").FullName;
        try
        {
            string installer = await Task.Run(() => DriverFiles.ExtractVerifiedAsync(package, archive, stage, token), token);
            token.ThrowIfCancellationRequested();
            return await LaunchAsync(installer, package.IsInf);
        }
        finally
        {
            var parent = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar);
            if (string.Equals(Directory.GetParent(stage)?.FullName, parent, StringComparison.OrdinalIgnoreCase) &&
                Path.GetFileName(stage).StartsWith("SDC-", StringComparison.Ordinal))
            {
                try { Directory.Delete(stage, recursive: true); }
                catch (IOException ex) { Suite.Log("Staging cleanup. " + ex.Message); }
                catch (UnauthorizedAccessException ex) { Suite.Log("Staging cleanup. " + ex.Message); }
            }
        }
    }

    public static async Task<int> LaunchAsync(string file, bool inf)
    {
        var start = new ProcessStartInfo
        {
            FileName = inf ? Path.Combine(Environment.SystemDirectory, "pnputil.exe") : file,
            UseShellExecute = true, Verb = "runas", WorkingDirectory = Path.GetDirectoryName(file)!
        };
        if (inf)
        {
            start.ArgumentList.Add("/add-driver");
            start.ArgumentList.Add(file);
            start.ArgumentList.Add("/install");
        }
        using var process = Process.Start(start) ?? throw new IOException("Windows did not start the installer.");
        await process.WaitForExitAsync();
        return process.ExitCode;
    }
}
