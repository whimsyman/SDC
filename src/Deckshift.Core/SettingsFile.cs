using System.Text.Json;
using System.Text.Json.Serialization;

namespace Deckshift.Core;

public static class SettingsFile
{
    private static readonly JsonSerializerOptions Format = new()
    {
        WriteIndented = true, MaxDepth = 20,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    public static T Clone<T>(T settings) where T : class =>
        JsonSerializer.Deserialize<T>(JsonSerializer.SerializeToUtf8Bytes(settings, Format), Format)!;

    public static T Read<T>(string file, Action<T> validate) where T : class
    {
        using var stream = File.OpenRead(file);
        if (stream.Length > 2 * 1024 * 1024) throw new InvalidDataException("File exceeds 2 MB.");
        var value = JsonSerializer.Deserialize<T>(stream, Format) ?? throw new InvalidDataException("Empty settings.");
        validate(value);
        return value;
    }

    public static T Load<T>(string file, Action<T> validate, Action<string> error) where T : class, new()
    {
        if (File.Exists(file))
        {
            try { return Read(file, validate); }
            catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException or UnauthorizedAccessException)
            {
                try
                {
                    string moved = file + DateTime.Now.ToString(".yyyyMMdd-HHmmss-fff") + ".invalid";
                    File.Move(file, moved);
                    error("Couldn’t read settings. Kept the previous file as " + Path.GetFileName(moved) + ".");
                }
                catch (Exception io) { error("Couldn’t load settings. " + io.Message); }
            }
        }
        var fresh = new T();
        validate(fresh);
        return fresh;
    }

    public static void Save<T>(string path, T value)
    {
        string full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        string temp = full + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, value, Format);
                stream.Flush(true);
            }
            File.Move(temp, full, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}

public sealed class CalibrationSampler
{
    private System.Numerics.Vector2 _left, _right;
    private System.Numerics.Vector3 _motion;
    private int _count;
    public bool Rejected { get; private set; }
    public void Add(in DeckState sample)
    {
        if (sample.Gyro.Length() > 12 || sample.LeftStick.Length() > .25f ||
            sample.RightStick.Length() > .25f || sample.LeftTrigger > .1f || sample.RightTrigger > .1f)
        {
            Rejected = true;
            return;
        }
        _left += sample.LeftStick;
        _right += sample.RightStick;
        _motion += sample.Gyro;
        _count++;
    }

    public Calibration? Result()
    {
        if (Rejected || _count < 60) return null;
        return new Calibration(_left.X / _count, _left.Y / _count, _right.X / _count, _right.Y / _count,
            _motion.X / _count, _motion.Y / _count, _motion.Z / _count);
    }
}
