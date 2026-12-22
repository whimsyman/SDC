using System.Diagnostics;
using System.Windows.Input;

namespace Deckshift;

internal sealed partial class ControllerWindow
{
    private enum Layout { Xbox, PS5, PS4, PS3, PS2, Desktop, Wasd, Steam, Copy }

    private static string LayoutTitle(Layout layout) => layout switch
    {
        Layout.Xbox => "Xbox 360", Layout.PS5 => "PS5 · DualSense", Layout.PS4 => "PS4 · DualShock 4",
        Layout.PS3 => "PS3 · DirectInput", Layout.PS2 => "PS2 · DirectInput",
        Layout.Desktop => "Desktop", Layout.Wasd => "WASD & mouse", Layout.Steam => "Steam Input", _ => "Copy current preset"
    };

    internal void NewProfile()
    {
        if (_config.Profiles.Count >= 128) { Toast("Remove a preset before adding more.", true); return; }
        var original = Profile;
        var layout = Layout.Xbox;
        var style = PlayStyle.Standard;
        string name = UniqueName("My preset");
        void Draw()
        {
            bool gamepad = layout <= Layout.PS2;
            var field = new TextBox { Text = name, MaxLength = 40 }.Named("Preset name");
            field.TextChanged += (_, _) => name = field.Text;
            field.GotKeyboardFocus += (_, _) => field.SelectAll();
            string description = layout switch
            {
                Layout.Copy => "Copies " + original.Name + " with independent settings. Game links stay on the original.",
                Layout.Steam => "Steam controls this game. SDC releases the Deck and disconnects its virtual controller.",
                Layout.Desktop => "Right pad and right stick move the cursor. Use the left pad to scroll and triggers to click.",
                Layout.Wasd => "Move with the left stick, aim with the right pad or stick and use triggers for the mouse buttons.",
                _ => style switch
                {
                    PlayStyle.Shooter => "Finer aim near center, earlier full trigger pull and softer local feedback.",
                    PlayStyle.Racing => "Smooth steering with full-range analog pedals and game vibration.",
                    PlayStyle.Retro => "Use the left stick as a four-way D-pad. Ideal for classic menus and arcade games.",
                    PlayStyle.Gyro => "Hold the left trigger to fine-tune the right stick with motion. Native motion stays off to avoid stacking.",
                    _ => "Gentle stick response, full turn speed, eight-way D-pad and filtered button presses."
                }
            };
            void Save(bool link)
            {
                if (string.IsNullOrWhiteSpace(name) || name.Any(char.IsControl)) { Toast("Choose a preset name.", true); return; }
                var profile = layout switch
                {
                    Layout.Copy => PresetLibrary.Copy(original),
                    Layout.Steam => new Profile { Output = OutputKind.SteamInput },
                    Layout.Desktop => Profile.Desktop(),
                    Layout.Wasd => Profile.Desktop(true),
                    _ => PresetLibrary.Gamepad(layout switch
                    {
                        Layout.PS5 => OutputKind.DualSense, Layout.PS4 => OutputKind.DualShock4,
                        Layout.PS3 => OutputKind.PlayStation3, Layout.PS2 => OutputKind.PlayStation2,
                        _ => OutputKind.Xbox360
                    }, style)
                };
                AddProfile(profile, name);
                if (link) LinkGameDialog(profile);
                else Toast(profile.Name + " created and selected.");
            }
            var body = Stack(Note("Preset name").MarginOf(0, 0, 0, 6),
                Sides(field, Glyph("keyboard", "On-screen keyboard", () => Try(() => Suite.Open("osk.exe"))).MarginOf(8)),
                Divider(15),
                Setting("Start from", null, Pick("Starting layout", LayoutTitle(layout), _ =>
                    Choose("Starting layout", Enum.GetValues<Layout>().Select(value => (value, LayoutTitle(value))), layout,
                        chosen => { layout = chosen; Draw(); }), "game", 244)));
            if (gamepad)
                body.Children.Add(Setting("Play style", null, Pick("Play style", style.ToString(), _ =>
                    Choose("Play style", Enum.GetValues<PlayStyle>().Select(value => (value, value.ToString())), style,
                        chosen => { style = chosen; Draw(); }), "sliders", 244)).MarginOf(0, 10));
            body.Children.Add(Box(Note(description, 14), Paint("#10161F"), 9, 14, Line).MarginOf(0, 15));
            body.Children.Add(Option("Copy current preset", original.Name, layout == Layout.Copy, on =>
            {
                layout = on ? Layout.Copy : Layout.Xbox;
                if (name == UniqueName("My preset") && on) name = UniqueName(original.Name + " copy");
                Draw();
            }).MarginOf(0, 14));
            body.Children.Add(Divider(15));
            var create = Btn("Create & link", () => Try(() => Save(true)), "game", true);
            body.Children.Add(Row(create, Btn("Create preset", () => Try(() => Save(false)), "plus").MarginOf(9),
                Btn("Cancel", Dismiss, ghost:true).MarginOf(8)));
            field.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Try(() => Save(false)); } };
            Sheet("New game preset", body, 552, field);
        }
        Draw();
    }

    internal void LinkGameDialog(Profile profile)
    {
        var field = new TextBox { MaxLength = 260, ToolTip = "game.exe" }.Named("Executable name");
        void Submit() => Try(() => Link(profile, field.Text));
        field.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Submit(); } };
        var choose = Pick("Link to preset", profile.Name, _ =>
            Choose("Link to preset", _config.Profiles.Select(p => (p, p.Name)), profile, LinkGameDialog), "profiles", 225);
        var body = Stack(Setting("Use this preset", Labels.Describe(profile.Output), choose),
            Note("Choose the game itself instead of its launcher. Only the executable name is saved.").MarginOf(0, 11),
            Divider(15), Columns(Btn("Browse EXE files", () => Try(() => LinkFile(profile)), "folder", true),
                Btn("Open apps", () => RunningGames(profile), "game"), 10),
            Note("Browse supports several files at once. Open apps lists running windows on this PC.").MarginOf(0, 9));
        if (_currentExe is { } current && !InputRouting.WindowsShell(current) && !InputRouting.SteamInterface(current))
        {
            var recent = Btn("Link " + current, () => Try(() => Link(profile, current)), "plus", ghost:true);
            recent.MaxWidth = 420;
            body.Children.Add(recent.MarginOf(0, 10));
        }
        body.Children.Add(Divider(15));
        body.Children.Add(Note("Or enter a filename, for example game.exe").MarginOf(0, 0, 0, 7));
        body.Children.Add(Sides(field, Row(Glyph("keyboard", "On-screen keyboard", () => Try(() => Suite.Open("osk.exe"))),
            Btn("Link", Submit, "plus").MarginOf(7)).MarginOf(7)));
        body.Children.Add(Note(profile.Output == OutputKind.SteamInput ?
            _steam.DeckHidden ? "Steam is set to ignore the Deck. Let Steam use it again under Settings → Steam and the Deck." :
            "Steam will manage this game. Enable Steam Input for it in Steam." :
            "Linked presets take priority over Automatic. If a Steam game responds twice, disable Steam Input for that game.").MarginOf(0, 14));
        body.Children.Add(Divider(13));
        body.Children.Add(Row(SmallLink("New preset", NewProfile), SmallLink("All links", () => ManageLinks()).MarginOf(14),
            SmallLink("Game guides", GameGuides).MarginOf(14)));
        Sheet("Link a game", body, 560);
    }

    private void RunningGames(Profile profile)
    {
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.MainWindowHandle == 0) continue;
                    string name = process.ProcessName + ".exe";
                    if (!InputRouting.SteamInterface(name) && !InputRouting.WindowsShell(name))
                        names.Add(PresetLibrary.Executable(name));
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception
                    or NotSupportedException or InvalidDataException) { }
            }
        }
        if (names.Count == 0) { Toast("Open a game or browse for its executable.", true); return; }
        Choose("Choose an open app", names.Select(n => (n, n)), "", n => Link(profile, n), names.Count > 12);
    }

    internal void ManageLinks() => ManageLinks(0);
    private void ManageLinks(int offset)
    {
        var links = _config.Profiles.SelectMany(p => p.Games.Select(g => (Game: g, Preset: p)))
            .OrderBy(x => x.Game, StringComparer.OrdinalIgnoreCase).ToArray();
        var list = Stack(Note(links.Length == 0 ? "Choose any game or application to load a preset automatically." :
            "Select a preset to move a link. Use × to unlink without deleting the preset.", 14));
        foreach (var (game, p) in links.Skip(offset).Take(12))
        {
            var target = Pick("Preset for " + game, p.Name, _ => Choose("Choose a preset",
                _config.Profiles.Select(v => (v, v.Name)), p, chosen => Link(chosen, game)), width: 198);
            list.Children.Add(Sides(Text(game), Row(target, Glyph("x", "Unlink " + game, () =>
            {
                p.Games.Remove(game);
                Changed(true);
                ManageLinks(links.Length == offset + 1 ? Math.Max(0, offset - 12) : offset);
            }).MarginOf(6))).MarginOf(0, 10));
        }
        var actions = Row(Btn("Link game", () => LinkGameDialog(Profile), "plus", true));
        if (offset > 0) actions.Children.Add(Btn("Previous", () => ManageLinks(offset - 12)).MarginOf(8));
        if (links.Length > offset + 12) actions.Children.Add(Btn("Next", () => ManageLinks(offset + 12)).MarginOf(8));
        list.Children.Add(actions.MarginOf(0, 18));
        Sheet("Linked games", list, 610);
    }

    private void GameGuides() => Sheet("Game guides", Stack(
        Note("Create a preset for any game or use one of these optional setups.", 14),
        Divider(15), Setting("Any game", "Xbox, PlayStation, Steam Input or keyboard and mouse.", Btn("New preset", NewProfile, "plus", true)),
        Divider(15), Setting("Black Ops II", "Choose Steam Input or Xbox for all three modes.", Btn("Choose route", BlackOpsDialog, "game")),
        Divider(15), Setting("Vice City", "Classic PC, PS2, PS3 and Definitive Edition.", Btn("View presets", ViceCityDialog, "game"))), 556);
}
