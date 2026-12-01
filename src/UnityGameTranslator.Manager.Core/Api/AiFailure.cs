namespace UnityGameTranslator.Manager.Core.Api;

/// <summary>What went wrong with a request to an AI server: the fact, never a guess at its cause.</summary>
public enum AiFailureKind
{
    /// <summary>Nothing answered at the address: refused, no such host, a connection that never opened.</summary>
    Unreachable,

    /// <summary>The server said no to the request itself (a field it does not take, a shape it cannot answer in).</summary>
    Refused,

    /// <summary>The server answered with a status that is not about our request (not found, overloaded, broken).</summary>
    Answered,

    /// <summary>The server did not accept the key.</summary>
    NotAccepted,

    /// <summary>The answer began and did not end: the connection closed or dropped before the end of it.</summary>
    Cut,

    /// <summary>The server answered and there was nothing in it.</summary>
    Empty,

    /// <summary>The model stopped at its length limit: what came is the beginning of an answer.</summary>
    Truncated,

    /// <summary>The server answered with something that is not a chat answer.</summary>
    Unreadable,
}

/// <summary>
/// ONE FAILED REQUEST, as the person reads it: a fact and, in the same sentence, the way out. Known where it happens (<see cref="AiServerProbe"/>) and carried whole to the screen: a
/// server that is not there, one that said no, one that was cut off and one that said nothing are four different things to do, and « no answer » told them all the same.
/// </summary>
/// <param name="Kind">Which fact.</param>
/// <param name="Address">The server's address, as it is shown (no key, no query).</param>
/// <param name="Model">The model asked.</param>
/// <param name="Said">What the server said, cut short, when it said something.</param>
/// <param name="Status">The status of its answer, when there was one.</param>
/// <param name="Characters">How much of the answer had arrived when it was cut.</param>
/// <param name="Screen">The screen that holds this server's address and key, when a pass asked (it is « Smart defaults » when the person gave the smart a server of its own, « Mod defaults » otherwise); null elsewhere, where the sentence names no screen and offers no `Continue`.</param>
/// <param name="Body">What the server sent back whole when it refused or answered with something else (the journal keeps it; <paramref name="Said"/> is the part a person reads), key removed.</param>
/// <param name="ReasoningCharacters">How much the model reasoned before it answered, in characters (0: none was sent, or the server does not send it).</param>
/// <param name="FinishReason">Why the model stopped, as the server named it (`stop`, `length`…), when it said.</param>
public sealed record AiFailure(AiFailureKind Kind, string Address, string Model, string? Said = null, int? Status = null, int Characters = 0, string? Screen = null, string? Body = null, string? FinishReason = null, int ReasoningCharacters = 0)
{
    /// <summary>
    /// The failure as the JOURNAL keeps it: every fact the server gave, in one line, none of it cut to fit a screen. Never the key (the address is the one the person sees: no query).
    /// </summary>
    public string Account
    {
        get
        {
            var parts = new List<string> { $"kind={Kind}", $"server={Address}", $"model={Model}" };
            if (Status is { } code) parts.Add($"http={code}");
            if (FinishReason is not null) parts.Add($"finish_reason={FinishReason}");
            if (Kind is AiFailureKind.Cut or AiFailureKind.Truncated or AiFailureKind.Empty) parts.Add($"characters_written={Characters} characters_reasoned={ReasoningCharacters}");
            if (Body is not null) parts.Add($"server_said={Quoted(Body)}");
            else if (Said is not null) parts.Add($"server_said={Quoted(Said)}");
            return string.Join(" ", parts);
        }
    }

    private static string Quoted(string text) => "\"" + text.Replace("\r", "\\r").Replace("\n", "\\n") + "\"";

    /// <summary>
    /// Whether the server cannot be asked again as things stand, so a pass stops: it is not there (after the one more try), it did not accept the key, it answered with a status that is not about our
    /// request. What belongs to the QUESTION asked — a refusal of the request, an empty answer, one cut at its length or in the middle, one that cannot be read — is a question without an answer: it is
    /// noted, the next one is asked (what the prototype did: it said « unreadable answer » and went on).
    /// </summary>
    public bool StopsAPass => Kind is AiFailureKind.Unreachable or AiFailureKind.Answered or AiFailureKind.NotAccepted;

    /// <summary>The fact of an answer cut with nothing reasoned: the question and its answer filled the window the server gave the model. Read back from a ledger to ask such a question in parts.</summary>
    public const string DidNotFit = "The question and its answer did not fit in the model's context window on the AI server.";

    /// <summary>The sentence the person reads: one fact, and what to do about it.</summary>
    public string Sentence => Kind switch
    {
        AiFailureKind.Unreachable => $"Cannot reach the AI server at {Address}. Check that it is running.",
        AiFailureKind.Refused => $"The AI server refused the request: {Ended(Said ?? "no reason given")}",
        AiFailureKind.Answered => Status is { } code
            ? $"The AI server answered {code}{(string.IsNullOrWhiteSpace(Said) ? "." : ": " + Ended(Said!))}"
            : "The AI server answered with an error.",
        AiFailureKind.NotAccepted => Screen is { } keys ? $"The AI server did not accept the key. Check it in {keys}." : "The AI server did not accept the key.",
        // no sentence names a button: which one the page offers (Start, Continue) is the page's to say
        AiFailureKind.Cut => "The answer stopped before the end.",
        AiFailureKind.Truncated when Characters == 0 && ReasoningCharacters > 0 => Screen is null
            ? $"The model spent its whole answer reasoning ({ReasoningCharacters:N0} characters) and wrote nothing."
            : $"The model spent its whole answer reasoning ({ReasoningCharacters:N0} characters) and wrote nothing. Lower its reasoning level or choose another model for this step in Smart defaults.",
        // nothing reasoned and the answer cut: the question and its answer filled the context window the server gave the model — the reasoning level has nothing to do with it
        AiFailureKind.Truncated when ReasoningCharacters == 0 => Screen is null
            ? DidNotFit
            : DidNotFit + " Give the model a larger context on the server, or choose another model for this step in Smart defaults.",
        AiFailureKind.Truncated => Screen is null ? "The answer was cut at its length limit." : "The answer was cut at its length limit. Lower the reasoning level or choose another model for this step in Smart defaults.",
        // the same question at temperature 0 may come back empty again: a model that cannot answer in this shape
        AiFailureKind.Empty when ReasoningCharacters > 0 => Screen is null
            ? $"The model reasoned ({ReasoningCharacters:N0} characters) and wrote nothing."
            : $"The model reasoned ({ReasoningCharacters:N0} characters) and wrote nothing. Change the model or its reasoning level for this step in Smart defaults.",
        AiFailureKind.Empty => Screen is null ? "The model returned an empty answer." : "The model returned an empty answer. Change the model or its level for this step in Smart defaults.",
        _ => Screen is { } where ? $"The AI server sent something that is not a chat answer. Check the server address in {where}." : "The AI server sent something that is not a chat answer.",
    };

    private static string Ended(string said)
    {
        string text = said.Trim();
        return text.EndsWith('.') || text.EndsWith('!') || text.EndsWith('?') ? text : text + ".";
    }
}
