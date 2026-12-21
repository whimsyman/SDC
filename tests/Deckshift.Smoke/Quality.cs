using System.Collections.Concurrent;
using System.IO;
using Deckshift.Core;
using Deckshift.Desktop;
using Deckshift.Windows;

internal static partial class Program
{
    private sealed class TraceDeck : IDeckConnection
    {
        public readonly ConcurrentQueue<DeckButton> Samples = new();
        public readonly ConcurrentQueue<byte[]> Features = new();
        private uint _sequence;
        public DeckState Read()
        {
            Thread.Sleep(1);
            Samples.TryDequeue(out var buttons);
            return new DeckState { Sequence = ++_sequence, Buttons = buttons,
                LeftPad = new(-.94f, .4f), RightPad = new(.82f, -.25f) };
        }
        public void Write(byte[] feature) => Features.Enqueue(feature);
        public void Dispose() { }
    }

    private static void QualitySessions()
    {
        static void Wait(Func<bool> predicate, string message) =>
            Require(SpinWait.SpinUntil(predicate, 6000), message);
        foreach (var kind in new[] { OutputKind.Xbox360, OutputKind.DualShock4, OutputKind.DualSense,
            OutputKind.PlayStation2, OutputKind.PlayStation3 })
        {
            var plan = new Plan(new Profile { Output = kind }, new(), new(true, false), false, false, FocusMode.Game);
            var deck = new TraceDeck();
            var target = new SimulatedPad(kind);
            var keys = new ConcurrentQueue<MappedFrame>();
            using var host = new ControllerHost(plan, () => deck, (_, _) => target, f => { keys.Enqueue(f); return true; });
            Wait(() => host.Live.Active, "Gamepad did not start.");
            void Add(DeckButton b, int count)
            {
                for (int i = 0; i < count; i++) deck.Samples.Enqueue(b);
            }
            var directions = new[] { DeckButton.Up, DeckButton.Down, DeckButton.Left, DeckButton.Right };
            var faces = new[] { DeckButton.A, DeckButton.B, DeckButton.X, DeckButton.Y };
            foreach (var button in faces.Concat(directions))
            {
                Add(button, 6);
                Add(0, 1);
                Add(button, 8);
                Add(0, 8);
            }
            Add(DeckButton.LeftPadTouch | DeckButton.RightPadTouch, 6);
            Wait(() => deck.Samples.IsEmpty && host.Health.MergedDpad == 4 &&
                (plan.Profile.Touchpad || host.Health.GuardedTouches != 0), "Did not account for contact.");
            var h = host.Health;
            Require(h.RawFace == 8 && h.SentFace == 4 && h.RawDpad == 8 && h.SentDpad == 4 &&
                h.MergedButtons == 4 && h.MergedDpad == 4, kind + " raw or virtual count wrong. " + h);
            var actions = target.Events.Select(f => f.Buttons).ToArray();
            var presses = actions.Where((b, i) => b != 0 && (i == 0 || b != actions[i-1])).ToArray();
            Require(presses.SequenceEqual([PadButtons.A, PadButtons.B, PadButtons.X, PadButtons.Y, PadButtons.Up,
                PadButtons.Down, PadButtons.Left, PadButtons.Right]), kind + " duplicated a face button or direction.");
            Require(keys.All(f => f.Keys == default && f.MouseX == 0 && f.MouseY == 0 && f.Wheel == 0),
                "Game input generated a second Windows input.");
            Require(target.Events.All(f => f.RightStick == default), "Unintended right-stick input.");
            host.Apply(plan with { Focus = FocusMode.OriginalDesktop, Route = InputRoute.NativeDesktop });
            Wait(() => !host.Live.Active && deck.Features.Last()[1] == 0x8e, "Native desktop did not release firmware.");
            Require(!target.Disposed && target.Events.Last().Buttons == 0, "Gamepad was not parked at neutral.");
            keys.Clear();
            Add(DeckButton.A, 70);
            Wait(() => host.Live.Raw.Has(DeckButton.A), "Missed native button.");
            Require(keys.IsEmpty, "A native desktop click was duplicated by SDC.");
            target.Events.Clear();
            host.Apply(plan);
            Wait(() => host.Live.Active && host.Live.Raw.Buttons == 0 && deck.Samples.IsEmpty, "Did not return from desktop.");
            Require(target.Events.All(f => f.Buttons == 0), "Replayed a button across ownership change.");
            Add(DeckButton.X, 10);
            Wait(() => target.Events.Any(f => f.Has(PadButtons.X)), "New button did not work after return.");
            host.Apply(plan with { Handoff = true, Route = InputRoute.SteamGame, SteamContext = true });
            Wait(() => !host.Live.Active && target.Disposed && deck.Samples.IsEmpty, "Did not release to Steam.");
            int features = deck.Features.Count;
            Add(0, 8); Add(DeckButton.A | DeckButton.Down, 12);
            Wait(() => host.Health.HandedPresses >= 2, "Missing Steam route metrics.");
            Require(deck.Features.Count == features && target.Events.Last().Buttons == 0, "Wrote after Steam took over.");
            host.ClearHealth();
            Wait(() => host.Health.Samples > 0 && host.Health.SentFace == 0, "Could not clear counters.");
            Console.WriteLine(kind + " passed all A/B/X/Y and D-pad dropouts, stray contacts, native mouse and Steam handoff.");
        }
        for (int pixel = -1920; pixel < 1280; pixel++)
        {
            int result = DesktopOutput.Pixel(pixel, 1, -1920, 3200);
            Require(result * 3200 / 65536 - 1920 == Math.Min(1279, pixel + 1), "Pixel mouse rounding or monitor origin.");
        }
        Require(DesktopOutput.Pixel(0, -9000, 0, 1280) * 1280 / 65536 == 0, "Clamp to left edge.");
        Require(DesktopOutput.Pixel(0, 9000, 0, 1280) * 1280 / 65536 == 1279, "Clamp to right edge.");
        Console.WriteLine("Pixel pointer verified across 3,200 positions, negative offsets and screen edges.");
    }

