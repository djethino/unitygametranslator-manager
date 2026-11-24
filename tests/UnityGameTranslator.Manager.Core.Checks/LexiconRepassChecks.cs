using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>The lexicon repass: what a kept answer must hold, and the lines asked again for a word the model says names one thing. Every text here is invented.</summary>
internal static class LexiconRepassChecks
{
    public static void Asking()
    {
        Program.Section("Lexicon: the lines asked again with the game's word");

        Program.Check(LexiconRepass.Punctuation("Take [!v*0] gems : now!").SequenceEqual(new[] { " : ", "!" })
                      && LexiconRepass.Punctuation("l’épée d'or").Count == 0 && LexiconRepass.Punctuation("a - b").SequenceEqual(new[] { " - " }) && LexiconRepass.Punctuation("(x)").SequenceEqual(new[] { "(", ")" }),
            "the punctuation of a line is each mark with the spaces around it; slots, and an apostrophe or hyphen inside a word, are none", string.Join("|", LexiconRepass.Punctuation("Take [!v*0] gems : now!")));

        var split = new LexiconSplits.Split("gems", "pierres", 10, "joyaux", 5, 15);
        bool Holds(string was, string now) => LexiconRepass.Kept(was, now, split);
        Program.Check(Holds("Gardez les joyaux rouges", "Gardez les pierres rouges") && Holds("Gardez le joyau", "Gardez la pierre"),
            "an answer that writes the game's word, in the form the sentence needs, in place of the other, is kept", "");
        Program.Check(!Holds("Gardez les joyaux rouges", "Gardez les joyaux rouges") && !Holds("Gardez les joyaux rouges", "Gardez les pierres et les joyaux rouges"),
            "an answer that does not write the game's word, or still writes the other, is not", "");
        Program.Check(!Holds("Gardez les joyaux rouges", "Prenez les pierres rouges") && !Holds("Gardez les joyaux", "Gardez les pierres bleues"),
            "an answer that also changed a word nobody asked about is not", "");
        Program.Check(!Holds("Gardez les joyaux : vite", "Gardez les pierres, vite") && !Holds("Gardez les joyaux [!v*0]", "Gardez les pierres [!v*0] !"),
            "an answer that changed the line's punctuation is not", "");
        Program.Check(Holds("Gardez la perle rouge", "Gardez la perle rouge") == false, "a line that already writes neither word is no case", "");

        // in the pass: ten lines write « pierre », five « joyau »; the model is asked about the word, and the five lines are asked again
        var keys = new List<string>();
        var lines = new Dictionary<string, string>();
        // the sentences vary (their verb cycles): a word every line shares would be what the lines translate as much as `gems` (LexiconSplits, §17)
        string[] verbs = { "Keep", "Take", "Sell", "Find", "Drop", "Hide" };
        string Key(int i) => $"{verbs[i % verbs.Length]} gems {i}";
        for (int i = 0; i < 10; i++) { keys.Add(Key(i)); lines[keys[^1]] = $"Gardez la pierre numéro {i}"; }
        for (int i = 10; i < 15; i++) { keys.Add(Key(i)); lines[keys[^1]] = $"Gardez le joyau numéro {i}"; }
        var asked = new List<(string Key, string Note)>();
        var questions = new List<string>();
        string? Ask(string key, string note)
        {
            asked.Add((key, note));
            string was = lines[key];
            return key.EndsWith(" 12", StringComparison.Ordinal) ? was.Replace("Gardez", "Prenez").Replace("le joyau", "la pierre") : was.Replace("le joyau", "la pierre");
        }

        bool? Thing(string q) { questions.Add(q); return q.Contains("English word «gems»", StringComparison.Ordinal); }
        var played = new Dictionary<string, string>(lines);
        var counts = LexiconRepass.Run(keys, _ => false, Array.Empty<string>(), played, "English", "French", Thing, Ask);
        Program.Check(counts.OneThing == 1 && counts.Asked == 5 && counts.Kept == 4 && counts.Unanswered == 0 && asked.Count == 5, "the model's yes for the word asks the five lines that write the other translation, and four answers are kept", $"{counts}");
        Program.Check(played[Key(10)] == "Gardez la pierre numéro 10" && played[Key(12)] == "Gardez le joyau numéro 12" && played[Key(3)] == "Gardez la pierre numéro 3",
            "a kept answer replaces the line, a refused one leaves it, and a line already in the game's word is not touched", "");
        Program.Check(asked.All(a => a.Note == "In this game «gems» names one thing, written «pierre» everywhere in French (not «joyau»). Where «gems» names that thing in this text, write «pierre», in the form this sentence needs; where it means something else, translate it as usual."),
            "each line is told the game's word, the other, and what to do where the source word means something else", asked.Count > 0 ? asked[0].Note : "");

        // a no, or nobody to say, leaves everything as it is — the second counted
        asked.Clear();
        var no = LexiconRepass.Run(keys, _ => false, Array.Empty<string>(), new Dictionary<string, string>(lines), "English", "French", _ => false, Ask);
        var nobody = LexiconRepass.Run(keys, _ => false, Array.Empty<string>(), new Dictionary<string, string>(lines), "English", "French", _ => null, Ask);
        Program.Check(no.OneThing == 0 && no.Asked == 0 && nobody.Asked == 0 && nobody.Unanswered == nobody.Splits - 0 && nobody.Unanswered > 0 && asked.Count == 0,
            "a no asks nothing, and a question nobody could answer is counted and asks nothing", $"{no} {nobody}");

        // the words of a whole name a line cites are the names' business, never counted as the word's use
        // (every line cites the name « Fine gems »: its two words are left out on every line, so `gems` is counted nowhere)
        var namedKeys = keys.Select(k => k.Replace(" gems ", " Fine gems ")).ToList();
        var namedLines = keys.Select((k, i) => (Key: namedKeys[i], Line: lines[k])).ToDictionary(p => p.Key, p => p.Line);
        var named = LexiconRepass.Run(namedKeys, _ => false, new[] { "Fine gems" }, new Dictionary<string, string>(namedLines), "English", "French", Thing, Ask);
        Program.Check(named.OneThing == 0 && named.Asked == 0 && named.Splits < counts.Splits, "the words of a whole name that every line cites are not counted, so the word never splits", named.ToString() + " / " + counts);

        // a name is cited whatever its case, and glued to what stands beside it (a name found by its first two characters, never ruled out by the shape of its neighbours)
        var cased = LexiconRepass.Run(namedKeys, _ => false, new[] { "fINE GEMS" }, new Dictionary<string, string>(namedLines), "English", "French", Thing, Ask);
        var glued = LexiconRepass.Run(namedKeys.Select(k => "(" + k + ")").ToList(), _ => false, new[] { "Fine gems" }, namedLines.ToDictionary(p => "(" + p.Key + ")", p => p.Value), "English", "French", Thing, Ask);
        Program.Check(cased.Splits == named.Splits && glued.Splits == named.Splits, "a name is ignored in a line whatever its case, and when the line holds it between signs", $"{cased.Splits} / {glued.Splits} / {named.Splits}");

        // a text that follows another's translation is never asked
        var follows = LexiconRepass.Run(keys, k => k.EndsWith("1", StringComparison.Ordinal) || k.EndsWith("2", StringComparison.Ordinal) || k.EndsWith("3", StringComparison.Ordinal), Array.Empty<string>(), new Dictionary<string, string>(lines), "English", "French", Thing, Ask);
        Program.Check(follows.Asked < 5, "a text that follows another's is left out of the count and of the questions", follows.ToString());

        // a person's lines first (§18): three of them write « pierre », one « joyau », and the machine's eight « joyau » — their word is the game's, and their own odd line is brought in line too
        var handKeys = new List<string>();
        var handLines = new Dictionary<string, string>();
        var byHand = new HashSet<string>();
        for (int i = 0; i < 12; i++)
        {
            handKeys.Add(Key(i));
            bool person = i < 4;
            handLines[handKeys[^1]] = i < 3 ? $"Gardez la pierre numéro {i}" : $"Gardez le joyau numéro {i}";
            if (person) byHand.Add(handKeys[^1]);
        }
        var harmonizedAsked = new List<string>();
        var plainAsked = new List<string>();
        var handPlayed = new Dictionary<string, string>(handLines);
        LexiconRepass.Run(handKeys, _ => false, Array.Empty<string>(), handPlayed, "English", "French", Thing,
            (k, note) => { plainAsked.Add(k); return null; },
            (k, note) => { harmonizedAsked.Add(note); return handLines[k].Replace("le joyau", "la pierre"); }, byHand.Contains);
        Program.Check(plainAsked.Count == 0 && harmonizedAsked.Count == 9 && harmonizedAsked.All(n => n.Contains("written «pierre»", StringComparison.Ordinal))
                      && handPlayed[Key(3)] == "Gardez la pierre numéro 3" && handPlayed[Key(11)] == "Gardez la pierre numéro 11",
            "the word most of a person's lines write is the game's, over the machine's count, and their own odd line is asked again with it", $"{plainAsked.Count} plain, {harmonizedAsked.Count} harmonizing");

        // the forms of one source word are one decision: asked once, the word most lines write over the forms is the game's
        var formKeys = new List<string>();
        var formLines = new Dictionary<string, string>();
        for (int i = 0; i < 12; i++) { formKeys.Add($"Keep sigil number {i}"); formLines[formKeys[^1]] = i < 8 ? $"Gardez le sceau numéro {i}" : $"Gardez le sigile numéro {i}"; }
        for (int i = 0; i < 12; i++) { formKeys.Add($"Keep sigils number {i}"); formLines[formKeys[^1]] = i < 4 ? $"Gardez les sceaux numéro {i}" : $"Gardez les sigiles numéro {i}"; }
        var formQuestions = new List<string>();
        var formAsked = new List<string>();
        var forms = LexiconRepass.Run(formKeys, _ => false, Array.Empty<string>(), new Dictionary<string, string>(formLines), "English", "French",
            q => { formQuestions.Add(q); return q.Contains("word «sigil»", StringComparison.Ordinal) || q.Contains("word «sigils»", StringComparison.Ordinal); },
            (k, note) => { formAsked.Add(note); return null; });
        Program.Check(formQuestions.Count(q => q.Contains("word «sigil»") || q.Contains("word «sigils»")) == 1 && forms.OneThing == 1,
            "the forms of a word that split between the forms of the same two words are asked once", string.Join(" | ", formQuestions.Select(q => q.Split('\n')[0])));
        Program.Check(formAsked.Count > 0 && formAsked.All(n => n.Contains("written «sceau»") || n.Contains("written «sceaux»")),
            "and the word most lines write over all the forms is the game's for each of them", formAsked.Count > 0 ? formAsked[0] : "nothing asked");
    }
}
