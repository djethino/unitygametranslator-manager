using System.Text;
using System.Text.RegularExpressions;
using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// A TEXT IN CAPITALS ASKED IN SMALL LETTERS, its answer given back in capitals. A model reads a word in capitals in pieces it knows badly (`WIND-UP KEY` « CLOCHE À RESSORT »
/// beside `Wind-Up Key` « Clé de remontage », `LUNCH BOX` « PAK »). Measured by the prototype on one game: of 185 texts in capitals with a twin in another case, 19 → 117
/// translated as the twin, about 95 answers repaired for about 10 lost — the losses an ordinary word the twin also misreads.
///
/// The answer asked in small letters replaces the earlier one unless it is none, or it lost the text's FORM (its marks, its runs of spaces), or the game's SENTENCES that
/// cite the text write the earlier translation more often than the new one. Which letters are capitals is Unicode's: a script without case has no text in capitals.
/// A text of ONE word is asked in small letters only when the game writes that word in small letters somewhere — the proof it is a word of the language; without it it is a
/// code or an acronym the small letters turn into an ordinary word (`AO` « 啊 »).
/// </summary>
public static class CapitalsRepass
{
    /// <summary>What a repass is called in the key of its answer.</summary>
    public const string Name = "small";

    /// <summary>What is no letter of the text's words: a tag, a slot of the key, a protected token, a format hole.</summary>
    private static readonly Regex NoLetters = new(@"<[^<>]*>|\[![A-Za-z]+\*[0-9]+\]|\{[^{}]*\}", RegexOptions.Compiled);

    private static readonly Regex Slots = new(@"\[![A-Za-z]+\*[0-9]+\]|<[^<>]*>", RegexOptions.Compiled);

    private static string Category(char c) => UnicodeCategories.Of(c.ToString(), 0);

    /// <summary>
    /// A text WRITTEN in capitals: every letter outside its markup a capital, two at least. A letter without case (a script without case, Lo/Lm) makes it no text in capitals:
    /// a Chinese text holding `(II型)` or `WSAD` is not written in capitals.
    /// </summary>
    public static bool AllCapitals(string text)
    {
        int upper = 0;
        foreach (char c in NoLetters.Replace(text, " "))
            switch (Category(c))
            {
                case "Lu" or "Lt": upper++; break;
                case "Ll" or "Lo" or "Lm": return false;
            }
        return upper >= 2;
    }

    /// <summary>The text's letters in small letters or capitals (invariant case mapping), its markup untouched.</summary>
    public static string CaseOutsideMarkup(string text, bool upper)
    {
        var sb = new StringBuilder();
        int at = 0;
        foreach (Match m in NoLetters.Matches(text))
        {
            string part = text.Substring(at, m.Index - at);
            sb.Append(upper ? Names.Fold(part) : Casing.Lower(part)).Append(m.Value);
            at = m.Index + m.Length;
        }

        string rest = text.Substring(at);
        return sb.Append(upper ? Names.Fold(rest) : Casing.Lower(rest)).ToString();
    }

    internal static string Fold(string s) => Names.Fold(s.TrimSpaces().Replace('’', '\'').Replace('ʼ', '\''));

    /// <summary>Each punctuation or symbol of a text, in order, markup aside (the hyphen and the apostrophes are no mark here).</summary>
    private static string Marks(string s) =>
        string.Concat(Slots.Replace(s, "").Where(c => Category(c) is { } k && (k[0] == 'P' || k[0] == 'S') && c != '\'' && c != '’' && c != '-'));

    private static int Runs(string s) => Regex.Matches(s, "[ \t]{2,}").Count;

    /// <summary>A text's words, in order, as whole words of another text — in any case: both are read as their capitals (<see cref="Names.Fold(string)"/>), the socle's one answer to « the same, case aside ».</summary>
    internal sealed class WholeWordsMatcher
    {
        private readonly Regex _pattern;

        public WholeWordsMatcher(string s, TermSyntax? syntax)
        {
            string signs = (syntax ?? TermSyntax.None).ClassChars;
            _pattern = new("(?<![" + TextHolds.WordClass + signs + "])" + string.Join(@"\s+", Names.Fold(s).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(Regex.Escape)) + "(?![" + TextHolds.WordClass + signs + "])",
                RegexOptions.CultureInvariant);
        }

        public bool IsMatch(string text) => _pattern.IsMatch(Names.Fold(text));
    }

    internal static WholeWordsMatcher WholeWords(string s, TermSyntax? syntax = null) => new(s, syntax);

