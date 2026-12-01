using System.Diagnostics;
using System.Text;
using System.Text.Json;
using UnityGameTranslator.Manager.Core.Net;
using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Api;

/// <summary>A local AI server that answered, with what it offers.</summary>
public sealed record AiServer(string Url, string Product, IReadOnlyList<string> Models)
{
    public override string ToString() =>
        $"{Product} at {Url} ({Composition.Amount(Models.Count, "model", "models")})";
}

/// <summary>How a translation attempt went, in the terms that matter to a player.</summary>
public sealed record AiTrial(
    bool Succeeded,
    string? Output,
    TimeSpan Elapsed,
    string? Detail)
{
    /// <summary>
    /// Time for the same line once the model is already loaded, when it was measured twice.
    ///
    /// Reporting only the first attempt is misleading in the alarming direction: a cold run
    /// carries the model load, seventeen seconds against roughly one warm. Someone shown the
    /// cold figure alone concludes their machine cannot do this, when in play only the very
    /// first line pays that price.
    /// </summary>
    public TimeSpan? WarmElapsed { get; init; }

    /// <summary>
    /// Whether the first measurement actually paid for loading the model, established by asking
    /// the server beforehand rather than assumed. A tool that labels a warm 0.6s as "includes
    /// loading the model" is telling the user something untrue about their own machine.
    /// </summary>
    public bool FirstRunWasCold { get; init; }

    /// <summary>
    /// Whether every placeholder came back untouched, in the same order.
    ///
    /// The mod wraps line breaks, tags and variables as [!nl], [!t*0], [!v*0], [!STR*0] and asks
    /// the model to leave them alone.
    ///
    /// It does NOT ship what comes back blindly: it validates these markers, retries up to three
    /// times, repairs a trailing line break itself, and if the model still fails it leaves the
    /// line untranslated rather than caching a mangled one. So the cost of a model that misses is
    /// up to three times the calls — time and GPU taken from the game — and, when it persists,
    /// text left in its original language. Visible, not silent. Null when the check could not run.
    /// </summary>
    public bool? KeptPlaceholders { get; init; }

    /// <summary>
    /// Whether the answer was the translation alone. Models that add "Sure! Here is the
    /// translation:" are unusable here: the mod displays what comes back, verbatim.
    /// </summary>
    public bool? AnsweredWithTranslationOnly { get; init; }

    /// <summary>Video memory the model actually occupies, in bytes, when the server says so.</summary>
    public long? VramBytes { get; init; }

    /// <summary>
    /// How much of the model actually sits on the graphics card, from 0 to 1, or null when the
    /// server does not say.
    ///
    /// 🔴 **A proportion, because the yes/no it replaces was untrue.** This used to be a boolean
    /// set by "is at least 90% of it on the card", and everything under that was printed as
    /// "GPU NOT used - running on the processor". Measured on a real machine, a model sitting at
    /// 83% on the card was announced as running on the processor — while answering at GPU speed,
    /// which is what made a reader doubt the tool rather than the reading.
    ///
    /// ⚠ Placement is decided per LAYER, not per active expert: a mixture-of-experts model does
    /// not keep "the experts it uses" on the card and the others off it. But such a model only
    /// computes its active experts, so it stays fast even when partly on the processor — which is
    /// why speed alone never proves where a model is, and why this number is read from the server.
    /// </summary>
    public double? OnCardShare { get; init; }

    /// <summary>
    /// Where the model runs, in words. Lives here so the window and the CLI cannot word it
    /// differently — the same fact has to read the same way in both.
    /// </summary>
    public string GpuText => OnCardShare switch
    {
        null => "unknown (this server does not report it)",
        >= 0.99 => "in use for the whole model",
        <= 0.01 => "not used: the model runs entirely on the processor",
        // ⚠ Written out rather than formatted with "P0": that follows the machine's own language
        // and would print "83 %" here and "83%" elsewhere, inside an interface that is English
        // everywhere and for everyone.
        var share => $"in use for {(int)Math.Round(share!.Value * 100)}% of the model, "
                     + "the rest runs on the processor",
    };

    /// <summary>
    /// Part of the model runs on the processor — the usual reason lines are slow. Known only when
    /// the server reports placement; unknown is not "split".
    /// </summary>
    public bool SplitWithProcessor => OnCardShare is < 0.99;

    /// <summary>
    /// How many answers were judged, and how many of them held.
    ///
    /// The verdicts above used to come from ONE answer, while three more were requested for
    /// timing and thrown away. That is how the same model could be told "keeps placeholders" by
    /// the suite and "does not" by the comparison, minutes apart, with neither being wrong: these
    /// models are sampled, not deterministic, and one draw says almost nothing.
    ///
    /// It matters more here than in most tests: a model that mangles one line in four corrupts a
    /// game's text, and a single green tick is exactly how that gets shipped.
    /// </summary>
    public int Runs { get; init; } = 1;

    public int RunsKeepingPlaceholders { get; init; }
    public int RunsAnsweringOnly { get; init; }

    public string VramText => VramBytes is { } bytes
        ? $"{bytes / 1024.0 / 1024 / 1024:F1} GB"
        : "unknown";
}

/// <summary>
/// Finds a local AI server, and measures whether it is actually usable for playing.
///
/// The mod does not know Ollama or LM Studio: it knows an OpenAI-compatible URL, which it tests
/// with /v1/models. So the job here is not "is Ollama installed" but "what answers" — which also
/// covers servers we never thought of, and a server running on another machine.
///
/// Decision models (a typed question, probabilities, no text) are asked in <c>AiServerProbe.Decision.cs</c>.
/// </summary>
public sealed partial class AiServerProbe
{
    /// <summary>
    /// Ports worth trying, with the product that usually owns them. Only a starting point: the
    /// settings always accept a URL typed by hand, because someone may run their server on
    /// another port, or on another machine entirely.
    /// </summary>
    private static readonly (int Port, string Product)[] KnownPorts =
    {
        (11434, "Ollama"),
        (1234, "LM Studio"),
        (8000, "vLLM"),
        (8080, "llama.cpp / LocalAI"),
        (1337, "Jan"),
        (5000, "text-generation-webui"),
    };

    private readonly HttpClient _http;

    /// <summary>How each chat request gets its client; replaced only by checks, which must not open a socket.</summary>
    private readonly Func<HttpClient> _chatClients;

    /// <param name="http">The client for lists, discovery and Ollama's own endpoints.</param>
    /// <param name="chatClients">
    /// The client of one chat request. Null is the real one: no timeout, because a question put to a model is as long as it is (<see cref="SendAsync"/>).
    /// A check passes a client over an in-memory handler to see what the bench sends, with no network
    /// and no listening socket (a listener is what the Windows firewall asks about).
    /// </param>
    public AiServerProbe(HttpClient? http = null, Func<HttpClient>? chatClients = null)
    {
        _chatClients = chatClients ?? (() => Http.Create(Timeout.InfiniteTimeSpan));
        // Short timeout: this runs against a closed port most of the time, and a settings screen
        // that takes ten seconds to say "nothing found" is a settings screen nobody opens twice.
        _http = http ?? Http.Create(TimeSpan.FromSeconds(2));
    }

    /// <summary>Every local server that answers, probed in parallel.</summary>
    public async Task<IReadOnlyList<AiServer>> DiscoverAsync(CancellationToken ct = default)
    {
        var attempts = KnownPorts.Select(async known =>
        {
            var url = Endpoints.LocalServer(known.Port);
            var models = await ListModelsAsync(url, ct).ConfigureAwait(false);
            return models is null ? null : new AiServer(url, known.Product, models);
        });

        var results = await Task.WhenAll(attempts).ConfigureAwait(false);
        return results.Where(server => server is not null).Select(server => server!).ToList();
    }

    /// <summary>
    /// Models offered by a server, or null when nothing answers. Uses the OpenAI-compatible
    /// endpoint the mod itself tests, so a server that works here works there.
    /// </summary>
    public async Task<IReadOnlyList<string>?> ListModelsAsync(string baseUrl, CancellationToken ct = default) =>
        await ListModelsAsync(baseUrl, null, ct).ConfigureAwait(false);

