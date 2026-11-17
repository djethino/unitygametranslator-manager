using System.Net;
using System.Text;
using System.Text.Json;
using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Api;
using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.Extraction.Questions;
using UnityGameTranslator.Manager.Core.Model;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>The door of a real pass: which instruction, schema, model and level each step is asked with, what is refused before any request, and what the ledger spares. A local stand-in server, no model.</summary>
internal static class PassModelChecks
{
    private sealed class Stub : HttpMessageHandler
    {
        public List<string> Bodies { get; } = new();
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public string Reply { get; set; } = "{\"answer\":\"all\"}";

        /// <summary>When set, the reply to the Nth request (from 0).</summary>
        public Func<int, string>? Sequence { get; set; }
        public string Error { get; set; } = "";
        /// <summary>When set, the prompt tokens the stand-in server says it counted (`usage.prompt_tokens`).</summary>
        public int? Usage { get; set; }
        /// <summary>When set, only a request that asks for a response schema is answered with <see cref="Status"/>: the loading of a model is answered as usual.</summary>
        public bool OnlyWithSchema { get; set; }
        /// <summary>The models the stand-in says it holds (`/api/ps`); the ones it was asked to let go (`/api/generate`, `keep_alive` 0).</summary>
        public List<string> Resident { get; } = new();
        public List<string> Unloaded { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/api/ps", StringComparison.Ordinal))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new { models = Resident.Select(name => new { name }) }), Encoding.UTF8, "application/json") };
            if (request.RequestUri.AbsolutePath.EndsWith("/api/generate", StringComparison.Ordinal))
            {
                using var asked = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
                Unloaded.Add(asked.RootElement.GetProperty("model").GetString()!);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
            }

            Bodies.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
            var status = OnlyWithSchema && !Bodies[^1].Contains("response_format", StringComparison.Ordinal) ? HttpStatusCode.OK : Status;
            string body = status == HttpStatusCode.OK ? JsonSerializer.Serialize(new { choices = new[] { new { message = new { content = Sequence?.Invoke(Bodies.Count - 1) ?? Reply } } }, usage = Usage is { } u ? new { prompt_tokens = u } : null }) : Error;
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    /// <summary>The requests of a stub that are questions: the one-token request that loads the model, sent before a model's first question, is not.</summary>
    private static List<string> Asked(Stub stub) => stub.Bodies.Where(b => !IsLoading(b)).ToList();

    private static bool IsLoading(string body)
    {
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        return root.TryGetProperty("max_tokens", out var max) && max.GetInt32() == 1 && root.GetProperty("messages").GetArrayLength() == 1;
    }

    private static AiServerProbe ProbeOver(Stub stub) => new(new HttpClient(stub, false), () => new HttpClient(stub, false));

    private static readonly PassContext Context = new("A Game", "English", "French");

    private static Func<string, SmartChoice> Chosen(SmartSettings smart) => kind => SmartResolver.For(kind, smart, null, null);

    private static T Throw<T>(Func<object?> act) where T : Exception
    {
        try { act(); }
        catch (T ex) { return ex; }
        throw new InvalidOperationException("nothing was thrown");
    }

    /// <summary>The reasoning field a step's first request carries for a level, or null when it carries none.</summary>
    private static string? FieldSent(string step, string? effort, string question, string reply)
    {
        var stub = new Stub { Reply = reply };
        var server = new SmartServer("http://127.0.0.1:1", null, SmartServerSource.Own);
        var model = new PassModel(ProbeOver(stub), server, k => new SmartChoice(new SmartKindChoice { Model = "m", Effort = effort }, SmartChoiceSource.AllActions), Context);
        model.Ask(step, question);
        using var sent = JsonDocument.Parse(stub.Bodies[0]);
        return sent.RootElement.TryGetProperty("reasoning_effort", out var field) ? field.GetString() : null;
    }

    private sealed class Seen : ITokenCalibration
    {
        public double? Ratio { get; private set; }
        public double? TokensPerByte => Ratio;
        public void Observe(double tokensPerByte) { Ratio ??= tokensPerByte; }
    }

    public static void Calibrating()
    {
        Program.Section("Calibration: what the families' questions cost, said by the server");

        string instruction = HypothesesQuestion.CodeInstruction;
        const string question = "some facts about a code assembly";
        int bytes = System.Text.Encoding.UTF8.GetByteCount(instruction) + System.Text.Encoding.UTF8.GetByteCount(question);
        var server = new SmartServer("http://127.0.0.1:1", null, SmartServerSource.Own);
        PassModel Make(Stub stub, ITokenCalibration calibration) => new(ProbeOver(stub), server, k => new SmartChoice(new SmartKindChoice { Model = "m" }, SmartChoiceSource.AllActions), Context) { Calibration = calibration };

        var seen = new Seen();
        var stub = new Stub { Reply = "{\"answer\":\"no\"}", Usage = 200 };
        var model = Make(stub, seen);
        model.Ask("routing", "a routing question");
        Program.Check(seen.Ratio is null, "a question of another step reports nothing: the figure belongs to the families' questions", seen.Ratio?.ToString() ?? "");
        model.Ask("hypotheses-code", question);
        Program.Check(seen.Ratio is { } r && Math.Abs(r - 200.0 / bytes) < 1e-12, "a code question reports the tokens the server counted over the bytes it sent, instruction and question", $"{seen.Ratio} for {bytes} bytes");
        stub.Usage = 5;
        model.Ask("hypotheses-code", question);
        Program.Check(Math.Abs(seen.Ratio!.Value - 200.0 / bytes) < 1e-12, "the first figure stays", "");

        var none = new Seen();
        Make(new Stub { Reply = "{\"answer\":\"no\"}" }, none).Ask("hypotheses-code", question);
        Make(new Stub { Reply = "{\"answer\":\"no\"}", Usage = 0 }, none).Ask("hypotheses-code", question);
        Program.Check(none.Ratio is null, "a server that says nothing, or zero, gives no figure: the questions stay cut at the bound", "");
    }

    public static void Reasoning()
    {
        Program.Section("Reasoning: four levels, and what Recommended sends");

        // Recommended is the level each action was measured with: a question the prototype let the model reason for sends no field, the others none; a line or a term as the mod asks it, none first
        var table = new (string Step, string Question, string Reply, string? Recommended)[]
        {
            ("routing", "q", "{\"answer\":\"all\"}", "none"),
            ("selection", "q", "{\"selections\":[]}", null),
            ("hypotheses-merge", "q", "{\"groups\":[]}", null),
            ("hypotheses-code", "q", "{\"answer\":\"no\"}", "none"),
            ("translation", "Hello", "Bonjour", "none"),
            ("glossary", "*Core*", "*Cœur*", "none"),
        };
        foreach (var (step, question, reply, recommended) in table)
            Program.Check(FieldSent(step, null, question, reply) == recommended && FieldSent(step, SmartEfforts.Off, question, reply) == "none" && FieldSent(step, SmartEfforts.Low, question, reply) == "low"
                          && FieldSent(step, SmartEfforts.ModelDefault, question, reply) is null,
                $"{step}: Recommended sends {(recommended is null ? "no field" : recommended)}, Off none, Low low, Model default no field", FieldSent(step, null, question, reply) ?? "(no field)");

        Program.Check(SmartEfforts.Label(null) == "Recommended" && SmartEfforts.Label("none") == "Off" && SmartEfforts.Label("low") == "Low" && SmartEfforts.Label("model") == "Model default" && SmartEfforts.All.Count == 4 && SmartEfforts.All[0] is null,
            "the four levels, Recommended first and where everything starts", "");
        string Said(string kind) => SmartEfforts.RecommendedSaid(PassSteps.All.Where(s => s.Kind == kind).Select(s => s.Reasons));
        Program.Check(Said("routing") == "Off" && Said("selection") == "On" && Said("translation") == "Off" && Said("hypotheses") == "varies by question" && Said("shaping") == "varies by question",
            "the screen says what Recommended is for an action: Off, On, or that it varies by question", $"{Said("routing")} {Said("selection")} {Said("hypotheses")}");

        // « as UGT Mod »: the very first request the socle's own path sends for a line, the translation's Recommended adds and changes nothing
        var server = new SmartServer("http://127.0.0.1:1", null, SmartServerSource.Own);
        var asMod = new Stub { Reply = "Bonjour" };
        LineTranslation.AskModel("Hello", LineHandler.JobOf(Context), ProbeOver(asMod).Chat(server.Url!, "m", null, default, effort: "none"));
        var asPass = new Stub { Reply = "Bonjour" };
        new PassModel(ProbeOver(asPass), server, k => new SmartChoice(new SmartKindChoice { Model = "m" }, SmartChoiceSource.AllActions), Context).Ask("translation", "Hello");
        Program.Check(asMod.Bodies.Count >= 1 && Asked(asPass).Count >= 1 && asMod.Bodies[0] == Asked(asPass)[0],
            "Recommended for a line of the translation is exactly the first request the mod's own way sends for the same line", Asked(asPass).FirstOrDefault() ?? "");
    }

    public static void GivingTheServerBack()
    {
        Program.Section("Pass model: a game that runs gets the server back (user, 2026-11-15)");

        var smart = new SmartSettings { All = new SmartKindChoice { Model = "pass-model", Effort = "low" } };
        var server = new SmartServer("http://127.0.0.1:1", "the-key", SmartServerSource.Own);

        // a game running: no request leaves, the question in hand is a pause (not a failure), said with the game's name
        var stub = new Stub();
        string? running = "Some Game";
        var model = new PassModel(ProbeOver(stub), server, Chosen(smart), Context) { GameRunning = () => running };
        var paused = Throw<PassPausedForGame>(() => model.Ask("routing", "How many?"));
        Program.Check(stub.Bodies.Count == 0 && paused.Game == "Some Game" && paused.Message.StartsWith("Paused: Some Game is running.", StringComparison.Ordinal),
            "a game that runs pauses the pass BEFORE the request: nothing is sent, and the pause names the game", paused.Message);

        // a line of the game is asked through several requests: each one looks
        var line = new Stub { Reply = "Bonjour" };
        var liner = new PassModel(ProbeOver(line), server, Chosen(smart), Context) { GameRunning = () => "Some Game", Tokens = LineQuestion.Ordered(new[] { "#P#" }) };
        Throw<PassPausedForGame>(() => liner.Ask("translation", LineQuestion.Key("Hi", "")));
        Program.Check(line.Bodies.Count == 0, "a line of the game is no exception: no request leaves while a game runs", "");

        // the game closed: the same pass asks again, and the model it loaded is the one it lets go
        running = null;
        Program.Check(model.Ask("routing", "How many?") == "{\"answer\":\"all\"}", "the game closed, the same question is asked", "");
        stub.Resident.Add("game-model");
        running = "Some Game";
        Throw<PassPausedForGame>(() => model.Ask("routing", "How many?"));
        model.UnloadOwn();
        Program.Check(stub.Unloaded.SequenceEqual(new[] { "pass-model" }), "a pass that gives the server back lets go of ITS model only, never the one a game loaded", string.Join(",", stub.Unloaded));
        model.UnloadOwn();
        Program.Check(stub.Unloaded.Count == 1, "and once: it holds nothing the second time", string.Join(",", stub.Unloaded));

        // a model that is not the pass's stays on the server while a game runs, even when the game began between the look and the load
        var race = new Stub();
        race.Resident.Add("game-model");
        int looks = 0;
        var racing = new PassModel(ProbeOver(race), server, Chosen(smart), Context) { GameRunning = () => ++looks == 1 ? null : "Some Game" };
        racing.Ask("routing", "How many?");
        Program.Check(race.Unloaded.Count == 0, "the model of a game is not taken off the server by a pass, whenever the game began", string.Join(",", race.Unloaded));
        var calm = new Stub();
        calm.Resident.Add("other-model");
        new PassModel(ProbeOver(calm), server, Chosen(smart), Context).Ask("routing", "How many?");
        Program.Check(calm.Unloaded.SequenceEqual(new[] { "other-model" }), "with no game running it is as it was: the model that was there goes before the pass's own loads", string.Join(",", calm.Unloaded));

        // the wiring the pure rule cannot see: both ends of a pause let the model go, the screen gives the detection every other guard reads
        string runner = File.ReadAllText(Path.Combine(Root(), "src", "UnityGameTranslator.Manager.Core", "Extraction", "SmartPass.cs"));
        string screen = File.ReadAllText(Path.Combine(Root(), "src", "UnityGameTranslator.Manager.Gui", "MainWindow.Smart.cs"));
        Program.Check(runner.Contains("catch (PassPausedForGame paused)", StringComparison.Ordinal) && System.Text.RegularExpressions.Regex.Matches(runner, @"model\.UnloadOwn\(\);").Count == 3
                      && runner.Contains("{ GameRunning = request.GameRunning }", StringComparison.Ordinal) && screen.Contains("GameRunning: RunningGameName", StringComparison.Ordinal)
                      && screen.Contains("_games.FirstOrDefault(g => _running.IsRunning(g))", StringComparison.Ordinal),
            "a pause for a game and a pause by the person both let the model go; the screen gives the pass the running games it already knows", "");
    }

    private static string Root([System.Runtime.CompilerServices.CallerFilePath] string path = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, "..", ".."));

