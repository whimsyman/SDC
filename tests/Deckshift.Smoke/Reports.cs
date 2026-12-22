using System.IO;
using System.Net;
using System.Net.Http;
using Deckshift.Core;
using Deckshift.Desktop;

internal static partial class Program
{
    private sealed class FakeSite : HttpMessageHandler
    {
        public string? Reports = "https://sdc-reports.example.workers.dev";
        public HttpStatusCode Answer = HttpStatusCode.OK;
        public readonly List<(string Path, string Body)> Posts = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
        {
            if (request.Method == HttpMethod.Get)
            {
                Require(request.RequestUri!.ToString() == Diagnostics.Settings, "Report address came from somewhere else.");
                return new(HttpStatusCode.OK) { Content = new StringContent(Reports == null ? "{}" : $"{{\"reports\":\"{Reports}\"}}") };
            }
            Require(request.RequestUri!.Host == "sdc-reports.example.workers.dev", "Report left for an unknown host.");
            Posts.Add((request.RequestUri.AbsolutePath, await request.Content!.ReadAsStringAsync(stop)));
            return new(Answer);
        }
    }

    private static async Task ReportingTests()
    {
        string folder = Path.Combine(Path.GetTempPath(), "sdc-reports-" + Guid.NewGuid().ToString("N"));
        try
        {
            var site = new FakeSite();
            using var service = new Diagnostics("SDC", folder, new HttpClient(site));
            void Log(string text) { service.Error(text); service.FlushErrors(true); }
            Require(service.Consent.Choice == ReportChoice.Unasked, "Reports must wait for an answer.");
            Log("before asking"); service.Add(service.Make(ReportKind.Usage));
            Require(service.Waiting().Length == 0 && !await service.Deliver() && site.Posts.Count == 0, "Something was kept before the question was answered.");
            service.Choose(false); Log("after no"); service.Add(service.Make(ReportKind.Usage));
            Require(service.Waiting().Length == 0, "Something was kept after a no.");
            Require(await service.Send(service.Make(ReportKind.Problem) with { Note = "hello" }) && site.Posts.Count == 1, "A problem someone sends themselves must go out.");
            service.Choose(true);
            string id = service.Consent.Id;
            Log($@"Broken file C:\Users\{Environment.UserName}\x.json on {Environment.MachineName}");
            Require(await service.Deliver() && site.Posts.Count == 2 && service.Waiting().Length == 0, "Error report not sent.");
            Require(!site.Posts[1].Body.Contains(Environment.MachineName, StringComparison.OrdinalIgnoreCase) && site.Posts[1].Body.Contains("Broken file") &&
                site.Posts[1].Body.Contains(id), "Error report contents.");
            // reports/test.mjs feeds this one to the collector.
            var use = new ControlUse { Minutes = 12.5, Buttons = { ["A"] = new(40, 85, 2, 1) }, LeftStick = new(3, 8, 99), RightStick = new(4, 9, 98), RightTrigger = 100 };
            var full = service.Make(ReportKind.Usage) with { Settings = new() { ["padSpeed"] = 110 },
                Games = [new() { Game = "Unturned", Output = "KeyboardMouse", Route = "Sdc", Automatic = true, Controls = use, Counters = new() { ["gaps"] = 3 } }] };
            Directory.CreateDirectory("artifacts"); File.WriteAllBytes("artifacts/report.json", full.ToBytes());
            using (var other = new Diagnostics("DeckManager", folder, new HttpClient(site))) Require(other.On && other.Consent.Id == id, "Both apps share one choice.");
            site.Answer = HttpStatusCode.ServiceUnavailable;
            for (int i = 0; i < 60; i++) service.Add(service.Make(ReportKind.Usage));
            Require(!await service.Deliver() && service.Waiting().Length == 40, "Offline reports must wait, up to a limit.");
            int posts = site.Posts.Count;
            Require(!await service.Deliver() && site.Posts.Count == posts, "A failed send must not repeat right away.");
            Require(!await service.Forget() && service.Waiting().Length == 0 && service.Consent.Id == id, "The id stays until the online copy is gone.");
            site.Answer = HttpStatusCode.OK;
            Require(await service.Forget() && site.Posts[^1] is { Path: "/forget" } last && last.Body.Contains(id) && service.Consent.Id != id, "Delete my reports.");
            foreach (var bad in new[] { "http://a.workers.dev", "https://evil.example", "https://workers.dev.evil.example", "https://u:p@a.workers.dev", "https://a.workers.dev:444", "file:///c:/x", null, "https://notjustloofy.dev" })
                Require(Diagnostics.Trusted(bad) == null, "Accepted report address " + bad);
            Require(Diagnostics.Trusted("https://reports.justloofy.dev") != null, "Refused the project's own domain.");
            var quiet = new FakeSite { Reports = null };
            using var early = new Diagnostics("SDC", folder, new HttpClient(quiet));
            early.Add(early.Make(ReportKind.Usage));
            Require(!await early.Deliver() && quiet.Posts.Count == 0 && early.Waiting().Length == 1, "Without an address reports stay on the PC.");
            Console.WriteLine("Reports passed the question, no, yes, removal of names, offline limit, delete, trusted address and missing address.");
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }
}
