using System.Net;
using System.Text;
using UnityGameTranslator.Manager.Core.Api;
using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.Model;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>
/// A question put to a model has no time limit: the answer is read as it comes, and what the person sees is the wait, named, and the fact when it fails. A server of this process, in memory,
/// answers by fragments, goes silent, is cut off, is not there, says nothing: no real model, no socket.
/// </summary>
internal static class StreamedAnswerChecks
{
    private sealed class Scripted : HttpMessageHandler
    {
        public List<string> Bodies { get; } = new();
        public List<string> Resident { get; } = new();
        public List<string> Unloaded { get; } = new();
        public HttpStatusCode PsStatus { get; set; } = HttpStatusCode.OK;
        public Func<int, HttpResponseMessage> Respond { get; set; } = _ => throw new InvalidOperationException("no script");

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/api/ps", StringComparison.Ordinal))
                return new HttpResponseMessage(PsStatus) { Content = new StringContent(System.Text.Json.JsonSerializer.Serialize(new { models = Resident.Select(name => new { name }) }), Encoding.UTF8, "application/json") };
            if (request.RequestUri.AbsolutePath.EndsWith("/api/generate", StringComparison.Ordinal))
            {
                using var asked = System.Text.Json.JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
                Unloaded.Add(asked.RootElement.GetProperty("model").GetString()!);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
            }

