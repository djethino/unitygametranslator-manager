using UnityGameTranslator.Manager.Core.Api;
using UnityGameTranslator.Manager.Core.Extraction.Questions;
using UnityGameTranslator.Manager.Core.Model;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>What a pass is told that its questions' words depend on: the game's name and the two languages.</summary>
public sealed record PassContext(string? Game, string SourceLanguage, string TargetLanguage);

/// <summary>
/// ONE KIND OF QUESTION OF THE CHAIN, as a model is asked it: the step the ledger keeps its answers under, the kind of action it belongs to on the
/// screens (<see cref="SmartKinds"/>), the instruction, the schema of the answer, and whether the prototype made the model reason for it.
/// </summary>
/// <param name="Id">The ledger's name for the step; a kind may hold several (the shaping asks a yes/no, then for transformations).</param>
/// <param name="Instruction">The system turn, or null while this step's REAL question is not written (the translation and the glossary): it cannot be asked.</param>
/// <param name="Schema">The shape of the answer, as a JSON schema; null with the instruction.</param>
/// <param name="Reasons">Whether the prototype let the model reason for it (`think`): advice for what a person chooses, never applied behind their back.</param>
public sealed record PassStep(string Id, string Kind, Func<PassContext, string>? Instruction, string? Schema, bool Reasons)
{
    public bool IsAskable => Instruction is not null && Schema is not null;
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
        // the real questions of these two are not written: the stand-in asks the key (translation) or the term (glossary), which no model is to be asked
        new("translation", "translation", null, null, false),
        new("glossary", "glossary", null, null, false),
    };

    public static PassStep? Of(string step) => All.FirstOrDefault(s => s.Id == step);

    /// <summary>The fingerprint of what a step's answers depend on: its instruction AND its schema, so a change to either is another question.</summary>
    public static string RuleOf(PassStep step, PassContext context) =>
        QuestionLedger.RuleOf((step.Instruction?.Invoke(context) ?? "(not written)") + "\n\u001F" + (step.Schema ?? ""));
}

/// <summary>A pass could not ask: the kind has no model chosen, the server refused the request, or the step's question is not written. Said whole; nothing is recorded for it.</summary>
public sealed class PassRefused : Exception
{
    public PassRefused(string step, string reason) : base($"The pass cannot ask the {step} step: {reason}") { Step = step; Reason = reason; }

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
        if (server.Source == SmartServerSource.NotSet || string.IsNullOrWhiteSpace(server.Url)) parts.Add("No AI server is set.");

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
    public string EffortOf(string step) => Choice(step).Effort ?? "default";

    /// <summary>The fingerprint of the step's instruction and schema (<see cref="PassSteps.RuleOf"/>).</summary>
    public string RuleOf(string step) => PassSteps.RuleOf(Known(step), _context);

    /// <summary>Gives each step its <see cref="PassAsker"/>, over this model, the ledger and the guard of one pass.</summary>
    public Func<string, PassAsker> Askers(QuestionLedger ledger, int pass, PassGuard? guard) =>
        step => new PassAsker(ledger, step, ModelOf(step), EffortOf(step), RuleOf(step), pass, guard, question => Ask(step, question));

    /// <summary>One question of a step, put to the model chosen for it. Throws <see cref="PassRefused"/> when it cannot be asked.</summary>
    public string Ask(string step, string question)
    {
        var spec = Known(step);
        if (!spec.IsAskable) throw new PassRefused(step, "its question is not written yet");
        var choice = Choice(step);
        if (string.IsNullOrWhiteSpace(_server.Url)) throw new PassRefused(step, "no AI server is set");

        var reply = _probe.AskStructuredAsync(_server.Url!, choice.Model, spec.Instruction!(_context), question, spec.Schema!, choice.Effort, _stop, _server.Key)
            .GetAwaiter().GetResult();
        return reply.Reply ?? throw new PassRefused(step, reply.Refusal ?? "the server gave no answer");
    }

    private static PassStep Known(string step) => PassSteps.Of(step) ?? throw new ArgumentException("no such step: " + step);

    private SmartKindChoice Choice(string step) =>
        _choiceOf(Known(step).Kind).Choice ?? throw new PassRefused(step, $"no model is chosen for {SmartKinds.Of(Known(step).Kind)?.Label ?? Known(step).Kind}");
}
