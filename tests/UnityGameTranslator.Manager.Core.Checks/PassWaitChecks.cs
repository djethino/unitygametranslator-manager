using System.Net;
using System.Text;
using UnityGameTranslator.Manager.Core.Api;
using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.Model;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>
/// 🔴 A PASS THAT CANNOT REACH ITS SERVER WAITS, it does not stop (the person's decision, 2026-11-15): the same question is asked again every twenty seconds, at once when the person does something about
/// it, never recorded or marked unanswered meanwhile, and only Stop ends it. A server of this process that is closed and opened again, and one that answers with the status of each case.
/// </summary>
internal static class PassWaitChecks
{
    private const string Url = "http://127.0.0.1:1";
    private static readonly PassContext Context = new("A Game", "English", "French");
    private static readonly Func<string, SmartChoice> Chosen = _ => new SmartChoice(new SmartKindChoice { Model = "m-wait", Effort = "none" }, SmartChoiceSource.AllActions);

    private sealed class Door : HttpMessageHandler
    {
        /// <summary>What the next request meets: null answers well, an exception is a server that is not there, a status is the server's error.</summary>
        public Func<HttpResponseMessage?> Meets { get; set; } = () => null;
        public int Requests;
        public string? LastKey;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/api/ps", StringComparison.Ordinal)) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            Requests++;
            LastKey = request.Headers.Authorization?.Parameter;
            var met = Meets();
            if (met is not null) return Task.FromResult(met);
            var content = new StringContent("data: {\"choices\":[{\"delta\":{\"content\":\"{\\\"answer\\\":\\\"all\\\"}\"},\"finish_reason\":\"stop\"}]}\n\ndata: [DONE]\n\n", Encoding.UTF8, "text/event-stream");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }

    private static AiServerProbe ProbeOver(Door door) => new(new HttpClient(door, false), () => new HttpClient(door, false));

