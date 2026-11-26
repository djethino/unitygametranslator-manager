using System.Net;
using System.Text;
using System.Text.Json;
using UnityGameTranslator.Manager.Core.Api;
using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.Extraction.Questions;
using UnityGameTranslator.Manager.Core.Model;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>
/// DECISION MODELS (analyse/smart-poc-pistes.md §8 bis): the closed questions as such a model reads them, the answer handed back in the JSON the chain reads, the choice kept per
/// kind and for All actions, which models of a server are decision models, and a pass that asks a closed question of one and every other question of the general model.
/// A local stand-in server, no model.
/// </summary>
internal static class DecisionChecks
{
    /// <summary>A stand-in server: an Ollama when <see cref="Ollama"/> (its /api/show), a decision route when <see cref="Systemone"/>, a chat route always.</summary>
    private sealed class Stub : HttpMessageHandler
    {
        public bool Ollama { get; set; } = true;
        public bool Systemone { get; set; } = true;
        public HashSet<string> Deciders { get; } = new(StringComparer.Ordinal);
        /// <summary>What the decision route answers for <c>answers.q</c>; a refusal when <see cref="DecisionError"/> is set.</summary>
        public string DecisionAnswer { get; set; } = """{"type":"noul","noul":0.9}""";
        public string? DecisionError { get; set; }
        public string ChatReply { get; set; } = """{"answer":"no"}""";
        public List<(string Path, string Body)> Requests { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string path = request.RequestUri!.AbsolutePath;
            string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add((path, body));
            HttpResponseMessage Json(HttpStatusCode status, string json) => new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            if (path.EndsWith("/api/ps", StringComparison.Ordinal)) return Json(HttpStatusCode.OK, """{"models":[]}""");
            if (path.EndsWith("/api/show", StringComparison.Ordinal))
            {
                if (!Ollama) return Json(HttpStatusCode.NotFound, "404 page not found");
                using var asked = JsonDocument.Parse(body);
                string model = asked.RootElement.GetProperty("model").GetString()!;
                return Json(HttpStatusCode.OK, JsonSerializer.Serialize(new { capabilities = Deciders.Contains(model) ? new[] { "decision" } : new[] { "completion" } }));
            }
            if (path.EndsWith("/systemone", StringComparison.Ordinal))
            {
                if (!Systemone) return Json(HttpStatusCode.NotFound, "404 page not found");
                using var asked = JsonDocument.Parse(body);
                if (!Deciders.Contains(asked.RootElement.GetProperty("model").GetString()!)) return Json(HttpStatusCode.BadRequest, """{"error":"model does not support decisions"}""");
                if (DecisionError is not null) return Json(HttpStatusCode.BadRequest, DecisionError);
                return Json(HttpStatusCode.OK, "{\"answers\":{\"q\":" + DecisionAnswer + "}}");
            }
            if (path.EndsWith("/api/generate", StringComparison.Ordinal)) return Json(HttpStatusCode.OK, "{}");
            return Json(HttpStatusCode.OK, JsonSerializer.Serialize(new { choices = new[] { new { message = new { content = ChatReply } } } }));
        }
    }

    private static AiServerProbe ProbeOver(Stub stub) => new(new HttpClient(stub, false), () => new HttpClient(stub, false));

    private static readonly PassContext Context = new("A Game", "English", "French");

    private static string AnswerOf(string json) { using var d = JsonDocument.Parse(json); return d.RootElement.GetProperty("answer").GetString()!; }

