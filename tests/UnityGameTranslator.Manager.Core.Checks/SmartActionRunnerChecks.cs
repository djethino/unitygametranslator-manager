using System.Net;
using System.Text;
using System.Text.Json;
using UnityGameTranslator.Manager.Core.Api;
using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.Model;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>
/// The smart's cases run through the pass's own door (<see cref="PassModel"/>) on a stand-in server that answers each question as told: the verdict of an action, the model and the
/// level chosen PER ACTION reaching the server, a refusal of the request that stops the run.
/// </summary>
internal static class SmartActionRunnerChecks
{
    private sealed class Server : HttpMessageHandler
    {
        public Func<SmartActionCase, string> Say { get; set; } = c => c.RightReply;
        public bool RefuseSchemas { get; set; }

        /// <summary>The questions asked (the one-token loading of a model is not one): the case, the model and the reasoning field each went with.</summary>
        public List<(SmartActionCase Case, string Model, string? Effort)> Seen { get; } = new();

        private readonly IReadOnlyList<SmartActionCase> _cases = SmartActionCases.Build("English", "French");

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/api/ps", StringComparison.Ordinal)) return Json("{\"models\":[]}");
            if (request.Content is null) return new HttpResponseMessage(HttpStatusCode.NotFound);
            using var sent = JsonDocument.Parse(await request.Content.ReadAsStringAsync(cancellationToken));
            var root = sent.RootElement;
            if (!root.TryGetProperty("messages", out var messages)) return Json("{}");
            // the one-token request that loads the model before its first question
            if (root.TryGetProperty("max_tokens", out var max) && max.GetInt32() == 1 && messages.GetArrayLength() == 1) return Answer("ok");

