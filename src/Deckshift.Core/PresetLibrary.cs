namespace Deckshift.Core;

public enum PlayStyle { Standard, Shooter, Racing, Retro, Gyro }

public static class PresetLibrary
{
    public static Profile Copy(Profile source)
    {
        var clone = SettingsFile.Clone(source);
        clone.Id = Guid.NewGuid();
        clone.Games.Clear();
        return clone;
    }

    public static Profile Gamepad(OutputKind output, PlayStyle style)
    {
        var p = new Profile { Output = output, Name = style.ToString() };
        if (!p.Virtual) throw new ArgumentException("Choose a gamepad format.", nameof(output));
        switch (style)
        {
            case PlayStyle.Standard: break;
            case PlayStyle.Shooter:
                p.RightStick.Deadzone = 12;
                p.RightStick.Curve = Curve.Precise;
                p.RightTrigger.Start = 2;
                p.RightTrigger.End = 82;
                p.Haptics.Touch = 50;
                p.Haptics.BoostQuiet = false;
                break;
            case PlayStyle.Racing:
                p.LeftStick.Deadzone = 8;
                p.LeftStick.Outer = 100;
                p.LeftTrigger = new() { Start = 2, End = 100 };
                p.RightTrigger = new() { Start = 2, End = 100 };
                p.Haptics.TriggerClicks = false;
                p.Haptics.Buttons = ButtonFeedback.Off;
                p.Haptics.BoostQuiet = false;
                break;
            case PlayStyle.Retro:
                p.FourWayDpad = true;
                p.DpadReleaseMs = 16;
                p.LeftStick.Mode = StickMode.DPad;
                p.Haptics.Touch = 60;
                break;
            case PlayStyle.Gyro:
                p.Motion.Mode = GyroMode.RightStick;
                p.Motion.Gate = GyroGate.LeftTrigger;
                p.Motion.Sensitivity = 68;
                p.Motion.NativeMotion = false;
                break;
            default: throw new ArgumentOutOfRangeException(nameof(style));
        }
        return p;
    }

    public static string Executable(string input)
    {
        string value = input.Trim();
        if (!value.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) value += ".exe";
        if (value.Length is < 5 or > 260 || value.Any(char.IsControl) ||
            value.IndexOfAny(['\\', '/', ':', '*', '?', '"', '<', '>', '|']) >= 0 ||
            value.Equals("SDC.exe", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("DeckManager.exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Enter just the executable name, for example game.exe.");
        return value;
    }

    public static void Assign(AppSettings library, Profile target, IEnumerable<string> names)
    {
        if (!library.Profiles.Contains(target)) throw new InvalidDataException("Choose a preset from your library.");
        var requested = names.Select(Executable).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (requested.Count == 0) throw new InvalidDataException("Choose at least one executable.");
        if (target.Games.Count(g => !requested.Contains(g)) + requested.Count > 256)
            throw new InvalidDataException("Remove a game link before adding more.");
        foreach (var p in library.Profiles) p.Games.RemoveAll(requested.Contains);
        target.Games.AddRange(requested.Order(StringComparer.OrdinalIgnoreCase));
    }
}
