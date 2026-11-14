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
        public Func<int, HttpResponseMessage> Respond { get; set; } = _ => throw new InvalidOperationException("no script");

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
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
        Program.Check(cut.Kind == AiFailureKind.Cut && cut.Sentence == "The answer stopped before the end. Press Continue to ask again.", "an answer that ends without its end is a cut answer", cut.Sentence);
        var dropped = Ask(_ => Sse("drop", Words("{\"ans")));
        Program.Check(dropped.Kind == AiFailureKind.Cut, "a connection that drops in the middle of the answer is a cut answer", dropped.Sentence);
        var empty = Ask(_ => Sse("end", "data: {\"choices\":[{\"delta\":{},\"finish_reason\":\"stop\"}]}", Done));
        Program.Check(empty.Kind == AiFailureKind.Empty && empty.Sentence == "The model returned an empty answer.", "a stream that finishes with nothing in it is an empty answer", empty.Sentence);
        var blank = Ask(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"choices\":[{\"message\":{\"content\":\"  \"}}]}", Encoding.UTF8, "application/json") });
        Program.Check(blank.Kind == AiFailureKind.Empty, "a whole answer that is blank is an empty answer too", blank.Sentence);
        var refused = Ask(_ => Sse("end", "data: {\"error\":{\"message\":\"context length exceeded\"}}"));
        Program.Check(refused.Kind == AiFailureKind.Refused && refused.Sentence == "The AI server refused the request: context length exceeded.", "an error fragment is the server's refusal, in its words", refused.Sentence);
        var denied = Ask(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent("{}", Encoding.UTF8, "application/json") });
        Program.Check(denied.Kind == AiFailureKind.NotAccepted && denied.Sentence == "The AI server did not accept the key. Check it in Mod defaults.", "a key the server does not accept is said, with where to change it", denied.Sentence);
        var missing = Ask(_ => new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{\"error\":\"model 'm' not found\"}", Encoding.UTF8, "application/json") });
        Program.Check(missing.Kind == AiFailureKind.Answered && missing.Sentence == "The AI server answered 404: model 'm' not found.", "a server's error is its status and its own words", missing.Sentence);
        var gone = Ask(_ => throw new HttpRequestException("No connection could be made because the target machine actively refused it."));
        Program.Check(gone.Kind == AiFailureKind.Unreachable && gone.Sentence == "Cannot reach the AI server at http://127.0.0.1:1/. Check that it is running.", "a server that is not there is said with its address", gone.Sentence);

        // through the door of a pass: it stops, says it, and nothing of the question is recorded; what was answered before stays
        string folder = Path.Combine(Path.GetTempPath(), "ugt-check-streamed-" + Guid.NewGuid().ToString("N"));
        try
        {
            var ledger = new QuestionLedger(folder);
            // 0: loading the model; 1: the first question, answered; 2: the second question, cut off; 3: the third, empty
            var server = new Scripted
            {
                Respond = n => n switch
                {
                    0 => Sse("end", Words("Hi"), Finished, Done),
                    1 => Sse("end", Words("{\"answer\":\"all\"}"), Finished, Done),
                    2 => Sse("end", Words("{\"ans")),
                    _ => Sse("end", "data: {\"choices\":[{\"delta\":{},\"finish_reason\":\"stop\"}]}", Done),
                },
            };
            var model = new PassModel(ProbeOver(server), Server, Chosen, Context);
            var asker = model.Askers(ledger, 1, null)("routing");
            Program.Check(asker.Ask("first") == "{\"answer\":\"all\"}" && server.Bodies.Count == 2, "the model is loaded once, before its first question, through the same request as the questions", $"{server.Bodies.Count} requests");
            var stopped = Capture(() => asker.Ask("second"));
            Program.Check(stopped is PassRefused { Reason: "The answer stopped before the end. Press Continue to ask again." } && ledger.Read("routing", out _).Count == 1,
                "a question cut off stops the pass, says so, and enters no ledger: only the first answer is there", stopped?.Message ?? "no exception");
            var nothing = Capture(() => asker.Ask("third"));
            Program.Check(nothing is PassRefused { Reason: "The model returned an empty answer." } && ledger.Read("routing", out _).Count == 1 && server.Bodies.Count == 4,
                "an empty answer stops the pass too, enters no ledger, and the model is not loaded again", nothing?.Message ?? "no exception");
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

    private static Exception? Capture(Action act)
    {
        try { act(); return null; }
        catch (Exception ex) { return ex; }
    }
}
