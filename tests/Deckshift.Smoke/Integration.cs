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
        DesktopEvents();
        LegacyLoopback();
        foreach(var kind in new[]{OutputKind.Xbox360, OutputKind.PlayStation2, OutputKind.PlayStation3, OutputKind.DualShock4, OutputKind.DualSense})
        {
            var p=new Profile {Output=kind};
            var frame=new Mapper().Map(new DeckState { Buttons=DeckButton.X },p,.004f);
            Require(ControllerWindow.DescribeOutput(frame,p)==(p.PlayStation?"Square":"X"),"Output label for X");
            frame=new Mapper().Map(new DeckState {Buttons=DeckButton.X | DeckButton.Steam},p,.004f);
            Require(ControllerWindow.DescribeOutput(frame,p)=="On-screen keyboard","Steam+X layer");
        }
        ControllerSession();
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
        Require(ControllerWindow.IsWindowsShell("Explorer.EXE") && ControllerWindow.IsWindowsShell("SearchHost.exe") &&
            !ControllerWindow.IsWindowsShell("game.exe"),"Desktop focus rules");
        var signals=new List<Signal>();
        var panel = new PanelNavigator(s=> {signals.Add(s); return true;});
        panel.Update(new DeckState { LeftStick=new(.7f,0) },100);
        panel.Update(new DeckState { LeftStick=new(.7f,0) },101);
        panel.Update(new DeckState { LeftStick=new(.7f,0) },451);
        panel.Update(new DeckState { Buttons=DeckButton.B },455);
        panel.Update(new DeckState { Buttons=DeckButton.B },466);
        panel.Update(new DeckState { Buttons=DeckButton.A },481);
        Require(signals.SequenceEqual([Signal.PanelRight,Signal.PanelRight,Signal.PanelBack,Signal.PanelAccept]),"Overlay repeat and edge behavior");
        var repeat=new NavigationRepeat();
        bool Arrow(long time)
        {
            var frame=new MappedFrame();
            frame.Keys.Add(0x26); frame.Keys.Add(0x0d);
            repeat.Update(ref frame,time);
            Require(frame.Keys.Has(0x0d),"Navigation can't repeat select");
            return frame.Keys.Has(0x26);
        }
        Require(Arrow(100) && Arrow(479) && !Arrow(480) && Arrow(484) && !Arrow(566), "Repeat held direction");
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

    private sealed class SimulatedDeck : IDeckConnection
    {
        public bool IsDeck { get; init; } = true;
        private readonly object _gate = new();
        private DeckState _state;
        public readonly ConcurrentQueue<byte[]> Features=new();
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
        public void Write(byte[] feature) => Features.Enqueue(feature);
        public void Dispose()=>Interlocked.Increment(ref Disposed);
    }

    private sealed class SimulatedPad(OutputKind kind) : IVirtualPad
    {
        public readonly ConcurrentQueue<MappedFrame> Events=new();
        public string Backend => kind.ToString();
        public int Motors => 0;
        public volatile bool Disposed;
        public void Submit(in MappedFrame f, float seconds)=> Events.Enqueue(f);
        public void Dispose()=>Disposed=true;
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
