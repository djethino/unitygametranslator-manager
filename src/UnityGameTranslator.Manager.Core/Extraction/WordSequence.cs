using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// WORDS IN ORDER, FOUND IN A TEXT without a regular expression: each word a literal start followed by word characters, the words joined by one space or by any run of spaces, and — when asked —
/// the whole not touching a word character or a sign of the game's term pair on either side. It answers what the runtime's `\p{L}\p{M}\p{Nd}\p{Pc}` class answered, with the project's Unicode
/// (<see cref="UnicodeCategories"/>, every plane, a surrogate pair read as ONE character: a letter outside the first plane is a word character here, and was none to the regular expression, which read
/// its two halves). A word character is a letter, a mark, a decimal digit or a joining punctuation: what no one has assigned is not.
/// Nothing backs up: a word character is never a space, so what each step takes is the only way it can go.
/// </summary>
public sealed class WordSequence
{
    /// <summary>One word: the starts it may have (the same word whose first letter is written in either case), and how many word characters may follow (negative: any number).</summary>
    public readonly record struct Part(IReadOnlyList<string> Starts, int MoreAtMost);

    private readonly IReadOnlyList<Part> _parts;
    private readonly bool _anySpace;
    private readonly bool _guarded;
    private readonly TermSyntax _syntax;

    /// <param name="parts">The words, in order.</param>
    /// <param name="anySpace">Between two words: any run of spaces (otherwise exactly one U+0020).</param>
    /// <param name="guarded">The whole must not be glued to a word character nor to a sign of <paramref name="syntax"/>.</param>
    public WordSequence(IReadOnlyList<Part> parts, bool anySpace, bool guarded, TermSyntax? syntax = null)
    {
        _parts = parts;
        _anySpace = anySpace;
        _guarded = guarded;
        _syntax = syntax ?? TermSyntax.None;
    }

    /// <summary>A letter, a mark, a decimal digit or a joining punctuation.</summary>
    public static bool IsWordCharacter(string category) => category[0] == 'L' || category[0] == 'M' || category == "Nd" || category == "Pc";

    /// <summary>The length (1 or 2) of the word character starting at <paramref name="i"/>, 0 when it is none.</summary>
    public static int WordAt(string s, int i)
    {
        if (i >= s.Length) return 0;
        return IsWordCharacter(UnicodeCategories.Of(s, i)) ? (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]) ? 2 : 1) : 0;
    }

    /// <summary>Whether the character that ends at <paramref name="end"/> (exclusive) is a word character.</summary>
    private static bool WordEndsAt(string s, int end)
    {
        if (end <= 0) return false;
        int i = end - 1;
        if (char.IsLowSurrogate(s[i]) && i > 0 && char.IsHighSurrogate(s[i - 1])) i--;
        return IsWordCharacter(UnicodeCategories.Of(s, i));
    }

    /// <summary>The length of the match that starts at <paramref name="at"/>, or -1.</summary>
    public int MatchAt(string text, int at)
    {
        if (_guarded && at > 0 && (WordEndsAt(text, at) || _syntax.IsDelimiter(text[at - 1]))) return -1;
        int i = at;
        for (int p = 0; p < _parts.Count; p++)
        {
            if (p > 0)
            {
                int spaces = 0;
                if (_anySpace) while (i < text.Length && KeyChars.IsSpace(text[i])) { i++; spaces++; }
                else if (i < text.Length && text[i] == ' ') { i++; spaces++; }
                if (spaces == 0) return -1;
            }

            int after = -1;
            foreach (var start in _parts[p].Starts)
                if (string.CompareOrdinal(text, i, start, 0, start.Length) == 0 && i + start.Length <= text.Length) { after = i + start.Length; break; }
            if (after < 0) return -1;
            i = after;
            for (int more = 0; _parts[p].MoreAtMost < 0 || more < _parts[p].MoreAtMost; more++)
            {
                int w = WordAt(text, i);
                if (w == 0) break;
                i += w;
            }
        }

        if (_guarded && i < text.Length && (WordAt(text, i) > 0 || _syntax.IsDelimiter(text[i]))) return -1;
        return i - at;
    }

    /// <summary>The starts the first word may have: a match begins with one of them, whatever else it holds. Empty for a sequence with no word.</summary>
    public IReadOnlyList<string> FirstStarts => _parts.Count == 0 ? Array.Empty<string>() : _parts[0].Starts;

    /// <summary>
    /// Whether every word of the sequence has, somewhere in the text, one of the starts it may have: what a match needs at the very least. A text that fails it holds no match and is not read
    /// place by place. Plain text comparison, nothing of a script: a word is found where its characters are, whatever they are.
    /// </summary>
    public bool CouldMatch(string text)
    {
        foreach (var part in _parts)
        {
            bool found = false;
            foreach (var start in part.Starts)
                if (text.Contains(start, StringComparison.Ordinal)) { found = true; break; }
            if (!found) return false;
        }

        return true;
    }

    /// <summary>The places where the first word may start, in order, each once: a match can only begin on one of them.</summary>
    private List<int> Candidates(string text)
    {
        if (_parts.Count == 0) return Enumerable.Range(0, text.Length).ToList();   // no word: a match of nothing at every place, as ever
        var places = new SortedSet<int>();
        foreach (var start in _parts[0].Starts)
        {
            for (int from = 0; from < text.Length; )
            {
                int at = text.IndexOf(start, from, StringComparison.Ordinal);
                if (at < 0 || at >= text.Length) break;
                places.Add(at);
                from = at + 1;
            }
        }

        return places.ToList();
    }

    /// <summary>Every match, the leftmost first, none overlapping the one before.</summary>
    public List<(int At, int Length)> Matches(string text)
    {
        var found = new List<(int At, int Length)>();
        if (!CouldMatch(text)) return found;
        int next = 0;
        foreach (int at in Candidates(text))
        {
            if (at < next) continue;
            int n = MatchAt(text, at);
            if (n < 0) continue;
            found.Add((at, n));
            next = at + Math.Max(n, 1);
        }

        return found;
    }

    public bool IsMatch(string text)
    {
        if (!CouldMatch(text)) return false;
        foreach (int at in Candidates(text))
            if (MatchAt(text, at) >= 0) return true;
        return false;
    }
}
