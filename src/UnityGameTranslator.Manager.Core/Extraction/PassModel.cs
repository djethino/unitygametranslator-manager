using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Api;
using UnityGameTranslator.Manager.Core.Extraction.Questions;
using UnityGameTranslator.Manager.Core.Model;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// How a line of the game is asked, as the mod settings read into plain values: what kind of game it is, whether a text that is not in the source language comes
/// back as the skip marker, the warmth and seed of the first attempt and of the repairs, and how many requests a line may cost (<see cref="ModelJob"/>).
/// </summary>
public sealed record LineSettings(string? GameContext, bool StrictSourceLanguage, double Temperature, int? Seed, double RepairTemperature, int? RepairSeed, int Attempts)
{
    /// <summary>The mod's own defaults: deterministic first attempt, a little warmth to leave the basin of a failed one, the socle's attempts.</summary>
    public static readonly LineSettings Defaults = new(null, false, 0, null, 0.3, null, Placeholders.MaxAttempts);

    /// <summary>
    /// How sure a decision model must be that a place holds no text before Language detection sets it aside (<see cref="Model.SmartTuning.DecisionThreshold"/>). Not in <see cref="Said"/>:
    /// a line of the translation does not depend on it; the routing's rule says it (<see cref="Questions.DecisionQuestions.Rule"/>).
    /// </summary>
    public double DecisionThreshold { get; init; } = 0.5;

    /// <summary>Said in the fingerprint of a step: an answer made at another warmth or with another seed is another question's.</summary>
    public string Said() => $"context={GameContext};strict={StrictSourceLanguage};temperature={Temperature};seed={Seed};repair={RepairTemperature};repairSeed={RepairSeed};attempts={Attempts}";
}

/// <summary>What a pass is told that its questions' words depend on: the game's name, the two languages, and how a line is asked.</summary>
public sealed record PassContext(string? Game, string SourceLanguage, string TargetLanguage, LineSettings? Lines = null)
{
    public LineSettings LineSettings => Lines ?? LineSettings.Defaults;
}

/// <summary>
/// ONE KIND OF QUESTION OF THE CHAIN, as a model is asked it: the step the ledger keeps its answers under, the kind of action it belongs to on the
/// screens (<see cref="SmartKinds"/>), the instruction, the schema of the answer, and whether the prototype made the model reason for it.
/// </summary>
/// <param name="Id">The ledger's name for the step; a kind may hold several (the shaping asks a yes/no, then for transformations).</param>
/// <param name="Instruction">The system turn, or null while this step's REAL question is not written (the translation and the glossary): it cannot be asked.</param>
/// <param name="Schema">The shape of the answer, as a JSON schema; null with the instruction.</param>
/// <param name="Reasons">Whether the prototype let the model reason for it (`think`): advice for what a person chooses, never applied behind their back.</param>
/// <param name="Free">Whether the answer is free text asked the mod's way (<see cref="LineTranslation"/>: the attempts, the repairs, the checks of the placeholders) rather than a JSON object of a schema.</param>
/// <param name="Drawn">Whether the step asks one question several times and keeps each answer (<see cref="AskedRoutes.Draw"/>): the model reads the question alone, never the number of its draw.</param>
/// <param name="Listed">Whether the step's question holds a list written with <see cref="QuestionLines.End"/>: the ledger keeps a question with LF alone, so the line end is told by the rule.</param>
/// <param name="Closed">Whether its answer is one of a few fixed ones (all/some/none, yes/no): a DECISION model may answer it (<see cref="DecisionQuestions"/>, analyse/smart-poc-pistes.md §8 bis).</param>
public sealed record PassStep(string Id, string Kind, Func<PassContext, string>? Instruction, string? Schema, bool Reasons, bool Free = false, bool Drawn = false, bool Listed = false, bool Closed = false)
{
    public bool IsAskable => Instruction is not null && (Schema is not null || Free);
}

