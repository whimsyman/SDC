using System.Diagnostics;
using System.Runtime.InteropServices;
using Deckshift.Desktop;

internal static partial class Program
{
    // One processor core is kept full by game-like threads. A 250 Hz reader shares that core.
    private static void BusyProcessor()
    {
        (int Late, double Worst, int Reads) Run(bool ahead)
        {
            const uint Core = 1u << 2;
            using var stop = new CancellationTokenSource();
            var game = Enumerable.Range(0, 3).Select(_ => new Thread(() =>
            {
                SetThreadAffinityMask(GetCurrentThread(), Core);
                while (!stop.IsCancellationRequested) Thread.SpinWait(200);
            }) { IsBackground = true, Priority = ThreadPriority.AboveNormal }).ToArray();
            int late = 0, reads = 0;
            double worst = 0;
            var reader = new Thread(() =>
            {
                SetThreadAffinityMask(GetCurrentThread(), Core);
                if (ahead) Responsive.InputThread();
                nint timer = CreateWaitableTimerExW(0, 0, 2, 0x1F0003);
                long last = Stopwatch.GetTimestamp();
                while (!stop.IsCancellationRequested)
                {
                    long due = -40000;
                    SetWaitableTimer(timer, ref due, 0, 0, 0, false);
                    WaitForSingleObject(timer, 5000);
                    long now = Stopwatch.GetTimestamp();
                    double ms = Stopwatch.GetElapsedTime(last, now).TotalMilliseconds;
                    last = now;
                    reads++;
                    if (ms > 55) late++;
                    worst = Math.Max(worst, ms);
                }
                CloseHandle(timer);
            }) { IsBackground = true };
            foreach (var thread in game) thread.Start();
            reader.Start();
            Thread.Sleep(6000);
            stop.Cancel();
            reader.Join(6000);
            foreach (var thread in game) thread.Join(2000);
            return (late, worst, reads);
        }
        var before = Run(false);
        var after = Run(true);
        Console.WriteLine($"Busy core, 6 s. Before: {before.Reads} reads, {before.Late} gaps over 55 ms, longest {before.Worst:0} ms. Now: {after.Reads} reads, {after.Late} gaps, longest {after.Worst:0.0} ms.");
        Require(after.Late == 0 && after.Reads > 900, "Input still waits for a busy game.");
    }

    [DllImport("kernel32.dll")] private static extern nint GetCurrentThread();
    [DllImport("kernel32.dll")] private static extern nuint SetThreadAffinityMask(nint thread, nuint mask);
    [DllImport("kernel32.dll")] private static extern nint CreateWaitableTimerExW(nint security, nint name, uint flags, uint access);
    [DllImport("kernel32.dll")] private static extern bool SetWaitableTimer(nint timer, ref long due, int period, nint routine, nint argument, bool resume);
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(nint handle, uint ms);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
}
