namespace Deckshift.Core;

public enum InputRoute { Sdc, NativeDesktop, SteamMenu, SteamGame, SteamAlways, SteamProfile }

public static class InputRouting
{
    public static bool SteamInterface(string? exe) => exe?.ToLowerInvariant() is
        "steam.exe" or "steamwebhelper.exe" or "gameoverlayui.exe" or "gameoverlayui64.exe";

    public static bool BlackOpsII(string? exe) => exe?.ToLowerInvariant() is "t6sp.exe" or "t6mp.exe" or "t6zm.exe";

    public static bool SteamLibrary(ReadOnlySpan<char> image) =>
        image.Contains(@"\steamapps\common\", StringComparison.OrdinalIgnoreCase) ||
        image.Contains("/steamapps/common/", StringComparison.OrdinalIgnoreCase);

    // Steam's emulated pad can be visible only inside the game. A global XInput
    // device count cannot establish ownership. Explicit per-game links win.
    public static InputRoute Choose(AppSettings settings, Profile profile, bool steamOpen, bool shell,
        bool steamMenu, bool steamGame, bool linked, bool local)
    {
        if (profile.Output == OutputKind.SteamInput) return InputRoute.SteamProfile;
        if (settings.YieldToSteam && steamOpen) return InputRoute.SteamAlways;
        if (local || settings.Source.External) return InputRoute.Sdc;
        if (steamOpen && steamMenu && settings.SteamMenus) return InputRoute.SteamMenu;
        if (steamOpen && steamGame && settings.SteamGames && !linked && profile.Virtual)
            return InputRoute.SteamGame;
        if (shell && settings.DesktopOnShell && settings.NativeDesktop && (profile.Virtual || profile.ViceKeys))
            return InputRoute.NativeDesktop;
        return InputRoute.Sdc;
    }

    public static bool Steam(this InputRoute route) => route is InputRoute.SteamMenu or InputRoute.SteamGame
        or InputRoute.SteamAlways or InputRoute.SteamProfile;
}