    public static void Questions()
    {
        Program.Section("Decision models: the closed questions as they read them");
        Program.Check(PassSteps.All.Where(s => s.Closed).Select(s => s.Id).OrderBy(x => x).SequenceEqual(new[] { "hypotheses-code", "lexicon", "routing", "shaping" }),
            "the closed steps are the ones with a fixed answer: routing (all/some/none), the code of a family, the shaping's yes/no, the lexicon — never the wrap, asked in the middle of the translation",
            string.Join(", ", PassSteps.All.Where(s => s.Closed).Select(s => s.Id)));
        Program.Check(PassSteps.All.Where(s => s.Closed).All(s => !s.Free && s.Schema is RoutingQuestion.AnswerSchema or ShapingQuestion.YesNoSchema),
            "every closed step's answer is one of the two schemas the decision reply is written in", "");

        Program.Check(DecisionQuestions.For("selection", "anything?", Context) is null && DecisionQuestions.For("shaping-transforms", "Write the transforms?", Context) is null,
            "an open step has no decision question", "");
        var code = DecisionQuestions.For("hypotheses-code", "code:Game.dll — code, 2 uses\n  no call (2) [Hello | Bye]\n\nDoes this code hold text written in English that a player of the game reads?", Context)!;
        Program.Check(code.State.EndsWith("[Hello | Bye]", StringComparison.Ordinal) && (string?)code.Question["type"] == "noul"
                      && (string?)code.Question["instructions"] == "Does this code hold text written in English that a player of the game reads?",
            "a yes/no: the facts are the state, the question's last line the instructions", code.State);
        var shaping = DecisionQuestions.For("shaping", "Texts as stored:\n  [Ann] Hello\nDo these stored texts contain anything a player would NOT see on screen (ids, commands, speaker tags, escape codes written out, technical markers)? Answer yes or no.", Context)!;
        Program.Check(shaping.State == "Texts as stored:\n  [Ann] Hello" && shaping.Question["criteria"] is not null,
            "the shaping's « Answer yes or no. » is not sent, and its question carries what yes and no cover (wording n° 2)", shaping.Question.ToJsonString());
        var routing = DecisionQuestions.For("routing", "How many of these texts are written in English?\n\nWhere: a field\nTexts:\n- Hello", Context)!;
        Program.Check(routing.State.StartsWith("How many", StringComparison.Ordinal) && (string?)routing.Question["type"] == "choice"
                      && routing.Question["criteria"]!.AsObject().Select(p => p.Key).SequenceEqual(new[] { "all", "some", "none" }),
            "Language detection: the whole question is the state, a choice of all, some or none", "");
        Program.Check(DecisionQuestions.For("lexicon", "Lines:\n- a\nnot a question", Context) is null, "a question that does not end with one is left to the general model", "");

        JsonElement P(string json) => JsonDocument.Parse(json).RootElement;
        var place = P("""{"choice":"none","probabilities":{"all":0.1,"some":0.3,"none":0.6}}""");
        Program.Check(AnswerOf(DecisionQuestions.Reply("routing", place, 0.5)!) == "none" && AnswerOf(DecisionQuestions.Reply("routing", place, 0.7)!) == "some",
            "a place is set aside only when the model is at least as sure as the threshold; otherwise the likelier of all and some", "");
        Program.Check(AnswerOf(DecisionQuestions.Reply("shaping", P("""{"noul":0.51}"""), 0.9)!) == "yes" && AnswerOf(DecisionQuestions.Reply("lexicon", P("""{"noul":0.49}"""), 0.5)!) == "no",
            "a yes/no is yes from 0.5, whatever the routing's threshold", "");
        Program.Check(DecisionQuestions.Reply("lexicon", P("""{"choice":"x"}"""), 0.5) is null, "a reply with no probability is no answer", "");

        var at5 = DecisionQuestions.Rule("routing", Context);
        var at9 = DecisionQuestions.Rule("routing", Context with { Lines = LineSettings.Defaults with { } });
        var ninety = DecisionQuestions.Rule("routing", new PassContext("A Game", "English", "French", LineSettings.Defaults with { DecisionThreshold = 0.9 }));
        Program.Check(at5 == at9 && at5 != ninety && at5 != PassSteps.RuleOf(PassSteps.Of("routing")!, Context),
            "the ledger's rule of a decision model says its threshold, and is never the writing model's: no answer of one is read as the other's", "");

        Program.Check(DecisionQuestions.TooLong("the prompt is longer than the context length currently available to the model; shorten the prompt")
                      && DecisionQuestions.TooLong("input (16984 tokens) is larger than the max context size (16384 tokens). skipping")
                      && !DecisionQuestions.TooLong("model does not support decisions"),
            "a question too long for the model is told from any other refusal, in the words Ollama uses", "");
    }

