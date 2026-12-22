using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace Deckshift.Core;

public enum PadSupport { Unknown, None, Partial, Full }

/// <summary>What Steam's own copy of a store page says about controllers in one game.</summary>
public sealed record GameInfo(uint App, string Name, string Folder, bool Game, PadSupport Pads, bool PS4 = false, bool PS5 = false);

/// <summary>Reads Steam's local game list. Nothing is sent or downloaded, and the files are never changed.</summary>
public static class SteamGames
{
    private const uint Shard = 0x0756442A, Indexed = 0x07564429, Inline = 0x07564428;

    public static List<GameInfo> Read(byte[] file)
    {
        var games = new List<GameInfo>();
        if (file.Length < 16) return games;
        var reader = new Reader(file);
        switch (reader.Number())
        {
            case Shard:
                // Header, index, key names, then one checksum and tree per game until the end of the file.
                reader.Skip(16);
                int index = reader.Length(), count = reader.Length(), names = reader.Length();
                reader.Skip(12 + index);
                int trees = reader.Position + names;
                reader.Keys = reader.Names(count);
                reader.Position = trees;
                while (!reader.End) { reader.Skip(20); Add(games, reader.Game()); }
                break;
            case var format and (Indexed or Inline):
                reader.Skip(4);
                if (format == Indexed)
                {
                    int table = reader.Length(), start = reader.Position + 4;
                    reader.Position = table;
                    reader.Keys = reader.Names(reader.Length());
                    reader.Position = start;
                }
                while (reader.Number() != 0)
                {
                    int next = reader.Length() + reader.Position;
                    reader.Skip(60);
                    Add(games, reader.Game());
                    reader.Position = next;
                }
                break;
        }
        return games;
    }

    private static void Add(List<GameInfo> games, GameInfo? game) { if (game != null) games.Add(game); }

    private sealed class Reader(byte[] data)
    {
        public int Position;
        public string[]? Keys;
        public bool End => Position >= data.Length;
        private uint _app;
        private string _name = "", _folder = "", _type = "", _support = "";
        private readonly HashSet<int> _categories = [];

        public void Skip(int bytes)
        {
            if (bytes < 0 || bytes > data.Length - Position) throw new InvalidDataException("Unexpected end of Steam’s game list.");
            Position += bytes;
        }
        public uint Number() { int at = Position; Skip(4); return BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at)); }
        public int Length()
        {
            uint value = Number();
            return value <= data.Length ? (int)value : throw new InvalidDataException("Unexpected size in Steam’s game list.");
        }
        private string Text()
        {
            int at = Position, length = data.AsSpan(at).IndexOf((byte)0);
            if (length < 0) throw new InvalidDataException("Unexpected end of Steam’s game list.");
            Position += length + 1;
            return Encoding.UTF8.GetString(data, at, length);
        }
        public string[] Names(int count)
        {
            var names = new string[count];
            for (int i = 0; i < count; i++) names[i] = Text();
            return names;
        }
        private string Key()
        {
            if (Keys == null) return Text();
            uint index = Number();
            return index < Keys.Length ? Keys[index] : throw new InvalidDataException("Unknown setting in Steam’s game list.");
        }

        public GameInfo? Game()
        {
            _app = 0;
            _name = _folder = _type = _support = "";
            _categories.Clear();
            Tree("", 0);
            if (_app == 0) return null;
            var pads = _support.ToLowerInvariant() switch
            {
                "full" => PadSupport.Full, "partial" => PadSupport.Partial,
                _ => _categories.Contains(28) ? PadSupport.Full : _categories.Contains(18) ? PadSupport.Partial :
                    _type.Length > 0 ? PadSupport.None : PadSupport.Unknown
            };
            // Games with the Steam Input API can list PlayStation pads which only work through Steam.
            bool native = !_categories.Contains(59);
            return new(_app, _name, _folder, _type.ToLowerInvariant() is "game" or "demo" or "beta", pads,
                native && (_categories.Contains(55) || _categories.Contains(56)),
                native && (_categories.Contains(57) || _categories.Contains(58)));
        }

        private void Tree(string path, int depth)
        {
            if (depth > 48) throw new InvalidDataException("Steam’s game list is nested too deeply.");
            while (!End)
            {
                byte type = data[Position++];
                if (type == 8) return;
                string key = Key();
                switch (type)
                {
                    case 0:
                        string below = path + "/" + key;
                        Tree(depth < 3 ? below : "-", depth + 1);
                        break;
                    case 1:
                        string value = Text();
                        if (path == "/appinfo/common")
                        {
                            if (key == "name") _name = value;
                            else if (key == "type") _type = value;
                            else if (key == "controller_support") _support = value;
                        }
                        else if (path == "/appinfo/config" && key == "installdir") _folder = value;
                        break;
                    case 2 or 3 or 4 or 6:
                        uint number = Number();
                        if (path == "/appinfo" && key == "appid") _app = number;
                        else if (path == "/appinfo/common/category" && number != 0 && key.StartsWith("category_", StringComparison.Ordinal) &&
                            int.TryParse(key.AsSpan(9), NumberStyles.None, CultureInfo.InvariantCulture, out int id)) _categories.Add(id);
                        break;
                    case 7 or 10: Skip(8); break;
                    default: throw new InvalidDataException("Unknown value in Steam’s game list.");
                }
            }
        }
    }
}

public enum KeyLayout { None, General, Unturned }

/// <summary>The controller SDC picked for the game in front, and why.</summary>
public readonly record struct AutoChoice(OutputKind Output, KeyLayout Keys, string Reason);

/// <summary>Picks a controller the game in front can use, so one choice works in every game.</summary>
public static class AutoController
{
    private static readonly Profile Keys = KeyboardGame("Keyboard & mouse"), UnturnedKeys = Unturned();
    private static readonly Profile Factory = Profile.Desktop(true);

