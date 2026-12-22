using System.IO.MemoryMappedFiles;
using System.Text.Json;

namespace Deckshift.Desktop;

/// <summary>What SDC is doing right now, for the quick settings panel.</summary>
public sealed record SdcStatus
{
    public string Profile { get; init; } = "";
    public string Controller { get; init; } = "";
    // Which controller the player picked. The one in use can differ in some games.
    public OutputKind Output { get; init; }
    public bool Automatic { get; init; }
    public bool Paused { get; init; }
    public bool Connected { get; init; }
    public bool SdcMouse { get; init; }
    public string? Game { get; init; }
    public string? Reason { get; init; }
    public int? Haptics { get; init; }
}

public sealed class ProfileStatus : IDisposable
{
    private const int Size = 4096;
    private static readonly string Channel = Suite.EventName("Status2");
    private readonly MemoryMappedFile _file = MemoryMappedFile.CreateOrOpen(Channel, Size);
    private SdcStatus? _previous;
    private int _turn;

    public void Publish(SdcStatus status)
    {
        if (status == _previous) return;
        var bytes = JsonSerializer.SerializeToUtf8Bytes(status);
        if (bytes.Length > Size - 8) return;
        using var view = _file.CreateViewAccessor(0, Size);
        // The counter is odd while the text changes, so a reader never uses half of it.
        view.Write(0, ++_turn);
        view.Write(4, bytes.Length);
        view.WriteArray(8, bytes, 0, bytes.Length);
        view.Write(0, ++_turn);
        _previous = status;
    }

    public static SdcStatus? Current()
    {
        try
        {
            using var file = MemoryMappedFile.OpenExisting(Channel, MemoryMappedFileRights.Read);
            using var view = file.CreateViewAccessor(0, Size, MemoryMappedFileAccess.Read);
            for (int i = 0; i < 3; i++)
            {
                int turn = view.ReadInt32(0), size = view.ReadInt32(4);
                if (turn == 0 || size is <= 0 or > Size - 8) return null;
                var bytes = new byte[size];
                view.ReadArray(8, bytes, 0, size);
                if ((turn & 1) == 0 && view.ReadInt32(0) == turn) return JsonSerializer.Deserialize<SdcStatus>(bytes);
            }
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or JsonException) { return null; }
    }
    public void Dispose() => _file.Dispose();
}
