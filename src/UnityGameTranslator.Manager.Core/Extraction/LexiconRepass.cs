using System.Text.RegularExpressions;
using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Extraction.Questions;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// ONE THING OF THE GAME, TWO WORDS: each line asked alone gave an ordinary word repeated in many sentences a synonym by the sentence (`GEMS` « gemmes » in 160 lines, « pierres » in 22, in a
/// riddle that depends on one). The pairs are found without the model (<see cref="LexiconSplits"/>); the model says whether the two name ONE thing of the game
/// (<see cref="LexiconQuestion"/>: a synonym forced on an ordinary word breaks sentences, so a doubt is a no). Then the lines writing the rarer word are asked again, told the game's word.
///
/// An answer is kept only when it writes that word, no longer the other, with the line's punctuation as it was, and NOTHING ELSE changed (asked again, a line also changed words nobody asked
/// about: `draft` turned « deck », « DRAFT ROOMS YOU HAVE NEVER SEEN » lost its verb). A line citing a whole NAME of the file (`Billiard Room`, any case) is the names' business: its words are
/// not counted as the word's use.
/// </summary>
public static class LexiconRepass
{
    /// <summary>What the repass did: the words found split, those the model said name one thing (and those it could not answer), the lines asked again and those kept.</summary>
    public sealed record Counts(int Splits, int OneThing, int Unanswered, int Asked, int Kept);

    private static readonly Regex Slots = new(@"\[![A-Za-z]+\*[0-9]+\]", RegexOptions.CultureInvariant);

    private static bool InWord(string category) => category is "Lu" or "Ll" or "Lt" or "Lm" or "Lo" or "Mn" or "Mc" or "Co";

    /// <summary>
    /// What an answer writes beside its words: each punctuation or symbol, with whether a space stands before and after it — the slots left out, and an apostrophe, a closing quote or a
    /// dash inside a word (` ’ ` and ` ' ` are the same mark to a reader).
    /// </summary>
    public static List<string> Punctuation(string s)
    {
        s = Slots.Replace(s, "0");
        var marks = new List<string>();
        for (int i = 0; i < s.Length; i++)
        {
            string c = UnicodeCategories.Of(s, i);
            if (c[0] != 'P' && c[0] != 'S') continue;
            bool inside = i > 0 && i + 1 < s.Length && InWord(UnicodeCategories.Of(s, i - 1)) && InWord(UnicodeCategories.Of(s, i + 1));
            if (inside && c is "Po" or "Pf" or "Pd") continue;
            marks.Add((i > 0 && KeyChars.IsSpace(s[i - 1]) ? " " : "") + s[i] + (i + 1 < s.Length && KeyChars.IsSpace(s[i + 1]) ? " " : ""));
        }

        return marks;
    }

    /// <summary>The note a line is asked again with: the game's word, and what to do where the source word means something else.</summary>
    public static string Note(LexiconSplits.Split s, string targetLanguage) =>
        $"In this game «{s.Word}» names one thing, written «{s.T1}» everywhere in {targetLanguage} (not «{s.T2}»). "
        + $"Where «{s.Word}» names that thing in this text, write «{s.T1}», in the form this sentence needs; where it means something else, translate it as usual.";

    /// <summary>
    /// Whether an answer changed nothing but the word. Each word gone is a form of the replaced word or comes back in another form (an agreement: « rouges », « vraies »); each word come is a
    /// form of the game's word or of a word gone. Words of four letters and more, as the measure reads them: an article that agrees changes freely.
    /// </summary>
    public static bool OnlyTheWord(IReadOnlySet<string> was, IReadOnlySet<string> now, string replaced, string game)
    {
        var gone = was.Except(now).ToList();
        var come = now.Except(was).ToList();
        return gone.All(w => LexiconSplits.SameWord(w, replaced) || come.Any(c => LexiconSplits.SameWord(w, c)))
               && come.All(w => LexiconSplits.SameWord(w, game) || gone.Any(g => LexiconSplits.SameWord(w, g)));
    }

    /// <summary>Whether the answer to a line asked again with the game's word is kept: it writes that word, no longer the other, the same punctuation, and nothing else changed.</summary>
    public static bool Kept(string was, string now, LexiconSplits.Split s)
    {
        var wasWords = LexiconSplits.Words(was);
        var nowWords = LexiconSplits.Words(now);
        return nowWords.Any(w => w == s.T1 || TextHolds.Holds(w, s.T1)) && !nowWords.Contains(s.T2)
               && Punctuation(now).SequenceEqual(Punctuation(was)) && OnlyTheWord(wasWords, nowWords, s.T2, s.T1);
    }

