using System.Text;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// WHAT A PROMPT MAY TAKE of a model's context, and how a text is counted against it. A question cut by the server is answered at random, so the count must never be below the truth.
///
/// Two ways, never mixed in one pass:
/// — <see cref="Bound"/> (the product's start): a text costs at most one token per UTF-8 byte — no tokenizer produces more tokens than bytes, whatever the script, so nothing is named;
/// — <see cref="Observed"/>: the same count scaled by what THIS server said the first prompt cost (<c>usage.prompt_tokens</c> over the bytes sent), a measured fact of this model and this game, never above the bound;
/// — <see cref="Prototype"/>: the prototype's own estimate (0.36 token per character, one per character from U+2E80), kept only so the questions recorded by the prototype can be replayed by the bench.
///   It names a range for one script and was measured on a Latin prompt: the product never uses it.
///
/// An <c>int</c> converts to the prototype's budget, so the bench and its checks, written with a context size, are unchanged.
/// </summary>
public sealed class PromptBudget
{
    /// <summary>The part of the context a prompt may take: the rest is the answer and what the model reasons with (the prototype's, not measured).</summary>
    public const double Share = 0.35;

    private const double PrototypeTokensPerChar = 0.36;
    private readonly double _tokensPerByte;
    private readonly bool _bytes;

    private PromptBudget(int contextTokens, double tokensPerByte, bool bytes)
    {
        ContextTokens = contextTokens;
        _tokensPerByte = tokensPerByte;
        _bytes = bytes;
    }

    public int ContextTokens { get; }

    /// <summary>The prototype's estimate (see the class).</summary>
    public static PromptBudget Prototype(int contextTokens) => new(contextTokens, 0, false);

    /// <summary>One token per byte: a majorant, whatever the script.</summary>
    public static PromptBudget Bound(int contextTokens) => new(contextTokens, 1.0, true);

    /// <summary>The bound scaled by a measured tokens-per-byte, never above one.</summary>
    public static PromptBudget Observed(int contextTokens, double tokensPerByte) => new(contextTokens, Math.Min(1.0, tokensPerByte), true);

    public static implicit operator PromptBudget(int contextTokens) => Prototype(contextTokens);

    /// <summary>Whether two budgets count the same way: what a window was cut with, against what the next one asks for.</summary>
    public bool IsSameAs(PromptBudget other) => ContextTokens == other.ContextTokens && _bytes == other._bytes && _tokensPerByte == other._tokensPerByte;

    /// <summary>Whether this counts by what a server measured (or the bound), not by the prototype's estimate.</summary>
    public bool IsMeasured => _bytes;

    /// <summary>What a prompt may cost, in tokens.</summary>
    public double Limit => ContextTokens * Share;

    /// <summary>What a line of facts may take, in the unit <see cref="Length"/> counts: characters for the prototype, bytes otherwise.</summary>
    public int Room => _bytes ? (int)(Limit / _tokensPerByte) : (int)(ContextTokens * Share / PrototypeTokensPerChar);

    /// <summary>A text's length in the unit of <see cref="Room"/>.</summary>
    public int Length(string text) => _bytes ? Encoding.UTF8.GetByteCount(text) : text.Length;

    /// <summary>A text's cost in tokens.</summary>
    public double Tokens(string text)
    {
        if (_bytes) return Encoding.UTF8.GetByteCount(text) * _tokensPerByte;
        double t = 0;
        foreach (char c in text) t += c < 0x2E80 ? PrototypeTokensPerChar : 1.0;
        return t;
    }
}
