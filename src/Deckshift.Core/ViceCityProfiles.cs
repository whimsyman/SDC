namespace Deckshift.Core;

public enum VicePreset { None, PS2, PS3, PcKeys, Definitive }

public static class ViceCityProfiles
{
    public static Profile Create(VicePreset preset)
    {
        var profile = preset switch
        {
            VicePreset.PS2 => new Profile { Name = "Vice City · PS2", Output = OutputKind.PlayStation2 },
            VicePreset.PS3 => new Profile { Name = "Vice City · PS3", Output = OutputKind.PlayStation3 },
            VicePreset.Definitive => new Profile { Name = "Vice City · Definitive", Output = OutputKind.Xbox360 },
            VicePreset.PcKeys => ClassicKeyboard(),
            _ => throw new ArgumentOutOfRangeException(nameof(preset))
        };
        profile.ViceCity = preset;
        profile.Games = preset == VicePreset.Definitive ? ["ViceCity.exe", "PlayGTAViceCity.exe"] : ["gta-vc.exe"];
        if (profile.ClassicPad)
        {
            // Keep a mouse and clicks for the original PC menus even in joypad mode.
            profile.RightPad.Mode = PadMode.Mouse;
            profile.Buttons[DeckButton.RightPadClick] = ActionId.PrimaryClick;
            profile.Buttons[DeckButton.LeftPadClick] = ActionId.SecondaryClick;
            profile.Buttons[DeckButton.L4] = ActionId.Escape;
            profile.Buttons[DeckButton.R4] = ActionId.Enter;
            profile.Buttons[DeckButton.L5] = ActionId.KeyV;
            profile.Buttons[DeckButton.R5] = ActionId.KeyC;
        }
        profile.Validate();
        return profile;
    }

    // Classic PC defaults. The game exposes no public vehicle state. Triangle changes both the
    // game's mode and this local layer. R5 can correct the layer after a failed entry or a cutscene.
    private static Profile ClassicKeyboard()
    {
        var p = Profile.Desktop(true);
        p.Name = "Vice City · PC keys";
        p.RightStick.Curve = Curve.Precise;
        p.RightStick.Sensitivity = 74;
        p.Buttons[DeckButton.A] = ActionId.Shift;
        p.Buttons[DeckButton.B] = ActionId.PrimaryClick;
        p.Buttons[DeckButton.X] = ActionId.Space;
        p.Buttons[DeckButton.Y] = ActionId.EnterVehicle;
        p.Buttons[DeckButton.View] = ActionId.KeyV;
        p.Buttons[DeckButton.Menu] = ActionId.Escape;
        p.Buttons[DeckButton.L1] = ActionId.Tab;
        p.Buttons[DeckButton.R1] = ActionId.SecondaryClick;
        p.Buttons[DeckButton.L2] = ActionId.ScrollUp;
        p.Buttons[DeckButton.R2] = ActionId.ScrollDown;
        p.Buttons[DeckButton.L3] = ActionId.KeyC;
        p.Buttons[DeckButton.R3] = ActionId.MiddleClick;
        p.Buttons[DeckButton.L4] = ActionId.Escape;
        p.Buttons[DeckButton.R4] = ActionId.Enter;
        p.Buttons[DeckButton.L5] = ActionId.KeyQ;
        p.Buttons[DeckButton.R5] = ActionId.ToggleDriving;
        p.Buttons[DeckButton.Steam] = ActionId.ShowController;
        p.Driving = new()
        {
            [DeckButton.A] = ActionId.KeyW, [DeckButton.X] = ActionId.KeyS,
            [DeckButton.L1] = ActionId.KeyR, [DeckButton.R1] = ActionId.Space,
            [DeckButton.L2] = ActionId.KeyQ, [DeckButton.R2] = ActionId.KeyE,
            [DeckButton.L3] = ActionId.Shift, [DeckButton.R3] = ActionId.NumPadPlus,
            [DeckButton.Up] = ActionId.NumPad9, [DeckButton.Down] = ActionId.NumPad6,
            [DeckButton.Left] = ActionId.NumPad4, [DeckButton.Right] = ActionId.NumPad5
        };
        return p;
    }
}
