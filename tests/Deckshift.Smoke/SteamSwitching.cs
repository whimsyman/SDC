using System.IO;
using System.Text;
using Deckshift;
using Deckshift.Core;
using Deckshift.Desktop;
using Deckshift.Windows;

internal static partial class Program
{
    // Replays foreground windows through SDC's own window rules and input thread.
    private static void WindowSwitching(ControllerWindow window)
    {
        var input = new SimulatedDeck();
        var pads = new System.Collections.Concurrent.ConcurrentQueue<SimulatedPad>();
        var sent = new System.Collections.Concurrent.ConcurrentQueue<MappedFrame>();
        Plan Now() => window.PlanForWindow() with { Drivers = new(true, false) };
        using var host = new ControllerHost(Now(), () => input, (kind, _) => { var pad = new SimulatedPad(kind); pads.Enqueue(pad); return pad; },
            f => { sent.Enqueue(f); return true; });
        void Settle(Func<bool> done, string problem) => Require(SpinWait.SpinUntil(done, 3000), problem + " " + host.Live);
        void Show(string name, bool full = false, bool steam = false, bool elevated = false, int looks = 2)
        {
            for (int i = 0; i < looks; i++) window.Enter(new(name, 1, steam, steam, false, full, elevated));
            host.Apply(Now());
            Thread.Sleep(60);
        }
        SimulatedPad Pad() => pads.Last();
        void GamepadWorks(string where)
        {
            input.Set(); Thread.Sleep(80); Pad().Events.Clear();
            input.Set(DeckButton.X);
            Settle(() => Pad().Events.Any(f => f.Has(PadButtons.X)), "No gamepad input in " + where + ".");
            input.Set(); Settle(() => Pad().Events.Last().Buttons == 0, "Button stuck in " + where + ".");
        }
        void DeckMouse(string where) => Settle(() => !host.Live.Active && Now().Focus == FocusMode.OriginalDesktop &&
            (input.Features.IsEmpty || input.Features.Last()[1] == 0x8e), "The Deck mouse was not active in " + where + ".");

        window.Steam.Open = window.Steam.DeckHidden = true;
        Show("steamwebhelper.exe");
        Settle(() => pads.Count == 1, "The gamepad must exist before Steam starts a game.");
        DeckMouse("Steam");
        Show("game.exe", steam: true);
        GamepadWorks("a game launcher");
        sent.Clear();
        input.Set(DeckButton.RightPadClick);
        Settle(() => sent.Any(f => f.Keys.Has(1)), "The trackpad did not click in a launcher.");
        input.Set(); Thread.Sleep(80);
        Show("game.exe", full: true, steam: true);
        GamepadWorks("a Steam game");

        // A pop-up takes the foreground for one check while a button is held.
        input.Set(DeckButton.A);
        Settle(() => Pad().Events.Last().Has(PadButtons.A), "Button not held.");
        Pad().Events.Clear();
        Show("updater.exe", looks: 1);
        Show("game.exe", full: true, steam: true, looks: 1);
        Require(!Pad().Events.IsEmpty && Pad().Events.All(f => f.Has(PadButtons.A)), "A pop-up changed the controls in the middle of a game.");
        input.Set(); Thread.Sleep(80);

        foreach (var app in new[] { "chrome.exe", "notepad.exe", "EpicGamesLauncher.exe" }) { Show(app); DeckMouse(app); }
        Show("setup.exe", elevated: true); DeckMouse("an installer running as administrator");
        Show("indie.exe", full: true); GamepadWorks("an unlinked fullscreen game");
        Require(pads.Count == 1 && !Pad().Disposed, "The gamepad was unplugged while switching windows.");

        // Steam shares the Deck and runs this game itself.
        window.Steam.DeckHidden = false;
        Show("game.exe", full: true, steam: true);
        Settle(() => Pad().Disposed && !host.Live.Active, "SDC and Steam both controlled one game.");
        // Steam Input is off for the game, so Steam supplies nothing.
        window.Steam.SteamInputOff = true;
        Show("game.exe", full: true, steam: true);
        Settle(() => pads.Count == 2, "No controller in a game with Steam Input turned off.");
        GamepadWorks("a game with Steam Input turned off");
        window.Steam.SteamInputOff = false;

        // One choice, PlayStation 5, has to work in every kind of game without another profile.
        window.Steam.DeckHidden = true;
        window.Drivers = new(true, false);
        window.Steam.Use([new(304930, "Unturned", "Unturned", true, PadSupport.None), new(730, "Shooter", "Shooter", true, PadSupport.None),
            new(105600, "Terraria", "Terraria", true, PadSupport.Full), new(1229490, "ULTRAKILL", "ULTRAKILL", true, PadSupport.Full, true, true)]);
        window.SwitchOutput(OutputKind.DualSense);
        void Game(uint app, string folder, string exe)
        {
            window.Steam.App = app;
            for (int i = 0; i < 2; i++) window.Enter(new(exe, 1, true, true, false, true, SteamFolder: folder));
            host.Apply(Now());
        }
        void Uses(OutputKind kind, string name)
        {
            Settle(() => Pad().Backend == kind.ToString() && !Pad().Disposed, name + " did not get " + kind + ".");
            GamepadWorks(name);
        }
        Game(1229490, "ULTRAKILL", "ULTRAKILL.exe"); Uses(OutputKind.DualSense, "a game that supports PS5");
        Game(105600, "Terraria", "Terraria.exe"); Uses(OutputKind.Xbox360, "an Xbox-only game");
        foreach (var (app, folder, action) in new[] { (304930u, "Unturned", ActionId.KeyF), (730u, "Shooter", ActionId.KeyR) })
        {
            Game(app, folder, folder + ".exe");
            Settle(() => Now().Profile.Output == OutputKind.KeyboardMouse, folder + " did not switch to keyboard and mouse.");
            input.Set(); Thread.Sleep(80); sent.Clear();
            var button = Now().Profile.Buttons.First(b => b.Value == action).Key;
            input.Set(button);
            Settle(() => sent.Any(f => !f.Keys.Equals(default)), "No key in " + folder + ".");
            input.Set(); Thread.Sleep(80);
        }
        Game(1229490, "ULTRAKILL", "ULTRAKILL.exe"); Uses(OutputKind.DualSense, "the PS5 game again");
        window.Steam.App = 0;
        window.Drivers = default;
        window.SwitchOutput(OutputKind.Xbox360);
        window.Steam.Open = window.Steam.DeckHidden = false;
        Console.WriteLine("With PS5 selected, games got PS5, Xbox or keyboard and mouse, whichever they support.");
        Console.WriteLine("Steam window, launcher, game, pop-up, browser, installer and Steam handoff all kept one working set of controls.");
    }

