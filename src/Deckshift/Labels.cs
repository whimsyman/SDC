using System.Text.RegularExpressions;

namespace Deckshift;

internal static class Labels
{
    public static string Describe<T>(T value) => value switch
    {
        OutputKind.Xbox360 => "Xbox 360", OutputKind.XboxOne => "Xbox One",
        OutputKind.DualShock4 => "PS4 · DualShock 4",
        OutputKind.PlayStation2 => "PS2 · DirectInput", OutputKind.PlayStation3 => "PS3 · DirectInput",
        OutputKind.DualSense => "PS5 · DualSense", OutputKind.SteamInput => "Steam Input",
        OutputKind.KeyboardMouse => "Keyboard & mouse",
        DeckButton.QuickAccess => "Quick Access", DeckButton.Up => "D-pad up", DeckButton.Down => "D-pad down",
        DeckButton.Left => "D-pad left", DeckButton.Right => "D-pad right",
        DeckButton.LeftPadClick => "Left pad click", DeckButton.RightPadClick => "Right pad click",
        DeckButton.LeftPadTouch => "Left pad touch", DeckButton.RightPadTouch => "Right pad touch",
        DeckButton.LeftStickTouch => "Left stick touch", DeckButton.RightStickTouch => "Right stick touch",
        StickMode.LeftStick or PadMode.LeftStick => "Left stick", StickMode.RightStick or PadMode.RightStick => "Right stick",
        PadMode.DPad or StickMode.DPad => "D-pad", StickMode.Wasd => "WASD", StickMode.Arrows => "Arrow keys",
        PadMode.Touchpad => "PS touchpad", GyroMode.RightStick => "Right stick",
        GyroGate.LeftTrigger => "Hold L2", GyroGate.RightTrigger => "Hold R2",
        GyroGate.RightTouch => "Right stick or pad touch", GyroGate.LeftBumper => "Hold L1",
        GyroGate.L4 => "Hold L4", GyroGate.R4 => "Hold R4",
        _ => value?.ToString() ?? ""
    };

    public static string ActionName(ActionId action, Profile profile, bool category = false)
    {
        var name = action switch
        {
            ActionId.None => "Unassigned", ActionId.Overlay => "Quick settings", ActionId.Keyboard => "On-screen keyboard",
            ActionId.GameBar => "Xbox Game Bar", ActionId.ShowController => "Open SDC",
            ActionId.EnterVehicle => "Enter / exit car (F)", ActionId.ToggleDriving => "Switch driving mode",
            ActionId.Precision => "Hold for precision",
            ActionId.SwitchProfile => "Next profile", ActionId.PadClick => "Touchpad click",
            ActionId.Mic => "Mic button", ActionId.PrimaryClick => "Left click", ActionId.SecondaryClick => "Right click",
            ActionId.MiddleClick => "Middle click", ActionId.ScrollUp => "Scroll up", ActionId.ScrollDown => "Scroll down",
            ActionId.Up => "D-pad up", ActionId.Down => "D-pad down", ActionId.Left => "D-pad left", ActionId.Right => "D-pad right",
            ActionId.A => profile.PlayStation ? "Cross" : "A", ActionId.B => profile.PlayStation ? "Circle" : "B",
            ActionId.X => profile.PlayStation ? "Square" : "X", ActionId.Y => profile.PlayStation ? "Triangle" : "Y",
            ActionId.L1 => profile.PlayStation ? "L1" : "LB", ActionId.R1 => profile.PlayStation ? "R1" : "RB",
            ActionId.L2 => profile.PlayStation ? "L2" : "LT", ActionId.R2 => profile.PlayStation ? "R2" : "RT",
            ActionId.Guide => profile.Output == OutputKind.PlayStation2 ? "Analog" : profile.PlayStation ? "PS button" : "Xbox Guide",
            ActionId.Menu => profile.Touchpad ? "Options" : "Start",
            ActionId.View => profile.ClassicPad ? "Select" : profile.Touchpad ? profile.Output == OutputKind.DualSense ? "Create" : "Share" : "Back",
            _ => Regex.Replace(action.ToString(), "(?<=[a-z])(?=[A-Z0-9])", " ")
        };
        if (!category) return name;
        return action switch
        {
            ActionId.None => name, <= ActionId.Mic => "Gamepad  ·  " + name,
            <= ActionId.ScrollDown or ActionId.Precision => "Mouse  ·  " + name, < ActionId.Backspace => "Shortcut  ·  " + name,
            _ => "Keyboard  ·  " + name
        };
    }
}
