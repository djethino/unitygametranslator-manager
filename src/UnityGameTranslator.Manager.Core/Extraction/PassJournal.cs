using UnityGameTranslator.Manager.Core.Api;
using UnityGameTranslator.Manager.Core.Diagnostics;
using UnityGameTranslator.Manager.Core.Model;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// WHAT A STOPPED PASS LEAVES IN THE JOURNAL (<c>manager.log</c>): every end of a pass that is not its end — a question the server refused, an answer cut at its length, a game
/// that started, the person's stop, a phase left with questions unanswered — is one line with the step, the kind of action, the model, the fact and what the server said.
///
/// 🔴 It exists because a pass that stopped on a typed failure was only SAID to the screen: the failure is not an exception, so nothing that writes the exceptions of the program
/// saw it, and the file held nothing of what the person had read. One writer, so that no stop is told in two ways; never the key (<see cref="AiFailure"/> carries the address
/// without its query, and the body with the key taken out).
/// </summary>
public static class PassJournal
{
    private const string Topic = "SmartPass.Stopped";

    /// <summary>A question of a step could not be asked, or its answer was refused: the step, the model and level, and every fact the server gave.</summary>
    public static void Refused(string step, string? model, string? effort, string reason, AiFailure? failure)
    {
        string kind = SmartKinds.Of(PassSteps.Of(step)?.Kind ?? step)?.Label ?? step;
        string who = model is null ? "no model chosen" : $"model={model} level={effort ?? "recommended"}";
        string facts = failure is null ? "no request was sent" : failure.Account;
        Journal.Event(Topic, $"step={step} action=\"{kind}\" {who} | {facts} | told to the person: \"{reason}\"");
    }

    /// <summary>A question the server could not answer (empty, cut, refused, unreadable): nothing is recorded, the pass goes on to the next one. Every fact the server gave is here.</summary>
    public static void NoAnswer(string step, string model, string? effort, string reason, AiFailure failure)
    {
        string kind = SmartKinds.Of(PassSteps.Of(step)?.Kind ?? step)?.Label ?? step;
        Journal.Event("SmartPass.NoAnswer", $"step={step} action=\"{kind}\" model={model} level={effort ?? "recommended"} | {failure.Account} | the question stays unanswered: \"{reason}\"");
    }

    /// <summary>
    /// A reply came and cannot be read as the answer to its question: it is not recorded, the question stays unanswered, and the chain goes on. The reply is kept WHOLE here, with why it
    /// cannot be read — it is the only place a person can see what the model sent.
    /// </summary>
    public static void Unreadable(string step, string model, string effort, string why, string reply)
    {
        string kind = SmartKinds.Of(PassSteps.Of(step)?.Kind ?? step)?.Label ?? step;
        Journal.Event("SmartPass.ReplyNotRead", $"step={step} action=\"{kind}\" model={model} level={effort} | {why} | reply=\"{reply.Replace("\r", "\\r").Replace("\n", "\\n")}\"");
    }

    /// <summary>
    /// A line of the translation that every attempt left without a usable answer (refused by the socle's checks, or never answered): the line and its note whole, and how its attempts
    /// ended. The chain only counts it; this is the one place a person can see WHICH line it was.
    /// </summary>
    /// <summary>A question whose answer ran away or came back empty, asked once more as another draw.</summary>
    public static void Redrawn(string step, string model, string? effort, AiFailure first)
    {
        string kind = SmartKinds.Of(PassSteps.Of(step)?.Kind ?? step)?.Label ?? step;
        Journal.Event("SmartPass.Redrawn", $"step={step} action=\"{kind}\" model={model} level={effort ?? "recommended"} | {first.Account} | asked again at the repair temperature");
    }

    /// <summary>
    /// A closed question longer than what its decision model reads at once (its batch or its context), asked of the general model of the same kind instead (user, 2026-11-26). The ledger
    /// keeps the answer under the step's rule: what answered it is said here.
    /// </summary>
    public static void DecisionTooLong(string step, string decider, string general, AiFailure refused)
    {
        string kind = SmartKinds.Of(PassSteps.Of(step)?.Kind ?? step)?.Label ?? step;
        Journal.Event("SmartPass.DecisionTooLong", $"step={step} action=\"{kind}\" decision_model={decider} | {refused.Account} | asked of the general model {general}");
    }

    public static void LineLeft(string step, string model, string? effort, QuestionNotRecorded why)
    {
        string kind = SmartKinds.Of(PassSteps.Of(step)?.Kind ?? step)?.Label ?? step;
        string how = why.Message.Split('\n')[0];
        Journal.Event("SmartPass.LineLeft", $"step={step} action=\"{kind}\" model={model} level={effort ?? "recommended"} | {how} | question=\"{why.Asked.Replace("\r", "\\r").Replace("\n", "\\n")}\"");
    }

    /// <summary>A pass ended for a reason that is not a question: a game started, the memory, the person's stop, a phase left unanswered, a step not ready.</summary>
    public static void Ended(string how, string fact) => Journal.Event(Topic, $"{how} | {fact}");

    /// <summary>A pass paused for a game goes on by itself: the game it was paused for has closed and no other one runs.</summary>
    public static void Resumed(string gameOfThePass, string closedGame) =>
        Journal.Event("SmartPass.Resumed", $"{gameOfThePass} | the pass was paused for {closedGame}, which was closed; no game runs now");
}
