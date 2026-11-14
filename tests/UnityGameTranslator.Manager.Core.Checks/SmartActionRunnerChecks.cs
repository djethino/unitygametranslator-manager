using System.Net;
using System.Text;
using System.Text.Json;
using UnityGameTranslator.Manager.Core.Api;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>The smart's cases run on a stand-in server that answers each question as told: the verdict of an action, the level chosen per action, a refusal that stops the run.</summary>
internal static class SmartActionRunnerChecks
{
    private sealed class Server : HttpMessageHandler
    {
        public Func<SmartActionCase, string> Say { get; set; } = c => c.RightReply;
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public List<(string Question, string? Effort)> Seen { get; } = new();
        private readonly IReadOnlyList<SmartActionCase> _cases = SmartActionCases.Build();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            using var sent = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            string question = sent.RootElement.GetProperty("messages")[1].GetProperty("content").GetString()!;
            Seen.Add((question, sent.RootElement.TryGetProperty("reasoning_effort", out var e) ? e.GetString() : null));
            if (Status != HttpStatusCode.OK) return new HttpResponseMessage(Status) { Content = new StringContent("{\"error\":{\"message\":\"response_format is not supported\"}}", Encoding.UTF8, "application/json") };
            var c = _cases.First(x => x.Question == question);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new { choices = new[] { new { message = new { content = Say(c) } } } }), Encoding.UTF8, "application/json") };
        }
    }

    private static Task<IReadOnlyList<SmartActionResult>> Run(Server s, Func<string, string?> effort, List<SmartCaseResult>? told = null)
    {
        var probe = new AiServerProbe(new HttpClient(s, false), () => new HttpClient(s, false));
        return SmartActionRunner.RunAsync(probe, "http://127.0.0.1:1", "m", SmartActionCases.Build(), effort, progress: r => told?.Add(r));
    }

    public static void Running()
    {
        Program.Section("Smart action runner: what a model is said to hold");

        var told = new List<SmartCaseResult>();
        var good = new Server();
        var all = Run(good, _ => null, told).GetAwaiter().GetResult();
        Program.Check(all.All(a => a.Verdict == ActionVerdict.Holds) && told.Count == SmartActionCases.Build().Count && good.Seen.Count == told.Count,
            "a model that answers every case right holds every action, and each result is told as it comes", string.Join(", ", all.Select(a => a.Action + ":" + a.Verdict)));

        var routing = SmartActionCases.Build().Where(c => c.Action == "routing").ToList();
        var oneWrong = Run(new Server { Say = c => c.Question == routing[0].Question ? c.WrongReply : c.RightReply }, _ => null).GetAwaiter().GetResult();
        Program.Check(oneWrong.Single(a => a.Action == "routing").Verdict == ActionVerdict.Almost && oneWrong.Single(a => a.Action == "holes").Verdict == ActionVerdict.Holds,
            "one case wrong is « almost », never « holds », and says nothing of the other actions", string.Join(", ", oneWrong.Select(a => a.Action + ":" + a.Verdict)));
        Program.Check(oneWrong.Single(a => a.Action == "routing").Cases[0].Failure!.Contains("answered"), "the failure of a case says what was answered", oneWrong.Single(a => a.Action == "routing").Cases[0].Failure ?? "");

        var twoWrong = Run(new Server { Say = c => routing.Take(2).Any(r => r.Question == c.Question) ? c.WrongReply : c.RightReply }, _ => null).GetAwaiter().GetResult();
        Program.Check(twoWrong.Single(a => a.Action == "routing").Verdict == ActionVerdict.DoesNotHold, "two cases wrong, it does not hold", "");

        var chatty = Run(new Server { Say = c => "yes, I think so" }, _ => null).GetAwaiter().GetResult();
        Program.Check(chatty.All(a => a.Verdict == ActionVerdict.DoesNotHold), "free text where an object was asked holds nothing", string.Join(", ", chatty.Select(a => a.Action + ":" + a.Verdict)));

        var levels = new Server();
        Run(levels, a => a switch { "routing" => "none", "holes" => "low", _ => null }).GetAwaiter().GetResult();
        Program.Check(levels.Seen.All(s => SmartActionCases.Build().First(c => c.Question == s.Question).Action switch { "routing" => s.Effort == "none", "holes" => s.Effort == "low", _ => s.Effort is null }),
            "each action is asked at the level chosen for it", string.Join(", ", levels.Seen.Select(s => s.Effort ?? "-").Distinct()));

        var refusing = new Server { Status = HttpStatusCode.BadRequest };
        var refused = Run(refusing, _ => null).GetAwaiter().GetResult();
        Program.Check(refusing.Seen.Count == 1 && refused.Any(a => a.Verdict == ActionVerdict.ServerRefused) && refused.Count(a => a.Verdict == ActionVerdict.NotAsked) == 2,
            "a server that does not take the schema is asked once: the action it refused is « the server refused », the others were not asked", $"{refusing.Seen.Count} requests; " + string.Join(", ", refused.Select(a => a.Action + ":" + a.Verdict)));

        var cost = SmartActionRunner.Cost(SmartActionCases.Build());
        Program.Check(cost.Cases == SmartActionCases.Build().Count && cost.Requests == cost.Cases && cost.Characters > 1000, "what a run costs is counted from the cases, before it", $"{cost.Cases} cases, {cost.Characters} characters");
    }
}
