using System.Text.RegularExpressions;
using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// WHETHER A TRANSLATION HOLDS A WORD OR A NAME of the file: its words in order, case aside, each the start of a word there — so an inflected form holds it
/// (« Cœurs de reproduction » holds « Cœur de reproduction »; compared as one string, a sample refused the right name of 13 plural lines). A word of six
/// letters or more may also change its last two: a verb's ending is inflection too (« puis se détruit » holds *Détruire*) — a shorter word stays whole
/// (`Bleu` is not `Blanc`). No language's endings are written.
/// </summary>
public static class TextHolds
{
    /// <summary>The inside of a character class: a letter, a mark, a digit, a joining punctuation (`\w` with every mark).</summary>
    public const string WordClass = @"\p{L}\p{M}\p{Nd}\p{Pc}";

    private static bool IsWord(char c) => UnicodeCategories.Of(c.ToString(), 0) is "Lu" or "Ll" or "Lt" or "Lm" or "Lo" or "Mn" or "Mc" or "Co";

    private static string Plain(string s) => s.Replace('’', '\'').Replace('ʼ', '\'');

    private static string Start(string w) =>
        Regex.Escape(w.Length >= 6 && IsWord(w[^1]) && IsWord(w[^2]) ? w.Substring(0, w.Length - 2) : w);

    public static bool Holds(string text, string word)
    {
        // the typographic apostrophe is the same mark to a reader (« Modules d’échange » holds « Module d'Échange »)
        text = Plain(text);
        var words = Plain(word).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return false;
        string pattern = "(?<![" + WordClass + "])" + string.Join(@"\s+", words.Select(w => Start(w) + "[" + WordClass + "]*"));
        return Regex.IsMatch(text, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }
}