    private static void SteamSettingsFile()
    {
        string folder = Directory.CreateTempSubdirectory("sdc-steam-").FullName;
        try
        {
            string file = Path.Combine(folder, "config.vdf");
            // Names in other languages must survive byte for byte.
            byte[] before = Encoding.UTF8.GetBytes("\"InstallConfigStore\"\n{\n\t\"Name\"\t\t\"Spiel für José ゲーム\"\n}\n");
            File.WriteAllBytes(file, before);
            SteamClient.HideDeck(file, true);
            string hidden = File.ReadAllText(file);
            Require(SteamConfig.HidesDeck(hidden) && hidden.Contains("Spiel für José ゲーム"), "Steam setting was not saved.");
            Require(File.ReadAllBytes(file + ".sdc-backup").SequenceEqual(before) && !File.Exists(file + ".sdc-new"), "Missing backup.");
            SteamClient.HideDeck(file, false);
            Require(File.ReadAllBytes(file).SequenceEqual(before), "Undo did not restore the exact file.");
            File.WriteAllText(file, "damaged");
            try { SteamClient.HideDeck(file, true); Require(false, "Changed a damaged file."); }
            catch (InvalidDataException) { }
            Require(File.ReadAllText(file) == "damaged" && Directory.GetFiles(folder).Length == 2, "Touched a damaged file.");
        }
        finally { Directory.Delete(folder, true); }
        var screen = new Suite.Edges(-1280, 0, 0, 800);
        Require(Suite.Covers(new(-1280, 0, 0, 800), screen) && Suite.Covers(new(-1279, 1, -1, 799), screen) &&
            !Suite.Covers(new(-1280, 0, 0, 752), screen) && !Suite.Covers(new(-1280, 32, 0, 800), screen) &&
            !Suite.Covers(new(0, 0, 1280, 800), screen), "Fullscreen detection.");
        Require(!Suite.SecureDesktop() && Suite.Describe((uint)Environment.ProcessId) is { Elevated: false, GameLibrary: false },
            "Current process classification.");
        Console.WriteLine("Steam setting saved, backed up and undone on a sample file. Damaged files were left alone.");
    }
}
