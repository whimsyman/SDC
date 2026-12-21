using System.ComponentModel;
using Microsoft.Win32;

namespace DeckManager;

internal sealed partial class ManagerWindow
{
    private string? _driverFolder;
    private Dictionary<string,string>? _versions;
    private bool _scanning, _scanFailed;
    private const string OledInfo = "OLED Bluetooth needs the BIOS from SteamOS 3.6.9 or later. Bluetooth audio is output only.";
    private const string FanRisk = "Steam Deck Tools uses experimental hardware access for custom fan modes. This can conflict with anti-cheat and affect cooling. Use firmware control for protected games and stop if temperatures rise. Never disable Windows security.";

    private static string PackageSize(long size) => size >= 1048576 ? $"{size / 1048576d:0.#} MB" : $"{size / 1024d:0} KB";
    private static bool NeedsUpdate(DriverPackage p, Dictionary<string, string> installed) =>
        !installed.TryGetValue(p.Id, out var value) || !Version.TryParse(value, out var version) || version < Version.Parse(p.Version);

    private async void Scan()
    {
        if (_scanning || !_state.IsDeck || _state.Preview) return;
        _scanning = true; _scanFailed = false;
        try { _versions = await Task.Run(() => MachineInfo.DriverVersions(_state.Model)); }
        catch (Exception ex) { _scanFailed = true; Suite.Log("Driver scan. " + ex); }
        finally
        {
            _scanning = false;
            if (Page == "drivers" && !DialogOpen && IsLoaded) RefreshPage();
        }
    }

    private FrameworkElement Drivers()
    {
        var model = _state.Target;
        var packages = DriverCatalog.For(model, MachineInfo.IsWindows11);
        var local = _state.IsDeck;
        var actions = Row(Btn("Valve guide", () => Try(() => Suite.Open(DriverCatalog.ValveInfo)), "out", ghost:true));
        if (local)
        {
            if (_state.Preview) _versions ??= new();
            if (_versions == null && !_scanFailed) Scan();
            actions.Children.Add(Glyph("refresh", "Scan installed drivers", () => { _versions = null; Scan(); RefreshPage(); }));
        }
        actions.Children.Add(Btn("Download all", () => Download(packages), "download", !local).MarginOf(7));
        if (local)
        {
            var targets = _versions == null ? [] : packages.Where(p => NeedsUpdate(p, _versions)).ToArray();
            var setup = Btn(_scanning ? "Scanning…" : _scanFailed ? "Scan failed" : targets.Length == 0 ? "Up to date" : $"Install ({targets.Length})",
                () => Review(targets), "driver", true).MarginOf(9);
            setup.IsEnabled = targets.Length != 0 && !_scanning && !_scanFailed;
            actions.Children.Add(setup);
        }
        Header(Head("Deck drivers", 29), actions);
        var select = Segments(new[] { (DeckModel.Lcd, "LCD"), (DeckModel.Oled, "OLED") }, model, v =>
        {
            if (local) return;
            _state.Settings.PreferredModel = v; _state.Changed(); RefreshPage();
        });
        select.Width = 186;
        var heading = Card(Stack(
            Setting(local ? MachineInfo.ModelName(model) + "  ·  " + MachineInfo.Os : "Prepare a USB drive",
                local ? "Detected hardware. Install missing or older drivers, or choose a single package." :
                    "Choose the target Deck and save the packages to a folder. Installation requires matching hardware.",
                local ? Btn("Use folder", PickFolder, "folder") : select, "screen"),
            Divider(11),
            Sides(Text(_driverFolder ?? $"Valve for Windows   ·   {packages.Length} packages   ·   {PackageSize(packages.Sum(p => p.Size))}",13,Mid),
                _driverFolder != null ? Glyph("x","Reset folder", () => { _driverFolder = null; RefreshPage(); }) : null,
                Ui.Icon("folder", 16, Mid).MarginOf(0,0,9))), 14);
        heading.ToolTip = _driverFolder;
        var list = new StackPanel();
        foreach (var p in packages)
        {
            if (list.Children.Count > 0) list.Children.Add(Divider(model == DeckModel.Oled ? 5 : 9));
            var desc = "v" + p.Version + "    ·    " + PackageSize(p.Size);
            var action = Row();
            if (local)
            {
                bool present = _versions?.ContainsKey(p.Id) == true;
                string status = _scanning ? "Checking" : _scanFailed ? "Unknown" : !present ? "Not detected" : NeedsUpdate(p, _versions!) ? "Update" : "Installed";
                var badge = Badge(status, status == "Installed" ? "Mint" : "Gold");
                if (present) badge.ToolTip = "Detected v" + _versions![p.Id];
                action.Children.Add(badge.MarginOf(0,0,13));
                action.Children.Add(Btn(status == "Installed" ? "Reinstall" : "Install", () => Review([p])));
            }
            else action.Children.Add(Btn("Download", () => Download([p]), "download", ghost:true));
            var row = Setting(p.Name, desc, action, p.Symbol);
            row.ToolTip = p.FileName;
            list.Children.Add(row);
        }
        var content = Stack(heading);
        if (model == DeckModel.Oled)
            content.Children.Add(Sides(Text(OledInfo, 13, Gold, false, true), null, Ui.Icon("info", 17, Gold).MarginOf(0,0,9)).MarginOf(4, 13, 4));
        content.Children.Add(Card(list, 14).MarginOf(0,14));
        if (local) content.Children.Add(Note("Versions are estimated from active Windows devices. Review the device list after restarting.").MarginOf(2, 10));
        return content;
    }