/// <summary>The steps of the chain, each with its instruction and schema: the ONE table a real pass reads, so no step is asked in words written elsewhere.</summary>
public static class PassSteps
{
    public static readonly IReadOnlyList<PassStep> All = new PassStep[]
    {
        new("hypotheses", "hypotheses", c => HypothesesQuestion.Instruction(c.SourceLanguage), HypothesesQuestion.Schema, true),
        new("hypotheses-merge", "hypotheses", _ => HypothesesQuestion.MergeInstruction, HypothesesQuestion.MergeSchema, true),
        new("hypotheses-code", "hypotheses", _ => HypothesesQuestion.CodeInstruction, ShapingQuestion.YesNoSchema, false, Closed: true),
        new("routing", "routing", c => RoutingInstruction.Of(c.Game, c.SourceLanguage, c.TargetLanguage), RoutingQuestion.AnswerSchema, false, Drawn: true, Listed: true, Closed: true),
        new("selection", "selection", c => SelectionQuestion.Instruction(c.SourceLanguage), SelectionQuestion.Schema, true, Listed: true),
        new("shaping", "shaping", _ => ShapingQuestion.Instruction, ShapingQuestion.YesNoSchema, false, Listed: true, Closed: true),
        new("shaping-transforms", "shaping", _ => ShapingQuestion.Instruction, ShapingQuestion.TransformsSchema, true, Listed: true),
        new("holes", "holes", _ => HolesQuestion.Instruction, HolesQuestion.Schema, false),
        new("lexicon", "glossary", _ => LexiconQuestion.Instruction, ShapingQuestion.YesNoSchema, false, Drawn: true, Closed: true),
        // 🔴 not offered to a decision model although its answer is a yes/no (user, 2026-11-26, option a): it is asked in the middle of the translation, only when a refused
        // line needs it, and sent to a decision model it swapped the server's models twice for each such line. The general model of the translation answers it.
        new("wrap", "shaping", _ => WrapQuestion.Instruction, ShapingQuestion.YesNoSchema, false),
        // a line of the game and a term are asked the way the mod asks, through the socle: the instruction is its own, so what is fingerprinted is a sample of it
        new("translation", "translation", TranslationWords, null, false, Free: true),
        new("glossary", "glossary", TranslationWords, null, false, Free: true),
        // a glued name is written from its pieces: two messages and a short reply, asked in the translation's pass with the translation's model
        new("wholes", "translation", WholeWords, null, false, Free: true),
    };

    /// <summary>What a whole name's answers depend on: that the model writes it (its system turn is part of each question) and the warmth and seed it is asked with.</summary>
    private static string WholeWords(PassContext c) =>
        $"The model writes a video game's glued name in {c.TargetLanguage} from the translations of its pieces; each question holds its own system turn."
        + (char)10 + (char)0x1F + c.LineSettings.Said();

    /// <summary>The instructions of a line of the game (a phrase with no marker) and the settings it is asked with: what a translation's answers depend on.</summary>
    private static string TranslationWords(PassContext c) =>
        Prompts.ForGameText(c.TargetLanguage, c.SourceLanguage, c.Game, c.LineSettings.GameContext, c.LineSettings.StrictSourceLanguage, TextType.Phrase, new Prompts.Markers())
        + (char)10 + (char)0x1F + c.LineSettings.Said();

    public static PassStep? Of(string step) => All.FirstOrDefault(s => s.Id == step);

    /// <summary>
    /// The fingerprint of what a step's answers depend on: its instruction AND its schema, so a change to either is another question. A step asked by draws also says that the model reads the
    /// question without the number of its draw: an answer recorded when that number was sent with it answered another question, and is not read again. A step whose question holds a list
    /// says the line end the list is sent with, for the same reason: the ledger keeps every question with LF alone, so two line ends would read as one question.
    /// </summary>
    public static string RuleOf(PassStep step, PassContext context) =>
        QuestionLedger.RuleOf((step.Instruction?.Invoke(context) ?? "(not written)") + "\n\u001F" + (step.Schema ?? "") + (step.Drawn ? "\n\u001Fthe draw's number is not sent" : "")
                              + (step.Listed ? "\n\u001Fa list ends its lines with U+000D U+000A" : ""));
}

/// <summary>A pass could not ask: the kind has no model chosen, the server refused the request, or the step's question is not written. Said whole; nothing is recorded for it.</summary>
public sealed class PassRefused : Exception
{
    public PassRefused(string step, string reason) : base($"{SmartKinds.Of(PassSteps.Of(step)?.Kind ?? step)?.Label ?? step}: {reason}") { Step = step; Reason = reason; }

    public string Step { get; }
    public string Reason { get; }
}

/// <summary>
/// A game is running, so the pass gives the server back to it (user, 2026-11-15: « pourquoi tu m'as empêché de charger mon modèle… pourquoi je n'ai rien pour décharger ton blocage »).
/// A PAUSE, never a failure: the question in hand is not written to the ledger, what was answered is kept, and Resume asks that question again.
/// </summary>
public sealed class PassPausedForGame : Exception
{
    public PassPausedForGame(string game) : base($"Paused: {game} is running. What was answered is kept: Resume goes on where it stopped.") { Game = game; }

