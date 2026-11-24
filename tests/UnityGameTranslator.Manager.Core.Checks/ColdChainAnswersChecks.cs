using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.GameFiles;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>The steps of the cold chain asking through the one door of a real pass: the routing's draws, the count of what was asked and what was already answered, a stop and a resume.</summary>
internal static class ColdChainAnswersChecks
{
    private static string Here([System.Runtime.CompilerServices.CallerFilePath] string path = "") => path;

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
                // what a real model sends: the object its schema asks for, spaced however the server pleases (the draws of one question do not agree on it)
                return n % 2 == 0 ? "{\n  \"answer\": \"" + replies[plain][n - 1] + "\"\n}" : "{\n\"answer\": \"" + replies[plain][n - 1] + "\"\n}";
            }

            var ledger = new QuestionLedger(folder);
            var answers = ColdChainAnswers.Asked(step => new PassAsker(ledger, step, "m", "none", "r", 1, null, Model));
            Program.Check(answers.Routing.Get("same").SequenceEqual(new[] { "all", "all" }) && calls.Count == 2, "two draws that agree cost two requests", string.Join(" | ", calls));
            Program.Check(answers.Routing.Get("split").SequenceEqual(new[] { "all", "some", "some" }) && calls.Count == 5, "two draws that differ ask a third", calls.Count.ToString());
            Program.Check(RoutingAnswer.Of(answers.Routing.Get("split")) == "some" && calls.Count == 5, "asked again, the same question costs nothing: it is in the ledger", calls.Count.ToString());
            // the routing of a place, from the replies a real model gave (kept as they came: formatted JSON), keeps what the model says is in the language
            var places = new[] { "all", "some", "none" }.Select(w => new GameUnit { Id = "field:G.C:" + w, Texts = new List<string> { w }, Path = new List<string> { "p" }, Last = new List<string> { "" }, Asset = new List<int> { -1 } }).ToList();
            var routedLedger = new QuestionLedger(NewFolder());
            var realAsker = new PassAsker(routedLedger, "routing", "m", "none", "r", 1, null, q =>
            {
                AskedRoutes.IsDraw(q, out var plain, out int draw);
                string word = new[] { "all", "some", "none" }.First(w => plain.Contains("\n- " + w + "\n", StringComparison.Ordinal) || plain.TrimEnd().EndsWith("\n- " + w, StringComparison.Ordinal));
                return draw % 2 == 0 ? "{\n  \"answer\": \"" + word + "\"\n}" : "{\n\"answer\": \"" + word + "\"\n}";
            });
            var routed = ExtractionReplay.Route(places, places, null, "English", new AskedRoutes(realAsker));
            Program.Check(routed.Answers.Count == 3 && routed.Answers["field:G.C:all"] == "all" && routed.Answers["field:G.C:some"] == "some" && routed.Answers["field:G.C:none"] == "none"
                          && routed.Kept("field:G.C:all") && routed.Kept("field:G.C:some") && !routed.Kept("field:G.C:none"),
                "a place the model says is « all » or « some » English goes on, and « none » does not: what a real model sends is read, not only what the record held", string.Join(",", routed.Answers.Select(p => p.Key.Split(':')[^1] + "=" + p.Value)));
            Program.Check(routed.DrawsOf("field:G.C:some") == "some, some" && routed.DrawsOf("field:G.C:none") == "none, none" && routed.DrawsOf("nowhere") == "none recorded",
                "the answer of EACH draw is kept beside the majority, for the person who reads why a place was kept", routed.DrawsOf("field:G.C:some"));
            var odd = Throws<QuestionNotRecorded>(() => new AskedRoutes(new PassAsker(ledger, "routing", "m", "none", "r", 1, null, _ => "all")).Get("a reply that is only a word"));
            Program.Check(odd, "a reply that is not the object of the schema is no answer, never taken for one", "");
            Program.Check(AskedRoutes.IsDraw(AskedRoutes.Draw("a question\nwith two lines", 3), out var back, out int number) && back == "a question\nwith two lines" && number == 3
                          && !AskedRoutes.IsDraw("a question", out _, out _), "a draw is told from the question it numbers, and a plain question is no draw", "");
            Program.Check(AskedRoutes.Sent(AskedRoutes.Draw("a question\n- its one text", 2)) == "a question\n- its one text" && AskedRoutes.Sent("a plain question") == "a plain question",
                "the number of a draw is the ledger's, never read by the model: it would stand as one more text under the question", AskedRoutes.Sent(AskedRoutes.Draw("q", 2)));
            var heard = new List<string>();
            var asIs = new PassAsker(new QuestionLedger(NewFolder()), "shaping", "m", "none", "r", 1, null, q => { heard.Add(q); return "{\"answer\":\"yes\"}"; });
            asIs.Ask("a place\r\n  its text\r\n");
            asIs.Ask("a place\n  its text\n");
            Program.Check(heard.Count == 1 && heard[0] == "a place\r\n  its text\r\n",
                "the model reads a question with the line ends it was written with; the ledger keeps it with LF alone, so the same question written the other way is not asked twice", string.Join(" | ", heard.Select(h => h.Replace("\r", "<CR>").Replace("\n", "<LF>"))));
            string passModel = File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", "src", "UnityGameTranslator.Manager.Core", "Extraction", "PassModel.cs")));
            Program.Check(passModel.Contains("AskStructuredAsync(server.Url!, choice.Model, spec.Instruction!(_context), sent,", StringComparison.Ordinal),
                "a structured question goes to the server without the number of its draw", "PassModel.AskWith");

            // a question nobody can answer is counted and leaves the line without a translation; a stop is not swallowed
            var person = new CancellationTokenSource();
            var guard = new PassGuard(person.Token);
            int asked = 0;
            var stopping = ColdChainAnswers.Asked(step => new PassAsker(new QuestionLedger(folder), step, "m", "none", "r", 1, guard, q =>
            {
                asked++;
                if (q == "unknown") throw new QuestionNotRecorded(q, "a record", null, 0, "");
                return "T:" + q;
            }));
            Program.Check(stopping.Translation("Hello") == "T:Hello" && stopping.Translation("unknown") is null && stopping.Unanswered("translation") == 1,
                "a question nobody can answer is counted, and the text has no translation yet", stopping.Unanswered("translation").ToString());
            person.Cancel();
            Program.Check(Throws<OperationCanceledException>(() => stopping.Translation("Another")) && stopping.Unanswered("translation") == 1, "the person's stop ends the pass: it is neither an answer nor a miss", "");
            Program.Check(stopping.Translation("Hello") == "T:Hello" && asked == 2, "what was answered is not asked again, whatever happened to the others", asked.ToString());
            var counts = stopping.Counts().Single(c => c.Step == "translation");
            Program.Check(counts.Asked == 1 && counts.Reused == 1 && counts.Unanswered == 1, "the count of a step says asked, already answered and unanswerable", $"{counts.Asked} {counts.Reused} {counts.Unanswered}");

            // 🔴 a ledger the stand-in wrote is a BENCH's: a real pass is answered nothing from it (the model and the instruction's fingerprint differ, and a
            // translation asked « by key » is not the real prompt)
            string bench = NewFolder();
            try
            {
                var benchLedger = new QuestionLedger(bench);
                var stand = new PassAsker(benchLedger, "translation", PrototypeModel.Name, "none", PrototypeModel.Rule, 1, null, q => "Bonjour");
                stand.Ask("Hello");
                foreach (var (modelName, effort, rule) in new[] { ("a-real-model", "none", PrototypeModel.Rule), (PrototypeModel.Name, "none", QuestionLedger.RuleOf("the real instruction")), (PrototypeModel.Name, "low", PrototypeModel.Rule) })
                {
                    int realCalls = 0;
                    var real = new PassAsker(benchLedger, "translation", modelName, effort, rule, 2, null, q => { realCalls++; return "real answer"; });
                    Program.Check(real.Ask("Hello") == "real answer" && real.Reused == 0 && realCalls == 1,
                        $"a pass with another model, level or instruction than the bench's is answered nothing from a bench ledger ({modelName} / {effort})", $"reused {real.Reused}");
                }
                Program.Check(!SmartGameState.Folder(new SmartSettingsChecks.FolderPlatform(folder), Path.Combine(bench, "Game"), SmartOperations.Extraction).StartsWith(bench, StringComparison.Ordinal),
                    "and the product keeps its answers in the Manager's own folder, never where a bench left its ledgers", "");
            }
            finally { if (Directory.Exists(bench)) Directory.Delete(bench, true); }

            // the stand-in of the prototype's record: the exact question, the Nth recorded draw, and it never invents
            Directory.CreateDirectory(record);
            File.WriteAllText(Path.Combine(record, "route-three.byquestion.json"), "{\"is it\":[\"all\",\"some\"]}");
            foreach (var f in new[] { "selection-cache.json", "shaping-cache.json", "holes-cache-units.json" }) File.WriteAllText(Path.Combine(record, f), "{\"q\":\"{}\"}");
            File.WriteAllText(Path.Combine(record, "translations-cold.json"), "{\"_uuid\":\"u\",\"Hello\":{\"v\":\"Bonjour\"}}");
            var model = new PrototypeModel(new PrototypeRecord(record));
            Program.Check(RoutingAnswer.WordOf(model.Answer("routing", AskedRoutes.Draw("is it", 2))) == "some" && model.Answer("translation", "Hello") == "Bonjour" && model.Answer("shaping", "q") == "{}",
                "the record's stand-in answers the question it holds, by its exact text", "");
            Program.Check(Throws<QuestionNotRecorded>(() => model.Answer("routing", AskedRoutes.Draw("is it", 3))) && Throws<QuestionNotRecorded>(() => model.Answer("translation", "Absent"))
                          && Throws<QuestionNotRecorded>(() => model.Answer("holes", "another question")), "and says so for the draw, the text or the question it does not hold", "");
        }
        finally { foreach (var f in new[] { folder, record }) if (Directory.Exists(f)) Directory.Delete(f, true); }
    }

    public static void State()
    {
        Program.Section("Smart game state: what is kept for a game, read from its folder");

        string data = NewFolder();
        try
        {
            var platform = new SmartSettingsChecks.FolderPlatform(data);
            string one = SmartGameState.Folder(platform, Path.Combine(data, "Games", "Some Game"), SmartOperations.Extraction), same = SmartGameState.Folder(platform, Path.Combine(data, "GAMES", "Some Game") + Path.DirectorySeparatorChar, SmartOperations.Extraction);
            string other = SmartGameState.Folder(platform, Path.Combine(data, "Games", "Other Game"), SmartOperations.Extraction);
            Program.Check(one == same && one != other && one.StartsWith(data, StringComparison.Ordinal) && !one.Contains("Games\\"),
                "a game's folder is the Manager's own, the same for the same game however its path is spelled, and another for another game", one);

            Program.Check(!SmartGameState.Read(one, SmartOperations.Extraction).Started && SmartGameState.Read(one, SmartOperations.Extraction).Answers == 0 && SmartGameState.Read(one, SmartOperations.Extraction).Steps.Count == SmartOperations.Extraction.Steps.Count,
                "a game nothing was kept for has every step at zero and has not started", "");

            var ledger = new QuestionLedger(one);
            ledger.Append(new LedgerEntry("routing", 1, "m", "none", "r", "q1", "all"));
            ledger.Append(new LedgerEntry("routing", 1, "m", "none", "r", "q2", "none"));
            ledger.Append(new LedgerEntry("routing", 2, "m", "none", "r", "q1", "all"));
            ledger.Append(new LedgerEntry("translation", 1, "m", "none", "r", "Hello", "Bonjour"));
            File.AppendAllText(ledger.PathOf("holes"), "not a ledger line\n");
            SmartGameState.WriteReading(one, new[] { "game: 8 sources", "routing: 2 units asked" }, new DateTimeOffset(2026, 11, 14, 9, 0, 0, TimeSpan.Zero));

            var state = SmartGameState.Read(one, SmartOperations.Extraction);
            var routing = state.Steps.Single(s => s.Step == "routing");
            Program.Check(state.Started && routing.Answers == 3 && routing.Questions == 2 && routing.LastPass == 2 && routing.Bytes > 0 && routing.Label == "Language detection"
                          && state.Steps.Single(s => s.Step == "translation").Answers == 1 && state.Answers == 4,
                "the answers kept are counted per step — every pass, the distinct questions, the last pass — under the step's name on the screens", $"{routing.Answers} {routing.Questions} {routing.LastPass}");
            Program.Check(state.Steps.Single(s => s.Step == "holes").Unreadable.Count == 1 && state.Steps.Single(s => s.Step == "holes").Answers == 0,
                "a line that cannot be read is named, never dropped quietly", string.Join(" | ", state.Steps.Single(s => s.Step == "holes").Unreadable));
            Program.Check(state.LastReading is { } r && r.At.Year == 2026 && r.Lines.Count == 2 && routing.Found == "routing: 2 units asked" && state.Steps.Single(s => s.Step == "shaping").Found is null,
                "what the last reading found is shown beside the step it belongs to, and a step it said nothing of shows nothing", "");

            long before = state.Bytes;
            new StoredCalibration(StoredCalibration.PathIn(one), "m").Observe(0.3);
            var (answers, bytes) = SmartGameState.DeleteAnswers(one, SmartOperations.Extraction);
            var after = SmartGameState.Read(one, SmartOperations.Extraction);
            Program.Check(!File.Exists(StoredCalibration.PathIn(one)), "the figure a server gave for the prompts goes with the answers it cut the questions of", "");
            Program.Check(answers == 4 && bytes == before && after.Answers == 0 && after.LastReading is not null && after.Steps.All(s => s.Unreadable.Count == 0),
                "deleting the answers says how many and how big, removes all of them and keeps the reading of the files (it is no answer)", $"{answers} {bytes} {before}");
        }
        finally { if (Directory.Exists(data)) Directory.Delete(data, true); }
    }

    private static bool Throws<T>(Action act) where T : Exception
    {
        try { act(); return false; }
        catch (T) { return true; }
    }
}
