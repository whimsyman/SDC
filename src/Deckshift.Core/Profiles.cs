using System.Numerics;
using System.Text.Json.Serialization;

namespace Deckshift.Core;

public enum OutputKind { Xbox360, DualShock4, DualSense, KeyboardMouse, SteamInput, PlayStation2, PlayStation3, XboxOne }
public enum PadMode { Automatic, Mouse, Scroll, DPad, LeftStick, RightStick, Touchpad, Off }
public enum StickMode { LeftStick, RightStick, Mouse, Wasd, Arrows, DPad, Off }
public enum Curve { Linear, Precise, Quick, Cubic, Gentle }
public enum GyroMode { Off, Mouse, RightStick }
public enum GyroGate { Always, LeftTrigger, RightTrigger, RightTouch, LeftBumper, L4, R4 }
public enum GyroAxis { Yaw, Roll, Blended }
public enum ActionId
{
    None, A, B, X, Y, Up, Right, Down, Left, L1, R1, L2, R2, L3, R3, View, Menu, Guide, PadClick, Mic,
    PrimaryClick, SecondaryClick, MiddleClick, Mouse4, Mouse5, ScrollUp, ScrollDown,
    Overlay, Keyboard, SwitchProfile, GameBar, ShowController, Screenshot, EnterVehicle, ToggleDriving, Precision,
    Backspace = 0x108, Tab = 0x109, Enter = 0x10D, Shift = 0x110, Ctrl, Alt,
    Escape = 0x11B, Space = 0x120, PageUp, PageDown, End, Home, ArrowLeft, ArrowUp, ArrowRight, ArrowDown,
    Insert = 0x12D, Delete, Key0 = 0x130, Key1, Key2, Key3, Key4, Key5, Key6, Key7, Key8, Key9,
    KeyA = 0x141, KeyB, KeyC, KeyD, KeyE, KeyF, KeyG, KeyH, KeyI, KeyJ, KeyK, KeyL, KeyM, KeyN, KeyO,
    KeyP, KeyQ, KeyR, KeyS, KeyT, KeyU, KeyV, KeyW, KeyX, KeyY, KeyZ,
    Windows = 0x15B, NumPad4 = 0x164, NumPad5, NumPad6, NumPad9 = 0x169, NumPadPlus = 0x16B,
    F1 = 0x170, F2, F3, F4, F5, F6, F7, F8, F9, F10, F11, F12,
    Mute = 0x1AD, VolumeDown, VolumeUp, NextTrack, PreviousTrack, StopMedia, PlayPause
}

public sealed class StickSettings
{
    public StickMode Mode { get; set; }
    public int Deadzone { get; set; } = 10;
    public int Outer { get; set; } = 98;
    public int AntiDeadzone { get; set; }
    public int Sensitivity { get; set; } = 100;
    public Curve Curve { get; set; }
    public bool InvertX { get; set; }
    public bool InvertY { get; set; }
    public static StickSettings Game(StickMode mode) => new()
    {
        Mode = mode, Curve = Curve.Gentle, Deadzone = mode == StickMode.RightStick ? 14 : 12
    };

    internal bool IsOriginalDefault(StickMode mode) => Mode == mode && Curve == Curve.Linear &&
        Deadzone == 10 && Outer == 98 && AntiDeadzone == 0 && Sensitivity == 100 && !InvertX && !InvertY;
    public void Validate()
    {
        Deadzone = Math.Clamp(Deadzone, 0, 45);
        Outer = Math.Clamp(Outer, 50, 100);
        AntiDeadzone = Math.Clamp(AntiDeadzone, 0, 40);
        Sensitivity = Math.Clamp(Sensitivity, 10, 200);
    }
}

public sealed class TriggerSettings
{
    public int Start { get; set; } = 3;
    public int End { get; set; } = 98;
    public int Press { get; set; } = 20;
    public bool HairTrigger { get; set; }
    public void Validate()
    {
        Start = Math.Clamp(Start, 0, 45);
        End = Math.Clamp(End, 50, 100);
        Press = Math.Clamp(Press, 1, 100);
    }
}

public sealed class PadSettings
{
    public PadMode Mode { get; set; }
    public int Sensitivity { get; set; } = 100;
    public int ClickPressure { get; set; } // 0 = use the controller's click bit
    public bool InvertY { get; set; }
    public void Validate()
    {
        ClickPressure = Math.Clamp(ClickPressure, 0, 100);
        Sensitivity = Math.Clamp(Sensitivity, 10, 300);
    }
}

