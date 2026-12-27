using System.Windows.Controls.Primitives;

namespace DeckManager;

internal sealed partial class ManagerWindow
{
    private FrameworkElement Home()
    {
        var name = MachineInfo.ModelName(_state.Model);
        var machine = Text(name + ", " + MachineInfo.Os, 14, Mid).MarginOf(14, 0, 0, 5);
        machine.VerticalAlignment = VerticalAlignment.Bottom;
        Header(Row(PageTitle("Overview"), machine), Btn("Quick settings", TogglePanel, true));
        var cpu = new Metric("Processor");
        var memory = new Metric("Memory");
        var battery = new Metric("Battery");
        var stats = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, -36, 0) };
        foreach (var item in new[] { cpu, memory, battery }) stats.Children.Add(item.Body.MarginOf(0, 0, 36));

        var volume = new Level("Volume", 0, n => _state.ChangeVolume(n, false));
        var brightness = new Level("Brightness", 1, _state.ChangeBrightness);
        var mute = Glyph("volume", "Toggle mute", () => _state.ChangeVolume(null, !_state.Current.Muted), false);
        var audio = Text("", 13, Mid);
        var power = Pick("Power mode", "", _ =>
        {
            if (_state.Current.Power is PowerMode mode)
                Choose("Windows power mode", Enum.GetValues<PowerMode>().Select(m => (m,m.ToString())), mode, _state.ChangePower);
        }, width:160);
        var controls = Section("Device controls", Rows(
            Stack(Sides(volume.Body, mute.MarginOf(12, 9)), audio.MarginOf(0, 2)),
            brightness.Body,
            Setting("Power mode", "Windows power plan", power)), TextLink("Windows settings", () => Navigate("settings")));

        var mode = Text("", 15);
        var sensors = Text("", 13, Mid);
        var count = DriverCatalog.For(_state.Target, MachineInfo.IsWindows11).Length;
        var links = Section("System", Rows(
            Sides(Stack(mode, sensors.MarginOf(0, 3)), Btn("Open", () => Navigate("fans")).Named("Cooling").MarginOf(18)),
            Setting("Deck drivers", _state.IsDeck ? count + " Valve packages" : "Prepare an offline folder",
                Btn("Open", () => Navigate("drivers")).Named("Open Deck drivers")),
            Setting("Gamepad drivers", "Xbox and PlayStation output", Btn("Open", () => Navigate("controllers")).Named("Set up gamepads"))),
            TextLink("Refresh", _state.Poll));
        var keys = OverlayHotkey.Choices[_state.Settings.Shortcut];
        var shortcut = Section(null, Setting("In-game overlay", _shortcutAvailable ? "Press ••• on your Deck or " + keys + " on a keyboard." :
            "Press ••• on your Deck. The keyboard shortcut " + keys + " is already in use.", Btn("Customize", () => Navigate("overlay"))));

        _update = s =>
        {
            cpu.Update(s.Cpu, s.Temp == null ? "CPU usage" : $"CPU usage, {s.Temp} °C", _state.CpuHistory);
            memory.Update(s.Memory, s.TotalRam > 0 ? $"{s.TotalRam:0.#} GB total" : "RAM in use", _state.RamHistory);
            battery.Update(s.Battery, s.OnAc ? "Plugged in" : s.Battery.HasValue ? "On battery" : "No battery signal");
            volume.Update(s.Volume, s.Muted ? "Muted" : null);
            brightness.Update(s.Brightness);
            mute.IsEnabled = s.Volume.HasValue;
            mute.Content = Ui.Icon("volume", 18, s.Muted ? Gold : Mid);
            mute.ToolTip = s.Muted ? "Unmute" : "Mute";
            audio.Text = s.Volume.HasValue ? s.AudioDevice : "No audio device";
            audio.ToolTip = audio.Text;
            power.Content = Sides(Inherit(s.Power?.ToString() ?? "Unavailable"), Ui.Icon("down", 15, Mid).MarginOf(9));
            power.IsEnabled = s.Power.HasValue;
            mode.Text = s.Fan == null ? "Cooling" : ManagerState.FanName(s.Fan.Value.Mode) + " fan";
            sensors.Text = SensorLabel(s);
        };
        return Sections(stats, Columns(controls, links, ratio: 1.22), shortcut);
    }

    private static string SensorLabel(SystemReadings s)
    {
        var items = new List<string>();
        if (s.Temp.HasValue) items.Add(s.Temp + " °C");
        if (s.Rpm.HasValue) items.Add(s.Rpm + " RPM");
        return items.Count > 0 ? string.Join(", ", items) : s.Fan.HasValue ? "Fan Control connected" : "Fan setup & sensors";
    }

    private sealed class Level
    {
        private bool _updating;
        private readonly Slider _slider;
        private readonly TextBlock _number = Text("", 14, High, true);
        public StackPanel Body { get; }
        public Level(string label, int min, Action<int> write)
        {
            _slider = new Slider { Minimum = min, Maximum = 100, SmallChange = 1, LargeChange = 5 }.Named(label);
            _slider.ValueChanged += (_, e) => { if (!_updating) write((int)Math.Round(e.NewValue)); };
            Body = Stack(Sides(Text(label, 15), _number), _slider);
        }
        public void Update(int? value, string? caption = null)
        {
            _updating = true;
            try
            {
                _slider.IsEnabled = value.HasValue;
                if (!_slider.IsMouseCaptureWithin && !_slider.AreAnyTouchesCapturedWithin)
                    _slider.Value = value ?? _slider.Minimum;
                _number.Text = value == null ? "Unavailable" : caption ?? (value + "%");
            }
            finally { _updating = false; }
        }
    }

    private sealed class Metric
    {
        public StackPanel Body { get; }
        private readonly TextBlock _number = Head("—", 32), _detail = Text("", 13, Mid);
        private readonly Trend _trend = new() { Width = 91, Height = 46, VerticalAlignment = VerticalAlignment.Bottom };
        public Metric(string title)
        {
            Body = Stack(Text(title, 14, Mid), Sides(Stack(_number, _detail.MarginOf(0, 1)), _trend).MarginOf(0, 2));
        }
        public void Update(int? value, string detail, Queue<int>? history = null)
        {
            _number.Text = value.HasValue ? value + "%" : "—";
            _detail.Text = detail;
            _trend.Update(value, history);
        }
    }

    private sealed class Trend : FrameworkElement
    {
        private int? _value;
        private int[]? _history;
        public void Update(int? value, Queue<int>? history)
        {
            _value = value; _history = history?.ToArray();
            InvalidateVisual();
        }
        protected override void OnRender(DrawingContext dc)
        {
            if (_history == null)
            {
                var outline = new Pen(_value.HasValue ? Mid : Line, 2);
                dc.DrawRoundedRectangle(null, outline, new Rect(19, 7, 62, 31), 4, 4);
                dc.DrawRoundedRectangle(outline.Brush, null, new Rect(88, 16, 3, 13), 2, 2);
                if (_value.HasValue)
                    dc.DrawRectangle(Mid, null, new Rect(23, 11, 54 * _value.Value / 100.0, 23));
                return;
            }
            dc.DrawLine(new Pen(Line, 1), new Point(1, 43), new Point(89, 43));
            if (_history.Length == 0) return;
            Point At(int i) => new(87 - (_history.Length-1-i)*84.0/47, 41-_history[i]*.36);
            var points = Enumerable.Range(0, _history.Length).Select(At).ToArray();
            var pen = new Pen(Mid, 1.8);
            for (int i=1; i<points.Length; i++) dc.DrawLine(pen, points[i-1], points[i]);
        }
    }
}
