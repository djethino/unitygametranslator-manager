using UnityGameTranslator.Common;
using System.Text.RegularExpressions;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// THE SAME TEXT IN ANOTHER CASE (`LUNCH BOX`, `Lunch Box`, `lunch box`): each asked alone, one came back « PAK » beside « gemmes », « GEMMES » — a text in capitals, or one word, has no capital
/// the name rules can read. The variants of a text by case alone (Unicode case mapping, invariant; a script without case has no variants) are compared; when MORE THAN HALF of those
/// translated give one translation (case aside), at least two, each other variant is asked again, shown how the others are translated.
///
/// Never rewritten by a rule: lower-casing a translation is wrong in a language whose nouns take capitals, and the same letters can be two words (`May`, `may`) — the model decides whether it
/// names the same thing and writes the case its language gives it. Its answer is kept only when it is that translation, case aside, in its own text's case. No majority, no question.
/// Only an ODD translation is asked again: one that NO sentence of the game citing the text (any case, as whole words) writes, when another variant's translation is written by most of them;
/// a translation some sentences use is a reading of its own. With no sentence holding any of them, the variants' majority decides.
/// </summary>
public static class CaseVariantsRepass
{
    /// <summary>Asked, and kept among those asked.</summary>
    public sealed record Counts(int Asked, int Kept);

    /// <summary>A text has case when its small form or its capital form is another text: a script without case has none, so no variants.</summary>
    private static bool HasCase(string k) => Casing.Lower(k) != k || Names.Fold(k) != k;

    /// <param name="lines">The translations; the ones kept are written into it as the groups go, so a later group reads what an earlier one changed.</param>
    /// <param name="ask">A text and its note to the answer, or null.</param>
    public static Counts Run(IReadOnlyList<string> keys, Func<string, bool> isDerived, Dictionary<string, string> lines, string targetLanguage, Func<string, string, string?> ask, TermSyntax? syntax = null)
    {
        int asked = 0, kept = 0;
        string? Line(string k) => lines.TryGetValue(k, out var t) ? t : null;

        foreach (var group in keys.Where(k => !isDerived(k) && HasCase(k)).GroupBy(CapitalsRepass.Fold, StringComparer.Ordinal).Where(g => g.Count() >= 2).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var given = group.Select(k => (Key: k, Answer: Line(k))).ToList();
            var votes = given.Where(v => v.Answer is not null && CapitalsRepass.Fold(v.Answer) != CapitalsRepass.Fold(v.Key)).GroupBy(v => CapitalsRepass.Fold(v.Answer!), StringComparer.Ordinal)
                .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).ToList();
            if (votes.Count == 0) continue;

            var citingRegex = CapitalsRepass.WholeWords(group.Key, syntax);
            var citingLines = keys.Where(k => CapitalsRepass.Fold(k) != group.Key && citingRegex.IsMatch(k)).Select(Line).Where(t => t is not null)
                .Select(t => t!.Replace('’', '\'').Replace('ʼ', '\'')).ToList();
            var heldBy = votes.ToDictionary(g => g.Key, g => { var r = CapitalsRepass.WholeWords(g.Key, syntax); return citingLines.Count(t => r.IsMatch(t)); }, StringComparer.Ordinal);
            int HeldOf(string? answer) => answer is not null && heldBy.TryGetValue(CapitalsRepass.Fold(answer), out int n) ? n : 0;

            IGrouping<string, (string Key, string? Answer)> winner;
            if (heldBy.Values.Any(n => n > 0))
            {
                var ranked = heldBy.OrderByDescending(p => p.Value).ToList();
                if (ranked.Count > 1 && ranked[1].Value == ranked[0].Value) continue;
                winner = votes.First(g => g.Key == ranked[0].Key);
            }
            else
            {
                int voters = votes.Sum(g => g.Count());
                winner = votes[0];
                if (winner.Count() < 2 || winner.Count() * 2 <= voters) continue;
            }

            // a text the sentences keep as written (`MAG`: 13 of 28 write `MAG`) is no odd one either
            int keptAsWritten = citingLines.Count(t => citingRegex.IsMatch(t));
            foreach (var (key, _) in given.Where(v => (v.Answer is null || CapitalsRepass.Fold(v.Answer) != winner.Key) && HeldOf(v.Answer) == 0
                                                      && !(v.Answer is not null && CapitalsRepass.Fold(v.Answer) == CapitalsRepass.Fold(v.Key) && keptAsWritten > 0 && keptAsWritten >= heldBy[winner.Key])).ToList())
            {
                string note = "The game also writes this text in other cases, translated so: "
                    + string.Join("; ", winner.OrderBy(v => v.Key, StringComparer.Ordinal).Select(v => $"{JsonText.Quote(v.Key)} → {JsonText.Quote(v.Answer!.TrimSpaces())}"))
                    + ". Where this text names the same thing, translate it the same way, written in the case this text is written in, as " + targetLanguage + " writes it.";
                asked++;
                string? now = ask(key, note);
                // …and written in its own text's case: shown only variants in capitals, the model copied them
                if (now is not null && CapitalsRepass.Fold(now) == winner.Key && CapitalsRepass.AllCapitals(now) == CapitalsRepass.AllCapitals(key))
                {
                    lines[key] = now.TrimSpaces();
                    kept++;
                }
            }
        }

        return new Counts(asked, kept);
    }
}
