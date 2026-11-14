using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>The pair of signs a game writes its terms between, with what measured it: the texts they wrap inside a line, and how many of those the game also writes alone.</summary>
public sealed record TermDelimiter(char Open, char Close, int Wrapped, int Alone)
{
    public TermSyntax Syntax => TermSyntax.Between(Open, Close);
}

/// <summary>
/// WHERE A GAME WRITES ITS TERMS, found on its own texts and never assumed. A term is a text the game writes ALONE (it is a text of its own) and also puts, between a pair of signs, inside other
/// lines (`Pick from [!v*0] *Overclock* and…` and `Overclock`). A pair of signs (any of Unicode's punctuation or symbols: the same on both sides, or an opening one and a closing one) is the game's delimiter when the
/// texts it wraps inside lines — a letter inside, no space at its edges, no bracket, no line break — are almost all texts the game also writes alone: ordinary punctuation (quotes, parentheses,
/// stage directions between `*…*`) wraps texts that are no entry of the file. A game's own tokens (`#PlayerName#`) are taken out first: they are the tokens' business.
///
/// The three figures — at least <see cref="MinAlone"/> wrapped texts that are also alone, at least <see cref="MinShare"/> of the wrapped ones, a wrapped text no longer than <see cref="Reach"/> —
/// are NOT founded: they separate the eight files the prototype was measured on (the only pair above 0.9 is the one the game writes its terms in, the nearest ordinary punctuation 0.78), and nothing else.
/// </summary>
public static class TermDelimiters
{
    /// <summary>How many wrapped texts must also be written alone (not founded).</summary>
    public const int MinAlone = 20;

    /// <summary>The share of the wrapped texts that must also be written alone (not founded).</summary>
    public const double MinShare = 0.9;

    /// <summary>How far a closing sign may stand from the opening one, in characters (not founded): a term is short.</summary>
    public const int Reach = 60;

    private static bool IsSign(char c)
    {
        string category = UnicodeCategories.Of(c);
        return category[0] == 'P' || category[0] == 'S';
    }

    /// <summary>A pair that can enclose: the same sign on both sides, or an opening one (Ps, Pi) and a closing one (Pe, Pf). `:` and `&amp;` around the name in a record (`Temp:Name&amp;Male;…`) are neither.</summary>
    private static bool Encloses(char open, char close)
    {
        if (open == close) return true;
        string o = UnicodeCategories.Of(open), c = UnicodeCategories.Of(close);
        return o is "Ps" or "Pi" && c is "Pe" or "Pf";
    }

    private static bool IsBracket(char c) => c is '{' or '}' or '[' or ']' or '<' or '>' or '\n';

    /// <summary>The game's pair, or null when none qualifies. Of two that qualify, the one with more texts also written alone.</summary>
    /// <param name="keys">The texts of the game.</param>
    /// <param name="tokens">The game's own tokens, signs included (`#PlayerName#`): never a term.</param>
    public static TermDelimiter? Find(IReadOnlyCollection<string> keys, IEnumerable<string> tokens)
    {
        var alone = new HashSet<string>(keys, StringComparer.Ordinal);
        var known = new HashSet<string>(tokens, StringComparer.Ordinal);
        var wrapped = new Dictionary<(char Open, char Close), HashSet<string>>();

        foreach (var key in keys)
            for (int i = 0; i + 2 < key.Length; i++)
            {
                char open = key[i];
                if (!IsSign(open) || IsBracket(open)) continue;
                for (int p = i + 1; p < key.Length && p - i <= Reach; p++)
                {
                    char c = key[p];
                    if (IsBracket(c)) break;
                    if (!IsSign(c)) continue;
                    // a closing sign: the same sign again ends the stretch; another sign is a candidate for the pair
                    string inner = key.Substring(i + 1, p - i - 1);
                    bool whole = i == 0 && p == key.Length - 1;
                    if (Encloses(open, c) && inner.Length > 0 && !whole && inner == inner.TrimSpaces() && TextChars.HasWordCharacter(inner) && !known.Contains(open + inner + c))
                    {
                        if (!wrapped.TryGetValue((open, c), out var set)) wrapped[(open, c)] = set = new HashSet<string>(StringComparer.Ordinal);
                        set.Add(inner);
                    }

                    if (c == open) break;
                }
            }

        TermDelimiter? best = null;
        foreach (var ((open, close), texts) in wrapped.OrderBy(p => p.Key.Open).ThenBy(p => p.Key.Close))
        {
            int also = texts.Count(alone.Contains);
            if (also < MinAlone || also < MinShare * texts.Count) continue;
            if (best is null || also > best.Alone) best = new TermDelimiter(open, close, texts.Count, also);
        }

        return best;
    }
}
