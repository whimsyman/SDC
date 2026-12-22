namespace Deckshift;

internal sealed partial class ControllerWindow
{
    private static readonly string[] BlackOpsFiles = ["t6sp.exe", "t6mp.exe", "t6zm.exe"];

    internal void BlackOpsDialog()
    {
        string Link(string file) => _config.Profiles.FirstOrDefault(p => p.Games.Contains(file,
            StringComparer.OrdinalIgnoreCase))?.Name ?? "Default routing";
        Sheet("Black Ops II", Stack(
            Note("Choose a single controller path for all three modes. Close the game before switching. Existing profiles are kept.", 14),
            Divider(15),
            Sides(Text("Campaign", 14, Mid), Text(Link(BlackOpsFiles[0]), 14, High, true)),
            Sides(Text("Multiplayer", 14, Mid), Text(Link(BlackOpsFiles[1]), 14, High, true)).MarginOf(0, 8),
            Sides(Text("Zombies", 14, Mid), Text(Link(BlackOpsFiles[2]), 14, High, true)).MarginOf(0, 8),
            Divider(15),
            Setting("Steam Input", "Release SDC’s controller for this game. Enable Steam Input in Steam and choose a gamepad layout.",
                Btn("Use Steam", () => LinkBlackOps(true), "game", true)),
            Divider(15),
            Setting("SDC Xbox", "Use XInput, a four-way D-pad and gentler aiming. In Steam, set Properties → Controller → Disable Steam Input for each mode.",
                Btn("Use Xbox", () => LinkBlackOps(false), "game")),
            Divider(15),
            Note("Steam settings are yours to change. If the game sees no controller, check its controller option and restart it with your chosen route ready."),
            Row(Btn("Open Steam", () => Try(() => Suite.Open("steam://open/settings/controller")), "out"),
                Btn("Manage links", () => Navigate("profiles"), "profiles", ghost:true).MarginOf(8)).MarginOf(0, 16)), 586);
    }

    private void LinkBlackOps(bool steam)
    {
        string name = steam ? "Steam Input" : "Black Ops II · Xbox";
        var output = steam ? OutputKind.SteamInput : OutputKind.Xbox360;
        var profile = _config.Profiles.FirstOrDefault(p => p.Name == name && p.Output == output);
        if (profile == null && _config.Profiles.Count >= 128) { Toast("Remove a profile before adding more.", true); return; }
        if (profile != null && profile.Games.Count(g => !InputRouting.BlackOpsII(g)) + 3 > 256)
        { Toast("Remove a game link before adding more.", true); return; }
        string detail = "Link campaign, multiplayer and Zombies to " + name +
            ". This replaces their previous links and enables game switching.";
        if (!steam && _config.YieldToSteam) detail += " Automatic routing will replace Prefer Steam so this Xbox profile can run.";
        Confirm("Change game links?", detail, "Link all modes", () =>
        {
            if (profile == null)
            {
                profile = new Profile { Name = UniqueName(name), Output = output };
                if (!steam)
                {
                    profile.FourWayDpad = true;
                    profile.DpadReleaseMs = 26;
                    profile.ButtonReleaseMs = 16;
                    profile.Haptics.Touch = 55;
                    profile.Haptics.BoostQuiet = false;
                }
                _config.Profiles.Add(profile);
            }
            foreach (var p in _config.Profiles) p.Games.RemoveAll(InputRouting.BlackOpsII);
            profile.Games.AddRange(BlackOpsFiles);
            _config.LinkGames = true;
            _skipExe = null;
            if (!steam && _config.YieldToSteam)
            {
                _config.YieldToSteam = false;
                _config.SteamGames = _config.SteamMenus = true;
            }
            Changed(true);
            Toast(steam && _steam.DeckHidden ? "Game linked. Let Steam use the Deck again under Settings." :
                steam ? "Game linked. Enable Steam Input for Black Ops II." :
                "Xbox linked. Disable Steam Input for Black Ops II to avoid duplicates.");
        });
    }
}
