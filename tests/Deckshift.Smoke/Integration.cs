using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using DeckManager;
using Deckshift;
using Deckshift.Core;
using Deckshift.Desktop;
using Deckshift.Windows;

internal static partial class Program
{
    private static void Require(bool condition,string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Integration()
    {
        const string listing = "Port 01: device in use\r\n    -> usbip://127.0.0.1:52101/1-1\r\n" +
            "Port 03: device in use\r\n    -> usbip://127.0.0.1:52102/2-1\r\n";
        Require(UsbIpConnection.Matches(listing, 1, 52101, "1-1") &&
            UsbIpConnection.Matches(listing, 3, 52102, "2-1") &&
            !UsbIpConnection.Matches(listing, 1, 52102, "2-1") &&
            !UsbIpConnection.Matches(listing, 3, 52102, "1-1") &&
            !UsbIpConnection.Matches(listing, 1, 5210, "1-1") &&
            !UsbIpConnection.Matches(listing.Replace("127.0.0.1", "192.0.2.1"), 1, 52101, "1-1"),
            "USB/IP cleanup must match the hub port, server address and bus ID.");
        DesktopEvents();
        HeldKeyRepeat();
        SteamSettingsFile();
        QualitySessions();
        ReportingTests().GetAwaiter().GetResult();
        LegacyLoopback();
        XboxOneLoopback();
        foreach(var kind in new[]{OutputKind.Xbox360, OutputKind.PlayStation2, OutputKind.PlayStation3, OutputKind.DualShock4, OutputKind.DualSense, OutputKind.XboxOne})
        {
            var p=new Profile {Output=kind};
            var frame=new Mapper().Map(new DeckState { Buttons=DeckButton.X },p,.004f);
            Require(ControllerWindow.DescribeOutput(frame,p)==(p.PlayStation?"Square":"X"),"Output label for X");
            frame=new Mapper().Map(new DeckState {Buttons=DeckButton.X | DeckButton.Steam},p,.004f);
            Require(ControllerWindow.DescribeOutput(frame,p)=="On-screen keyboard","Steam+X layer");
        }
        ControllerSession();
        BackgroundChanges();
        PendingAttachment();
        ConnectingDesktop();
        FeedbackSession();
        ExternalSession();
        var data=new Hardware();
        _=data.Read();
        var reading=data.Read();
        Require(reading.Memory is >= 0 and <= 100 && reading.TotalRam>0,"Windows RAM readings failed.");
        Require(reading.Volume is null or >=0 and <=100,"Volume out of range.");
        Require(reading.Brightness is null or >=0 and <=100,"Brightness out of range.");
        Console.WriteLine($"Windows read-only system test. CPU {reading.Cpu}%, RAM {reading.Memory}%, volume {reading.Volume}, brightness {reading.Brightness}, power {reading.Power}.");
        Require(Cooling.Parse(17374,4363232)==new FanState(FanMode.Firmware,true),"Firmware status");
        Require(Cooling.Parse(17376,4363233)==new FanState(FanMode.SteamOS,false),"Provider status");
        Require(Cooling.Parse(17377,4363232)==new FanState(FanMode.Maximum,true),"Maximum status");
        Require(Cooling.Parse(2,4363233)==null && Cooling.Parse(17374,1)==null,"Unknown provider must be rejected");
        var firmware=new FanState(FanMode.Firmware,false);
        Require(Cooling.Confirmed(firmware,FanMode.Firmware) && Cooling.CanRequest(firmware,FanMode.SteamOS),"Can request a mode from default firmware");
        Require(!Cooling.CanRequest(firmware,FanMode.Silent) && !Cooling.CanRequest(null,FanMode.Maximum),"Require an available provider and supported mode");
        Require(!Cooling.Confirmed(new FanState(FanMode.SteamOS,false),FanMode.SteamOS) &&
            Cooling.Confirmed(new FanState(FanMode.SteamOS,true),FanMode.SteamOS),"Require the driver for custom mode confirmation");
        var defaults=new ManagerSettings { Step=182, Opacity=15, Shortcut=9, HudCorner=-1, PreferredModel=DeckModel.Unknown };
        defaults.Validate();
        Require(defaults.Step==10 && defaults.Opacity==70 && defaults.Shortcut==3 && defaults.HudCorner==0 && defaults.PreferredModel==DeckModel.Lcd,"Validate manager settings");
        Require(new DriverProbe(false,true).CanOutput(OutputKind.DualShock4) && !new DriverProbe(false,true).CanOutput(OutputKind.DualSense),"ViGEm capability");
        Require(Enum.GetValues<OutputKind>().All(new DriverProbe(true,false).CanOutput),"USB/IP capability");
        Require(InputRouting.WindowsShell("Explorer.EXE") && InputRouting.WindowsShell("SearchHost.exe") &&
            InputRouting.WindowsShell("SystemSettings.exe") && InputRouting.WindowsShell("ShellHost.exe") &&
            !InputRouting.WindowsShell("game.exe"),"Desktop focus rules");
        var signals=new List<Signal>();
        var panel = new PanelNavigator(s=> {signals.Add(s); return true;});
        panel.Update(new DeckState { LeftStick=new(.7f,0) },100);
        panel.Update(new DeckState { LeftStick=new(.7f,0) },101);
        panel.Update(new DeckState { LeftStick=new(.7f,0) },451);
        panel.Update(new DeckState { LeftStick=new(.7f,0) },620);
        panel.Update(new DeckState { Buttons=DeckButton.B },625);
        panel.Update(new DeckState { Buttons=DeckButton.B },646);
        panel.Update(new DeckState { Buttons=DeckButton.A },681);
        Require(signals.SequenceEqual([Signal.PanelRight,Signal.PanelRight,Signal.PanelBack,Signal.PanelAccept]),"Overlay repeat and edge behavior");
        var repeat=new NavigationRepeat();
        bool Arrow(long time)
        {
            var frame=new MappedFrame();
            frame.Keys.Add(0x26); frame.Keys.Add(0x0d);
            frame.RepeatKeys=true;
            repeat.Update(ref frame,time);
            Require(frame.Keys.Has(0x0d),"Navigation can't repeat select");
            Require(!frame.RepeatKeys,"Menu directions must repeat at one pace");
            return frame.Keys.Has(0x26);
        }
        Require(Arrow(100) && Arrow(619) && !Arrow(620) && Arrow(624) && !Arrow(760), "Repeat held direction");
        Console.WriteLine("Overlay navigation, driver capabilities, fan protocol and desktop switching passed.");
    }

    private static void DesktopEvents()
    {
        var events = new List<DesktopOutput.Input>();
        uint? limit = null;
        uint CaptureEvents(uint n, DesktopOutput.Input[] keys,int size)
        {
            Require(size==40,"Win64 INPUT ABI");
            events.AddRange(keys.Take((int)n));
            return limit??n;
        }
        var desktop = new DesktopOutput(CaptureEvents);
        var p=Profile.Desktop(); var m=new Mapper();
        var frame=m.Map(new DeckState {RightTrigger=1,LeftTrigger=1},p,.004f);
        Require(desktop.Send(frame),"Click down");
        Require(events.Count==2 && events[0].Payload.Mouse.Flags==2 && events[1].Payload.Mouse.Flags==8,"L and R button down");
        desktop.Send(frame);
        Require(events.Count==2,"Holding clicks must not spam Windows.");
        frame=m.Map(new DeckState {Buttons=DeckButton.RightPadClick},p,.004f);
        desktop.Send(frame);
        Require(events.Count==3 && events[2].Payload.Mouse.Flags==16,"Only lift secondary");
        desktop.Send(default);
        Require(events.Count==4 && events[3].Payload.Mouse.Flags==4,"Lift primary");
        events.Clear();
        frame=new MappedFrame {MouseX=11,MouseY=-8,Wheel=-2};
        desktop.Send(frame);
        Require(events.Count==2 && events[0].Payload.Mouse.Flags==1 && events[0].Payload.Mouse.X==11 &&
            events[0].Payload.Mouse.Y==-8 && events[1].Payload.Mouse.Flags==0x800 && events[1].Payload.Mouse.Data==-240,"Move and scroll Win32 flags");
        events.Clear();
        frame=default; frame.Keys.Add(0x11); frame.Keys.Add(0x25);
        desktop.Send(frame); desktop.Send(default);
        Require(events.Count==4 && events[0].Type==1 && events[0].Payload.Keyboard.Key==0x11 &&
            events[1].Payload.Keyboard.Flags==1 && events[2].Payload.Keyboard.Key==0x25 && events[2].Payload.Keyboard.Flags==3 &&
            events[3].Payload.Keyboard.Flags==2,"Modifiers and extended arrow flags");
        events.Clear();
        limit=0;
        Require(!desktop.Send(frame),"Failed SendInput reported");
        limit=null;
        Require(desktop.Send(frame) && events.Count==4,"Retry blocked input");
        desktop.Send(default);
        events.Clear();
        frame=new MappedFrame {Commands=Command.Screenshot};
        desktop.Send(frame);
        Require(events.Count==4 && events[0].Payload.Keyboard.Key==91 && events[1].Payload.Keyboard.Key==44 &&
            events[3].Payload.Keyboard.Flags==3,"Screenshot shortcut");
        Console.WriteLine("Windows mouse, key, shortcut and release tests passed with a recording sink.");
    }

    private static void HeldKeyRepeat()
    {
        var events=new List<DesktopOutput.Input>();
        long now=1000;
        var desktop=new DesktopOutput((n,keys,_)=>{events.AddRange(keys.Take((int)n));return n;},()=>now,()=>(500,40));
        var mapper=new Mapper();
        var p=Profile.Desktop();
        p.Buttons[DeckButton.L4]=ActionId.Backspace;
        // Feed the real mapper at the Deck's 250 Hz report rate.
        int Presses(int ms,Profile profile,DeckButton held,int key)
        {
            events.Clear();
            for(long end=now+ms;now<end;now+=4)
                Require(desktop.Send(mapper.Map(new DeckState {Buttons=held},profile,.004f)),"Send held key");
            return events.Count(e=>e.Type==1 && e.Payload.Keyboard.Key==key && (e.Payload.Keyboard.Flags&2)==0);
        }
        Require(Presses(480,p,DeckButton.L4,8)==1,"No repeat before the Windows delay");
        Require(Presses(1020,p,DeckButton.L4,8) is >=24 and <=27,"Backspace repeats at the Windows rate");
        Require(Presses(400,p,0,8)==0 && events.Count==1,"Repeat stops with one release");
        Require(Presses(480,p,DeckButton.L4,8)==1,"The next hold waits again");
        Presses(40,p,0,8);
        Require(Presses(1500,p,DeckButton.A,13)==1,"Holding Enter must press it once");
        Presses(40,p,0,8);
        Require(Presses(1500,p,DeckButton.R3,0)==0 && events.Count==1,"Holding a click must not repeat");
        Presses(40,p,0,8);
        Require(Presses(700,p,DeckButton.Down,0x28)>1 && Presses(1000,p,DeckButton.Down|DeckButton.L4,0x28)==0 &&
            events.Count(e=>e.Payload.Keyboard.Key==8)>8,"The newest held key repeats");
        Presses(40,p,0,8);
        var game=Profile.Desktop(true);
        Require(Presses(1500,game,DeckButton.Down,0x28)==1,"Game layouts hold keys without repeating");
        var (delay,interval)=DesktopOutput.KeyboardTiming();
        Require(delay is >=250 and <=1000 && interval is >=30 and <=400,"Windows keyboard timing");
        Console.WriteLine("Held navigation keys repeat on Desktop only, using the Windows keyboard delay and rate.");
    }

    private static void BackgroundChanges()
    {
        var input=new SimulatedDeck();
        var sent=new ConcurrentQueue<MappedFrame>();
        var plan=new Plan(Profile.Desktop(),new(),new(true,false),false,false,FocusMode.Game);
        using var worker=new ControllerHost(plan,()=>input,(kind,_)=>new SimulatedPad(kind),f=>{sent.Enqueue(f);return true;});
        void Await(Func<bool> done,string name) => Require(SpinWait.SpinUntil(done,3000),name+" timed out. "+worker.Live);
        Await(()=>worker.Live.Active,"Desktop session");
        input.Set(r:1);
        Await(()=>sent.LastOrDefault().Keys.Has(1),"Drag started");
        // Steam starting or a driver appearing must not drop a drag or click twice.
        foreach(var next in new[]{plan with {SteamContext=true},plan with {Drivers=new(true,true)}})
        {
            sent.Clear();
            worker.Apply(next);
            Await(()=>sent.Count>=12,"Background change");
            Require(sent.All(f=>f.Keys.Has(1)),"A background change interrupted a held click");
        }
        // Changing what the controls do still releases everything first.
        sent.Clear();
        worker.Apply(plan with {Profile=Profile.Desktop()});
        Await(()=>sent.Any(f=>f.Keys==default),"Release on profile change");
        input.Set();
        Await(()=>sent.LastOrDefault().Keys==default,"Drag released");
        Console.WriteLine("Held clicks survive Steam and driver updates.");
    }

    private sealed class SimulatedDeck : IDeckConnection
    {
        public bool IsDeck { get; init; } = true;
        private readonly object _gate = new();
        private DeckState _state;
        public readonly ConcurrentQueue<byte[]> Features=new();
        public Action<byte[]>? BeforeWrite;
        public int Disposed;
        public void Set(DeckButton b = 0,float l=0,float r=0)
        {
            lock (_gate) _state = new DeckState { Buttons=b, LeftTrigger=l,RightTrigger=r };
        }
        public DeckState Read()
        {
            Thread.Sleep(3);
            lock (_gate) return _state;
        }
        public void Write(byte[] feature)
        {
            BeforeWrite?.Invoke(feature);
            Features.Enqueue(feature);
        }
        public void Dispose()=>Interlocked.Increment(ref Disposed);
    }

    private sealed class SimulatedPad(OutputKind kind) : IVirtualPad
    {
        public readonly ConcurrentQueue<MappedFrame> Events=new();
        public string Backend => kind.ToString();
        public int Motors => Volatile.Read(ref _motors);
        private int _motors;
        public void GameOutput(int value) => Volatile.Write(ref _motors, value);
        public void ClearFeedback() => GameOutput(0);
        public volatile bool Disposed;
        public void Submit(in MappedFrame f, float seconds)=> Events.Enqueue(f);
        public void Dispose()=>Disposed=true;
    }
    private static void PendingAttachment()
    {
        var input = new SimulatedDeck();
        input.Set(DeckButton.X);
        var output = new SimulatedPad(OutputKind.PlayStation2);
        var plan = new Plan(new Profile { Output = OutputKind.PlayStation2 }, new(), new(true, false), false, false, FocusMode.Game);
        using var entered = new ManualResetEventSlim();
        using var finish = new ManualResetEventSlim();
        using var worker = new ControllerHost(plan, () => input, (_, _) =>
        {
            entered.Set();
            finish.Wait(3000);
            return output;
        }, _ => true);
        Require(entered.Wait(2000), "Simulated attach did not start.");
        input.Set();
        worker.Apply(plan with { Handoff = true });
        Require(SpinWait.SpinUntil(() => worker.Live.Connected && !worker.Live.Connecting && worker.Live.Raw.Buttons == 0, 1200),
            "Waiting for the driver blocked Steam handoff.");
        finish.Set();
        Require(SpinWait.SpinUntil(() => output.Disposed && worker.Live.Connected, 2000), "Attach cancellation.");
        Require(!worker.Live.Active && input.Features.IsEmpty && output.Events.All(x => x.Buttons == 0),
            "Pending connection claimed input or sent a stale button after handoff.");
        Console.WriteLine("Windows controller attachment canceled cleanly during Steam handoff.");
    }

    private static void ConnectingDesktop()
    {
        var input = new SimulatedDeck();
        var pad = new SimulatedPad(OutputKind.PlayStation3);
        var plan = new Plan(new Profile { Output = OutputKind.PlayStation3 }, new(), new(true, false), false, false, FocusMode.Settings);
        using var finish = new ManualResetEventSlim();
        var events = new ConcurrentQueue<MappedFrame>();
        int attempts = 0;
        using var worker = new ControllerHost(plan, () => input, (_, _) =>
        {
            Interlocked.Increment(ref attempts);
            finish.Wait(6000);
            return pad;
        }, f => { events.Enqueue(f); return true; });
        void Await(Func<bool> check, string message) => Require(SpinWait.SpinUntil(check, 1800), message);
        Await(() => worker.Live is { Active: true, Connecting: true } && Volatile.Read(ref attempts) == 1, "No pending setup.");
        input.Set(r: 1);
        Await(() => events.LastOrDefault().Keys.Has(1), "No click during setup.");
        events.Clear();
        worker.Apply(plan with { Profile = SettingsFile.Clone(plan.Profile) });
        Await(() => events.Count >= 5, "Pointer stalled while connecting.");
        Require(events.All(e => e.Keys.Has(1)), "Lost drag while attaching.");
        worker.TestRumble(HapticSide.Left);
        Await(() => input.Features.Any(f => f[1] == 0xeb && f[6] != 0), "No local feedback during setup.");
        worker.Apply(plan with { Paused = true });
        Await(() => !worker.Live.Connected && events.LastOrDefault().Keys == default, "Cannot pause during setup.");
        finish.Set();
        Await(() => pad.Disposed, "Late controller was kept alive.");
        Require(attempts == 1 && pad.Events.All(f => f.Buttons == 0), "Duplicate attachment or stale input.");
        Console.WriteLine("Pointer drag, local vibration, pause and cleanup during delayed driver setup passed.");
    }

    private static void FeedbackSession()
    {
        var device = new SimulatedDeck();
        var target = new SimulatedPad(OutputKind.Xbox360);
        var profile = new Profile { Rumble = 100 };
        profile.Haptics.BoostQuiet = false;
        var plan = new Plan(profile, new(), new(true, false), false, false, FocusMode.Game);
        using var worker = new ControllerHost(plan, () => device, (_, _) => target, _ => true);
        void Until(Func<bool> f, string message) => Require(SpinWait.SpinUntil(f, 2500), message);
        Until(() => worker.Live.Active, "Feedback host setup.");
        target.GameOutput(0x79d0);
        Until(() => device.Features.Any(d => d[1] == 0xeb && d[6] == 0xd0 && d[8] == 0x79), "Game motor forwarding.");
        Until(() => worker.Live.RecentGame.Levels.Packed == 0x79d0, "Recent game output.");
        worker.Apply(plan with { Focus = FocusMode.Settings });
        Until(() => device.Features.Any(d => d[1] == 0xeb && d[6] == 0 && d[8] == 0), "Stop game output on focus change.");
        Require(target.Motors == 0 && worker.Live.LastGameAt != 0, "Clear stale state but retain game diagnostics.");
        using var started = new ManualResetEventSlim();
        using var ready = new ManualResetEventSlim();
        device.BeforeWrite = x =>
        {
            if (x[1] != 0x8f) return;
            started.Set();
            ready.Wait(1500);
            throw new IOException("Simulated unsupported native click.");
        };
        device.Set(DeckButton.RightPadClick);
        Until(() => started.IsSet, "No native haptic pulse.");
        int submitted = target.Events.Count;
        device.Set();
        Require(SpinWait.SpinUntil(() => target.Events.Count >= submitted + 5, 750), "Feature I/O blocked input.");
        ready.Set();
        Until(() => worker.Live.Feedback.Error != null, "A pulse error must be visible.");
        device.BeforeWrite = null;
        device.Features.Clear();
        device.Set(DeckButton.LeftPadClick);
        Until(() => device.Features.Any(d => d[1] == 0xeb && d[6] > 0 && d[8] == 0), "Failed fallback to motor taps.");
        device.Set();
        Until(() => device.Features.Any(d => d[1] == 0xeb && d[6] == 0 && d[8] == 0), "Fallback failed to stop.");
        worker.TestRumble(HapticSide.Right);
        Until(() => device.Features.Any(d => d[1] == 0xeb && d[6] == 0 && d[8] > 0), "Right motor test.");
        worker.Apply(plan with { Handoff = true });
        Until(() => target.Disposed && !worker.Live.Active, "Feedback handoff failed.");
        Require(device.Features.Last()[1] == 0x8e, "A late feedback write overrode Steam handoff.");
        Console.WriteLine("Game motor routing, background writes, rejected pulse recovery, side tests and handoff passed.");
    }

    private static void ExternalSession()
    {
        var input = new SimulatedDeck { IsDeck = false };
        var plan = new Plan(ViceCityProfiles.Create(VicePreset.PcKeys), new Calibration(), default, false, false, FocusMode.Game);
        var output = new ConcurrentQueue<MappedFrame>();
        using (var worker = new ControllerHost(plan, () => input, desktop: f => { output.Enqueue(f); return true; }))
        {
            Require(SpinWait.SpinUntil(() => worker.Live.Active, 2000), "External controller did not connect.");
            input.Set(DeckButton.Y);
            Require(SpinWait.SpinUntil(() => output.Any(f => f.Driving && f.Keys.Has('F')), 2000), "External vehicle entry.");
            input.Set(DeckButton.A);
            Require(SpinWait.SpinUntil(() => output.Any(f => f.Keys.Has('W')), 2000), "External accelerator.");
            input.Set();
            worker.Apply(plan with { Focus = FocusMode.Tester });
            Require(SpinWait.SpinUntil(() => worker.Live.Raw.Buttons == 0, 2000), "External neutral.");
            input.Set(DeckButton.View | DeckButton.B);
            Require(SpinWait.SpinUntil(() => output.Any(f => f.Keys.Has(27) && !f.Keys.Has(9)), 2000), "Exit tester by Select + Circle.");
        }
        Require(input.Features.IsEmpty && output.Last().Keys == default, "External controller must stay read-only and release keys.");
        Console.WriteLine("External controller simulation passed. Verified driving, tester navigation and read-only input.");
    }

    private static void ControllerSession()
    {
        var input=new SimulatedDeck();
        var outputs=new ConcurrentQueue<SimulatedPad>();
        var mouse=new ConcurrentQueue<MappedFrame>();
        var commands=new ConcurrentQueue<Command>();
        var plan = new Plan(new Profile(),new Calibration(),new DriverProbe(true,false),false,false,FocusMode.Game);
        var worker = new ControllerHost(plan, ()=>input,
            (kind,_)=> {var pad=new SimulatedPad(kind);outputs.Enqueue(pad);return pad;},
            f=>{mouse.Enqueue(f);return true;});
        void Await(Func<bool> expected,string name)
        {
            Require(SpinWait.SpinUntil(expected,3000),name+" timed out. "+worker.Live);
        }
        try
        {
            worker.Requested+=commands.Enqueue;
            Await(()=>worker.Live.Active && outputs.Count==1,"Xbox connect");
            var xbox=outputs.First();
            input.Set(DeckButton.X,0,1);
            Await(()=>xbox.Events.Any(f=>f.Buttons==PadButtons.X && f.RightTrigger==1),"Real input loop maps X and RT");
            Require(input.Features.Any(f=>f[1]==0x81) && input.Features.Any(f=>f[1]==0x87),"Claim firmware");
            input.Set(DeckButton.QuickAccess);
            Await(()=>commands.Contains(Command.Overlay),"Quick Access");
            input.Set();
            worker.Apply(plan=plan with {Focus=FocusMode.Settings});
            Await(()=>worker.Live.Raw.Buttons==0 && worker.Live.Raw.RightTrigger==0,"Neutral after focus");
            input.Set(r:1);
            Await(()=>mouse.Any(f=>f.Keys.Has(1)),"Click in settings");
            mouse.Clear();
            worker.Apply(plan=plan with {Profile=SettingsFile.Clone(plan.Profile)});
            Await(()=>mouse.Count>=6,"Slider updates");
            Require(mouse.All(f=>f.Keys.Has(1)),"Click drag interrupted by a profile update");
            input.Set();
            Await(()=>mouse.Any(f=>f.Keys==default),"Button released");
            worker.Apply(plan=plan with {Focus=FocusMode.Tester});
            int submitted=xbox.Events.Count;
            Await(()=>xbox.Events.Count>submitted+7,"Tester entered");
            input.Set(DeckButton.X);
            Await(()=>worker.Live.Raw.Buttons==DeckButton.X,"Raw tester");
            Require(xbox.Events.Last().Buttons==0,"Tester leaked input into game");
            input.Set(DeckButton.Steam,r:1);
            Await(()=>mouse.LastOrDefault().Keys.Has(1),"Tester Steam pointer");
            input.Set();
            Await(()=>worker.Live.Raw.Buttons==0,"Tester released");
            worker.Apply(plan=plan with {Focus=FocusMode.Game, Profile=new Profile {Output=OutputKind.DualSense}});
            Await(()=>xbox.Disposed && worker.Live.Backend=="DualSense","Change controller");
            Require(xbox.Events.Last().Buttons==0 && xbox.Events.Last().RightTrigger==0,"Neutral on disconnect");
            input.Set(DeckButton.A);
            Await(()=>outputs.Last().Events.Any(f=>f.Buttons==PadButtons.A),"New output");
            worker.TestRumble();
            Await(()=>input.Features.Any(f=>f[1]==0xeb && f[7]!=0),"Rumble");
            worker.Apply(plan=plan with {Handoff=true});
            Await(()=>worker.Live.Connected && !worker.Live.Active && outputs.Last().Disposed,"Steam release");
            Require(input.Features.Last()[1]==0x8e && input.Features.Any(f=>f[1]==0x85),"Restore on handoff");
            input.Set();
            worker.Apply(plan=plan with {Handoff=false,Drivers=default,Focus=FocusMode.Settings});
            Await(()=>worker.Live.Backend=="Windows","Driver-free navigation in setup");
            worker.Apply(plan=plan with {Focus=FocusMode.Game});
            Await(()=>worker.Live.Connected && !worker.Live.Active,"No driver fallback");
            worker.Apply(plan=plan with {Profile=Profile.Desktop()});
            Await(()=>worker.Live.Backend=="Windows","Desktop mode");
            worker.Suspend(true);
            Await(()=>!worker.Live.Connected && input.Disposed!=0,"Suspend");
            worker.Suspend(false);
            Await(()=>worker.Live.Connected && worker.Live.Active,"Resume");
            worker.Apply(plan=plan with {Paused=true});
            Await(()=>!worker.Live.Connected && input.Disposed>=2,"Paused");
            worker.Apply(plan with {Paused=false});
            Await(()=>worker.Live.Connected,"Resumed");
        }
        finally { worker.Dispose(); }
        Require(mouse.Last().Keys==default && input.Features.Last()[1]==0x8e && input.Disposed>=3,"Disposal cleanup");
        Console.WriteLine("Simulated physical Deck sessions passed. Confirmed output switching, neutral tester, rumble, drag, Steam handoff, suspend, resume and cleanup.");
    }
}
