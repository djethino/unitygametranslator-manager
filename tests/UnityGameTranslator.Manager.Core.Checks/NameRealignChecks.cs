using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>A name the lines citing it write another way: how a name is cited, which are the odd ones, what is shown with them, and when the new answer is kept. Every text here is invented.</summary>
internal static class NameRealignChecks
{
    public static void Realigning()
    {
        Program.Section("Names: a name the lines citing it write another way");

        var none = new Dictionary<string, string>();
        var cites = new NameRealign(Array.Empty<string>(), none, TestSyntax.Star);
        Program.Check(cites.Cites("Pick up Star Coins now", "Star Coin") && cites.Cites("star coins", "Star Coins") == false && cites.Cites("Get the star Coin", "Star Coin") && !cites.Cites("Star Coinage", "Star Coin"),
            "a name is cited by its words in order, each a word's form (an ending of half the word at most); its first letter is read in either case, the others are its own", "");
        Program.Check(!cites.Cites("Patio Key Dug Today", "Key D") && !cites.Cites("Security Terminal", "Security T") && cites.Cites("Use Key Cards", "Key Card") && !cites.Cites("*Star Coin*", "Star Coin"),
            "never inside a longer word, nor between asterisks: `Key D` is not in `Patio Key Dug Today`", "");

        // an invented game: the name « Red Door » written « Porte rouge » by its label and « porte écarlate » by every sentence citing it
        var keys = new List<string> { "Red Door", "Open the Red Door", "The Red Door is shut", "Paint the Red Door", "A Red Door of the north" };
        var answers = new Dictionary<string, string>
        {
            ["Red Door"] = "Porte rouge",
            ["Open the Red Door"] = "Ouvrez la porte écarlate", ["The Red Door is shut"] = "La porte écarlate est fermée",
            ["Paint the Red Door"] = "Peignez la porte écarlate", ["A Red Door of the north"] = "Une porte écarlate du nord",
        };
        var realign = new NameRealign(keys, answers);
        Program.Check(realign.Odd(new[] { "Red Door" }).SequenceEqual(new[] { "Red Door" }) && realign.Holding(realign.Citing("Red Door"), "Porte rouge") == 0 && realign.Citing("Red Door").Count == 4,
            "a name none of the lines citing it holds is the odd one", string.Join("|", realign.Odd(new[] { "Red Door" })));
        var one = new NameRealign(new[] { "Red Door", "Open the Red Door" }, new Dictionary<string, string> { ["Red Door"] = "Porte rouge", ["Open the Red Door"] = "Ouvrez la porte écarlate" });
        Program.Check(one.Odd(new[] { "Red Door" }).Count == 0, "one line against its name is one guess against another, no majority: left alone", "");
        var held = new NameRealign(keys, new Dictionary<string, string>(answers) { ["Red Door"] = "porte écarlate" });
        Program.Check(held.Odd(new[] { "Red Door" }).Count == 0 && new NameRealign(keys, new Dictionary<string, string>(answers) { ["Red Door"] = "Red Door" }).Odd(new[] { "Red Door" }).Count == 0,
            "a name its lines hold, or one kept as written, is not", "");

        // what is shown: the shortest sentences first, one per distinct translation, eight at most, a derived text left out
        var many = new List<string> { "Big Key" };
        var manyAnswers = new Dictionary<string, string> { ["Big Key"] = "Grande clé" };
        for (int i = 0; i < 12; i++) { many.Add($"Take the Big Key number {i} and go on with the long way"); manyAnswers[many[^1]] = $"Prenez la grosse clef numéro {i} et continuez"; }
        many.Add("Use the Big Key here please"); manyAnswers[many[^1]] = "Utilisez la grosse clef ici";
        var shownOf = new NameRealign(many, manyAnswers);
        var citing = shownOf.Citing("Big Key");
        var shown = shownOf.Shown(citing, k => false);
        Program.Check(shown.Count == 8 && shown[0] == "Use the Big Key here please" && shown.Skip(1).All(k => k.StartsWith("Take the Big Key number", StringComparison.Ordinal)) && shownOf.Shown(citing, k => k.EndsWith("here please", StringComparison.Ordinal)).All(k => !k.EndsWith("here please", StringComparison.Ordinal)),
            "the eight shortest lines are shown, one per distinct translation, a derived text left out", shown.Count + ": " + string.Join(" | ", shown.Take(2)));
        Program.Check(realign.Note(new[] { "Open the Red Door" }, "French") == "This text is a name of the game. The game's lines citing it are translated so: \"Open the Red Door\" → \"Ouvrez la porte écarlate\". Give this name's French translation as most of these lines write it, the name standing alone.",
            "the note shows the lines and says the name stands alone", realign.Note(new[] { "Open the Red Door" }, "French"));

        // asking again: kept when MORE lines hold the new answer than the old
        string? Better(string name, string note) => "Porte écarlate";
        var run = realign.Run(new[] { "Red Door" }, _ => false, "French", Better);
        Program.Check(run.Odd == 1 && run.Answers["Red Door"] == "Porte écarlate" && run.Rows[0] is { HeldBefore: 0, HeldNow: 4, Citing: 4, Kept: true },
            "the name asked again takes the answer that more of its lines hold", string.Join("|", run.Rows));
        var same = realign.Run(new[] { "Red Door" }, _ => false, "French", (n, note) => "Porte rouge");
        var worse = realign.Run(new[] { "Red Door" }, _ => false, "French", (n, note) => "Entrée sombre");
        var silent = realign.Run(new[] { "Red Door" }, _ => false, "French", (n, note) => null);
        Program.Check(same.Answers.Count == 0 && worse.Answers.Count == 0 && silent.Answers.Count == 0 && silent.Odd == 1,
            "the same answer, one no line holds, or none leaves the name as it was", "");
        var asked = new List<string>();
        realign.Run(new[] { "Red Door" }, _ => false, "French", (n, note) => { asked.Add(n + "|" + note); return null; });
        Program.Check(asked.Count == 1 && asked[0].StartsWith("Red Door|This text is a name of the game.", StringComparison.Ordinal), "the question is the name and its note", asked.Count > 0 ? asked[0] : "");
    }
}
