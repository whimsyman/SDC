using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Deckshift.Desktop;
using DeckManager;

// Opens a small real Direct3D game in its own process and puts the real quick settings panel over it.
// Waits for the PC to be idle and leaves fullscreen as soon as anyone touches it.
internal static partial class Program
{
    private static void FullscreenOverlay(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
        Ui.LoadTheme(true);
        int idle = args.Contains("--now") ? 0 : 20;
        if (args.FirstOrDefault(a => a.StartsWith("--unity=")) is { } unity)
        {
            var patience = Stopwatch.StartNew();
            while (IdleSeconds() < 10 || ScreenTaken())
            {
                if (patience.Elapsed.TotalMinutes > 5) { Console.WriteLine("SKIPPED Unity. The PC stayed in use."); return; }
                Thread.Sleep(500);
            }
            UnityCase(unity[8..], args.Contains("--back"), args.FirstOrDefault(a => a.StartsWith("--extra="))?[8..] ?? "");
            return;
        }
        bool ran = false;
        var waited = new Stopwatch();
        foreach (var (api, layer, width, height) in new[]
        {
            ("d3d11", "", 0, 0), ("d3d11", "", 1280, 720), ("d3d11", "", 800, 600), ("d3d11-old", "", 0, 0), ("d3d11-old", "", 1280, 720),
            ("d3d11", "DISABLEDXMAXIMIZEDWINDOWEDMODE", 0, 0), ("d3d11-window", "", 0, 0), ("d3d11-window", "", 1280, 720),
            ("d3d9", "", 0, 0), ("d3d9", "", 1280, 720), ("d3d11-stubborn", "", 0, 0)
        })
        {
            if (args.FirstOrDefault(a => a.StartsWith("--cases=")) is { } only && !only[8..].Split(',').Contains($"{api}-{width}-{(layer.Length > 0 ? "off" : "on")}")) continue;
            string name = $"{api} {(width == 0 ? "native" : width + "x" + height)}{(layer == "" ? "" : ", optimizations off")}";
            // After a finished case the PC is known to be idle. A case that someone interrupted
            // is repeated, but only after a longer pause, so it doesn't get in the way.
            while (true)
            {
                waited.Start();
                while (!ran && (IdleSeconds() < idle || ScreenTaken()))
                {
                    if (waited.Elapsed.TotalMinutes > 8) { Console.WriteLine("SKIPPED " + name + ". The PC stayed in use."); return; }
                    Thread.Sleep(500);
                }
                waited.Stop();
                if (ran = FullscreenCase(name, api, layer, width, height)) break;
                Console.WriteLine($"{name}: someone used the PC, so this case runs again later.");
                idle = 60;
            }
        }
    }

