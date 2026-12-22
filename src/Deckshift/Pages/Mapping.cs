namespace Deckshift;

internal sealed partial class ControllerWindow
{
    public void EditOverlay()
    {
        Reveal();
        Navigate("mapping");
        Rebind(DeckButton.QuickAccess);
    }

    private bool _editVehicle;
    private bool EditingVehicle => Profile.ViceKeys && _editVehicle && Page == "mapping";
    private string KeyHint(DeckButton key) => Labels.Describe(key) + "   →   " + Labels.ActionName(Profile.Binding(key, EditingVehicle), Profile);

    private void Rebind(DeckButton key)
    {
        if (Profile.Output == OutputKind.SteamInput)
        {
            Toast("Choose an SDC profile to edit bindings. Steam manages this layout.", true); return;
        }

        var editing = Profile;
        bool driving = EditingVehicle;
        var options = Enum.GetValues<ActionId>()
            .Where(a => Profile.ViceKeys || a is not (ActionId.EnterVehicle or ActionId.ToggleDriving))
            .Where(a => a == ActionId.None || a > ActionId.Mic || Profile.Virtual)
            .Where(a => a != ActionId.Mic || Profile.Output == OutputKind.DualSense)
            .Where(a => a != ActionId.PadClick || Profile.Touchpad || key is DeckButton.LeftPadClick or DeckButton.RightPadClick)
            .Select(action => (action, action == ActionId.PadClick && !Profile.Touchpad
                ? "Gamepad  ·  Automatic pad click" : Labels.ActionName(action, Profile, true)));
        Choose("Map " + Labels.Describe(key) + (driving ? " · Driving" : ""), options, Profile.Binding(key, driving), chosen =>
        {
            if (driving)
            {
                editing.Buttons.TryAdd(key, ActionId.None);
                editing.Driving[key] = chosen;
            }
            else editing.Buttons[key] = chosen;
            Changed(true);
            Toast(Labels.Describe(key) + "   →   " + Labels.ActionName(editing.Binding(key, driving),editing));
        }, search: true);
    }

    private FrameworkElement Mapping()
    {
        if (Profile.Output == OutputKind.SteamInput) return HandoffNote();
        var monitors = new Dictionary<DeckButton, Border>();
        Border Group(string name, string symbol, params DeckButton[] buttons)
        {
            var list = Stack(Row(Ui.Icon(symbol, 19, Accent).MarginOf(0, 0, 10), Head(name, 17)).MarginOf(3, 1, 0, 12));
            foreach (var key in buttons)
            {
                var btn = Btn(KeyHint(key), () => Rebind(key), ghost: true);
                btn.MinHeight = 45; btn.Padding = Space(8, 5);
                btn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                var mapping = Text(Labels.ActionName(Profile.Binding(key, EditingVehicle), Profile), 14, High, true);
                mapping.MaxWidth = 165;
                btn.Content = Sides(Text(Labels.Describe(key), 14, Mid), Row(mapping, Ui.Icon("right", 14, Low).MarginOf(9)));
                var spot = Box(btn, Clear, 8);
                list.Children.Add(spot);
                monitors.Add(key, spot);
            }
            return Card(list, 14);
        }
        var left = Stack(
            Group("Face buttons", "buttons", DeckButton.A, DeckButton.B, DeckButton.X, DeckButton.Y),
            Group("Directional pad", "target", DeckButton.Up, DeckButton.Down, DeckButton.Left, DeckButton.Right).MarginOf(0, 14),
            Group("Menu & system", "panel", DeckButton.View, DeckButton.Menu, DeckButton.Steam, DeckButton.QuickAccess).MarginOf(0, 14));
        var right = Stack(
            Group("Rear buttons", "game", DeckButton.L4, DeckButton.R4, DeckButton.L5, DeckButton.R5),
            Group("Shoulders & triggers", "sliders", DeckButton.L1, DeckButton.R1, DeckButton.L2, DeckButton.R2).MarginOf(0, 14),
            Group("Sticks & trackpads", "pads", DeckButton.L3, DeckButton.R3, DeckButton.LeftPadClick, DeckButton.RightPadClick,
                DeckButton.LeftStickTouch, DeckButton.RightStickTouch, DeckButton.LeftPadTouch, DeckButton.RightPadTouch).MarginOf(0, 14));
        left.Children.Add(Card(Setting("Reset bindings", "Restore the button layout for this profile.", Btn("Reset", () =>
            Confirm("Reset button mapping?", "Stick, trigger and gyro settings will stay as they are.", "Reset", () =>
            {
                if (Profile.ViceCity != VicePreset.None && ViceCityProfiles.Create(Profile.ViceCity) is { } template && template.Output == Profile.Output)
                {
                    Profile.Buttons = template.Buttons;
                    Profile.Driving = template.Driving;
                }
                else Profile.Buttons = Profile.Virtual ? Profile.DefaultButtons() : Profile.Desktop(Profile.LeftStick.Mode == StickMode.Wasd).Buttons;
                Changed(true);
            }), "refresh")), 15).MarginOf(0, 14));
        DeckButton? previous = null;
        _render = live =>
        {
            var pressed = Tuning.WithThresholds(live.Raw, Profile);
            if (pressed == previous) return;
            previous = pressed;
            foreach (var (button, spot) in monitors) spot.Background = (pressed & button) != 0 ? ColorOf("Tint") : Clear;
        };
        FrameworkElement instructions = Profile.ViceKeys
            ? Columns(Note("Y toggles the driving layer. R5 corrects it after a cutscene.", 14),
                Segments(new[] { (false, "On foot"), (true, "Driving") }, EditingVehicle,
                    driving => { _editVehicle = driving; RefreshPage(); }), 16, 1.35)
            : Note("Choose a button to reassign it. Changes save to this profile automatically.", 14);
        return Stack(instructions.MarginOf(0, 0, 0, 16), Columns(left, right));
    }