    private string? SelectFolder(string title)
    {
        var picker = new OpenFolderDialog { Title = title, Multiselect = false };
        return picker.ShowDialog(this) == true ? picker.FolderName : null;
    }
    private void PickFolder()
    {
        if (SelectFolder("Use the folder containing Valve’s ZIP files") is not { } dir) return;
        _driverFolder = dir; RefreshPage();
    }
    private void Download(DriverPackage[] packages)
    {
        if (SelectFolder("Save the verified driver packages here") is { } dir)
            RunPackages(packages, dir, false);
    }

    private void Review(DriverPackage[] packages)
    {
        if (!_state.IsDeck || packages.Length == 0) return;
        var folder = _driverFolder ?? DriverService.Downloads(_state.Model);
        var text = string.Join(", ", packages.Select(p => p.Name)) + ".\n\n" +
            "Save your work and connect power. Deck Manager will check existing files and download missing ones from Valve. Approve each Windows prompt and choose to restart later until all setups finish." +
            (packages.Any(p => p.Id == "bt-oled") ? "\n\n" + OledInfo : "") +
            (_versions != null && packages.Any(p => !NeedsUpdate(p, _versions)) ? "\n\nA detected driver is already this version or newer. Installing may replace it." : "") +
            "\n\nFolder\n" + folder;
        Confirm("Install " + packages.Length + (packages.Length == 1 ? " package?" : " packages?"), text, "Continue", () => RunPackages(packages, folder, true));
    }

    private sealed class ProgressView
    {
        public readonly CancellationTokenSource Cancellation = new();
        public readonly TextBlock Label = Text("Preparing…", 16, High, true, true);
        public readonly TextBlock Detail = Note("",14);
        public readonly ProgressBar Bar = new() { Height = 7, Maximum = 100 };
        public readonly Button Stop;
        public ProgressView()
        {
            Stop = Btn("Cancel", Cancel);
        }
        private void Cancel()
        {
            Stop.IsEnabled = false;
            Cancellation.Cancel();
            Detail.Text = "Stopping before the next step. Finish or cancel any open installer.";
        }
    }

    private async void Job(string title, Func<ProgressView, CancellationToken, Task<string>> run, string? folder = null)
    {
        if (Busy || _state.Preview) return;
        var job = new ProgressView();
        var token = job.Cancellation.Token;
        Busy = true;
        Sheet(title, Stack(job.Label, job.Bar.MarginOf(0, 16, 0, 10),job.Detail,Row(job.Stop).MarginOf(0,20)), 490,job.Stop,false);
        string message;
        string result;
        try
        {
            message = await run(job, token);
            result = "Finished";
        }
        catch (Exception ex) when ((ex is OperationCanceledException && token.IsCancellationRequested) || ex is Win32Exception { NativeErrorCode: 1223 })
        {
            result = "Setup canceled";
            message = "No further steps will run. Completed downloads and installations are kept.";
        }
        catch (Exception ex)
        {
            Suite.Log(title + ". " + ex);
            result = "Couldn’t finish";
            message = job.Label.Text + "\n\n" + (ex is OperationCanceledException ? "The download timed out. Check the connection and retry." : ex.Message)
                + "\n\nCompleted packages are kept. Retry to continue.";
        }
        finally
        {
            job.Cancellation.Dispose();
            Busy = false; Dismiss(); _versions = null; _scanFailed = false;
        }
        if (Dispatcher.HasShutdownStarted) return;
        RefreshPage();
        var buttons = Row(Btn("Done", Dismiss, primary:true));
        if (folder != null && Directory.Exists(folder))
            buttons.Children.Add(Btn("Open folder", () => Try(() => Suite.Open(folder)), "folder").MarginOf(10));
        Sheet(result, Stack(Note(message, 14), buttons.MarginOf(0, 20)));
        if (!IsVisible) Reveal();
    }