    // Someone is watching a film, playing or presenting.
    private static bool ScreenTaken() => SHQueryUserNotificationState(out int state) >= 0 && state is 2 or 3 or 4;
    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);

    // False when the test game closed itself because someone touched the PC.
    private static bool FullscreenCase(string name, string api, string layer, int width, int height)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!, $"--fullscreen-game {api} {width} {height}")
        { RedirectStandardOutput = true, RedirectStandardInput = true, UseShellExecute = false };
        if (layer != "") start.Environment["__COMPAT_LAYER"] = layer;
        int desktop = GetSystemMetrics(1);
        using var game = Process.Start(start)!;
        Action close = () => { };
        try
        {
            string? ready = game.StandardOutput.ReadLine();
            if (ready?.StartsWith("ready") != true) { Console.WriteLine($"{name}: game did not start. {ready}"); return true; }
            Wait(900);
            var state = new ManagerState(true);
            var hud = new MiniStats(state);
            var panel = new QuickPanel(state, hud, _ => { });
            close = () => { panel.Close(); hud.Close(); state.Dispose(); };
            string before = Ask(game);
            bool exclusive = FloatingWindow.IsExclusive();
            if (game.HasExited) return false;
            game.StandardInput.WriteLine("panel");
            panel.Toggle();
            Wait(2600);
            string during = Ask(game);
            var hwnd = new WindowInteropHelper(panel).Handle;
            Console.WriteLine("    order: " + Order(hwnd));
            GetWindowRect(hwnd, out var r);
            int screenHeight = GetSystemMetrics(1);
            double seen = Seen(r);
            CaptureOutput(name);
            string open = Front(game, hwnd);
            // As if Windows changed the size while a screen came back.
            SetWindowPos(hwnd, 0, 0, 0, r.Right - r.Left + 160, r.Bottom - r.Top + 240, 0x0016);
            Wait(450);
            GetWindowRect(hwnd, out var healed);
            game.StandardInput.WriteLine("panel");
            panel.DismissPanel();
            string closing = Front(game, hwnd);
            Wait(500);
            string after = Ask(game) + $", front {open} > {closing} > {Front(game, hwnd)}";
            if (during.StartsWith("closed") || after.StartsWith("closed")) return false;
            // The same part of the screen as on the desktop, whatever the game does to the resolution.
            double share = (double)(r.Bottom - r.Top) / screenHeight, usual = (double)Usual(desktop) / desktop;
            Require(Math.Abs(share - usual) < .01, $"{name}: the menu takes {share:P0} of the height instead of {usual:P0}.");
            Require(Math.Abs(healed.Bottom - healed.Top - (r.Bottom - r.Top)) <= 3, name + ": the menu kept a wrong size.");
            Console.WriteLine($"{name}: Windows says exclusive {exclusive}. Panel visible {seen:P0}, {r.Right - r.Left}x{r.Bottom - r.Top} on {GetSystemMetrics(0)}x{screenHeight} " +
                $"({(double)(r.Bottom - r.Top) / screenHeight:P0} of the height)\n    game before: {before}\n    with panel:  {during}\n    closed:      {after}");
        }
        catch (IOException) when (game.WaitForExit(500)) { return false; }
        finally
        {
            close();
            try { game.StandardInput.WriteLine("quit"); } catch (IOException) { }
            if (!game.WaitForExit(2500)) game.Kill();
        }
        Wait(700);
        return true;
    }

    private static string ReadShared(string path) { using var f = new System.IO.FileStream(path, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite); return new System.IO.StreamReader(f).ReadToEnd(); }

    // A real Unity game made for this test. It writes down its own mode and focus.
    private static void UnityCase(string exe, bool background, string extra)
    {
        string log = System.IO.Path.GetFullPath($"unity-{(background ? "back" : "stop")}.txt");
        var start = new ProcessStartInfo(exe, extra) { UseShellExecute = false, RedirectStandardOutput = true };
        start.Environment["SDC_WATCH"] = log;
        start.Environment["SDC_BACK"] = background ? "1" : "0";
        System.IO.File.Delete(log);
        using var game = Process.Start(start)!;
        try
        {
            for (int i = 0; i < 120 && !(FloatingWindow.IsExclusive() && Front(game, 0) == "game" && System.IO.File.Exists(log) && ReadShared(log).Contains("Exclusive")); i++) Wait(100);
            game.OutputDataReceived += (_, _) => { };
            game.BeginOutputReadLine();
            Wait(1500);
            Console.WriteLine($"Unity {extra}: exclusive {FloatingWindow.IsExclusive()}, front {Front(game, 0)}");
            var state = new ManagerState(true);
            var hud = new MiniStats(state);
            var panel = new QuickPanel(state, hud, _ => { });
            var hwnd = new WindowInteropHelper(panel).EnsureHandle();
            for (int round = 1; round <= 2; round++)
            {
                var time = Stopwatch.StartNew();
                panel.Toggle();
                Wait(2600);
                GetWindowRect(hwnd, out var r);
                double seen = Seen(r);
                CaptureOutput($"unity-{background}-{round}");
                string open = Front(game, hwnd), said = panel.HintText;
                panel.DismissPanel();
                Wait(500);
                Console.WriteLine($"  round {round}: panel {seen:P0}, front {open} > {Front(game, hwnd)}, minimized {IsIconic(GetForegroundWindow())}, exclusive {FloatingWindow.IsExclusive()}, says \"{said}\"");
            }
            panel.Close(); hud.Close(); state.Dispose();
        }
        finally { game.CloseMainWindow(); if (!game.WaitForExit(3000)) game.Kill(); }
        Console.WriteLine("    " + System.IO.File.ReadAllText(log).Trim().Replace("\n", "\n    "));
        Wait(600);
    }

    // Every visible window over a panel sized area, from the top down to the game.
    private static string Order(nint panel)
    {
        var names = new List<string>();
        for (nint h = GetTopWindow(0); h != 0 && names.Count < 14; h = GetWindow(h, 2))
        {
            if (!IsWindowVisible(h) || !GetWindowRect(h, out var r) || r.Right - r.Left < 100 || r.Bottom - r.Top < 100) continue;
            _ = DwmGetWindowAttribute(h, 14, out int cloaked, 4);
            GetWindowBand(h, out int band);
            var type = new char[64];
            string name = new(type, 0, GetClassNameW(h, type, 64));
            if (cloaked != 0 && h != panel) continue;
            names.Add($"{(h == panel ? "PANEL" : name.StartsWith("HwndWrapper") ? "game" : name)}(band {band}, ex {GetWindowLongW(h, -20):x}{(cloaked != 0 ? ", cloaked " + cloaked : "")})");
        }
        return string.Join(" > ", names);
    }

    private static string Front(Process game, nint panel)
    {
        nint front = GetForegroundWindow();
        GetWindowThreadProcessId(front, out uint id);
        var type = new char[64];
        return front == 0 ? "nothing" : front == panel ? "panel" : id == game.Id ? "game" : new string(type, 0, GetClassNameW(front, type, 64));
    }

    private static int Usual(int desktop)
    {
        using var g = System.Drawing.Graphics.FromHwnd(0);
        return FloatingWindow.Fit(0, 0, GetSystemMetrics(0), desktop, (uint)g.DpiY, 1, PanelWidth, PanelHeight).Height;
    }

    private static string Ask(Process game)
    {
        try { game.StandardInput.WriteLine("state"); } catch (IOException) { return "closed"; }
        var line = game.StandardOutput.ReadLineAsync();
        for (int i = 0; i < 40 && !line.IsCompleted; i++) Wait(25);
        return line.IsCompleted ? line.Result ?? "closed because the PC was in use" : "not responding";
    }

    private static void Wait(int ms)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    // The game is solid magenta. The panel is dark, so any other color inside its bounds is the panel.
    private static double Seen(Suite.Edges r)
    {
        nint screen = GetDC(0);
        int hits = 0, total = 0;
        for (int y = 1; y < 12; y++)
            for (int x = 1; x < 8; x++, total++)
            {
                uint c = GetPixel(screen, r.Left + (r.Right - r.Left) * x / 8, r.Top + (r.Bottom - r.Top) * y / 12);
                if (c != 0xFFFFFFFF && ((c & 0xFF) < 200 || (c >> 16 & 0xFF) < 200 || (c >> 8 & 0xFF) > 60)) hits++;
            }
        ReleaseDC(0, screen);
        return (double)hits / total;
    }

    // Asks Windows for the picture that is really sent to the screen, when FFmpeg is installed.
    private static void CaptureOutput(string name)
    {
        try
        {
            Directory.CreateDirectory("artifacts/screens");
            var start = new ProcessStartInfo("ffmpeg") { UseShellExecute = false };
            foreach (string part in new[] { "-hide_banner", "-loglevel", "error", "-y", "-filter_complex",
                "ddagrab=output_idx=0:framerate=10,hwdownload,format=bgra", "-frames:v", "1", "artifacts/screens/output-" + name.Replace(' ', '-').Replace(",", "") + ".png" })
                start.ArgumentList.Add(part);
            using var capture = Process.Start(start)!;
            for (int i = 0; i < 100 && !capture.HasExited; i++) Wait(25);
            if (!capture.HasExited) capture.Kill();
        }
        catch (System.ComponentModel.Win32Exception) { }
    }

    private static void SaveScreen(string name)
    {
        int w = GetSystemMetrics(0), h = GetSystemMetrics(1);
        nint screen = GetDC(0), memory = CreateCompatibleDC(screen), bitmap = CreateCompatibleBitmap(screen, w, h), old = SelectObject(memory, bitmap);
        BitBlt(memory, 0, 0, w, h, screen, 0, 0, 0x40CC0020);
        SelectObject(memory, old);
        var image = Imaging.CreateBitmapSourceFromHBitmap(bitmap, 0, Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
        var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
        png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
        Directory.CreateDirectory("artifacts/screens");
        using (var file = File.Create("artifacts/screens/fullscreen-" + name.Replace(' ', '-').Replace(",", "") + ".png")) png.Save(file);
        DeleteObject(bitmap); DeleteDC(memory); ReleaseDC(0, screen);
    }

    // The game: a fullscreen swap chain cleared to one color every frame.
    private static void FullscreenGame(string api, int width, int height)
    {
        uint input = LastInput();
        if (width == 0) (width, height) = (GetSystemMetrics(0), GetSystemMetrics(1));
        bool active = true;
        int lost = 0, shrunk = 0, keys = 0;
        Action? toggle = null;
        // Like most real games: out of the way as soon as another window takes over.
        nint Hook(nint h, int m, nint w, nint l, ref bool handled)
        {
            if (m == 0x1C)
            {
                active = w != 0;
                if (!active) { lost++; ShowWindowAsync(h, 6); }
            }
            if (m == 5 && w == 1) shrunk++;
            if (m == 0x104 && w == 13) keys++;
            if (m == 0x104 && w == 13 && toggle != null) { toggle(); handled = true; }
            return 0;
        }
        using var source = new HwndSource(new HwndSourceParameters("SDC fullscreen test")
        { WindowStyle = unchecked((int)0x90000000), PositionX = 0, PositionY = 0, Width = GetSystemMetrics(0), Height = GetSystemMetrics(1) });
        source.AddHook(Hook);
        nint hwnd = source.Handle;
        uint front = GetWindowThreadProcessId(GetForegroundWindow(), out _), mine = GetCurrentThreadId();
        AttachThreadInput(mine, front, true);
        SetForegroundWindow(hwnd);
        AttachThreadInput(mine, front, false);
        Func<int> present;
        Func<string> mode;
        Action close;
        if (api.StartsWith("d3d11"))
        {
            var desc = new SwapDesc { Width = width, Height = height, Num = 0, Den = 0, Format = 28, Samples = 1, Usage = 0x20, Buffers = api == "d3d11-old" ? 1 : 2, Window = hwnd, Windowed = 1, Effect = api == "d3d11-old" ? 0 : 4 };
            Check(D3D11CreateDeviceAndSwapChain(0, 1, 0, 0, 0, 0, 7, ref desc, out nint swap, out nint device, out _, out nint context), "device");
            int full = Call<SetFull>(swap, 10)(swap, 1, 0);
            Check(Call<Resize>(swap, 13)(swap, 0, 0, 0, 0, 0), "buffers");
            // Two kinds of game switch by themselves instead of leaving it to Windows: one goes to a small
            // window with a title bar, like Unity does, and one ignores the keys.
            if (api is "d3d11-window" or "d3d11-stubborn")
            {
                var factoryId = new Guid("7b7166ec-21c7-44ae-b21a-c9ae321ae369");
                Check(Call<Parent>(swap, 6)(swap, ref factoryId, out nint factory), "factory");
                Check(Call<Associate>(factory, 8)(factory, hwnd, 2), "keys");
                Marshal.Release(factory);
            }
            if (api == "d3d11-window")
                toggle = () =>
                {
                    Call<SetFull>(swap, 10)(swap, 0, 0);
                    SetWindowLongW(hwnd, -16, 0x10CA0000);
                    SetWindowPos(hwnd, 0, 200, 120, 1000, 600, 0x0074);
                };
            nint view = 0;
            void View()
            {
                var id = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
                Check(Call<Buffer>(swap, 9)(swap, 0, ref id, out nint texture), "buffer");
                Check(Call<MakeView>(device, 9)(device, texture, 0, out view), "view");
                Marshal.Release(texture);
            }
            View();
            float[] color = [1, 0, 1, 1];
            present = () =>
            {
                Call<SetTarget>(context, 33)(context, 1, ref view, 0);
                Call<ClearView>(context, 50)(context, view, color);
                int shown = Call<PresentCall>(swap, 8)(swap, 1, 0);
                if (shown >= 0) return shown;
                // Leaving fullscreen needs new buffers, as in every real game.
                nint none = 0;
                Call<SetTarget>(context, 33)(context, 0, ref none, 0);
                Marshal.Release(view);
                Check(Call<Resize>(swap, 13)(swap, 0, 0, 0, 0, 0), "buffers");
                View();
                return shown;
            };
            mode = () => { Call<GetFull>(swap, 11)(swap, out int on, out nint output); if (output != 0) Marshal.Release(output); return $"exclusive {on == 1}"; };
            close = () => Call<SetFull>(swap, 10)(swap, 0, 0);
            if (full != 0) Console.Error.WriteLine($"SetFullscreenState {full:x}");
        }
        else
        {
            nint d3d = Direct3DCreate9(32);
            var p = new Present9 { Width = width, Height = height, Format = 22, Count = 1, Effect = 1, Window = hwnd, Windowed = 0, Interval = 1 };
            Check(Call<Create9>(d3d, 16)(d3d, 0, 1, hwnd, 0x40, ref p, out nint device), "d3d9 device");
            present = () =>
            {
                Call<Clear9>(device, 43)(device, 0, 0, 1, 0xFFFF00FF, 1, 0);
                return Call<PresentCall9>(device, 17)(device, 0, 0, 0, 0);
            };
            mode = () => $"exclusive {Call<Test9>(device, 3)(device) == 0}";
            close = () => Marshal.Release(device);
        }
        var commands = new System.Collections.Concurrent.ConcurrentQueue<string>();
        new Thread(() => { while (Console.ReadLine() is { } line) commands.Enqueue(line); commands.Enqueue("quit"); }) { IsBackground = true }.Start();
        var life = Stopwatch.StartNew();
        int frames = 0, result = 0;
        // Going fullscreen can move the pointer by itself.
        for (int i = 0; i < 15; i++) { Wait(10); present(); }
        input = LastInput();
        Console.WriteLine("ready");
        // The panel sends one empty mouse event of its own to move the focus.
        long expected = 0;
        while (life.Elapsed.TotalSeconds < 14 && (LastInput() == input || life.ElapsedMilliseconds < expected))
        {
            if (life.ElapsedMilliseconds < expected) input = LastInput();
            Wait(1);
            result = present();
            frames++;
            if (!commands.TryDequeue(out var command)) continue;
            if (command == "quit") break;
            if (command == "panel") { expected = life.ElapsedMilliseconds + 3200; input = LastInput(); continue; }
            Console.WriteLine($"{mode()}, in front {GetForegroundWindow() == hwnd}, active {active}, minimized {IsIconic(hwnd)}, lost focus {lost}x, shrunk {shrunk}x, Alt+Enter {keys}x, size {Size(hwnd)}, last frame {result:x}");
        }
        Console.Error.WriteLine($"closing after {life.ElapsedMilliseconds} ms, {frames} frames, last {result:x}, touched {LastInput() != input}");
        close();
    }

    private static T Call<T>(nint target, int slot) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(target), slot * nint.Size));
    private static void Check(int result, string what) { if (result < 0) throw new Exception($"{what} {result:x}"); }
    private static uint LastInput() { var i = new InputTime { Size = 8 }; GetLastInputInfo(ref i); return i.Time; }
    private static double IdleSeconds() => unchecked((uint)Environment.TickCount - LastInput()) / 1000.0;

    [StructLayout(LayoutKind.Sequential)] private struct InputTime { public uint Size, Time; }
    [StructLayout(LayoutKind.Sequential)] private struct SwapDesc
    { public int Width, Height, Num, Den, Format, Scanline, Scaling, Samples, Quality, Usage, Buffers; public nint Window; public int Windowed, Effect, Flags; }
    [StructLayout(LayoutKind.Sequential)] private struct Present9
    { public int Width, Height, Format, Count, Samples, Quality, Effect; public nint Window; public int Windowed, Depth, DepthFormat, Flags, Refresh, Interval; }
    private static string Size(nint hwnd) { GetWindowRect(hwnd, out var r); return $"{r.Right - r.Left}x{r.Bottom - r.Top}"; }
    private delegate int Parent(nint self, ref Guid id, out nint parent);
    private delegate int Associate(nint self, nint hwnd, int flags);
    private delegate int SetFull(nint self, int on, nint output);
    private delegate int GetFull(nint self, out int on, out nint output);
    private delegate int Resize(nint self, int count, int w, int h, int format, int flags);
    private delegate int Buffer(nint self, int index, ref Guid id, out nint texture);
    private delegate int MakeView(nint self, nint resource, nint desc, out nint view);
    private delegate void SetTarget(nint self, int count, ref nint view, nint depth);
    private delegate void ClearView(nint self, nint view, float[] color);
    private delegate int PresentCall(nint self, int sync, int flags);
    private delegate int Create9(nint self, int adapter, int type, nint focus, int flags, ref Present9 p, out nint device);
    private delegate int Clear9(nint self, int count, nint rects, int flags, uint color, float z, int stencil);
    private delegate int PresentCall9(nint self, nint a, nint b, nint c, nint d);
    private delegate int Test9(nint self);
    [DllImport("d3d11.dll")] private static extern int D3D11CreateDeviceAndSwapChain(nint adapter, int type, nint software, int flags,
        nint levels, int count, int sdk, ref SwapDesc desc, out nint swap, out nint device, out int level, out nint context);
    [DllImport("d3d9.dll")] private static extern nint Direct3DCreate9(int version);
    [DllImport("user32.dll")] private static extern nint GetTopWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint hwnd, uint which);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] private static extern int GetWindowLongW(nint hwnd, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLongW(nint hwnd, int index, int value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowBand(nint hwnd, out int band);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(nint hwnd, [Out] char[] name, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint hwnd, int kind, out int value, int size);
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref InputTime info);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint hwnd, int command);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out Suite.Edges r);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint id);
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint a, uint b, bool on);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint hwnd, nint dc);
    [DllImport("gdi32.dll")] private static extern uint GetPixel(nint dc, int x, int y);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleBitmap(nint dc, int w, int h);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint item);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint item);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(nint to, int x, int y, int w, int h, nint from, int fx, int fy, uint op);
}
