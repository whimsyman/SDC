using System.IO.MemoryMappedFiles;
using Microsoft.Win32;

namespace DeckManager;

internal enum FanMode : uint { Firmware = 17374, Silent, SteamOS, Maximum }
internal readonly record struct FanState(FanMode Mode, bool HasDriver);

// Steam Deck Tools 0.7.4 publishes a 256-byte setting record. Only its fan
// process owns hardware access. Send a mode request and wait for its acknowledgement.
internal static class Cooling
{
    internal const string Mapping = "Global_FanModeSetting_Setting";
    public static string? FanApp
    {
        get
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"Software\SteamDeckTools");
            string folder = key?.GetValue(null) as string ??
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "SteamDeckTools");
            var file = Path.Combine(folder, "FanControl.exe");
            return File.Exists(file) && File.Exists(Path.Combine(folder, "CommonHelpers.dll")) ? file : null;
        }
    }

    public static FanState? Read()
    {
        if (MachineInfo.LocalModel == DeckModel.Unknown) return null;
        try
        {
            using var source = MemoryMappedFile.OpenExisting(Mapping, MemoryMappedFileRights.Read);
            using var view = source.CreateViewAccessor(0, 12, MemoryMappedFileAccess.Read);
            return Parse(view.ReadUInt32(0), view.ReadUInt32(8));
        }
        catch (FileNotFoundException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        catch (IOException) { return null; }
    }

    internal static FanState? Parse(uint current, uint kernel) =>
        Enum.IsDefined((FanMode)current) && kernel is 4363232 or 4363233 ? new((FanMode)current, kernel == 4363232) : null;

    // In firmware mode the provider normally unloads its hardware driver. It may
    // ask the user for confirmation before loading it for a custom curve.
    internal static bool CanRequest(FanState? state, FanMode desired) => state.HasValue &&
        desired is FanMode.Firmware or FanMode.SteamOS or FanMode.Maximum &&
        (state.Value.Mode != desired || desired != FanMode.Firmware && !state.Value.HasDriver);

    internal static bool Confirmed(FanState? state, FanMode desired) => state?.Mode == desired &&
        (desired == FanMode.Firmware || state.Value.HasDriver);

    public static async Task SetAsync(FanMode desired)
    {
        if (MachineInfo.LocalModel == DeckModel.Unknown || desired is not (FanMode.Firmware or FanMode.SteamOS or FanMode.Maximum))
            throw new InvalidOperationException("A supported Steam Deck is required.");
        using (var file = MemoryMappedFile.OpenExisting(Mapping, MemoryMappedFileRights.ReadWrite))
        using (var view = file.CreateViewAccessor(0, 12, MemoryMappedFileAccess.ReadWrite))
        {
            if (Parse(view.ReadUInt32(0), view.ReadUInt32(8)) == null)
                throw new InvalidDataException("Unsupported fan provider.");
            view.Write(4, (uint)desired);
        }
        for (int i = 0; i < 48; i++)
        {
            await Task.Delay(250);
            if (Confirmed(Read(), desired)) return;
        }
        throw new IOException("Fan Control hasn’t confirmed the change. Check its window for a prompt.");
    }
}