            var contents = messages.EnumerateArray().Select(m => m.GetProperty("content").GetString() ?? "").ToList();
            var c = _cases.FirstOrDefault(x => contents.Contains(x.Question)) ?? _cases.FirstOrDefault(x => contents.Any(text => text.Contains(x.Question, StringComparison.Ordinal)));
            if (c is null) return Answer("");
            Seen.Add((c, root.GetProperty("model").GetString()!, root.TryGetProperty("reasoning_effort", out var e) ? e.GetString() : null));
            if (RefuseSchemas && root.TryGetProperty("response_format", out _))
                return new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("{\"error\":{\"message\":\"response_format is not supported\"}}", Encoding.UTF8, "application/json") };
            return Answer(Say(c));
        }

        private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

        private static HttpResponseMessage Answer(string content) => Json(JsonSerializer.Serialize(new { choices = new[] { new { message = new { content } } } }));
    }

    private static readonly SmartServer Address = new("http://127.0.0.1:1", null, SmartServerSource.Own);

    private static Task<IReadOnlyList<SmartActionResult>> Run(Server s, SmartSettings chosen, IReadOnlyList<SmartActionCase>? cases = null, List<SmartCaseResult>? told = null)
    {
        var probe = new AiServerProbe(new HttpClient(s, false), () => new HttpClient(s, false));
        return SmartActionRunner.RunAsync(context => new PassModel(probe, Address, kind => SmartResolver.For(kind, chosen, null, null), context), probe,
            cases ?? SmartActionCases.Build("English", "French"), progress: r => told?.Add(r));
    }

    private static SmartSettings OneModel() => new() { All = new SmartKindChoice { Model = "m" } };

    /// <summary>The structured cases: their judge reads an object, so free text is never a right answer (a line of the translation may be any text).</summary>
    private static List<SmartActionCase> Structured() => SmartActionCases.Build("English", "French").Where(c => c.Schema.Length > 0).ToList();

    public static void Running()
    {
        Program.Section("Smart action runner: asked through the pass's own door, a model and a level per action");

        // the structured steps: a case's right reply IS what the model sends. A free step's right reply is what the mod's path gives back after it (LineHandler.Answer: markers
        // decoded, the answer put in shape), not what a model sends: its judge is held by SmartActionCasesChecks, and its model and level below
        var told = new List<SmartCaseResult>();
        var good = new Server();
        var all = Run(good, OneModel(), Structured(), told).GetAwaiter().GetResult();
        Program.Check(all.All(a => a.Verdict == ActionVerdict.Holds) && told.Count == Structured().Count && good.Seen.Count >= told.Count,
            "a model that answers every case right holds every action, and each result is told as it comes",
            string.Join(", ", all.Select(a => a.Action + ":" + a.Verdict)) + " | " + string.Join(" | ", told.Where(r => !r.Right).Select(r => $"{r.Case.Step}/{r.Case.Name}: {r.Failure ?? r.Refusal}")));

        var routing = SmartActionCases.Build("English", "French").Where(c => c.Action == "routing").ToList();

        // an empty first answer is drawn again, as a pass draws it: right, and the result says what it cost and why
        int firstDraws = 0;
        var redrawnTold = new List<SmartCaseResult>();
        Run(new Server { Say = c => c.Question == routing[0].Question && firstDraws++ == 0 ? "" : c.RightReply }, OneModel(), routing, redrawnTold).GetAwaiter().GetResult();
        Program.Check(redrawnTold[0].Right && redrawnTold[0].Requests == 2 && redrawnTold[0].Redrawn == "the first answer was empty" && redrawnTold.Skip(1).All(r => r.Requests == 1 && r.Redrawn is null),
            "an answer right only on its second draw says it cost two requests and why, the others one", string.Join(" | ", redrawnTold.Select(r => $"{r.Requests} {r.Redrawn}")));
        var oneWrong = Run(new Server { Say = c => c.Question == routing[0].Question ? c.WrongReply : c.RightReply }, OneModel()).GetAwaiter().GetResult();
        Program.Check(oneWrong.Single(a => a.Action == "routing").Verdict == ActionVerdict.Almost && oneWrong.Single(a => a.Action == "holes").Verdict == ActionVerdict.Holds,
            "one case wrong is « almost », never « holds », and says nothing of the other actions", string.Join(", ", oneWrong.Select(a => a.Action + ":" + a.Verdict)));
        Program.Check(oneWrong.Single(a => a.Action == "routing").Cases[0].Failure!.Contains("answered"), "the failure of a case says what was answered", oneWrong.Single(a => a.Action == "routing").Cases[0].Failure ?? "");

        var twoWrong = Run(new Server { Say = c => routing.Take(2).Any(r => r.Question == c.Question) ? c.WrongReply : c.RightReply }, OneModel()).GetAwaiter().GetResult();
        Program.Check(twoWrong.Single(a => a.Action == "routing").Verdict == ActionVerdict.DoesNotHold, "two cases wrong, it does not hold", "");

        var chatty = Run(new Server { Say = _ => "yes, I think so" }, OneModel(), Structured()).GetAwaiter().GetResult();
        Program.Check(chatty.All(a => a.Verdict == ActionVerdict.DoesNotHold), "free text where an object was asked holds nothing", string.Join(", ", chatty.Select(a => a.Action + ":" + a.Verdict)));

        // 🔴 what the window could not do before: each action asked of ITS model, at ITS level, the level sent as the pass sends it for the step
        var perAction = new SmartSettings { All = new SmartKindChoice { Model = "big" } };
        perAction.Kinds["routing"] = new SmartKindChoice { Model = "small", Effort = SmartEfforts.Low };
        perAction.Kinds["holes"] = new SmartKindChoice { Model = "other", Effort = SmartEfforts.ModelDefault };
        var levels = new Server();
        Run(levels, perAction).GetAwaiter().GetResult();
        bool AsChosen((SmartActionCase Case, string Model, string? Effort) s)
        {
            var choice = perAction.ChoiceFor(s.Case.Action)!;
            return s.Model == choice.Model && s.Effort == SmartEfforts.Field(PassSteps.Of(s.Case.Step)!.Reasons, choice.Effort);
        }
        Program.Check(levels.Seen.Count > 0 && levels.Seen.All(AsChosen) && levels.Seen.Select(s => s.Model).Distinct().Count() == 3,
            "each action is asked of the model chosen for it, at the level the pass sends for its step (Recommended where nothing else is chosen)",
            string.Join(", ", levels.Seen.Select(s => $"{s.Case.Step}:{s.Model}/{s.Effort ?? "-"}").Distinct()));

        var refusing = new Server { RefuseSchemas = true };
        var refused = Run(refusing, OneModel(), Structured()).GetAwaiter().GetResult();
        Program.Check(refusing.Seen.Count == 1 && refused.Count(a => a.Verdict == ActionVerdict.ServerRefused) == 1 && refused.Count(a => a.Verdict == ActionVerdict.NotAsked) == refused.Count - 1,
            "a server that does not take the schema is asked once: the action it refused is « the server refused », the others were not asked",
            $"{refusing.Seen.Count} questions; " + string.Join(", ", refused.Select(a => a.Action + ":" + a.Verdict)));

        var nothingChosen = Run(new Server(), new SmartSettings(), routing).GetAwaiter().GetResult();
        Program.Check(nothingChosen.Single().Verdict == ActionVerdict.ServerRefused && nothingChosen.Single().Cases[0].Refusal is { Length: > 0 },
            "an action with no model chosen is not asked, and says why", nothingChosen.Single().Cases[0].Refusal ?? "");

        var cost = SmartActionRunner.Cost(SmartActionCases.Build("English", "French"));
        Program.Check(cost.Cases == SmartActionCases.Build("English", "French").Count && cost.Requests == cost.Cases && cost.Characters > 1000, "what a run costs is counted from the cases, before it", $"{cost.Cases} cases, {cost.Characters} characters");
    }
}