    public string Game { get; }
}

/// <summary>
/// THE DOOR TO A REAL MODEL: what <see cref="PassAsker"/> calls when the ledger does not hold a question. Reads the step's instruction and schema
/// from <see cref="PassSteps"/>, the model and level from what the person chose (<see cref="SmartResolver"/>) and the server from where the Manager
/// asks (<see cref="SmartServers"/>), and asks through <see cref="AiServerProbe.AskStructuredAsync"/>.
///
/// 🔴 It says no BEFORE asking when it cannot (<see cref="WhyNotNow"/>), never midway: a pass that has a kind with no model would stop at the first of its
/// questions, after the reading of the game's files. And it never covers a refusal: a server that does not take the schema ends the pass, named.
/// </summary>
public sealed class PassModel
{
    private readonly AiServerProbe _probe;
    private readonly SmartServer _server;
    private readonly Func<SmartServer>? _serverNow;
    private readonly PassWait? _wait;
    private readonly Func<string, SmartChoice> _choiceOf;
    private readonly PassContext _context;
    private readonly CancellationToken _stop;
    private string? _current;

    /// <summary>
    /// The name of a game that is running now, or null. Read before EVERY request the pass sends (the event « a game has been launched » is read when the next question would leave, never by a timer): a game running pauses
    /// the pass (<see cref="PassPausedForGame"/>), and the pass never takes a model off the server while one runs (<see cref="EnsureLoaded"/>). The screen gives it the detection every other guard on a running game uses.
    /// </summary>
    public Func<string?>? GameRunning { get; set; }

    private void PauseIfAGameRuns()
    {
        if (GameRunning?.Invoke() is { } game) throw new PassPausedForGame(game);
    }

    /// <summary>
    /// Lets the model THIS pass loaded go, and only that one: a pass that gives the server back (a game is running, the person paused) must not keep memory a game would load its own model in.
    /// Never another model: it is not the pass's. Nothing to do when the pass loaded none. The server that does not know the call manages its own memory (<see cref="AiServerProbe.UnloadAsync"/>).
    /// </summary>
    public void UnloadOwn()
    {
        if (_current is not { } own || Spaces.IsBlank(Server.Url)) return;
        _current = null;
        // not under the person's stop: it has been given, and this is what follows it
        _probe.UnloadAsync(Server.Url!, own, CancellationToken.None).GetAwaiter().GetResult();
    }

    /// <summary>The server as the settings hold it now (<see cref="PassModel(AiServerProbe, SmartServer, Func{string, SmartChoice}, PassContext, CancellationToken, PassWait?, Func{SmartServer}?)"/>).</summary>
    private SmartServer Server => _serverNow?.Invoke() ?? _server;

    /// <summary>
    /// Where the cost a server counts for a prompt is told: the questions of the FAMILIES step (a code assembly asked alone, a window) report their <c>usage.prompt_tokens</c> over the bytes
    /// sent, the first of them freezes it. No other step's prompt is read: the ratio belongs to the question that was cut by it.
    /// </summary>
    public ITokenCalibration? Calibration { get; set; }

    /// <summary>
    /// Told what the wait is, as it goes: « Waiting for the model … », « Loading the model … », then how many characters of its answer have come. The only sign a question put to a model is still
    /// alive, since a question has no time limit: the person sees it and stops it when they choose.
    /// </summary>
    public Action<string>? Heard { get; set; }

    /// <summary>Where the questions of a pass are counted and timed (<see cref="PassProgress"/>).</summary>
    public PassProgress? Progress { get; set; }

    /// <summary>The game's tokens, longest first (<see cref="LineQuestion.Ordered"/>): known once the chain has found them, read when a text is asked.</summary>
    public IReadOnlyList<string> Tokens { get; set; } = Array.Empty<string>();

    /// <summary>How the game writes its terms, known once the chain has measured it: a line that held terms must hold as many in its translation.</summary>
    public TermSyntax TermSyntax { get; set; } = TermSyntax.None;