    private void RunPackages(DriverPackage[] items, string folder, bool install)
    {
        Job(install ? "Deck driver setup" : "Download drivers", async (view, token) =>
        {
            var downloaded = new List<(DriverPackage Package, string Archive)>();
            long total = items.Sum(p => p.Size);
            long done = 0;
            foreach (var item in items)
            {
                token.ThrowIfCancellationRequested();
                int idx = downloaded.Count;
                long offset = done;
                view.Label.Text = $"Checking {item.Name}  ·  {idx+1} of {items.Length}";
                var progress = new Progress<long>(bytes =>
                {
                    if (token.IsCancellationRequested || downloaded.Count != idx) return;
                    view.Bar.Value = 100d * (offset + bytes) / total;
                    view.Detail.Text = PackageSize(offset+bytes) + "  /  " + PackageSize(total) + "   ·   Verifying SHA-256";
                });
                var path = await DriverFiles.GetAsync(item, folder, progress, token);
                done += item.Size;
                downloaded.Add((item, path));
            }
            token.ThrowIfCancellationRequested();
            if (!install) return $"Verified {items.Length} package(s) from Valve.\n\n{folder}\n\nOn your Deck, open Deck drivers, choose Use folder and select this folder.";
            view.Bar.IsIndeterminate = true;
            view.Detail.Text = "Review each Windows prompt. Finish the current installer before continuing.";
            foreach (var (item, archive) in downloaded)
            {
                token.ThrowIfCancellationRequested();
                view.Label.Text = "Installing " + item.Name;
                int exit = await DriverService.InstallAsync(item, archive, token);
                if (exit == 1641) return "Windows is restarting. Reopen Deck drivers to check for remaining packages.";
                CheckExit(exit);
            }
            return "The installers finished. Restart Windows, then scan Deck drivers to confirm the active versions.";
        }, folder);
    }

    private static void CheckExit(int code)
    {
        if (code == 0 || code == 3010) return;
        if (code == 1602) throw new Win32Exception(1223);
        throw new IOException($"The installer returned code {code}. Review its message and check Windows Device Manager.");
    }

    private void Launch(Installer installer, string message)
    {
        Confirm("Set up " + installer.Name + "?", message, "Start setup", () =>
        {
            Job(installer.Name, async (view, token) =>
            {
                view.Bar.IsIndeterminate = true;
                view.Label.Text = "Verifying " + installer.Name;
                view.Detail.Text = "Follow the installer prompts. If setup has started, use its own Cancel button to stop it.";
                var code = await installer.LaunchAsync(token);
                if (code != 1641) CheckExit(code);
                return installer == Installer.Fan ?
                    "Start Fan Control from Steam Deck Tools. Leave its separate Steam Controller app closed while SDC is running." :
                    "Setup exited. Restart if prompted, then refresh Gamepad drivers and check the virtual device in SDC’s Input tester.";
            });
        });
    }

    private FrameworkElement Controllers()
    {
        var probe = DriverProbe.Detect();
        Header(Head("Gamepad drivers", 29), Btn("Refresh", RefreshPage, "refresh"));
        FrameworkElement Driver(Installer installer, string title, bool installed, string desc, string version, string link, string message)
        {
            var action = installed ? Btn("View release", () => Try(() => Suite.Open(link)), "out") :
                Btn("Set up", () => Launch(installer, message), "download", installer == Installer.UsbIp);
            return Card(Stack(Sides(Row(Head(title), Badge(installed ? "Detected" : "Not detected", installed ? "Mint" : "Mid").MarginOf(12)),
                null, Tile("game").MarginOf(0,0,13)), Note(desc,14).MarginOf(0,12), Divider(14),
                Sides(Row(Text(version, 14, High,true), Text("   ·   " + PackageSize(installer.Size), 13, Mid)), action)));
        }
        return Stack(
            Driver(Installer.UsbIp, "Xbox 360, PS2, PS3, PS4 & PS5", probe.UsbIp,
                "Choose this for all five gamepads. Keep the default install folder for PS2 and PS3 DirectInput. Individual games decide which devices and features they support.",
                "USB/IP for Windows  0.9.8.1", "https://github.com/vadimgrn/usbip-win2/releases/tag/v.0.9.8.1",
                "Install the signed USB/IP virtual USB driver for VIIPER. This requires administrator approval. Review the publisher and prompts. Stop if asked to enable test signing, trust a test certificate or turn off Windows security. Restart if prompted."),
            Driver(Installer.Vigem, "Xbox 360 & PS4", probe.ViGEm,
                "Optional legacy support. The ViGEmBus project is retired. SDC can reuse it for Xbox and PS4 if you already have it. PS2, PS3 and PS5 require USB/IP.",
                "ViGEmBus  1.22.0", "https://github.com/nefarius/ViGEmBus/releases/tag/v1.22.0",
                "ViGEmBus is retired. This older virtual bus only supports Xbox and PS4. Review the Windows prompts. USB/IP alone is sufficient for all five SDC modes.").MarginOf(0, 16),
            Card(Stack(Setting("Windows game controllers", "Check for a virtual gamepad with SDC running.", Btn("Open", () => Try(() => Suite.Open("joy.cpl")), "out"), "target"),
                Divider(), Setting("Steam Input", "To avoid double input, use one mapper per game. SDC can hand off to Steam.", Btn("Open SDC", () => Try(() => Suite.Request(Signal.ShowController)), "game"), "game"))).MarginOf(0,16));
    }