            Bodies.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
            return Respond(Bodies.Count - 1);
        }
    }

    /// <summary>A body that gives its pieces one after the other, then does what the script says: ends, throws, or waits for ever until it is cancelled.</summary>
    private sealed class PiecesStream : Stream
    {
        private readonly Queue<byte[]> _pieces;
        private readonly string _then;
        private byte[] _current = Array.Empty<byte>();
        private int _at;

        public PiecesStream(IEnumerable<string> pieces, string then)
        {
            _pieces = new Queue<byte[]>(pieces.Select(p => Encoding.UTF8.GetBytes(p + "\n\n")));
            _then = then;
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_at >= _current.Length)
            {
                if (_pieces.Count == 0)
                {
                    if (_then == "end") return 0;
                    if (_then == "drop") throw new IOException("the connection was reset");
                    await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
                    return 0;
                }

                _current = _pieces.Dequeue();
                _at = 0;
            }

            int n = Math.Min(buffer.Length, _current.Length - _at);
            _current.AsMemory(_at, n).CopyTo(buffer);
            _at += n;
            return n;
        }

        public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static HttpResponseMessage Sse(string then, params string[] pieces)
    {
        var content = new StreamContent(new PiecesStream(pieces, then));
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/event-stream");
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }

    private static string Words(string text) => "data: {\"choices\":[{\"delta\":{\"content\":" + System.Text.Json.JsonSerializer.Serialize(text) + "}}]}";
    private static string Thinking(string text) => "data: {\"choices\":[{\"delta\":{\"reasoning_content\":" + System.Text.Json.JsonSerializer.Serialize(text) + "}}]}";
    private const string Finished = "data: {\"choices\":[{\"delta\":{},\"finish_reason\":\"stop\"}],\"usage\":{\"prompt_tokens\":42}}";
    private const string Done = "data: [DONE]";

    private static AiServerProbe ProbeOver(Scripted handler) => new(new HttpClient(handler, false), () => new HttpClient(handler, false));

    private const string Url = "http://127.0.0.1:1";
    private const string Schema = "{\"type\":\"object\",\"properties\":{\"answer\":{\"type\":\"string\"}},\"required\":[\"answer\"]}";

    private static readonly PassContext Context = new("A Game", "English", "French");
    private static readonly SmartServer Server = new(Url, null, SmartServerSource.Own);
    private static readonly Func<string, SmartChoice> Chosen = _ => new SmartChoice(new SmartKindChoice { Model = "m", Effort = "none" }, SmartChoiceSource.AllActions);

    public static void Waiting()
    {
        Program.Section("A question to a model has no time limit: it is read as it comes");

        // the answer comes by fragments: the words are put together, the wait is said, the usage of the last fragment is kept
        var fragments = new Scripted { Respond = _ => Sse("end", Words("{\"answer\":"), Thinking("hmm"), Words("\"all\"}"), Finished, Done) };
        var heard = new List<string>();
        var probe = ProbeOver(fragments);
        var reply = probe.AskStructuredAsync(Url, "m", "i", "q", Schema, "none", heard: heard.Add).GetAwaiter().GetResult();
        Program.Check(reply.Reply == "{\"answer\":\"all\"}" && reply.Failure is null && reply.PromptTokens == 42,
            "a streamed answer is put together from its fragments, and the tokens the server counted are kept", reply.Reply ?? reply.Refusal ?? "");
        Program.Check(heard.Count >= 4 && heard[0] == "Waiting for the model m…" && heard[1] == "m: 10 characters received" && heard[2] == "m: 13 characters received" && heard[3] == "m: 19 characters received",
            "the wait is said before the first fragment, with the model named, then how many characters came (the thinking counts: it is the sign the model works)", string.Join(" | ", heard));
        Program.Check(fragments.Bodies[0].Contains("\"stream\":true", StringComparison.Ordinal), "the request asks for a stream, for every question", fragments.Bodies[0]);

        // a model that goes quiet is waited for: the person stops it, and a stop is a stop, never a failure
        using var stop = new CancellationTokenSource();
        var silent = new Scripted { Respond = _ => Sse("wait", Words("{\"ans")) };
        var silentProbe = ProbeOver(silent);
        Exception? stopped = null;
        try { silentProbe.AskStructuredAsync(Url, "m", "i", "q", Schema, "none", stop.Token, heard: text => { if (text.Contains("5 characters", StringComparison.Ordinal)) stop.Cancel(); }).GetAwaiter().GetResult(); }
        catch (OperationCanceledException ex) { stopped = ex; }
        Program.Check(stopped is not null && silentProbe.LastFailure is null, "a silent server is waited for, and Stop ends the wait at once: a cancellation, not a failure", stopped?.GetType().Name ?? "no cancellation");
    }

    public static void Failures()
    {
        Program.Section("What went wrong is said as a fact, with its way out, and nothing of it is recorded");

        (string Sentence, AiFailureKind Kind) Ask(Func<int, HttpResponseMessage> respond)
        {
            var handler = new Scripted { Respond = respond };
            var probe = ProbeOver(handler);
            var reply = probe.AskStructuredAsync(Url, "m", "i", "q", Schema, "none").GetAwaiter().GetResult();
            return (reply.Refusal ?? "(an answer)", reply.Failure?.Kind ?? (AiFailureKind)(-1));
        }

        var cut = Ask(_ => Sse("end", Words("{\"ans")));
        Program.Check(cut.Kind == AiFailureKind.Cut && cut.Sentence == "The answer stopped before the end.", "an answer that ends without its end is a cut answer: the probe alone offers no Continue", cut.Sentence);
        var dropped = Ask(_ => Sse("drop", Words("{\"ans")));
        Program.Check(dropped.Kind == AiFailureKind.Cut, "a connection that drops in the middle of the answer is a cut answer", dropped.Sentence);
        var empty = Ask(_ => Sse("end", "data: {\"choices\":[{\"delta\":{},\"finish_reason\":\"stop\"}]}", Done));
        Program.Check(empty.Kind == AiFailureKind.Empty && empty.Sentence == "The model returned an empty answer.", "a stream that finishes with nothing in it is an empty answer", empty.Sentence);
        var blank = Ask(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"choices\":[{\"message\":{\"content\":\"  \"}}]}", Encoding.UTF8, "application/json") });
        Program.Check(blank.Kind == AiFailureKind.Empty, "a whole answer that is blank is an empty answer too", blank.Sentence);
        var noBody = Ask(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("", Encoding.UTF8, "application/json") });
        Program.Check(noBody.Kind == AiFailureKind.Cut && noBody.Sentence == "The answer stopped before the end.",
            "a status that says yes over no body at all is an answer that never began (the server's engine went away), never « not a chat answer »: the address is right", noBody.Sentence);
        var refused = Ask(_ => Sse("end", "data: {\"error\":{\"message\":\"context length exceeded\"}}"));
        Program.Check(refused.Kind == AiFailureKind.Refused && refused.Sentence == "The AI server refused the request: context length exceeded.", "an error fragment is the server's refusal, in its words", refused.Sentence);
        var denied = Ask(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent("{}", Encoding.UTF8, "application/json") });
        Program.Check(denied.Kind == AiFailureKind.NotAccepted && denied.Sentence == "The AI server did not accept the key.", "a key the server does not accept is said; the probe alone names no screen", denied.Sentence);
        var missing = Ask(_ => new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{\"error\":\"model 'm' not found\"}", Encoding.UTF8, "application/json") });
        Program.Check(missing.Kind == AiFailureKind.Answered && missing.Sentence == "The AI server answered 404: model 'm' not found.", "a server's error is its status and its own words", missing.Sentence);
        var gone = Ask(_ => throw new HttpRequestException("No connection could be made because the target machine actively refused it."));
        Program.Check(gone.Kind == AiFailureKind.Unreachable && gone.Sentence == "Cannot reach the AI server at http://127.0.0.1:1/. Check that it is running.", "a server that is not there is said with its address", gone.Sentence);

        // through the door of a pass: it stops, says it, and nothing of the question is recorded; what was answered before stays
        string folder = Path.Combine(Path.GetTempPath(), "ugt-check-streamed-" + Guid.NewGuid().ToString("N"));
        try
        {
            var ledger = new QuestionLedger(folder);
            // 0: loading the model; 1: the first question, answered; 2 and 3: the second question, cut off and cut off again (it is asked once more); 4: the third, empty
            var server = new Scripted
            {
                Respond = n => n switch
                {
                    0 => Sse("end", Words("Hi"), Finished, Done),
                    1 => Sse("end", Words("{\"answer\":\"all\"}"), Finished, Done),
                    2 or 3 => Sse("end", Words("{\"ans")),
                    _ => Sse("end", "data: {\"choices\":[{\"delta\":{},\"finish_reason\":\"stop\"}]}", Done),
                },
            };
            var model = new PassModel(ProbeOver(server), Server, Chosen, Context);
            var asker = model.Askers(ledger, 1, null)("routing");
            Program.Check(asker.Ask("first") == "{\"answer\":\"all\"}" && server.Bodies.Count == 2, "the model is loaded once, before its first question, through the same request as the questions", $"{server.Bodies.Count} requests");
            var stopped = Capture(() => asker.Ask("second"));
            Program.Check(stopped is QuestionNotRecorded && stopped.Message.Contains("The answer stopped before the end.", StringComparison.Ordinal) && ledger.Read("routing", out _).Count == 1,
                "a question cut off is a question without an answer: said, entered in no ledger (only the first answer is there), and the pass is not stopped", stopped?.Message ?? "no exception");
            var nothing = Capture(() => asker.Ask("third"));
            Program.Check(nothing is QuestionNotRecorded && nothing.Message.Contains("The model returned an empty answer. Change the model or its level for this step in Smart defaults.", StringComparison.Ordinal) && ledger.Read("routing", out _).Count == 1 && server.Bodies.Count == 5,
                "an empty answer is a question without an answer too: entered in no ledger, and the model is not loaded again", nothing?.Message ?? "no exception");
            // 🔴 a request that DIES on the way is asked once more (the prototype did): cut once and answered the second time, it is answered; not there twice, it stops the pass
            var again = new Scripted { Respond = n => n == 1 ? Sse("drop", Words("{\"ans")) : Sse("end", Words("{\"answer\":\"all\"}"), Finished, Done) };
            var retried = new PassModel(ProbeOver(again), Server, Chosen, Context).Ask("routing", "q");
            Program.Check(retried == "{\"answer\":\"all\"}" && again.Bodies.Count == 3, "an answer cut off by a dropped connection is asked once more, and answered: load, the question, the question again", $"{again.Bodies.Count} requests");
            var calls = 0;
            var deaf = new Scripted { Respond = n => n == 0 ? Sse("end", Words("Hi"), Finished, Done) : (++calls > 0 ? throw new HttpRequestException("refused") : null!) };
            var deafEnded = Capture(() => new PassModel(ProbeOver(deaf), Server, Chosen, Context).Ask("routing", "q"));
            Program.Check(deafEnded is PassRefused { Reason: var deafSaid } && deafSaid.StartsWith("Cannot reach the AI server", StringComparison.Ordinal) && calls == 2,
                "a server that is not there when asked, and not there the second time, stops the pass after exactly one more try", $"{calls} tries");
            var loading = new List<string>();
            var first = new Scripted { Respond = _ => Sse("end", Words("ok"), Finished, Done) };
            new PassModel(ProbeOver(first), Server, Chosen, Context) { Heard = loading.Add }.Ask("routing", "q");
            Program.Check(loading.Count > 0 && loading[0] == "Loading the model m…" && first.Bodies.Count == 2, "the loading of the model is said for what it is, before the question", loading.FirstOrDefault() ?? "");

            // a line of the game: a server that is not there is no verdict on the line, it ends the pass
            var lines = new Scripted { Respond = n => n < 2 ? Sse("end", Words("Bonjour"), Finished, Done) : throw new HttpRequestException("refused") };
            var translating = new PassModel(ProbeOver(lines), Server, Chosen, Context).Askers(ledger, 1, null)("translation");
            Program.Check(translating.Ask("Hello") == "Bonjour", "a line is answered", "");
            var lost = Capture(() => translating.Ask("Goodbye"));
            Program.Check(lost is PassRefused { Reason: var said } && said.StartsWith("Cannot reach the AI server", StringComparison.Ordinal) && ledger.Read("translation", out _).Count == 1,
                "a server that is gone in the middle of the lines ends the pass, said as a fact; the line answered stays", lost?.Message ?? "no exception");
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    private sealed class Calibrating : UnityGameTranslator.Manager.Core.Extraction.ITokenCalibration
    {
        public double? TokensPerByte { get; private set; }
        public int Observed { get; private set; }
        public void Observe(double tokensPerByte) { TokensPerByte ??= tokensPerByte; Observed++; }
    }

    public static void Usage()
    {
        Program.Section("The count of a prompt in a stream: asked of the server, given up when it refuses");

        // accepted: the option is sent, the last fragment carries the count, the calibration observes it
        var accepting = new Scripted { Respond = _ => Sse("end", Words("{\"answer\":\"no\"}"), Finished, Done) };
        var seen = new Calibrating();
        new PassModel(ProbeOver(accepting), Server, Chosen, Context) { Calibration = seen }.Ask("hypotheses-code", "A sample of texts.");
        Program.Check(accepting.Bodies.All(b => b.Contains("\"stream_options\":{\"include_usage\":true}", StringComparison.Ordinal)) && seen.Observed == 1 && seen.TokensPerByte is > 0,
            "a stream asks for the count of the prompt, and what the server counted is observed", $"{seen.Observed} observed");

        // refused: the option goes, the request goes again, the question is answered, and no count is observed (the prompts stay cut by the bound)
        var refusing = new Scripted
        {
            Respond = n => n == 0
                ? new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("{\"error\":{\"message\":\"Unsupported parameter: stream_options\"}}", Encoding.UTF8, "application/json") }
                : Sse("end", Words("{\"answer\":\"no\"}"), "data: {\"choices\":[{\"delta\":{},\"finish_reason\":\"stop\"}]}", Done),
        };
        var none = new Calibrating();
        string answer = new PassModel(ProbeOver(refusing), Server, Chosen, Context) { Calibration = none }.Ask("hypotheses-code", "A sample of texts.");
        Program.Check(answer == "{\"answer\":\"no\"}" && refusing.Bodies[0].Contains("stream_options", StringComparison.Ordinal) && refusing.Bodies.Skip(1).All(b => !b.Contains("stream_options", StringComparison.Ordinal)) && none.Observed == 0,
            "a server that does not know the option sees it withdrawn, the question goes again and is answered, and no count is observed", $"{refusing.Bodies.Count} requests, {none.Observed} observed");
    }

    public static void Models()
    {
        Program.Section("One model at a time: the one that was there is let go when the model changes");

        Func<string, SmartChoice> twoModels = kind => new SmartChoice(new SmartKindChoice { Model = kind == "routing" ? "m" : "n", Effort = "none" }, SmartChoiceSource.AllActions);
        var server = new Scripted { Respond = _ => Sse("end", Words("{\"answer\":\"all\"}"), Finished, Done) };
        server.Resident.AddRange(new[] { "other:1b" });
        var heard = new List<string>();
        var model = new PassModel(ProbeOver(server), Server, twoModels, Context) { Heard = heard.Add };
        model.Ask("routing", "q1");
        Program.Check(server.Unloaded.SequenceEqual(new[] { "other:1b" }) && heard.Contains("Unloading other:1b…"),
            "before the first question, a model the server holds that is not the one asked is let go, and it is said", string.Join(",", server.Unloaded));
        model.Ask("routing", "q2");
        Program.Check(server.Unloaded.Count == 1, "the same model asked again lets nothing go", string.Join(",", server.Unloaded));
        server.Resident.Add("m");
        model.Ask("shaping", "q3");
        Program.Check(server.Unloaded.SequenceEqual(new[] { "other:1b", "other:1b", "m" }) && heard.Contains("Unloading m…") && heard.Contains("Loading the model n…"),
            "when the model changes the one that was there goes first, then the new one loads", string.Join(",", server.Unloaded));

        // a server that does not say what it holds is one that looks after its own memory: nothing is let go, and the pass goes on
        var other = new Scripted { Respond = _ => Sse("end", Words("{\"answer\":\"all\"}"), Finished, Done), PsStatus = HttpStatusCode.NotFound };
        var answered = new PassModel(ProbeOver(other), Server, twoModels, Context).Ask("routing", "q");
        Program.Check(answered == "{\"answer\":\"all\"}" && other.Unloaded.Count == 0, "a server with no list of what it holds is asked to let nothing go", other.Unloaded.Count.ToString());
    }

    public static void Screens()
    {
        Program.Section("A failure of a pass says where to set the server");

        string Say(SmartServerSource source, HttpStatusCode status, string body)
        {
            var handler = new Scripted { Respond = _ => new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") } };
            var ended = Capture(() => new PassModel(ProbeOver(handler), new SmartServer(Url, "k", source), Chosen, Context).Ask("routing", "q"));
            return ended is PassRefused refused ? refused.Reason : ended is QuestionNotRecorded ? ended.Message : "(nothing)";
        }

        Program.Check(Say(SmartServerSource.ModDefaults, HttpStatusCode.Unauthorized, "{}") == "The AI server did not accept the key. Check it in Mod defaults."
                      && Say(SmartServerSource.Own, HttpStatusCode.Unauthorized, "{}") == "The AI server did not accept the key. Check it in Smart defaults.",
            "the key is said to be set where the pass reads it: Smart defaults when the smart has a server of its own, Mod defaults when it uses that one", Say(SmartServerSource.Own, HttpStatusCode.Unauthorized, "{}"));
        Program.Check(Say(SmartServerSource.ModDefaults, HttpStatusCode.OK, "{\"hello\":1}").Contains("The AI server sent something that is not a chat answer. Check the server address in Mod defaults.", StringComparison.Ordinal),
            "a reply that is no chat answer says where the address is set", Say(SmartServerSource.ModDefaults, HttpStatusCode.OK, "{\"hello\":1}"));
    }

    private static Exception? Capture(Action act)
    {
        try { act(); return null; }
        catch (Exception ex) { return ex; }
    }
}