    /// <param name="choiceOf">What is chosen for a kind of action in this game (<see cref="SmartResolver.For"/>).</param>
    /// <param name="wait">What a pass that cannot reach its server waits with; null: it does not wait, it stops and says so (<c>smart-pass --no-wait</c>, the checks that look at a stop).</param>
    /// <param name="serverNow">The server and key as the settings hold them NOW, read at every try: a key corrected, or an address changed, while the pass waits is the one it tries with.</param>
    public PassModel(AiServerProbe probe, SmartServer server, Func<string, SmartChoice> choiceOf, PassContext context, CancellationToken stop = default, PassWait? wait = null, Func<SmartServer>? serverNow = null)
    {
        _probe = probe;
        _server = server;
        _serverNow = serverNow;
        _wait = wait;
        _choiceOf = choiceOf;
        _context = context;
        _stop = stop;
    }

    /// <summary>
    /// Why a pass over these steps may not start now, or null: no server, a kind with no model chosen (each named, with the label a person reads), a
    /// step whose question is not written yet. Said before the click, where the control is greyed.
    /// </summary>
    public static string? WhyNotNow(IEnumerable<string> steps, SmartServer server, Func<string, SmartChoice> choiceOf)
    {
        var parts = new List<string>();
        if (server.Source == SmartServerSource.NotSet || Spaces.IsBlank(server.Url)) parts.Add("No AI server is set.");

        var unwritten = steps.Select(PassSteps.Of).Where(s => s is { IsAskable: false }).Select(s => s!.Kind).Distinct().ToList();
        if (unwritten.Count > 0) parts.Add($"The question of {string.Join(", ", unwritten.Select(k => SmartKinds.Of(k)?.Label ?? k))} is not written yet.");

        var kinds = steps.Select(PassSteps.Of).Where(s => s is not null).Select(s => s!.Kind).Distinct().ToList();
        var unset = kinds.Where(k => choiceOf(k).Choice is null).Select(k => SmartKinds.Of(k)?.Label ?? k).ToList();
        if (unset.Count > 0) parts.Add($"No model is chosen for {string.Join(", ", unset)}.");

        return parts.Count == 0 ? null : string.Join(" ", parts);
    }

    /// <summary>The model a step is asked of, as the ledger names it: the decision model of a closed step when one is chosen (<see cref="DecisionOf"/>), else the general model.</summary>
    public string ModelOf(string step) => DecisionOf(step) ?? Choice(step).Model;

    /// <summary>The level a step is asked at, as the ledger names it: « default » when the model's own; « decision » for a decision model, which has no level.</summary>
    public string EffortOf(string step) => DecisionOf(step) is not null ? "decision" : Choice(step).Effort ?? "recommended";

    /// <summary>
    /// The decision model a step's questions are asked of, or null: only a CLOSED step (<see cref="PassStep.Closed"/>), only when a person chose one for its kind
    /// (<see cref="SmartChoice.Decision"/>). Its open steps, and a closed question too long for it, go to the general model of the same kind.
    /// </summary>
    public string? DecisionOf(string step) => Known(step).Closed ? _choiceOf(Known(step).Kind).Decision : null;

    /// <summary>The model a step's question would be asked of, or null when none is chosen — read to order questions, never refusing (<see cref="ModelOf"/> refuses).</summary>
    public string? ModelIfChosen(string step) => DecisionOf(step) ?? _choiceOf(Known(step).Kind).Choice?.Model;

    /// <summary>The field a step's requests carry for the level chosen (null: none).</summary>
    private string? FieldOf(string step, SmartKindChoice choice) => SmartEfforts.Field(Known(step).Reasons, choice.Effort);

    /// <summary>The fingerprint of the step's instruction and schema (<see cref="PassSteps.RuleOf"/>), or of its decision question when a decision model answers it (<see cref="DecisionQuestions.Rule"/>).</summary>
    public string RuleOf(string step) => DecisionOf(step) is not null ? DecisionQuestions.Rule(step, _context) : PassSteps.RuleOf(Known(step), _context);

    /// <summary>Gives each step its <see cref="PassAsker"/>, over this model, the ledger and the guard of one pass.</summary>
    public Func<string, PassAsker> Askers(QuestionLedger ledger, int pass, PassGuard? guard) =>
        step =>
        {
            // a text of the translation is shown what an earlier pass answered for it: the asker's own ledger, by the bare text
            PassAsker? self = null;
            string? Earlier(string line) => self?.Peek(line);
            self = new PassAsker(ledger, step, ModelOf(step), EffortOf(step), RuleOf(step), pass, guard, question => AskWith(step, question, Earlier)) { Progress = Progress, Reads = reply => PassReplies.Why(step, reply) };
            return self;
        };

