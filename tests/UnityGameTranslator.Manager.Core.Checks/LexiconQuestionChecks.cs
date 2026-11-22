using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.Extraction.Questions;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>The lexicon's question to the model: its text, its draws, and its answers kept apart. Every text here is invented.</summary>
internal static class LexiconQuestionChecks
{
    private static string NewFolder() => Path.Combine(Path.GetTempPath(), "ugt-lexq-" + Guid.NewGuid().ToString("N"));

    public static void Asking()
    {
        Program.Section("Lexicon: the question to the model");

        var lines = new List<(string Key, string Line)>
        {
            ("Take a gems bag", "Prenez un sac de pierres"), ("Sell the gems", "Vendez les pierres"), ("Gems are rare, and a very long sentence follows to be cut at a hundred and forty characters, which is quite a lot of text for a line that only says one small thing about the gems of a game", "Les joyaux sont rares"),
            ("Pick up gems\nnow", "Ramassez les joyaux"), ("Keep gems", "Gardez les joyaux"), ("Other", "Autre"),
        };
        var split = new LexiconSplits.Split("gems", "pierres", 2, "joyaux", 3, 5);
        string q = LexiconQuestion.Of("English", "French", split, lines);
        Program.Check(q.StartsWith("In this video game's French translation, lines holding the English word «gems»:\n- 2 lines write «pierres», such as:\n    Sell the gems → Vendez les pierres\n    Take a gems bag → Prenez un sac de pierres\n- 3 lines write «joyaux», such as:\n    Keep gems → Gardez les joyaux\n    Pick up gems now → Ramassez les joyaux\n", StringComparison.Ordinal),
            "each translation is shown with the shortest lines that write it, a line break read as a space", q);
        string longKey = lines[2].Key;
        Program.Check(q.Contains("    " + longKey[..140] + "… → Les joyaux sont rares\n")
                      && q.EndsWith("Is «gems» in these lines the name of a thing of this game (an object, a place, a role, something the player uses or does in the game), and are «pierres» and «joyaux» two names given to it?", StringComparison.Ordinal),
            "a line is cut at 140 characters, and the question names the word and its two translations", q);
        Program.Check(LexiconQuestion.Instruction == "You look at the translation of a video game. Answer only with what is asked.", "the model is told only to answer what is asked", "");

        // the draws: two that agree are the majority of three; a third is asked only when they differ
        string folder = NewFolder(), record = NewFolder();
        try
        {
            var replies = new Dictionary<string, string[]> { ["same"] = new[] { "yes", "yes", "no" }, ["split"] = new[] { "no", "yes", "yes" }, ["no"] = new[] { "no", "no", "yes" }, ["late"] = new[] { "yes", "no", "no" }, ["odd"] = new[] { "yes", "garbage", "yes" } };
            var calls = new List<string>();
            var ledger = new QuestionLedger(folder);
            var asked = ColdChainAnswers.Asked(step => new PassAsker(ledger, step, "m", "none", "r", 1, null, draw =>
            {
                calls.Add(draw);
                Program.Check(AskedRoutes.IsDraw(draw, out var plain, out int n), "a lexicon question reaches the model as a numbered draw", draw);
                return replies[plain][n - 1] == "garbage" ? "not json at all" : "{\"answer\":\"" + replies[plain][n - 1] + "\"}";
            }), mainPass: true);
            var thing = asked.Main!.OneThing!;
            Program.Check(thing("same") == true && calls.Count == 2, "two yes are the majority: two requests", string.Join(" | ", calls));
            Program.Check(thing("split") == true && calls.Count == 5, "a no then a yes asks a third, and the majority is yes", calls.Count.ToString());
            Program.Check(thing("no") == false && calls.Count == 7, "two no are the majority: two requests, no", calls.Count.ToString());
            Program.Check(thing("late") == false && calls.Count == 10, "a yes then two no is the majority no, whatever came first", calls.Count.ToString());
            Program.Check(thing("split") == true && calls.Count == 10, "asked again, the same question costs nothing: it is in the ledger", calls.Count.ToString());
            Program.Check(thing("odd") is null && asked.Left.Count(l => l.Step == "lexicon" && l.Final) == 1 && asked.Unanswered("lexicon") == 0,
                "a reply that is neither yes nor no is no answer, never a no: the model's (kept, said), not the server's", string.Join(" | ", asked.Left));

            // the stand-in of the prototype's record answers by the exact question and its draws, as the model would reply
            Directory.CreateDirectory(record);
            File.WriteAllText(Path.Combine(record, "route-three.byquestion.json"), "{}");
            foreach (var f in new[] { "selection-cache.json", "shaping-cache.json", "holes-cache-units.json" }) File.WriteAllText(Path.Combine(record, f), "{}");
            File.WriteAllText(Path.Combine(record, "translations-cold.json"), "{\"_uuid\":\"u\"}");
            File.WriteAllText(Path.Combine(record, "translations-cold.json.lexicon.json"), "{\"a pair\":[\"yes\",\"no\",\"yes\"]}");
            var model = new PrototypeModel(new PrototypeRecord(record));
            Program.Check(model.Answer("lexicon", AskedRoutes.Draw("a pair", 2)) == "{\"answer\":\"no\"}", "the record's stand-in answers a draw of a question it holds", "");
            bool Throws(Action a) { try { a(); return false; } catch (QuestionNotRecorded) { return true; } }
            Program.Check(Throws(() => model.Answer("lexicon", AskedRoutes.Draw("another pair", 1))) && Throws(() => model.Answer("lexicon", AskedRoutes.Draw("a pair", 4))), "and says so for a question or a draw it does not hold", "");
        }
        finally { foreach (var f in new[] { folder, record }) if (Directory.Exists(f)) Directory.Delete(f, true); }

        Program.Check(PassSteps.Of("lexicon") is { IsAskable: true, Kind: "glossary", Reasons: false } && PassSteps.Of("lexicon")!.Schema == ShapingQuestion.YesNoSchema,
            "the lexicon is a step of the chain: yes or no, no reasoning, chosen with the glossary", "");
    }
}
