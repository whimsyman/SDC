namespace Deckshift;

internal sealed partial class ControllerWindow
{
    internal void ViceCityDialog()
    {
        Button Preset(VicePreset kind, string title, string detail) => Choice(title, detail,
            Profile.ViceCity == kind && Profile.Output == ViceCityProfiles.Create(kind).Output, () => Try(() => LinkViceCity(kind)));

        Sheet("Vice City presets", Stack(
            Note("Select a preset to activate it and link the game. PS2 and PS3 need USB/IP.", 14),
            Divider(14), Sides(Head("Original PC game", 16), Note("gta-vc.exe")).MarginOf(0, 0, 0, 6),
            Preset(VicePreset.PS2, "PS2 · DirectInput", "Digital triggers and two sticks. Set Controller Setup to Joypad."),
            Preset(VicePreset.PS3, "PS3 · DirectInput", "Adds analog trigger axes. Use Joypad and check Redefine Controls."),
            Preset(VicePreset.PcKeys, "Classic layout, PC keys", "No driver needed. Y enters or exits a car. R5 corrects the mode."),
            Divider(14), Sides(Head("Definitive Edition", 16), Note("ViceCity.exe")).MarginOf(0, 0, 0, 6),
            Preset(VicePreset.Definitive, "Windows gamepad, Xbox 360", "Uses XInput. Choose the classic layout in the game if available."),
            Divider(14), Row(Btn("Controls", ViceControls))), 590);
    }

    private void ViceControls()
    {
        var table = new StackPanel();
        foreach (var (key, foot, car) in new[]
        {
            ("Deck  /  PS", "On foot", "Driving"),
            ("A  /  Cross", "Sprint", "Accelerate"),
            ("B  /  Circle", "Fire", "Drive-by"),
            ("X  /  Square", "Jump", "Brake / reverse"),
            ("Y  /  Triangle", "Enter vehicle", "Exit vehicle"),
            ("L2  /  R2", "Cycle weapons", "Look left / right"),
            ("L1  /  R1", "Action / aim", "Radio / handbrake"),
            ("L3  /  R3", "Crouch / look back", "Horn / mission"),
            ("View  /  Menu", "Camera / pause", "Camera / pause")
        })
        {
            var row = Columns(Text(key, 14, Mid),
                Columns(Text(foot, 14, High, true, true), Text(car, 14, High, true, true), 10), 10, .40);
            table.Children.Add(row.MarginOf(0, 8, 0, 8));
            table.Children.Add(Divider(0));
        }
        Sheet("Vice City controls", Stack(table,
            Note("The PC keys preset uses the game’s default keyboard bindings. Use the left stick to move and the right stick or trackpad to look. R5 switches the driving layout without pressing a game key.", 14).MarginOf(0, 15),
            Note("For PS2 or PS3 output, match these actions in the game’s Joypad settings. The first six buttons are Circle, Cross, Square, Triangle, L2 and R2. L4 and R4 send Escape and Enter.", 14).MarginOf(0, 12),
            Row(Btn("Back to presets", ViceCityDialog, true)).MarginOf(0, 17)), 615);
    }

    internal void LinkViceCity(VicePreset kind)
    {
        var template = ViceCityProfiles.Create(kind);
        var profile = _config.Profiles.FirstOrDefault(p => p.ViceCity == kind && p.Output == template.Output);
        if (profile == null && _config.Profiles.Count >= 128) { Toast("Remove a profile before adding more.", true); return; }
        var files = template.Games.ToArray();
        bool Matches(string game) => files.Contains(game, StringComparer.OrdinalIgnoreCase);
        var linked = _config.Profiles.Where(p => p != profile && p.Games.Any(Matches)).ToArray();
        void Apply()
        {
            if (profile == null)
            {
                profile = template;
                profile.Name = UniqueName(template.Name);
                _config.Profiles.Add(profile);
            }
            if (profile.Games.Count(g => !Matches(g)) + files.Length > 256)
            { Toast("Remove a game link before adding more.", true); return; }
            foreach (var p in linked) p.Games.RemoveAll(Matches);
            profile.Games.RemoveAll(Matches);
            profile.Games.AddRange(files);
            Dismiss();
            Select(profile);
            Navigate("home");
            Toast(!_config.LinkGames ? "Selected. Enable game switching in Profiles for automatic selection."
                : _handoff ? "Selected. Turn off Steam handoff to use SDC in this game."
                : profile.Name + " selected and linked.");
        }
        if (linked.Length > 0)
            Confirm("Move the Vice City link?", "This switches the game from " + string.Join(", ", linked.Select(p => p.Name)) +
                " to " + (profile ?? template).Name + ". Both layouts will be kept.", "Move link", Apply);
        else Apply();
    }
}