public sealed class MotionSettings
{
    public GyroMode Mode { get; set; }
    public GyroGate Gate { get; set; } = GyroGate.LeftTrigger;
    public GyroAxis Axis { get; set; } = GyroAxis.Yaw;
    public int Sensitivity { get; set; } = 100;
    public int Smoothing { get; set; } = 25;
    public int Threshold { get; set; } = 6; // tenths of a degree per second
    public bool InvertX { get; set; }
    public bool InvertY { get; set; }
    public bool NativeMotion { get; set; } = true;
    public void Validate()
    {
        Sensitivity = Math.Clamp(Sensitivity, 5, 400);
        Smoothing = Math.Clamp(Smoothing, 0, 95);
        Threshold = Math.Clamp(Threshold, 0, 50);
    }
}

public sealed class Profile
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "Standard";
    public List<string> Games { get; set; } = [];
    public OutputKind Output { get; set; } = OutputKind.Xbox360;
    public VicePreset ViceCity { get; set; }
    public Dictionary<DeckButton, ActionId> Driving { get; set; } = [];
    public Dictionary<DeckButton, ActionId> Buttons { get; set; } = DefaultButtons();
    public StickSettings LeftStick { get; set; } = StickSettings.Game(StickMode.LeftStick);
    public StickSettings RightStick { get; set; } = StickSettings.Game(StickMode.RightStick);
    public int DpadReleaseMs { get; set; } = 20;
    public int ButtonReleaseMs { get; set; } = 12;
    public bool FourWayDpad { get; set; }
    public bool GuardPadTouches { get; set; } = true;
    public TriggerSettings LeftTrigger { get; set; } = new();
    public TriggerSettings RightTrigger { get; set; } = new();
    public PadSettings LeftPad { get; set; } = new();
    public PadSettings RightPad { get; set; } = new();
    public MotionSettings Motion { get; set; } = new();
    public int Rumble { get; set; } = 80;
    public HapticSettings Haptics { get; set; } = new();
    public PointerSettings? PointerOverride { get; set; }
    public bool SteamShortcuts { get; set; } = true;
    public bool TapFeedback { get; set; } = true;

    [JsonIgnore] public bool ClassicPad => Output is OutputKind.PlayStation2 or OutputKind.PlayStation3;
    [JsonIgnore] public bool Touchpad => Output is OutputKind.DualShock4 or OutputKind.DualSense;
    [JsonIgnore] public bool PlayStation => Touchpad || ClassicPad;
    [JsonIgnore] public bool Xbox => Output is OutputKind.Xbox360 or OutputKind.XboxOne;
    [JsonIgnore] public bool Virtual => Xbox || PlayStation;
    [JsonIgnore] public bool DesktopLayout => Output == OutputKind.KeyboardMouse && LeftStick.Mode == StickMode.Arrows;
    [JsonIgnore] public bool ViceKeys => ViceCity == VicePreset.PcKeys && Output == OutputKind.KeyboardMouse;

    public PadMode EffectivePad(bool left)
    {
        var configured = (left ? LeftPad : RightPad).Mode;
        if (configured != PadMode.Automatic) return configured;
        if (Touchpad) return PadMode.Touchpad;
        if (Output == OutputKind.KeyboardMouse) return left ? PadMode.Scroll : PadMode.Mouse;
        if (GuardPadTouches) return PadMode.Off;
        return left ? PadMode.DPad : PadMode.RightStick;
    }

    // For launchers and windowed games. Every gamepad binding stays as it is, except that an
    // unused right pad moves the pointer and its default click selects.
    public Profile WithTrackpadMouse()
    {
        if (!Virtual || RightPad.Mode != PadMode.Automatic || EffectivePad(false) != PadMode.Off) return this;
        var copy = SettingsFile.Clone(this);
        copy.RightPad.Mode = PadMode.Mouse;
        if (Buttons.GetValueOrDefault(DeckButton.RightPadClick) == ActionId.PadClick)
            copy.Buttons[DeckButton.RightPadClick] = ActionId.PrimaryClick;
        return copy;
    }

    public ActionId Binding(DeckButton button, bool driving = false)
    {
        if (driving && ViceKeys && Driving.TryGetValue(button, out var vehicle)) return vehicle;
        var action = Buttons.GetValueOrDefault(button);
        if (action == ActionId.PadClick && !Touchpad)
            return button == DeckButton.LeftPadClick ? ActionId.L3 : ActionId.R3;
        return action;
    }

    public static Dictionary<DeckButton, ActionId> DefaultButtons() => new()
    {
        [DeckButton.A] = ActionId.A, [DeckButton.B] = ActionId.B,
        [DeckButton.X] = ActionId.X, [DeckButton.Y] = ActionId.Y,
        [DeckButton.Up] = ActionId.Up, [DeckButton.Down] = ActionId.Down,
        [DeckButton.Left] = ActionId.Left, [DeckButton.Right] = ActionId.Right,
        [DeckButton.L1] = ActionId.L1, [DeckButton.R1] = ActionId.R1,
        [DeckButton.L2] = ActionId.L2, [DeckButton.R2] = ActionId.R2,
        [DeckButton.L3] = ActionId.L3, [DeckButton.R3] = ActionId.R3,
        [DeckButton.L4] = ActionId.X, [DeckButton.R4] = ActionId.A,
        [DeckButton.L5] = ActionId.Y, [DeckButton.R5] = ActionId.B,
        [DeckButton.View] = ActionId.View, [DeckButton.Menu] = ActionId.Menu,
        [DeckButton.Steam] = ActionId.Guide, [DeckButton.QuickAccess] = ActionId.Overlay,
        [DeckButton.LeftPadClick] = ActionId.PadClick, [DeckButton.RightPadClick] = ActionId.PadClick,
        [DeckButton.LeftPadTouch] = ActionId.None, [DeckButton.RightPadTouch] = ActionId.None,
        [DeckButton.LeftStickTouch] = ActionId.None, [DeckButton.RightStickTouch] = ActionId.None
    };

    public static Profile Desktop(bool shooter = false)
    {
        var profile = new Profile { Name = shooter ? "WASD & mouse" : "Desktop", Output = OutputKind.KeyboardMouse };
        profile.LeftStick = new() { Mode = shooter ? StickMode.Wasd : StickMode.Arrows };
        profile.RightStick = new() { Mode = StickMode.Mouse };
        profile.Buttons = new()
        {
            [DeckButton.A] = shooter ? ActionId.Space : ActionId.Enter,
            [DeckButton.B] = shooter ? ActionId.Ctrl : ActionId.Escape,
            [DeckButton.X] = shooter ? ActionId.KeyR : ActionId.Keyboard,
            [DeckButton.Y] = shooter ? ActionId.KeyE : ActionId.Tab,
            [DeckButton.Up] = ActionId.ArrowUp, [DeckButton.Down] = ActionId.ArrowDown,
            [DeckButton.Left] = ActionId.ArrowLeft, [DeckButton.Right] = ActionId.ArrowRight,
            [DeckButton.L1] = shooter ? ActionId.KeyQ : ActionId.PageUp,
            [DeckButton.R1] = shooter ? ActionId.KeyF : ActionId.PageDown,
            [DeckButton.R2] = ActionId.PrimaryClick, [DeckButton.L2] = ActionId.SecondaryClick,
            [DeckButton.L3] = ActionId.Shift, [DeckButton.R3] = ActionId.MiddleClick,
            [DeckButton.L4] = ActionId.Shift, [DeckButton.R4] = ActionId.Space,
            [DeckButton.L5] = ActionId.Ctrl, [DeckButton.R5] = ActionId.Backspace,
            [DeckButton.View] = ActionId.Tab, [DeckButton.Menu] = ActionId.Escape,
            [DeckButton.Steam] = ActionId.Windows, [DeckButton.QuickAccess] = ActionId.Overlay,
            [DeckButton.LeftPadClick] = ActionId.SecondaryClick, [DeckButton.RightPadClick] = ActionId.PrimaryClick
        };
        return profile;
    }

    public static List<Profile> Presets() =>
    [
        new(), new() { Name = "Gyro aim", Motion = new() { Mode = GyroMode.RightStick } },
        Desktop(), Desktop(true), new() { Name = "Steam Input", Output = OutputKind.SteamInput }
    ];

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Name) || Name.Length > 40 || Name.Any(char.IsControl))
            throw new InvalidDataException("Choose a profile name between 1 and 40 characters.");
        if (Buttons == null || LeftStick == null || RightStick == null || LeftTrigger == null ||
            RightTrigger == null || LeftPad == null || RightPad == null || Motion == null || Games == null ||
            !Enum.IsDefined(Output) || !Enum.IsDefined(ViceCity) || Driving == null ||
            Driving.Any(b => b.Key == DeckButton.None || !Enum.IsDefined(b.Key) || !Enum.IsDefined(b.Value)) ||
            !Enum.IsDefined(LeftStick.Mode) || !Enum.IsDefined(RightStick.Mode) ||
            !Enum.IsDefined(LeftStick.Curve) || !Enum.IsDefined(RightStick.Curve) ||
            !Enum.IsDefined(LeftPad.Mode) || !Enum.IsDefined(RightPad.Mode) || !Enum.IsDefined(Motion.Mode) ||
            !Enum.IsDefined(Motion.Gate) || !Enum.IsDefined(Motion.Axis) ||
            Buttons.Any(b => b.Key == DeckButton.None || !Enum.IsDefined(b.Key) || !Enum.IsDefined(b.Value)))
            throw new InvalidDataException("This profile contains missing or unknown controls.");
        if (Games.Count > 256 || Games.Any(g => string.IsNullOrWhiteSpace(g) || g.Length > 260 ||
            !g.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || g.Length<5 ||
            g.IndexOfAny(['\\', '/', ':', '*', '?']) >= 0 || g.Any(char.IsControl)))
            throw new InvalidDataException("Use executable names only for game links.");
        LeftStick.Validate(); RightStick.Validate();
        DpadReleaseMs = Math.Clamp(DpadReleaseMs, 0, 60);
        ButtonReleaseMs = Math.Clamp(ButtonReleaseMs, 0, 40);
        LeftTrigger.Validate(); RightTrigger.Validate();
        LeftPad.Validate(); RightPad.Validate(); Motion.Validate();
        Rumble = Math.Clamp(Rumble, 0, 100);
        Haptics ??= new();
        Haptics.Validate();
        PointerOverride?.Validate();
    }
}

