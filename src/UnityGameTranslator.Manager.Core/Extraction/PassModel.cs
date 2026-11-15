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
public sealed record PassStep(string Id, string Kind, Func<PassContext, string>? Instruction, string? Schema, bool Reasons, bool Free = false)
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
        new("hypotheses-code", "hypotheses", _ => HypothesesQuestion.CodeInstruction, ShapingQuestion.YesNoSchema, false),
        new("routing", "routing", c => RoutingInstruction.Of(c.Game, c.SourceLanguage, c.TargetLanguage), RoutingQuestion.AnswerSchema, false),
        new("selection", "selection", c => SelectionQuestion.Instruction(c.SourceLanguage), SelectionQuestion.Schema, true),
        new("shaping", "shaping", _ => ShapingQuestion.Instruction, ShapingQuestion.YesNoSchema, false),
        new("shaping-transforms", "shaping", _ => ShapingQuestion.Instruction, ShapingQuestion.TransformsSchema, true),
        new("holes", "holes", _ => HolesQuestion.Instruction, HolesQuestion.Schema, false),
        new("lexicon", "glossary", _ => LexiconQuestion.Instruction, ShapingQuestion.YesNoSchema, false),
        new("wrap", "shaping", _ => WrapQuestion.Instruction, ShapingQuestion.YesNoSchema, false),
        // a line of the game and a term are asked the way the mod asks, through the socle: the instruction is its own, so what is fingerprinted is a sample of it
        new("translation", "translation", TranslationWords, null, false, Free: true),
        new("glossary", "glossary", TranslationWords, null, false, Free: true),
    };

    /// <summary>The instructions of a line of the game (a phrase with no marker) and the settings it is asked with: what a translation's answers depend on.</summary>
    private static string TranslationWords(PassContext c) =>
        Prompts.ForGameText(c.TargetLanguage, c.SourceLanguage, c.Game, c.LineSettings.GameContext, c.LineSettings.StrictSourceLanguage, TextType.Phrase, new Prompts.Markers())
        + (char)10 + (char)0x1F + c.LineSettings.Said();

    public static PassStep? Of(string step) => All.FirstOrDefault(s => s.Id == step);

    /// <summary>The fingerprint of what a step's answers depend on: its instruction AND its schema, so a change to either is another question.</summary>
    public static string RuleOf(PassStep step, PassContext context) =>
        QuestionLedger.RuleOf((step.Instruction?.Invoke(context) ?? "(not written)") + "\n\u001F" + (step.Schema ?? ""));
}

/// <summary>A pass could not ask: the kind has no model chosen, the server refused the request, or the step's question is not written. Said whole; nothing is recorded for it.</summary>
public sealed class PassRefused : Exception
{
    public PassRefused(string step, string reason) : base($"{SmartKinds.Of(PassSteps.Of(step)?.Kind ?? step)?.Label ?? step}: {reason}") { Step = step; Reason = reason; }

