using Ellipse = System.Windows.Shapes.Ellipse;
using Deckshift.Controls;
using Deckshift.Windows;

namespace Deckshift;

internal sealed partial class ControllerWindow
{
    private bool _showHaptics;
    internal void ShowFeel(bool haptics)
    {
        _showHaptics = haptics;
        Navigate("feel");
    }

    private FrameworkElement Feel()
    {
        var tabs = Segments(new[] { (false, "Pointer"), (true, "Haptics") }, _showHaptics, ShowFeel, 36);
        tabs.Width = 260;
        Header(Head("Mouse & haptics", 29), tabs);
        return _showHaptics ? HapticsPage() : PointerPage();
    }

    private static FrameworkElement Section(string label, string icon, UIElement? right = null) =>
        Sides(Head(label, 17), right, Ui.Icon(icon, 19, Accent).MarginOf(0, 0, 10));

    private static DockPanel Option(string title, string? hint, bool value, Action<bool> change) =>
        Setting(title, hint, Switch(title, value, change));

    private FrameworkElement PointerPage()
    {
        var mouse = Profile.PointerOverride ?? _config.Pointer;
        var preview = new PointerPreview(mouse) { Height = 106, IsHitTestVisible = false }.Named("Example of filtered mouse travel");
        var status = Text("", 13, Mid);
        var names = new[] { (PointerPreset.Steady, "Steady"), (PointerPreset.Balanced, "Balanced"), (PointerPreset.Fast, "Fast") };
        var presets = new ContentControl();
        int Current()
        {
            foreach (var (id, _) in names)
            {
                var v = PointerSettings.Preset(id);
                if (mouse.PadSpeed == v.PadSpeed && mouse.StickSpeed == v.StickSpeed && mouse.ScrollSpeed == v.ScrollSpeed &&
                    mouse.StickCenter == v.StickCenter && mouse.Stability == v.Stability && mouse.Smoothing == v.Smoothing &&
                    mouse.Acceleration == v.Acceleration)
                    return (int)id;
            }
            return -1;
        }
        // Every setting on this page belongs to SDC's mouse. Changing one makes it the mouse everywhere.
        var owner = new ContentControl();
        var ownerHint = Note("", 14);
        bool Original() => _config.NativeDesktop && _config.DesktopOnShell && (Profile.Virtual || Profile.ViceKeys);
        void ShowOwner()
        {
            owner.Content = Segments(new[] { (false, "SDC mouse"), (true, "Deck’s own mouse") }, Original(), original =>
            {
                _config.NativeDesktop = original;
                if (!original) _config.DesktopOnShell = true;
                Changed(true);
            }, 40);
            ownerHint.Text = Original()
                ? "The Deck moves the mouse by itself in every window, with its built-in speed and ticks. Change any setting below to switch to SDC’s mouse."
                : "SDC moves the mouse in every window, open or minimized, with the speed, acceleration and ticks you set here. Windows running as administrator still use the Deck’s own mouse.";
        }
        void Tune()
        {
            if (Original())
            {
                _config.NativeDesktop = false;
                ShowOwner();
                Toast("SDC’s mouse is now on everywhere, so your settings apply in every window.");
            }
            Changed();
        }
        ShowOwner();
        int previous = -2;
        void MarkPreset()
        {
            int current = Current();
            if (previous == current) return;
            previous = current;
            presets.Content = Segments(names, (PointerPreset)current, preset =>
            {
                var v = PointerSettings.Preset(preset);
                mouse.PadSpeed = v.PadSpeed; mouse.StickSpeed = v.StickSpeed; mouse.ScrollSpeed = v.ScrollSpeed;
                mouse.StickCenter = v.StickCenter; mouse.Stability = v.Stability; mouse.Smoothing = v.Smoothing;
                mouse.Acceleration = v.Acceleration;
                Tune();
                RefreshPage();
            }, 37);
        }
        MarkPreset();
        FrameworkElement SliderFor(string title, int value, int min, int max, Action<int> assign) =>
            Range(title, value, min, max, v => { assign(v); Tune(); MarkPreset(); preview.InvalidateVisual(); });
        FrameworkElement Legend(string label, Brush ink) =>
            Row(new Ellipse { Width = 7, Height = 7, Fill = ink }.MarginOf(0, 0, 6), Text(label, 12, Mid));
        var chart = Stack(preview, Sides(Text("Sample motion", 12, Low),
            Row(Legend("Raw", PointerPreview.RawInk), Legend("Filtered", Accent).MarginOf(13))).MarginOf(1, 7, 1));
        chart.VerticalAlignment = VerticalAlignment.Center;
        var intro = Stack(Section("SDC pointer", "target", Badge(Profile.PointerOverride == null ? "Shared" : "This preset", "Mint", false)),
            Note("Choose how the pointer feels in SDC, the Desktop profile and Steam button shortcuts.").MarginOf(0, 8, 0, 14),
            presets, status.MarginOf(0, 9));
        intro.VerticalAlignment = VerticalAlignment.Center;
        var speed = Card(Stack(Section("Speed", "speed"), Divider(),
            SliderFor("Trackpad", mouse.PadSpeed, 20, 220, v => mouse.PadSpeed = v),
            SliderFor("Mouse stick", mouse.StickSpeed, 20, 220, v => mouse.StickSpeed = v).MarginOf(0, 7),
            SliderFor("Scrolling", mouse.ScrollSpeed, 20, 220, v => mouse.ScrollSpeed = v).MarginOf(0, 7)), 18);
        var filters = Card(Stack(Section("Stability", "sliders", SmallLink("Measure jitter", MeasureJitter)), Divider(),
            SliderFor("Noise rejection", mouse.Stability, 0, 100, v => mouse.Stability = v),
            SliderFor("Slow movement smoothing", mouse.Smoothing, 0, 100, v => mouse.Smoothing = v).MarginOf(0, 7),
            SliderFor("Mouse stick deadzone", mouse.StickCenter, 0, 40, v => mouse.StickCenter = v).MarginOf(0, 7)), 18);
        var precision = Card(Stack(Section("Fine control", "sticks"), Divider(),
            Option("Touch for precision", "Rest a thumb on the left stick in Desktop mode or while holding Steam.",
                mouse.TouchPrecision, on => { mouse.TouchPrecision = on; Tune(); }),
            SliderFor("Precision speed", mouse.PrecisionSpeed, 10, 80, v => mouse.PrecisionSpeed = v).MarginOf(0, 13),
            Note("For games, assign Hold for precision to a grip in Button mapping.").MarginOf(0, 6)), 18);
        var guard = Card(Stack(Section("Accidental movement", "pads"), Divider(),
            Option("Click guard", "Keep the pointer steady as you press.",
                mouse.ClickGuard, on => { mouse.ClickGuard = on; Tune(); }), Divider(9),
            Option("Trackpad priority", "Ignore stick drift while using the pad.",
                mouse.PadPriority, on => { mouse.PadPriority = on; Tune(); }), Divider(9),
            Option("Reject jumps", "Discard isolated position spikes.",
                mouse.RejectJumps, on => { mouse.RejectJumps = on; Tune(); })), 18);
        _render = live =>
        {
            var input = live.Output;
            status.Text = _handoff || Profile.Output == OutputKind.SteamInput ? "Steam Input owns the controls" :
                Original() ? "The Deck’s own mouse is in use" :
                _config.Paused ? "SDC is paused" : !live.Connected ? "Waiting for " + _config.Source.Name :
                (input.Pointer switch { PointerSource.LeftPad => "Left pad", PointerSource.RightPad => "Right pad",
                    PointerSource.Stick => "Mouse stick", PointerSource.Gyro => "Gyro", PointerSource.Glide => "Gliding", _ => "Pointer at rest" })
                + (input.Precision ? "   ·   Precision" : "") + (live.Rate > 0 ? "   ·   " + live.Rate + " Hz" : "");
        };
        var response = Card(Stack(Section("Desktop response", "speed", ProfilePicker(195)), Divider(),
            Option("Use separate pointer settings", "Save speed, acceleration and gestures with this preset. Turning off returns to the shared settings.",
                Profile.PointerOverride != null, on => { Profile.PointerOverride = on ? SettingsFile.Clone(_config.Pointer) : null; Changed(true); }),
            Divider(12),
            Columns(SliderFor("Acceleration", mouse.Acceleration, 0, 85, v => mouse.Acceleration = v),
                SliderFor("Trackball glide", mouse.Inertia, 0, 100, v => mouse.Inertia = v), 27),
            Columns(Note("Higher values slow small motions while keeping fast swipes. Set to zero for linear movement."),
                Note("Carry a right-pad flick past lift-off. Touch or click to stop. Zero stops on lift."), 27),
            Divider(12), Option("Consistent pixel speed", "Apply SDC’s curve once on the desktop. Games using mouse aiming keep relative input.",
                mouse.PixelPointer, on => { mouse.PixelPointer = on; Tune(); })), 18);
        var feel = Profile.Haptics;
        var everywhere = Card(Stack(Section("Mouse outside games", "screen"), ownerHint.MarginOf(0, 8, 0, 13), owner, Divider(13),
            Option("Ticks while moving", "Feel light ticks as the pointer moves, like the Deck’s own mouse.", feel.PointerTicks,
                on => { feel.PointerTicks = on; Tune(); })), 18);
        return Stack(everywhere.MarginOf(0, 0, 0, 15), Card(Columns(intro, chart, 28, 1.2)), response.MarginOf(0, 15), Columns(speed, filters).MarginOf(0, 15),
            Columns(precision, guard).MarginOf(0, 15),
            Card(Stack(Section("Windows gestures", "buttons"), Divider(),
                Option("Tap to click", "On the desktop, tap the right pad for left click or the left pad for right click. Press to drag.",
                    mouse.TapToClick, on => { mouse.TapToClick = on; Tune(); }), Divider(10),
                Option("Reverse scrolling", "Flip the direction of all trackpad scrolling.", mouse.ReverseScroll,
                    on => { mouse.ReverseScroll = on; Tune(); }))).MarginOf(0, 15),
            Card(Setting("Still seeing two inputs?", "Use one desktop layout at a time. If Steam also controls the cursor, check your Steam Input settings.",
                Btn("Steam help", SteamHelp, "info"))).MarginOf(0, 15),
            Sides(Note("R2 or right pad for left click   ·   L2 or left pad for right click   ·   Left pad to scroll"),
                SmallLink("Reset pointer", () =>
                {
                    if (Profile.PointerOverride == null) _config.Pointer = new();
                    else Profile.PointerOverride = new();
                    Changed(true);
                })).MarginOf(2, 14, 2, 4));
    }