    public static void Settings()
    {
        Program.Section("Decision models: the choice, for All actions and per kind");
        Program.Check(SmartKinds.AsksClosed("routing") && SmartKinds.AsksClosed("hypotheses") && SmartKinds.AsksClosed("shaping") && SmartKinds.AsksClosed("glossary")
                      && !SmartKinds.AsksClosed("selection") && !SmartKinds.AsksClosed("holes") && !SmartKinds.AsksClosed("translation"),
            "only the kinds that ask a closed question offer a decision model", "");

        var smart = new SmartSettings { All = new SmartKindChoice { Model = "general", Decision = "d3" } };
        smart.Kinds["shaping"] = new SmartKindChoice { Decision = SmartKindChoice.NoDecision };
        smart.Kinds["glossary"] = new SmartKindChoice { Decision = "other" };
        Program.Check(smart.DecisionFor("routing") == "d3" && smart.DecisionFor("shaping") is null && smart.DecisionFor("glossary") == "other" && smart.DecisionFor("translation") is null,
            "a kind follows All actions's decision model, says None, or has its own; an open kind has none", "");
        Program.Check(SmartResolver.For("shaping", smart, null, null).Choice?.Model == "general" && SmartResolver.For("routing", smart, null, null).Decision == "d3",
            "a kind that changes only its decision model keeps All actions's general model", "");
        var game = new Dictionary<string, SmartKindChoice>(StringComparer.Ordinal) { ["routing"] = new() { Decision = SmartKindChoice.NoDecision } };
        Program.Check(SmartResolver.For("routing", smart, false, game, new SmartKindChoice { Model = "g2", Decision = "d9" }).Decision is null
                      && SmartResolver.For("hypotheses", smart, false, game, new SmartKindChoice { Model = "g2", Decision = "d9" }).Decision == "d9",
            "a game with choices of its own reads its own decision models, never Smart defaults's", "");

        Program.Check(!SmartKindChoice.Same(new SmartKindChoice { Model = "a" }, new SmartKindChoice { Model = "a", Decision = "d3" })
                      && SmartKindChoice.Same(new SmartKindChoice { Model = "a", Decision = "d3" }, new SmartKindChoice { Model = "a", Decision = "d3" }),
            "a decision model chosen is a change of the choice", "");
        Program.Check(new SmartSettings { Kinds = { ["routing"] = new SmartKindChoice { Decision = "d3" } } }.ChangesFrom(new SmartSettings()) == 1
                      && !new SmartSettings { Kinds = { ["routing"] = new SmartKindChoice { Decision = "d3" } } }.IsEmpty,
            "a kind that changes only its decision model counts one change and is something chosen", "");
        var before = new SmartSettings { All = new SmartKindChoice { Model = "qwen" } };
        Program.Check(new SmartSettings { All = new SmartKindChoice { Model = "other", Decision = "d3" } }.ChangesFrom(before) == 2
                      && new SmartSettings { All = new SmartKindChoice { Model = "qwen", Decision = "d3" } }.ChangesFrom(before) == 1,
            "All actions's general model and its decision model count one change each in Apply (N)", "");

        var json = JsonSerializer.Serialize(smart);
        var back = JsonSerializer.Deserialize<SmartSettings>(json)!;
        Program.Check(back.DecisionFor("routing") == "d3" && back.DecisionFor("shaping") is null && back.Kinds["shaping"].Decision == SmartKindChoice.NoDecision,
            "the choice survives being written and read again, « None » included", json);

        var tuned = new SmartTuning { DecisionThreshold = 0.9 };
        Program.Check(!SmartTuning.Same(null, tuned) && tuned.Lines(null, false).DecisionThreshold == 0.9 && tuned.Lines(null, false).Said() == SmartTuning.Defaults.Lines(null, false).Said(),
            "the threshold is a change of Advanced and reaches the pass, without changing what a line of the translation depends on", "");
        Program.Check(SmartTuning.ClampThreshold(0.2) == 0.5 && SmartTuning.ClampThreshold(1.5) == 0.99, "a threshold stays between the model's most likely answer and almost sure", "");
    }

