using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.Install;
using UnityGameTranslator.Manager.Core.Model;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>
/// The optimization from end to end over a file that exists (OptimizationChain), its phases kept and taken up again, and the one act that puts it in the game (SmartCompletion with the lines it takes out).
/// No model: the questions are stand-ins that are counted. Invented texts only.
/// </summary>
internal static class OptimizationChainChecks
{
    private const string Mine = """
        {
          "_engine_version": 1,
          "_uuid": "u-1",
          "_game": { "name": "The Lantern Keeper", "steam_id": null },
          "Broom": { "v": "Kvast", "t": "A", "i": 1 },
          "Hook": { "v": "Krok", "t": "A", "i": 2 },
          "Ladder": { "v": "Stege", "t": "A", "i": 3 },
          "Give item (<b>Broom</b>)": { "v": "Ge föremål (<b>Kvast</b>)", "t": "A", "i": 4 },
          "Give item (<b>Hook</b>)": { "v": "Ge föremål (<b>Krok</b>)", "t": "H", "i": 5 },
          "Give item (<b>Ladder</b>)": { "v": "Lämna (<b>Stege</b>)", "t": "A", "i": 6 },
          "Give item (<b>Rope</b>)": { "v": "Ge föremål (<b>Rep</b>)", "t": "A", "i": 7 },
          "Pick up the Hook": { "v": "Ta kroken", "t": "A", "i": 8 }
        }
        """;

    private static OptimizationAsk NoModel(List<string> asked) =>
        new((k, n) => { asked.Add("line:" + k); return null; }, (t, n) => { asked.Add("term:" + t); return null; }, (name, k) => { asked.Add(name + ":" + k); return null; }, null);

    private static OptimizationChainResult Run(string json, List<string> asked, IPhaseSink? phases = null, string? stopAfter = null, bool captured = false) =>
        OptimizationChain.Run(new OptimizationChainInput(OptimizationFile.Read(json).Input!, "The Lantern Keeper", null, "English", "Swedish", NoModel(asked), captured, Phases: phases, StopAfter: stopAfter));

    public static void Assembling()
    {
        Program.Section("Optimization, end to end: the lines a template reproduces leave the file, a person's never");

        var asked = new List<string>();
        var result = Run(Mine, asked);
        using var made = System.Text.Json.JsonDocument.Parse(result.Json);
        var keys = made.RootElement.EnumerateObject().Where(p => TranslationFileLines.IsLine(p.Name, p.Value)).Select(p => p.Name).ToList();
        Program.Check(asked.Count == 0, "a file already translated asks nothing of a model: the templates are deduced from its lines", string.Join(", ", asked));
        Program.Check(made.RootElement.GetProperty("_engine_version").GetInt32() == 2 && keys.Contains("Give item (<b>[!T*0]</b>)")
                      && made.RootElement.GetProperty("Give item (<b>[!T*0]</b>)").GetProperty("v").GetString() == "Ge föremål (<b>[!T*0]</b>)" && made.RootElement.GetProperty("Give item (<b>[!T*0]</b>)").GetProperty("t").GetString() == "A",
            "the file it leaves is of the format 2 and holds the template, written as the machine's line", string.Join(" | ", keys));
        // a person's line the template reproduces word for word leaves too (user, 2026-11-24, analyse/smart-optimisation-conception.md §18): the display shows it as written; its words are recorded for Apply
        Program.Check(result.Retired.OrderBy(k => k, StringComparer.Ordinal).SequenceEqual(new[] { "Give item (<b>Broom</b>)", "Give item (<b>Hook</b>)", "Give item (<b>Rope</b>)" })
                      && !keys.Contains("Give item (<b>Broom</b>)") && !keys.Contains("Give item (<b>Hook</b>)") && !keys.Contains("Give item (<b>Rope</b>)")
                      && result.Validated is { } seen && seen.Count == 1 && seen["Give item (<b>Hook</b>)"] == "Ge föremål (<b>Krok</b>)",
            "the lines a template reproduces word for word are taken out, a person's included, its words recorded so that Apply checks them", string.Join(" | ", result.Retired));
        Program.Check(keys.Contains("Give item (<b>Ladder</b>)") && keys.Contains("Rope") && made.RootElement.GetProperty("Rope").GetProperty("v").GetString() == "Rep",
            "decided by the machine's lines only, a line that disagrees with the template stays; a text no line held is added with its translation read in its own sentence", string.Join(" | ", keys));

        // two of a person's lines decide the template: it is theirs (validated), and the machine's line that says otherwise is brought in line
        string twoByHand = Mine.Replace("\"Give item (<b>Broom</b>)\": { \"v\": \"Ge föremål (<b>Kvast</b>)\", \"t\": \"A\"", "\"Give item (<b>Broom</b>)\": { \"v\": \"Ge föremål (<b>Kvast</b>)\", \"t\": \"V\"");
        var decided = Run(twoByHand, new List<string>());
        using var decidedFile = System.Text.Json.JsonDocument.Parse(decided.Json);
        Program.Check(decidedFile.RootElement.GetProperty("Give item (<b>[!T*0]</b>)").GetProperty("t").GetString() == "H" && decided.Retired.Contains("Give item (<b>Ladder</b>)")
                      && !decidedFile.RootElement.TryGetProperty("Give item (<b>Ladder</b>)", out _),
            "a template two of a person's lines decide is validated, and a line that says otherwise is brought in line: it leaves, the template shows it their way", string.Join(" | ", decided.Retired));

        // taken up again on its own output: nothing more to take out, the same file
        var again = Run(result.Json, new List<string>());
        Program.Check(again.Retired.Count == 0 && again.Json == result.Json, "the optimization of an optimized file gives the same file (nothing to take out twice, no template added twice)", again.Retired.Count + " retired");
    }

