using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>The words a game translates two ways: found without the model, from invented lines.</summary>
internal static class LexiconSplitsChecks
{
    // `gems` is written « pierre » in ten lines and « joyau » in five, never together; each of the two is written only where `gems` is. The sentences vary (their verb cycles over
    // both groups): a word every line of one group shares would be what that group's translation translates, not `gems`
    private static readonly string[] Verbs = { "Take", "Sell", "Find", "Drop", "Hide", "Keep" };

    private static List<(string Key, string Line)> Lines(int first, int second, int together = 0, int other = 0)
    {
        var lines = new List<(string, string)>();
        for (int i = 0; i < first; i++) lines.Add(($"{Verbs[i % Verbs.Length]} the gems {i}", $"Gardez la pierre numéro {i}"));
        for (int i = 0; i < second; i++) lines.Add(($"{Verbs[(i + 3) % Verbs.Length]} the gems {i}", $"Gardez le joyau numéro {i}"));
        for (int i = 0; i < together; i++) lines.Add(($"Keep gems here {i}", $"Gardez la pierre et le joyau ici {i}"));
        for (int i = 0; i < other; i++) lines.Add(($"Open the door number {i}", $"Ouvrez la porte numéro {i}"));
        return lines;
    }

    public static void Finding()
    {
        Program.Section("Lexicon: the words a game translates two ways");

        Program.Check(LexiconSplits.Words("Take <b>the</b> [!v*0] gems\\nnow\nFINE").SetEquals(new[] { "take", "gems", "fine" }) && LexiconSplits.Words("ça va ŒUF élève").SetEquals(new[] { "élève" }),
            "a word is four letters or more, case aside, its tags, slots and line breaks left out", string.Join(" ", LexiconSplits.Words("Take <b>the</b> [!v*0] gems\\nnow\nFINE")));
        Program.Check(LexiconSplits.SameWord("salle", "salles") && LexiconSplits.SameWord("détruit", "détruire") && !LexiconSplits.SameWord("salle", "pièce") && !LexiconSplits.SameWord("bleu", "blanc"),
            "two forms of one word share their start, the last two letters of a long word aside; a short word stays whole", "");

        var split = LexiconSplits.Of(Lines(10, 5));
        var gem = split.SingleOrDefault(s => s.Word == "gems");
        Program.Check(gem is not null && gem.T1 == "pierre" && gem.C1 == 10 && gem.T2 == "joyau" && gem.C2 == 5 && gem.Lines == 15, "a word of fifteen lines split between two translations is found, each with its line count", string.Join(" | ", split.Select(s => $"{s.Word} {s.T1} {s.C1} {s.T2} {s.C2}")));
        Program.Check(LexiconSplits.Of(Lines(4, 3)).All(s => s.Word != "gems"), "a word of fewer than eight lines is never one", "");
        Program.Check(LexiconSplits.Of(Lines(10, 5, together: 3)).All(s => s.Word != "gems"), "two translations written together in more than a tenth of their lines are one reading, not two", "");
        Program.Check(LexiconSplits.Of(Lines(10, 2)).All(s => s.Word != "gems"), "a second translation in fewer than three lines is none", "");
        Program.Check(LexiconSplits.Of(Lines(7, 4, other: 0).Concat(Enumerable.Range(0, 20).Select(i => (Key: $"Some other text {i}", Line: $"Un autre texte joyau {i}"))).ToList()).All(s => s.Word != "gems"),
            "a target word written mostly elsewhere than where the source word is does not belong to it", "");
        Program.Check(LexiconSplits.Of(Lines(10, 5), i => i < 2 ? new HashSet<string> { "gems" } : null).All(s => s.Word != "gems") == false
                      && LexiconSplits.Of(Lines(10, 5), _ => new HashSet<string> { "gems" }).All(s => s.Word != "gems"),
            "the words of a whole name a line cites are not counted on that line", "");
        Program.Check(LexiconSplits.Of(Enumerable.Range(0, 12).Select(i => ($"Take the gems {i}", $"Take the gems {i}")).ToList()).Count == 0, "a word copied from the source is no translation", "");
        Program.Check(LexiconSplits.Of(Enumerable.Range(0, 12).Select(i => ($"宝石 {i}", $"gemme {i}")).ToList()).Count == 0, "a script written without spaces gives none, and that is the measure's limit", "");

        // the second word translates ANOTHER word of its lines: « carnet » is `notebook`, in every line writing it (§17: the model said yes to such pairs)
        var other = Lines(10, 0).Concat(Enumerable.Range(0, 4).Select(i => (Key: $"{Verbs[i]} the gems near the notebook {i}", Line: $"Gardez le carnet numéro {i}")))
                                .Concat(Enumerable.Range(0, 3).Select(i => (Key: $"Open the notebook {i}", Line: $"Ouvrez le carnet {i}"))).ToList();
        Program.Check(LexiconSplits.Of(other).All(s => s.Word != "gems"), "a target word that another source word of its lines stands in as often is that word's, not a second name", string.Join(" | ", LexiconSplits.Of(other).Select(s => $"{s.Word} {s.T1} {s.T2}")));
        // …a second word that translates a PHRASE: « grenats » is `garnet gems`, the neighbour in every line writing it and in none of the others (each of its sentences different)
        var phrase = Lines(10, 0).Concat(Enumerable.Range(0, 5).Select(i => (Key: $"{Verbs[(i + 2) % Verbs.Length]} garnet gems {i}", Line: $"Gardez les grenats numéro {i}")))
                                 .Concat(Enumerable.Range(0, 6).Select(i => (Key: $"A garnet ring {i}", Line: $"Une bague {i}"))).ToList();
        Program.Check(LexiconSplits.Of(phrase).All(s => s.Word != "gems"), "a second word whose lines all hold the source word beside the same neighbour translates that phrase, not a second name", string.Join(" | ", LexiconSplits.Of(phrase).Select(s => $"{s.Word} {s.T1} {s.T2}")));
        // …and a second word written by ONE sentence repeated (with a speaker, with a line number) ties with every word of that sentence
        var repeated = Lines(10, 0).Concat(new[] { "Well, I only have the gems", "keeper: Well, I only have the gems", "keeper: Well, I only have the gems #12" }
                                   .Select(k => (Key: k, Line: "Tja, jag har bara juvelerna"))).ToList();
        Program.Check(LexiconSplits.Of(repeated).All(s => s.Word != "gems"), "a second word written by one sentence repeated is that sentence's, not a second name", string.Join(" | ", LexiconSplits.Of(repeated).Select(s => $"{s.Word} {s.T1} {s.T2}")));
    }