    /// <summary>
    /// The mark, out of 10, the model chosen for a step gives an answer of its own (<see cref="AiServerProbe.RateAsync"/>, the translation test's self-assessment): asked of a test's answer
    /// nobody wrote the right words for. Null when it gave no mark. Never a verdict (<see cref="ModelTestResult.SelfAssessment"/>).
    /// </summary>
    public int? Rate(string step, string sourceLanguage, string targetLanguage, string source, string answer)
    {
        var server = Server;
        return _probe.RateAsync(server.Url!, Choice(step).Model, sourceLanguage, targetLanguage, source, answer, _stop, server.Key).GetAwaiter().GetResult();
    }

    /// <summary>One question of a step, put to the model chosen for it. Throws <see cref="PassRefused"/> when it cannot be asked.</summary>
    public string Ask(string step, string question) => AskWith(step, question, _ => null);

    /// <summary>
    /// How many requests the last question cost the model (its answer, the mod's repairs, another draw), and why it was asked again when the pass's own rule did it: read by the
    /// tests after each case (<see cref="SmartActionRunner"/>), so a right answer that needed a second draw says so, as the translation test does. One question at a time per door.
    /// </summary>
    public int LastRequests { get; private set; }

    /// <summary>Why the last question was asked again by another draw (an empty answer, one run past its length), or null.</summary>
    public string? LastRedrawn { get; private set; }

    /// <summary>The model that answered the last question — the decision model or the general one — read by the tests to say it beside each answer (user, 2026-11-26).</summary>
    public string? LastAnsweredBy { get; private set; }

    /// <summary>How long the last question waited for its model to be loaded (zero when it was there already): a test's summary tells loading from answering.</summary>
    public TimeSpan LastLoading { get; private set; }