    public string Step { get; }
    public string Reason { get; }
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
    private readonly Func<string, SmartChoice> _choiceOf;
    private readonly PassContext _context;
    private readonly CancellationToken _stop;
    private string? _current;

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
    public PassModel(AiServerProbe probe, SmartServer server, Func<string, SmartChoice> choiceOf, PassContext context, CancellationToken stop = default)
    {
        _probe = probe;
        _server = server;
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

    /// <summary>The model a step is asked of, as the ledger names it.</summary>
    public string ModelOf(string step) => Choice(step).Model;

    /// <summary>The level a step is asked at, as the ledger names it: « default » when the model's own.</summary>
    public string EffortOf(string step) => Choice(step).Effort ?? "recommended";

    /// <summary>The field a step's requests carry for the level chosen (null: none).</summary>
    private string? FieldOf(string step, SmartKindChoice choice) => SmartEfforts.Field(Known(step).Reasons, choice.Effort);

    /// <summary>The fingerprint of the step's instruction and schema (<see cref="PassSteps.RuleOf"/>).</summary>
    public string RuleOf(string step) => PassSteps.RuleOf(Known(step), _context);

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

    /// <summary>One question of a step, put to the model chosen for it. Throws <see cref="PassRefused"/> when it cannot be asked.</summary>
    public string Ask(string step, string question) => AskWith(step, question, _ => null);

    private string AskWith(string step, string question, Func<string, string?> earlier)
    {
        var spec = Known(step);
        if (!spec.IsAskable) throw Refusal(step, "its question is not written yet");
        var choice = Choice(step);
        if (Spaces.IsBlank(_server.Url)) throw Refusal(step, "no AI server is set");

        EnsureLoaded(step, choice);

        // a line of the game is asked the way the mod asks, through the socle, at the level the person chose for it
        if (spec.Free)
        {
            var chat = _probe.Chat(_server.Url!, choice.Model, _server.Key, _stop, FieldOf(step, choice), Heard);
            // a server that is not there, or cut an answer off, is no verdict on THIS line: the pass stops there and says so, the lines answered stay in the ledger
            ChatSend guarded = (messages, temperature, maxTokens, seed) =>
            {
                var answer = chat(messages, temperature, maxTokens, seed);
                if (answer is null && _probe.LastFailure is { } failure)
                {
                    if (failure.StopsAPass) throw Refusal(step, Said(failure), failure);
                    PassJournal.NoAnswer(step, choice.Model, choice.Effort, Said(failure), failure);
                }

                return answer;
            };
            return LineHandler.Answer(question, step == "glossary", Tokens, LineHandler.JobOf(_context), guarded, earlier, SentenceGoesOn, TermSyntax);
        }

        var reply = _probe.AskStructuredAsync(_server.Url!, choice.Model, spec.Instruction!(_context), question, spec.Schema!, FieldOf(step, choice), _stop, _server.Key, Heard)
            .GetAwaiter().GetResult();
        // ⚠ A stream carries `usage` only when the request asks for it (`stream_options.include_usage`, sent while the socle's Negotiation keeps it, given up when a server refuses it). A server that
        // says no, or never counts, gives no ratio: nothing is observed and the prompts stay cut by the bound (PromptPlan): more questions, never a wrong cut.
        if (Calibration is not null && step is "hypotheses" or "hypotheses-code" && reply.PromptTokens is > 0)
        {
            int bytes = System.Text.Encoding.UTF8.GetByteCount(spec.Instruction!(_context)) + System.Text.Encoding.UTF8.GetByteCount(question);
            Calibration.Observe((double)reply.PromptTokens.Value / bytes);
        }

        if (reply.Reply is { } given) return given;
        var failure = reply.Failure ?? throw new InvalidOperationException("a question with no answer must say why");
        if (failure.StopsAPass) throw Refusal(step, Said(failure), failure);
        // a question without an answer: written to the journal with what the server said, and the next one is asked — nothing of it enters the ledger
        PassJournal.NoAnswer(step, choice.Model, choice.Effort, Said(failure), failure);
        throw new QuestionNotRecorded(question, Said(failure));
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
    private string Said(AiFailure failure) => (failure with { Screen = _server.Source == SmartServerSource.Own ? "Smart defaults" : "Mod defaults" }).Sentence;

    /// <summary>
    /// Loads the model each time the model of a question is not the one of the question before, through the same door as every question (one token, as the mod does when it starts): the
    /// loading is then said for what it is, and not counted in a question. The model that was there goes first (<see cref="AiServerProbe.FreeOtherModelsAsync"/>, the one the Model test
    /// uses): the change of model is the event, never a time. A server that is not there says so here, at once. What the loading itself is refused, the question will say in its own words.
    /// </summary>
    private void EnsureLoaded(string step, SmartKindChoice choice)
    {
        if (_current == choice.Model) return;
        _probe.FreeOtherModelsAsync(_server.Url!, choice.Model, _stop, Heard).GetAwaiter().GetResult();
        _current = choice.Model;
        var failure = _probe.LoadModelAsync(_server.Url!, choice.Model, FieldOf(step, choice), _stop, _server.Key, Heard).GetAwaiter().GetResult();
        if (failure is null) return;
        _current = null;
        if (failure.StopsAPass) throw Refusal(step, Said(failure), failure);
        Diagnostics.Journal.Note("PassModel.Load", $"{choice.Model}: {failure.Sentence}");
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
