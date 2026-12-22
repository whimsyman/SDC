using Microsoft.Win32;

namespace Deckshift;

internal sealed partial class ControllerWindow
{
    private FrameworkElement Profiles()
    {
        Header(Head("Game profiles", 29), Row(Btn("Import", Import, "download", ghost: true).MarginOf(0, 0, 8),
            Btn("Link game", () => LinkGameDialog(Profile), "game").MarginOf(0, 0, 8),
            Btn("New preset", NewProfile, "plus", true)));
        int games = _config.Profiles.Sum(p => p.Games.Count);
        var list = Stack(Card(Stack(Setting("Switch profiles for games",
            "Use a linked preset while a game is in front. Return to your selected preset afterward.",
            Switch("Switch profiles for games", _config.LinkGames, on => { _config.LinkGames = on; Changed(true); }), "profiles"),
            Divider(10),
            Sides(Text($"{_config.Profiles.Count} presets   ·   {games} linked applications", 13, Mid),
                Row(SmallLink("Game guides", GameGuides), SmallLink("Manage links", ManageLinks).MarginOf(13)))), 17).MarginOf(0, 0, 0, 16));
        foreach (var p in _config.Profiles.OrderByDescending(p => p == Profile).ThenByDescending(p => p.Games.Count > 0))
        {
            bool selected = p == Profile;
            var name = Head(p.Name, 17);
            var detail = Text(Labels.Describe(p.Output) + (p.Games.Count == 0 ? "" : "  ·  " + string.Join(", ", p.Games.Take(3))) +
                (p.Games.Count > 3 ? $"  +{p.Games.Count - 3}" : ""), 13, Mid);
            var activate = Btn(selected ? "Selected" : "Select", () => Select(p), selected ? "check" : null, ghost: selected);
            if (selected) { activate.Foreground = Accent; activate.Content = Row(Ui.Icon("check", 17, Accent).MarginOf(0, 0, 8), Inherit("Selected")); }
            var row = Sides(Stack(name, detail.MarginOf(0, 3)).MarginOf(0, 0, 10),
                Row(activate, Glyph("game", "Link a game to " + p.Name, () => LinkGameDialog(p)).MarginOf(8),
                    Btn("Edit", () => ProfileDetails(p), "sliders").MarginOf(8)),
                Tile(p.Output switch { OutputKind.KeyboardMouse => "keyboard", OutputKind.SteamInput => "out", _ => "game" }, 41).MarginOf(0, 0, 16));
            var card = Card(row, 17);
            if (selected) card.BorderBrush = Accent;
            list.Children.Add(card.MarginOf(0, 0, 0, 11));
        }
        return list;
    }

    private void ProfileDetails(Profile p)
    {
        void Rename() => NameDialog("Rename profile", p.Name, n => { p.Name = UniqueName(n, p); Changed(true); });
        void Duplicate() => NameDialog("Duplicate profile", UniqueName(p.Name + " copy"), n => AddProfile(PresetLibrary.Copy(p), n));
        var links = new StackPanel();
        foreach (var game in p.Games)
            links.Children.Add(Sides(Text(game), Glyph("x", "Unlink " + game, () => { p.Games.Remove(game); Changed(true); ProfileDetails(p); })));
        if (p.Games.Count == 0) links.Children.Add(Note("No games linked. Choose an executable or enter its filename."));
        var delete = Btn("Delete", () => Confirm("Delete this profile?", "Remove " + p.Name + " and its game links from SDC.", "Delete", () =>
        {
            _config.Profiles.Remove(p); Changed(true);
        }), ghost: true);
        delete.Foreground = Danger; delete.IsEnabled = _config.Profiles.Count > 1;
        Sheet(p.Name, Stack(
            Sides(Note(Labels.Describe(p.Output), 14), Btn("Select & configure", () => { Select(p); Navigate("home"); }, "game", true)),
            Divider(16), Head("Linked games", 16).MarginOf(0,0,0,6), links,
            Row(Btn("Link game", () => LinkGameDialog(p), "game"),
                Btn("Open apps", () => RunningGames(p), "out", ghost:true).MarginOf(7)).MarginOf(0, 12),
            Divider(16),
            Row(Btn("Rename", Rename, "rename", ghost:true), Btn("Duplicate", Duplicate, "copy", ghost:true),
                Btn("Export", () => Try(() => Export(p)), "upload", ghost:true), delete)), 565);
    }

    private string UniqueName(string start, Profile? except = null)
    {
        string seed = start.Trim();
        seed = seed[..Math.Min(seed.Length, 40)];
        string title = seed;
        for (int n = 2; _config.Profiles.Any(p => p != except && p.Name.Equals(title, StringComparison.OrdinalIgnoreCase)); n++)
            title = seed[..Math.Min(seed.Length, 35)] + " " + n;
        return title;
    }

    private void AddProfile(Profile p, string name)
    {
        if (_config.Profiles.Count >= 128) { Toast("Remove a profile before adding more.", true); return; }
        p.Games = []; p.Id = Guid.NewGuid(); p.Name = UniqueName(name); p.Validate();
        _config.Profiles.Add(p);
        Select(p);
    }

    private void LinkFile(Profile p)
    {
        var file = new OpenFileDialog { Filter = "Windows application|*.exe", Title = "Choose one or more game executables", Multiselect = true };
        if (file.ShowDialog(this) == true) Link(p, file.SafeFileNames);
    }

