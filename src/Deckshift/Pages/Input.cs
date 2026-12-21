using Deckshift.Windows;

namespace Deckshift;

internal sealed partial class ControllerWindow
{
    internal void InputDialog()
    {
        var devices = new StackPanel();
        var status = Note("Connect a wired PS3 pad or a PS2 controller with a USB adapter. Enable analog mode on the controller.", 14);
        var scan = Btn("Scan USB pads", () => { }, "refresh");
        var builtIn = Btn(_config.Source.External ? "Use Deck" : "Selected", () => SetInput(new()),
            _config.Source.External ? "game" : "check", !_config.Source.External);
        scan.Click += async (_, _) =>
        {
            scan.IsEnabled = false;
            devices.Children.Clear();
            status.Text = "Checking Windows gamepads…";
            try
            {
                var pads = await Task.Run(ExternalTransport.List);
                foreach (var pad in pads)
                {
                    var choice = Btn(pad.Label, () => ConfigurePad(pad), ghost: true);
                    choice.Padding = Space(12, 12);
                    choice.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                    choice.BorderBrush = Line;
                    choice.Content = Sides(Stack(Text(pad.Name, 15, High, true),
                        Note($"{pad.Vendor:X4}:{pad.Product:X4}   ·   " + (pad.IsPs3 ? "PS3 USB" : "Windows HID"))),
                        Ui.Icon(pad.Id == _config.Source.Id ? "check" : "right", 18, Accent), Tile("game").MarginOf(0, 0, 14));
                    devices.Children.Add(choice.MarginOf(0, 0, 0, 8));
                }
                status.Text = pads.Count == 0
                    ? "No compatible USB gamepad found. Connect a PS2 adapter or a wired PS3 pad and scan again."
                    : "Choose the controller to read. Check its buttons in Input tester after selecting a layout.";
            }
            catch (Exception ex) { status.Text = "Windows couldn’t list the gamepads. " + ex.Message; }
            finally { scan.IsEnabled = true; }
        };
        Sheet("Input device", Stack(Sides(Stack(Head("Steam Deck", 17), Note("Built-in buttons, pads, sticks and gyro.").MarginOf(0, 3)), builtIn),
            Divider(16), Sides(Head("Physical PS2 or PS3", 17), scan), status.MarginOf(0, 9, 0, 15), devices,
            Note("For a physical controller in classic Vice City, try the PC keys preset. Select + Start opens quick settings. Select + L3 corrects driving mode.").MarginOf(0, 5),
            Row(Btn("Vice City presets", ViceCityDialog, "profiles"),
                Btn("Windows gamepads", () => Try(() => Suite.Open("joy.cpl")), "out", ghost: true).MarginOf(8)).MarginOf(0, 17)), 572);
    }

    private void ConfigurePad(ExternalDevice pad)
    {
        bool same = pad.Id == _config.Source.Id;
        bool swap = same && _config.Source.SwapRightAxes;
        bool feedback = same && _config.Source.Vibration;
        var box = Stack(Note("Choose the layout that matches the buttons Windows reports. Use Input tester to check Cross → A, Circle → B, Square → X and Triangle → Y.", 14).MarginOf(0, 0, 0, 13));
        void Choice(InputLayout layout, string name, string detail)
        {
            var choice = Btn(name, () => SetInput(new InputSource(layout, pad.Id, pad.Name, swap, feedback)), ghost: true);
            choice.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            choice.BorderBrush = Line;
            choice.Content = Sides(Stack(Text(name, 15, High, true), Note(detail).MarginOf(0, 3)),
                Ui.Icon(same && _config.Source.Layout == layout ? "check" : "right", 18, Accent));
            box.Children.Add(choice.MarginOf(0, 0, 0, 8));
        }
        if (pad.IsPs3) Choice(InputLayout.PS3Usb, "DualShock 3 · USB", "Wired report with analog trigger pressure");
        Choice(InputLayout.PS2Triangle, "PS2 · Triangle first", "1 Triangle, 2 Circle, 3 Cross, 4 Square");
        Choice(InputLayout.PS2Square, "PS2 · Square first", "1 Square, 2 Cross, 3 Circle, 4 Triangle");
        Choice(InputLayout.PS2Circle, "PS2 · Circle first", "1 Circle, 2 Cross, 3 Square, 4 Triangle");
        Choice(InputLayout.PS3Buttons, "PS3 · Windows HID", "13 Triangle, 14 Circle, 15 Cross, 16 Square");
        box.Children.Add(Setting("Swap right stick axes", "For USB adapters with reversed X and Y.",
            Switch("Swap right stick axes", swap, value => swap = value)).MarginOf(0, 8));
        box.Children.Add(Setting("Allow vibration", "Requires a compatible wired DualShock 3 or a Windows force-feedback adapter. SDC requests exclusive access to force feedback while active.",
            Switch("Allow vibration", feedback, value => feedback = value)).MarginOf(0, 12));
        Sheet(pad.Name, box, 548);
    }

    private void SetInput(InputSource source)
    {
        source.Validate();
        if (_config.Source.Id != source.Id) _config.ExternalZero = new();
        _config.Source = source;
        Dismiss();
        Changed(true);
        _host?.Reconnect();
        Toast("Using " + source.Name + ".");
    }
}
