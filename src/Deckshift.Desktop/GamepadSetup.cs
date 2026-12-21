using System.Diagnostics;

namespace Deckshift.Desktop;

// Shared by both applications. Only launch the exact local installer we shipped.
public static class GamepadSetup
{
    public const string FileName = "USBip-0.9.8.1-x64.exe";
    public const int Size = 26083632;
    public const string Hash = "38CAD6D4432B52D5BB9409D9AD03B72FDFFC4ADA4CD3A48FBECA1A2752A8518A";
    public static string LocalPath => Path.Combine(AppContext.BaseDirectory, "Drivers", FileName);

    public static async Task<int> InstallLocalAsync()
    {
        string path = LocalPath;
        using var file = File.OpenRead(path);
        await DriverFiles.VerifyAsync(file, Size, Hash);
        using var installer = Process.Start(new ProcessStartInfo(path)
        {
            WorkingDirectory = Path.GetDirectoryName(path)!, UseShellExecute = true, Verb = "runas"
        }) ?? throw new IOException("Windows did not start the USB/IP installer.");
        await installer.WaitForExitAsync();
        return installer.ExitCode;
    }
}