    private string AskWith(string step, string question, Func<string, string?> earlier)
    {
        var spec = Known(step);
        if (!spec.IsAskable) throw Refusal(step, "its question is not written yet");
        var choice = Choice(step);
        LastRequests = 0;
        LastRedrawn = null;
        LastAnsweredBy = null;
        LastLoading = TimeSpan.Zero;

        // 🔴 THE SAME QUESTION until the server answers: a pass that cannot reach it waits (PassWait) and asks again; nothing is recorded or marked unanswered meanwhile
        while (true)
        {
            PauseIfAGameRuns();
            var server = Server;
            if (Spaces.IsBlank(server.Url)) throw Refusal(step, "no AI server is set");

            // 🔴 A CLOSED question goes to the decision model chosen for its kind (user, 2026-11-26): probabilities, no text, the answer handed back in the JSON the chain reads. One the
            // model cannot read at once is asked of the general model of the same kind below, and the journal says so; any other failure is the decision model's, said as such.
            if (DecisionOf(step) is { } decider && DecisionQuestions.For(step, AskedRoutes.Sent(question), _context) is { } decision)
            {
                var asDecider = new SmartKindChoice { Model = decider };
                bool loading = _current != decider;
                if (loading)
                {
                    // a decision model loads itself with its first question; the model there before goes first, as for any change of model — never while a game runs.
                    // A one-word question loads it, so its loading is timed apart from the answers (the summary of a test says both)
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    if (GameRunning?.Invoke() is null) _probe.FreeOtherModelsAsync(server.Url!, decider, _stop, Heard).GetAwaiter().GetResult();
                    _current = decider;
                    _probe.AskDecisionAsync(server.Url!, decider, "Hello", new System.Text.Json.Nodes.JsonObject { ["type"] = "noul", ["instructions"] = "Is this a greeting?" }, _stop, server.Key, Heard, loading: true)
                        .GetAwaiter().GetResult();
                    LastLoading += clock.Elapsed;
                    loading = false;
                }
                LastRequests++;
                LastAnsweredBy = decider;
                var decided = _probe.AskDecisionAsync(server.Url!, decider, decision.State, decision.Question, _stop, server.Key, Heard, loading).GetAwaiter().GetResult();
                if (decided.Answer is { } said && DecisionQuestions.Reply(step, said, _context.LineSettings.DecisionThreshold) is { } read) { _wait?.Resume(step); return read; }
                var refused = decided.Failure ?? new AiFailure(AiFailureKind.Unreadable, Diagnostics.Sanitize.Url(server.Url!), decider, "the answer holds no probability");
                if (DecisionQuestions.TooLong(refused.Said ?? refused.Body))
                    PassJournal.DecisionTooLong(step, decider, choice.Model, refused);
                else
                {
                    if (Waits(refused)) { Hold(step, asDecider, refused, server); continue; }
                    if (refused.StopsAPass) throw Refusal(step, Said(refused, server), refused);
                    PassJournal.NoAnswer(step, decider, "decision", Said(refused, server), refused);
                    throw new QuestionNotRecorded(question, Said(refused, server), ModelCouldNot(refused));
                }
            }

            LastAnsweredBy = choice.Model;
            if (EnsureLoaded(step, choice, server) is { } down)
            {
                if (!Waits(down)) throw Refusal(step, Said(down, server), down);
                Hold(step, choice, down, server);
                continue;
            }

            // a line of the game is asked the way the mod asks, through the socle, at the level the person chose for it
            if (spec.Free)
            {
                // a server that is not there is no verdict on THIS line: the pass waits for it, or stops and says so (no-wait); a line the server could not answer is left without a translation
                ChatSend guarded = (messages, temperature, maxTokens, seed) =>
                {
                    PauseIfAGameRuns();
                    var current = Server;
                    LastRequests++;
                    var answer = _probe.Chat(current.Url!, choice.Model, current.Key, _stop, FieldOf(step, choice), Heard)(messages, temperature, maxTokens, seed);
                    while (answer is null && _probe.LastFailure is { } failure && Waits(failure))
                    {
                        Hold(step, choice, failure, current);
                        PauseIfAGameRuns();
                        current = Server;
                        LastRequests++;
                        answer = _probe.Chat(current.Url!, choice.Model, current.Key, _stop, FieldOf(step, choice), Heard)(messages, temperature, maxTokens, seed);
                    }

                    if (answer is not null) _wait?.Resume(step);
                    else if (_probe.LastFailure is { } left)
                    {
                        if (left.StopsAPass) throw Refusal(step, Said(left, current), left);
                        PassJournal.NoAnswer(step, choice.Model, choice.Effort, Said(left, current), left);
                    }

                    return answer;
                };
                if (step == "wholes")
                {
                    var (system, user) = WholeQuestion.Split(question);
                    var job = LineHandler.JobOf(_context);
                    return guarded(new[] { new ChatMessage("system", system), new ChatMessage("user", user) }, job.Temperature, WholeQuestion.MaxTokens, job.Seed)
                           ?? throw new QuestionNotRecorded(question, "the model gave no answer", ModelCouldNot(_probe.LastFailure));
                }

                // a line every attempt left without a usable translation is counted by the chain: which line, and how its attempts ended, is said here — the count alone names nothing
                try { return LineHandler.Answer(question, step == "glossary", Tokens, LineHandler.JobOf(_context), guarded, earlier, SentenceGoesOn, TermSyntax); }
                catch (QuestionNotRecorded left)
                {
                    // the socle's own outcome says who failed: « NoAnswer » is no reply that could be used from the server (the model's own runaway or empty answer counts as the model's), every other
                    // outcome is the model's answer refused by the checks after all its attempts
                    bool final = !left.Reason.StartsWith(nameof(LineOutcome.NoAnswer), StringComparison.Ordinal) || ModelCouldNot(_probe.LastFailure);
                    var said = left.AsFinal(final);
                    PassJournal.LineLeft(step, choice.Model, choice.Effort, said);
                    throw said;
                }
            }

            // 🔴 The number of a draw names the answer in the ledger; it is no part of what the model reads. Sent with the question, it stood as one more line under the texts shown, and a
            // place of one text in the game's language was answered « some » or « none » (the prototype asks the same question again, word for word: `Languages.cs` Closed).
            string sent = AskedRoutes.Sent(question);
            LastRequests++;
            var reply = _probe.AskStructuredAsync(server.Url!, choice.Model, spec.Instruction!(_context), sent, spec.Schema!, FieldOf(step, choice), _stop, server.Key, Heard)
                .GetAwaiter().GetResult();
            // ⚠ A stream carries `usage` only when the request asks for it (`stream_options.include_usage`, sent while the socle's Negotiation keeps it, given up when a server refuses it). A server that
            // says no, or never counts, gives no ratio: nothing is observed and the prompts stay cut by the bound (PromptPlan): more questions, never a wrong cut.
            if (Calibration is not null && step is "hypotheses" or "hypotheses-code" && reply.PromptTokens is > 0)
            {
                int bytes = System.Text.Encoding.UTF8.GetByteCount(spec.Instruction!(_context)) + System.Text.Encoding.UTF8.GetByteCount(sent);
                Calibration.Observe((double)reply.PromptTokens.Value / bytes);
            }

            // 🔴 An answer the model ran away with (cut at its length limit) or left empty is asked ONCE more, as another draw: at the socle's repair temperature and with a seed of its own, the
            // convention a line already follows (LineTranslation). The same question at the same warmth gives the same runaway (a placeholders' answer written to 114 064 characters, 2026-11-21).
            if (reply.Failure is { Kind: AiFailureKind.Truncated or AiFailureKind.Empty } ran)
            {
                var lines = _context.LineSettings;
                PassJournal.Redrawn(step, choice.Model, choice.Effort, ran);
                Heard?.Invoke("Asking again with another draw…");
                LastRequests++;
                LastRedrawn = ran.Kind == AiFailureKind.Truncated ? "the first answer ran past its length" : "the first answer was empty";
                reply = _probe.AskStructuredAsync(server.Url!, choice.Model, spec.Instruction!(_context), sent, spec.Schema!, FieldOf(step, choice), _stop, server.Key, Heard,
                        Math.Max(lines.RepairTemperature, AiServerProbe.StructuredTemperature), lines.RepairSeed)
                    .GetAwaiter().GetResult();
            }

            if (reply.Reply is { } given) { _wait?.Resume(step); return given; }
            var failure = reply.Failure ?? throw new InvalidOperationException("a question with no answer must say why");
            if (Waits(failure)) { Hold(step, choice, failure, server); continue; }
            if (failure.StopsAPass) throw Refusal(step, Said(failure, server), failure);
            // a question without an answer: written to the journal with what the server said, and the next one is asked — nothing of it enters the ledger
            PassJournal.NoAnswer(step, choice.Model, choice.Effort, Said(failure, server), failure);
            throw new QuestionNotRecorded(question, Said(failure, server), ModelCouldNot(failure)) { DidNotFit = failure is { Kind: AiFailureKind.Truncated, ReasoningCharacters: 0 } };
        }
    }