    /// <summary>
    /// Same, with a key. Online providers need one; a local server ignores it. The single
    /// endpoint the mod tests, so a server that answers here answers there.
    /// </summary>
    public async Task<IReadOnlyList<string>?> ListModelsAsync(string baseUrl, string? apiKey,
                                                              CancellationToken ct = default)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, Endpoints.Models(baseUrl));
            if (!string.IsNullOrWhiteSpace(apiKey))
                request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);

            using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;

            var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("data", out var data)
                || data.ValueKind != JsonValueKind.Array)
            {
                return Array.Empty<string>();
            }

            return data.EnumerateArray()
                       .Select(item => item.TryGetProperty("id", out var id) ? id.GetString() : null)
                       .Where(id => id is not null)
                       .Select(id => id!)
                       .ToList();
        }
        catch (Exception ex) when (Reading.RequestFailed(ex, ct))
        {
            // "Nothing answers" is the ordinary result of looking for a server that is not there —
            // a recognised case, noted once per address and cause, not a fault.
            Journal.Note("AiServerProbe.ListModelsAsync", $"{Sanitize.Url(baseUrl)}: {Connectivity.Summarize(ex)}");
            return null;
        }
    }

    /// <summary>
    /// Translates one short sentence for real, and reports how long it took.
    ///
    /// A latency ping would measure almost nothing: what a player feels is the delay before a
    /// line appears, which depends on the model, the quantisation and the backend. So the test
    /// is an actual translation.
    ///
    /// ⚠ The number is optimistic by construction: this runs with no game on screen, while in
    /// play the model shares the GPU with the rendering. Whoever shows this figure must say so.
    /// </summary>
    public async Task<AiTrial> MeasureAsync(string baseUrl, string model,
                                            CancellationToken ct = default, string? apiKey = null)
    {
        // Whether the first run pays for loading the model is not ours to assume: it depends on
        // what the server already has in memory. Asked before measuring, rather than asserted
        // afterwards — a "includes loading the model" printed next to 0.6s is simply false.
        var alreadyLoaded = await IsLoadedAsync(baseUrl, model, ct).ConfigureAwait(false) == true;

        var first = await TryTranslateAsync(baseUrl, model, ct, apiKey).ConfigureAwait(false);
        if (!first.Succeeded) return first;

        // Several warm runs, and the BEST is kept.
        //
        // A single second run reported 61s for a model that answers the very same prompt in
        // 0.6s. Comparing models back to back is exactly what causes it: each new model evicts
        // the previous one, and a run that lands during an eviction measures the memory shuffle
        // rather than the model. Averaging would carry the noise; the best run is the only one
        // guaranteed not to include someone else's loading.
        TimeSpan? bestWarm = null;

        // The answers are judged too, not only timed. They were already paid for, and throwing
        // them away is what let one lucky draw pass for a verdict.
        var runs = 1;
        var kept = first.KeptPlaceholders == true ? 1 : 0;
        var bare = first.AnsweredWithTranslationOnly == true ? 1 : 0;

        for (var run = 0; run < WarmRuns; run++)
        {
            var attempt = await TryTranslateAsync(baseUrl, model, ct, apiKey).ConfigureAwait(false);
            if (!attempt.Succeeded) continue;
            if (bestWarm is null || attempt.Elapsed < bestWarm) bestWarm = attempt.Elapsed;

            runs++;
            if (attempt.KeptPlaceholders == true) kept++;
            if (attempt.AnsweredWithTranslationOnly == true) bare++;
        }

        return first with
        {
            WarmElapsed = bestWarm,
            FirstRunWasCold = !alreadyLoaded,
            Runs = runs,
            RunsKeepingPlaceholders = kept,
            RunsAnsweringOnly = bare,

            // "Yes" now means every answer held, not that one did. For this criterion nothing
            // less is worth saying: the failure it guards against is silent corruption of text.
            KeptPlaceholders = kept == runs,
            AnsweredWithTranslationOnly = bare == runs,
        };
    }

    /// <summary>How many warm runs to take the best of. Three is enough to shake off one hiccup.</summary>
    private const int WarmRuns = 3;

    /// <summary>
    /// Runs the whole suite against a model and reports every answer, not only the verdicts.
    ///
    /// The checks are heuristics on free text: they will get some calls wrong in both
    /// directions. Showing what the model actually said is what lets a human notice that, and
    /// overrule us. We measure; the user decides whether to use the model.
    /// </summary>
    /// <param name="gameContext">
    /// What the mod's "describe this game" setting would hold. Passed through so the suite can be
    /// run both ways: it is the one line of the prompt a player writes themselves, and whether it
    /// helps or hurts was until now a matter of opinion.
    /// </param>
    /// <param name="gameName">
    /// The game the mod would have named, passed through for the same reason: naming a game the
    /// model knows should hand it the vocabulary, naming one it does not may invite invention.
    /// </param>
    /// <param name="rate">
    /// Ask the model to mark each translation out of ten, in a second pass.
    ///
    /// ⚠ One extra request per case, so the run takes about twice as long. On by default where a
    /// single model is measured deliberately, and off where several are compared one after
    /// another — there the cost multiplies by the number of models for a figure whose value is
    /// comparative anyway.
    /// </param>
    /// <param name="judge">
    /// Mark with a DIFFERENT model. Null uses the one being tested.
    ///
    /// ⚠ This is a way to MEASURE the bias, not to correct it: a model prefers text that reads
    /// like its own, so running the same cases twice — judged by itself, then by another — is the
    /// only way to see how far that goes on the small models this project runs on.
    /// </param>
    /// <param name="apiKey">
    /// Sent as the game sends `ai_api_key`: a bearer token on every request of the run, the judge's
    /// included. Never written to the journal or to a message.
    /// </param>
    public async Task<IReadOnlyList<ModelTestResult>> RunSuiteAsync(
        string baseUrl, string model, string targetLanguage,
        Action<ModelTestResult>? onResult = null, CancellationToken ct = default,
        string? gameContext = null, string? sourceCode = null, string? gameName = null,
        bool rate = false, string? judge = null, string? apiKey = null)
    {
        var results = new List<ModelTestResult>();
        LastPlacement = null;
        LastPlacementSplit = false;

        // The judge is told which language it is reading FROM, and it has to be the same one the
        // cases are written in or it marks a correct translation of a text it thinks it is not.
        var sourceLanguageName = ModelTestSuite.SourceFor(targetLanguage, sourceCode).Language;

        // Everything else let go of the card first. Otherwise the first model measured keeps the
        // room and the next one is quietly split with the processor — which is not a fact about
        // that model, only about the order we happened to test in.
        await FreeOtherModelsAsync(baseUrl, model, ct).ConfigureAwait(false);
        // the first case loads it: this Manager now holds it, and lets it go when a game starts (ManagerLoadedModels)
        ManagerLoadedModels.Record(baseUrl, model);

        var placementRead = false;

        foreach (var test in ModelTestSuite.Build(targetLanguage, gameContext, sourceCode, gameName))
        {
            // Checked here as well as inside the request: stopping should not spend one more case
            // than it has to, and each case is several requests.
            ct.ThrowIfCancellationRequested();

            var attempt = await TranslateLikeTheModAsync(baseUrl, model, test.Instructions, test.Source, ct, apiKey)
                .ConfigureAwait(false);

            var answer = attempt.Answer;

            ModelTestResult result;

            if (answer is null)
            {
                result = new ModelTestResult(test, null, false, "no answer")
                {
                    Attempts = attempt.Attempts,
                    Elapsed = attempt.Elapsed,
                    Accepted = false,
                };
            }
            else
            {
                // Judged on the translation, not on the whole answer. A model that repeats the
                // rules makes every structural check lie in both directions at once, so the echo
                // is reported as its own failure and the check is run on what it actually
                // translated.
                var echoed = ModelTestSuite.LooksLikeEchoedInstructions(answer);
                var translation = echoed ? ModelTestSuite.ExtractTranslation(answer) : answer;

                // The source handed back fails every case: its markers are intact, so the case's
                // own structural verdict would pass it. Not asked of a refusal — that answer is
                // the skip marker, never a translation.
                var untranslated = !test.ExpectsRefusal && ModelTestSuite.CameBackUntranslated(test, translation);

                result = new ModelTestResult(test,
                                             answer,
                                             // No verdict for a case meant to be read: null is not
                                             // a pass and not a failure, and the report says so.
                                             (ModelTestSuite.Judge(test, translation) ?? false) && !untranslated,
                                             null)
                {
                    EchoedInstructions = echoed,
                    Untranslated = untranslated,
                    Translation = translation,
                    Attempts = attempt.Attempts,
                    Elapsed = attempt.Elapsed,
                    Accepted = attempt.Accepted,
                    Repaired = attempt.Repaired,
                    NeededCleaning = attempt.NeededCleaning,
                };

                // The second pass. Asked of every usable answer, including the ones with no
                // verdict — those are precisely where a mark is worth the most, since nothing
                // else says anything about them at all.
                // Not marked when the expected answer is a refusal: see ModelTest.ExpectsRefusal.
                if (rate && attempt.Accepted && !test.ExpectsRefusal)
                {
                    // ⚠ The NAME, not the code. Build() converts it and this did not, so the
                    // judge was being asked "is this written in fr?" — a question a small model
                    // answers far less reliably than "is this written in French?".
                    var mark = await RateAsync(baseUrl, judge ?? model, sourceLanguageName,
                                               Languages.NameOf(targetLanguage),
                                               Backends.WireForm(test.Source, out _),
                                               Backends.WireForm(translation, out _), ct, apiKey)
                        .ConfigureAwait(false);

                    result = result with { SelfAssessment = mark };
                }
            }

            // Read once, after the model is loaded and working — asking before the first request
            // finds nothing resident, and asking on every test would add a call per line.
            if (!placementRead)
            {
                placementRead = true;

                if (await PlacementAsync(baseUrl, model, ct).ConfigureAwait(false) is { } placement)
                {
                    var total = placement.Size / 1024.0 / 1024 / 1024;
                    var card = placement.OnCard / 1024.0 / 1024 / 1024;

                    LastPlacementSplit = placement.OnCard < placement.Size * 0.99;
                    LastPlacement = !LastPlacementSplit
                        ? $"{total:F1} GB, entirely on the graphics card."
                        : $"{total:F1} GB. Only {card:F1} GB fits on the graphics card, the rest "
                          + "runs on the processor. This is why each line takes seconds.";
                }
            }

            results.Add(result);
            onResult?.Invoke(result);
        }

        return results;
    }

    /// <summary>
    /// Where the model sat during the last suite, in words. Null when the server does not say.
    ///
    /// It belongs beside the times rather than in a corner: a model split with the processor is
    /// not a slow model, it is a model too big for this card, and the answer is a smaller one
    /// rather than patience.
    /// </summary>
    public string? LastPlacement { get; private set; }

    /// <summary>
    /// Whether <see cref="LastPlacement"/> reports a model split with the processor — the fact a
    /// screen colours as a warning, asked here rather than guessed from the words.
    /// </summary>
    public bool LastPlacementSplit { get; private set; }

    /// <summary>What the whole chain cost and how it ended.</summary>
    private sealed record ModAttempt(string? Answer, int Attempts, TimeSpan Elapsed,
                                     bool Accepted, bool Repaired, bool NeededCleaning);

    /// <summary>
    /// Translates one line the way a game does — through the very loop a game runs
    /// (<see cref="LineTranslation.AskModel"/>): up to three attempts, judged by the mod's own
    /// rules, timed from end to end.
    ///
    /// This is the number a player actually experiences — the delay between a line appearing in
    /// its original language and being replaced. One request never was that number: a line the mod
    /// refuses costs a second and a third, and when it still refuses, the line is simply left
    /// alone. Both endings are timed here, because waiting four seconds for nothing is exactly the
    /// case someone choosing a model needs to see.
    ///
    /// ⚠ This had its own copy of the loop until 2026-09-23, and it had drifted: it cleaned an
    /// answer before judging it where the game judged it raw, and scored an answer carrying the
    /// skip marker AND a translation as a correct refusal where the game throws it away. One loop
    /// now, in the socle — so what is scored here is what a game does.
    ///
    /// ⚠ The fixtures are written as a game keys a line — markup and line breaks as they are,
    /// numbers and inserted text already slots — and the instructions are the game's builder, fed
    /// by the loop itself. Nothing about what is sent is decided here (2026-09-26: a precomputed
    /// prompt and pre-tokenised fixtures had kept the bench on rules the game no longer applied).
    /// </summary>
    private async Task<ModAttempt> TranslateLikeTheModAsync(string baseUrl, string model,
                                                            Func<Prompts.Markers, TextType, string> instructions,
                                                            string source, CancellationToken ct,
                                                            string? apiKey)
    {
        var job = new ModelJob
        {
            Instructions = instructions,
            // The mod's defaults: deterministic, and a little warmth for the last-resort attempt
            // (ai_temperature / ai_temperature_repair). No seed — the bench has no config to read.
            Temperature = 0.0,
            RepairTemperature = 0.3,
            Attempts = Placeholders.MaxAttempts,
        };

        var stopwatch = Stopwatch.StartNew();

        // Off the caller's thread: the loop is synchronous, as it is in a game's worker, and its
        // requests wait on the network.
        var answer = await Task.Run(() => LineTranslation.AskModel(source, job, Chat(baseUrl, model, apiKey, ct)), ct)
            .ConfigureAwait(false);

        stopwatch.Stop();

        return answer.Outcome switch
        {
            LineOutcome.Translated => new ModAttempt(answer.Text, answer.Requests, stopwatch.Elapsed, true,
                                                     answer.Repaired, answer.NeededCleaning),
            // Asked to skip this line, and did: nothing to validate.
            LineOutcome.Declined => new ModAttempt(answer.Text, answer.Requests, stopwatch.Elapsed, true,
                                                   false, answer.NeededCleaning),
            // Three attempts, still refused — or an answer a game throws away. In a game this line
            // stays in its original language for the session. The time was spent all the same.
            LineOutcome.Refused or LineOutcome.Unusable => new ModAttempt(answer.Said, answer.Requests, stopwatch.Elapsed,
                                                                          false, false, answer.NeededCleaning),
            // A refused request is not a refused translation: the mod gives up here too rather
            // than burning its retries on a server problem.
            _ => new ModAttempt(null, answer.Requests, stopwatch.Elapsed, false, false, answer.NeededCleaning),
        };
    }

    /// <summary>
    /// The socle's <see cref="ChatSend"/> over this probe's negotiation — what
    /// <see cref="LineTranslation.AskModel"/> sends through, on the bench and when answering the
    /// browser editor.
    ///
    /// ⚠ Synchronous on purpose, like the loop that calls it: run it off the UI thread
    /// (<c>Task.Run</c>). A cancellation is thrown, not reported as "no answer" — see
    /// <see cref="SendAsync"/>.
    /// </summary>
    /// <param name="apiKey">Sent as a bearer token when the server needs one — a cloud provider.</param>
    /// <param name="heard">Told what the wait is, as it goes: the model asked, then how much of its answer has come.</param>
    /// <param name="effort">The reasoning level asked for the first request: « none » for the bench and the editor, the person's own choice for a pass (null: the model's own).</param>
    public ChatSend Chat(string baseUrl, string model, string? apiKey, CancellationToken ct, string? effort = "none", Action<string>? heard = null) =>
        (messages, temperature, maxTokens, seed) =>
        {
            var wire = messages.Select(m => new { role = m.Role, content = m.Content }).ToArray();
            return AskAgainOnceAsync(() => SendAsync(baseUrl, model, wire, temperature, maxTokens, effort, ct, seed, apiKey, heard: heard), heard, ct)
                .GetAwaiter().GetResult();
        };

    /// <summary>Reasoning budgets to try, best first — the same ladder the mod walks.</summary>
    private static readonly string?[] ReasoningEffortLadder = { "none", "low", null };

    public async Task<AiTrial> TryTranslateAsync(string baseUrl, string model,
                                                 CancellationToken ct = default, string? apiKey = null)
    {
        // Walk the ladder until the server accepts one: a rejected parameter is answered with an
        // error, not with a translation, and giving up on the first rung would report a perfectly
        // good model as broken.
        AiTrial? last = null;

        foreach (var effort in ReasoningEffortLadder)
        {
            var attempt = await TryOnceAsync(baseUrl, model, effort, ct, apiKey).ConfigureAwait(false);
            if (attempt.Succeeded) return attempt;
            last = attempt;
        }

        return last!;
    }

    /// <summary>
    /// The second pass: asks a model to mark one translation out of ten. Bench only.
    ///
    /// Returns null when there is no mark to report — the server said nothing, or the answer was
    /// not a single number. ⚠ **Never a default.** A mark nobody produced would land mid-range,
    /// which is exactly where a genuinely bad one would have shown; an empty cell says "this model
    /// would not answer the question", and that is itself a result.
    ///
    /// ⚠ The markers are described to the judge and then declared out of scope: unexplained, it
    /// reads [!v*0] on both sides, takes it for gibberish, and marks a correct translation down.
    /// Judged, it would measure a second time what every case already checks mechanically — and
    /// let a structural fault sink a mark that is supposed to be about language.
    ///
    /// See <see cref="ModelTestResult.SelfAssessment"/> for how far the number may be trusted.
    /// </summary>
    public async Task<int?> RateAsync(string baseUrl, string judgeModel,
                                      string sourceLanguage, string targetLanguage,
                                      string source, string translation, CancellationToken ct,
                                      string? apiKey = null)
    {
        // Read off the text by the socle, as for a translation — never by a copy of its rule.
        var markers = LineTranslation.MarkersOf(source);

        // ⚠ Nothing to judge, so nothing is asked. A line made only of markers — the shape behind
        // every coloured counter in a HUD — leaves the judge two identical strings it has just
        // been told to ignore, and it answers 0 for want of anything to say. That zero would sit
        // in the column looking like a verdict on a translation that was in fact perfect.
        var bare = System.Text.RegularExpressions.Regex.Replace(
            source, @"\[!(nl|t\*\d+|v\*\d+|STR\*\d+)\]", "");

        if (!bare.Any(char.IsLetter)) return null;

        var systemPrompt = Prompts.ForRating(sourceLanguage, targetLanguage, markers);

        // Labelled, because the judge is handed two texts and has to know which is which. The
        // labels are in English like the rest of the instructions.
        var userContent = $"SOURCE:\n{source}\n\nTRANSLATION:\n{translation}";

        var answer = await AskAsync(baseUrl, judgeModel, systemPrompt, userContent, ct, apiKey)
            .ConfigureAwait(false);

        return Answers.ReadRating(answer);
    }

    /// <summary>
    /// Sends one instruction and returns the answer, walking the reasoning ladder like the mod.
    /// </summary>
    public async Task<string?> AskAsync(string baseUrl, string model, string systemPrompt,
                                        string? userContent = null, CancellationToken ct = default,
                                        string? apiKey = null)
    {
        foreach (var effort in ReasoningEffortLadder)
        {
            var answer = await AskOnceAsync(baseUrl, model, systemPrompt, userContent, effort, ct, apiKey)
                .ConfigureAwait(false);
            if (answer is not null) return answer;
        }
        return null;
    }

    /// <summary>
    /// One request, one answer, or null when the server refused it. The single place a chat
    /// request is built: the timing wrapper and the test suite both go through here, so they
    /// cannot drift into asking the model two different things.
    /// </summary>
    private async Task<string?> AskOnceAsync(string baseUrl, string model, string systemPrompt,
                                             string? userContent, string? effort,
                                             CancellationToken ct, string? apiKey, string? schema = null, Action<string>? heard = null, double? temperature = null, int? seed = null)
    {
        // Two messages, split exactly as the mod splits them: the rules go in the system turn
        // and only the text to translate goes in the user turn.
        //
        // Piling everything into one user message was the first shape here, and it changed the
        // answers: rules delivered as user content read as text to work on, and some models
        // dutifully repeated them before translating. Testing a model on a request the mod never
        // sends measures a situation that will never happen.
        var messages = userContent is null
            ? new[] { new { role = "user", content = systemPrompt } }
            : new[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = userContent },
            };

        // The mod's own formula: twice the source length, never below 200. A first attempt here
        // capped it at 32 and every reasoning model came back blank — the budget was spent before
        // a single word of the answer.
        //
        // 🔴 NONE for a question with a schema. The prototype never capped these questions (measured over a month on real models: no `num_predict`), and the cap above is a rule for a
        // TRANSLATION, whose answer is as long as its question. A model that reasons spends its answer thinking first: on a question of 868 characters it was given 1 736 tokens, used them
        // all on its reasoning and wrote nothing (`finish_reason: length`, an empty content). The grammar ends the object; the person can Stop; the server's own limit is the only one.
        int? maxTokens = schema is null ? Math.Max(200, (userContent ?? systemPrompt).Length * 2) : null;

        // The temperature of a question with a schema is the prototype's (`Ai.cs:90`, 0.2, the one every recorded answer was measured at); a line to translate keeps the mod's and the Model test's 0.
        // A caller asking for another draw of an answer that failed gives its own (AskStructuredAsync, the repair).
        double drawn = temperature ?? (schema is null ? 0.0 : StructuredTemperature);
        return await AskAgainOnceAsync(() => SendAsync(baseUrl, model, messages, drawn, maxTokens, effort, ct, seed, apiKey: apiKey, schema: schema, heard: heard), heard, ct)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// A request that DIED on the way — nothing answered at the address, or the stream closed before its end — is asked once more, as the prototype did (`Ai.cs:144-177`: one more try on a dropped
    /// connection or a runner that stopped). The stream gives the signal at once, so nothing is watched by a clock. The second failure is the answer: it stops the pass when the server is not there,
    /// and leaves the question without an answer when only the answer was cut.
    /// </summary>
    private async Task<string?> AskAgainOnceAsync(Func<Task<string?>> send, Action<string>? heard, CancellationToken ct)
    {
        var answer = await send().ConfigureAwait(false);
        if (answer is null && LastFailure is { Kind: AiFailureKind.Unreachable or AiFailureKind.Cut } died && !ct.IsCancellationRequested)
        {
            Journal.Event("AiServerProbe.AskedAgain", died.Account);
            heard?.Invoke("Asking again (2 of 2)…");
            answer = await send().ConfigureAwait(false);
        }

        return answer;
    }

    /// <summary>The temperature the prototype asked every question of the smart chain at (`prototypes/recipe-probe/Ai.cs:90`).</summary>
    public const double StructuredTemperature = 0.2;

    /// <summary>What a structured question came back with: the reply, or why there is none.</summary>
    /// <param name="Reply">The model's reply, as it came (a JSON text when the server honoured the schema).</param>
    /// <param name="Failure">Null when there is a reply; otherwise what went wrong, as a fact (<see cref="AiFailure"/>).</param>
    /// <param name="PromptTokens">What the server counted for the prompt (<c>usage.prompt_tokens</c>), or null when it did not say or said zero: a fact of this model, read to size the next prompts.</param>
    public sealed record StructuredReply(string? Reply, AiFailure? Failure, int? PromptTokens = null)
    {
        /// <summary>The failure as the sentence a person reads, or null.</summary>
        public string? Refusal => Failure?.Sentence;
    }

    /// <summary>The prompt tokens the server counted for the last request that came back with a reply; null when it did not say.</summary>
    public int? LastPromptTokens { get; private set; }

    /// <summary>
    /// Why the last request got no answer, as a fact (<see cref="AiFailure"/>): the server is not there, it said no to the request, it answered with an error, it cut the answer off, it sent
    /// something that is not an answer. Null when the last request came back with one.
    /// </summary>
    public AiFailure? LastFailure { get; private set; }

    /// <summary>
    /// One question of the smart's chain, as its step puts it: the instruction in the system turn, the question in the user turn, the
    /// answer's shape asked of the server as a JSON schema, the reasoning level the caller chose (null: the model's own).
    ///
    /// 🔴 The server's refusal of the schema is SAID, never covered: a server that does not take a response schema would answer in free
    /// text, and a reply that only looks like the shape asked for would be read as a model that holds the action.
    /// </summary>
    public async Task<StructuredReply> AskStructuredAsync(string baseUrl, string model, string instruction, string question, string schema,
                                                          string? effort, CancellationToken ct = default, string? apiKey = null, Action<string>? heard = null,
                                                          double? temperature = null, int? seed = null)
    {
        LastFailure = null;
        LastPromptTokens = null;
        var reply = await AskOnceAsync(baseUrl, model, instruction, question, effort, ct, apiKey, schema, heard, temperature, seed).ConfigureAwait(false);
        // 🔴 An empty reply is no answer: nothing of it may reach a ledger, where it would be read again at every resume
        if (reply is not null && Spaces.IsBlank(reply)) { LastFailure = new AiFailure(AiFailureKind.Empty, Sanitize.Url(baseUrl), model, FinishReason: LastFinishReason, ReasoningCharacters: LastReasoningCharacters); reply = null; }
        return reply is not null ? new StructuredReply(reply, null, LastPromptTokens)
            : new StructuredReply(null, LastFailure ?? throw new InvalidOperationException("a request with no answer must say why"));
    }

    /// <summary>
    /// One request with the turns exactly as given, so the corrective retry can send an assistant
    /// turn carrying the failed answer — which is what the mod does, and what no system+user
    /// helper can express.
    /// </summary>
    /// <summary>
    /// What this provider+model turned out to accept. Shared with the mod — see
    /// UnityGameTranslator.Common.Negotiation.
    ///
    /// ⚠ Without it, this sent one fixed request shape and gave up on refusal. A provider that
    /// will not take that shape — the wrong token field, a temperature it refuses, a reasoning
    /// parameter it does not know — made every model here score zero, for a reason that was never
    /// about the models. The mod would have adapted and translated the same lines.
    /// </summary>
    private readonly Negotiation _negotiation = new();

    private async Task<string?> SendAsync(string baseUrl, string model, object messages,
                                          double temperature, int? maxTokens, string? effort,
                                          CancellationToken ct, int? seed = null, string? apiKey = null,
                                          string? schema = null, Action<string>? heard = null, bool loading = false)
    {
        _negotiation.ForgetIfChanged($"{baseUrl}|{model}");
        LastFailure = null;
        LastFinishReason = null;
        LastReasoningCharacters = 0;
        string address = Sanitize.Url(baseUrl);

        for (var attempt = 0; attempt < Negotiation.MaxAttempts; attempt++)
        {
            // The shape the negotiation currently believes in, written in our own JSON. Deciding
            // is shared; serialising is not, and that is the whole seam.
            var fields = new Dictionary<string, object?>
            {
                ["model"] = model,
                ["messages"] = messages,
                // ⚠ ALWAYS a stream, and no limit on how long it takes: a model that loads, reads a long question and thinks takes the time it takes, and the only signal that it is
                // still working is what it sends. The mod asks for the whole answer at once (5 minutes, `timeout_ms`): the QUESTION and the checks of the answer are the same, the transport is
                // not (analyse/smart-suivi-manager.md, « la passe coupée à 120 s »).
                ["stream"] = true,
            };
            if (maxTokens is { } budget) fields[_negotiation.TokenField] = budget;

            if (_negotiation.SendTemperature) fields["temperature"] = temperature;

            // What the server counted for the prompt comes in the last fragment only when asked for (`usage.prompt_tokens`: how a question is cut for the next ones). A server that does
            // not know the option says so and the negotiation gives it up (Negotiation.SendStreamUsage): the question goes again without it, and no count is observed.
            if (_negotiation.SendStreamUsage) fields["stream_options"] = new Dictionary<string, object?> { ["include_usage"] = true };

            // Sent only when a caller asked for a different draw of an answer it already has — a
            // retranslation. Several servers take the field and ignore it, which is why the
            // variation rests on the temperature and the seed is a bonus (Negotiation.SendSeed).
            if (seed is not null && _negotiation.SendSeed) fields["seed"] = seed.Value;

            // ⚠ The caller picks the rung on the first go — the probe does, to see how a model
            // behaves when asked to reason. After a refusal the negotiation decides instead:
            // sending the caller's choice again would collect the same refusal five times.
            var rung = attempt == 0 ? effort : _negotiation.ReasoningEffort;
            if (rung is not null) fields["reasoning_effort"] = rung;

            // The answer's shape, asked of the server (a smart action's reply is one closed object). The same field for every provider that
            // follows the OpenAI chat surface; one that does not will say so and the caller says it too (LastFailure).
            if (schema is not null)
                fields["response_format"] = new Dictionary<string, object?>
                {
                    ["type"] = "json_schema",
                    ["json_schema"] = new Dictionary<string, object?> { ["name"] = "answer", ["strict"] = true, ["schema"] = JsonSerializer.Deserialize<JsonElement>(schema) },
                };

            var payload = JsonSerializer.Serialize(fields);

            // 🔴 A connection can go dead with neither end saying so (seen: the answer written by the server, nothing of it reaching us, both sides waiting for eight hours). While this
            // question is silent it is watched (SilentQuestion): the watch ends the exchange through `exchange`, never through the caller's `ct`, so a stop stays a stop.
            using var exchange = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var silence = new SilentQuestion();
            Task watching = WatchSilenceAsync(silence, baseUrl, fields, apiKey, exchange, address, model, withoutReasoning: rung == "none", loading, heard);
            try
            {
                heard?.Invoke(loading ? $"Loading the model {model}…" : $"Waiting for the model {model}…");
                using var content = new StringContent(payload, Encoding.UTF8, "application/json");
                using var client = _chatClients();
                using var request = new HttpRequestMessage(HttpMethod.Post, Endpoints.Chat(baseUrl)) { Content = content };

                // The same header the mod sends. Local servers take none; a cloud provider refuses
                // without it.
                if (!string.IsNullOrEmpty(apiKey))
                    request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);

                // The headers are enough: the answer is read as it comes, a fragment at a time
                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, exchange.Token).ConfigureAwait(false);
                silence.Sign();

                if (response.IsSuccessStatusCode) return await ReadAnswerAsync(response, address, model, apiKey, heard, exchange.Token, silence).ConfigureAwait(false);

                int status = (int)response.StatusCode;
                string error = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                string said = SaidIn(error);
                if (!Negotiation.IsAboutOurRequest(status))
                {
                    LastFailure = status is 401 or 403
                        ? new AiFailure(AiFailureKind.NotAccepted, address, model, said, status, Body: Without(error, apiKey))
                        : new AiFailure(AiFailureKind.Answered, address, model, said, status, Body: Without(error, apiKey));
                    return null;
                }

                LastFailure = new AiFailure(AiFailureKind.Refused, address, model, said, status, Body: Without(error, apiKey));
                // ⚠ A refusal of the SHAPE of the answer is the socle's to name (Negotiation.Concede): nothing is given up and nothing is
                // remembered, so the caller says the server does not take the schema (LastFailure) and the next question asks again.
                var concession = _negotiation.Concede(error, schema is not null, out _);
                if (concession != Concession.Made) return null;
            }
            // 🔴 An abandoned request is not a server that went quiet, and this catch used to
            // swallow both. Reported as "no answer", a cancellation let the suite carry calmly on
            // to the next case and mark all of them failed — the opposite of stopping.
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            // The watch ended it (its proof is in the journal: AiServerProbe.SilentQuestionEnded). An answer that will never come: cut, asked again once like any other.
            catch (OperationCanceledException ended) when (silence.Dead)
            {
                Journal.Note("AiServerProbe.SilentQuestion", $"{address} {model}: the exchange was ended by its watch ({ended.GetType().Name})");
                LastFailure = new AiFailure(AiFailureKind.Cut, address, model, Characters: 0);
                return null;
            }
            // Before any answer: nothing is there to talk to (refused, no such host, a connection that never opened)
            catch (HttpRequestException ex)
            {
                Faults.Say("AiServerProbe.Ask", ex, address);
                LastFailure = new AiFailure(AiFailureKind.Unreachable, address, model);
                return null;
            }
            catch (Exception ex) when (Reading.RequestFailed(ex, ct))
            {
                // What the server or the network actually did is kept here, where a report on a translation that never came can find it.
                Faults.Say("AiServerProbe.Ask", ex, address);
                LastFailure = new AiFailure(AiFailureKind.Unreadable, address, model);
                return null;
            }
            finally
            {
                // the exchange is over, however it ended: the watch has nothing left to look at
                silence.Over();
                await watching.ConfigureAwait(false);
            }
        }

        return null;
    }

    /// <summary>How often a silent question is looked at: the prototype's (`prototypes/recipe-probe/Ai.cs:166`, where the look was at the server's list of loaded models). A look, not a limit on the answer.</summary>
    public TimeSpan SilenceLook { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// ONE QUESTION WHILE IT SAYS NOTHING. Every sign of life of its exchange is counted (the headers, each fragment of the stream); the watch reads the count, and is told when the
    /// exchange is over.
    /// </summary>
    private sealed class SilentQuestion
    {
        private long _signs;
        private readonly TaskCompletionSource _over = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly System.Diagnostics.Stopwatch _sinceSign = System.Diagnostics.Stopwatch.StartNew();

        public long Signs => Interlocked.Read(ref _signs);
        public void Sign() { Interlocked.Increment(ref _signs); lock (_sinceSign) _sinceSign.Restart(); }

        /// <summary>How long the exchange has said nothing.</summary>
        public TimeSpan Silent { get { lock (_sinceSign) return _sinceSign.Elapsed; } }
        public Task Ended => _over.Task;
        public void Over() => _over.TrySetResult();

        /// <summary>Set by the watch, before it ends the exchange: the question was answered elsewhere while this exchange stayed silent.</summary>
        public volatile bool Dead;
    }

    /// <summary>What a server says of its own work, asked while a question of ours is silent.</summary>
    public enum ServerWork
    {
        /// <summary>It does not say, or what it says cannot be read: nothing is concluded, and it is not asked again for this question.</summary>
        Unknown,
        /// <summary>It says it has nothing in progress and nothing waiting: a question of ours it has been silent on will never be answered.</summary>
        Nothing,
        /// <summary>It says something is in progress or waiting: ours may be it. Nothing is concluded.</summary>
        Busy,
        /// <summary>It says it holds this model in its own memory, and nothing of what it does with it.</summary>
        HoldsTheModel,
    }

    /// <summary>
    /// WHAT A SERVER SAYS OF ITS WORK — per server, since none of this is in the OpenAI-compatible surface they otherwise share (the same family as the socle's
    /// <see cref="ModelMemory"/>). Read against each server's own documentation (2026-11-19):
    ///
    /// | server | route | what it says |
    /// |---|---|---|
    /// | vLLM | GET /metrics (always there) | `vllm:num_requests_running` and `vllm:num_requests_waiting`: the requests it runs and holds, by model |
    /// | llama.cpp llama-server | GET /metrics (with `--metrics`) | `llamacpp:requests_processing` and `llamacpp:requests_deferred` |
    /// | llama.cpp llama-server | GET /slots (there unless `--no-slots`) | each slot's `is_processing` |
    /// | Ollama | GET /api/ps | the models in its memory, with their size: not what it does with them |
    /// | LM Studio | GET /api/v0/models | each model's `state` (« loaded »): not what it does with it |
    ///
    /// ⚠ No server says which one it is, so each route is tried in this order until one is understood; a route a server does not know answers « not found » at once. Only a server on this
    /// machine or network is ever asked (<see cref="Endpoints.IsOnYourOwnNetwork"/>): a provider elsewhere, or a relay to one, is asked nothing.
    /// </summary>
    public async Task<ServerWork> WorkOfAsync(string baseUrl, string model, string? apiKey = null, CancellationToken ct = default)
    {
        if (!Endpoints.IsOnYourOwnNetwork(baseUrl)) return ServerWork.Unknown;
        string root = Endpoints.RootOf(baseUrl);

        if (await SaysAsync(root + "/metrics", apiKey, ct).ConfigureAwait(false) is { } metrics)
        {
            if (GaugesOf(metrics, "vllm:num_requests_running", "vllm:num_requests_waiting") is { } held) return held > 0 ? ServerWork.Busy : ServerWork.Nothing;
            if (GaugesOf(metrics, "llamacpp:requests_processing", "llamacpp:requests_deferred") is { } processed) return processed > 0 ? ServerWork.Busy : ServerWork.Nothing;
        }

        if (await SaysAsync(root + "/slots", apiKey, ct).ConfigureAwait(false) is { } slots && SlotsBusy(slots) is { } busy) return busy ? ServerWork.Busy : ServerWork.Nothing;
        if (await PlacementAsync(baseUrl, model, ct).ConfigureAwait(false) is not null) return ServerWork.HoldsTheModel;
        if (await SaysAsync(root + "/api/v0/models", apiKey, ct).ConfigureAwait(false) is { } listed && SaysLoaded(listed, model)) return ServerWork.HoldsTheModel;
        return ServerWork.Unknown;
    }

    /// <summary>The body a route of the server answers with a success status, or null: the route is not this server's, or the server is not there.</summary>
    private async Task<string?> SaysAsync(string url, string? apiKey, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (!string.IsNullOrEmpty(apiKey)) request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);
            using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
            return response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false) : null;
        }
        catch (Exception ex) when (Reading.RequestFailed(ex, ct))
        {
            // asked of every kind of server: one that is not there for this route is the expected answer of most
            Journal.Note("AiServerProbe.Says", $"{Sanitize.Url(url)}: {ex.GetType().Name}");
            return null;
        }
    }

    /// <summary>The sum of the named gauges of a Prometheus text (every label of each), or null when the text holds none of them: it is another server's.</summary>
    public static double? GaugesOf(string metrics, params string[] names)
    {
        double sum = 0;
        bool any = false;
        foreach (string raw in metrics.Split('\n'))
        {
            string line = raw.TrimSpaces();
            if (line.Length == 0 || line[0] == '#') continue;
            foreach (string name in names)
            {
                // `name{labels} value` or `name value`: the name ends at the brace or the space, never in the middle of a longer name
                if (!line.StartsWith(name, StringComparison.Ordinal) || line.Length == name.Length || (line[name.Length] != '{' && line[name.Length] != ' ')) continue;
                int at = line.LastIndexOf(' ');
                if (at < 0 || !double.TryParse(line.AsSpan(at + 1), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double value)) continue;
                sum += value;
                any = true;
            }
        }

        return any ? sum : null;
    }

    /// <summary>Whether any slot of a llama-server is at work, or null when the text is not its list of slots.</summary>
    public static bool? SlotsBusy(string slots)
    {
        if (!slots.TrimSpacesStart().StartsWith("[", StringComparison.Ordinal)) return null;
        try
        {
            using var document = JsonDocument.Parse(slots);
            bool any = false, busy = false;
            foreach (var slot in document.RootElement.EnumerateArray())
            {
                if (slot.ValueKind != JsonValueKind.Object || !slot.TryGetProperty("is_processing", out var processing) || processing.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return null;
                any = true;
                busy |= processing.GetBoolean();
            }

            return any ? busy : null;
        }
        catch (JsonException ex)
        {
            Faults.Say("AiServerProbe.SlotsBusy", ex);
            return null;
        }
    }

    /// <summary>Whether LM Studio's list of models says this one is loaded.</summary>
    public static bool SaysLoaded(string listed, string model)
    {
        if (!listed.TrimSpacesStart().StartsWith("{", StringComparison.Ordinal)) return false;
        try
        {
            using var document = JsonDocument.Parse(listed);
            if (!document.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array) return false;
            foreach (var entry in data.EnumerateArray())
                if (entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String && id.GetString() == model
                    && entry.TryGetProperty("state", out var state) && state.ValueKind == JsonValueKind.String && state.GetString() == "loaded")
                    return true;
            return false;
        }
        catch (JsonException ex)
        {
            Faults.Say("AiServerProbe.SaysLoaded", ex);
            return false;
        }
    }

    /// <summary>
    /// THE WATCH OF A SILENT QUESTION. At each look (<see cref="SilenceLook"/>) that passed with no sign of life, three things, the first for every server and every question:
    ///
    /// 1. the person is told how long nothing has come (Stop is theirs);
    /// 2. the server is asked what it says of its own work (<see cref="WorkOfAsync"/>). One that says it has NOTHING in progress and nothing waiting will never answer a question it has
    ///    been silent on: the exchange is ended and the caller asks again once (<see cref="AskAgainOnceAsync"/>). One that says it is busy is left alone, however long;
    /// 3. a server that only says it holds the model in its own memory is asked the SAME question for one token, on a connection of its own — only for a question asked without
    ///    reasoning (one the model reasons on may be silent for as long as it thinks, where a server keeps the reasoning to itself). A server still reading the first makes the second
    ///    wait its turn, or sends the first's fragments meanwhile: nothing is ended. A second that comes back while the first has still said nothing proves the first is dead.
    ///
    /// 🔴 A second question is never asked of a server that does not say, itself, that the model is in its memory: behind any other address there may be a relay to a provider that bills
    /// each question, or several machines, where one answering proves nothing about the other. There, the system watches the connection (the keep-alive of <see cref="Net.Http"/>) and
    /// the person reads the silence on the screen.
    /// </summary>
    private async Task WatchSilenceAsync(SilentQuestion question, string baseUrl, Dictionary<string, object?> fields, string? apiKey, CancellationTokenSource exchange, string address, string model,
                                         bool withoutReasoning, bool loading, Action<string>? heard)
    {
        bool askTheServer = !loading;
        while (true)
        {
            long before = question.Signs;
            if (await Task.WhenAny(question.Ended, Task.Delay(SilenceLook)).ConfigureAwait(false) == question.Ended) return;
            if (question.Signs != before) continue;

            heard?.Invoke($"{(loading ? "Loading" : "Waiting for")} the model {model}… No sign from the server for {SilenceSaid(question.Silent)}.");
            if (!askTheServer) continue;

            var work = await WorkOfAsync(baseUrl, model, apiKey).ConfigureAwait(false);
            if (question.Ended.IsCompleted) return;
            if (work == ServerWork.Unknown) { askTheServer = false; continue; }
            if (work == ServerWork.Busy || question.Signs != before) continue;

            string proof = "the server says it has nothing in progress and nothing waiting";
            if (work == ServerWork.HoldsTheModel)
            {
                if (!withoutReasoning) continue;
                bool answeredElsewhere = await AnswersOneTokenAsync(question, baseUrl, fields, apiKey, address).ConfigureAwait(false);
                if (question.Ended.IsCompleted) return;
                if (!answeredElsewhere || question.Signs != before) continue;
                proof = "the same question, asked for one token on another connection, was answered";
            }

            Journal.Event("AiServerProbe.SilentQuestionEnded", $"server={address} model={model} silent={SilenceSaid(question.Silent)} | {proof} while this one had said nothing: the exchange is ended and asked again");
            question.Dead = true;
            exchange.Cancel();
            return;
        }
    }

    /// <summary>A silence as the screen says it: whole seconds under a minute, whole minutes from there.</summary>
    public static string SilenceSaid(TimeSpan silent) =>
        silent.TotalSeconds < 60 ? $"{(int)silent.TotalSeconds} s" : $"{(int)silent.TotalMinutes} min";

    /// <summary>The question of an exchange, asked again for ONE token and whole (no stream) on a connection of its own: true when the server answered it with a success status.</summary>
    private async Task<bool> AnswersOneTokenAsync(SilentQuestion question, string baseUrl, Dictionary<string, object?> fields, string? apiKey, string address)
    {
        var one = new Dictionary<string, object?>(fields) { ["stream"] = false, [_negotiation.TokenField] = 1 };
        one.Remove("stream_options");
        using var stop = new CancellationTokenSource();
        try
        {
            using var content = new StringContent(JsonSerializer.Serialize(one), Encoding.UTF8, "application/json");
            using var client = _chatClients();
            using var request = new HttpRequestMessage(HttpMethod.Post, Endpoints.Chat(baseUrl)) { Content = content };
            if (!string.IsNullOrEmpty(apiKey)) request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);
            var sending = client.SendAsync(request, HttpCompletionOption.ResponseContentRead, stop.Token);
            // the exchange it watches ended first: its answer is no longer needed
            if (await Task.WhenAny(sending, question.Ended).ConfigureAwait(false) != sending) { stop.Cancel(); return false; }
            using var response = await sending.ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (Reading.RequestFailed(ex, stop.Token) || ex is HttpRequestException)
        {
            // the server is not there for this second question either: nothing is proved about the first
            Faults.Say("AiServerProbe.AnswersOneToken", ex, address);
            return false;
        }
    }

    /// <summary>
    /// What a successful answer says, read as it arrives. A server that streams sends `data:` lines, each a fragment (the words, or the thinking before them: either one is the sign that it
    /// is working); one that sends the whole answer at once is read as it always was. The failure of an answer that began and did not end is <see cref="AiFailureKind.Cut"/>.
    /// </summary>
    private async Task<string?> ReadAnswerAsync(HttpResponseMessage response, string address, string model, string? apiKey, Action<string>? heard, CancellationToken ct, SilentQuestion? silence = null)
    {
        if (response.Content.Headers.ContentType?.MediaType != "text/event-stream")
        {
            string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            // 🔴 Nothing at all under a status that says yes: the server went away before the first character (its engine died on the question before, seen with a server short of
            // memory). An answer that never began, not « something that is not a chat answer »: the address is right, and nothing here is for a person to correct.
            if (Spaces.IsBlank(body)) { LastFailure = new AiFailure(AiFailureKind.Cut, address, model, Characters: 0); return null; }
            LastPromptTokens = ReadPromptTokens(body);
            var whole = ReadFirstChoice(body);
            LastFinishReason = FinishReasonOf(body);
            LastReasoningCharacters = ReasoningLengthOf(body);
            if (whole is null) LastFailure = new AiFailure(AiFailureKind.Unreadable, address, model, Body: Without(body, apiKey));
            else if (LastFinishReason == "length") { LastFailure = new AiFailure(AiFailureKind.Truncated, address, model, Characters: whole.Length, FinishReason: LastFinishReason, ReasoningCharacters: LastReasoningCharacters); return null; }
            return whole;
        }

        var text = new StringBuilder();
        int received = 0, written = 0, reasoned = 0;
        bool ended = false, byLength = false;
        string? finishedBy = null;
        LastReasoningCharacters = 0;
        try
        {
            using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            string? line;
            while ((line = await reader.ReadLineAsync(ct).ConfigureAwait(false)) is not null)
            {
                silence?.Sign();
                // `event:` and `:` comment lines carry nothing of the answer
                if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
                string data = line.Substring(5).Trim();
                if (data.Length == 0) continue;
                if (data == "[DONE]") { ended = true; break; }

                using var chunk = JsonDocument.Parse(data);
                var root = chunk.RootElement;
                if (root.TryGetProperty("error", out var error))
                {
                    LastFailure = new AiFailure(AiFailureKind.Refused, address, model, SaidIn(root.GetRawText()), Body: Without(root.GetRawText(), apiKey));
                    return null;
                }

                if (PromptTokensOf(root) is { } tokens) LastPromptTokens = tokens;
                if (!root.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0) continue;
                var choice = choices[0];
                if (choice.TryGetProperty("delta", out var delta) && delta.ValueKind == JsonValueKind.Object)
                {
                    if (delta.TryGetProperty("content", out var words) && words.ValueKind == JsonValueKind.String)
                    {
                        string piece = words.GetString() ?? "";
                        text.Append(piece);
                        received += piece.Length;
                        written += piece.Length;
                    }

                    foreach (var thinking in new[] { "reasoning_content", "reasoning" })
                        if (delta.TryGetProperty(thinking, out var thought) && thought.ValueKind == JsonValueKind.String) { int n = thought.GetString()?.Length ?? 0; received += n; reasoned += n; LastReasoningCharacters = reasoned; }
                }

                if (choice.TryGetProperty("finish_reason", out var finish) && finish.ValueKind == JsonValueKind.String) { ended = true; finishedBy = finish.GetString(); LastFinishReason = finishedBy; byLength |= finishedBy == "length"; }
                heard?.Invoke($"{model}: {received:N0} characters received");
            }
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException or ObjectDisposedException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            Faults.Say("AiServerProbe.Read", ex, address);
            LastFailure = new AiFailure(AiFailureKind.Cut, address, model, Characters: received);
            return null;
        }
        catch (JsonException ex)
        {
            Faults.Say("AiServerProbe.Read", ex, address);
            LastFailure = new AiFailure(AiFailureKind.Unreadable, address, model);
            return null;
        }

        // the stream closed with neither its last mark nor a reason to stop: the server went away in the middle of the answer
        if (!ended)
        {
            LastFailure = new AiFailure(AiFailureKind.Cut, address, model, Characters: received);
            return null;
        }

        // 🔴 a reply that stopped at the length limit is the beginning of an answer: never read as the whole of one
        if (byLength)
        {
            LastFailure = new AiFailure(AiFailureKind.Truncated, address, model, Characters: written, FinishReason: finishedBy, ReasoningCharacters: reasoned);
            return null;
        }

        return text.ToString().Trim();
    }

    /// <summary>Why the model stopped, as the first choice of a whole answer names it; null when it names nothing or the body is not JSON.</summary>
    private static string? FinishReasonOf(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array && choices.GetArrayLength() > 0
                   && choices[0].TryGetProperty("finish_reason", out var reason) && reason.ValueKind == JsonValueKind.String ? reason.GetString() : null;
        }
        catch (JsonException ex)
        {
            Faults.Say("AiServerProbe.FinishReasonOf", ex, body.Length > 200 ? body[..200] + "…" : body);
            return null;
        }
    }

    /// <summary>How much the model reasoned before (or instead of) answering, on the last request that reached the end of an answer, in characters; 0 when it said nothing of its reasoning.</summary>
    private int LastReasoningCharacters { get; set; }

    /// <summary>The length of the reasoning a whole (not streamed) answer carries, or 0.</summary>
    private static int ReasoningLengthOf(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (!document.RootElement.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0) return 0;
            if (!choices[0].TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object) return 0;
            foreach (var name in new[] { "reasoning_content", "reasoning" })
                if (message.TryGetProperty(name, out var thought) && thought.ValueKind == JsonValueKind.String) return thought.GetString()?.Length ?? 0;
            return 0;
        }
        catch (JsonException ex)
        {
            Faults.Say("AiServerProbe.ReasoningLengthOf", ex, body.Length > 200 ? body[..200] + "…" : body);
            return 0;
        }
    }

    /// <summary>Why the model stopped on the last request that reached the end of an answer (`stop`, `length`…); null when it did not say.</summary>
    private string? LastFinishReason { get; set; }

    /// <summary>A server's words with the key taken out, should the server repeat it back.</summary>
    private static string Without(string text, string? apiKey) => string.IsNullOrEmpty(apiKey) ? text : text.Replace(apiKey, "<key>", StringComparison.Ordinal);

    /// <summary>What a server said when it refused: the message of its error when it is a JSON error, else its words, cut short.</summary>
    private static string SaidIn(string body)
    {
        string said = body.Trim();
        if (!said.StartsWith('{')) return said.Length > 300 ? said.Substring(0, 300) : said;
        try
        {
            using var doc = JsonDocument.Parse(said);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("error", out var error))
            {
                if (error.ValueKind == JsonValueKind.String) said = error.GetString() ?? said;
                else if (error.ValueKind == JsonValueKind.Object && error.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.String) said = message.GetString() ?? said;
            }
            else if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("message", out var plain) && plain.ValueKind == JsonValueKind.String) said = plain.GetString() ?? said;
        }
        catch (JsonException ex)
        {
            // it looked like JSON and was not: its own words are the message, and what it was is kept
            Faults.Say("AiServerProbe.Said", ex, said.Length > 200 ? said[..200] + "…" : said);
        }

        return said.Length > 300 ? said.Substring(0, 300) : said;
    }

    /// <summary>
    /// Loads a model through the same door every question goes through: one token asked, as the mod does when it starts, so the loading is not counted in a question and the
    /// person sees it for what it is. Null when it went well; the failure otherwise.
    /// </summary>
    public async Task<AiFailure?> LoadModelAsync(string baseUrl, string model, string? effort, CancellationToken ct, string? apiKey = null, Action<string>? heard = null)
    {
        var messages = new[] { new { role = "user", content = "Hi" } };
        await SendAsync(baseUrl, model, messages, 0.0, 1, effort, ct, apiKey: apiKey, heard: heard, loading: true).ConfigureAwait(false);
        // 🔴 One token is the point, not an answer: a model that reasons uses it on its reasoning and is « cut at its length limit », or writes nothing. That model IS loaded and has generated; the same
        // outcome read as a failure left the pass believing it had to load the model again before every question (and let go of the others each time).
        var failure = LastFailure is { Kind: AiFailureKind.Truncated or AiFailureKind.Empty } ? null : LastFailure;
        if (failure is null) ManagerLoadedModels.Record(baseUrl, model);
        return failure;
    }

    private async Task<AiTrial> TryOnceAsync(string baseUrl, string model, string? effort,
                                             CancellationToken ct, string? apiKey)
    {
        // The rules the mod itself sends, in the same words, around a line carrying the
        // placeholders it actually uses. Testing with a bare sentence would measure a job the
        // model is never asked to do.
        const string rules = """
            === TRANSLATION RULES ===
            - Output the translation only, no explanation
            - Keep it concise for UI
            - Keep technical terms unchanged: API, URL, UUID, JSON, AI
            - IMPORTANT: Keep [!nl] placeholders exactly where they are, do not remove or move them
            - IMPORTANT: Keep [!v*0], [!v*1], etc. placeholders exactly as-is, do not modify them

            Now, translate this to French:
            """;

        const string line = "Press [!v*0] to save[!nl]Your API key is required";

        var stopwatch = Stopwatch.StartNew();

        try
        {
            // The request itself is built in exactly one place, so the timed path and the
            // instruction suite cannot drift into asking the model two different things.
            var text = await AskOnceAsync(baseUrl, model, rules, line, effort, ct, apiKey)
                .ConfigureAwait(false);
            stopwatch.Stop();

            if (text is null)
                return new AiTrial(false, null, stopwatch.Elapsed, "no answer");
            var share = await OnCardShareAsync(baseUrl, model, ct).ConfigureAwait(false);
            var vram = await VramBytesAsync(baseUrl, model, ct).ConfigureAwait(false);

            return new AiTrial(text is not null, text, stopwatch.Elapsed, null)
            {
                VramBytes = vram,
                OnCardShare = share,
                KeptPlaceholders = text is null ? null : KeepsPlaceholders(text),
                AnsweredWithTranslationOnly = text is null ? null : IsBareTranslation(text),
            };
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            return new AiTrial(false, null, stopwatch.Elapsed, ex.GetType().Name);
        }
    }

    /// <summary>
    /// Whether the model is actually resident in video memory.
    ///
    /// This is the question that separates "your machine is slow" from "your GPU is not being
    /// used at all" — the second is fixable and the first is not, and they feel identical. A
    /// known trap produces exactly this: a driver stack too old for the card makes Ollama find
    /// the GPU, stall, and quietly fall back to the processor.
    ///
    /// ⚠ Ollama-specific: /api/ps is not part of the OpenAI-compatible surface. Other servers
    /// return null here, and the caller must say "unknown" rather than "no".
    /// </summary>
    /// <summary>
    /// Whether the server already holds this model, whatever the split between card and processor.
    ///
    /// 🔴 Separate from <see cref="IsResidentOnGpuAsync"/> on purpose. One question is "will the
    /// next request pay to load it", the other is "where does it run", and answering the first
    /// with the second's 90% threshold called a model that was loaded and answering "not loaded" —
    /// so the report announced a cold first line that had in fact cost nothing.
    /// </summary>
    public async Task<bool?> IsLoadedAsync(string baseUrl, string model,
                                           CancellationToken ct = default)
    {
        var placement = await PlacementAsync(baseUrl, model, ct).ConfigureAwait(false);
        return placement is null ? null : placement.Value.Size > 0;
    }

    /// <summary>
    /// How much of the model is on the graphics card, from 0 to 1, or null when unknown.
    /// See <see cref="AiTrial.OnCardShare"/> for why this is not a yes or no.
    /// </summary>
    public async Task<double?> OnCardShareAsync(string baseUrl, string model,
                                                CancellationToken ct = default)
    {
        var placement = await PlacementAsync(baseUrl, model, ct).ConfigureAwait(false);
        if (placement is null || placement.Value.Size <= 0) return null;

        return (double)placement.Value.OnCard / placement.Value.Size;
    }

    public async Task<bool?> IsResidentOnGpuAsync(string baseUrl, string model,
                                                  CancellationToken ct = default)
    {
        try
        {
            var json = await _http.GetStringAsync(OllamaRoot(baseUrl) + "/api/ps", ct).ConfigureAwait(false);

            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("models", out var models)
                || models.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            foreach (var entry in models.EnumerateArray())
            {
                var name = entry.TryGetProperty("name", out var n) ? n.GetString() : null;
                if (name is null || !name.StartsWith(model, StringComparison.OrdinalIgnoreCase)) continue;

                var size = entry.TryGetProperty("size", out var s) ? s.GetInt64() : 0;
                var vram = entry.TryGetProperty("size_vram", out var v) ? v.GetInt64() : 0;

                // Partially offloaded counts as "not really on the GPU": the slowest part sets
                // the pace, and a mostly-CPU split feels like CPU.
                return size > 0 && vram >= size * 0.9;
            }

            return null;
        }
        catch (Exception ex) when (Reading.RequestFailed(ex, ct))
        {
            // /api/ps is Ollama's own: on any other server, not knowing is the expected answer.
            NoteOllamaOnly("/api/ps", baseUrl, ex);
            return null;
        }
    }

    /// <summary>
    /// A call to one of Ollama's own endpoints that did not answer — the ordinary result on any
    /// other server (which is why nothing depends on these calls), noted once per address and cause.
    /// </summary>
    private static void NoteOllamaOnly(string endpoint, string baseUrl, Exception ex) =>
        Journal.Note("AiServerProbe " + endpoint, $"{Sanitize.Url(baseUrl)}: {Connectivity.Summarize(ex)}");

    /// <summary>
    /// Every placeholder present, once each, in the order they were sent.
    ///
    /// Order matters as much as presence: a model that keeps both tokens but swaps them still
    /// puts the line break and the key in the wrong places on screen.
    /// </summary>
    private static bool KeepsPlaceholders(string answer)
    {
        string[] expected = { "[!v*0]", "[!nl]" };

        var position = -1;
        foreach (var token in expected)
        {
            var index = answer.IndexOf(token, StringComparison.Ordinal);
            if (index <= position) return false;                       // missing, or out of order
            if (answer.IndexOf(token, index + 1, StringComparison.Ordinal) >= 0) return false; // duplicated
            position = index;
        }
        return true;
    }

    /// <summary>
    /// The answer is the translation and nothing else. The mod displays what comes back
    /// verbatim, so a preamble ends up on the player's screen.
    /// </summary>
    private static bool IsBareTranslation(string answer)
    {
        var trimmed = answer.Trim();

        // A conversational opener, a code fence, or several paragraphs all mean the model
        // answered about the task instead of performing it.
        string[] tells = { "here is", "here's", "sure", "translation:", "```", "certainly" };
        if (tells.Any(tell => trimmed.StartsWith(tell, StringComparison.OrdinalIgnoreCase))) return false;

        return trimmed.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length <= 2;
    }

    /// <summary>
    /// Where the model actually sits, in the server's own numbers: how much it takes, and how much
    /// of that is on the graphics card.
    ///
    /// This is the difference between a model that answers in half a second and one that takes
    /// eight. When it does not fit, Ollama leaves part of it on the processor and says nothing —
    /// the answers stay correct, they just arrive far too late to read while playing.
    /// </summary>
    public async Task<(long Size, long OnCard)?> PlacementAsync(string baseUrl, string model,
                                                                CancellationToken ct = default)
    {
        try
        {
            var json = await _http.GetStringAsync(OllamaRoot(baseUrl) + "/api/ps", ct)
                                  .ConfigureAwait(false);

            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("models", out var models)) return null;

            foreach (var entry in models.EnumerateArray())
            {
                var name = entry.TryGetProperty("name", out var n) ? n.GetString() : null;
                if (name is null || !name.StartsWith(model, StringComparison.OrdinalIgnoreCase))
                    continue;

                var size = entry.TryGetProperty("size", out var s) ? s.GetInt64() : 0;
                var vram = entry.TryGetProperty("size_vram", out var v) ? v.GetInt64() : 0;

                return size > 0 ? (size, vram) : null;
            }

            return null;
        }
        catch (Exception ex) when (Reading.RequestFailed(ex, ct))
        {
            NoteOllamaOnly("/api/ps", baseUrl, ex);
            return null;
        }
    }

    /// <summary>Every model the server currently holds in memory.</summary>
    public async Task<IReadOnlyList<string>> ResidentAsync(string baseUrl,
                                                           CancellationToken ct = default)
    {
        try
        {
            // no time limit (the prototype's Ollama calls had ten minutes): the person stops what they do not want to wait for
            using var client = _chatClients();
            var json = await client.GetStringAsync(OllamaRoot(baseUrl) + "/api/ps", ct)
                                  .ConfigureAwait(false);

            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("models", out var models)) return Array.Empty<string>();

            return models.EnumerateArray()
                         .Select(entry => entry.TryGetProperty("name", out var n) ? n.GetString() : null)
                         .Where(name => name is not null)
                         .Select(name => name!)
                         .ToList();
        }
        catch (Exception ex) when (Reading.RequestFailed(ex, ct))
        {
            NoteOllamaOnly("/api/ps", baseUrl, ex);
            return Array.Empty<string>();
        }
    }

    /// <summary>
    /// Lets go of every model the server holds except <paramref name="keep"/>: the one the Model test measures, the one a pass is about to ask. Two models side by side on one card
    /// share it with the processor, which says nothing about either. A server that does not say what it holds (not Ollama) is one that manages its own memory: nothing is done, and it
    /// is noted once (<see cref="NoteOllamaOnly"/>). A model somebody loaded for something else goes too, and is said (<paramref name="heard"/>): it loads again when it is asked.
    /// </summary>
    public async Task FreeOtherModelsAsync(string baseUrl, string keep, CancellationToken ct = default, Action<string>? heard = null)
    {
        foreach (var resident in await ResidentAsync(baseUrl, ct).ConfigureAwait(false))
        {
            // 🔴 the WHOLE name, nothing else (user, 2026-11-23): « model:latest » may be the 8b, the 4b or the 24b of a family, and going from one to another must empty the card
            if (string.Equals(resident, keep, StringComparison.Ordinal)) continue;
            heard?.Invoke($"Unloading {resident}…");
            await UnloadAsync(baseUrl, resident, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Asks the server to let a model go right now.
    ///
    /// Ollama keeps a model in memory for five minutes after the last request, and evicts one only
    /// when the next needs the room. Measuring several models one after another therefore measures
    /// the evictions too: a run can pay for the previous model being pushed out, or find itself
    /// half on the processor because the card was still occupied. Clearing between them is what
    /// makes two models comparable.
    ///
    /// ⚠ Ollama's own endpoint, outside the OpenAI-compatible surface. Other servers ignore it,
    /// which is why nothing here depends on it succeeding.
    /// </summary>
    public async Task UnloadAsync(string baseUrl, string model, CancellationToken ct = default)
    {
        try
        {
            var payload = JsonSerializer.Serialize(new { model, keep_alive = 0 });
            using var content = new StringContent(payload, Encoding.UTF8, "application/json");

            // unloading a large model takes the time it takes: no limit but the person's Stop
            using var client = _chatClients();
            await client.PostAsync(OllamaRoot(baseUrl) + "/api/generate", content, ct)
                       .ConfigureAwait(false);
            ManagerLoadedModels.Forget(baseUrl, model);
        }
        catch (Exception ex) when (Reading.RequestFailed(ex, ct))
        {
            // A server that does not know this call is a server that manages its own memory.
            NoteOllamaOnly("/api/generate unload", baseUrl, ex);
        }
    }

    /// <summary>Video memory the model occupies right now, when the server reports it.</summary>
    public async Task<long?> VramBytesAsync(string baseUrl, string model, CancellationToken ct = default)
    {
        try
        {
            var json = await _http.GetStringAsync(OllamaRoot(baseUrl) + "/api/ps", ct).ConfigureAwait(false);
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("models", out var models)) return null;

            foreach (var entry in models.EnumerateArray())
            {
                var name = entry.TryGetProperty("name", out var n) ? n.GetString() : null;
                if (name is null || !name.StartsWith(model, StringComparison.OrdinalIgnoreCase)) continue;
                if (entry.TryGetProperty("size_vram", out var vram)) return vram.GetInt64();
            }
            return null;
        }
        catch (Exception ex) when (Reading.RequestFailed(ex, ct))
        {
            NoteOllamaOnly("/api/ps", baseUrl, ex);
            return null;
        }
    }

    /// <summary>
    /// THE CONTEXT WINDOW THE SERVER GAVE A LOADED MODEL, in tokens: what a question and its answer must fit in together. Ollama says it in <c>/api/ps</c> (<c>context_length</c>, the WHOLE name
    /// matched: « model:latest » and « model:4b » are not the same model), LM Studio in <c>/api/v0/models/{model}</c> (<c>loaded_context_length</c>). Null when the model is not loaded or the server
    /// says neither: the caller keeps the size it had. Nothing is asked of the server: the window is the person's setting, made for what their card can hold.
    /// </summary>
    public async Task<int?> ContextOfAsync(string baseUrl, string model, CancellationToken ct = default)
    {
        try
        {
            var json = await _http.GetStringAsync(OllamaRoot(baseUrl) + "/api/ps", ct).ConfigureAwait(false);
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.TryGetProperty("models", out var models))
                foreach (var entry in models.EnumerateArray())
                    if (entry.TryGetProperty("name", out var n) && string.Equals(n.GetString(), model, StringComparison.Ordinal)
                        && entry.TryGetProperty("context_length", out var c) && c.TryGetInt32(out int tokens) && tokens > 0)
                        return tokens;
            return null;
        }
        catch (Exception ex) when (Reading.RequestFailed(ex, ct))
        {
            NoteOllamaOnly("/api/ps", baseUrl, ex);
        }

        try
        {
            var json = await _http.GetStringAsync(OllamaRoot(baseUrl) + "/api/v0/models/" + Uri.EscapeDataString(model), ct).ConfigureAwait(false);
            using var document = JsonDocument.Parse(json);
            return document.RootElement.TryGetProperty("loaded_context_length", out var c) && c.TryGetInt32(out int tokens) && tokens > 0 ? tokens : null;
        }
        catch (Exception ex) when (Reading.RequestFailed(ex, ct))
        {
            // neither Ollama nor LM Studio: a server that does not say its window; the questions keep the size they had, and an answer cut at the window is asked again in parts
            NoteOllamaOnly("/api/v0/models", baseUrl, ex);
            return null;
        }
    }

    /// <summary>What the server counted for the prompt: <c>usage.prompt_tokens</c>; null when it is absent, not a number, or zero.</summary>
    public static int? ReadPromptTokens(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return PromptTokensOf(document.RootElement);
        }
        catch (JsonException ex)
        {
            Faults.Say("AiServerProbe.ReadPromptTokens", ex, body.Length > 200 ? body[..200] + "…" : body);
            return null;
        }
    }

    /// <summary>The prompt tokens a body or a fragment counts, or null when it does not say (or says zero).</summary>
    private static int? PromptTokensOf(JsonElement root) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object
        && usage.TryGetProperty("prompt_tokens", out var tokens) && tokens.ValueKind == JsonValueKind.Number && tokens.TryGetInt32(out int n) && n > 0
            ? n
            : null;

    private static string? ReadFirstChoice(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (!document.RootElement.TryGetProperty("choices", out var choices)
                || choices.ValueKind != JsonValueKind.Array
                || choices.GetArrayLength() == 0)
            {
                return null;
            }

            return choices[0].TryGetProperty("message", out var message)
                   && message.TryGetProperty("content", out var text)
                ? text.GetString()?.Trim()
                : null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            // The server said yes and sent something that is not a chat answer: said, since the
            // caller only sees "no answer".
            Faults.Say("AiServerProbe.ReadFirstChoice", ex, body.Length > 200 ? body[..200] + "…" : body);
            return null;
        }
    }

    /// <summary>
    /// The server root, for the few calls that are not OpenAI-compatible.
    ///
    /// /api/ps is Ollama's own, so it hangs off the host rather than off the chat path: someone
    /// who pasted ".../v1/chat/completions" would otherwise be asked for
    /// ".../v1/chat/completions/api/ps", and the video-memory reading would silently come back
    /// as "unknown" on exactly the setups that can report it.
    /// </summary>
    private static string OllamaRoot(string baseUrl)
    {
        var url = baseUrl.TrimEnd('/');

        foreach (var marker in new[] { "/v1/", "/v1" })
        {
            var index = url.LastIndexOf(marker, StringComparison.Ordinal);
            if (index >= 0) return url[..index];
        }

        var chat = url.LastIndexOf("/chat/completions", StringComparison.Ordinal);
        return chat >= 0 ? url[..chat] : url;
    }
}