    private FrameworkElement Fans()
    {
        string? executable = Cooling.FanApp;
        Header(Head("Cooling",29), Btn("Fan guide", () => Try(() => Suite.Open("https://github.com/ayufan/steam-deck-tools/blob/main/docs/fan-control.md")), "out"));
        var temp = Head("—",27);
        var rpm = Head("—",27);
        var status = Text("",14,Accent,true);
        var info = Note("");
        var list = new StackPanel();
        var modes = new Dictionary<FanMode, Button>();
        void Mode(FanMode mode, string hint)
        {
            if (list.Children.Count > 0) list.Children.Add(Divider(11));
            var select = Btn("Apply", () =>
            {
                if (mode == FanMode.Firmware || Panel.FanAcknowledged) { _state.ChangeFan(mode); return; }
                Confirm("Enable custom cooling?", FanRisk, "Use " + ManagerState.FanName(mode), () =>
                {
                    Panel.FanAcknowledged = true; _state.ChangeFan(mode);
                });
            });
            select.MinWidth = 98;
            modes.Add(mode,select);
            list.Children.Add(Setting(ManagerState.FanName(mode),hint,select,mode == FanMode.Firmware ? "chip" : mode == FanMode.Maximum ? "speed" : "fan"));
        }
        Mode(FanMode.Firmware, "Let the Deck manage its own cooling. Recommended.");
        Mode(FanMode.SteamOS, "Use the Steam Deck Tools temperature curve.");
        Mode(FanMode.Maximum, "Request maximum cooling. Expect more fan noise.");
        var launch = Btn(executable != null ? "Open Fan Control" : "Get Fan Control", () =>
        {
            if (executable != null) Try(() => Suite.Open(executable));
            else Launch(Installer.Fan, FanRisk + "\n\nThis downloads the full Steam Deck Tools 0.7.4 suite. It depends on the older .NET 6 Desktop Runtime. Leave its startup option off to avoid a second mapper. Open only Fan Control. You can enable its own startup from its tray menu.");
        },executable != null ? "out" : "download");
        launch.IsEnabled = _state.IsDeck;
        _update = s =>
        {
            temp.Text = s.Temp.HasValue ? s.Temp + " °C" : "—";
            rpm.Text = s.Rpm.HasValue ? s.Rpm + " RPM" : "—";
            status.Text = _state.FanPending ? "Waiting for provider…" : ManagerState.FanName(s.Fan?.Mode);
            info.Text = !_state.IsDeck ? "Fan controls require a Steam Deck." :
                _state.FanPending ? "Review any prompts from Fan Control." :
                s.Fan == null ? "Open Steam Deck Tools Fan Control to enable mode changes." :
                s.Fan.Value.HasDriver ? "Fan Control is connected." : "Custom modes may prompt Fan Control to load its hardware driver.";
            foreach (var (mode, button) in modes)
            {
                bool on = Cooling.Confirmed(s.Fan, mode);
                button.IsEnabled = _state.IsDeck && !_state.FanPending && Cooling.CanRequest(s.Fan, mode);
                button.Content = on ? "Current" : "Apply";
                button.Foreground = on ? Accent : High;
                button.Background = on ? ColorOf("Tint") : ColorOf("Raised");
            }
        };
        return Stack(
            Columns(Card(Sides(Stack(Text("CPU temperature",14,Mid),temp),null,Tile("pulse",46).MarginOf(0,0,15))),
                Card(Sides(Stack(Text("Fan speed",14,Mid),rpm),null,Tile("fan",46).MarginOf(0,0,15)))),
            Note("Sensor values appear when reported by a running Libre Hardware Monitor WMI provider.").MarginOf(3,9),
            Card(Stack(Sides(Head("Fan mode"), status),Divider(14), list)).MarginOf(0,16),
            Card(Stack(Sides(Stack(Head("Steam Deck Tools",17), info.MarginOf(0,3)), launch.MarginOf(10)),
                Divider(14), Sides(Text(FanRisk,13,Gold,false,true),null,Ui.Icon("warning",18,Gold).MarginOf(0,0,12)))).MarginOf(0,16));
    }
}
