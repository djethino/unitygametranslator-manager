using System.Diagnostics;
using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Api;

/// <summary>What one case came to: the reply read by the chain's own reading, how long it took, and why there is no verdict when there is none.</summary>
/// <param name="Failure">Null when the reply is right; what is wrong with it otherwise. Null too when <see cref="Refusal"/> is set: nothing was judged.</param>
/// <param name="Refusal">Why the server gave nothing: it refused our request (the schema, a parameter), or said nothing. Null when it replied.</param>
/// <param name="SelfAssessment">For a case judged on its shape only (<see cref="SmartActionCase.Rating"/>): the model's own mark of its answer, out of 10, or null. Never a verdict.</param>
/// <param name="Requests">What the answer cost: one request, or more when the pass's own rules asked again (the mod's repairs of a line, another draw of an empty answer). Said beside the verdict.</param>
/// <param name="Redrawn">Why another draw was asked, when it was.</param>
public sealed record SmartCaseResult(SmartActionCase Case, string? Reply, string? Failure, string? Refusal, TimeSpan Elapsed, int? SelfAssessment = null, int Requests = 1, string? Redrawn = null, string? AnsweredBy = null, TimeSpan Loading = default, bool CostsOnly = false)
{
    public bool Right => Refusal is null && Failure is null;

    /// <summary>A wrong answer that loses or spoils text (not one that only costs time): what the red of a test means.</summary>
    public bool Loses => Failure is not null && !CostsOnly;
}

/// <summary>What an action's cases say together.</summary>
public enum ActionVerdict
{
    /// <summary>Every case was answered right.</summary>
    Holds,

    /// <summary>One case short of all of them: said, never counted as holding.</summary>
    Almost,

    /// <summary>Two cases or more were answered wrong.</summary>
    DoesNotHold,

    /// <summary>Every wrong answer is one the chain catches later, at the price of questions or texts kept for nothing: no text lost (<see cref="SmartActionCase.OnlyCosts"/>).</summary>
    CostsTime,

    /// <summary>The server took none of the questions: it does not take what the step asks for (a schema, a level). Nothing about the model.</summary>
    ServerRefused,

    /// <summary>The run stopped before this action's cases were asked.</summary>
    NotAsked,
}

/// <param name="Cases">The cases asked, in order; fewer than the action has when the run was stopped.</param>
/// <param name="Asked">How many cases the action has.</param>
/// <summary>
/// What a run of tests cost each model, read from its answers (user, 2026-11-26: « le temps total, le temps par modèle (chargement/utilisation), le nombre d'erreurs par
/// modèle x/y et retry » — and as many models as the actions were given).
/// </summary>
public sealed record ModelRunSummary(string Model, TimeSpan Loading, TimeSpan Answering, int Right, int Asked, int Retried, int CostTime = 0, int LoseText = 0)
{
    public static IReadOnlyList<ModelRunSummary> Of(IEnumerable<SmartCaseResult> cases) =>
        cases.Where(c => c.AnsweredBy is not null)
             .GroupBy(c => c.AnsweredBy!, StringComparer.Ordinal)
             .Select(g => new ModelRunSummary(g.Key,
                 TimeSpan.FromTicks(g.Sum(c => c.Loading.Ticks)),
                 TimeSpan.FromTicks(g.Sum(c => Math.Max(0, (c.Elapsed - c.Loading).Ticks))),
                 g.Count(c => c.Right), g.Count(), g.Count(c => c.Requests > 1), g.Count(c => c.Failure is not null && c.CostsOnly), g.Count(c => c.Loses)))
             .OrderByDescending(s => s.Asked).ToList();
}

public sealed record SmartActionResult(string Action, IReadOnlyList<SmartCaseResult> Cases, int Asked)
{
    /// <summary>
    /// 🔴 « Holds » is every case right — never one lucky answer (an action has at least two cases, <see cref="SmartActionCases"/>). One case
    /// short is « Almost »; a server that refused is no verdict on the model at all.
    /// </summary>
    public ActionVerdict Verdict =>
        Cases.Count == 0 ? ActionVerdict.NotAsked
        : Cases.Any(c => c.Refusal is not null) ? ActionVerdict.ServerRefused
        : Cases.Count < Asked ? ActionVerdict.NotAsked
        : Cases.All(c => c.Right) ? ActionVerdict.Holds
        : !Cases.Any(c => c.Loses) ? ActionVerdict.CostsTime
        : Cases.Count(c => !c.Right) == 1 ? ActionVerdict.Almost
        : ActionVerdict.DoesNotHold;
}

/// <summary>
/// RUNNING THE SMART'S CASES ON A MODEL — each case is put through the pass's OWN door (<see cref="PassModel.Ask"/>): the model and the level chosen
/// for its action, the step's instruction and schema, the model loaded as the pass loads it, an answer cut short asked once more, a line of the
/// translation asked the mod's way. The bench is the pass's path, never a request rebuilt beside it (rule: the bench is the game's path). Its
/// reply is judged by the step's own reading. The first refusal stops the run: a server that does not take what the step asks would only repeat it.
/// </summary>
public static class SmartActionRunner
{
    /// <summary>What a run costs, counted from the cases, before anybody starts it (see <see cref="ModelTestSuite.RunCost"/>).</summary>
    public static ModelTestSuite.RunCost Cost(IReadOnlyList<SmartActionCase> cases) =>
        // a case judged on its shape costs one request more: the model's mark of its own answer
        new(cases.Count, cases.Count + cases.Count(c => c.Rating is not null), cases.Count + cases.Count(c => c.Rating is not null),
            cases.Sum(c => c.Instruction.Length + c.Question.Length + c.Schema.Length + (c.Rating is { } r ? r.Source.Length * 2 : 0)));