    /// <param name="keys">The texts of the game.</param>
    /// <param name="isDerived">A text that follows another's translation: never asked.</param>
    /// <param name="wholeNames">The game's names, whole (a text of two words or more whose last word is written with a capital), without those the glossary holds as a term.</param>
    /// <param name="lines">The translations; the ones kept are written into it, so a later line reads what an earlier one changed.</param>
    /// <param name="oneThing">The model's answer to a question of <see cref="LexiconQuestion"/>: yes, no, or null when nobody could say (counted, and the word is left as it is).</param>
    /// <param name="ask">A text and its note to the answer, or null.</param>
    public static Counts Run(IReadOnlyList<string> keys, Func<string, bool> isDerived, IReadOnlyCollection<string> wholeNames, Dictionary<string, string> lines, string sourceLanguage, string targetLanguage,
                             Func<string, bool?> oneThing, Func<string, string, string?> ask,
                             Func<string, string, string?>? askHarmonize = null, Func<string, bool>? byHand = null)
    {
        var lexLines = keys.Where(k => !isDerived(k) && lines.TryGetValue(k, out var l) && l != k).Select(k => (Key: k, Line: lines[k])).ToList();
        // the words of the whole names each line cites (any case): the names' business, never counted as the word's use
        var nameWords = wholeNames.Select(n => (Name: n, Words: LexiconSplits.Words(n))).Where(n => n.Words.Count > 0).ToList();
        // each text and each name folded to capitals ONCE (Names.IndexOf folds both on every call)
        var foldedNames = nameWords.Select(n => (Folded: Names.Fold(n.Name), n.Words)).ToList();
        // a name can only be in a text that holds the first two characters of the name: the names are told by those two characters, and a text is looked in only for the names whose two characters it holds
        var byStart = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        for (int ni = 0; ni < foldedNames.Count; ni++)
        {
            string start = foldedNames[ni].Folded.Length >= 2 ? foldedNames[ni].Folded.Substring(0, 2) : foldedNames[ni].Folded;
            if (!byStart.TryGetValue(start, out var same)) byStart[start] = same = new List<int>();
            same.Add(ni);
        }

        var ignoredOf = lexLines.Select(l =>
        {
            string folded = Names.Fold(l.Key);
            var candidates = new SortedSet<int>();
            for (int at = 0; at < folded.Length; at++)
            {
                if (at + 2 <= folded.Length && byStart.TryGetValue(folded.Substring(at, 2), out var two)) candidates.UnionWith(two);
                if (byStart.TryGetValue(folded.Substring(at, 1), out var one)) candidates.UnionWith(one);   // a name of one character (never a name of the game, but never ruled out)
            }

            return (IReadOnlySet<string>)candidates.Where(ni => folded.IndexOf(foldedNames[ni].Folded, StringComparison.Ordinal) >= 0).SelectMany(ni => foldedNames[ni].Words).ToHashSet(StringComparer.Ordinal);
        }).ToList();
        var splits = LexiconSplits.Of(lexLines, i => ignoredOf[i]);

        // THE FORMS OF ONE SOURCE WORD (`room`, `rooms`) splitting between the forms of the same two words are one decision: decided apart, `sigil` kept « sigile » and `sigils` « sceaux ».
        // The word most lines write over all the forms is the game's; the question is asked of the form with most lines.
        var families = new List<List<LexiconSplits.Split>>();
        foreach (var s in splits.OrderByDescending(s => s.Lines))
        {
            var family = families.FirstOrDefault(f => LexiconSplits.SameWord(f[0].Word, s.Word)
                && (LexiconSplits.SameWord(f[0].T1, s.T1) && LexiconSplits.SameWord(f[0].T2, s.T2) || LexiconSplits.SameWord(f[0].T1, s.T2) && LexiconSplits.SameWord(f[0].T2, s.T1)));
            if (family is null) families.Add(new List<LexiconSplits.Split> { s }); else family.Add(s);
        }

        var keyWordsOf = new HashSet<string>?[lexLines.Count];
        // the words of each text and each translation as the question reads them, once (the lines kept below are written into `lines`, never into this list)
        var rawKeyWords = new HashSet<string>?[lexLines.Count];
        var lineWords = new HashSet<string>?[lexLines.Count];
        int one = 0, unanswered = 0, asked = 0, kept = 0;
        // 🔴 every « one thing? » first, then the lines brought in line: the two are often asked of two models (a decision model answers the yes/no, a general model writes the
        // lines), and asked family by family the server swapped models twice for each « yes » (user, 2026-11-26). A question reads the lines as they were BEFORE any is rewritten
        // (lexLines, never `lines`), so asking them all first changes no question.
        var oneThingOf = new bool?[families.Count];
        for (int fi = 0; fi < families.Count; fi++)
            oneThingOf[fi] = oneThing(LexiconQuestion.Of(sourceLanguage, targetLanguage, families[fi][0], lexLines, i => rawKeyWords[i] ??= LexiconSplits.Words(lexLines[i].Key), i => lineWords[i] ??= LexiconSplits.Words(lexLines[i].Line)));
        for (int fi = 0; fi < families.Count; fi++)
        {
            var family = families[fi];
            var head = family[0];
            if (oneThingOf[fi] is not { } yes) { unanswered++; continue; }
            if (!yes) continue;
            one++;
            int ForHeadT1(LexiconSplits.Split s) => LexiconSplits.SameWord(s.T1, head.T1) ? s.C1 : s.C2;
            int ForHeadT2(LexiconSplits.Split s) => LexiconSplits.SameWord(s.T1, head.T1) ? s.C2 : s.C1;
            bool headT1Wins = family.Sum(ForHeadT1) >= family.Sum(ForHeadT2);
            // a person's lines first (§18): the word a clear majority of their lines write (more than half of those writing either, at least two) is the game's, and then their lines that write
            // the other are brought in line too; otherwise the count of all lines decides, and a person's line stays as written
            bool decidedByHand = false;
            if (byHand is not null)
            {
                int handT1 = 0, handT2 = 0;
                for (int li = 0; li < lexLines.Count; li++)
                {
                    if (!byHand(lexLines[li].Key)) continue;
                    var words = lineWords[li] ??= LexiconSplits.Words(lexLines[li].Line);
                    // each form's two words, on the side of the head's first word or of its second
                    bool writesFirst = family.Any(f => words.Contains(LexiconSplits.SameWord(f.T1, head.T1) ? f.T1 : f.T2));
                    bool writesSecond = family.Any(f => words.Contains(LexiconSplits.SameWord(f.T1, head.T1) ? f.T2 : f.T1));
                    if (writesFirst && !writesSecond) handT1++;
                    else if (writesSecond && !writesFirst) handT2++;
                }
                if (handT1 >= 2 && handT1 * 2 > handT1 + handT2) { headT1Wins = true; decidedByHand = askHarmonize is not null; }
                else if (handT2 >= 2 && handT2 * 2 > handT1 + handT2) { headT1Wins = false; decidedByHand = askHarmonize is not null; }
            }
            foreach (var form in family)
            {
                bool formT1IsHeadT1 = LexiconSplits.SameWord(form.T1, head.T1);
                var s = formT1IsHeadT1 == headT1Wins ? form : form with { T1 = form.T2, C1 = form.C2, T2 = form.T1, C2 = form.C1 };
                string note = Note(s, targetLanguage);
                for (int li = 0; li < lexLines.Count; li++)
                {
                    string key = lexLines[li].Key;
                    if (!lines.TryGetValue(key, out var was)) continue;
                    // a text's words (its names' own aside) are read once, not once per form of each word
                    if (keyWordsOf[li] is null) { keyWordsOf[li] = LexiconSplits.Words(key); keyWordsOf[li]!.ExceptWith(ignoredOf[li]); }
                    if (!keyWordsOf[li]!.Contains(s.Word)) continue;
                    var wasWords = LexiconSplits.Words(was);
                    if (!wasWords.Contains(s.T2) || wasWords.Contains(s.T1)) continue;
                    asked++;
                    string? now = (decidedByHand ? askHarmonize! : ask)(key, note);
                    if (now is not null && Kept(was, now, s)) { lines[key] = now.TrimSpaces(); kept++; }
                }
            }
        }

        return new Counts(splits.Count, one, unanswered, asked, kept);
    }
}
