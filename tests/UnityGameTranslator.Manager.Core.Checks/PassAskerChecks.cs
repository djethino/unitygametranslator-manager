using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>A pass stopped in the middle of a step and taken up again: what was answered is not asked again, the rest is asked once, and the record ends as an uninterrupted pass's.</summary>
internal static class PassAskerChecks
{
    private static string NewFolder() => Path.Combine(Path.GetTempPath(), "ugt-check-asker-" + Guid.NewGuid().ToString("N"));

    public static void Resuming()
    {
        Program.Section("Pass asker: a pass stopped and taken up again");

        string interrupted = NewFolder(), whole = NewFolder(), changed = NewFolder();
        try
        {
            string rule = QuestionLedger.RuleOf("Say whether the text is in the language.");
            var questions = Enumerable.Range(0, 10).Select(i => "Is this text " + i + "?\nIt says: " + (char)('a' + i)).ToList();
            var calls = new List<string>();
            var person = new CancellationTokenSource();
            string Model(string q) { calls.Add(q); if (calls.Count == 4) person.Cancel(); return "answer to " + q.Split('\n')[0]; }
            var guard = new PassGuard(person.Token);

            // the first pass: the person stops it while it asks its fourth question; the fifth is not asked
            var ledger = new QuestionLedger(interrupted);
            var first = new PassAsker(ledger, "routing", "m", "low", rule, 1, guard, Model);
            bool stopped = false;
            try { foreach (var q in questions) first.Ask(q); } catch (OperationCanceledException) { stopped = true; }
            Program.Check(stopped && first.Asked == 4 && calls.Count == 4, "the person's stop ends the pass at the end of the question in hand: four asked, the fifth not", $"asked {first.Asked}");
            Program.Check(ledger.Read("routing", out _).Count == 4, "and what was answered is already in the record", "");
            ledger.Settle();   // what the end of a pass does

            // the pass is taken up again with the same number
            var secondLedger = new QuestionLedger(interrupted);
            var second = new PassAsker(secondLedger, "routing", "m", "low", rule, 1, new PassGuard(), Model);
            foreach (var q in questions) second.Ask(q);
            secondLedger.Settle();
            Program.Check(second.Reused == 4 && second.Asked == 6 && calls.Count == 10 && calls.Distinct().Count() == 10,
                "taken up again, it asks the six questions left and none of the four answered: ten questions, ten calls, none twice", $"reused {second.Reused}, asked {second.Asked}, calls {calls.Count}");

            // an uninterrupted pass writes the same record, byte for byte
            var plainLedger = new QuestionLedger(whole);
            var plain = new PassAsker(plainLedger, "routing", "m", "low", rule, 1, null, q => "answer to " + q.Split('\n')[0]);
            foreach (var q in questions) plain.Ask(q);
            plainLedger.Settle();
            Program.Check(File.ReadAllBytes(Path.Combine(interrupted, "routing.ledger.jsonl")).SequenceEqual(File.ReadAllBytes(Path.Combine(whole, "routing.ledger.jsonl"))),
                "the record of the stopped and resumed pass is the same bytes as that of one that was never stopped", "");

            // an instruction that changed: the old answers are not this one's, every question is asked again; the old ones stay
            var other = new PassAsker(new QuestionLedger(interrupted), "routing", "m", "low", QuestionLedger.RuleOf("Say whether the text is in the language, briefly."), 2, null, q => "again " + q.Split('\n')[0]);
            foreach (var q in questions) other.Ask(q);
            Program.Check(other.Reused == 0 && other.Asked == 10 && new QuestionLedger(interrupted).Read("routing", out _).Count == 20, "an instruction changed asks every question again and keeps the old answers", $"reused {other.Reused}");
        }
        finally { foreach (var f in new[] { interrupted, whole, changed }) if (Directory.Exists(f)) Directory.Delete(f, true); }
    }
}
