using System.Globalization;

namespace Deckshift.Core;

/// <summary>
/// Reads Steam's text settings and edits one of them: the list behind Hide Device and
/// Unhide Devices in Steam's controller settings. Everything else in the file stays byte for byte.
/// </summary>
public static class SteamConfig
{
    private const string Root = "InstallConfigStore", List = "controller_blacklist";
    private static readonly string Deck = $"{DeckProtocol.ValveId:x}/{DeckProtocol.DeckId:x}";

    private readonly record struct Entry(string Path, string Value, int Start, int ValueStart, int End);

    public static string? Value(string text, params string[] path)
    {
        string wanted = string.Join('\n', path);
        foreach (var entry in Read(text, out _))
            if (entry.Path.Equals(wanted, StringComparison.OrdinalIgnoreCase)) return entry.Value;
        return null;
    }

    public static bool HidesDeck(string text) => Value(text, Root, List) is { } list && Devices(list).Any(IsDeck);

    // Steam's own per-game switch. 0 is off, 1 follows the general settings and 2 is on.
    public static bool SteamInputOff(string userSettings, uint app) => app != 0 &&
        Value(userSettings, "UserLocalConfigStore", "apps", app.ToString(CultureInfo.InvariantCulture),
            "UseSteamControllerConfig") == "0";

    public static string HideDeck(string text, bool hide)
    {
        var entries = Read(text, out int close);
        string path = Root + "\n" + List;
        int found = entries.FindIndex(e => e.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
        var devices = found < 0 ? [] : Devices(entries[found].Value).ToList();
        if (devices.Any(IsDeck) == hide) return text;
        if (hide) devices.Add(Deck);
        else devices.RemoveAll(IsDeck);

        string line = $"\t\"{List}\"\t\t\"{string.Join(',', devices)}\"";
        string result;
        if (found < 0)
        {
            int start = LineStart(text, close);
            result = text.Insert(start, line + (text.Contains("\r\n") ? "\r\n" : "\n"));
        }
        else if (devices.Count > 0)
            result = string.Concat(text.AsSpan(0, entries[found].ValueStart), "\"" + string.Join(',', devices) + "\"",
                text.AsSpan(entries[found].End));
        else
        {
            int start = LineStart(text, entries[found].Start), end = text.IndexOf('\n', entries[found].End);
            result = text.Remove(start, Math.Max(end + 1 - start, 0));
        }

        // Never hand back a file which lost or changed any other setting.
        bool Other(Entry e) => !e.Path.Equals(path, StringComparison.OrdinalIgnoreCase);
        if (HidesDeck(result) != hide || !entries.Where(Other).Select(e => (e.Path, e.Value))
            .SequenceEqual(Read(result, out _).Where(Other).Select(e => (e.Path, e.Value))))
            throw new InvalidDataException("Steam’s settings file has an unexpected layout.");
        return result;
    }

    private static IEnumerable<string> Devices(string list) =>
        list.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static bool IsDeck(string device)
    {
        var ids = device.Split('/');
        return ids.Length == 2 && Id(ids[0]) == DeckProtocol.ValveId && Id(ids[1]) == DeckProtocol.DeckId;
        static int Id(string hex) => int.TryParse(hex.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? hex[2..] : hex,
            NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int value) ? value : -1;
    }

    private static int LineStart(string text, int position)
    {
        int start = position;
        while (start > 0 && text[start - 1] is ' ' or '\t') start--;
        return start == 0 || text[start - 1] == '\n' ? start :
            throw new InvalidDataException("Steam’s settings file has an unexpected layout.");
    }

    // Quoted names and values with nested braces. Anything else is refused instead of guessed.
    private static List<Entry> Read(string text, out int close)
    {
        var entries = new List<Entry>();
        var parents = new Stack<string>();
        string? key = null;
        int keyStart = 0;
        close = -1;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (char.IsWhiteSpace(c)) continue;
            if (close >= 0) throw Unexpected();
            if (c == '{')
            {
                if (key == null) throw Unexpected();
                parents.Push(parents.Count == 0 ? key : parents.Peek() + "\n" + key);
                key = null;
            }
            else if (c == '}')
            {
                if (key != null || parents.Count == 0) throw Unexpected();
                parents.Pop();
                if (parents.Count == 0) close = i;
            }
            else if (c == '"')
            {
                int start = i++;
                while (i < text.Length && text[i] != '"') i += text[i] == '\\' ? 2 : 1;
                if (i >= text.Length) throw Unexpected();
                string token = text[(start + 1)..i];
                if (key == null) { key = token; keyStart = start; }
                else if (parents.Count == 0) throw Unexpected();
                else { entries.Add(new(parents.Peek() + "\n" + key, token, keyStart, start, i + 1)); key = null; }
            }
            else throw Unexpected();
        }
        if (close < 0) throw Unexpected();
        return entries;
        static InvalidDataException Unexpected() => new("Steam’s settings file has an unexpected layout.");
    }
}