    internal void Link(Profile profile, params string[] names)
    {
        var games = names.Select(PresetLibrary.Executable).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        void Assign()
        {
            PresetLibrary.Assign(_config, profile, games);
            _skipExe = null;
            Changed(true); ProfileDetails(profile);
            if (!_config.LinkGames) Toast("Saved. Turn on Switch profiles for games to activate links.");
        }
        var existing = _config.Profiles.Where(p => p != profile && p.Games.Intersect(games, StringComparer.OrdinalIgnoreCase).Any()).ToArray();
        if (existing.Length > 0)
            Confirm("Move game links?", "Move matching links from " + string.Join(", ", existing.Select(p => p.Name)) +
                " to " + profile.Name + "? Both presets will be kept.", "Move links", Assign);
        else Assign();
    }

    private void Import()
    {
        Try(() =>
        {
            var picker = new OpenFileDialog { Filter = "SDC profile|*.json" };
            if (picker.ShowDialog(this) != true) return;
            var profile = SettingsFile.Read<Profile>(picker.FileName, v => v.Validate());
            Confirm("Import " + profile.Name + "?", "Check that you trust this profile’s keyboard and mouse bindings. Game links will be cleared.", "Import",
                () => AddProfile(profile, profile.Name));
        });
    }

    private void Export(Profile profile)
    {
        var copy = SettingsFile.Clone(profile);
        copy.Games = [];
        var picker = new SaveFileDialog { Filter = "SDC profile|*.json", FileName = string.Concat(profile.Name.Split(Path.GetInvalidFileNameChars())) + ".json" };
        if (picker.ShowDialog(this) == true) { SettingsFile.Save(picker.FileName, copy); Toast("Profile exported."); }
    }

    private FrameworkElement Settings()
    {
        var launch = Switch("Launch SDC at sign-in", Suite.StartsAtLogin(Suite.Controller), on =>
        {
            Try(() => Suite.StartAtLogin(Suite.Controller, on)); RefreshPage();
        });
        var vibration = Stack(
            Sides(Head("Feedback & shortcuts"), ProfilePicker(206)), Divider(14),
            Columns(Range("Rumble strength", Profile.Rumble, 0, 100, v => { Profile.Rumble = v; Changed(); }),
                Btn("Test vibration", TestVibration, "vibe"), 28, 1.9),
            Setting("Mouse & haptics", "Tune pointer stability, button clicks and game vibration.", Btn("Tune controls", () => ShowFeel(true), "sliders")),
            Divider(12),
            Setting("Steam button shortcuts", "Hold Steam with X for the keyboard, R1 for a screenshot, or the right pad and triggers for mouse controls.",
                Switch("Steam button shortcuts", Profile.SteamShortcuts, on => { Profile.SteamShortcuts = on; Changed(); })));
        return Stack(UpdateCard().MarginOf(0, 0, 0, 16), Card(Stack(Head("Windows"), Divider(14),
            Setting("Input device", _config.Source.Name, Btn("Choose input", InputDialog, "game")), Divider(),
            AutomaticSwitch(), Divider(),
            Setting("Launch SDC at sign-in", "Start quietly in the system tray for this account.", launch), Divider(),
            Setting("Close to tray", "Keep controller output running when the window closes.",
                Switch("Close to tray", _config.CloseToTray, on => { _config.CloseToTray = on; Changed(); })), Divider(),
            Setting("Automatic desktop controls", "Use the pointer and clicks on the Windows desktop, in browsers, launchers and other windowed apps. Fullscreen apps and linked games use your gamepad profile.",
                Switch("Automatic desktop controls", _config.DesktopOnShell, on => { _config.DesktopOnShell = on; Changed(); })), Divider(),
            Setting("Profile notifications", "Show a notification when SDC switches profiles.",
                Switch("Profile notifications", _config.NotifyChanges, on => { _config.NotifyChanges = on; Changed(); })))),
            Card(vibration).MarginOf(0, 16),
            Card(Stack(Head("Compatibility"), Divider(14),
                Setting("Game input", "Choose which app handles your games and check for duplicates.",
                    Btn("Input health", () => Navigate("health"), "target")),
                Divider(), Setting("Steam and the Deck", "Keep your SDC layout in Steam games, or let Steam use the built-in controls.", Btn("Choose", SteamAccessDialog, "game")),
                Divider(), Setting("Virtual gamepad drivers", "Check USB/IP and ViGEmBus availability.", Btn("Driver setup", DriverDialog, "driver")),
                Divider(), Setting("Reopen the controller", "Release outputs, reconnect the Deck and scan drivers.", Btn("Reconnect", () =>
                { _drivers = DriverProbe.Detect(); ApplyPlan(); _host?.Reconnect(); Toast("Reconnecting…"); }, "refresh"))
            )).MarginOf(0, 16),
            Card(Setting("Desktop controls", "Right pad or right stick moves the pointer. R2 and right pad click select. L2 and left pad click open context menus. Swipe the left pad to scroll. Use A to select, B to close, Y for Tab and X for the keyboard.",
                Btn("Select Desktop", () => { SwitchOutput(OutputKind.KeyboardMouse); Navigate("home"); }, "keyboard"))).MarginOf(0, 16),
            ReportsCard().MarginOf(0, 0, 0, 16),
            Card(Setting("SDC " + ReleaseVersion.Current, "Local profiles and diagnostic logs.",
                Row(Btn("Open folder", () => Try(() => { Directory.CreateDirectory(Suite.DataDir); Suite.Open(Suite.DataDir); }), "folder"),
                    Btn("Exit SDC", _exit, "exit", ghost:true).MarginOf(10)))).MarginOf(0, 16));
    }
}
