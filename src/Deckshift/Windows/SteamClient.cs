using System.Diagnostics;
using Microsoft.Win32;

namespace Deckshift.Windows;

/// <summary>What SDC needs to know about Steam, and the one setting it can change after asking.</summary>
internal sealed class SteamClient
{
    private const string Key = @"Software\Valve\Steam";
    private string? _config, _user;
    private DateTime _configTime, _userTime;
    private uint _app;
    public bool Open { get; internal set; }
    public bool DeckHidden { get; internal set; }
    public bool SteamInputOff { get; internal set; }

    public static bool Installed => Folder is { } folder && File.Exists(Path.Combine(folder, "steam.exe")) && File.Exists(Config(folder));
    private static string? Folder => Read("SteamPath") is string { Length: > 0 } path ? Path.GetFullPath(path) : null;
    private static string Config(string folder) => Path.Combine(folder, "config", "config.vdf");
    // Zero when no game is running.
    public static uint RunningGame => Number(Read("RunningAppID"));
    private static uint Number(object? value) => value is int number ? unchecked((uint)number) : 0;
    private static bool Running()
    {
        var steam = Process.GetProcessesByName("steam");
        foreach (var process in steam) process.Dispose();
        return steam.Length > 0;
    }

    private static object? Read(string name, string key = Key)
    {
        using var steam = Registry.CurrentUser.OpenSubKey(key);
        return steam?.GetValue(name);
    }

    public bool GameChanged => Open && RunningGame != _app;

    // Steam keeps a copy of every owned game's store details on this PC. Reading it takes a
    // moment, so it happens in the background and only repeats when a new game appears.
    private volatile IReadOnlyList<GameInfo>? _games;
    private readonly HashSet<string> _missing = new(StringComparer.OrdinalIgnoreCase);
    private Task? _reading;
    private long _readAgain;
    public uint App { get => _app; internal set => _app = value; }
    public bool Reading => _reading is { IsCompleted: false };
    internal void Use(IReadOnlyList<GameInfo> games) { _games = games; _readAgain = long.MaxValue; }

    public GameInfo? Game(uint app, string folder = "")
    {
        if (app == 0 && folder.Length == 0) return null;
        GameInfo? found = null;
        foreach (var game in _games ?? [])
        {
            // Several entries can share a folder, such as a game and its server.
            if (folder.Length != 0 && !game.Folder.Equals(folder, StringComparison.OrdinalIgnoreCase)) continue;
            if (folder.Length == 0 && game.App != app) continue;
            if (found == null || game.App == app || game.Game && !found.Game && found.App != app) found = game;
        }
        // Look once more for a game bought or installed after the list was read.
        if (found == null && _missing.Add(folder.Length != 0 ? folder : app.ToString())) ReadGames();
        return found;
    }

    public void ReadGames()
    {
        long now = Environment.TickCount64;
        if (now < _readAgain || Reading || Folder is not { } folder) return;
        _readAgain = now + 20000;
        _reading = Task.Run(() =>
        {
            var games = new List<GameInfo>();
            string cache = Path.Combine(folder, "appcache");
            string[] files = Directory.Exists(Path.Combine(cache, "appinfo"))
                ? Directory.GetFiles(Path.Combine(cache, "appinfo"), "appinfo_*.vdf") : [Path.Combine(cache, "appinfo.vdf")];
            foreach (string file in files)
            {
                try
                {
                    using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    if (stream.Length > 512 * 1024 * 1024) continue;
                    var data = new byte[stream.Length];
                    stream.ReadExactly(data);
                    games.AddRange(SteamGames.Read(data));
                }
                // Steam may be writing this file. The next look reads it again.
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { }
            }
            if (games.Count > 0) _games = games;
        });
    }

    // Steam rewrites these files while it runs. Read one again only when it changes.
    public void Refresh()
    {
        Open = Running();
        if (Open && _games == null) ReadGames();
        uint app = RunningGame;
        bool another = app != _app;
        _app = app;
        try
        {
            if (Folder is not { } folder) { DeckHidden = SteamInputOff = false; return; }
            if (Changed(Config(folder), ref _config, ref _configTime))
                DeckHidden = SteamConfig.HidesDeck(Text(Config(folder)));
            string user = Path.Combine(folder, "userdata", Number(Read("ActiveUser", Key + @"\ActiveProcess")).ToString(), "config", "localconfig.vdf");
            if (app == 0 || !File.Exists(user)) (SteamInputOff, _user) = (false, null);
            else if (Changed(user, ref _user, ref _userTime) || another)
                SteamInputOff = SteamConfig.SteamInputOff(Text(user), app);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // Steam can be halfway through saving. Keep the last answer and try again next time.
            _configTime = _userTime = default;
        }
    }

    private static bool Changed(string file, ref string? last, ref DateTime time)
    {
        var written = File.GetLastWriteTimeUtc(file);
        if (last == file && time == written) return false;
        (last, time) = (file, written);
        return true;
    }

    // One character per byte keeps names in any language exactly as Steam wrote them.
    private static string Text(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length > 32 * 1024 * 1024) throw new InvalidDataException("Steam’s settings file is too large.");
        using var reader = new StreamReader(stream, System.Text.Encoding.Latin1, false);
        return reader.ReadToEnd();
    }

    internal static void HideDeck(string config, bool hide)
    {
        string text = Text(config), changed = SteamConfig.HideDeck(text, hide);
        if (changed == text) return;
        string next = config + ".sdc-new";
        File.WriteAllText(next, changed, System.Text.Encoding.Latin1);
        File.Replace(next, config, config + ".sdc-backup");
    }

    /// <summary>Steam saves its settings on exit, so the file can only be changed while it is closed.</summary>
    public async Task HideDeckAsync(bool hide)
    {
        if (!Installed || Folder is not { } folder) throw new IOException("Open Steam and sign in once, then try again.");
        if (RunningGame != 0) throw new IOException("Close your Steam game first.");
        string steam = Path.Combine(folder, "steam.exe");
        bool reopen = Running();
        if (reopen)
        {
            Process.Start(steam, "-shutdown")?.Dispose();
            for (int i = 0; i < 90 && Running(); i++) await Task.Delay(500);
            if (Running()) throw new IOException("Steam is still open. Exit it from its tray icon, then try again.");
            await Task.Delay(800);
        }
        try { await Task.Run(() => HideDeck(Config(folder), hide)); }
        finally { if (reopen) Process.Start(new ProcessStartInfo(steam) { WorkingDirectory = folder })?.Dispose(); }
        Refresh();
    }
}
