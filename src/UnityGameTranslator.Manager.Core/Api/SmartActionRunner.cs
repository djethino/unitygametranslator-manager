using System.Diagnostics;

namespace UnityGameTranslator.Manager.Core.Api;

/// <summary>What one case came to: the reply read by the chain's own reading, how long it took, and why there is no verdict when there is none.</summary>
/// <param name="Failure">Null when the reply is right; what is wrong with it otherwise. Null too when <see cref="Refusal"/> is set: nothing was judged.</param>
/// <param name="Refusal">Why the server gave nothing: it refused our request (the schema, a parameter), or said nothing. Null when it replied.</param>
public sealed record SmartCaseResult(SmartActionCase Case, string? Reply, string? Failure, string? Refusal, TimeSpan Elapsed)
{
    public bool Right => Refusal is null && Failure is null;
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

    /// <summary>The server took none of the questions: it does not take what the step asks for (a schema, a level). Nothing about the model.</summary>
    ServerRefused,

    /// <summary>The run stopped before this action's cases were asked.</summary>
    NotAsked,
}

/// <param name="Cases">The cases asked, in order; fewer than the action has when the run was stopped.</param>
/// <param name="Asked">How many cases the action has.</param>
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
        : Cases.Count(c => !c.Right) == 1 ? ActionVerdict.Almost
        : ActionVerdict.DoesNotHold;
}

/// <summary>
/// RUNNING THE SMART'S CASES ON A MODEL — each case is sent as its step sends it (the instruction in the system turn, the question in the
/// user turn, the schema, the level chosen for the action) and its reply judged by the step's own reading. The first refusal of the server
/// stops the run: if it does not take a response schema, asking the other cases would only repeat it.
/// </summary>
public static class SmartActionRunner
{
    /// <summary>What a run costs, counted from the cases, before anybody starts it (see <see cref="ModelTestSuite.RunCost"/>).</summary>
    public static ModelTestSuite.RunCost Cost(IReadOnlyList<SmartActionCase> cases) =>
        new(cases.Count, cases.Count, cases.Count, cases.Sum(c => c.Instruction.Length + c.Question.Length + c.Schema.Length));

    /// <param name="effortOf">The reasoning level chosen for an action (null: the model's own).</param>
    /// <param name="progress">Told each case's result as it comes.</param>
    public static async Task<IReadOnlyList<SmartActionResult>> RunAsync(AiServerProbe probe, string baseUrl, string model, IReadOnlyList<SmartActionCase> cases,
                                                                        Func<string, string?> effortOf, CancellationToken ct = default, string? apiKey = null,
                                                                        Action<SmartCaseResult>? progress = null)
    {
        var done = new Dictionary<string, List<SmartCaseResult>>(StringComparer.Ordinal);
        foreach (var action in cases.Select(c => c.Action).Distinct()) done[action] = new List<SmartCaseResult>();
        bool refused = false;
        foreach (var c in cases)
        {
            if (refused) break;
            ct.ThrowIfCancellationRequested();
            var clock = Stopwatch.StartNew();
            var answer = await probe.AskStructuredAsync(baseUrl, model, c.Instruction, c.Question, c.Schema, effortOf(c.Action), ct, apiKey).ConfigureAwait(false);
            clock.Stop();
            var result = answer.Reply is null
                ? new SmartCaseResult(c, null, null, answer.Refusal, clock.Elapsed)
                : new SmartCaseResult(c, answer.Reply, c.Judge(answer.Reply), null, clock.Elapsed);
            done[c.Action].Add(result);
            progress?.Invoke(result);
            refused = result.Refusal is not null;
        }
        return done.Select(p => new SmartActionResult(p.Key, p.Value, cases.Count(c => c.Action == p.Key))).ToList();
    }
}
