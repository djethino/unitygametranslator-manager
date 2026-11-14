using System.Text.RegularExpressions;
using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// THE ANSWER OF A LINE WRITING TERMS BARE: the one given, or — when it lacks a term's word — the line asked once more with the glossary (<see cref="BareTerms.Note"/>), added after the note the line was
/// first asked with (a term's, a token's). The new answer is kept only when it is BETTER:
/// — it holds as many terms between asterisks as the line, every term asked for now named (in any form holding its name), and the punctuation as it was: asked again for words, an answer that changed
///   its marks (« ([!v*0]): » for « ([!v*0]) : ») changed what nothing asked to change;
/// — and no more of the source's own words copied than the given answer did, the words asked for aside: asked again for one name, answers kept `[Pay in Star Coin]`, `[Color Removal]` English where the given
///   one had them translated.
/// An answer that IS its source is the model's decision to keep the text as written (a path, an identifier): no term is pushed into it — `Assets/…/Entrance Hall (outdated).asset` came back
/// « …/Hall d'entrée (outdated)… » asked again for the name.
/// </summary>
public static class BareRepass
{
    /// <summary>What the repass did: the lines whose answer lacked a word they write bare, the lines asked again, those whose answer changed.</summary>
    public sealed record Counts(int Lines, int Asked, int Changed);

    /// <summary>
    /// The answer to a line writing terms bare: <paramref name="given"/> unless asking again with the glossary gave a better one.
    /// </summary>
    /// <param name="entryNote">The note the line was first asked with, or null.</param>
    /// <param name="previous">What an earlier pass answered for the line, or null: kept, never asked again, when it already holds every term with the same marks.</param>
    /// <param name="ask">A text and its note to the answer, or null.</param>
    public static string? Answer(BareTerms bare, string key, string? entryNote, string? given, string? previous, string targetLanguage, Func<string, string, string?> ask, out bool asked)
    {
        asked = false;
        if (given is null || given.TrimSpaces() == key.TrimSpaces()) return given;
        var missing = bare.Missing(key, given);
        if (missing.Count == 0) return given;
        string note = (entryNote is null ? "" : entryNote + "\n") + bare.Note(missing, targetLanguage);
        var marks = LexiconRepass.Punctuation(given);
        int terms = bare.Syntax.TermsOf(key).Count;
        bool HoldsAll(string? answer) => answer is not null && bare.Syntax.TermsOf(answer).Count == terms && bare.Missing(key, answer).Count == 0 && LexiconRepass.Punctuation(answer).SequenceEqual(marks);

        // the line as the last file wrote it, when it already holds every term with the same marks: kept, never asked again — a note worded otherwise asked the aligned lines once more, and the model's second
        // try lost what the first had (`[Multiplication]` back to `[Multiply]`, « unité entièrement chargée » to « surchargée »)
        if (previous is not null && HoldsAll(previous)) return previous;

        var askedFor = new HashSet<string>(missing.SelectMany(s => BareTerms.SourceWords(bare.TermWord(s) ?? "")), StringComparer.Ordinal);
        var sourceWords = BareTerms.SourceWords(key).Where(w => !askedFor.Contains(w)).Distinct(StringComparer.Ordinal).ToList();
        int Copied(string s) => sourceWords.Count(w => Regex.IsMatch(s, "(?<![" + TextHolds.WordClass + "])" + Regex.Escape(w) + "(?![" + TextHolds.WordClass + "])", RegexOptions.CultureInvariant));
        int copiedGiven = Copied(given);
        bool Better(string? again) => HoldsAll(again) && Copied(again!) <= copiedGiven;

        asked = true;
        string? again = ask(key, note);
        return Better(again) ? again : given;
    }

    /// <param name="keys">The texts of the game, in order.</param>
    /// <param name="isDerived">A text that follows another's translation: never asked, its source's answer is what is corrected.</param>
    /// <param name="noteOf">The note a text was asked with in the main pass, or null.</param>
    /// <param name="previous">What an earlier pass answered for a text, or null.</param>
    /// <param name="lines">The translations; a corrected answer is written into it.</param>
    public static Counts Run(BareTerms bare, IReadOnlyList<string> keys, Func<string, bool> isDerived, Func<string, string?> noteOf, Func<string, string?> previous, Dictionary<string, string> lines,
                             string targetLanguage, Func<string, string, string?> ask)
    {
        int found = 0, askedCount = 0, changed = 0;
        foreach (var key in keys)
        {
            if (isDerived(key) || !lines.TryGetValue(key, out var given)) continue;
            if (given.TrimSpaces() == key.TrimSpaces() || bare.Missing(key, given).Count == 0) continue;
            found++;
            string? answer = Answer(bare, key, noteOf(key), given, previous(key), targetLanguage, ask, out bool asked);
            if (asked) askedCount++;
            if (answer is not null && answer != given) { lines[key] = answer; changed++; }
        }

        return new Counts(found, askedCount, changed);
    }
}
