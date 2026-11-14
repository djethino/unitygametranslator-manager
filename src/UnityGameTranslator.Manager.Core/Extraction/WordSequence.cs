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

    /// <summary>Every match, the leftmost first, none overlapping the one before.</summary>
    public List<(int At, int Length)> Matches(string text)
    {
        var found = new List<(int At, int Length)>();
        for (int at = 0; at < text.Length; at++)
        {
            int n = MatchAt(text, at);
            if (n < 0) continue;
            found.Add((at, n));
            at += Math.Max(n, 1) - 1;
        }

        return found;
    }

    public bool IsMatch(string text)
    {
        for (int at = 0; at < text.Length; at++)
            if (MatchAt(text, at) >= 0) return true;
        return false;
    }
}
