using System.Diagnostics;
using System.Runtime.InteropServices;
using Deckshift.Core;
using Deckshift.Desktop;
using Deckshift.Windows;

internal static partial class Program
{
    // Attaches every output in turn, the way SDC does, and looks for it in the list that Windows'
    // Game Controllers window shows.
    private static void GameControllers()
    {
        var drivers = DriverProbe.Detect();
        foreach (var kind in new[] { OutputKind.Xbox360, OutputKind.XboxOne, OutputKind.PlayStation2, OutputKind.PlayStation3, OutputKind.DualShock4, OutputKind.DualSense })
        {
            var before = Listed();
            var time = Stopwatch.StartNew();
            string[] added = [];
            using (var pad = ControllerHost.CreatePad(kind, drivers, default))
            {
                SpinWait.SpinUntil(() => { Thread.Sleep(60); pad.Submit(default, .004f); return (added = Listed().Where(p => !before.ContainsKey(p.Key)).Select(p => p.Value).ToArray()).Length > 0; }, 10000);
                Console.WriteLine($"{kind,-13} {(added.Length == 0 ? "MISSING" : string.Join(", ", added))} after {time.ElapsedMilliseconds} ms ({pad.Backend}). {OutputCheck.Inspect(kind)}");
            }
            Require(added.Length == 1, kind + " is not in the Game Controllers list exactly once.");
            Require(SpinWait.SpinUntil(() => { Thread.Sleep(60); return Listed().Keys.All(before.ContainsKey); }, 8000), kind + " stayed behind.");
        }
    }

    private static Dictionary<Guid, string> Listed()
    {
        var iid = new Guid("BF798031-483A-4DA2-AA99-5D64ED369700");
        Check(DirectInput8Create(Marshal.GetHINSTANCE(typeof(Program).Module), 0x0800, ref iid, out nint input, 0), "DirectInput");
        var found = new Dictionary<Guid, string>();
        DeviceFound callback = (info, _) => { found[Marshal.PtrToStructure<Guid>(info + 4)] = Marshal.PtrToStringUni(info + 40) ?? ""; return 1; };
        Check(Call<EnumDevices>(input, 4)(input, 4, callback, 0, 1), "device list");
        Marshal.Release(input);
        return found;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int DeviceFound(nint info, nint state);
    private delegate int EnumDevices(nint self, uint type, DeviceFound callback, nint state, uint flags);
    [DllImport("dinput8.dll")] private static extern int DirectInput8Create(nint instance, uint version, ref Guid iid, out nint input, nint outer);
}