    /// <summary>
    /// Whether a failure is the MODEL's answer that cannot be used (<see cref="QuestionNotRecorded.Final"/>): run away to its length limit, empty, or a request the server refuses for what it
    /// is (too long for the model, a schema it cannot follow) — asked again as it is, the same comes back. A server that is not there, an answer cut on the way, an error of its own: not final.
    /// </summary>
    public static bool ModelCouldNot(AiFailure? failure) => failure is null || failure.Kind is AiFailureKind.Truncated or AiFailureKind.Empty or AiFailureKind.Refused;

    /// <summary>
    /// Whether this failure is waited out rather than ended: the server is not there, it did not accept the key, it answered with a status that is not about our question, or what came back is not a
    /// chat answer at all (an address that is no AI server). Only when the pass has something to wait with (<see cref="PassWait"/>); without it these stop the pass, as they did.
    /// </summary>
    private bool Waits(AiFailure failure) => _wait is not null && (failure.StopsAPass || failure is { Kind: AiFailureKind.Unreadable, Body: not null });

    /// <summary>
    /// Whether waiting can mend it by itself, so the pass tries again every twenty seconds: nothing at the address, an error of the server's own (5xx), a server that asks to come back later (408, 425,
    /// 429). A key it does not accept, a model it does not have (404), an address that is no AI server do not mend by waiting: the pass waits for the person's gesture instead.
    /// </summary>
    public static bool MendsByItself(AiFailure failure) =>
        failure.Kind == AiFailureKind.Unreachable || failure is { Kind: AiFailureKind.Answered, Status: >= 500 or 408 or 425 or 429 };

    private void Hold(string step, SmartKindChoice choice, AiFailure failure, SmartServer server)
    {
        bool automatic = MendsByItself(failure);
        string fact = Said(failure, server) + (automatic ? "" : " Press Retry now once it is corrected.");
        _wait!.Hold(step, choice.Model, failure, fact, automatic, _stop);
    }

    /// <summary>
    /// A question that cannot be asked or was not answered, as the pass says it: the typed exception the runner returns to the screen, written to the journal WHERE IT IS MADE — with the
    /// step, the model and level, and what the server said — since this is the one place that has all of it. (The runner catches it and returns its words; nothing else would write it.)
    /// </summary>
    private PassRefused Refusal(string step, string reason, AiFailure? failure = null)
    {
        var chosen = _choiceOf(Known(step).Kind).Choice;
        PassJournal.Refused(step, chosen?.Model, chosen?.Effort, reason, failure);
        return new PassRefused(step, reason);
    }