    public static void Asking()
    {
        Program.Section("Pass model: each step asked with its own words, model and level");

        var smart = new SmartSettings
        {
            All = new SmartKindChoice { Model = "all-model", Effort = "low" },
            Kinds = { ["routing"] = new SmartKindChoice { Model = "route-model", Effort = "none" } },
        };
        var server = new SmartServer("http://127.0.0.1:1", "the-key", SmartServerSource.Own);
        var stub = new Stub();
        var model = new PassModel(ProbeOver(stub), server, Chosen(smart), Context);

        Program.Check(PassModel.WhyNotNow(PassSteps.All.Where(s => s.IsAskable).Select(s => s.Id), server, Chosen(smart)) is null, "a pass over the steps whose question is written, with a model chosen for each kind and a server, may start", "");
        string? why = PassModel.WhyNotNow(new[] { "routing", "translation", "glossary" }, new SmartServer(null, null, SmartServerSource.NotSet), Chosen(new SmartSettings { Kinds = { ["routing"] = new SmartKindChoice { Model = "m" } } }));
        Program.Check(why is not null && why.Contains("No AI server", StringComparison.Ordinal) && why.Contains("Translation", StringComparison.Ordinal) && why.Contains("Glossary", StringComparison.Ordinal),
            "what stops a pass is said before it starts, by the names a person reads: no server, the kinds with no model", why ?? "");
        string? unset = PassModel.WhyNotNow(new[] { "routing", "holes" }, server, Chosen(new SmartSettings { Kinds = { ["routing"] = new SmartKindChoice { Model = "m" } } }));
        Program.Check(unset is not null && unset.Contains("Placeholders", StringComparison.Ordinal) && !unset.Contains("Language detection", StringComparison.Ordinal), "a kind with no model is named, one that has its own is not", unset ?? "");

        // routing: its instruction, its schema, ITS model and level, the key of the server
        var answer = model.Ask("routing", "How many of these texts are written in English?");
        using var sent = JsonDocument.Parse(Asked(stub)[0]);
        var root = sent.RootElement;
        Program.Check(answer == "{\"answer\":\"all\"}" && root.GetProperty("model").GetString() == "route-model" && root.GetProperty("reasoning_effort").GetString() == "none"
                      && root.GetProperty("messages")[0].GetProperty("content").GetString() == RoutingInstruction.Of("A Game", "English", "French")
                      && root.GetProperty("messages")[1].GetProperty("content").GetString() == "How many of these texts are written in English?",
            "a step is asked with its own instruction and the model and level chosen for ITS kind", root.GetProperty("model").GetString() ?? "");
        Program.Check(root.GetProperty("response_format").GetProperty("json_schema").GetProperty("schema").GetProperty("properties").GetProperty("answer").GetProperty("enum").GetArrayLength() == 3,
            "and the schema of that step's answer", "");

        // every other kind takes All actions, and the two shaping questions have two schemas under one instruction
        model.Ask("shaping-transforms", "q");
        using var second = JsonDocument.Parse(Asked(stub)[1]);
        Program.Check(second.RootElement.GetProperty("model").GetString() == "all-model" && second.RootElement.GetProperty("reasoning_effort").GetString() == "low"
                      && second.RootElement.GetProperty("response_format").GetProperty("json_schema").GetProperty("schema").GetProperty("properties").TryGetProperty("transforms", out _),
            "a kind with no choice of its own takes All actions; the transformations are asked under their own schema", "");
        Program.Check(PassSteps.RuleOf(PassSteps.Of("shaping")!, Context) != PassSteps.RuleOf(PassSteps.Of("shaping-transforms")!, Context)
                      && PassSteps.RuleOf(PassSteps.Of("routing")!, Context) != PassSteps.RuleOf(PassSteps.Of("routing")!, Context with { SourceLanguage = "Korean" }),
            "a step's fingerprint changes with its schema and with the words of its instruction, so another question never reads an old answer", "");

        // before any request: a kind with no model
        var noModel = new Stub();
        var bare = new PassModel(ProbeOver(noModel), server, Chosen(new SmartSettings()), Context);
        var refused = Throw<PassRefused>(() => bare.Ask("holes", "q"));
        Program.Check(noModel.Bodies.Count == 0 && refused.Reason.Contains("Placeholders", StringComparison.Ordinal) && Asked(stub).Count == 2,
            "a kind with no model refuses BEFORE any request", refused.Reason);

        // a line of the game: asked the way the mod asks (free text, the socle's checks), at the level chosen, the tokens as slots, the note after the instructions
        var line = new Stub { Reply = "Bonjour [!STR*0]" };
        var translating = new PassModel(ProbeOver(line), server, Chosen(smart), Context) { Tokens = LineQuestion.Ordered(new[] { "#P#" }) };
        string translated = translating.Ask("translation", LineQuestion.Key("Hi #P#", "In this text, [!STR*0] stands for the game's #P#."));
        using var lineSent = JsonDocument.Parse(Asked(line)[0]);
        var lineRoot = lineSent.RootElement;
        Program.Check(translated == "Bonjour #P#" && lineRoot.GetProperty("model").GetString() == "all-model" && lineRoot.GetProperty("reasoning_effort").GetString() == "low"
                      && !lineRoot.TryGetProperty("response_format", out _) && lineRoot.GetProperty("messages")[1].GetProperty("content").GetString() == "Hi [!STR*0]"
                      && lineRoot.GetProperty("messages")[0].GetProperty("content").GetString()!.EndsWith("\nIn this text, [!STR*0] stands for the game's #P#.", StringComparison.Ordinal),
            "a line is asked as free text through the socle, at the level chosen for its kind, its tokens as slots and its note after the instructions", translated);
        var term = new PassModel(ProbeOver(line), server, Chosen(smart), Context) { Tokens = LineQuestion.Ordered(new[] { "Core" }) };
        line.Reply = "*Cœur*";
        Program.Check(term.Ask("glossary", LineQuestion.Key("*Core*", "A note.")) == "*Cœur*" && JsonDocument.Parse(Asked(line)[^1]).RootElement.GetProperty("messages")[1].GetProperty("content").GetString() == "*Core*",
            "a term is asked alone, with its note, and no token is protected in it", "");

        // a glued name: the two halves of its question are the system turn and the user turn, the reply a short one, asked of the translation's model at its level
        var whole = new Stub { Reply = "Épée rouge" };
        string wholeName = new PassModel(ProbeOver(whole), server, Chosen(smart), Context).Ask("wholes", WholeQuestion.Key("You write item names.", "The game shows this name as \"红剑\"."));
        using var wholeSent = JsonDocument.Parse(Asked(whole)[0]);
        var wholeRoot = wholeSent.RootElement;
        Program.Check(wholeName == "Épée rouge" && wholeRoot.GetProperty("model").GetString() == "all-model" && wholeRoot.GetProperty("reasoning_effort").GetString() == "low"
                      && wholeRoot.GetProperty("messages")[0].GetProperty("role").GetString() == "system" && wholeRoot.GetProperty("messages")[0].GetProperty("content").GetString() == "You write item names."
                      && wholeRoot.GetProperty("messages")[1].GetProperty("content").GetString() == "The game shows this name as \"红剑\"." && wholeRoot.GetProperty("max_tokens").GetInt32() == WholeQuestion.MaxTokens
                      && !wholeRoot.TryGetProperty("response_format", out _),
            "a glued name is asked with its two turns, a short reply and no schema, of the translation's model at the level chosen for it", wholeName);
        Program.Check(WholeQuestion.Name("  \"Épée rouge\"  ", "红剑") == "Épée rouge" && WholeQuestion.Name("红剑", "红剑") is null && WholeQuestion.Name(" ", "红剑") is null && WholeQuestion.Name("红剑", "红剑\u0001fixed-word") == "红剑",
            "a reply is the name without the spaces and quotation marks around it; the name the game shows, or nothing, is no answer", "");

        // a text holding terms whose translation lost them is asked once more at the repair temperature, and a translation still short is not taken over an earlier one that held them
        var lost = new Stub { Sequence = n => n <= 1 ? "Bonjour le monde" : "Bonjour *le* monde" };
        var repairing = new PassModel(ProbeOver(lost), server, Chosen(smart), Context) { TermSyntax = TestSyntax.Star };
        Program.Check(repairing.Ask("translation", "Hello *world*") == "Bonjour *le* monde" && Asked(lost).Count == 2,
            "a text that holds a term and whose translation lost it is asked again, and the second answer is kept when it holds the term", $"{Asked(lost).Count} requests");
        var stillShort = new Stub { Reply = "Bonjour le monde" };
        var kept = LineHandler.Answer("Hello *world*", false, Array.Empty<string>(), LineHandler.JobOf(Context), ProbeOver(stillShort).Chat("http://127.0.0.1:1", "m", null, default), k => k == "Hello *world*" ? "Salut *monde*" : null, syntax: TestSyntax.Star);
        Program.Check(kept == "Salut *monde*", "a translation still short of the terms is not taken over an earlier answer that held them", kept);
        var nobody = new Stub { Status = HttpStatusCode.InternalServerError };
        var silent = Throw<PassRefused>(() => new PassModel(ProbeOver(nobody), server, Chosen(smart), Context).Ask("translation", "Hello"));
        Program.Check(silent.Message == "Translation: The AI server answered 500." && nobody.Bodies.Count == 1,
            "a server that answers with an error ends the pass at once, said as a fact, at the request that loads the model", silent.Message);

        // a server that does not take the schema ends the pass, named; nothing is recorded; the ledger spares the questions it holds
        string folder = Path.Combine(Path.GetTempPath(), "ugt-check-passmodel-" + Guid.NewGuid().ToString("N"));
        try
        {
            var ledger = new QuestionLedger(folder);
            var ok = new Stub { Reply = "{\"answer\":\"some\"}" };
            var door = new PassModel(ProbeOver(ok), server, Chosen(smart), Context);
            var asker = door.Askers(ledger, 1, null)("routing");
            Program.Check(asker.Ask("q1") == "{\"answer\":\"some\"}" && asker.Ask("q1") == "{\"answer\":\"some\"}" && Asked(ok).Count == 1 && asker.Asked == 1 && asker.Reused == 1,
                "through the ledger, a question is asked once; the second time it is read", $"requests {Asked(ok).Count}");
            var stored = ledger.Read("routing", out _).Single();
            Program.Check(stored.Model == "route-model" && stored.Effort == "none" && stored.Rule == door.RuleOf("routing"), "the ledger names the model, the level and the fingerprint the answer came from", $"{stored.Model} {stored.Effort}");

            var strict = new Stub { OnlyWithSchema = true, Status = HttpStatusCode.BadRequest, Error = "{\"error\":{\"message\":\"Unsupported parameter: response_format\"}}" };
            var refusing = new PassModel(ProbeOver(strict), server, Chosen(smart), Context).Askers(ledger, 2, null)("holes");
            var said = Throw<QuestionNotRecorded>(() => refusing.Ask("a holes question"));
            Program.Check(said.Message.Contains("response_format", StringComparison.Ordinal) && Asked(strict).Count == 1 && ledger.Read("holes", out _).Count == 0,
                "a server that does not take the schema leaves THAT question without an answer, in its own words, after ONE request, and nothing is recorded for it: the next question is asked", said.Message);
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }
}