    private FrameworkElement HandoffNote() => Card(Setting("Steam controls this layout",
        "Choose a gamepad or desktop profile to edit SDC settings.", Btn("Profiles", () => Navigate("profiles"), "profiles"), "game"));

    private FrameworkElement Sticks()
    {
        if (Profile.Output == OutputKind.SteamInput) return HandoffNote();
        var meters = new List<Action<DeckState>>();
        Border Stick(bool left)
        {
            var s = left ? Profile.LeftStick : Profile.RightStick;
            var graph = new AxisGraph { Height = 140, Width = 140 };
            var value = Text("0%", 19, Accent, true);
            meters.Add(state =>
            {
                var raw = left ? state.LeftStick : state.RightStick;
                var tuned = Tuning.Stick(raw, s);
                graph.Update(raw, tuned, s.Deadzone / 100.0);
                value.Text = tuned.Length().ToString("P0");
            });
            return Card(Stack(Sides(Head(left ? "Left stick" : "Right stick"), value), graph.MarginOf(0, 8, 0, 14),
                Setting("Behavior", null, Selector("Stick behavior", s.Mode, v => s.Mode = v)),
                Setting("Response", null, Selector("Response curve", s.Curve, v => s.Curve = v)).MarginOf(0, 10),
                Divider(14),
                Range("Inner deadzone", s.Deadzone, 0, 45, v => { s.Deadzone = v; Changed(); }),
                Range("Outer limit", s.Outer, 50, 100, v => { s.Outer = v; Changed(); }),
                Range("Anti-deadzone", s.AntiDeadzone, 0, 40, v => { s.AntiDeadzone = v; Changed(); }),
                Range("Sensitivity", s.Sensitivity, 10, 200, v => { s.Sensitivity = v; Changed(); }),
                Columns(Setting("Invert X", null, Switch("Invert stick X", s.InvertX, v => { s.InvertX = v; Changed(); })),
                    Setting("Invert Y", null, Switch("Invert stick Y", s.InvertY, v => { s.InvertY = v; Changed(); })))));
        }

        Border Trigger(bool left)
        {
            var s = left ? Profile.LeftTrigger : Profile.RightTrigger;
            var bar = new ProgressBar();
            var pct = Text("0%", 15, Accent, true);
            meters.Add(state =>
            {
                float tuned = Tuning.Trigger(left ? state.LeftTrigger : state.RightTrigger, s);
                pct.Text = tuned.ToString("P0"); bar.Value = tuned * 100;
            });
            return Card(Stack(Sides(Head(left ? "L2 trigger" : "R2 trigger"), pct), bar.MarginOf(0, 16, 0, 18),
                Range("Start", s.Start, 0, 45, v => { s.Start = v; Changed(); }),
                Range("Full pull", s.End, 50, 100, v => { s.End = v; Changed(); }),
                Range("Digital press threshold", s.Press, 1, 100, v => { s.Press = v; Changed(); }),
                Setting("Hair trigger", "Send a full pull as soon as the trigger engages.", Switch("Hair trigger", s.HairTrigger, v => { s.HairTrigger = v; Changed(); }))));
        }
        var page = Stack(Columns(Stick(true), Stick(false)), Columns(Trigger(true), Trigger(false)).MarginOf(0, 16),
            Card(Setting("Center calibration", "Measure neutral stick positions and gyro drift together.", Btn("Calibrate", Calibrate, "target"))).MarginOf(0, 16));
        _render = live => { var state = _config.ActiveZero.Apply(live.Raw); foreach (var meter in meters) meter(state); };
        return page;
    }