public sealed class AppSettings
{
    public PointerSettings Pointer { get; set; } = new();
    public InputSource Source { get; set; } = new();
    public Calibration ExternalZero { get; set; } = new();
    public List<Profile> Profiles { get; set; } = Profile.Presets();
    public Guid SelectedId { get; set; }
    public bool LinkGames { get; set; } = true;
    public bool AutoController { get; set; } = true;
    public bool DesktopOnShell { get; set; } = true;
    public bool NativeDesktop { get; set; } = true;
    public bool SteamMenus { get; set; } = true;
    public bool SteamGames { get; set; } = true;
    public int InputRevision { get; set; }
    public bool YieldToSteam { get; set; }
    public bool CloseToTray { get; set; } = true;
    public bool Paused { get; set; }
    public bool NotifyChanges { get; set; }
    public Calibration Zero { get; set; } = new();
    [JsonIgnore] public Calibration ActiveZero => Source.External ? ExternalZero : Zero;
    [JsonIgnore] public Profile Selected => Profiles.Find(p => p.Id == SelectedId) ?? Profiles[0];

    public void Validate()
    {
        if (Profiles == null || Profiles.Count is < 1 or > 128 || Profiles.Any(p => p == null) ||
            Profiles.Select(p => p.Id).Distinct().Count() != Profiles.Count)
            throw new InvalidDataException("Invalid profile list.");
        foreach (var profile in Profiles) profile.Validate();
        // Upgrade the factory stick response once. Retain any non-default tuning,
        // including profiles explicitly changed back to linear after this migration.
        if (InputRevision < 1)
        {
            // The temporary 1.2.2 Xbox patch persisted this unused field as false.
            NativeDesktop = true;
            foreach (var p in Profiles.Where(p => p.Virtual))
            {
                if (p.LeftStick.IsOriginalDefault(StickMode.LeftStick)) p.LeftStick = StickSettings.Game(StickMode.LeftStick);
                if (p.RightStick.IsOriginalDefault(StickMode.RightStick)) p.RightStick = StickSettings.Game(StickMode.RightStick);
            }
            InputRevision = 1;
        }
        SelectedId = Selected.Id;
        if (Zero == null || !Zero.Valid) Zero = new();
        if (ExternalZero == null || !ExternalZero.Valid) ExternalZero = new();
        Source ??= new();
        Source.Validate();
        Pointer ??= new();
        Pointer.Validate();
    }

    public Profile ForGame(string? foreground)
    {
        if (LinkGames && !string.IsNullOrEmpty(foreground))
            foreach (var profile in Profiles)
                if (profile.Games.Contains(foreground, StringComparer.OrdinalIgnoreCase)) return profile;
        return Selected;
    }
}

public sealed record Calibration(float LeftX = 0, float LeftY = 0, float RightX = 0, float RightY = 0,
    float GyroX = 0, float GyroY = 0, float GyroZ = 0)
{
    [JsonIgnore] public bool Valid => new Vector2(LeftX, LeftY).Length() < .25f &&
        new Vector2(RightX, RightY).Length() < .25f && new Vector3(GyroX, GyroY, GyroZ).Length() < 12;
    public DeckState Apply(in DeckState frame) => frame with
    {
        LeftStick = frame.LeftStick - new Vector2(LeftX, LeftY),
        RightStick = frame.RightStick - new Vector2(RightX, RightY),
        Gyro = frame.Gyro - new Vector3(GyroX, GyroY, GyroZ)
    };
}