    public static void Applying()
    {
        Program.Section("Applying an optimization: the lines it takes out are the machine's, checked in the file as it is NOW");

        var result = Run(Mine, new List<string>());
        var applied = SmartCompletion.Of(Mine, result.Json, fromZero: false, retire: result.Retired, validated: result.Validated);
        Program.Check(applied.Json is not null && applied.Retired == 3 && applied.Announcement!.Contains("3 lines removed", StringComparison.Ordinal), "applying takes the three lines out and says so", applied.Announcement ?? applied.Failure ?? "");
        using var doc = System.Text.Json.JsonDocument.Parse(applied.Json!);
        var kept = doc.RootElement.EnumerateObject().Select(p => p.Name).ToList();
        Program.Check(!kept.Contains("Give item (<b>Broom</b>)") && !kept.Contains("Give item (<b>Rope</b>)") && !kept.Contains("Give item (<b>Hook</b>)") && kept.Contains("Give item (<b>[!T*0]</b>)") && kept.Contains("Rope")
                      && doc.RootElement.GetProperty("_engine_version").GetInt32() == 2 && doc.RootElement.GetProperty("_uuid").GetString() == "u-1",
            "the file keeps its lineage, gains the template and the text, and is stamped format 2", string.Join(" | ", kept));
        Program.Check(!SmartCompletion.WouldChange(applied.Json, result.Json, SmartStart.FromTranslation, result.Retired, result.Validated), "a second apply would change nothing: it is grey", "");
        Program.Check(SmartCompletion.WouldChange(Mine, result.Json, SmartStart.FromTranslation, result.Retired, result.Validated), "and the first changes the file", "");

        // a person's line the pass read is touched only while its words are the same: changed since, the act is refused and the line named; not named by the pass, it never leaves
        string changedSince = Mine.Replace("\"v\": \"Ge föremål (<b>Krok</b>)\", \"t\": \"H\"", "\"v\": \"Ge föremålet (<b>Krok</b>)\", \"t\": \"H\"");
        var changedRefused = SmartCompletion.Of(changedSince, result.Json, retire: result.Retired, validated: result.Validated);
        Program.Check(changedRefused.Json is null && changedRefused.Failure!.Contains("Give item (<b>Hook</b>)", StringComparison.Ordinal), "a person's line changed after the pass read it is never touched: refused, named", changedRefused.Failure ?? "");
        Program.Check(SmartCompletion.Of(Mine, result.Json, retire: result.Retired).Json is null, "a person's line the pass did not name with its words never leaves", "");

        // 🔴 a line a person has validated since the pass cannot be taken out: the act is refused, the line named, nothing is written
        string validated = Mine.Replace("\"Give item (<b>Broom</b>)\": { \"v\": \"Ge föremål (<b>Kvast</b>)\", \"t\": \"A\"", "\"Give item (<b>Broom</b>)\": { \"v\": \"Ge föremål (<b>Kvast</b>)\", \"t\": \"H\"");
        var refused = SmartCompletion.Of(validated, result.Json, retire: result.Retired);
        Program.Check(refused.Json is null && refused.Failure!.Contains("Give item (<b>Broom</b>)", StringComparison.Ordinal), "a line validated since is never taken out: refused by construction, named", refused.Failure ?? "");
        var leaving = SmartCompletion.Of(Mine, result.Json, retire: new[] { "Hook" });
        Program.Check(leaving.Json is not null, "a machine's line that nothing protects may leave (the line the pass retired, or any the caller names)", "");
        string aTerm = Mine.Replace("\"Hook\": { \"v\": \"Krok\", \"t\": \"A\"", "\"Hook\": { \"v\": \"Krok\", \"t\": \"A\", \"term\": true");
        Program.Check(SmartCompletion.Of(aTerm, result.Json, retire: new[] { "Hook" }).Json is null, "a term never leaves, whoever wrote it", "");
        var withoutRetirements = SmartCompletion.Of(Mine, result.Json);
        Program.Check(withoutRetirements.Retired == 0 && withoutRetirements.Json!.Contains("Give item (<b>Broom</b>)", StringComparison.Ordinal), "without the list of lines to take out nothing leaves: the extraction's completion is what it was", "");
    }

