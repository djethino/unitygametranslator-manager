using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.Model;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>What the optimization needs before it starts: each reason it cannot start is a sentence, in the order a person fixes them; and what its phases are. Invented texts only.</summary>
internal static class OptimizationPlanChecks
{
    private static OptimizationRead Lines(string json = "{ \"Gate\": { \"v\": \"Portail\", \"t\": \"A\" } }") => OptimizationFile.Read(json);

    private static OptimizationPassInputs Ready(OptimizationRead? reading = null, bool noFile = false, string? from = "English", string? into = "French", SmartServer? server = null, Func<string, SmartChoice>? choice = null, int modReads = 2, string? cannotApply = null) =>
        new(noFile ? null : reading ?? Lines(), from, into, server ?? new SmartServer("http://127.0.0.1:1", null, SmartServerSource.Own),
            choice ?? (k => new SmartChoice(new SmartKindChoice { Model = "m" }, SmartChoiceSource.SmartDefaults)), modReads, cannotApply);

    public static void Planning()
    {
        Program.Section("Optimization: what it needs before it starts");

        Program.Check(OptimizationPlan.Refusals(Ready()).Count == 0, "a translation with a line, two languages that differ, a server, a model for every kind and a mod that reads the format 2: nothing refuses", "");
        var none = OptimizationPlan.Refusals(Ready(noFile: true));
        Program.Check(none.Count == 1 && none[0].Text == OptimizationPlan.NoFile, "a game with no translation says there is nothing to optimize, and that Extraction makes one", none.FirstOrDefault()?.Text ?? "");
        var unreadable = OptimizationPlan.Refusals(Ready(reading: Lines("[1]")));
        Program.Check(unreadable.Count == 1 && unreadable[0].Text.Contains("not a translation", StringComparison.Ordinal), "a file that cannot be read says so, and nothing else is asked of the person", unreadable.FirstOrDefault()?.Text ?? "");
        var empty = OptimizationPlan.Refusals(Ready(reading: Lines("{}")));
        Program.Check(empty.Count == 1 && empty[0].Text.Contains("no line", StringComparison.Ordinal), "a translation with no line has nothing to optimize", empty.FirstOrDefault()?.Text ?? "");
        Program.Check(OptimizationPlan.Refusals(Ready(from: null)).Single().Text == "Choose the language this game is written in."
                      && OptimizationPlan.Refusals(Ready(into: null)).Single().Text == "Choose the language to translate into."
                      && OptimizationPlan.Refusals(Ready(from: "French")).Single().Text == "The game's language and the translation's are the same.",
            "the languages say which one is missing, or that they are the same: the extraction's own words", "");
        var server = OptimizationPlan.Refusals(Ready(server: new SmartServer(null, null, SmartServerSource.NotSet)));
        Program.Check(server.Count == 1 && server[0].WayOut == SmartWayOut.OpenModDefaults, "no server: said, with Mod defaults as the way out", server.FirstOrDefault()?.Text ?? "");
        var model = OptimizationPlan.Refusals(Ready(choice: k => k == "glossary" ? new SmartChoice(null, SmartChoiceSource.NotSet) : new SmartChoice(new SmartKindChoice { Model = "m" }, SmartChoiceSource.SmartDefaults)));
        Program.Check(model.Count == 1 && model[0].WayOut == SmartWayOut.OpenSmartDefaults && model[0].Text.Contains("Glossary", StringComparison.Ordinal), "a kind with no model is named, with Smart defaults as the way out", model.FirstOrDefault()?.Text ?? "");
        Program.Check(OptimizationPlan.Refusals(Ready(choice: k => new SmartChoice(null, SmartChoiceSource.NotSet)), new[] { "glossary" }).Single().Text.Contains("Glossary", StringComparison.Ordinal)
                      && !OptimizationPlan.Refusals(Ready(choice: k => k == "glossary" ? new SmartChoice(new SmartKindChoice { Model = "m" }, SmartChoiceSource.SmartDefaults) : new SmartChoice(null, SmartChoiceSource.NotSet)), new[] { "glossary" }).Any(),
            "a phase run alone is only held to the kinds it asks", "");
        var cannot = OptimizationPlan.Refusals(Ready(cannotApply: "Signed in as another account."));
        Program.Check(cannot.Count == 1 && cannot[0].Text == "Signed in as another account.", "an account that could never receive the file is said before anything else: a pass of hours must not end in a file that cannot be put in the game", "");
        var old = OptimizationPlan.Refusals(Ready(modReads: 1));
        Program.Check(old.Count == 1 && old[0].Text == UnityGameTranslator.Manager.Core.Install.FormatGuard.Sentence(1, 2) && OptimizationPlan.ResultFormat == 2,
            "a mod that reads only the format 1 is refused BEFORE the pass, in the guard's own sentence: the file it makes is of the format 2", old.FirstOrDefault()?.Text ?? "");
        Program.Check(OptimizationPlan.Refusals(Ready(from: null, modReads: 1)).Count == 2, "reasons are all given in the order a person fixes them, not the first alone", "");

        // the extraction's refusals are what they were: both go through the same rule for the languages, the server and the models
        var asExtraction = SmartPassPlan.SetupRefusals("English", "French", new SmartServer("u", null, SmartServerSource.Own), _ => new SmartChoice(null, SmartChoiceSource.NotSet), new[] { "translation", "translation" }, null);
        Program.Check(asExtraction.Count == 1 && asExtraction[0].Text == "No model is chosen for Translation.", "the shared rule names a kind once, however many steps ask it", asExtraction.FirstOrDefault()?.Text ?? "");
    }

