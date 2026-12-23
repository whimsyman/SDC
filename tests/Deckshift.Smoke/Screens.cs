using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Deckshift;
using Deckshift.Desktop;
using Deckshift.Windows;
using Deckshift.Core;
using Deckshift.Controls;
using System.Windows.Input;

internal static partial class Program
{
    private static void Screens()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
        Ui.LoadTheme(false);
        var controller = new ControllerWindow(() => { }, true);
        Prepare(controller);
        WindowSwitching(controller);
        foreach (var page in new[] { "home", "mapping", "sticks", "pads", "feel", "test", "profiles", "settings", "health" })
        {
            controller.Navigate(page); Capture(controller, "sdc-" + page);
        }
        controller.ShowFeel(true); Capture(controller,"sdc-haptics");
        controller.Navigate("home");
        controller.RenderLive(new LiveState(Raw: new DeckState { RightStick = new(.78f, .63f), Buttons = DeckButton.X }));
        Capture(controller, "sdc-x-pressed");
        CheckDeck(controller);
        controller.RenderLive(new LiveState());
        controller.Width = 850; controller.Height = 496;
        Capture(controller, "sdc-handheld");
        CheckDeck(controller);
        controller.RenderLive(new LiveState(true, true, "Windows", Connecting: true));
        Capture(controller, "sdc-connecting");
        Require(Children<TextBlock>(controller).Any(t => t.Text.StartsWith("Connecting ")), "Missing gamepad setup status.");
        controller.RenderLive(new LiveState());
        controller.Navigate("health"); Capture(controller, "health-handheld");
        controller.SignalDetails(); Capture(controller, "sdc-diagnostics"); controller.Dismiss();
        controller.BlackOpsDialog(); Capture(controller, "sdc-black-ops"); controller.Dismiss();
        foreach (bool hidden in new[] { false, true })
        {
            string name = hidden ? "sdc-steam-hidden" : "sdc-steam-shared";
            (controller.Steam.Open, controller.Steam.DeckHidden) = (true, hidden);
            controller.SteamAccessDialog(); Capture(controller, name); controller.Dismiss();
            controller.Navigate("health"); Capture(controller, name + "-health");
            controller.SteamHelp(); Capture(controller, name + "-help"); controller.Dismiss();
        }
        controller.Steam.Open = controller.Steam.DeckHidden = false;
        controller.TuneButtons(); Capture(controller, "sdc-response"); controller.Dismiss();
        controller.ReportQuestion(); Capture(controller, "sdc-report-question"); controller.Dismiss();
        controller.ProblemDialog(); Capture(controller, "sdc-problem"); controller.Dismiss();
        controller.ReportPreview(); Capture(controller, "sdc-report-preview"); controller.Dismiss();
        controller.ShowFeel(false); Capture(controller, "pointer-handheld");
        Button FindButton(string name) => Children<Button>(controller).First(x =>
            System.Windows.Automation.AutomationProperties.GetName(x) == name);
        Slider FindSlider(string name) => Children<Slider>(controller).First(x =>
            System.Windows.Automation.AutomationProperties.GetName(x) == name);
        void Press(string name)
        {
            controller.UpdateLayout();
            Require(controller.RouteKey(Key.Enter, FindButton(name)), "Could not activate " + name);
            controller.UpdateLayout();
        }
        Press("Steady");
        Require(FindSlider("Trackpad").Value == 78 && FindSlider("Mouse stick deadzone").Value == 20,
            "Controller activation did not change the pointer preset.");
        Press("Balanced");
        Press("Haptics");
        controller.AdjustHaptics(-5);
        controller.UpdateLayout();
        Require(FindSlider("Master").Value == 75, "Overlay strength did not reach the active profile.");
        controller.AdjustHaptics(5);
        controller.UpdateLayout();
        Require(FindSlider("Master").Value == 80, "Overlay strength could not be restored.");
        Console.WriteLine("Controller activation of pointer presets, haptic tab and overlay adjustment passed.");
        controller.RenderLive(new LiveState(true, true, "USB/IP", Feedback: new(HapticDevice.SteamDeck, default,
            new(176, 176), HapticSource.Test), RecentGame: new(new(180, 98), HapticSource.Game),
            LastGameAt: Environment.TickCount64 - 12000));
        Capture(controller, "haptics-sample");
        Press("Feedback presets");
        Press("Deck touch");
        Require(!controller.DialogOpen && FindSlider("Master").Value == 80, "Feedback preset changed master strength.");
        controller.RenderLive(new LiveState());
        controller.Navigate("home");
        bool toggled = false;
        var probe = Ui.Switch("Probe", false, x => toggled = x);
        Require(controller.RouteKey(Key.Enter, probe) && toggled, "A button toggle on");
        Require(controller.RouteKey(Key.Enter, probe) && !toggled, "A button toggle off");
        Require(controller.RouteKey(Key.Enter, Ui.Btn("Select", () => toggled=true)) && toggled, "A button activate");
        controller.DriverDialog(); Capture(controller, "sdc-driver");
        Require(controller.RouteKey(Key.Escape,null) && !controller.DialogOpen && controller.IsVisible,"B button dismiss");
        controller.InputDialog(); Capture(controller, "sdc-input"); controller.Dismiss();
        controller.Navigate("mapping");
        Require(controller.RouteKey(Key.Escape,null) && controller.Page=="home" && controller.IsVisible,"B returns to overview");
        controller.Navigate("profiles"); Capture(controller, "profiles-handheld");
        Press("New preset"); Capture(controller, "sdc-new-preset");
        var nameField = Children<TextBox>(controller).Single(x => System.Windows.Automation.AutomationProperties.GetName(x) == "Preset name");
        nameField.Text = "My racing game";
        Press("Play style · Standard"); Press("Racing"); Press("Create & link");
        Capture(controller, "sdc-link-game");
        var gameField = Children<TextBox>(controller).Single(x => System.Windows.Automation.AutomationProperties.GetName(x) == "Executable name");
        gameField.Text = "SimulatedRacer";
        Press("Link"); controller.Dismiss();
        controller.ManageLinks(); Capture(controller, "sdc-manage-links");
        Require(Children<TextBlock>(controller).Any(b => b.Text == "SimulatedRacer.exe"), "New game link missing.");
        controller.Dismiss();
        controller.BlackOpsDialog(); Press("Use Xbox"); Press("Link all modes");
        controller.ManageLinks(); controller.UpdateLayout();
        Require(Children<TextBlock>(controller).Count(b => InputRouting.BlackOpsII(b.Text)) == 3, "Black Ops II links missing.");
        controller.Dismiss();
        Console.WriteLine("Custom racing preset, game links and all three Black Ops II links passed via controller navigation.");
        controller.ViceCityDialog(); Capture(controller, "sdc-vice");
        controller.LinkViceCity(VicePreset.PcKeys);
        Require(controller.Page == "home" && !controller.DialogOpen, "Vice City activation");
        controller.Navigate("mapping"); Capture(controller, "sdc-vice-mapping");
        controller.LinkViceCity(VicePreset.PS2);
        Require(controller.DialogOpen, "Preserve existing Vice City links until confirmed");
        controller.Dismiss();
        controller.Stop(); controller.StopUpdates(); controller.Finish();
        Ui.LoadTheme(true);
        var manager = new DeckManager.ManagerWindow(() => { }, true);
        Prepare(manager);
        foreach (var page in new[] { "home", "drivers", "controllers", "fans", "overlay", "settings" })
        {
            manager.Navigate(page); Capture(manager, "manager-" + page);
        }
        manager.Navigate("home");
        manager.Width = 850; manager.Height = 496;
        Capture(manager, "manager-handheld");
        var left = DeckManager.FloatingWindow.Fit(-1920, 0, 0, 1080, 144, 1, 372, 638);
        Require(left.X + left.Width == -14 && left.Width == 558 && left.Y == 14, "Secondary display scaling");
        var small = DeckManager.FloatingWindow.Fit(0, 0, 1280, 800, 144, 3, 372, 638);
        Require(small.Y >= 14 && small.Y + small.Height == 786 && small.X + small.Width == 1266, "Handheld overlay fit");
        // The panel takes the same part of the screen after a game changes the resolution.
        foreach (uint desktopDpi in new uint[] { 96, 120, 144, 192 })
            foreach (var (deskWidth, deskHeight) in new[] { (1280, 800), (1920, 1080), (2560, 1440), (3840, 2160) })
            {
                var desk = new DeckManager.FloatingWindow.Desk(deskHeight, desktopDpi);
                var normal = DeckManager.FloatingWindow.Fit(0, 0, deskWidth, deskHeight, desktopDpi, 1, PanelWidth, PanelHeight, desk);
                foreach (var (w, h) in new[] { (640, 480), (800, 600), (1024, 768), (1280, 720), (1280, 800), (1920, 1080), (3840, 2160) })
                {
                    var game = DeckManager.FloatingWindow.Fit(0, 0, w, h, 96, 1, PanelWidth, PanelHeight, desk);
                    Require(Math.Abs((double)game.Height / h - (double)normal.Height / deskHeight) < .012, $"Panel size at {w}x{h} on {deskWidth}x{deskHeight}");
                    Require(game.X >= 0 && game.Y >= 0 && game.X + game.Width <= w && game.Y + game.Height <= h, "Panel stays on the screen");
                }
            }
        // Windows reports a small desktop for a moment while a screen drops out.
        var real = new DeckManager.FloatingWindow.Desk(1080, 144);
        Require(DeckManager.FloatingWindow.Usual(768, 1080, 144, real) == real, "The panel keeps its size while a screen drops out");
        Require(DeckManager.FloatingWindow.Usual(768, 1080, 96, default) == new DeckManager.FloatingWindow.Desk(1080, 96), "Also right after starting");
        Require(DeckManager.FloatingWindow.Usual(1080, 720, 96, real) == real, "A game with a lower resolution");
        Require(DeckManager.FloatingWindow.Usual(720, 1080, 96, new(720, 96)) == new DeckManager.FloatingWindow.Desk(720, 96), "A game with a higher resolution");
        Prepare(manager.Panel, PanelWidth, PanelHeight);
        Capture(manager.Panel, "quick-settings");
        manager.Panel.Navigate(Signal.PanelDown);
        manager.Panel.Navigate(Signal.PanelBack);
        Require(!manager.Panel.IsVisible,"Dismiss overlay by B");
        manager.Stop(); manager.StopUpdates(); manager.Finish();
        // Fixture for layout coverage only. Production readings always come from Windows.
        var oled = new DeckManager.ManagerState(DeckModel.Oled,
            new DeckManager.SystemReadings(31,52,87,true,42,false,68,DeckManager.PowerMode.Balanced,
                new DeckManager.FanState(DeckManager.FanMode.Firmware,false),2740,58,"Speakers (Steam Deck)",15.3), "Standard");
        for (int i=0;i<48;i++)
        {
            oled.CpuHistory.Enqueue((int)(30 + 10*Math.Sin(i/3.0) + 6*Math.Sin(i*1.35)));
            oled.RamHistory.Enqueue((int)(49 + Math.Cos(i/4.0)*3));
        }
        var populated = new DeckManager.ManagerWindow(() => { },oled);
        Prepare(populated,850,496);
        Capture(populated,"manager-sample");
        populated.Navigate("drivers"); Capture(populated,"manager-oled-drivers");
        Prepare(populated.Panel, PanelWidth, PanelHeight);
        foreach (string tab in new[] { "quick", "controls", "system", "tools" })
        {
            Capture(populated.Panel, "panel-" + tab);
            Require(Children<ScrollViewer>(populated.Panel).All(s => s.ScrollableHeight < 1), "Quick settings tab fits: " + tab);
            foreach (var line in Children<Button>(populated.Panel))
            {
                var corner = line.TranslatePoint(new Point(line.ActualWidth, line.ActualHeight), (UIElement)populated.Panel.Content);
                Require(corner.X <= PanelWidth && corner.Y <= PanelHeight, "Quick settings row is cut off: " + tab);
            }
            foreach (var side in new[] { Signal.PanelRight, Signal.PanelLeft }) populated.Panel.Navigate(side);
            populated.Panel.Navigate(Signal.PanelNextTab);
        }
        populated.Stop(); populated.StopUpdates(); populated.Finish();
        app.Shutdown();
    }

    private const int PanelWidth = DeckManager.QuickPanel.BaseWidth, PanelHeight = DeckManager.QuickPanel.BaseHeight;

    private static IEnumerable<T> Children<T>(DependencyObject source) where T:DependencyObject
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(source);i++)
        {
            var child=VisualTreeHelper.GetChild(source,i);
            if(child is T instance) yield return instance;
            foreach(var next in Children<T>(child)) yield return next;
        }
    }

    private static void CheckDeck(ControllerWindow window)
    {
        var deck=Children<DeckView>(window).Single();
        double scale=Math.Min(Math.Min(deck.MaxDrawingWidth,deck.ActualWidth-8)/800,deck.ActualHeight/342);
        Point Position(double x,double y)=>new(deck.ActualWidth/2+(x-400)*scale,deck.ActualHeight/2+(y-171)*scale);
        foreach (var (x,y,r,button) in new[]{ (663,111,31,DeckButton.R3),(708,76,15,DeckButton.X),
            (737,47,15,DeckButton.Y),(766,76,15,DeckButton.B),(737,105,15,DeckButton.A) })
        {
            for (int dx=-r;dx<=r;dx++) for(int dy=-r;dy<=r;dy++)
                if(dx*dx+dy*dy<=r*r) Require(deck.Find(Position(x+dx,y+dy))==button,"Incorrect click target "+button);
        }
        Require(deck.Find(Position(690,90))==DeckButton.None,"X and right stick require an unassigned gap");
        Console.WriteLine("All visible right-stick and A/B/X/Y hit targets passed at scale "+scale);
    }

    private static void Prepare(Window window, double width = 1170, double height = 744)
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -4500; window.Top = -4500;
        window.ShowInTaskbar = false; window.ShowActivated = false;
        window.Width = width; window.Height = height;
        window.Show();
    }

    private static void Capture(Window window, string name)
    {
        window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
        window.UpdateLayout();
        var source = (FrameworkElement)window.Content;
        double dpi = window.Width < 900 ? 144 : 96;
        var rtb = new RenderTargetBitmap((int)Math.Round(window.ActualWidth * dpi / 96), (int)Math.Round(window.ActualHeight * dpi / 96), dpi, dpi, PixelFormats.Pbgra32);
        rtb.Render(source);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(rtb));
        Directory.CreateDirectory("artifacts/screens");
        using var stream = File.Create("artifacts/screens/" + name + ".png");
        png.Save(stream);
        Console.WriteLine($"Rendered {name} ({rtb.PixelWidth} × {rtb.PixelHeight}).");
    }
}
