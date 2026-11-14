using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>The words a game translates two ways: found without the model, from invented lines.</summary>
internal static class LexiconSplitsChecks
{
    // `gems` is written « pierre » in ten lines and « joyau » in five, never together; each of the two is written only where `gems` is
    private static List<(string Key, string Line)> Lines(int first, int second, int together = 0, int other = 0)
    {
        var lines = new List<(string, string)>();
        for (int i = 0; i < first; i++) lines.Add(($"Take the gems number {i}", $"Gardez la pierre numéro {i}"));
        for (int i = 0; i < second; i++) lines.Add(($"Sell the gems number {i}", $"Gardez le joyau numéro {i}"));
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
    }
}
