using Deckshift.Windows;

namespace Deckshift;

internal sealed partial class ControllerWindow
{
    private bool _steamBusy;

    // Steam sees the Deck, so SDC steps aside for its menus and games instead of doubling every press.
    private bool SharedWithSteam => _steam.Open && !_steam.DeckHidden && !_config.Source.External && !_config.YieldToSteam;

    internal void SteamAccessDialog()
    {
        bool hidden = _steam.DeckHidden;
        string state = !SteamClient.Installed ? "Steam not found" : hidden ? "Ignored by Steam" : "Shared with Steam";
        var change = Btn(_steamBusy ? "Restarting Steam…" : hidden ? "Let Steam use the Deck" : "Use SDC everywhere",
            () => AskSteamAccess(!hidden), hidden ? "out" : "game", !hidden);
        change.IsEnabled = !_steamBusy && SteamClient.Installed && !_preview;
        Sheet("Steam and the Deck", Stack(
            Setting("Built-in controls", hidden ? "Only SDC reads the sticks, pads and buttons." : "Steam and SDC can both read the sticks, pads and buttons.",
                Badge(state, hidden ? "Mint" : "Gold")),
            Divider(16),
            Note(hidden
                ? "Steam and its games see SDC’s virtual controller. Your SDC layout stays the same in every game, and Steam can’t add its own binds to the Deck."
                : "While both apps can read the Deck, SDC steps aside in Steam’s menus and in games which use Steam Input. Those games follow Steam’s layout instead of yours.", 14),
            Note(hidden
                ? "Choose this before using the Steam Input profile, Prefer Steam or a Steam community layout."
                : "SDC can add the Deck to Steam’s own list of hidden controllers. Steam then ignores the built-in controls and sees SDC’s virtual controller. Steam keeps running normally.", 14).MarginOf(0, 12),
            Note("SDC closes Steam, changes this one setting, keeps a backup of the file and opens Steam again. Close your game first. You can switch back here at any time.", 14).MarginOf(0, 12),
            Row(change, Btn("Steam help", SteamHelp, "info", ghost: true).MarginOf(8)).MarginOf(0, 18)), 556);
    }

    private void AskSteamAccess(bool hide) => Confirm(hide ? "Use SDC everywhere?" : "Let Steam use the Deck?",
        hide ? "Steam will close and open again. It will ignore the Deck’s built-in controls until you change this back."
            : "Steam will close and open again. SDC steps aside in Steam’s menus and in games which use Steam Input.",
        "Restart Steam", () => SetSteamAccess(hide));

    private async void SetSteamAccess(bool hide)
    {
        if (_steamBusy || _preview || _stopped) return;
        _steamBusy = true;
        try
        {
            Toast("Restarting Steam…");
            await _steam.HideDeckAsync(hide);
            if (_stopped) return;
            if (hide && _config.YieldToSteam) SetOwner(Ownership.Automatic);
            ApplyPlan();
            Toast(_steam.DeckHidden != hide ? "Steam didn’t keep the change. Try again after it has started." :
                hide ? "Done. SDC now runs the Deck in Steam games too." : "Done. Steam can use the Deck again.");
        }
        catch (Exception ex)
        {
            Suite.Log("Steam setting. " + ex.Message);
            if (!_stopped) Toast(ex.Message, true);
        }
        finally
        {
            _steamBusy = false;
            if (!_stopped && !DialogOpen) RefreshPage();
        }
    }
}
