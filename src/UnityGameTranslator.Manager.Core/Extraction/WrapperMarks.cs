using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// A TEXT THE GAME WRAPS WHOLE in a pair of signs (`*Get up.*`, `«Back»`): the mark is the game's format, not part of what is said, and its translation comes back wrapped as it came. A model that
/// answers the words alone loses the mark — a stage direction shown as a plain line; the game's own wrapper is put back round the answer. Read from the text alone, never from a game: a pair is the same
/// sign on both sides, or an opening one (Ps, Pi) and a closing one (Pe, Pf); a sign is any punctuation or symbol that is no bracket of the game's markup; there is a letter or a digit inside, none of the
/// pair, and no space at the inner edges.
/// </summary>
public static class WrapperMarks
{
    private static bool IsSign(char c) => UnicodeCategories.Of(c)[0] is 'P' or 'S' && !char.IsSurrogate(c) && c is not ('{' or '}' or '[' or ']' or '<' or '>' or '\n');

    private static bool Encloses(char open, char close)
    {
        if (open == close) return true;
        string o = UnicodeCategories.Of(open), c = UnicodeCategories.Of(close);
        return o is "Ps" or "Pi" && c is "Pe" or "Pf";
    }

    /// <summary>The pair a text is wrapped whole in, or null.</summary>
    public static (char Open, char Close)? Of(string text)
    {
        if (text.Length < 3) return null;
        char open = text[0], close = text[^1];
        if (!IsSign(open) || !IsSign(close) || !Encloses(open, close)) return null;
        string inner = text.Substring(1, text.Length - 2);
        if (KeyChars.IsSpace(inner[0]) || KeyChars.IsSpace(inner[^1]) || inner.IndexOf(open) >= 0 || inner.IndexOf(close) >= 0 || inner.IndexOfAny(new[] { '\n', '\r' }) >= 0) return null;
        return inner.Any(c => UnicodeCategories.Of(c)[0] is 'L' or 'N') ? (open, close) : null;
    }

    /// <summary>The answer wrapped as the text is when it is not already (what stands on its edges in place of the pair is taken off first); the answer itself when the text is no wrapped one or the answer already wears the pair.</summary>
    public static string Keep(string text, string answer)
    {
        if (Of(text) is not { } pair) return answer;
        string said = answer.TrimSpaces();
        if (said.Length >= 2 && said[0] == pair.Open && said[^1] == pair.Close) return answer;
        string inner = said;
        if (inner.Length > 0 && inner[0] == pair.Open) inner = inner.Substring(1);
        if (inner.Length > 0 && inner[^1] == pair.Close) inner = inner.Substring(0, inner.Length - 1);
        return inner.Length == 0 ? answer : pair.Open + inner.TrimSpaces() + pair.Close;
    }
}