    private static HttpResponseMessage Status(HttpStatusCode code, string body) => new(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static Exception? Capture(Action act)
    {
        try { act(); return null; }
        catch (Exception ex) { return ex; }
    }

    public static void Waiting()
    {
        Program.Section("A pass that cannot reach its server waits, and goes on when it can");

        string folder = Path.Combine(Path.GetTempPath(), "ugt-check-wait-" + Guid.NewGuid().ToString("N"));
        try
        {
            // 1. closed, then opened again: the SAME question goes on, nothing is recorded for it meanwhile, the screen is told, the journal says it
            int before = StoppedPassJournalChecks.Text().Length;
            var door = new Door { Meets = () => throw new HttpRequestException("actively refused") };
            var wait = new PassWait(TimeSpan.FromMilliseconds(30));
            var told = new List<PassAttention?>();
            wait.Changed = attention =>
            {
                told.Add(attention);
                // the server comes back after a few tries
                if (told.Count(a => a is not null) == 3) door.Meets = () => null;
            };
            var ledger = new QuestionLedger(folder);
            var asker = new PassModel(ProbeOver(door), new SmartServer(Url, null, SmartServerSource.Own), Chosen, Context, wait: wait).Askers(ledger, 1, null)("routing");
            string answer = asker.Ask("a question");
            var down = told.OfType<PassAttention>().FirstOrDefault();
            string journal = StoppedPassJournalChecks.Text().Substring(before);
            Program.Check(answer.Contains("all", StringComparison.Ordinal) && ledger.Read("routing", out _).Count == 1 && told.Count(a => a is not null) >= 3 && told[^1] is null && asker.Asked == 1,
                "a server that is not there, then is: the same question is answered, once, and nothing was recorded or marked unanswered while it was away", $"{told.Count} told, {door.Requests} requests");
            Program.Check(down is { SecondsLeft: not null } && down.Fact.StartsWith("Cannot reach the AI server at ", StringComparison.Ordinal),
                "the screen is told the fact with its address, and that the pass tries again by itself", down?.Fact ?? "(nothing told)");
            Program.Check(journal.Contains("SmartPass.Waiting", StringComparison.Ordinal) && journal.Contains("SmartPass.Resumed", StringComparison.Ordinal) && journal.Split("SmartPass.Waiting").Length == 2,
                "the journal says the wait once when it begins and once when it ends, not at every try", journal);

            // 2. « Retry now » short-circuits the wait: the interval is an hour, the pass goes on at once
            var quick = new Door { Meets = () => throw new HttpRequestException("actively refused") };
            var hour = new PassWait(TimeSpan.FromHours(1));
            hour.Changed = attention => { if (attention is not null) { quick.Meets = () => null; hour.RetryNow(); } };
            var clock = System.Diagnostics.Stopwatch.StartNew();
            string quickly = new PassModel(ProbeOver(quick), new SmartServer(Url, null, SmartServerSource.Own), Chosen, Context, wait: hour).Ask("routing", "q");
            Program.Check(quickly.Contains("all", StringComparison.Ordinal) && clock.Elapsed < TimeSpan.FromSeconds(10), "Retry now goes on at once, whatever the interval", $"{clock.ElapsedMilliseconds} ms");

            // 3. Stop during the wait ends it: a stop, never an answer or a hole
            using var person = new CancellationTokenSource();
            var closed = new Door { Meets = () => throw new HttpRequestException("actively refused") };
            var stoppable = new PassWait(TimeSpan.FromHours(1));
            stoppable.Changed = attention => { if (attention is not null) person.Cancel(); };
            var stoppedLedger = new QuestionLedger(Path.Combine(folder, "stopped"));
            var stopped = Capture(() => new PassModel(ProbeOver(closed), new SmartServer(Url, null, SmartServerSource.Own), Chosen, Context, person.Token, stoppable).Askers(stoppedLedger, 1, null)("routing").Ask("q"));
            Program.Check(stopped is OperationCanceledException && stoppedLedger.Read("routing", out _).Count == 0, "Stop during the wait ends the pass, and nothing is recorded", stopped?.GetType().Name ?? "no exception");

            // 4. a key the server does not accept does not mend by waiting: no countdown, the way out is said, and the key corrected in the settings is the one tried next
            var keyed = new Door { Meets = () => Status(HttpStatusCode.Unauthorized, "{}") };
            string key = "old-key";
            var gesture = new PassWait(TimeSpan.FromMilliseconds(30));
            var gestureTold = new List<PassAttention>();
            gesture.Changed = attention =>
            {
                if (attention is null) return;
                gestureTold.Add(attention);
                if (gestureTold.Count == 1) { key = "new-key"; keyed.Meets = () => null; gesture.RetryNow(); }
            };
            string withKey = new PassModel(ProbeOver(keyed), new SmartServer(Url, "old-key", SmartServerSource.Own), Chosen, Context, wait: gesture, serverNow: () => new SmartServer(Url, key, SmartServerSource.Own)).Ask("routing", "q");
            Program.Check(withKey.Contains("all", StringComparison.Ordinal) && gestureTold[0].SecondsLeft is null && gestureTold[0].Fact.Contains("did not accept the key. Check it in Smart defaults.", StringComparison.Ordinal)
                          && gestureTold[0].Fact.EndsWith("Press Retry now once it is corrected.", StringComparison.Ordinal) && keyed.LastKey == "new-key",
                "a key that is not accepted waits for the gesture, with no countdown and the way out said; after Retry now the key of the settings as they are NOW is the one used", gestureTold.FirstOrDefault()?.Fact ?? "(nothing told)");

            // 5. a server that errs by itself is asked again by itself; a model it does not have is not
            var broken = new Door { Meets = () => Status(HttpStatusCode.ServiceUnavailable, "{\"error\":\"busy\"}") };
            var errs = new PassWait(TimeSpan.FromMilliseconds(30));
            var errTold = new List<PassAttention>();
            errs.Changed = attention => { if (attention is not null) { errTold.Add(attention); if (errTold.Count == 2) broken.Meets = () => null; } };
            new PassModel(ProbeOver(broken), new SmartServer(Url, null, SmartServerSource.Own), Chosen, Context, wait: errs).Ask("routing", "q");
            Program.Check(errTold.Count >= 2 && errTold[0].SecondsLeft is not null && errTold[0].Fact.Contains("503", StringComparison.Ordinal), "an error of the server's own (5xx) is tried again by itself, with its countdown", errTold.FirstOrDefault()?.Fact ?? "");
            var absent = new Door { Meets = () => Status(HttpStatusCode.NotFound, "{\"error\":\"model 'm-wait' not found\"}") };
            var missing = new PassWait(TimeSpan.FromMilliseconds(30));
            PassAttention? missingTold = null;
            missing.Changed = attention => { if (attention is not null) { missingTold ??= attention; absent.Meets = () => null; missing.RetryNow(); } };
            new PassModel(ProbeOver(absent), new SmartServer(Url, null, SmartServerSource.Own), Chosen, Context, wait: missing).Ask("routing", "q");
            Program.Check(missingTold is { SecondsLeft: null } && missingTold.Fact.Contains("404", StringComparison.Ordinal), "a model the server does not have does not mend by waiting: no countdown, the gesture is waited for", missingTold?.Fact ?? "");

            // 6. without anything to wait with, the pass stops and says so (smart-pass --no-wait)
            var refusing = new Door { Meets = () => throw new HttpRequestException("actively refused") };
            var ended = Capture(() => new PassModel(ProbeOver(refusing), new SmartServer(Url, null, SmartServerSource.Own), Chosen, Context).Ask("routing", "q"));
            Program.Check(ended is PassRefused { Reason: var said } && said.StartsWith("Cannot reach the AI server", StringComparison.Ordinal), "with nothing to wait with, a server that is not there stops the pass, said as a fact", ended?.Message ?? "no exception");
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }
}