    public static void Resuming()
    {
        Program.Section("Optimization: its phases are kept, and a pass stopped anywhere is taken up again");

        string folder = Path.Combine(Path.GetTempPath(), "ugt-check-optimization-" + Guid.NewGuid().ToString("N"));
        try
        {
            var operation = SmartOperations.Optimization;
            var writer = new PhaseWriter(folder, operation, _ => "m/recommended");
            try { Run(Mine, new List<string>(), writer, stopAfter: "terms"); Program.Check(false, "a run stopped after the terms stops there", "it went on"); }
            catch (PhaseReachedStop reached) { Program.Check(reached.Phase == "terms", "a run asked to stop at the end of the terms stops there", reached.Phase); }
            var states = PhaseStates.Of(operation, folder).Select(s => s.State).ToList();
            Program.Check(states.Take(2).All(s => s == PhaseState.Done) && states.Skip(2).All(s => s == PhaseState.NotRun), "the two phases it reached are done, the others not run", string.Join(", ", states));

            Run(Mine, new List<string>(), new PhaseWriter(folder, operation, _ => "m/recommended"));
            Program.Check(PhaseStates.Of(operation, folder).All(s => s.State == PhaseState.Done) && PhaseStore.ReadResult(folder, "templates") is { Rows.Count: > 0 }, "taken up again, it goes to the end: every phase is done and the templates have their result to view", string.Join(", ", PhaseStates.Of(operation, folder).Select(s => s.State)));

            // the option the pass is started with: another one makes the captured keys again, never an answer
            OptimizationFiles.Begin(folder, new OptimizationFiles.Options(false));
            Program.Check(!OptimizationFiles.Begin(folder, new OptimizationFiles.Options(false)), "starting again with the same option undoes nothing", "");
            Program.Check(OptimizationFiles.Begin(folder, new OptimizationFiles.Options(true)) && PhaseStates.Of(operation, folder)[2].State == PhaseState.NotRun && PhaseStates.Of(operation, folder)[3].State == PhaseState.OutOfDate,
                "another option undoes the captured keys' record; what follows goes out of date", string.Join(", ", PhaseStates.Of(operation, folder).Select(s => s.State)));

            // what the pass keeps for the card
            OptimizationFiles.WriteRetired(folder, new[] { "a", "b" });
            OptimizationFiles.WriteToReview(folder, new[] { new ToReadLine("k", "check", "why") });
            Program.Check(OptimizationFiles.ReadRetired(folder).SequenceEqual(new[] { "a", "b" }) && OptimizationFiles.ReadToReview(folder).Single() == new ToReadLine("k", "check", "why"), "the lines to take out and the list to review are kept with the pass", "");
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }
}