    /// <summary>What a failure says to the person of a pass: with the screen that holds the server it was asked of.</summary>
    private string Said(AiFailure failure, SmartServer server) => (failure with { Screen = server.Source == SmartServerSource.Own ? "Smart defaults" : "Mod defaults" }).Sentence;

    /// <summary>
    /// Loads the model each time the model of a question is not the one of the question before, through the same door as every question (one token, as the mod does when it starts): the
    /// loading is then said for what it is, and not counted in a question. The model that was there goes first (<see cref="AiServerProbe.FreeOtherModelsAsync"/>, the one the Model test
    /// uses): the change of model is the event, never a time. A server that is not there says so here, at once. What the loading itself is refused, the question will say in its own words.
    /// </summary>
    private AiFailure? EnsureLoaded(string step, SmartKindChoice choice, SmartServer server)
    {
        if (_current == choice.Model) return null;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        // 🔴 a model that is not this pass's is never taken off the server while a game runs: it may be the one the game loaded (the pass is paused at its next request, PauseIfAGameRuns)
        if (GameRunning?.Invoke() is null) _probe.FreeOtherModelsAsync(server.Url!, choice.Model, _stop, Heard).GetAwaiter().GetResult();
        _current = choice.Model;
        var failure = _probe.LoadModelAsync(server.Url!, choice.Model, FieldOf(step, choice), _stop, server.Key, Heard).GetAwaiter().GetResult();
        LastLoading += clock.Elapsed;
        if (failure is null)
        {
            ObserveContext(step, choice, server);
            return null;
        }
        _current = null;
        // a server that is not there is said by the caller (it waits for it, or stops); what the loading itself is refused, the question will say in its own words
        if (failure.StopsAPass || Waits(failure)) return failure;
        Diagnostics.Journal.Note("PassModel.Load", $"{choice.Model}: {failure.Sentence}");
        return null;
    }

    /// <summary>
    /// Reads, once the model of the families is loaded, the context window the server gave it (<see cref="AiServerProbe.ContextOfAsync"/>) and keeps it with the pass (<see cref="ITokenCalibration.ObserveContext"/>):
    /// the families' questions are cut for that window. Only the families' model: the calibration is its own.
    /// </summary>
    private void ObserveContext(string step, SmartKindChoice choice, SmartServer server)
    {
        if (Calibration is null || Calibration.ContextTokens is not null || Known(step).Kind != "hypotheses") return;
        if (_probe.ContextOfAsync(server.Url!, choice.Model, _stop).GetAwaiter().GetResult() is { } tokens) Calibration.ObserveContext(tokens);
    }

    /// <summary>
    /// The window the server gives the model of the families, read by loading it (through the same door as every question): what the first question of the pass is cut for. Null when nothing is
    /// chosen, no server is set, the pass is stopped or the server does not say; a server that is not there is said by the first question, as before.
    /// </summary>
    public int? ReadContext()
    {
        if (_stop.IsCancellationRequested || _choiceOf(Known("hypotheses").Kind).Choice is not { } choice) return null;
        // a game that runs holds the card: the loading waits for it, as every question does
        PauseIfAGameRuns();
        var server = Server;
        if (Spaces.IsBlank(server.Url)) return null;
        if (_current == choice.Model) return _probe.ContextOfAsync(server.Url!, choice.Model, _stop).GetAwaiter().GetResult();
        EnsureLoaded("hypotheses", choice, server);
        return Calibration?.ContextTokens;
    }

    /// <summary>Whether a sentence of a text goes on across its line breaks, as the model says: null when its answer is neither yes nor no. Asked once per text, when a refused line needs it.</summary>
    private bool? SentenceGoesOn(string text) => YesNo.Of(Ask("wrap", WrapQuestion.Of(text))) switch
    {
        ShapingAnswer.Yes => true,
        ShapingAnswer.No => false,
        _ => null,
    };

    private static PassStep Known(string step) => PassSteps.Of(step) ?? throw new ArgumentException("no such step: " + step);

    private SmartKindChoice Choice(string step) =>
        _choiceOf(Known(step).Kind).Choice ?? throw Refusal(step, $"no model is chosen for {SmartKinds.Of(Known(step).Kind)?.Label ?? Known(step).Kind}");
}
