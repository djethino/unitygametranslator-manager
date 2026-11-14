using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>The record of what a model said, by question: written by appending, read back exactly, never overwritten, every unreadable line named.</summary>
internal static class QuestionLedgerChecks
{
    public static void Recording()
    {
        Program.Section("Question ledger: what a model said, by question");

        string folder = Path.Combine(Path.GetTempPath(), "ugt-check-ledger-" + Guid.NewGuid().ToString("N"));
        try
        {
            var ledger = new QuestionLedger(folder);
            string half = "half " + (char)0xD800 + " of a pair, a separator " + (char)0x2028 + " and a quote \" with a back\\slash\tand a tab";
            ledger.Append(new LedgerEntry("routing", 1, "model-a", "low", "r1", "Is it text?\r\nLine two", "yes"));
            ledger.Append(new LedgerEntry("routing", 1, "model-a", "low", "r1", half, "no\nbecause\r\nof it"));
            var read = ledger.Read("routing", out var unreadable);
            Program.Check(unreadable.Count == 0 && read.Count == 2 && read[0].Question == "Is it text?\nLine two" && read[1].Question == half && read[1].Answer == "no\nbecause\r\nof it",
                "a question and an answer are read back exactly, a half surrogate and a separator included; a question's line ends are LF", read.Count.ToString());

            long size = new FileInfo(Path.Combine(folder, "routing.ledger.jsonl")).Length;
            ledger.Append(new LedgerEntry("routing", 2, "model-a", "low", "r1", "Is it text?\nLine two", "no, on second thought"));
            Program.Check(new FileInfo(Path.Combine(folder, "routing.ledger.jsonl")).Length > size && ledger.Read("routing", out _).Count == 3 && ledger.Read("routing", out _)[0].Answer == "yes",
                "a question asked again adds a line: the first answer is still there, the file only grows", "");
            var store = ledger.Store("routing", "model-a", "low", "r1");
            Program.Check(store.Get("Is it text?\r\nLine two") == "no, on second thought" && store.Get(half) == "no\nbecause\r\nof it",
                "a replay finds the question whatever its line ends, and the latest pass is the answer", "");
            Program.Check(ledger.NextPass("routing") == 3 && ledger.NextPass("holes") == 1, "the next pass is one more than the last of the step", ledger.NextPass("routing").ToString());

            // another instruction: the same question, the same model and level, an instruction changed by one letter is another's — not answered
            Program.Check(!ledger.Store("routing", "model-a", "low", QuestionLedger.RuleOf("Answer yes or no.")).TryGet("Is it text?\nLine two", out _)
                          && QuestionLedger.RuleOf("Answer yes or no.") != QuestionLedger.RuleOf("Answer yes or no") && QuestionLedger.RuleOf("a\r\nb") == QuestionLedger.RuleOf("a\nb")
                          && QuestionLedger.RuleOf("x").Length == 16,
                "an answer is read only for the instruction it was given under: a changed instruction does not read an old answer; line ends do not change the fingerprint", "");
            // another model, another level: the question is held, for someone else — said, not answered
            Program.Check(!ledger.Store("routing", "model-b", "low", "r1").TryGet("Is it text?\nLine two", out _) && !ledger.Store("routing", "model-a", "none", "r1").TryGet("Is it text?\nLine two", out _),
                "a question answered by another model or at another level is not an answer for this one", "");
            Program.Check(ledger.AnsweredBy("routing", "Is it text?\r\nLine two").SequenceEqual(new[] { ("model-a", "low", "r1") }), "…and who answered it can be said", "");
            bool stopped = false;
            try { ledger.Store("routing", "model-b", "low", "r1").Get("Is it text?\nLine two"); } catch (QuestionNotRecorded) { stopped = true; }
            Program.Check(stopped, "a replay of a question it does not hold stops and says so", "");

            // a line nobody can read is named with its number, the others are read
            File.AppendAllText(Path.Combine(folder, "routing.ledger.jsonl"), "this is not a line\n");
            ledger.Append(new LedgerEntry("routing", 3, "model-a", "low", "r1", "after the bad line", "ok"));
            var withBad = ledger.Read("routing", out var bad);
            Program.Check(bad.Count == 1 && bad[0].StartsWith("line 4:", StringComparison.Ordinal) && withBad.Count == 4 && withBad[^1].Question == "after the bad line",
                "a line that cannot be read is named with its number and the rest is read", string.Join(" | ", bad));
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }
}