    private sealed class FakeIssues : IIssueClient
    {
        public int Checks, Posts;
        public string Name = "tester";
        public bool Fail;
        public TaskCompletionSource<string>? Hold;
        public Task<string> Account(CancellationToken stop)
        {
            Checks++;
            return Hold?.Task.WaitAsync(stop) ?? Task.FromResult(Name);
        }
        public Task<int> Post(HealthReport report, CancellationToken stop)
        {
            Posts++;
            Require(report.Body.StartsWith("Automatic report") && report.Title.Contains("dropouts"), "Incorrect report.");
            return Fail ? Task.FromException<int>(new IOException("test")) : Task.FromResult(123);
        }
    }

    private static async Task ReportingTests()
    {
        var now = DateTimeOffset.UtcNow;
        var data = new InputHealth { MergedButtons = 4, Samples = 500 };
        var client = new FakeIssues();
        var store = new ReportConsent();
        using var service = new IssueReports(store, client, c => store = c);
        await service.Check(data, now);
        Require(client.Checks == 0 && client.Posts == 0, "Automatic data sharing was not off by default.");
        service.Enable("tester");
        await service.Check(default, now);
        Require(client.Checks == 0, "An empty report checked the network.");
        await service.Check(data, now);
        Require(store.Issue == 123 && client.Posts == 1 && store.LastAttempt == now, "Issue not recorded.");
        using var second = new IssueReports(store, client, c => store = c);
        await second.Check(data with { Interruptions = 4 }, now.AddHours(23));
        await second.Check(data, now.AddDays(2));
        Require(client.Posts == 1, "Repeated issue or failed daily cap across app restarts.");
        client.Name = "other-account";
        await second.Check(data with { Interruptions = 4 }, now.AddDays(3));
        Require(!store.Enabled && client.Posts == 1, "Changed GitHub user was allowed to post.");
        client.Name = "tester";
        client.Fail = true;
        using var failure = new IssueReports(new(), client, c => store = c);
        failure.Enable("tester");
        await failure.Check(data, now);
        await failure.Check(data, now.AddHours(20));
        Require(client.Posts == 2 && failure.Message != null && store.Issue == null, "Unconfirmed POST retried or marked successful.");
        client.Hold = new();
        var task = failure.Check(data, now.AddDays(2));
        Require(failure.Busy, "Account check did not start.");
        failure.Disable();
        await task;
        Require(!store.Enabled && client.Posts == 2, "Disabling while in progress did not cancel the pending report.");
        using var noStorage = new IssueReports(new ReportConsent { Accepted = 1, Account = "tester" }, client, _ => throw new IOException());
        client.Hold = null;
        await noStorage.Check(data, now);
        Require(client.Posts == 2, "Posted without a durable rate limit.");
        Console.WriteLine("Mock issue sink passed opt-in, identity, daily cap, deduplication, offline, cancellation and storage failure.");
    }
}
