namespace Deckshift.Core;

public enum InputRoute { Sdc, NativeDesktop, SteamMenu, SteamGame, SteamAlways, SteamProfile }

// What the window in front needs. Mixed keeps the gamepad and adds a trackpad mouse.
public enum Surface { Desktop, Mixed, Game }

public readonly record struct ForegroundApp(string Name, uint Id = 0, bool SteamLibrary = false, bool GameLibrary = false,
    bool KnownGame = false, bool Fullscreen = false, bool Elevated = false, string SteamFolder = "", bool PlayStationFiles = false);

public readonly record struct RouteContext
{
    public bool SteamOpen { get; init; }
    // Steam is set to ignore the Deck, so it cannot supply a controller or a second set of inputs.
    public bool DeckHidden { get; init; }
    // Steam Input is turned off for the running game. Steam will not supply a controller there.
    public bool SteamInputOff { get; init; }
    public bool SteamMenu { get; init; }
    public bool SteamGame { get; init; }
    public bool Desktop { get; init; }
    // Windows ignores simulated input here, but still accepts the Deck's own mouse.
    public bool Protected { get; init; }
    public bool Linked { get; init; }
    public bool Local { get; init; }
    // The input tester has to read the Deck itself.
    public bool Testing { get; init; }
}

public static class InputRouting
{
    public static bool SteamInterface(string? exe) => exe?.ToLowerInvariant() is
        "steam.exe" or "steamwebhelper.exe" or "gameoverlayui.exe" or "gameoverlayui64.exe";

    public static bool BlackOpsII(string? exe) => exe?.ToLowerInvariant() is "t6sp.exe" or "t6mp.exe" or "t6zm.exe";

    public static bool WindowsShell(string? exe) => exe?.ToLowerInvariant() is
        "explorer.exe" or "shellexperiencehost.exe" or "startmenuexperiencehost.exe" or "searchhost.exe"
        or "searchapp.exe" or "systemsettings.exe" or "taskmgr.exe" or "control.exe" or "textinputhost.exe"
        or "widgets.exe" or "shellhost.exe" or "applicationframehost.exe" or "lockapp.exe" or "snippingtool.exe"
        or "screenclippinghost.exe";

    // These sit on top of a game or app for a moment. The controls underneath should not change.
    public static bool Overlay(string? exe) => exe?.ToLowerInvariant() is
        "gameoverlayui.exe" or "gameoverlayui64.exe" or "gamebar.exe" or "gamebarftserver.exe" or "osk.exe"
        or "textinputhost.exe" or "nvidia overlay.exe" or "nvidia share.exe";

    private static bool Browser(string exe) => exe.ToLowerInvariant() is
        "chrome.exe" or "msedge.exe" or "firefox.exe" or "brave.exe" or "opera.exe" or "vivaldi.exe" or "librewolf.exe"
        or "zen.exe" or "arc.exe";

    // Desktop programs which often fill the screen or come from a game store.
    private static bool DesktopProgram(string exe) => exe.ToLowerInvariant() is
        "vlc.exe" or "mpv.exe" or "mpc-hc64.exe" or "mpc-be64.exe" or "wmplayer.exe" or "microsoft.media.player.exe"
        or "video.ui.exe" or "photos.exe" or "microsoft.photos.exe" or "powerpnt.exe" or "discord.exe" or "spotify.exe"
        or "wallpaper32.exe" or "wallpaper64.exe" or "obs64.exe" or "epicgameslauncher.exe" or "riotclientux.exe"
        or "riot client.exe" or "galaxyclient.exe" or "eadesktop.exe" or "ubisoftconnect.exe" or "battle.net.exe"
        or "xboxpcapp.exe" or "robloxstudiobeta.exe";

    public static bool SteamLibrary(ReadOnlySpan<char> image) =>
        image.Contains(@"\steamapps\common\", StringComparison.OrdinalIgnoreCase) ||
        image.Contains("/steamapps/common/", StringComparison.OrdinalIgnoreCase);

    // The game's own folder inside a Steam library.
    public static string SteamFolder(ReadOnlySpan<char> image)
    {
        const string library = @"\steamapps\common\";
        int start = image.IndexOf(library, StringComparison.OrdinalIgnoreCase);
        if (start < 0) return "";
        var rest = image[(start + library.Length)..];
        int end = rest.IndexOf('\\');
        return end < 0 ? "" : rest[..end].ToString();
    }

    public static bool GameLibrary(ReadOnlySpan<char> image)
    {
        if (image.Contains(@"\Epic Games\Launcher\", StringComparison.OrdinalIgnoreCase)) return false;
        foreach (var folder in (ReadOnlySpan<string>)[@"\Epic Games\", @"\GOG Games\", @"\GOG Galaxy\Games\", @"\XboxGames\",
            @"\EA Games\", @"\Origin Games\", @"\Ubisoft Game Launcher\games\"])
            if (image.Contains(folder, StringComparison.OrdinalIgnoreCase)) return true;
        return SteamLibrary(image);
    }

    // Fullscreen is the best sign of a game SDC has no link or library folder for.
    // Launchers and settings windows of known games still need a pointer.
    public static Surface SurfaceOf(in ForegroundApp app, bool linked)
    {
        if (WindowsShell(app.Name)) return Surface.Desktop;
        if (linked || BlackOpsII(app.Name)) return Surface.Game;
        if (SteamInterface(app.Name)) return app.Fullscreen ? Surface.Game : Surface.Desktop;
        if (Browser(app.Name)) return app.Fullscreen ? Surface.Mixed : Surface.Desktop;
        if (DesktopProgram(app.Name)) return Surface.Desktop;
        if (app.Fullscreen) return Surface.Game;
        return app.SteamLibrary || app.GameLibrary || app.KnownGame ? Surface.Mixed : Surface.Desktop;
    }

    // Exactly one app should own the Deck. Two gives double presses, none gives a game without a controller.
    // Explicit per-game links win.
    public static InputRoute Choose(AppSettings settings, Profile profile, in RouteContext now)
    {
        if (profile.Output == OutputKind.SteamInput) return InputRoute.SteamProfile;
        if (settings.YieldToSteam && now.SteamOpen) return InputRoute.SteamAlways;
        if (settings.Source.External) return InputRoute.Sdc;
        if (now.Protected) return InputRoute.NativeDesktop;
        bool deckMouse = settings.DesktopOnShell && settings.NativeDesktop && (profile.Virtual || profile.ViceKeys);
        // SDC's own window uses the same mouse as every other app.
        if (now.Local) return deckMouse && !now.Testing ? InputRoute.NativeDesktop : InputRoute.Sdc;
        if (now.SteamOpen && !now.DeckHidden && !now.SteamInputOff)
        {
            if (now.SteamMenu && settings.SteamMenus) return InputRoute.SteamMenu;
            if (now.SteamGame && settings.SteamGames && !now.Linked && profile.Virtual) return InputRoute.SteamGame;
        }
        return now.Desktop && deckMouse ? InputRoute.NativeDesktop : InputRoute.Sdc;
    }

    public static bool Steam(this InputRoute route) => route is InputRoute.SteamMenu or InputRoute.SteamGame
        or InputRoute.SteamAlways or InputRoute.SteamProfile;
}
