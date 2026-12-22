using System.Windows.Input;
using System.Windows.Threading;

namespace DeckManager;

/// <summary>The menu behind •••. Four short tabs, all usable with the D-pad, A, B, L1 and R1.</summary>
internal sealed class QuickPanel : FloatingWindow
{
    internal const int BaseWidth = 404, BaseHeight = 612;
    private readonly PanelLease _lease = new();
    private readonly ManagerState _model;
    private readonly MiniStats _hud;
    private readonly Action<string> _open;
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromMilliseconds(160) };
    private readonly TextBlock _game = Head("Desktop", 19), _controls = Text("", 13, Mid), _clock = Text("", 14, High, true), _battery = Text("", 13, Mid);
    private readonly TextBlock _hint = Text("", 13, Mid, false, true);
    private readonly ContentControl _tabs = new() { Focusable = false }, _page = new() { Focusable = false };
    private readonly int[] _last = new int[4];
    private List<Entry> _rows = [];
    private List<Action> _live = [];
    private int _tab;
    private long _hintUntil;
    private bool _opening, _blocked;

    private static readonly (string Icon, string Name)[] Tabs = [("dash", "Quick"), ("game", "Controls"), ("speed", "System"), ("out", "Tools")];

    // One selectable line. Adjust gets -1 or 1 for left and right, and 0 for A.
    private sealed class Entry(Button button, TextBlock value, Func<string> read, Action<int> adjust, ProgressBar? bar, Func<int?>? level)
    {
        public Button Button => button;
        public Action<int> Adjust => adjust;
        public void Update()
        {
            value.Text = read();
            if (bar != null) bar.Value = level!() ?? 0;
        }
    }

    public bool FanAcknowledged { get; set; }
    internal string HintText => _hint.Text;
    private SdcStatus? Sdc => _model.Sdc;

    public QuickPanel(ManagerState model, MiniStats hud, Action<string> open) : base(false)
    {
        _model = model; _hud = hud; _open = open;
        Title = "Deck Manager quick settings";
        _battery.Margin = new Thickness(0, 3, 0, 0);
        _clock.HorizontalAlignment = _battery.HorizontalAlignment = HorizontalAlignment.Right;
        PreviewKeyDown += (_, e) =>
        {
            Signal? key = e.Key switch
            {
                Key.Up => Signal.PanelUp, Key.Down => Signal.PanelDown, Key.Left => Signal.PanelLeft,
                Key.Right => Signal.PanelRight, Key.Enter => Signal.PanelAccept, Key.Escape => Signal.PanelBack,
                Key.Tab => Keyboard.Modifiers == ModifierKeys.Shift ? Signal.PanelPreviousTab : Signal.PanelNextTab,
                Key.PageUp => Signal.PanelPreviousTab, Key.PageDown => Signal.PanelNextTab, _ => null
            };
            if (key.HasValue) { e.Handled = true; if (!e.IsRepeat || e.Key != Key.Enter) Navigate(key.Value); }
        };
        var header = Sides(Stack(_game, _controls.MarginOf(0, 4)), Stack(_clock, _battery), Tile("game", 44).MarginOf(0, 0, 13));
        var close = Btn("Close", DismissPanel, "x", ghost: true);
        close.MinHeight = 30; close.Padding = Space(8, 3); close.FontSize = 13;
        var footer = Stack(Divider(11), Sides(_hint, close));
        DockPanel.SetDock(header, Dock.Top); DockPanel.SetDock(footer, Dock.Bottom); DockPanel.SetDock(_tabs, Dock.Top);
        var body = new DockPanel { LastChildFill = true };
        body.Children.Add(header); body.Children.Add(_tabs); body.Children.Add(footer); body.Children.Add(_page);
        _page.VerticalContentAlignment = VerticalAlignment.Top;
        var card = Box(body, Paint("#11151E"), 17, 0, Paint("#45435E"));
        card.Padding = new Thickness(20, 19, 20, 13);
        card.Width = BaseWidth; card.Height = BaseHeight;
        Content = new Viewbox { Child = card };
        _model.Updated += Update;
        _refresh.Tick += (_, _) => { if (_model.ReadSdc()) Update(); };
        Closed += (_, _) => { _refresh.Stop(); if (!model.Preview) _lease.Set(false); _lease.Dispose(); };
        ShowTab(0);
    }

    public void Hint(string text) { _hint.Text = text; _hint.Foreground = Accent; _hintUntil = Environment.TickCount64 + 4500; }
    private void OpenPage(string page) { DismissPanel(false); _open(page); }

    private void Ask(Signal signal, bool close = false)
    {
        try
        {
            if (close) { DismissPanel(false); Suite.Request(signal); }
            else if (!Suite.Send(signal)) Hint("Start SDC to use this.");
        }
        catch (Exception ex) { Hint(ex.Message); }
    }

    private void Launch(string file, params string[] args)
    {
        DismissPanel();
        try { Suite.Open(file, args); }
        catch (Exception ex) { Suite.Log("Quick settings. " + ex.Message); }
    }

    internal void ShowTab(int tab)
    {
        _tab = (tab + Tabs.Length) % Tabs.Length;
        _rows = [];
        _live = [];
        var list = new StackPanel();
        switch (_tab)
        {
            case 0: Quick(list); break;
            case 1: Controls(list); break;
            case 2: SystemPage(list); break;
            default: Tools(list); break;
        }
        _page.Content = list;
        var strip = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
        for (int i = 0; i < Tabs.Length; i++)
        {
            int index = i;
            bool on = i == _tab;
            var button = Btn(Tabs[i].Name, () => ShowTab(index), ghost: true);
            button.Content = Row(Ui.Icon(Tabs[i].Icon, 16, on ? Accent : Mid).MarginOf(0, 0, 7), Text(Tabs[i].Name, 13, on ? High : Mid, on));
            button.Background = on ? ColorOf("Tint") : Clear;
            button.Padding = Space(4, 6); button.MinHeight = 38;
            strip.Children.Add(button);
        }
        _tabs.Content = Box(strip, Paint("#0C1017"), 11, 3, Line).MarginOf(0, 16, 0, 12);
        Select(_last[_tab]);
        Update();
    }

    private void Add(StackPanel list, string icon, string label, Func<string> read, Action<int> adjust, Func<int?>? level = null, Action<int>? set = null, bool arrows = true)
    {
        int index = _rows.Count;
        var value = Text("", 14, Accent, true);
        value.MaxWidth = 196;
        var side = arrows ? Row(Ui.Icon("left", 13, Low).MarginOf(0, 0, 7), value, Ui.Icon("right", 13, Low).MarginOf(7)) : Row(value, Ui.Icon("right", 14, Low).MarginOf(8));
        var row = Stack(Sides(Text(label, 15, High, true), side, Ui.Icon(icon, 18, Mid).MarginOf(0, 0, 12)));
        ProgressBar? bar = null;
        if (level != null) row.Children.Add((bar = new ProgressBar { Height = 6 }).MarginOf(0, 11, 0, 0));
        var button = Btn(label, () => { Select(index); adjust(0); }, ghost: true);
        button.MinHeight = level != null ? 63 : 47;
        button.Padding = Space(14, 9);
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.Content = row;
        if (set != null)
            button.PreviewMouseLeftButtonDown += (_, e) =>
            {
                var at = e.GetPosition(button);
                if (at.Y < 34) return;
                Select(index);
                set((int)Math.Round(Math.Clamp((at.X - 14) / (button.ActualWidth - 28), 0, 1) * 100));
                e.Handled = true;
            };
        _rows.Add(new Entry(button, value, read, adjust, bar, level));
        list.Children.Add(button.MarginOf(0, 0, 0, 5));
    }

    private static string OnOff(bool? on) => on switch { true => "On", false => "Off", _ => "Start SDC" };

    private void Volume(StackPanel list) => Add(list, "volume", "Volume",
        () => _model.Current.Volume is not int v ? "Unavailable" : _model.Current.Muted ? "Muted" : v + "%",
        d =>
        {
            if (_model.Current.Volume is not int v) { Hint("Check the Windows audio device."); return; }
            if (d == 0) _model.ChangeVolume(null, !_model.Current.Muted);
            else _model.ChangeVolume(Math.Clamp(v + d * _model.Settings.Step, 0, 100), false);
        }, () => _model.Current.Volume, v => _model.ChangeVolume(v, false));

    private void Vibration(StackPanel list) => Add(list, "vibe", "Vibration",
        () => Sdc?.Haptics is not int level ? "Start SDC" : level == 0 ? "Muted" : level + "%",
        d => { if (d == 0) Ask(Signal.OpenHaptics, true); else Ask(d < 0 ? Signal.HapticsDown : Signal.HapticsUp); }, () => Sdc?.Haptics);

    private void Controller(StackPanel list) => Add(list, "game", "Controller",
        () => Sdc == null ? "Start SDC" : Sdc.Controller,
        d => { if (Sdc?.Output == OutputKind.SteamInput) Ask(Signal.OpenProfiles, true); else Ask(d < 0 ? Signal.PreviousController : Signal.NextController); });

    private void Power(StackPanel list) => Add(list, "bolt", "Power",
        () => _model.Current.Power?.ToString() ?? "Unavailable",
        d =>
        {
            if (_model.Current.Power is not PowerMode mode) { Hint("Windows power modes unavailable."); return; }
            _model.ChangePower((PowerMode)(((int)mode + (d < 0 ? 2 : 1)) % 3));
        });

    private void Stats(StackPanel list) => Add(list, "pulse", "Stats strip", () => OnOff(_hud.IsVisible), d =>
    {
        if (d == 0 || _hud.IsVisible != (d > 0)) _hud.Toggle();
        Update();
    });

    private void KeyboardRow(StackPanel list) => Add(list, "keyboard", "On-screen keyboard", () => "Open", d => { if (d == 0) Launch("osk.exe"); }, arrows: false);

    private void Report(StackPanel list) => Add(list, "warning", "Report a problem", () => "Send", d =>
    {
        if (d != 0) return;
        Ask(Signal.ReportProblem, true);
    }, arrows: false);

    private void Quick(StackPanel list)
    {
        Volume(list);
        Add(list, "light", "Brightness", () => _model.Current.Brightness is int v ? v + "%" : "Unavailable",
            d =>
            {
                if (_model.Current.Brightness is not int v) { Hint("No adjustable screen detected."); return; }
                _model.ChangeBrightness(Math.Clamp(v + (d == 0 ? 1 : d) * _model.Settings.Step, 1, 100));
            }, () => _model.Current.Brightness, v => _model.ChangeBrightness(Math.Max(1, v)));
        Vibration(list); Controller(list); Power(list); Stats(list); KeyboardRow(list);
    }

    private void Controls(StackPanel list)
    {
        Controller(list);
        Add(list, "check", "Fit every game", () => OnOff(Sdc?.Automatic), _ => Ask(Signal.ToggleAutomatic));
        Add(list, "profiles", "Profile", () => Sdc?.Profile ?? "Start SDC",
            d => { if (d == 0) Ask(Signal.OpenProfiles, true); else Ask(d < 0 ? Signal.PreviousProfile : Signal.NextProfile); });
        Add(list, "target", "Mouse", () => Sdc == null ? "Start SDC" : Sdc.SdcMouse ? "SDC mouse" : "Deck’s own mouse", _ => Ask(Signal.ToggleMouse));
        Vibration(list);
        Add(list, "refresh", "Reconnect controller", () => "Run", d => { if (d == 0) { Ask(Signal.ReconnectController); Hint("Reconnecting the controller…"); } }, arrows: false);
        Report(list);
    }

    private void SystemPage(StackPanel list)
    {
        Border Reading(string label, Func<SystemReadings, int?> read, string unit)
        {
            var value = Text("", 17, High, true);
            _live.Add(() => value.Text = read(_model.Current) is int number ? number + unit : "–");
            return Box(Stack(Text(label, 12.5, Mid), value.MarginOf(0, 3)), Paint("#0C1017"), 10, 10, Line);
        }
        var top = Columns(Reading("CPU", s => s.Cpu, "%"), Reading("Memory", s => s.Memory, "%"), 7);
        var next = Columns(Reading("Temperature", s => s.Temp, " °C"), Reading("Fan", s => s.Rpm, " RPM"), 7);
        list.Children.Add(top.MarginOf(0, 0, 0, 7)); list.Children.Add(next.MarginOf(0, 0, 0, 10));
        Power(list);
        Add(list, "fan", "Fan mode", () => _model.FanPending ? "Applying…" : _model.Current.Fan == null ? "Set up" : ManagerState.FanName(_model.Current.Fan?.Mode), d =>
        {
            if (_model.Current.Fan is not FanState fan || !_model.IsDeck) { OpenPage("fans"); return; }
            var modes = new[] { FanMode.Firmware, FanMode.SteamOS, FanMode.Maximum };
            var wanted = modes[(Array.IndexOf(modes, fan.Mode) + (d < 0 ? 2 : 1)) % 3];
            if (wanted != FanMode.Firmware && !FanAcknowledged) { OpenPage("fans"); return; }
            _model.ChangeFan(wanted);
        });
        Stats(list);
        string[] corners = ["Top left", "Top right", "Bottom left", "Bottom right"];
        Add(list, "screen", "Stats position", () => corners[_model.Settings.HudCorner], d =>
        {
            _model.Settings.HudCorner = (_model.Settings.HudCorner + (d < 0 ? 3 : 1)) % 4;
            _model.Changed();
            if (_hud.IsVisible) { _hud.Toggle(); _hud.Toggle(); }
            Update();
        });
    }

    private void Tools(StackPanel list)
    {
        KeyboardRow(list);
        Add(list, "copy", "Screenshot", () => "Take", d => { if (d == 0) { DismissPanel(); Ask(Signal.Screenshot); } }, arrows: false);
        Add(list, "panel", "Switch app", () => "Open", d => { if (d == 0) Launch("explorer.exe", "shell:::{3080F90E-D7AD-11D9-BD95-0000947B0257}"); }, arrows: false);
        Add(list, "screen", "Show desktop", () => "Open", d => { if (d == 0) Launch("explorer.exe", "shell:::{3080F90D-D7AD-11D9-BD95-0000947B0257}"); }, arrows: false);
        Add(list, "game", "SDC", () => "Open", d => { if (d == 0) Ask(Signal.ShowController, true); }, arrows: false);
        Add(list, "sliders", "Deck Manager", () => "Open", d => { if (d == 0) OpenPage("home"); }, arrows: false);
        Report(list);
    }

    public async void Toggle(bool direct = false)
    {
        if (IsVisible) { DismissPanel(); return; }
        if (_opening) return;
        if (!direct && _model.Settings.OverlayMode == OverlayMode.XboxGameBar)
        {
            Suite.Open("ms-gamebar://launch/");
            return;
        }
        Opacity = _model.Settings.Opacity / 100.0;
        _model.ReadSdc();
        ShowTab(0); Select(0);
        bool exclusive = IsExclusive();
        Place(_model.Settings.OnLeft ? 0 : 1, BaseWidth, BaseHeight, _model.Settings.FollowDisplay);
        _refresh.Start();
        _model.Poll();
        if (_blocked) Hint("Your last game hid this. Set it to borderless.");
        _blocked = false;
        if (!exclusive) { _lease.Set(true); return; }
        // The Deck's buttons move to the panel only once it can really be seen.
        _opening = true;
        try
        {
            var room = await ShareScreen();
            if (!IsVisible) return;
            bool shown = room != GameScreen.Result.Refused || await AppearOverGame();
            if (!IsVisible) return;
            if (shown)
            {
                _lease.Set(true);
                if (room == GameScreen.Result.Switched) Hint("This game is now borderless, so the menu can stay on top.");
                else if (SteppedAside) Hint("This game had to step aside. Set it to borderless.");
                return;
            }
            _blocked = true;
            DismissPanel();
            Suite.Log("Quick settings. This game kept the whole screen to itself.");
        }
        finally { _opening = false; }
    }

    public void DismissPanel() => DismissPanel(true);

    public void DismissPanel(bool restore)
    {
        _refresh.Stop();
        // The game gets the keyboard back before its buttons, so SDC never sees Deck Manager in front.
        try { if (IsVisible) HidePanel(restore); }
        finally { if (!_model.Preview) _lease.Set(false); }
    }

    private void Select(int index)
    {
        if (_rows.Count == 0) return;
        index = (index + _rows.Count) % _rows.Count;
        _last[_tab] = index;
        for (int i = 0; i < _rows.Count; i++)
        {
            _rows[i].Button.Background = i == index ? ColorOf("Tint") : ColorOf("Panel");
            _rows[i].Button.BorderBrush = i == index ? Accent : Line;
        }
    }

    public void Navigate(Signal command)
    {
        if (!IsVisible) return;
        int index = _last[_tab];
        switch (command)
        {
            case Signal.PanelBack: DismissPanel(); break;
            case Signal.PanelUp: Select(index - 1); break;
            case Signal.PanelDown: Select(index + 1); break;
            case Signal.PanelLeft: _rows[index].Adjust(-1); break;
            case Signal.PanelRight: _rows[index].Adjust(1); break;
            case Signal.PanelAccept: _rows[index].Adjust(0); break;
            case Signal.PanelNextTab: ShowTab(_tab + 1); break;
            case Signal.PanelPreviousTab: ShowTab(_tab - 1); break;
        }
    }

    private void Update()
    {
        var value = _model.Current;
        _clock.Text = DateTime.Now.ToString("t");
        _battery.Text = value.Battery is int b ? b + "%" + (value.OnAc ? " · charging" : "") : value.OnAc ? "AC power" : "";
        _game.Text = Sdc?.Game ?? "Quick settings";
        _controls.Text = Sdc == null ? "SDC isn’t running" : Sdc.Paused ? "SDC is paused" : Sdc.Controller + (Sdc.Reason != null ? "  ·  Picked for this game" : "");
        _controls.ToolTip = Sdc?.Reason;
        foreach (var row in _rows) row.Update();
        foreach (var reading in _live) reading();
        if (Environment.TickCount64 <= _hintUntil) return;
        _hint.Text = "L1 R1  Tabs     A  Select     B  Close";
        _hint.Foreground = Mid;
    }
}
