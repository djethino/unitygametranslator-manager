using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.Model;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>
/// The phases of the chain as a person runs, redoes and reads them: which registers each holds, where each stands (done, out of date, failed) by the fingerprints of what it took and gave,
/// what a phase run alone leaves, and the erasing of ONE phase's answers. Every text here is invented.
/// </summary>
internal static class PhaseChecks
{
    private static string NewFolder() => Path.Combine(Path.GetTempPath(), "ugt-check-phases-" + Guid.NewGuid().ToString("N"));

    private static readonly PassContext Context = new("A Game", "English", "French");

    private static Func<string, SmartChoice> Choosing(string model) =>
        _ => new SmartChoice(new SmartKindChoice { Model = model, Effort = null }, SmartChoiceSource.AllActions);

    public static void Phases()
    {
        Program.Section("Phases: which registers each holds, and where each stands");

        var every = PassPhases.All.SelectMany(p => p.Steps).ToList();
        Program.Check(every.Count == PassSteps.All.Count && every.Distinct().Count() == every.Count && PassSteps.All.All(s => every.Contains(s.Id)),
            "every register of the ledger belongs to exactly one phase", $"{every.Count} of {PassSteps.All.Count}");
        Program.Check(PassPhases.All.All(p => p.Steps.All(s => p.Kinds.Contains(PassSteps.Of(s)!.Kind))), "and the model asked for each of its registers is among the kinds of its phase (the line breaks follow the shaping's model)", "");

        string folder = NewFolder();
        try
        {
            var writer = new PhaseWriter(folder, kind => "m/recommended");
            PhaseReport Report(string id, string taken, string given) => new(id, taken, given, 3, id + ": 3", new PhaseResult(new[] { "A" }, new[] { (IReadOnlyList<string>)new[] { "x" } }));
            writer.Reached(Report("families", "g0", "g1"));
            writer.Reached(Report("filter", "g1", "g2"));
            writer.Reached(Report("formatting", "g2", "g3"));
            var states = PhaseStates.Of(folder).Select(s => s.State).ToList();
            Program.Check(states.SequenceEqual(new[] { PhaseState.Done, PhaseState.Done, PhaseState.Done, PhaseState.NotRun, PhaseState.NotRun, PhaseState.NotRun }), "phases the chain reached are done, the others not run", string.Join(",", states));
            Program.Check(PhaseStates.Of(folder)[3].WhyNotNow is null && PhaseStates.Of(folder)[4].WhyNotNow == "Run Placeholders first." && PhaseStates.Of(folder)[1].WhyNotNow is null,
                "a phase may be run when the one before it is done; otherwise it says which to run first", PhaseStates.Of(folder)[4].WhyNotNow ?? "");

            // the phase before is run again with another model and gives another result: what was given to the ones after is no longer what it gives
            writer.Reached(Report("filter", "g1", "g2-other"));
            var after = PhaseStates.Of(folder);
            Program.Check(after[1].State == PhaseState.Done && after[2].State == PhaseState.OutOfDate && after[3].State == PhaseState.NotRun
                          && after[3].WhyNotNow == "Text formatting is out of date. Run it again first.",
                "run again, a phase makes the ones after it out of date: they were given another result; and they are not run until it is run", string.Join(",", after.Select(s => s.State)));

            // the same models and the same result: the phase is not made again, its date stays
            var records = PhaseStore.Read(folder);
            var at = records["families"].At;
            new PhaseWriter(folder, kind => "m/recommended").Reached(Report("families", "g0", "g1"));
            Program.Check(PhaseStore.Read(folder)["families"].At == at, "a phase replayed from the answers with the same result keeps its date", "");
            new PhaseWriter(folder, kind => "other/recommended").Reached(Report("families", "g0", "g1"));
            Program.Check(PhaseStore.Read(folder)["families"].At >= at && PhaseStore.Read(folder)["families"].Models[0] == "hypotheses=other/recommended", "…and with another model it is dated again and says which model gave it", string.Join(",", PhaseStore.Read(folder)["families"].Models));

            // a run that stopped on a fact: the phase it was in says so, and keeps the result of the run before
            var failing = new PhaseWriter(folder, kind => "m/recommended");
            failing.Reached(Report("families", "g0", "g1"));
            failing.Failed("The AI server answered 500.");
            var failed = PhaseStates.Of(folder);
            Program.Check(failed[1].State == PhaseState.Failed && failed[1].Record!.Failure == "The AI server answered 500." && PhaseStore.ReadResult(folder, "filter") is not null && failed[1].Record!.Given == "g2-other",
                "a phase that failed says the fact and keeps its last good result, with what it gave", failed[1].Record?.Failure ?? "");
            Program.Check(failed[2].WhyNotNow == "Run Text filter first.", "the phase after a failed one says to run it first", failed[2].WhyNotNow ?? "");
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    public static void Reading()
    {
        Program.Section("Reading what a step left");

        IReadOnlyList<string> Row(string language) => new[] { "a place", language, "3", "x" };
        Program.Check(!PassPhases.LeftOut(Row("kept")) && !PassPhases.LeftOut(Row("mixed")) && !PassPhases.LeftOut(Row("a part cut out: kept")) && PassPhases.LeftOut(Row("not English"))
                      && PassPhases.LeftOut(Row("no answer")) && PassPhases.LeftOut(Row("a copy beside the English one")),
            "what the text filter left out is what is not kept, mixed or a kept part: the rows a person judges it by", "");

        string folder = NewFolder();
        try
        {
            Directory.CreateDirectory(folder);
            Program.Check(SmartGameState.TranslationRows(folder) is null, "no file, nothing to read", "");
            File.WriteAllText(Path.Combine(folder, "translation.json"), "{\"_uuid\":\"u\",\"Hello\":{\"v\":\"Bonjour\",\"t\":\"A\"},\"Core\":{\"v\":\"Cœur\",\"t\":\"A\",\"term\":true},\"_Start\":{\"v\":\"Début\"}}");
            var rows = SmartGameState.TranslationRows(folder)!;
            Program.Check(rows.Rows.Count == 3 && rows.Rows[0].SequenceEqual(new[] { "Hello", "Bonjour", "" }) && rows.Rows[1][2] == "term" && rows.Rows[2][0] == "_Start",
                "the file is read as text, translation and kind: a term is said, metadata is not a row, a text that begins with an underscore is", string.Join(" | ", rows.Rows.Select(r => string.Join(",", r))));
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    public static void Erasing()
    {
        Program.Section("Erasing one phase's answers, and only those");

        string folder = NewFolder();
        try
        {
            var ledger = new QuestionLedger(folder);
            string routingRule = PassSteps.RuleOf(PassSteps.Of("routing")!, Context), selectionRule = PassSteps.RuleOf(PassSteps.Of("selection")!, Context), holesRule = PassSteps.RuleOf(PassSteps.Of("holes")!, Context);
            ledger.Append(new LedgerEntry("routing", 1, "a", "recommended", routingRule, "q1", "x"));
            ledger.Append(new LedgerEntry("routing", 1, "a", "recommended", routingRule, "q2", "x"));
            ledger.Append(new LedgerEntry("routing", 1, "b", "recommended", routingRule, "q1", "x"));
            ledger.Append(new LedgerEntry("selection", 1, "a", "recommended", selectionRule, "q3", "x"));
            ledger.Append(new LedgerEntry("holes", 1, "a", "recommended", holesRule, "q4", "x"));
            ledger.Settle();   // the pass is over: erasing is the person's act, with nothing held open
            new PhaseWriter(folder, _ => "a/recommended").Reached(new PhaseReport("filter", "t", "g", 2, "s", new PhaseResult(new[] { "A" }, new[] { (IReadOnlyList<string>)new[] { "x" } })));

            int gone = SmartGameState.DeletePhaseAnswers(folder, PassPhases.Of("filter")!, Context, Choosing("a"));
            Program.Check(gone == 3 && ledger.Read("routing", out _).Single().Model == "b" && ledger.Read("selection", out _).Count == 0 && ledger.Read("holes", out _).Count == 1,
                "the answers of the phase for the model chosen go; the other model's stay; the other phases are not touched", $"{gone} questions went");
            Program.Check(PhaseStore.Read(folder).ContainsKey("filter"), "the record of the phase stays (it still says what the last run gave): the phases after it are told out of date by their own", "");
            Program.Check(SmartGameState.DeletePhaseAnswers(folder, PassPhases.Of("filter")!, Context, Choosing("a")) == 0, "erasing again erases nothing", "");

            SmartGameState.DeleteAnswers(folder);
            Program.Check(!File.Exists(Path.Combine(folder, "phases.json")) && PhaseStore.ReadResult(folder, "filter") is null && ledger.Read("routing", out _).Count == 0,
                "erasing the whole game takes the records and the results of the phases with the answers", "");
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }
}
