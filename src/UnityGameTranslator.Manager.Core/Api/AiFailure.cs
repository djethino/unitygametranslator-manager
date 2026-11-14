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
public sealed record AiFailure(AiFailureKind Kind, string Address, string Model, string? Said = null, int? Status = null, int Characters = 0)
{
    /// <summary>
    /// Whether the server cannot be asked again as things stand, so a pass stops: it is not there, it did not accept the key, it answered with a status that is not about our request, it cut an
    /// answer off. A refusal of the request and an empty answer belong to the question that was asked: the next one may go through.
    /// </summary>
    public bool StopsAPass => Kind is AiFailureKind.Unreachable or AiFailureKind.Answered or AiFailureKind.NotAccepted or AiFailureKind.Cut;

    /// <summary>The sentence the person reads: one fact, and what to do about it.</summary>
    public string Sentence => Kind switch
    {
        AiFailureKind.Unreachable => $"Cannot reach the AI server at {Address}. Check that it is running.",
        AiFailureKind.Refused => $"The AI server refused the request: {Ended(Said ?? "no reason given")}",
        AiFailureKind.Answered => Status is { } code
            ? $"The AI server answered {code}{(string.IsNullOrWhiteSpace(Said) ? "." : ": " + Ended(Said!))}"
            : "The AI server answered with an error.",
        AiFailureKind.NotAccepted => "The AI server did not accept the key. Check it in Mod defaults.",
        AiFailureKind.Cut => "The answer stopped before the end. Press Continue to ask again.",
        AiFailureKind.Empty => "The model returned an empty answer.",
        _ => "The AI server sent something that is not a chat answer.",
    };

    private static string Ended(string said)
    {
        string text = said.Trim();
        return text.EndsWith('.') || text.EndsWith('!') || text.EndsWith('?') ? text : text + ".";
    }
}
