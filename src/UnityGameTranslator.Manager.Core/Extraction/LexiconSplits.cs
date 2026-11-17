using UnityGameTranslator.Common;
using System.Text.RegularExpressions;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// THE WORDS A GAME TRANSLATES TWO WAYS, found without the model. Each line is translated alone, so an ordinary word repeated in many sentences takes a synonym by the sentence
/// (`GEMS` « gemmes » in 160 lines, « pierres » in 22, in a riddle that depends on one of them). A source word of eight lines or more whose lines SPLIT between two target words that
/// each belong mostly to it, that are rarely written together, and that between them cover most of its lines, is a candidate: the model is then asked whether the two name ONE thing
/// of the game (the next step). The measure covers the languages that space their words (letters only): a script written without spaces gives none, and the page says so.
/// Thresholds are the prototype's, measured on five games; they are facts of a measurement, not of a language.
/// </summary>
public static class LexiconSplits
{
    private static readonly Regex Markup = new(@"<[^>]*>|\[![^\]]*\]|\\n|\n", RegexOptions.CultureInvariant);

    /// <summary>A source word whose lines split between two target words: each with the number of lines writing it.</summary>
    public sealed record Split(string Word, string T1, int C1, string T2, int C2, int Lines);

    /// <summary>The words (four letters or more, case aside) of a text, its tags, slots and line breaks aside.</summary>
    public static HashSet<string> Words(string s) =>
        TextChars.Words(Markup.Replace(s, " "), 4).Select(m => Casing.Lower(m.Value)!).ToHashSet(StringComparer.Ordinal);

    /// <summary>Two forms of one word: the same start, the last two letters of a long word aside.</summary>
    public static bool SameWord(string a, string b)
    {
        static string Stem(string w) => w.Length >= 6 ? w[..^2] : w;
        return Stem(a) == Stem(b) || a.StartsWith(Stem(b), StringComparison.Ordinal) || b.StartsWith(Stem(a), StringComparison.Ordinal);
    }

    /// <summary>
    /// The split words: eight lines or more, each of the two target words written in at least three of them and in half of ALL the lines that write it, met together in a tenth
    /// of their lines at most, covering six lines in ten between them; the pair covering most lines for a word. A word copied from the source is no translation.
    /// </summary>
    /// <param name="ignored">Per line, the source words not counted there: the words of a whole name the line cites (`Weight Room` « Salle de musculation » made `weight` split between « poids » and « musculation »).</param>
    public static List<Split> Of(IReadOnlyList<(string Key, string Line)> lines, Func<int, IReadOnlySet<string>?>? ignored = null)
    {
        var src = lines.Select((l, i) => { var w = Words(l.Key); if (ignored?.Invoke(i) is { } x) w.ExceptWith(x); return w; }).ToList();
        var tgt = lines.Select(l => Words(l.Line)).ToList();
        var linesWriting = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var t in tgt) foreach (var w in t) linesWriting[w] = linesWriting.TryGetValue(w, out int n) ? n + 1 : 1;
        var linesOf = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        for (int i = 0; i < src.Count; i++)
            foreach (var w in src[i])
            {
                if (!linesOf.TryGetValue(w, out var l)) linesOf[w] = l = new List<int>();
                l.Add(i);
            }

        var result = new List<Split>();
        foreach (var (w, idx) in linesOf.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            if (idx.Count < 8) continue;
            var together = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (int i in idx) foreach (var t in tgt[i]) if (!src[i].Contains(t)) together[t] = together.TryGetValue(t, out int n) ? n + 1 : 1;
            var candidates = together.Where(p => p.Value >= 3 && p.Value * 2 >= linesWriting[p.Key]).OrderByDescending(p => p.Value).ThenBy(p => p.Key, StringComparer.Ordinal).ToList();
            Split? best = null;
            for (int a = 0; a < candidates.Count; a++)
                for (int b = a + 1; b < candidates.Count; b++)
                {
                    var (t1, c1) = (candidates[a].Key, candidates[a].Value);
                    var (t2, c2) = (candidates[b].Key, candidates[b].Value);
                    if (SameWord(t1, t2)) continue;
                    // the two ways out the number of lines both words are written in cannot change, told without counting them: the pair covers too few lines even if they were never together,
                    // or it cannot beat the best already found (it takes the place only when it covers MORE lines)
                    if ((c1 + c2) * 10 < idx.Count * 6 || (best is not null && c1 + c2 <= best.C1 + best.C2)) continue;
                    int both = idx.Count(i => tgt[i].Contains(t1) && tgt[i].Contains(t2));
                    if (both * 10 > Math.Min(c1, c2) || (c1 + c2 - both) * 10 < idx.Count * 6) continue;
                    if (best is null || c1 + c2 > best.C1 + best.C2) best = new Split(w, t1, c1, t2, c2, idx.Count);
                }

            if (best is not null) result.Add(best);
        }

        return result;
    }
}
