using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>The steps of the cold chain asking through the one door of a real pass: the routing's draws, the count of what was asked and what was already answered, a stop and a resume.</summary>
internal static class ColdChainAnswersChecks
{
    private static string NewFolder() => Path.Combine(Path.GetTempPath(), "ugt-check-chain-answers-" + Guid.NewGuid().ToString("N"));

    public static void Asking()
    {
        Program.Section("Cold chain answers: every step asks through the pass's one door");

        string folder = NewFolder(), record = NewFolder();
        try
        {
            // the draws of the routing question: two, and a third only when the first two differ
            var replies = new Dictionary<string, string[]>
            {
                ["same"] = new[] { "all", "all", "none" },
                ["split"] = new[] { "all", "some", "some" },
            };
            var calls = new List<string>();
            string Model(string q)
            {
                calls.Add(q);
                Program.Check(AskedRoutes.IsDraw(q, out var plain, out int n), "a routing question reaches the model as a numbered draw", q);
                return replies[plain][n - 1];
            }

            var ledger = new QuestionLedger(folder);
            var answers = ColdChainAnswers.Asked(step => new PassAsker(ledger, step, "m", "none", "r", 1, null, Model));
            Program.Check(answers.Routing.Get("same").SequenceEqual(new[] { "all", "all" }) && calls.Count == 2, "two draws that agree cost two requests", string.Join(" | ", calls));
            Program.Check(answers.Routing.Get("split").SequenceEqual(new[] { "all", "some", "some" }) && calls.Count == 5, "two draws that differ ask a third", calls.Count.ToString());
            Program.Check(RoutingAnswer.Of(answers.Routing.Get("split")) == "some" && calls.Count == 5, "asked again, the same question costs nothing: it is in the ledger", calls.Count.ToString());
            Program.Check(AskedRoutes.IsDraw(AskedRoutes.Draw("a question\nwith two lines", 3), out var back, out int number) && back == "a question\nwith two lines" && number == 3
                          && !AskedRoutes.IsDraw("a question", out _, out _), "a draw is told from the question it numbers, and a plain question is no draw", "");

            // a question nobody can answer is counted and leaves the line without a translation; a stop is not swallowed
            var running = new List<string>();
            var guard = new PassGuard(() => running, 1, long.MaxValue, () => 0);
            int asked = 0;
            var stopping = ColdChainAnswers.Asked(step => new PassAsker(new QuestionLedger(folder), step, "m", "none", "r", 1, guard, q =>
            {
                asked++;
                if (q == "unknown") throw new QuestionNotRecorded(q, "a record", null, 0, "");
                return "T:" + q;
            }));
            Program.Check(stopping.Translation("Hello") == "T:Hello" && stopping.Translation("unknown") is null && stopping.Unanswered("translation") == 1,
                "a question nobody can answer is counted, and the text has no translation yet", stopping.Unanswered("translation").ToString());
            running.Add("E:\\Games\\SomeGame");
            Program.Check(Throws<PassStopped>(() => stopping.Translation("Another")) && stopping.Unanswered("translation") == 1, "a game that starts stops the pass: it is neither an answer nor a miss", "");
            running.Clear();
            Program.Check(stopping.Translation("Hello") == "T:Hello" && asked == 2, "what was answered is not asked again, whatever happened to the others", asked.ToString());
            var counts = stopping.Counts().Single(c => c.Step == "translation");
            Program.Check(counts.Asked == 1 && counts.Reused == 1 && counts.Unanswered == 1, "the count of a step says asked, already answered and unanswerable", $"{counts.Asked} {counts.Reused} {counts.Unanswered}");

            // the stand-in of the prototype's record: the exact question, the Nth recorded draw, and it never invents
            Directory.CreateDirectory(record);
            File.WriteAllText(Path.Combine(record, "route-three.byquestion.json"), "{\"is it\":[\"all\",\"some\"]}");
            foreach (var f in new[] { "selection-cache.json", "shaping-cache.json", "holes-cache-units.json" }) File.WriteAllText(Path.Combine(record, f), "{\"q\":\"{}\"}");
            File.WriteAllText(Path.Combine(record, "translations-cold.json"), "{\"_uuid\":\"u\",\"Hello\":{\"v\":\"Bonjour\"}}");
            var model = new PrototypeModel(new PrototypeRecord(record));
            Program.Check(model.Answer("routing", AskedRoutes.Draw("is it", 2)) == "some" && model.Answer("translation", "Hello") == "Bonjour" && model.Answer("shaping", "q") == "{}",
                "the record's stand-in answers the question it holds, by its exact text", "");
            Program.Check(Throws<QuestionNotRecorded>(() => model.Answer("routing", AskedRoutes.Draw("is it", 3))) && Throws<QuestionNotRecorded>(() => model.Answer("translation", "Absent"))
                          && Throws<QuestionNotRecorded>(() => model.Answer("holes", "another question")), "and says so for the draw, the text or the question it does not hold", "");
        }
        finally { foreach (var f in new[] { folder, record }) if (Directory.Exists(f)) Directory.Delete(f, true); }
    }

    private static bool Throws<T>(Action act) where T : Exception
    {
        try { act(); return false; }
        catch (T) { return true; }
    }
}
