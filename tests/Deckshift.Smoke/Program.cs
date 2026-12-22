using System.Numerics;
using Deckshift.Core;
using Deckshift.Desktop;
using Deckshift.Windows;

internal static partial class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args is ["--fullscreen-game", var api, var width, var height]) { FullscreenGame(api, int.Parse(width), int.Parse(height)); return 0; }
        if (args.Contains("--fullscreen")) { FullscreenOverlay(args); return 0; }
        Console.WriteLine("Driver enumeration: " + DriverProbe.Detect());
        if (args.Contains("--integration")) Integration();
        if (args.Contains("--download")) VerifyDownload().GetAwaiter().GetResult();
        if (args.Contains("--update-audit")) VerifyUpdates().GetAwaiter().GetResult();
        if (args.Contains("--legacy-devices")) LegacyDevices();
        if (args.Contains("--feedback-devices")) FeedbackDevices();
        if (args.Contains("--xbox-one-device")) XboxOneDevice();
        if (args.Contains("--busy")) BusyProcessor();
        if (args.Contains("--game-controllers")) GameControllers();
        if (args.Contains("--screens")) Screens();
        if (args.Contains("--drivers")) ValidateCatalog(args[Array.IndexOf(args,"--drivers") + 1]).GetAwaiter().GetResult();
        if (args.Contains("--native"))
        {
            DualSenseHaptics();
            foreach (var mode in new[] { OutputKind.Xbox360, OutputKind.DualShock4, OutputKind.DualSense })
            {
                using var pad = new ViiperPad(mode, attach: false);
                var mapper = new Mapper();
                var profile = new Profile { Output = mode };
                for (int i = 0; i < 1000; i++)
                {
                    var state = new DeckState
                    {
                        LeftStick = new(MathF.Sin(i), MathF.Cos(i)), RightTrigger = i / 1000f,
                        Buttons = i % 2 == 0 ? DeckButton.A | DeckButton.LeftPadTouch : DeckButton.R5,
                        Gyro = new(i, -i, 45), Accel = Vector3.UnitY
                    };
                    pad.Submit(mapper.Map(state, profile, .004f), .004f);
                }
                pad.Submit(default, .004f);
                Console.WriteLine($"{mode} accepted 1,000 updates via the native library (no OS attachment).");
            }
        }
        return 0;
    }
}
