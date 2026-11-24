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
        /// <summary>What the server says each resident model takes of its own memory; 0: it does not say (a server that is no engine, or a relay).</summary>
        public long ResidentSize { get; set; }
        /// <summary>The routes of its own this server answers, by path, with what it says there.</summary>
        public Dictionary<string, string> Routes { get; } = new(StringComparer.Ordinal);
        public HttpStatusCode PsStatus { get; set; } = HttpStatusCode.OK;
        public Func<int, HttpResponseMessage> Respond { get; set; } = _ => throw new InvalidOperationException("no script");

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/api/ps", StringComparison.Ordinal))
                return new HttpResponseMessage(PsStatus) { Content = new StringContent(System.Text.Json.JsonSerializer.Serialize(new { models = Resident.Select(name => new { name, size = ResidentSize, size_vram = ResidentSize }) }), Encoding.UTF8, "application/json") };
            if (request.RequestUri.AbsolutePath.EndsWith("/api/generate", StringComparison.Ordinal))
            {
                using var asked = System.Text.Json.JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
                Unloaded.Add(asked.RootElement.GetProperty("model").GetString()!);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
            }

            // what a server says of itself on a route of its own (its metrics, its slots, its list of models); a route it does not have is not found
            if (request.Method == HttpMethod.Get)
                return Routes.TryGetValue(request.RequestUri.AbsolutePath, out var said)
                    ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(said, Encoding.UTF8, "text/plain") }
                    : new HttpResponseMessage(HttpStatusCode.NotFound);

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

        // a connection that died with neither end saying so: the same question, asked for one token elsewhere, comes back while the first says nothing
        var deadLine = new Scripted { Respond = i => i == 0 ? Sse("wait")
            : i == 1 ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"choices\":[{\"message\":{\"content\":\"{\"},\"finish_reason\":\"length\"}]}", Encoding.UTF8, "application/json") }
            : Sse("end", Words("{\"answer\":\"yes\"}"), Finished, Done), ResidentSize = 1 };
        deadLine.Resident.Add("m");
        var deadProbe = ProbeOver(deadLine);
        deadProbe.SilenceLook = TimeSpan.FromMilliseconds(40);
        var revived = deadProbe.AskStructuredAsync(Url, "m", "i", "q", Schema, "none").GetAwaiter().GetResult();
        Program.Check(revived.Reply == "{\"answer\":\"yes\"}" && deadLine.Bodies.Count == 3 && deadLine.Bodies[1].Contains("\"stream\":false", StringComparison.Ordinal) && deadLine.Bodies[1].Contains("_tokens\":1", StringComparison.Ordinal),
            "a question that says nothing while the same one, asked for one token on another connection, is answered will never answer: it is ended and asked again once", $"{deadLine.Bodies.Count} requests, reply {revived.Reply ?? revived.Refusal}");

        // a server still busy with the first makes the second wait its turn: nothing is proved, nothing is ended, and the person's Stop is still a stop
        using var halt = new CancellationTokenSource();
        var busy = new Scripted { Respond = _ => Sse("wait"), ResidentSize = 1 };
        busy.Resident.Add("m");
        var busyProbe = ProbeOver(busy);
        busyProbe.SilenceLook = TimeSpan.FromMilliseconds(40);
        var asking = busyProbe.AskStructuredAsync(Url, "m", "i", "q", Schema, "none", halt.Token);
        bool endedAlone = asking.Wait(TimeSpan.FromMilliseconds(600));
        halt.Cancel();
        Exception? halted = null;
        try { asking.GetAwaiter().GetResult(); } catch (OperationCanceledException ex) { halted = ex; }
        Program.Check(!endedAlone && halted is not null && busy.Bodies.Count == 2 && busyProbe.LastFailure is null,
            "while the second question waits its turn the first is left alone, however long: only the person ends it", $"ended alone: {endedAlone}, {busy.Bodies.Count} requests");

        // 🔴 a server that does not say the model is in its own memory may be a relay to a provider that bills each question: no second question, ever — only the silence is said
        using var haltRelay = new CancellationTokenSource();
        var relay = new Scripted { Respond = i => i == 0 ? Sse("wait") : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}", Encoding.UTF8, "application/json") } };
        var relayProbe = ProbeOver(relay);
        relayProbe.SilenceLook = TimeSpan.FromMilliseconds(40);
        var relaySaid = new List<string>();
        var relayed = relayProbe.AskStructuredAsync(Url, "m", "i", "q", Schema, "none", haltRelay.Token, heard: text => { lock (relaySaid) relaySaid.Add(text); });
        bool relayEnded = relayed.Wait(TimeSpan.FromMilliseconds(400));
        haltRelay.Cancel();
        Exception? relayHalted = null;
        try { relayed.GetAwaiter().GetResult(); } catch (OperationCanceledException ex) { relayHalted = ex; }
        bool silenceSaid; lock (relaySaid) silenceSaid = relaySaid.Any(t => t.Contains("No sign from the server for ", StringComparison.Ordinal));
        Program.Check(!relayEnded && relayHalted is not null && relay.Bodies.Count == 1 && silenceSaid,
            "a server that does not say it holds the model in its own memory is never asked a second question (it could bill it): the screen says how long nothing has come", $"{relay.Bodies.Count} requests, silence said: {silenceSaid}");
        Program.Check(AiServerProbe.SilenceSaid(TimeSpan.FromSeconds(59.9)) == "59 s" && AiServerProbe.SilenceSaid(TimeSpan.FromSeconds(125)) == "2 min", "a silence is said in whole seconds, then whole minutes", AiServerProbe.SilenceSaid(TimeSpan.FromSeconds(125)));

        // a server that says of itself it has nothing in progress and nothing waiting: the silent question is dead, with no second question — and whether the model reasons or not
        var idle = new Scripted { Respond = i => i == 0 ? Sse("wait") : Sse("end", Words("{\"answer\":\"yes\"}"), Finished, Done) };
        idle.Routes["/metrics"] = "# TYPE vllm:num_requests_running gauge\nvllm:num_requests_running{model_name=\"m\"} 0.0\nvllm:num_requests_waiting{model_name=\"m\"} 0.0\nvllm:num_requests_waiting_by_reason{reason=\"capacity\"} 7.0\n";
        var idleProbe = ProbeOver(idle);
        idleProbe.SilenceLook = TimeSpan.FromMilliseconds(40);
        var afterIdle = idleProbe.AskStructuredAsync(Url, "m", "i", "q", Schema, null).GetAwaiter().GetResult();
        Program.Check(afterIdle.Reply == "{\"answer\":\"yes\"}" && idle.Bodies.Count == 2,
            "a server whose own count of requests running and waiting is zero will never answer the silent question: it is ended and asked again, and no question is asked to find out", $"{idle.Bodies.Count} requests, reply {afterIdle.Reply ?? afterIdle.Refusal}");

        // a server that says a slot is at work is left alone, however long
        using var haltSlot = new CancellationTokenSource();
        var atWork = new Scripted { Respond = _ => Sse("wait") };
        atWork.Routes["/slots"] = "[{\"id\":0,\"is_processing\":false},{\"id\":1,\"is_processing\":true}]";
        var atWorkProbe = ProbeOver(atWork);
        atWorkProbe.SilenceLook = TimeSpan.FromMilliseconds(40);
        var slotAsked = atWorkProbe.AskStructuredAsync(Url, "m", "i", "q", Schema, "none", haltSlot.Token);
        bool slotEnded = slotAsked.Wait(TimeSpan.FromMilliseconds(400));
        haltSlot.Cancel();
        Exception? slotHalted = null;
        try { slotAsked.GetAwaiter().GetResult(); } catch (OperationCanceledException ex) { slotHalted = ex; }
        Program.Check(!slotEnded && slotHalted is not null && atWork.Bodies.Count == 1, "a server that says one of its slots is at work is left alone: the question may be the one it works on", $"{atWork.Bodies.Count} requests");

        Program.Check(AiServerProbe.GaugesOf("vllm:num_requests_running{model_name=\"a\"} 2.0\nvllm:num_requests_running{model_name=\"b\"} 1.0\nvllm:num_requests_waiting 0", "vllm:num_requests_running", "vllm:num_requests_waiting") == 3
                      && AiServerProbe.GaugesOf("vllm:num_requests_running_total 9\n# vllm:num_requests_running 4", "vllm:num_requests_running") is null
                      && AiServerProbe.GaugesOf("llamacpp:requests_processing 0\nllamacpp:requests_deferred 0", "llamacpp:requests_processing", "llamacpp:requests_deferred") == 0,
            "the gauges of a server's metrics are summed over their labels; a longer name or a comment is not the gauge, and a text without them is another server's", "");
        Program.Check(AiServerProbe.SlotsBusy("[{\"is_processing\":false}]") == false && AiServerProbe.SlotsBusy("[{\"is_processing\":true},{\"is_processing\":false}]") == true
                      && AiServerProbe.SlotsBusy("[]") is null && AiServerProbe.SlotsBusy("[{\"id\":0}]") is null && AiServerProbe.SlotsBusy("<html>") is null,
            "the slots of a server say whether one is at work; a list that is not of slots says nothing", "");
        Program.Check(AiServerProbe.SaysLoaded("{\"data\":[{\"id\":\"m\",\"state\":\"loaded\"},{\"id\":\"n\",\"state\":\"not-loaded\"}]}", "m") && !AiServerProbe.SaysLoaded("{\"data\":[{\"id\":\"n\",\"state\":\"not-loaded\"}]}", "n")
                      && !AiServerProbe.SaysLoaded("not found", "m"),
            "a server's list of models says which one it holds loaded", "");
        var elsewhere = new Scripted();
        elsewhere.Routes["/metrics"] = "vllm:num_requests_running 0\nvllm:num_requests_waiting 0";
        Program.Check(ProbeOver(elsewhere).WorkOfAsync("https://api.example.com/v1", "m").GetAwaiter().GetResult() == AiServerProbe.ServerWork.Unknown
                      && ProbeOver(elsewhere).WorkOfAsync(Url, "m").GetAwaiter().GetResult() == AiServerProbe.ServerWork.Nothing,
            "a server that is not on this machine or network is asked nothing about its work, whatever it would say", "");

        // a question the model reasons on may be silent for as long as it thinks: it is not watched
        using var haltThought = new CancellationTokenSource();
        var thinking = new Scripted { Respond = i => i == 0 ? Sse("wait") : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}", Encoding.UTF8, "application/json") }, ResidentSize = 1 };
        thinking.Resident.Add("m");
        var thinkingProbe = ProbeOver(thinking);
        thinkingProbe.SilenceLook = TimeSpan.FromMilliseconds(40);
        var thought = thinkingProbe.AskStructuredAsync(Url, "m", "i", "q", Schema, null, haltThought.Token);
        bool thoughtEnded = thought.Wait(TimeSpan.FromMilliseconds(400));
        haltThought.Cancel();
        Exception? thoughtHalted = null;
        try { thought.GetAwaiter().GetResult(); } catch (OperationCanceledException ex) { thoughtHalted = ex; }
        Program.Check(!thoughtEnded && thoughtHalted is not null && thinking.Bodies.Count == 1, "a question asked with the model's own reasoning is never asked a second time elsewhere", $"{thinking.Bodies.Count} requests");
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
            // 0: loading the model; 1: the first question, answered; 2 and 3: the second question, cut off and cut off again (it is asked once more); 4 and 5: the third, empty, and empty again at another draw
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
            Program.Check(nothing is QuestionNotRecorded && nothing.Message.Contains("The model returned an empty answer. Change the model or its level for this step in Smart defaults.", StringComparison.Ordinal) && ledger.Read("routing", out _).Count == 1 && server.Bodies.Count == 6,
                "an empty answer is a question without an answer too: entered in no ledger, and the model is not loaded again", nothing?.Message ?? "no exception");
            Program.Check(server.Bodies[5].Contains("\"temperature\":0.3", StringComparison.Ordinal) && !server.Bodies[4].Contains("\"temperature\":0.3", StringComparison.Ordinal),
                "an empty answer is asked once more as another draw, at the repair temperature", server.Bodies[5].Length > 200 ? server.Bodies[5][^200..] : server.Bodies[5]);
            Program.Check(((QuestionNotRecorded)nothing!).Final && !((QuestionNotRecorded)stopped!).Final && ledger.Read(QuestionLedger.LeftOf("routing"), out _).Count == 1,
                "an empty answer after its two draws is the model's (kept as left: a later pass does not ask it again); an answer cut on the way is the server's, asked again", "");
            int before = server.Bodies.Count;
            var keptLeft = Capture(() => model.Askers(ledger, 2, null)("routing").Ask("third"));
            Program.Check(keptLeft is QuestionNotRecorded { Final: true } && server.Bodies.Count == before, "a later pass meets the question the model could not answer and does not ask it", $"{server.Bodies.Count - before} requests");
            // the pass has ended (its files let go), as when the person presses Ask again
            ledger.Settle();
            SmartGameState.ForgetLeft(folder, SmartOperations.Extraction.OfStep("routing"), SmartOperations.Extraction.Phases);
            Capture(() => model.Askers(ledger, 3, null)("routing").Ask("third"));
            Program.Check(server.Bodies.Count > before, "Ask again forgets it: the next pass asks it", $"{server.Bodies.Count - before} requests");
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