    /// <param name="doorFor">The pass's door for a case's invented game (<see cref="SmartActionCase.Context"/>: the cases that read the game's language and those that write
    /// the target are asked of two), over the server and the choices to test (<see cref="PassModel"/>, with no wait: a server that is not there is said, never waited for).</param>
    /// <param name="probe">The probe the doors ask through: its last failure tells a request the server refused from an answer of the model's.</param>
    /// <param name="progress">Told each case's result as it comes.</param>
    /// <param name="loaded">The model the server holds now (the last one a run before answered with), or null: its questions are asked first.</param>
    public static async Task<IReadOnlyList<SmartActionResult>> RunAsync(Func<PassContext, PassModel> doorFor, AiServerProbe probe, IReadOnlyList<SmartActionCase> cases, CancellationToken ct = default, Action<SmartCaseResult>? progress = null,
                                                                        string? loaded = null)
    {
        var doors = new Dictionary<PassContext, PassModel>();
        PassModel DoorOf(SmartActionCase c) => doors.TryGetValue(c.Context, out var d) ? d : doors[c.Context] = doorFor(c.Context);
        // 🔴 the questions of one model together, the one already loaded first: an action asked of a general and a decision model swapped the server's models at each
        // change (user, 2026-11-26). Within a model the cases keep their written order; a case whose model is not chosen keeps its place (it is refused where it is asked).
        var modelOf = cases.ToDictionary(c => c, c => DoorOf(c).ModelIfChosen(c.Step) ?? "");
        var groups = modelOf.Values.Distinct(StringComparer.Ordinal).ToList();
        if (loaded is not null && groups.Remove(loaded)) groups.Insert(0, loaded);
        cases = cases.OrderBy(c => groups.IndexOf(modelOf[c])).ToList();
        var done = new Dictionary<string, List<SmartCaseResult>>(StringComparer.Ordinal);
        foreach (var action in cases.Select(c => c.Action).Distinct()) done[action] = new List<SmartCaseResult>();
        bool refused = false;
        foreach (var c in cases)
        {
            if (refused) break;
            ct.ThrowIfCancellationRequested();
            var clock = Stopwatch.StartNew();
            var model = DoorOf(c);
            var result = await Task.Run(() => Ask(model, probe, c), ct).ConfigureAwait(false) with { Elapsed = clock.Elapsed };
            done[c.Action].Add(result);
            progress?.Invoke(result);
            refused = result.Refusal is not null;
        }
        return done.Select(p => new SmartActionResult(p.Key, p.Value, cases.Count(c => c.Action == p.Key))).ToList();
    }

    /// <summary>
    /// One case through the pass's door. Its two named outcomes are what the pass itself does with them: a refusal (no model chosen, the server
    /// refused the request) is no verdict on the model; a question left without an answer is the model's when the model's answer could not be
    /// used, the server's otherwise.
    /// </summary>
    private static SmartCaseResult Ask(PassModel model, AiServerProbe probe, SmartActionCase c)
    {
        try
        {
            string reply = model.Ask(c.Step, c.Question);
            int requests = model.LastRequests;
            string? redrawn = model.LastRedrawn;
            string? answeredBy = model.LastAnsweredBy;
            var loading = model.LastLoading;
            string? failure = c.Judge(reply);
            bool costsOnly = failure is not null && c.OnlyCosts?.Invoke(reply) == true;
            // an answer nobody wrote the right words for is marked by the model, as the translation test marks its lines — only an answer of the right shape: a wrong shape needs no mark
            int? mark = failure is null && c.Rating is { } rating && rating.TextOf(reply) is { } text
                ? model.Rate(c.Step, rating.SourceLanguage, c.Context.TargetLanguage, rating.Source, text) : null;
            // read right after the answer and before the mark (which asks again): what THIS answer cost
            return new SmartCaseResult(c, reply, failure, null, TimeSpan.Zero, mark, Requests: Math.Max(1, requests), Redrawn: redrawn, AnsweredBy: answeredBy, Loading: loading, CostsOnly: costsOnly);
        }
        catch (PassRefused refused) { return new SmartCaseResult(c, null, null, refused.Reason, TimeSpan.Zero, AnsweredBy: model.LastAnsweredBy, Loading: model.LastLoading); }
        // the server refused the REQUEST (a schema, a parameter it does not take): the pass would leave every such question unanswered, and it says nothing of what the model knows
        catch (QuestionNotRecorded refusedRequest) when (probe.LastFailure is { Kind: AiFailureKind.Refused }) { return new SmartCaseResult(c, null, null, refusedRequest.Reason, TimeSpan.Zero, AnsweredBy: model.LastAnsweredBy, Loading: model.LastLoading); }
        catch (QuestionNotRecorded left) when (left.Final) { return new SmartCaseResult(c, null, "no usable answer: " + left.Reason, null, TimeSpan.Zero, AnsweredBy: model.LastAnsweredBy, Loading: model.LastLoading); }
        catch (QuestionNotRecorded left) { return new SmartCaseResult(c, null, null, left.Reason, TimeSpan.Zero, AnsweredBy: model.LastAnsweredBy, Loading: model.LastLoading); }
    }
}
