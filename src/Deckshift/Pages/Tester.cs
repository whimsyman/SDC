using System.Windows.Threading;
using Deckshift.Controls;
using Deckshift.Windows;

namespace Deckshift;

internal sealed partial class ControllerWindow
{
    private bool _testRear;
    private DispatcherTimer? _calibrationTimer;

    private void Calibrate()
    {
        if (!_state.Connected) { Toast("Connect the selected controller before calibration.", true); return; }
        var info = Note("Place the controller on a steady surface. Release both sticks and triggers, then leave it still for four seconds.", 14);
        void Save(Calibration result)
        {
            if (_config.Source.External) _config.ExternalZero = result;
            else _config.Zero = result;
            Changed(true);
        }
        var progress = new ProgressBar { Height = 8 };
        var button = Btn("Start calibration", () => { }, "target", true);
        button.Click += (_, _) =>
        {
            button.IsEnabled = false;
            var sampler = new CalibrationSampler();
            long start = Environment.TickCount64, previous = 0;
            _calibrationTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(25) };
            _calibrationTimer.Tick += (_, _) =>
            {
                var t = Environment.TickCount64 - start;
                progress.Value = Math.Min(100, t / 40.0);
                if (!_state.Connected || Environment.TickCount64 - _state.Updated > 300)
                {
                    Dismiss(); Toast("Calibration cancelled. Controller signal lost.", true); return;
                }
                if (t > 900 && _state.Updated != previous)
                {
                    previous = _state.Updated;
                    sampler.Add(_state.Raw);
                }
                if (t < 4000) return;
                Dismiss();
                if (sampler.Result() is not Calibration result) { Toast("Too much movement. Keep the Deck still and try again.", true); return; }
                Save(result);
                Toast("Stick centers and gyro offsets saved.");
            };
            _calibrationTimer.Start();
        };
        Sheet("Calibrate sticks & gyro", Stack(info, progress.MarginOf(0, 18, 0, 18), Row(button,
            Btn("Reset offsets", () => { Dismiss(); Save(new()); Toast("Calibration reset."); }, ghost: true).MarginOf(8))));
    }

    public override void Dismiss()
    {
        _accountCheck?.Cancel();
        _calibrationTimer?.Stop(); _calibrationTimer = null;
        base.Dismiss();
    }

    private void TestVibration() => TestVibration(HapticSide.Both);

    private void TestVibration(HapticSide side)
    {
        if (_handoff || Profile.Output == OutputKind.SteamInput) { Toast("Steam owns the controller. Select an SDC profile to test.", true); return; }
        if (_config.Paused || !_state.Active) { Toast("Resume SDC and connect the selected controller to test.", true); return; }
        if (_state.Feedback.Device == HapticDevice.None)
        {
            Toast(_config.Source.Vibration ? "Windows didn’t find a compatible feedback interface." : "Choose your input device and turn on Allow vibration.", true);
            return;
        }
        if (Profile.Rumble == 0 || (side == HapticSide.Right || Profile.Haptics.Left == 0) &&
            (side == HapticSide.Left || Profile.Haptics.Right == 0)) { Toast("Increase the master and side levels in Mouse & haptics.", true); return; }
        _host?.TestRumble(side);
        if (Page != "feel") Toast("Testing both sides for 320 ms.");
    }

    private FrameworkElement Tester()
    {
        Header(Head("Input tester", 29), Row(
            Btn("Calibrate", Calibrate, "target", ghost: true).MarginOf(0, 0, 8),
            Btn("Test vibration", TestVibration, "vibe")));
        var diagram = new DeckView { Height = 231, Back = _testRear };
        var connected = new ContentControl();
        var hz = Text("— Hz", 14, Mid, true);
        var keys = Note("Press a button on the Deck to see its name.", 14);
        var left = new ProgressBar(); var right = new ProgressBar();
        var l = Text("0%", 13, Accent); var r = Text("0%", 13, Accent);
        var raw = Text("", 14, High, true, true);
        var motion = Text("", 14, High, true, true);
        var output = Note("Checking Windows…", 14);
        var translated = Text("—", 14, Accent, true, true);
        var preview = Text("",13,Mid,false,true);
        async void Check()
        {
            var kind = Effective.Output;
            string message;
            try { message = await Task.Run(() => OutputCheck.Inspect(kind)); }
            catch (Exception ex) { message = ex.Message; }
            await Dispatcher.InvokeAsync(() => output.Text = message);
        }
        var top = Sides(Row(connected, hz.MarginOf(12), Text(_config.Source.External ? "Hold Select and press Circle to leave" : "Hold Steam + use the right pad to navigate", 13, Mid).MarginOf(18)), Btn(_testRear ? "Front view" : "Rear view",
            () => { _testRear = !_testRear; RefreshPage(); }, "flip", ghost: true));
        var page = Stack(
            Card(Stack(top, diagram, keys.MarginOf(0, 8)), 16),
            Columns(Card(Stack(Head("Triggers", 16),
                Sides(Text("L2", 13, Mid), l).MarginOf(0, 12, 0, 6), left,
                Sides(Text("R2", 13, Mid), r).MarginOf(0, 12, 0, 6), right)),
                Card(Stack(Text("Left and right sticks", 13, Mid), raw.MarginOf(0, 4),
                    Text("Gyro  ·  degrees per second", 13, Mid).MarginOf(0, 13), motion.MarginOf(0, 4)))).MarginOf(0, 14),
            Card(Stack(Sides(Head("Mapped input",16),Text(Labels.Describe(Profile.Output),14,Accent,true)),
                translated.MarginOf(0,6), preview.MarginOf(0,6))).MarginOf(0,14),
            Card(Stack(Sides(Stack(Head("Windows detection", 16), output.MarginOf(0, 4)),
                    Row(Glyph("refresh", "Check Windows devices", Check).MarginOf(0, 0, 6),
                        Btn("Game Controllers", () => Try(() => Suite.Open("joy.cpl")), "out"))),
                Note("Gamepad output pauses here. Switch to Game Controllers for live output. Detection can also include a matching physical pad.").MarginOf(0, 9))).MarginOf(0, 14));
        _status = () => connected.Content = _state.Connected ? Badge("Live input", "Mint") : Badge(_config.Source.External ? "Waiting for pad" : "Waiting for Deck", "Gold");
        long last = 0;
        _render = live =>
        {
            diagram.State = live.Raw;
            long now = Environment.TickCount64;
            if (now - last < 55) return;
            last = now;
            hz.Text = live.Rate == 0 ? "— Hz" : live.Rate + " Hz";
            var s = live.Raw;
            keys.Text = !live.Connected ? "Connect the selected controller to see live input." :
                s.Buttons == DeckButton.None ? "Press any button or touch a pad." : string.Join("   ·   ", Enum.GetValues<DeckButton>().Where(b => b != 0 && s.Has(b)).Select(Labels.Describe));
            l.Text = s.LeftTrigger.ToString("P0"); r.Text = s.RightTrigger.ToString("P0");
            left.Value = s.LeftTrigger * 100; right.Value = s.RightTrigger * 100;
            raw.Text = live.Connected ? $"L  {s.LeftStick.X:F2}, {s.LeftStick.Y:F2}     R  {s.RightStick.X:F2}, {s.RightStick.Y:F2}" : "—";
            motion.Text = live.Connected ? $"X  {s.Gyro.X:F1}     Y  {s.Gyro.Y:F1}     Z  {s.Gyro.Z:F1}" : "—";
            if (_handoff || Profile.Output == OutputKind.SteamInput)
            {
                translated.Text = "Steam Input manages this layout.";
                preview.Text = "";
            }
            else
            {
                var f = live.Output;
                translated.Text = live.Connected ? DescribeOutput(f, Profile) : "Waiting for input";
                preview.Text = !live.Connected ? "Check button destinations before opening a game." :
                    Profile.ViceKeys ? (f.Driving ? "Driving" : "On foot") + "   ·   Y to enter or exit   ·   R5 to correct mode" : Profile.Virtual
                    ? $"Left stick {f.LeftStick.Length():P0}     Right stick {f.RightStick.Length():P0}     L2 {f.LeftTrigger:P0}     R2 {f.RightTrigger:P0}"
                    : $"Left click {(f.Keys.Has(1) ? "down" : "up")}     Right click {(f.Keys.Has(2) ? "down" : "up")}";
            }
        };
        if (!_preview) Check();
        else output.Text = "Use Refresh to check connected devices.";
        return page;
    }

    internal static string DescribeOutput(MappedFrame frame, Profile profile)
    {
        var names = new List<string>();
        void Add(ActionId id) => names.Add(Labels.ActionName(id, profile));
        foreach (var button in Enum.GetValues<PadButtons>())
            if (button != PadButtons.None && frame.Has(button) && Enum.TryParse<ActionId>(button.ToString(), out var action)) Add(action);
        if (frame.TouchClick) Add(ActionId.PadClick);
        if (frame.Mic) Add(ActionId.Mic);
        if (frame.LeftTrigger > 0) Add(ActionId.L2);
        if (frame.RightTrigger > 0) Add(ActionId.R2);
        if (frame.Keys.Has(1)) Add(ActionId.PrimaryClick);
        if (frame.Keys.Has(2)) Add(ActionId.SecondaryClick);
        if (frame.Keys.Has(4)) Add(ActionId.MiddleClick);
        if (frame.Keys.Has(5)) Add(ActionId.Mouse4);
        if (frame.Keys.Has(6)) Add(ActionId.Mouse5);
        if (frame.Wheel != 0) Add(frame.Wheel > 0 ? ActionId.ScrollUp : ActionId.ScrollDown);
        foreach (var action in Enum.GetValues<ActionId>())
            if ((int)action >= 256 && frame.Keys.Has((int)action - 256)) Add(action);
        if (frame.Commands.HasFlag(Command.Keyboard)) Add(ActionId.Keyboard);
        if (frame.Commands.HasFlag(Command.Screenshot)) Add(ActionId.Screenshot);
        if (frame.Commands.HasFlag(Command.NextProfile)) Add(ActionId.SwitchProfile);
        if (frame.Commands.HasFlag(Command.ShowController)) Add(ActionId.ShowController);
        if (frame.Commands.HasFlag(Command.GameBar)) Add(ActionId.GameBar);
        if (frame.Commands.HasFlag(Command.Overlay)) Add(ActionId.Overlay);
        return names.Count == 0 ? "No button bindings active" : string.Join("   ·   ", names);
    }
}
