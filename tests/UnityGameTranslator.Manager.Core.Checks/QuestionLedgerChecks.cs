using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>The record of what a model said, by question: written by appending, read back exactly, never overwritten, every unreadable line named.</summary>
internal static class QuestionLedgerChecks
{
    /// <summary>
    /// A pass can be stopped anywhere (the program killed too) and picked up with nothing asked twice, WITHOUT the disk being asked after every answer (≈ 0.4 s each on the measuring machine; the
    /// prototype never did): an answer is handed to the system when it is given, the disk is asked at Settle (a step ends, the pass ends or stops).
    /// </summary>
    public static void Durability()
    {
        Program.Section("Question ledger: stopped anywhere, no disk request per answer");

        string folder = Path.Combine(Path.GetTempPath(), "ugt-check-ledger-" + Guid.NewGuid().ToString("N"));
        try
        {
            int asked = 0;
            string Ask(string q) { asked++; return "answer to " + q; }

            // a pass killed between two answers: nothing is settled, a new run over the same folder holds both and asks nothing
            var killed = new QuestionLedger(folder);
            var first = new PassAsker(killed, "routing", "m", "low", "r", 1, null, Ask);
            first.Ask("one"); first.Ask("two");
            killed.Settle();   // the process is gone: its files are let go of
            var resumed = new PassAsker(new QuestionLedger(folder), "routing", "m", "low", "r", 1, null, Ask);
            Program.Check(resumed.Peek("one") == "answer to one" && resumed.Peek("two") == "answer to two" && asked == 2,
                "a pass killed between two answers is picked up with both held: nothing is asked again", $"asked {asked}");

            // a pass killed in the middle of writing a line: the line is named unreadable, its question is asked again, and the new answer is not glued to it
            string file = Path.Combine(folder, "routing.ledger.jsonl");
            File.AppendAllText(file, "{\"pass\":1,\"model\":\"m\",\"effort\":\"low\",\"rule\":\"r\",\"question\":\"three\",\"answer\":\"ans");
            var afterLedger = new QuestionLedger(folder);
            var afterKill = new PassAsker(afterLedger, "routing", "m", "low", "r", 1, null, Ask);
            Program.Check(afterKill.Peek("three") is null && afterKill.Peek("two") == "answer to two", "a line cut off by a kill is no answer, the ones before it are", "");
            afterKill.Ask("three");
            afterLedger.Settle();
            var ledger = new QuestionLedger(folder);
            var read = ledger.Read("routing", out var unreadable);
            Program.Check(unreadable.Count == 1 && read.Count == 3 && read[2].Question == "three" && read[2].Answer == "answer to three",
                "the question cut off is asked again and its answer starts a line of its own", string.Join(" | ", unreadable));
            ledger.Settle();
            Program.Check(new QuestionLedger(folder).Read("routing", out _).Count == 3, "settling changes nothing that was written", "");

            // the disk is asked in Settle only: lexical, as the window's rules are
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            string? source = null;
            while (dir is not null && source is null)
            {
                string candidate = Path.Combine(dir.FullName, "src", "UnityGameTranslator.Manager.Core", "Extraction", "QuestionLedger.cs");
                if (File.Exists(candidate)) source = candidate;
                dir = dir.Parent;
            }

            Program.Check(source is not null, "the ledger's source is found", "this check reads it");
            if (source is null) return;
            string text = File.ReadAllText(source);
            int append = text.IndexOf("public void Append(", StringComparison.Ordinal), settle = text.IndexOf("public void Settle", StringComparison.Ordinal);
            Program.Check(append >= 0 && settle > append && !text[append..settle].Contains("Flush(true)", StringComparison.Ordinal) && text[settle..].Contains("Flush(true)", StringComparison.Ordinal),
                "an answer is not followed by a request to the disk: only Settle makes one", "");
            // …and a file is opened once, not for each answer: an append to a closed file cost what the file's size made it (412 ms at 5 MB, 809 ms at 10 MB, measured; 2 and 4 ms kept open)
            int open = text.IndexOf("private FileStream Open(", StringComparison.Ordinal);
            Program.Check(append >= 0 && open > append && !text[append..open].Contains("new FileStream", StringComparison.Ordinal) && text[open..settle].Contains("_open.TryGetValue", StringComparison.Ordinal),
                "an answer is written to the file the pass already holds open: no open and close per answer", "");
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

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
            ledger.Settle();
            File.AppendAllText(Path.Combine(folder, "routing.ledger.jsonl"), "this is not a line\n");
            ledger.Append(new LedgerEntry("routing", 3, "model-a", "low", "r1", "after the bad line", "ok"));
            var withBad = ledger.Read("routing", out var bad);
            Program.Check(bad.Count == 1 && bad[0].StartsWith("line 4:", StringComparison.Ordinal) && withBad.Count == 4 && withBad[^1].Question == "after the bad line",
                "a line that cannot be read is named with its number and the rest is read", string.Join(" | ", bad));
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }
}
