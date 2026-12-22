using System.Numerics;
using System.Text;
using Deckshift.Core;
using Xunit;

namespace Deckshift.Tests;

public class ReportTests
{
    private static ControlUse Play(params (DeckButton Button, int Ms)[] steps)
    {
        var meter = new PressMeter();
        long now = 1000;
        meter.Sample(default, now, .004f);
        foreach (var (button, ms) in steps)
        {
            meter.Sample(new DeckState { Buttons = button }, now, .004f);
            now += ms;
        }
        meter.Sample(default, now, .004f);
        return meter.Read();
    }

    [Fact]
    public void CountsPressesHoldsAndDoubles()
    {
        var use = Play((DeckButton.A, 100), (DeckButton.None, 40), (DeckButton.A, 20), (DeckButton.None, 500), (DeckButton.B, 300));
        Assert.Equal(new ButtonUse(2, 60, 1, 1), use.Buttons["A"]);
        Assert.Equal(new ButtonUse(1, 300, 0, 0), use.Buttons["B"]);
        Assert.Equal(2, use.Buttons.Count);
    }

    [Fact]
    public void AButtonHeldFromBeforeIsNotAPress()
    {
        var meter = new PressMeter();
        meter.Sample(new DeckState { Buttons = DeckButton.R1 }, 10, .004f);
        meter.Sample(default, 5000, .004f);
        Assert.False(meter.Read().Any);
    }

    [Fact]
    public void SticksReportDriftOnlyWhileUntouched()
    {
        var meter = new PressMeter();
        for (int i = 0; i < 100; i++) meter.Sample(new DeckState { LeftStick = new(.06f, 0) }, i * 4, .004f);
        for (int i = 100; i < 200; i++)
            meter.Sample(new DeckState { LeftStick = new Vector2(.15f, 0), RightStick = new(0, 1), Buttons = DeckButton.LeftStickTouch, LeftTrigger = .5f }, i * 4, .004f);
        var use = meter.Read();
        Assert.Equal(new StickUse(6, 6, 15), use.LeftStick);
        Assert.Equal(100, use.RightStick.Reach);
        Assert.Equal((50, 0), (use.LeftTrigger, use.RightTrigger));
    }

    [Fact]
    public void ReportsHoldTotalsAndNeverTheOrderOfPresses()
    {
        var one = Play((DeckButton.A, 50), (DeckButton.None, 200), (DeckButton.B, 50), (DeckButton.None, 200), (DeckButton.X, 50));
        var two = Play((DeckButton.X, 50), (DeckButton.None, 200), (DeckButton.A, 50), (DeckButton.None, 200), (DeckButton.B, 50));
        string Text(ControlUse use)
        {
            var log = new UsageLog();
            log.Add(new("Game", OutputKind.DualSense, InputRoute.Sdc, false), use, default, default);
            return Encoding.UTF8.GetString(new DiagnosticReport { Id = "x", Games = log.Take() }.ToBytes());
        }
        Assert.Equal(Text(one), Text(two));
    }

    [Fact]
    public void OneGameAddsUpAndKeepsErrorsApart()
    {
        var log = new UsageLog();
        var place = new UsagePlace("Game", OutputKind.XboxOne, InputRoute.Sdc, true);
        var use = Play((DeckButton.A, 100));
        log.Add(place, use, default, new InputHealth { Gaps = 2 });
        log.Add(place, use, new InputHealth { Gaps = 2 }, new InputHealth { Gaps = 5 });
        // The player reset the counters in between.
        log.Add(place, use, new InputHealth { Gaps = 5 }, new InputHealth { Gaps = 1 });
        log.Add(place with { Game = "Other" }, use, default, default);
        var games = log.Take();
        Assert.Equal(2, games.Count);
        var game = games.Single(g => g.Game == "Game");
        Assert.Equal((3, 6), (game.Controls.Buttons["A"].Presses, game.Counters["gaps"]));
        Assert.True(log.Empty);
    }

    [Theory]
    [InlineData(@"Could not open C:\Users\jane.doe\AppData\Local\x.json", "jane")]
    [InlineData(@"at App.Run() in D:\users\Jane Doe\src\App.cs:line 4", "Jane")]
    [InlineData("C:/Users/jane/file", "jane")]
    [InlineData("Access denied for JANE on LIVINGROOM-PC", "JANE")]
    [InlineData("Access denied for JANE on LIVINGROOM-PC", "LIVINGROOM")]
    [InlineData("mail jane@example.com now", "example.com")]
    [InlineData("connect 192.168.1.20 failed", "192.168")]
    [InlineData(@"open \\?\hid#vid_28de&pid_1205&mi_02#8&1234abcd&0&0000#{4d1e55b2}", "1234abcd")]
    [InlineData("user S-1-5-21-111-222-333-1001 missing", "333")]
    [InlineData("steam 76561198012345678", "76561198012345678")]
    [InlineData("GET https://api.example.net/x?token=secret failed", "secret")]
    public void PersonalDetailsAreRemovedFromErrors(string text, string secret) =>
        Assert.DoesNotContain(secret, Scrubber.Clean(text, "jane", "LIVINGROOM-PC"), StringComparison.OrdinalIgnoreCase);

    [Fact]
    public void UsefulPartsOfAnErrorStay()
    {
        const string text = "System.IO.IOException: USB/IP returned an invalid port 127.0.0.1:51234 (0x80070005) version 1.3.4 at ControllerHost.Work()";
        Assert.Equal(text, Scrubber.Clean(text, "jane", "PC-1"));
        Assert.InRange(Scrubber.Clean(new string('x', 90000)).Length, 100, Scrubber.Limit + 1);
        Assert.Equal("", Scrubber.Clean(null));
    }

    [Fact]
    public void RepeatedErrorsBecomeOneLine()
    {
        var log = new ErrorLog();
        var now = DateTimeOffset.UtcNow;
        for (int i = 0; i < 500; i++) log.Add("same", now.AddSeconds(i));
        for (int i = 0; i < 100; i++) log.Add("error " + i, now);
        Assert.True(log.News);
        var first = log.Take();
        Assert.Equal((30, 500), (first.Count, first[0].Count));
        Assert.False(log.News);
        log.Add("same", now);
        Assert.False(log.News);
        Assert.Equal(("same", 1), (log.Take().Single().Text, 1));
        Assert.Empty(log.Take());
    }

    [Fact]
    public void ReportsSurviveARoundTrip()
    {
        var report = new DiagnosticReport { Id = Guid.NewGuid().ToString("N"), Kind = ReportKind.Problem, App = "SDC", Version = "1.3.4", Topic = "Mouse", Note = "Zeiger springt",
            Errors = [new("a", 2, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow)], Settings = new() { ["padSpeed"] = 100 } };
        var back = DiagnosticReport.Read(report.ToBytes())!;
        Assert.Equal((report.Id, report.Kind, report.Note, 2), (back.Id, back.Kind, back.Note, back.Errors![0].Count));
        Assert.Contains("\"kind\":\"problem\"", Encoding.UTF8.GetString(report.ToBytes()));
        Assert.Null(DiagnosticReport.Read([1, 2, 3]));
    }
}