    private FrameworkElement HapticsPage()
    {
        var profile = Profile;
        var h = profile.Haptics;
        var label = Text("Idle", 13, Accent, true);
        var game = Text("", 13, Mid);
        var device = Text("", 13, Mid);
        var left = new LevelMeter { Height = 12 };
        var right = new LevelMeter { Height = 12 };
        var amountL = Text("0%", 14, Accent, true);
        var amountR = Text("0%", 14, Accent, true);
        Border Side(string title, HapticSide side, LevelMeter meter, TextBlock value)
        {
            var button = Btn("Test " + title.ToLowerInvariant(), () => TestVibration(side), "vibe");
            button.MinHeight = 36;
            button.Padding = Space(12, 6);
            return Box(Stack(Sides(Row(Text(title, 16, High, true), value.MarginOf(10)), button),
                meter.MarginOf(0, 12, 0, 2)), Paint("#10161F"), 10, 14, Line);
        }
        string GameStatus(LiveState live)
        {
            if (!live.Connected) return "Waiting for " + _config.Source.Name;
            if (live.Feedback.Error != null) return live.Feedback.Error;
            if (_config.Paused || _handoff || profile.Output == OutputKind.SteamInput)
                return _config.Paused ? "Resume SDC to use feedback." : "Steam Input is in control.";
            if (live.Connecting) return "Connecting the gamepad. Local feedback tests are available.";
            if (live.Feedback.Device == HapticDevice.None)
                return _config.Source.Vibration ? "No compatible vibration interface found." : "Enable vibration under Input device.";
            if (live.LastGameAt == 0) return profile.Virtual ? "No game vibration received yet." : "Local effects in keyboard and mouse mode.";
            var age = TimeSpan.FromMilliseconds(Math.Max(0, Environment.TickCount64 - live.LastGameAt));
            string ago = age.TotalSeconds < 2 ? "just now" : age.TotalMinutes < 1 ? $"{(int)age.TotalSeconds}s ago" :
                age.TotalHours < 1 ? $"{(int)age.TotalMinutes}m ago" : $"{(int)age.TotalHours}h ago";
            var g = live.RecentGame;
            string source = g.Source switch { HapticSource.DualSense => "DualSense haptics", HapticSource.DirectInput => "DirectInput", _ => "Game rumble" };
            return $"{source}   ·   L {g.Levels.Left / 2.55:0}%   R {g.Levels.Right / 2.55:0}%   ·   {ago}";
        }
        _render = live =>
        {
            var f = live.Feedback;
            left.Level = f.Sent.Left; right.Level = f.Sent.Right;
            amountL.Text = $"{f.Sent.Left / 2.55:0}%"; amountR.Text = $"{f.Sent.Right / 2.55:0}%";
            label.Text = profile.Rumble == 0 ? "Muted" : f.Source switch
            {
                HapticSource.Idle => "Idle", HapticSource.PadClick => "Pad click", HapticSource.Game => "Game rumble",
                HapticSource.DualSense => "DualSense haptics", HapticSource.Texture => "Pad travel", _ => f.Source.ToString()
            };
            game.Text = GameStatus(live);
            game.Foreground = f.Error == null ? Mid : Gold;
            device.Text = f.Device switch { HapticDevice.SteamDeck => "Steam Deck", HapticDevice.DualShock3 => "DualShock 3",
                HapticDevice.DirectInput => "Windows force feedback", _ => "No output" };
        };
        var monitor = Card(Stack(Section("Haptic output", "vibe", Row(device, label.MarginOf(14))),
            Columns(Side("Left", HapticSide.Left, left, amountL), Side("Right", HapticSide.Right, right, amountR), 12).MarginOf(0, 13),
            Sides(game, Row(SmallLink("Feedback presets", HapticPresets), SmallLink("Test both", TestVibration).MarginOf(10))).MarginOf(0, 10)), 18);
        var levels = Card(Stack(Section("Strength", "sliders", ProfilePicker(159)), Divider(),
            Range("Master", profile.Rumble, 0, 100, v => { profile.Rumble = v; Changed(); }),
            Columns(Range("Left", h.Left, 0, 100, v => { h.Left = v; Changed(); }),
                Range("Right", h.Right, 0, 100, v => { h.Right = v; Changed(); }), 22).MarginOf(0, 8),
            Range("Game vibration", h.Game, 0, 100, v => { h.Game = v; Changed(); }).MarginOf(0, 8),
            Option("Boost quiet effects", "Lift soft signals while keeping peaks capped.", h.BoostQuiet,
                on => { h.BoostQuiet = on; Changed(); }).MarginOf(0, 12)), 18);
        var effects = Card(Stack(Section("Local feedback", "buttons",
                Switch("Local feedback", profile.TapFeedback, on => { profile.TapFeedback = on; Changed(true); })).MarginOf(0, 7, 0, 6),
            Divider(), Range("Click strength", h.Touch, 0, 100, v => { h.Touch = v; Changed(); }),
            Text("Button taps", 14, Mid).MarginOf(0, 8, 0, 6),
            Segments(new[] { (ButtonFeedback.Off, "Off"), (ButtonFeedback.Auto, "Auto"), (ButtonFeedback.Always, "Always") },
                h.Buttons, v => { h.Buttons = v; Changed(true); }, 34),
            Note(h.Buttons switch { ButtonFeedback.Auto => "Auto adds taps when the game is quiet.",
                ButtonFeedback.Always => "Tap between game vibration effects.", _ => "Standard buttons stay silent." }).MarginOf(0, 6),
            Divider(10),
            Option("Trigger clicks", null, h.TriggerClicks, on => { h.TriggerClicks = on; Changed(); }),
            Option("Scroll ticks", null, h.ScrollTicks, on => { h.ScrollTicks = on; Changed(); }).MarginOf(0, 12)), 18);
        var extra = Card(Stack(Section("Trackpad feel", "pads"), Divider(),
            Option("Trackpad clicks", "Feel a pulse on the side you press or tap.", h.PadClicks, on => { h.PadClicks = on; Changed(); }),
            Divider(),
            Option("Texture while swiping", "Add subtle ticks as your thumb travels across the pad.", h.PadTexture, on => { h.PadTexture = on; Changed(); }),
            Divider(), Option("Use motor taps", "Try short rumble instead of native Deck pulses if clicks feel too faint.", h.MotorTaps,
                on => { h.MotorTaps = on; Changed(); }),
            Divider(), Option("Use pulses for vibration", "If motor tests feel silent, try repeated trackpad pulses for games and tests.", h.PulseRumble,
                on => { h.PulseRumble = on; Changed(); })), 18);
        var help = Card(Setting("Game compatibility", "Xbox, PS4, PS5 and DirectInput games can send vibration. SDC converts DualSense haptic audio to left and right intensity. Local effects work without a game signal.",
            Btn("Input device", InputDialog, "game")));
        var source = _config.Source.External
            ? Card(Option("Allow vibration on " + _config.Source.Name, "Requires a wired DualShock 3 or a Windows force-feedback gamepad. SDC requests exclusive access while active.",
                _config.Source.Vibration, on => SetInput(_config.Source with { Vibration = on }))).MarginOf(0, 15)
            : null;
        return Stack(monitor, Columns(levels, effects).MarginOf(0, 15), source ?? extra.MarginOf(0, 15), help.MarginOf(0, 15),
            Sides(Note("Levels reflect commands sent to the controller. Physical motor strength varies."),
                SmallLink("Reset haptics", () => { profile.Rumble = 80; profile.TapFeedback = true; profile.Haptics = new(); Changed(true); }))
                .MarginOf(2, 14, 2, 4));
    }

    internal void HapticPresets()
    {
        var p = Profile;
        void Apply(HapticPreset preset)
        {
            p.Haptics.Apply(preset);
            p.TapFeedback = preset != HapticPreset.GameOnly;
            Dismiss();
            Changed(true);
            Toast("Feedback updated for " + p.Name + ".");
        }
        Sheet("Feedback presets", Stack(Head(p.Name, 17),
            Note("Master strength, game level, left and right balance and hardware compatibility settings stay the same.").MarginOf(0, 6),
            Divider(14),
            Setting("Deck touch", "Soft texture, scroll ticks and pad clicks. Buttons stay quiet. Game vibration keeps its original dynamics.",
                Btn("Deck touch", () => Apply(HapticPreset.DeckTouch), "pads")),
            Divider(14), Setting("Balanced", "Add button taps when games are quiet, trigger clicks and stronger soft effects.",
                Btn("Balanced", () => Apply(HapticPreset.Balanced), "vibe")),
            Divider(14), Setting("Game only", "Play vibration requested by the game. Disable local clicks, ticks and taps.",
                Btn("Game only", () => Apply(HapticPreset.GameOnly), "game"))), 542);
    }
}
