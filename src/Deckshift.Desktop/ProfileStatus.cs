using System.IO.MemoryMappedFiles;
using System.Text;

namespace Deckshift.Desktop;

public sealed class ProfileStatus : IDisposable
{
    private static readonly string Channel = Suite.EventName("Status");
    private readonly MemoryMappedFile _file = MemoryMappedFile.CreateOrOpen(Channel, 256);
    private string? _previous;
    private int? _level;

    public void Publish(string text, int? level = null)
    {
        if (text == _previous && level == _level) return;
        var bytes = Encoding.UTF8.GetBytes(text);
        using var view = _file.CreateViewAccessor(0, 256);
        view.Write(0, 0);
        view.WriteArray(4, bytes, 0, Math.Min(248, bytes.Length));
        view.Write(252, (level ?? -1) + 1);
        view.Write(0, Math.Min(248, bytes.Length));
        _previous = text;
        _level = level;
    }

    public static string? Current(out int? level)
    {
        level = null;
        try
        {
            using var file = MemoryMappedFile.OpenExisting(Channel, MemoryMappedFileRights.Read);
            using var view = file.CreateViewAccessor(0, 256, MemoryMappedFileAccess.Read);
            int size = view.ReadInt32(0);
            if (size is <= 0 or > 252) return null;
            var bytes = new byte[size];
            view.ReadArray(4, bytes, 0, size);
            int value = view.ReadInt32(252);
            if (size <= 248 && value is >= 1 and <= 101) level = value - 1;
            return Encoding.UTF8.GetString(bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }
    public void Dispose() => _file.Dispose();
}
