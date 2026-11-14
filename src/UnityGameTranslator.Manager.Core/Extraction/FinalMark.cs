using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// THE FINAL MARK: a text that ends a sentence with a mark (. ! ? । 。 ！) whose translation does not is asked ONCE more, by the same question, and the new answer is
/// kept when it ends with a mark. The model dropped the final mark in 3 to 6 % of the lines ending in ! or ? in French, up to a quarter in Hindi and Chinese
/// (measured by the prototype's punctuation bench: 73 of 80 lost marks back, none taken).
///
/// ⚠ What this pass can and cannot do is not measured on a FRESH pass: the prototype's figures are those of lines answered under an older instruction. At a temperature of 0
/// the same question may give the same answer; the pass costs one question for each flagged text and is said as such.
/// </summary>
public static class FinalMark
{
    /// <summary>What a repass is called in the key of its answer.</summary>
    public const string Name = "mark";

    /// <summary>
    /// Whether the text ends a sentence with a mark (other punctuation, Po), what WRAPS the end stepped over first with the spaces around it: closing and quoting punctuation
    /// (Pe, Pf, Pi — a language closes with either quote), the two ASCII quotes, and tags. So `…you."` and its answer `…vous. »` both end marked, and so does `LONESTAR !`; a slot's
    /// brace (`{[!v*0]}`) or a quote opening a fragment is no mark.
    /// </summary>
    public static bool EndsMarked(string s)
    {
        int end = s.Length;
        while (end > 0)
        {
            char c = s[end - 1];
            if (KeyChars.IsSpace(c) || c is '"' or '\'' || UnicodeCategories.Of(c.ToString(), 0) is "Pe" or "Pf" or "Pi") { end--; continue; }
            if (c == '>' && TagStart(s, end) is { } start) { end = start; continue; }
            break;
        }

        return end > 0 && UnicodeCategories.Of(s[end - 1].ToString(), 0) == "Po";
    }

    /// <summary>Where the tag that ends at <paramref name="end"/> begins, when what ends there is `&lt;/?letter…&gt;` holding no angle bracket; else null.</summary>
    private static int? TagStart(string s, int end)
    {
        int open = s.LastIndexOf('<', end - 1);
        if (open < 0) return null;
        for (int i = open + 1; i < end - 1; i++)
            if (s[i] is '<' or '>') return null;
        int first = open + 1 < end && s[open + 1] == '/' ? open + 2 : open + 1;
        return first < end - 1 && s[first] is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') ? open : null;
    }

    /// <summary>The texts whose answer lost the source's final mark, in the order they are asked again (by their letters).</summary>
    /// <param name="line">The translation of a text, or null.</param>
    /// <param name="wasAskedWithANote">A text asked with a note is left as it is: asked bare again it would lose that note.</param>
    public static IReadOnlyList<string> Lost(IEnumerable<string> keys, Func<string, bool> isDerived, Func<string, string?> line, Func<string, bool> wasAskedWithANote) =>
        keys.Where(k => !isDerived(k) && EndsMarked(k) && line(k) is { } l && l != k && !EndsMarked(l) && !wasAskedWithANote(k)).OrderBy(k => k, StringComparer.Ordinal).ToList();

    /// <summary>The answer kept: the new one when it ends with a mark (trimmed), else none.</summary>
    public static string? Kept(string? now) => now is not null && EndsMarked(now) ? now.TrimSpaces() : null;
}