    public static void Phases()
    {
        Program.Section("Optimization: its phases");

        var operation = SmartOperations.Optimization;

        // « Ask again » on the checks forgets the texts the checks asked again (kept in the captured keys' register), and nothing of the captured keys' own
        string folder = Path.Combine(Path.GetTempPath(), "ugt-forget-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            void Fill()
            {
                var ledger = new QuestionLedger(folder);
                ledger.Remove(QuestionLedger.LeftOf("translation"), _ => true);
                ledger.Append(new LedgerEntry(QuestionLedger.LeftOf("translation"), 1, "m", "recommended", "r", "Plain text", ""));
                ledger.Append(new LedgerEntry(QuestionLedger.LeftOf("translation"), 1, "m", "recommended", "r", LineQuestion.RepassKey("small", "Asked again"), ""));
                ledger.Settle();
            }
            Fill();
            int checks = SmartGameState.ForgetLeft(folder, operation.Phases.Single(p => p.Id == "controls"), operation.Phases);
            var left = new QuestionLedger(folder).Read(QuestionLedger.LeftOf("translation"), out _);
            Program.Check(checks == 1 && left.Count == 1 && left[0].Question == "Plain text",
                "Ask again on Checks forgets the texts the checks asked again, never a captured key's own question", $"{checks} forgotten, left: {string.Join(" | ", left.Select(e => e.Question))}");
            Fill();
            int captured = SmartGameState.ForgetLeft(folder, operation.Phases.Single(p => p.Id == OptimizationPhases.Captured), operation.Phases);
            left = new QuestionLedger(folder).Read(QuestionLedger.LeftOf("translation"), out _);
            Program.Check(captured == 1 && left.Count == 1 && LineQuestion.IsRepass(left[0].Question, out _, out _),
                "…and Ask again on Captured keys forgets its own, never the checks'", $"{captured} forgotten");
        }
        finally { Directory.Delete(folder, true); }
        Program.Check(operation.Subfolder == "optimization" && operation.FolderIn("pass") == Path.Combine("pass", "optimization") && operation.StartPhase is null,
            "its answers live in the `optimization` folder below the game's, and the way a pass starts changes nothing of it", operation.Subfolder ?? "");
        Program.Check(operation.Phases.Select(p => p.Id).SequenceEqual(new[] { "reading", "terms", "captured", "controls", "templates", "links" }),
            "its phases, in order: the file, the terms, the captured keys (asked with the terms' words), the checks, the templates, the links last (they are found in the text the lines end with)", string.Join(", ", operation.Phases.Select(p => p.Id)));
        Program.Check(operation.Phases.Where(p => !p.AsksAModel).Select(p => p.Id).SequenceEqual(new[] { "reading", "templates", "links" }) && operation.Phases.All(p => p.AsksAModel == (p.Steps.Count > 0)),
            "a phase that asks no model is marked so (reading, templates, links) and holds no register of the ledger; every other holds some", "");
        Program.Check(SmartOperations.Extraction.Phases.All(p => p.AsksAModel), "every phase of the extraction asks a model", "");
        Program.Check(operation.Steps.All(s => PassSteps.Of(s) is not null) && operation.Steps.Distinct().Count() == operation.Steps.Count, "its registers are registers of the ledger, each in one phase", string.Join(", ", operation.Steps));
    }
}