    /// <summary>The words of the game written in small letters somewhere: the proof a one-word text in capitals is a word of the language.</summary>
    public static HashSet<string> SmallWords(IEnumerable<string> keys)
    {
        var words = new HashSet<string>(StringComparer.Ordinal);
        foreach (var k in keys)
            foreach (Match w in Regex.Matches(NoLetters.Replace(k, " "), @"(?:\p{L}\p{M}*){1,}"))
                if (w.Value.Any(c => Category(c) == "Ll")) words.Add(Casing.Lower(w.Value)!);
        return words;
    }

    /// <summary>A text of one word that the game never writes in small letters: no evidence it is a word, so it is not asked in small letters.</summary>
    public static bool NoSmallUse(string key, HashSet<string> smallWords)
    {
        var words = Regex.Matches(NoLetters.Replace(key, " "), @"(?:\p{L}\p{M}*){1,}");
        return words.Count == 1 && !smallWords.Contains(Casing.Lower(words[0].Value)!);
    }

    /// <summary>The texts in capitals that have an answer and are not derived, in the order of the extraction.</summary>
    public static IReadOnlyList<string> Candidates(IEnumerable<string> keys, Func<string, bool> isDerived, Func<string, string?> line) =>
        keys.Where(k => !isDerived(k) && AllCapitals(k) && line(k) is not null).ToList();

    /// <summary>What is asked: the text, its tokens protected, in small letters; the note joined after it (`text` + mark + `note`) as the answer is kept.</summary>
    public static string Payload(string sentInSmall, string? note) => note is null ? sentInSmall : sentInSmall + LineQuestion.NoteMark + note;

    /// <summary>
    /// Why the answer asked in small letters is NOT taken, or null when it is. Read: the earlier answer, the new one and what the game's sentences that cite the text write.
    /// </summary>
    /// <param name="citing">The answers of the game's OTHER texts that hold this one as whole words, in any case (apostrophes plain).</param>
    /// <param name="held">What the sentences say, for the row of the report: how many cite it, how many hold the earlier answer and the new one.</param>
    public static string? WhyNot(string key, string before, string? fromSmall, IReadOnlyList<string> citing, out string? held)
    {
        held = null;
        if (fromSmall is null) return "no answer";
        // a text the earlier answer KEPT as written: the model read a code, an acronym, a name in capitals; asked in small letters it translated it
        if (Fold(before) == Fold(key) && Fold(fromSmall) != Fold(key)) return "kept as written";
        string m = Marks(fromSmall);
        if (m != Marks(key) && m != Marks(before)) return "marks";
        // the text's runs or the earlier answer's: a double space typed by mistake is no layout
        if (Runs(fromSmall) != Runs(key) && Runs(fromSmall) != Runs(before)) return "spaces";
        if (Fold(fromSmall) == Fold(before)) return null;

        // when one translation holds the other (`HORLOGE`, « TOUR DE L'HORLOGE »), a sentence writing the longer counts for the longer only
        string b2 = before.TrimSpaces().Replace('’', '\''), n2 = fromSmall.TrimSpaces().Replace('’', '\'');
        var rBefore = WholeWords(b2);
        var rNew = WholeWords(n2);
        bool newHoldsBefore = rBefore.IsMatch(n2), beforeHoldsNew = rNew.IsMatch(b2);
        int heldBefore = citing.Count(l => rBefore.IsMatch(l) && !(newHoldsBefore && rNew.IsMatch(l)));
        int heldNew = citing.Count(l => rNew.IsMatch(l) && !(beforeHoldsNew && rBefore.IsMatch(l)));
        held = $"{citing.Count} sentences cite it: {heldBefore} hold the earlier, {heldNew} the new";
        return heldBefore > heldNew ? $"sentences ({heldBefore} hold the earlier one, {heldNew} the new)" : null;
    }

    /// <summary>The answers of the other texts of the game that hold this text as whole words, in any case.</summary>
    public static IReadOnlyList<string> Citing(string key, IReadOnlyList<string> keys, Func<string, string?> line, TermSyntax? syntax = null)
    {
        var citing = WholeWords(key.TrimSpaces(), syntax);
        return keys.Where(k => Fold(k) != Fold(key) && citing.IsMatch(k)).Select(line).Where(t => t is not null).Select(t => t!.Replace('’', '\'')).ToList();
    }

    /// <summary>Whether two answers are the same text once folded: what decides that an answer changed.</summary>
    public static bool SameAnswer(string a, string b) => Fold(a) == Fold(b);
}
