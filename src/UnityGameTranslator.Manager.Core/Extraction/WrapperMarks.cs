using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// A TEXT THE GAME WRAPS WHOLE in a pair of signs (`*Get up.*`, `«Back»`): the mark is the game's format, not part of what is said, and its translation comes back wrapped as it came. A model that
/// answers the words alone loses the mark — a stage direction shown as a plain line; the game's own wrapper is put back round the answer. Read from the text alone, never from a game: a pair is the same
/// sign on both sides (an opening and a closing bracket are no pair: a language writes its own brackets and quotations); a sign is any punctuation or symbol that is no bracket of the game's markup; there is a letter or a digit inside, none of the
/// pair, and no space at the inner edges.
/// </summary>
public static class WrapperMarks
{
    /// <summary>
    /// A sign that can wrap: any punctuation or symbol but a bracket of the game's markup and a QUOTATION mark (Pi, Pf, the two ASCII quotes). A quotation is written as the language writes it —
    /// « », „ “, 「 」 — so its translation changes the mark, and putting the source's back would be wrong.
    /// </summary>
    private static bool IsSign(char c)
    {
        if (char.IsSurrogate(c) || c is '{' or '}' or '[' or ']' or '<' or '>' or '\n' or '"' or '\'') return false;
        string category = UnicodeCategories.Of(c);
        return category[0] is 'P' or 'S' && category is not ("Pi" or "Pf");
    }

    /// <summary>The pair a text is wrapped whole in, or null.</summary>
    public static (char Open, char Close)? Of(string text)
    {
        if (text.Length < 3) return null;
        char open = text[0], close = text[^1];
        if (!IsSign(open) || open != close) return null;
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
