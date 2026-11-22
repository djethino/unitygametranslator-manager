using System.Net;
using System.Text;
using UnityGameTranslator.Manager.Core.Api;
using UnityGameTranslator.Manager.Core.Diagnostics;
using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.Model;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>
/// 🔴 EVERY STOP OF A PASS IS IN THE JOURNAL. A pass that stopped on a typed failure (the server refused the question, the model was cut at its length, a reply could not be read) was
/// told to the screen and to nothing else: no exception, so nothing wrote it, and a report about it had an empty file to go on. Each case below is a server of this process saying what a
/// real one said, and the journal is read back: the step, the kind of action, the model and level, the fact, what the server said — and never the key.
/// </summary>
internal static class StoppedPassJournalChecks
{
    private const string Url = "http://127.0.0.1:1";
    private const string Secret = "sk-this-is-a-secret-key";
    private static readonly PassContext Context = new("A Game", "English", "French");
    private static readonly Func<string, SmartChoice> Chosen = _ => new SmartChoice(new SmartKindChoice { Model = "m-test", Effort = "medium" }, SmartChoiceSource.AllActions);

    private static string? _folder;

    /// <summary>The journal of this process, opened once on a folder of its own: what has been written to it so far, whole.</summary>
    public static string Text()
    {
        if (_folder is null)
        {
            _folder = Path.Combine(Path.GetTempPath(), "ugt-check-journal-" + Guid.NewGuid().ToString("N"));
            Journal.Open(new SmartSettingsChecks.FolderPlatform(_folder), Journal.Face.Window);
        }

        return Journal.FilePath is { } path && File.Exists(path) ? File.ReadAllText(path) : "";
    }

    /// <summary>The lines written since <paramref name="before"/> (a length taken from <see cref="Text"/>).</summary>
    private static string Since(int before) => Text().Substring(before);

    private sealed class Scripted : HttpMessageHandler
    {
        public Func<HttpResponseMessage> Respond { get; set; } = () => throw new InvalidOperationException("no script");
        public List<string> Bodies { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/api/ps", StringComparison.Ordinal)) return new HttpResponseMessage(HttpStatusCode.NotFound);
            Bodies.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
            return Respond();
        }
    }

    private static AiServerProbe ProbeOver(Scripted handler) => new(new HttpClient(handler, false), () => new HttpClient(handler, false));

    private static HttpResponseMessage Json(HttpStatusCode status, string body) => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Stream(params string[] events)
    {
        var content = new StringContent(string.Join("\n\n", events) + "\n\n", Encoding.UTF8, "text/event-stream");
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }

    private static Exception? Capture(Action act)
    {
        try { act(); return null; }
        catch (Exception ex) { return ex; }
    }

