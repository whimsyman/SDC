using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Deckshift.Desktop;

/// <summary>
/// Keeps input flowing while a game uses the whole processor. Windows slows down apps it thinks are in the
/// background, and lets busy games run first, which showed up as short freezes of the mouse and sticks.
/// </summary>
public static class Responsive
{
    public static void Process(bool aboveGames)
    {
        // Ask for full speed and exact timers. Both are off for hidden apps otherwise.
        var state = new Throttling { Version = 1, Control = 5, State = 0 };
        SetProcessInformation(-1, 4, ref state, Marshal.SizeOf<Throttling>());
        if (!aboveGames) return;
        try
        {
            using var self = System.Diagnostics.Process.GetCurrentProcess();
            self.PriorityClass = ProcessPriorityClass.AboveNormal;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
    }

    // For a thread that sleeps until the controller has something new, then needs a few microseconds.
    public static void InputThread(bool on = true) => SetThreadPriority(GetCurrentThread(), on ? 15 : 0);

    [StructLayout(LayoutKind.Sequential)] private struct Throttling { public uint Version, Control, State; }
    [DllImport("kernel32.dll")] private static extern bool SetProcessInformation(nint process, int kind, ref Throttling value, int size);
    [DllImport("kernel32.dll")] private static extern nint GetCurrentThread();
    [DllImport("kernel32.dll")] private static extern bool SetThreadPriority(nint thread, int priority);
}
