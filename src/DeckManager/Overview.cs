using System.Windows.Controls.Primitives;

namespace DeckManager;

internal sealed partial class ManagerWindow
{
    private FrameworkElement Home()
    {
        var name = MachineInfo.ModelName(_state.Model);
        Header(Row(Head("Overview", 29), Badge(name + "   ·   " + MachineInfo.Os, "Accent", false).MarginOf(14)),
            Btn("Quick settings", TogglePanel, "panel", true));
        var cpu = new Metric("Processor", "chip", Accent);
        var memory = new Metric("Memory", "profiles", ColorOf("Mint"));
        var battery = new Metric("Battery", "bolt", Gold);
        var stats = new UniformGrid { Columns = 3, Margin = new Thickness(-7, 0, -7, 0) };
        foreach (var item in new[] { cpu, memory, battery }) stats.Children.Add(item.Card.MarginOf(7, 0, 7));

        var volume = new Level("Volume", "volume", 0, n => _state.ChangeVolume(n, false));
        var brightness = new Level("Brightness", "light", 1, _state.ChangeBrightness);
        var mute = Glyph("volume", "Toggle mute", () => _state.ChangeVolume(null, !_state.Current.Muted), false);
        var audio = Text("", 13, Mid);
        var power = Pick("Power mode", "", _ =>
        {
            if (_state.Current.Power is PowerMode mode)
                Choose("Windows power mode", Enum.GetValues<PowerMode>().Select(m => (m,m.ToString())), mode, _state.ChangePower);
        }, width:160);
        var controls = Card(Stack(
            Sides(Head("Device controls"), Glyph("settings", "Windows settings", () => Navigate("settings"))),
            Divider(8), Sides(volume.Body, mute.MarginOf(12, 9)), audio.MarginOf(0, 2), Divider(10),
            brightness.Body, Divider(10),
            Setting("Power mode", "Windows power plan", power, "bolt")), 16);

        var mode = Text("", 15, High, true);
        var sensors = Text("", 13, Mid);
        var count = DriverCatalog.For(_state.Target, MachineInfo.IsWindows11).Length;
        var links = Card(Stack(
            Sides(Head("System"), Glyph("refresh", "Refresh", _state.Poll)), Divider(12),
            Sides(Stack(mode, sensors.MarginOf(0, 4)), Glyph("right", "Cooling", () => Navigate("fans")), Tile("fan").MarginOf(0,0,12)),
            Divider(14),
            Setting("Deck drivers", _state.IsDeck ? count + " Valve packages" : "Prepare an offline folder", Glyph("right", "Open Deck drivers", () => Navigate("drivers")), "driver"),
            Divider(14),
            Setting("Controller setup", "Xbox and PlayStation output", Glyph("right", "Set up gamepads", () => Navigate("controllers")), "game")
        ));
        var shortcut = Card(Sides(Stack(Head("In-game overlay", 16), Note("Press ••• on your Deck or use the keyboard shortcut.").MarginOf(0, 4)),
            Row(Badge(OverlayHotkey.Choices[_state.Settings.Shortcut], _shortcutAvailable ? "Accent" : "Gold", false),
                Btn("Customize", () => Navigate("overlay"), "sliders").MarginOf(14)),
            Tile("panel", 41).MarginOf(0, 0, 15)), 18);

        _update = s =>
        {
            cpu.Update(s.Cpu, s.Temp == null ? "CPU usage" : $"CPU  ·  {s.Temp} °C", _state.CpuHistory);
            memory.Update(s.Memory, s.TotalRam > 0 ? $"{s.TotalRam:0.#} GB total" : "RAM in use", _state.RamHistory);
            battery.Update(s.Battery, s.OnAc ? "Plugged in" : s.Battery.HasValue ? "On battery" : "No battery signal");
            volume.Update(s.Volume, s.Muted ? "Muted" : null);
            brightness.Update(s.Brightness);
            mute.IsEnabled = s.Volume.HasValue;
            mute.Content = Ui.Icon("volume", 17, s.Muted ? Gold : Mid);
            mute.ToolTip = s.Muted ? "Unmute" : "Mute";
            audio.Text = s.Volume.HasValue ? s.AudioDevice : "No audio device";
            audio.ToolTip = audio.Text;
            power.Content = Sides(Inherit(s.Power?.ToString() ?? "Unavailable"), Ui.Icon("down", 14, Mid));
            power.IsEnabled = s.Power.HasValue;
            mode.Text = s.Fan == null ? "Cooling" : ManagerState.FanName(s.Fan.Value.Mode) + " fan";
            sensors.Text = SensorLabel(s);
        };
        return Stack(stats, Columns(controls, links, 16, 1.22).MarginOf(0,14), shortcut.MarginOf(0,14));
    }