    // PlayStation files next to a game are the only sign outside Steam that it can read those pads itself.
    // Null means the selected profile already fits.
    public static AutoChoice? Choose(AppSettings settings, Profile selected, GameInfo? game, string? executable,
        bool playStationFiles, Func<OutputKind, bool>? available = null)
    {
        if (!settings.AutoController || !selected.Virtual || selected.ClassicPad) return null;
        if (game?.App == 304930 || executable?.StartsWith("Unturned", StringComparison.OrdinalIgnoreCase) == true)
            return new(OutputKind.KeyboardMouse, KeyLayout.Unturned, "Unturned has no controller support, so SDC uses its keyboard and mouse controls.");
        if (game?.Pads == PadSupport.None)
            return new(OutputKind.KeyboardMouse, KeyLayout.General, Title(game) + " has no controller support, so SDC uses keyboard and mouse controls.");
        if (selected.Xbox) return null;
        bool known = game is { Pads: not PadSupport.Unknown };
        var output = Output(selected.Output, known ? game!.PS4 : playStationFiles, known ? game!.PS5 : playStationFiles);
        if (output == selected.Output || available?.Invoke(output) == false) return null;
        string reason = output != OutputKind.Xbox360 ? Title(game) + " works with another PlayStation controller, so SDC picked that one."
            : known ? Title(game) + " has no PlayStation controller support, so SDC uses an Xbox controller."
            : "This game doesn’t say it supports PlayStation controllers, so SDC uses an Xbox controller.";
        return new(output, KeyLayout.None, reason);
    }

    private static string Title(GameInfo? game) => string.IsNullOrWhiteSpace(game?.Name) ? "This game" : game.Name;

    // Feel and vibration always come from the profile the player selected.
    public static Profile Build(AppSettings settings, Profile selected, in AutoChoice choice)
    {
        if (choice.Keys == KeyLayout.None)
        {
            var pad = SettingsFile.Clone(selected);
            pad.Output = choice.Output;
            return pad;
        }
        var source = choice.Keys == KeyLayout.Unturned ? UnturnedKeys : Keyboard(settings);
        var keys = SettingsFile.Clone(source);
        if (source != UnturnedKeys && source != Keys) return keys;
        keys.Haptics = SettingsFile.Clone(selected.Haptics);
        keys.PointerOverride = selected.PointerOverride == null ? null : SettingsFile.Clone(selected.PointerOverride);
        keys.Rumble = selected.Rumble;
        keys.ButtonReleaseMs = selected.ButtonReleaseMs;
        keys.DpadReleaseMs = selected.DpadReleaseMs;
        keys.SteamShortcuts = selected.SteamShortcuts;
        return keys;
    }

    private static OutputKind Output(OutputKind wanted, bool ps4, bool ps5) => wanted switch
    {
        OutputKind.DualSense when ps5 => OutputKind.DualSense,
        OutputKind.DualShock4 when ps4 => OutputKind.DualShock4,
        OutputKind.DualSense when ps4 => OutputKind.DualShock4,
        OutputKind.DualShock4 when ps5 => OutputKind.DualSense,
        _ => OutputKind.Xbox360
    };

    // A keyboard layout from the library wins as soon as anything in it was changed.
    internal static Profile Keyboard(AppSettings settings) =>
        settings.Profiles.Find(p => p.Output == OutputKind.KeyboardMouse && p.LeftStick.Mode == StickMode.Wasd &&
            !p.ViceKeys && p.Games.Count == 0 && !SameControls(p, Factory)) ?? Keys;

    private static bool SameControls(Profile a, Profile b) => a.LeftStick.Deadzone == b.LeftStick.Deadzone &&
        a.RightStick.Mode == b.RightStick.Mode && a.RightStick.Sensitivity == b.RightStick.Sensitivity &&
        a.LeftPad.Mode == b.LeftPad.Mode && a.RightPad.Mode == b.RightPad.Mode && a.Motion.Mode == b.Motion.Mode &&
        Enum.GetValues<DeckButton>().All(k => a.Buttons.GetValueOrDefault(k) == b.Buttons.GetValueOrDefault(k));

    private static Profile KeyboardGame(string name)
    {
        var p = Profile.Desktop(true);
        p.Name = name;
        p.Buttons[DeckButton.Up] = ActionId.Key1; p.Buttons[DeckButton.Right] = ActionId.Key2;
        p.Buttons[DeckButton.Down] = ActionId.Key3; p.Buttons[DeckButton.Left] = ActionId.Key4;
        p.Buttons[DeckButton.L4] = ActionId.KeyG; p.Buttons[DeckButton.R4] = ActionId.KeyC;
        p.Buttons[DeckButton.R5] = ActionId.KeyM;
        return p;
    }

    // From the key bindings Unturned ships with.
    private static Profile Unturned()
    {
        var p = KeyboardGame("Unturned");
        p.Buttons[DeckButton.B] = ActionId.KeyX;           // Crouch
        p.Buttons[DeckButton.Y] = ActionId.KeyF;           // Interact
        p.Buttons[DeckButton.L1] = ActionId.KeyQ;          // Lean left
        p.Buttons[DeckButton.R1] = ActionId.KeyE;          // Lean right
        p.Buttons[DeckButton.R3] = ActionId.KeyH;          // First or third person
        p.Buttons[DeckButton.L4] = ActionId.KeyG;          // Inventory
        p.Buttons[DeckButton.L5] = ActionId.KeyZ;          // Prone
        p.Buttons[DeckButton.R4] = ActionId.KeyV;          // Fire mode
        return p;
    }
}
