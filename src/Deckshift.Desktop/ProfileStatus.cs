using System.IO.MemoryMappedFiles;
using System.Text;

namespace Deckshift.Desktop;

public sealed class ProfileStatus : IDisposable
{
    private static readonly string Channel = Suite.EventName("Status");
    private readonly MemoryMappedFile _file = MemoryMappedFile.CreateOrOpen(Channel, 256);
    private string? _previous;

    public void Publish(string text)
    {
        if (text == _previous) return;
        var bytes = Encoding.UTF8.GetBytes(text);
        using var view = _file.CreateViewAccessor(0, 256);
        view.Write(0, 0);
        view.WriteArray(4, bytes, 0, Math.Min(252, bytes.Length));
        view.Write(0, Math.Min(252, bytes.Length));
        _previous = text;
    }

    public static string? Current()
    {
        try
        {
            using var file = MemoryMappedFile.OpenExisting(Channel, MemoryMappedFileRights.Read);
            using var view = file.CreateViewAccessor(0, 256, MemoryMappedFileAccess.Read);
            int size = view.ReadInt32(0);
            if (size is <= 0 or > 252) return null;
            var bytes = new byte[size];
            view.ReadArray(4, bytes, 0, size);
            return Encoding.UTF8.GetString(bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }
    public void Dispose() => _file.Dispose();
}