    private static string SensorLabel(SystemReadings s)
    {
        var items = new List<string>();
        if (s.Temp.HasValue) items.Add(s.Temp + " °C");
        if (s.Rpm.HasValue) items.Add(s.Rpm + " RPM");
        return items.Count > 0 ? string.Join("   ·   ", items) : s.Fan.HasValue ? "Fan Control connected" : "Fan setup & sensors";
    }

    private sealed class Level
    {
        private bool _updating;
        private readonly Slider _slider;
        private readonly TextBlock _number = Text("", 14, Accent, true);
        public StackPanel Body { get; }
        public Level(string label, string icon, int min, Action<int> write)
        {
            _slider = new Slider { Minimum = min, Maximum = 100, SmallChange = 1, LargeChange = 5 }.Named(label);
            _slider.ValueChanged += (_, e) => { if (!_updating) write((int)Math.Round(e.NewValue)); };
            Body = Stack(Sides(Text(label, 15, High, true), _number, Ui.Icon(icon, 18, Mid).MarginOf(0,0,10)), _slider);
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
        public Border Card { get; }
        private readonly TextBlock _number = Head("—", 32), _detail = Text("", 13, Mid);
        private readonly Trend _trend;
        public Metric(string title, string icon, Brush color)
        {
            _trend = new Trend(color) { Width = 91, Height = 46, VerticalAlignment = VerticalAlignment.Bottom };
            Card = Ui.Card(Stack(Sides(Text(title, 15, Mid, true), null, Ui.Icon(icon, 19, color).MarginOf(0,0,10)),
                Sides(Stack(_number, _detail.MarginOf(0, 2)), _trend).MarginOf(0, 8)), 15);
        }
        public void Update(int? value, string detail, Queue<int>? history = null)
        {
            _number.Text = value.HasValue ? value + "%" : "—";
            _detail.Text = detail;
            _trend.Update(value, history);
        }
    }

    private sealed class Trend(Brush color) : FrameworkElement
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
            var edge = new Pen(Line, 1);
            if (_history == null)
            {
                var outline = new Pen(_value.HasValue ? color : Line, 2);
                dc.DrawRoundedRectangle(null, outline, new Rect(19, 7, 62, 31), 6, 6);
                dc.DrawRoundedRectangle(outline.Brush, null, new Rect(88, 16, 3, 13), 2, 2);
                if (_value.HasValue)
                    dc.DrawRoundedRectangle(color, null, new Rect(23, 11, 54 * _value.Value / 100.0, 23), 3, 3);
                return;
            }
            for (int i = 0; i < 3; i++) dc.DrawLine(edge, new Point(1, 5+18*i), new Point(89, 5+18*i));
            if (_history.Length == 0) return;
            Point At(int i) => new(87 - (_history.Length-1-i)*84.0/47, 41-_history[i]*.36);
            var points = Enumerable.Range(0, _history.Length).Select(At).ToArray();
            var shade = new LinearGradientBrush(((SolidColorBrush)color).Color, Colors.Transparent, 90) { Opacity = .32 };
            var area = new StreamGeometry();
            using (var stream = area.Open())
            {
                stream.BeginFigure(new Point(points[0].X, 45), true, true);
                stream.PolyLineTo(points, false, false);
                stream.LineTo(new Point(87,45), false, false);
            }
            dc.DrawGeometry(shade, null, area);
            var pen = new Pen(color, 1.8);
            for (int i=1; i<points.Length; i++) dc.DrawLine(pen, points[i-1], points[i]);
            dc.DrawEllipse(color, null, points[^1], 3, 3);
        }
    }
}