    public static void Stops()
    {
        Program.Section("Every stop of a pass is in the journal, with what the server said");

        // 1. the server refuses the question's schema: the step, the action, the model and level, the status and the whole body
        int before = Text().Length;
        string refusal = "{\"error\":{\"message\":\"Failed to compile the grammar: the pattern is too deep\",\"type\":\"invalid_request_error\"}}";
        var refused = Capture(() => new PassModel(ProbeOver(new Scripted { Respond = () => Json(HttpStatusCode.BadRequest, refusal) }), new SmartServer(Url, Secret, SmartServerSource.Own), Chosen, Context).Ask("shaping-transforms", "q"));
        string line = Since(before);
        Program.Check(refused is QuestionNotRecorded && line.Contains("[Event] SmartPass.NoAnswer:", StringComparison.Ordinal) && line.Contains("step=shaping-transforms", StringComparison.Ordinal)
                      && line.Contains("model=m-test level=medium", StringComparison.Ordinal) && line.Contains("kind=Refused", StringComparison.Ordinal) && line.Contains("http=400", StringComparison.Ordinal)
                      && line.Contains("Failed to compile the grammar: the pattern is too deep", StringComparison.Ordinal) && line.Contains("invalid_request_error", StringComparison.Ordinal),
            "a question the server refuses is left without an answer, and the journal holds the step, the model and level, the kind, the status and the body of the refusal, whole", line);
        Program.Check(!line.Contains(Secret, StringComparison.Ordinal), "and never the key", line);

        // 2. the model stopped at its length limit
        before = Text().Length;
        var cut = Capture(() => new PassModel(ProbeOver(new Scripted { Respond = () => Stream("data: {\"choices\":[{\"delta\":{\"content\":\"{\\\"transforms\\\":[{\\\"pattern\\\":\"}}]}", "data: {\"choices\":[{\"delta\":{},\"finish_reason\":\"length\"}]}", "data: [DONE]") }),
            new SmartServer(Url, null, SmartServerSource.Own), Chosen, Context).Ask("shaping-transforms", "q"));
        line = Since(before);
        Program.Check(cut is QuestionNotRecorded && line.Contains("kind=Truncated", StringComparison.Ordinal) && line.Contains("finish_reason=length", StringComparison.Ordinal) && line.Contains("characters_written=", StringComparison.Ordinal)
                      && line.Contains("step=shaping-transforms", StringComparison.Ordinal),
            "a reply cut at the model's length limit: the journal says finish_reason=length and how much had come", line);

        // 2b. a model that spent its whole answer reasoning: the fact is said as it is, with how much it reasoned, and the question carried NO cap on its answer
        before = Text().Length;
        string thought = new string('x', 1234);
        var thinking = new Scripted { Respond = () => Stream("data: {\"choices\":[{\"delta\":{\"reasoning_content\":\"" + thought + "\"}}]}", "data: {\"choices\":[{\"delta\":{},\"finish_reason\":\"length\"}]}", "data: [DONE]") };
        var spent = Capture(() => new PassModel(ProbeOver(thinking), new SmartServer(Url, null, SmartServerSource.Own), Chosen, Context).Ask("shaping-transforms", "q")) as QuestionNotRecorded;
        line = Since(before);
        Program.Check(spent is not null && spent.Message.Contains("The model spent its whole answer reasoning (1,234 characters) and wrote nothing. Lower its reasoning level or choose another model for this step in Smart defaults.", StringComparison.Ordinal)
                      && line.Contains("characters_reasoned=1234", StringComparison.Ordinal) && line.Contains("characters_written=0", StringComparison.Ordinal) && line.Contains("finish_reason=length", StringComparison.Ordinal),
            "a model that reasoned and wrote nothing is said as that, with the size of its reasoning, in the sentence and in the journal (not « empty »)", spent?.Message ?? "");
        Program.Check(thinking.Bodies.Skip(1).All(b => !b.Contains("max_tokens", StringComparison.Ordinal) && !b.Contains("max_completion_tokens", StringComparison.Ordinal)),
            "a question with a schema is sent with no cap on its answer: the prototype never capped one, and a cap taken from the length of the QUESTION starved a model that reasons", string.Join(" | ", thinking.Bodies.Select(b => b.Length > 120 ? b[..120] : b)));

        Program.Check(thinking.Bodies[1].Contains("\"temperature\":0.2", StringComparison.Ordinal) && thinking.Bodies.Count == 3 && thinking.Bodies[2].Contains("\"temperature\":0.3", StringComparison.Ordinal),
            "and at the prototype's temperature (0.2), the one every recorded answer was measured at; the answer cut at its limit is asked once more at the repair temperature (0.3)", string.Join(" | ", thinking.Bodies.Skip(1).Select(b => b.Length > 160 ? b[^160..] : b)));

        // the translation of a line keeps the request of the mod: a cap taken from the line, temperature 0
        var translating = new Scripted { Respond = () => Stream("data: {\"choices\":[{\"delta\":{\"content\":\"Bonjour\"},\"finish_reason\":\"stop\"}]}", "data: [DONE]") };
        Capture(() => new PassModel(ProbeOver(translating), new SmartServer(Url, null, SmartServerSource.Own), Chosen, Context).Ask("translation", "Hello"));
        var asked = translating.Bodies.Skip(1).FirstOrDefault() ?? "";
        Program.Check(asked.Contains("\"max_tokens\":200", StringComparison.Ordinal) && asked.Contains("\"temperature\":0", StringComparison.Ordinal) && !asked.Contains("\"temperature\":0.", StringComparison.Ordinal),
            "the translation of a line is asked as the mod asks it: the budget of the mod's formula (here 200) and temperature 0", asked.Length > 200 ? asked[^200..] : asked);

        // a model that reasons uses the one token of its loading on its reasoning: it is loaded all the same, and is loaded ONCE (not again before every question)
        int sent = 0;
        var loadsOnce = new Scripted { Respond = () => sent++ == 0
            ? Stream("data: {\"choices\":[{\"delta\":{\"reasoning_content\":\"hm\"}}]}", "data: {\"choices\":[{\"delta\":{},\"finish_reason\":\"length\"}]}", "data: [DONE]")
            : Stream("data: {\"choices\":[{\"delta\":{\"content\":\"{\\\"answer\\\":\\\"all\\\"}\"},\"finish_reason\":\"stop\"}]}", "data: [DONE]") };
        var loaded = new PassModel(ProbeOver(loadsOnce), new SmartServer(Url, null, SmartServerSource.Own), Chosen, Context);
        string first = loaded.Ask("routing", "q1"), second = loaded.Ask("routing", "q2");
        Program.Check(first.Contains("all", StringComparison.Ordinal) && second.Contains("all", StringComparison.Ordinal) && loadsOnce.Bodies.Count == 3,
            "a loading cut at its one token is a model that is loaded: one request to load, then one per question", $"{loadsOnce.Bodies.Count} requests");

        // 3. an empty reply carries the reason the model gave for stopping
        before = Text().Length;
        var empty = Capture(() => new PassModel(ProbeOver(new Scripted { Respond = () => Stream("data: {\"choices\":[{\"delta\":{\"content\":\"\"},\"finish_reason\":\"stop\"}]}", "data: [DONE]") }),
            new SmartServer(Url, null, SmartServerSource.Own), Chosen, Context).Ask("shaping-transforms", "q"));
        line = Since(before);
        Program.Check(empty is QuestionNotRecorded && line.Contains("kind=Empty", StringComparison.Ordinal) && line.Contains("finish_reason=stop", StringComparison.Ordinal),
            "an empty reply: the journal says it was empty and why the model said it stopped", line);

        // 4. a server that does not accept the key, and repeats it back
        before = Text().Length;
        var notAccepted = Capture(() => new PassModel(ProbeOver(new Scripted { Respond = () => Json(HttpStatusCode.Unauthorized, "{\"error\":\"Incorrect API key provided: " + Secret + "\"}") }),
            new SmartServer(Url, Secret, SmartServerSource.Own), Chosen, Context).Ask("routing", "q"));
        line = Since(before);
        Program.Check(notAccepted is PassRefused && line.Contains("kind=NotAccepted", StringComparison.Ordinal) && line.Contains("http=401", StringComparison.Ordinal) && !line.Contains(Secret, StringComparison.Ordinal) && line.Contains("<key>", StringComparison.Ordinal),
            "a key the server does not accept: the status is written, and the key it repeated is taken out", line);

        // 5. the same case twice is two events, never one: the second pass that meets it at the same place is another event
        before = Text().Length;
        for (int i = 0; i < 2; i++)
            Capture(() => new PassModel(ProbeOver(new Scripted { Respond = () => Json(HttpStatusCode.BadRequest, refusal) }), new SmartServer(Url, null, SmartServerSource.Own), Chosen, Context).Ask("shaping-transforms", "q"));
        Program.Check(Since(before).Split("[Event] SmartPass.NoAnswer:").Length - 1 == 2, "the same refusal met twice is written twice: each is an event", Since(before));

        // 4b. a server that answers with an error status that is not about the question: the pass STOPS, and the journal says so
        before = Text().Length;
        var down = Capture(() => new PassModel(ProbeOver(new Scripted { Respond = () => Json(HttpStatusCode.InternalServerError, "{\"error\":\"model runner crashed\"}") }),
            new SmartServer(Url, null, SmartServerSource.Own), Chosen, Context).Ask("routing", "q"));
        line = Since(before);
        Program.Check(down is PassRefused && line.Contains("[Event] SmartPass.Stopped:", StringComparison.Ordinal) && line.Contains("http=500", StringComparison.Ordinal) && line.Contains("model runner crashed", StringComparison.Ordinal),
            "a server that is broken (an error status that is not about the question) stops the pass, and the journal holds what it said", line);

        // 6. a reply that cannot be read: kept whole in the journal, with why
        before = Text().Length;
        string folder = Path.Combine(Path.GetTempPath(), "ugt-check-journal-ledger-" + Guid.NewGuid().ToString("N"));
        try
        {
            var asker = new PassAsker(new QuestionLedger(folder), "shaping", "m-test", "medium", "rule", 1, null, _ => "{\"verdict\": \"maybe\"}") { Reads = _ => "the answer is neither yes nor no" };
            var unread = Capture(() => asker.Ask("a question"));
            line = Since(before);
            Program.Check(unread is QuestionNotRecorded && line.Contains("SmartPass.ReplyNotRead", StringComparison.Ordinal) && line.Contains("step=shaping", StringComparison.Ordinal) && line.Contains("model=m-test level=medium", StringComparison.Ordinal)
                          && line.Contains("neither yes nor no", StringComparison.Ordinal) && line.Contains("{\"verdict\": \"maybe\"}", StringComparison.Ordinal),
                "a reply that cannot be read: the journal keeps what the model sent, whole, with the reason it was not taken", line);
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }
}