    /// <summary>The pairs are not counted when they cannot count: the same words split as when every pair is counted.</summary>
    public static void SameAsCountingEveryPair()
    {
        Program.Section("Lexicon splits: the same words split as when every pair is counted");

        // the measure as it was written, every pair counted
        static List<LexiconSplits.Split> Slow(IReadOnlyList<(string Key, string Line)> lines)
        {
            var src = lines.Select(l => LexiconSplits.Words(l.Key)).ToList();
            var tgt = lines.Select(l => LexiconSplits.Words(l.Line)).ToList();
            var linesWriting = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var t in tgt) foreach (var w in t) linesWriting[w] = linesWriting.TryGetValue(w, out int n) ? n + 1 : 1;
            var linesOf = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            for (int i = 0; i < src.Count; i++) foreach (var w in src[i]) { if (!linesOf.TryGetValue(w, out var l)) linesOf[w] = l = new List<int>(); l.Add(i); }
            // a target word is the source word's own: no other source word, most of whose lines write it, stands in as many of its lines
            bool Own(string w, string t)
            {
                var writing = Enumerable.Range(0, tgt.Count).Where(i => tgt[i].Contains(t)).ToList();
                int mine = writing.Count(i => src[i].Contains(w));
                return mine > 0 && writing.SelectMany(i => src[i]).Distinct().All(s => s == w || writing.Count(i => src[i].Contains(s)) < mine || writing.Count(i => src[i].Contains(s)) * 2 <= linesOf[s].Count);
            }
            var result = new List<LexiconSplits.Split>();
            foreach (var (w, idx) in linesOf.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                if (idx.Count < 8) continue;
                var together = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (int i in idx) foreach (var t in tgt[i]) if (!src[i].Contains(t)) together[t] = together.TryGetValue(t, out int n) ? n + 1 : 1;
                var candidates = together.Where(p => p.Value >= 3 && p.Value * 2 >= linesWriting[p.Key]).OrderByDescending(p => p.Value).ThenBy(p => p.Key, StringComparer.Ordinal).ToList();
                LexiconSplits.Split? best = null;
                for (int a = 0; a < candidates.Count; a++)
                    for (int b = a + 1; b < candidates.Count; b++)
                    {
                        var (t1, c1) = (candidates[a].Key, candidates[a].Value);
                        var (t2, c2) = (candidates[b].Key, candidates[b].Value);
                        if (LexiconSplits.SameWord(t1, t2)) continue;
                        int both = idx.Count(i => tgt[i].Contains(t1) && tgt[i].Contains(t2));
                        if (both * 10 > Math.Min(c1, c2) || (c1 + c2 - both) * 10 < idx.Count * 6) continue;
                        if (!Own(w, t1) || !Own(w, t2)) continue;
                        if (best is null || c1 + c2 > best.C1 + best.C2) best = new LexiconSplits.Split(w, t1, c1, t2, c2, idx.Count);
                    }

                if (best is not null) result.Add(best);
            }

            return result;
        }

        var r = new Random(11);
        var source = new[] { "gems", "rooms", "doors", "keys", "stones", "gates" };
        var target = new[] { "pierres", "gemmes", "joyaux", "salles", "pièces", "portes", "clés", "cristaux", "portails" };
        int differences = 0, found = 0;
        for (int round = 0; round < 40; round++)
        {
            var lines = new List<(string, string)>();
            for (int n = 0; n < r.Next(30, 90); n++)
            {
                string s = string.Join(' ', Enumerable.Range(0, r.Next(1, 4)).Select(_ => source[r.Next(source.Length)]).Distinct()) + " here";
                string t = string.Join(' ', Enumerable.Range(0, r.Next(1, 4)).Select(_ => target[r.Next(target.Length)]).Distinct()) + " ici";
                lines.Add((s, t));
            }

            var fast = LexiconSplits.Of(lines);
            var slow = Slow(lines);
            found += slow.Count;
            if (!fast.SequenceEqual(slow)) differences++;
        }

        Program.Check(differences == 0 && found > 0, "40 invented games: the words that split are the same, and some do split", $"{differences} differences, {found} splits");
    }
}