    public static void Severity()
    {
        Program.Section("Tests: an error that only costs time is told from one that loses text");
        var cases = SmartActionCases.Build("English", "French");
        var engine = cases.Single(c => c.Name == "code strings that are only the engine's names");
        var english = cases.Single(c => c.Name == "a place of English sentences");
        Program.Check(engine.OnlyCosts!("""{"answer":"some"}""") && !english.OnlyCosts!("""{"answer":"none"}""") && english.OnlyCosts!("""{"answer":"some"}"""),
            "Language detection: a place kept wrongly costs time, a place with text set aside loses it", "");
        var bag = cases.Single(c => c.Name == "code that holds only names for the engine");
        var shows = cases.Single(c => c.Name == "code that shows sentences");
        Program.Check(bag.OnlyCosts!("""{"answer":"yes"}""") && !shows.OnlyCosts!("""{"answer":"no"}"""),
            "the code: a library kept for nothing costs time, a library with text set aside loses it", "");
        var senses = cases.Single(c => c.Step == "lexicon" && c.Name.StartsWith("two senses", StringComparison.Ordinal));
        var names = cases.Single(c => c.Step == "lexicon" && c.Name.StartsWith("two names", StringComparison.Ordinal));
        Program.Check(!senses.OnlyCosts!("""{"answer":"yes"}""") && names.OnlyCosts!("""{"answer":"no"}"""),
            "the lexicon: two senses forced into one word spoils text, two names missed costs nothing but the harmonizing", "");
        Program.Check(cases.Where(c => c.Step is "translation" or "selection" or "holes").All(c => c.OnlyCosts is null),
            "a wrong translation, selection or placeholder always loses or spoils text", "");
    }

    public static void Server()
    {
        Program.Section("Decision models: which models of a server are");
        var ollama = new Stub { Deciders = { "d3:9b" } };
        var found = ProbeOver(ollama).DecisionModelsAsync("http://127.0.0.1:1", new[] { "qwen", "d3:9b" }, null).GetAwaiter().GetResult();
        Program.Check(found.Models.SequenceEqual(new[] { "d3:9b" }) && found.WhyNone is null && !ollama.Requests.Any(r => r.Path.EndsWith("/systemone", StringComparison.Ordinal)),
            "an Ollama says which models are decision models; nothing is asked of them", string.Join(", ", found.Models));

        var other = new Stub { Ollama = false, Deciders = { "jev" } };
        found = ProbeOver(other).DecisionModelsAsync("http://127.0.0.1:1", new[] { "chat", "jev" }, null).GetAwaiter().GetResult();
        Program.Check(found.Models.SequenceEqual(new[] { "jev" }), "another server is asked a tiny decision question per model: a model that answers with probabilities is one", "");

        var none = new Stub { Ollama = false, Systemone = false };
        found = ProbeOver(none).DecisionModelsAsync("http://127.0.0.1:1", new[] { "a", "b", "c" }, null).GetAwaiter().GetResult();
        Program.Check(found.Models.Count == 0 && found.WhyNone == "This server offers no decision models."
                      && none.Requests.Count(r => r.Path.EndsWith("/systemone", StringComparison.Ordinal)) == 1,
            "a server with no decision route is asked once, not once per model, and the reason is said where the choice would be", found.WhyNone ?? "");
    }

