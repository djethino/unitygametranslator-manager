using System.Text.RegularExpressions;
using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// WHETHER A TRANSLATION HOLDS A WORD OR A NAME of the file: its words in order, case aside (<see cref="Names.Fold(string)"/>), each the start of a word there, at a word edge as the socle reads one
/// (<see cref="WordGlue"/>: between two letters of a script that spaces its words, there is no edge; between two ideographs there is) — so an inflected form holds it
/// (« Cœurs de reproduction » holds « Cœur de reproduction »; compared as one string, a sample refused the right name of 13 plural lines). A word of six
/// letters or more may also change its last two: a verb's ending is inflection too (« puis se détruit » holds *Détruire*) — a shorter word stays whole
/// (`Bleu` is not `Blanc`). The two figures are the prototype's, not measured; no language's endings are written. What it does not find: a word
/// that takes its prefix glued (Arabic « بالمفتاح » for « المفتاح »), or an ending longer than the tolerance (Finnish, Turkish): the socle's own finding (<see cref="LinkFinding.WrittenIn"/>)
/// does not find them either, it asks the file's recorded forms.
/// </summary>
public static class TextHolds
{
    /// <summary>The inside of a character class: a letter, a mark, a digit, a joining punctuation (`\w` with every mark).</summary>
    public const string WordClass = @"\p{L}\p{M}\p{Nd}\p{Pc}";

    private static bool IsWord(char c) => UnicodeCategories.Of(c.ToString(), 0) is "Lu" or "Ll" or "Lt" or "Lm" or "Lo" or "Mn" or "Mc" or "Co";

    private static readonly Regex Markup = new(@"<[^<>]*>|\[![^\]]*\]", RegexOptions.CultureInvariant);

    /// <summary>
    /// The text as a reader sees it: no tag and no slot (a word written INSIDE one, `red` of `&lt;color=red&gt;`, is not text), the apostrophe one mark, every letter as its capital. A tag is
    /// not a word edge of its own any more (the socle reads `&lt;`, `&gt;`, `#`, `☆` as edges by Unicode's word data), so this no longer stands in for the edge: it only keeps the markup's
    /// own letters out.
    /// </summary>
    private static string Plain(string s) => Names.Fold(Markup.Replace(s, " ").Replace('’', '\'').Replace('ʼ', '\''));

    private static string Start(string w) =>
        Regex.Escape(w.Length >= 6 && IsWord(w[^1]) && IsWord(w[^2]) ? w.Substring(0, w.Length - 2) : w);

    public static bool Holds(string text, string word)
    {
        // the typographic apostrophe is the same mark to a reader (« Modules d’échange » holds « Module d'Échange »)
        text = Plain(text);
        var words = Plain(word).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return false;
        var pattern = new Regex(string.Join(@"\s+", words.Select(w => Start(w) + "[" + WordClass + "]*")), RegexOptions.CultureInvariant);
        for (var m = pattern.Match(text); m.Success; m = pattern.Match(text, m.Index + 1))
            if (WordGlue.EdgeBefore(text, m.Index)) return true;
        return false;
    }
}