    private FrameworkElement Pads()
    {
        if (Profile.Output == OutputKind.SteamInput) return HandoffNote();
        var m = Profile.Motion;
        var meters = new List<Action<DeckState>>();
        Border Pad(bool left)
        {
            var s = left ? Profile.LeftPad : Profile.RightPad;
            var pressure = new ProgressBar();
            var label = Text("0%", 14, Mid);
            meters.Add(state =>
            {
                var value = left ? state.LeftPressure : state.RightPressure;
                pressure.Value = value * 100; label.Text = value.ToString("P0");
            });
            string effective = s.Mode == PadMode.Automatic ? Labels.Describe(Profile.EffectivePad(left)) : "";
            return Card(Stack(Row(Ui.Icon("pads", 20, Accent).MarginOf(0, 0, 10), Head(left ? "Left trackpad" : "Right trackpad")),
                Setting("Behavior", effective, Selector("Trackpad behavior", s.Mode, v => s.Mode = v, 155)).MarginOf(0, 18, 0, 12),
                Range("Sensitivity", s.Sensitivity, 10, 300, v => { s.Sensitivity = v; Changed(); }),
                Range("Click pressure", s.ClickPressure, 0, 100, v => { s.ClickPressure = v; Changed(); }, format: n => n == 0 ? "Hardware" : n + "%"),
                Setting("Invert vertical axis", null, Switch("Invert trackpad Y", s.InvertY, v => { s.InvertY = v; Changed(); })),
                Divider(12), Sides(Text("Live pressure", 13, Mid), label), pressure.MarginOf(0, 9, 0, 5)));
        }
        var angle = Text("0 °/s", 14, Accent, true);
        var card = Stack(Sides(Row(Ui.Icon("gyro", 21, Accent).MarginOf(0, 0, 10), Head("Gyro aiming")), angle),
            Columns(Setting("Output", null, Selector("Gyro output", m.Mode, v => m.Mode = v, 155)),
                Setting("Activate", null, Selector("Gyro activation", m.Gate, v => m.Gate = v, 215)), 32).MarginOf(0, 16),
            Columns(Setting("Turn axis", null, Selector("Horizontal rotation", m.Axis, v => m.Axis = v, 155)),
                Columns(Setting("Invert X", null, Switch("Invert gyro X", m.InvertX, v => { m.InvertX = v; Changed(); })),
                    Setting("Invert Y", null, Switch("Invert gyro Y", m.InvertY, v => { m.InvertY = v; Changed(); }))), 32).MarginOf(0, 12),
            Divider(15),
            Columns(Range("Aim sensitivity", m.Sensitivity, 5, 400, v => { m.Sensitivity = v; Changed(); }),
                Range("Smoothing", m.Smoothing, 0, 95, v => { m.Smoothing = v; Changed(); }), 32),
            Columns(Range("Noise threshold", m.Threshold, 0, 50, v => { m.Threshold = v; Changed(); }, format: n => $"{n/10.0:F1} °/s"),
                Setting("Native PS motion", "Send sensor data to PS4 and PS5 games.", Switch("Native PlayStation motion", m.NativeMotion, v => { m.NativeMotion = v; Changed(); })), 32),
            Divider(14), Setting("Motion calibration", "Correct drift with the Deck resting on a flat surface.", Btn("Calibrate", Calibrate, "target")));
        var result = Stack(Columns(Pad(true), Pad(false)));
        if (Profile.Virtual && !Profile.Touchpad)
            result.Children.Add(Card(Option("Ignore stray pad touches", "Automatic pads keep their click bindings. Disable to add left D-pad and right stick motion, or choose an explicit behavior above.",
                Profile.GuardPadTouches, on => { Profile.GuardPadTouches = on; Changed(true); })).MarginOf(0, 16));
        result.Children.Add(Card(card).MarginOf(0, 16));
        _render = live =>
        {
            foreach (var meter in meters) meter(live.Raw);
            angle.Text = $"{_config.ActiveZero.Apply(live.Raw).Gyro.Length():F1} °/s";
        };
        return result;
    }
}