    public static void Pass()
    {
        Program.Section("Decision models: a pass asks the closed questions of the decision model, the others of the general model");
        var smart = new SmartSettings { All = new SmartKindChoice { Model = "general", Decision = "d3" } };
        var server = new SmartServer("http://127.0.0.1:1", null, SmartServerSource.Own);
        Func<string, SmartChoice> chosen = kind => SmartResolver.For(kind, smart, null, null);

        var stub = new Stub { Deciders = { "d3" }, DecisionAnswer = """{"choice":"none","probabilities":{"all":0.2,"some":0.15,"none":0.65}}""" };
        var model = new PassModel(ProbeOver(stub), server, chosen, new PassContext("A Game", "English", "French", LineSettings.Defaults with { DecisionThreshold = 0.6 }));
        string routing = model.Ask("routing", "How many of these texts are written in English?\n\nTexts:\n- OnPointerEnter");
        Program.Check(AnswerOf(routing) == "none" && stub.Requests.Any(r => r.Path.EndsWith("/systemone", StringComparison.Ordinal))
                      && !stub.Requests.Any(r => r.Path.EndsWith("/chat/completions", StringComparison.Ordinal)),
            "a closed question goes to the decision model, and its answer comes back as the chain reads it", routing);
        Program.Check(model.ModelOf("routing") == "d3" && model.EffortOf("routing") == "decision" && model.ModelOf("selection") == "general" && model.RuleOf("routing") == DecisionQuestions.Rule("routing", new PassContext("A Game", "English", "French", LineSettings.Defaults with { DecisionThreshold = 0.6 })),
            "the ledger names the decision model and its rule for a closed step, the general model for an open one", "");

        stub.Requests.Clear();
        model.Ask("hypotheses", "Containers:\nC1 | field:A — 1 units, 1 texts");
        Program.Check(stub.Requests.Any(r => r.Path.EndsWith("/chat/completions", StringComparison.Ordinal)) && !stub.Requests.Any(r => r.Path.EndsWith("/systemone", StringComparison.Ordinal)),
            "an open step of the same kind goes to the general model", "");

        var tooLong = new Stub { Deciders = { "d3" }, DecisionError = """{"error":"the prompt is longer than the context length currently available to the model; shorten the prompt"}""", ChatReply = """{"answer":"yes"}""" };
        var fallback = new PassModel(ProbeOver(tooLong), server, chosen, Context);
        string code = fallback.Ask("hypotheses-code", "code:Game.dll — code\n  no call (1) [Hello]\n\nDoes this code hold text written in English that a player of the game reads?");
        Program.Check(AnswerOf(code) == "yes" && tooLong.Requests.Any(r => r.Path.EndsWith("/systemone", StringComparison.Ordinal)) && tooLong.Requests.Any(r => r.Path.EndsWith("/chat/completions", StringComparison.Ordinal)),
            "a closed question too long for the decision model is asked of the general model of the same kind", code);

        var refusing = new Stub { Deciders = { "d3" }, DecisionError = """{"error":"model does not support decisions"}""" };
        var refused = new PassModel(ProbeOver(refusing), server, chosen, Context);
        bool notRecorded = false;
        try { refused.Ask("lexicon", "Lines:\n- a\nIs «a» in these lines the name of a thing of this game?"); }
        catch (QuestionNotRecorded) { notRecorded = true; }
        Program.Check(notRecorded && !refusing.Requests.Any(r => r.Path.EndsWith("/chat/completions", StringComparison.Ordinal)),
            "any other refusal is the decision model's, said as such: never answered behind its back by the general model", "");

        // the questions of one model together: Text files asks windows and merges (general) around its code questions (decision) — one change of model, not two
        var ordered = new Stub { Deciders = { "d3" } };
        var probe = ProbeOver(ordered);
        SmartActionRunner.RunAsync(ctx => new PassModel(probe, server, chosen, ctx), probe, SmartActionCases.Build("English", "French").Where(c => c.Action == "hypotheses").ToList())
            .GetAwaiter().GetResult();
        var asked = ordered.Requests.Where(r => r.Path.EndsWith("/systemone", StringComparison.Ordinal) || r.Path.EndsWith("/chat/completions", StringComparison.Ordinal))
                                    .Select(r => r.Path.EndsWith("/systemone", StringComparison.Ordinal)).ToList();
        int changes = asked.Zip(asked.Skip(1)).Count(p => p.First != p.Second);
        Program.Check(changes == 1, "a test asks the questions of one model together: one change of model in an action asked of two", $"{changes} changes");

        var plain = new Stub();
        var general = new PassModel(ProbeOver(plain), server, kind => SmartResolver.For(kind, new SmartSettings { All = new SmartKindChoice { Model = "general" } }, null, null), Context);
        general.Ask("lexicon", "Lines:\n- a\nIs «a» in these lines the name of a thing of this game?");
        Program.Check(!plain.Requests.Any(r => r.Path.EndsWith("/systemone", StringComparison.Ordinal)), "with no decision model chosen, every question goes to the general model, as before", "");
    }
}
