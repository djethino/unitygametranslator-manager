using System.Runtime.CompilerServices;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>
/// The Optimization part of the Smart tab and its verb of the command line, read as source (the windows cannot be built here, like the neighbours' checks): the words the site's documentation uses, the one door each act goes
/// through, and what manager-ui.md asks — no second way to apply, no pass that cannot end, an option kept for the session until a start makes it real.
/// </summary>
internal static class OptimizationScreenChecks
{
    private static string Here([CallerFilePath] string path = "") => path;

    public static void Wiring()
    {
        Program.Section("Optimization screen and verb: the words, and the one door of each act");

        string root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", "src"));
        string smart = Path.Combine(root, "UnityGameTranslator.Manager.Gui", "MainWindow.Smart.cs"), card = Path.Combine(root, "UnityGameTranslator.Manager.Gui", "MainWindow.SmartCard.cs"), cli = Path.Combine(root, "UnityGameTranslator.Manager.Cli", "CommandLine.cs");
        Program.Check(new[] { smart, card, cli }.All(File.Exists), "the sources are found", "");
        if (!new[] { smart, card, cli }.All(File.Exists)) return;
        string page = File.ReadAllText(smart), steps = File.ReadAllText(card), verb = File.ReadAllText(cli);

        Program.Check(page.Contains("(\"Extraction\", _smartPart == SmartPart.Extraction", StringComparison.Ordinal) && page.Contains("(\"Optimization\", _smartPart == SmartPart.Optimization", StringComparison.Ordinal),
            "the operations are two tabs of a rail, named Extraction and Optimization, word for word as the documentation says", "");
        Program.Check(steps.Contains("\"To review: ", StringComparison.Ordinal) && steps.Contains("These lines are not changed.", StringComparison.Ordinal) && steps.Contains("ReviewBox(folder, phase.Id)", StringComparison.Ordinal),
            "what a step would have changed in a person's line is listed in the step's own block under « To review », with the fact that nothing was changed", "");
        Program.Check(page.Contains("if (input.WithoutValue.Count == 0)", StringComparison.Ordinal) && page.IndexOf("if (input.WithoutValue.Count == 0)", StringComparison.Ordinal) < page.IndexOf("var tick = new CheckBox", StringComparison.Ordinal)
                      && page.Contains("HeldSmart(path).TranslateCaptured = now == recorded.TranslateCaptured ? null : now;", StringComparison.Ordinal),
            "the box is shown only when the file has texts with no translation (otherwise the card says where they come from), and held only while it differs from what the pass was started with", "");
        Program.Check(page.Contains("OptimizationFiles.Begin(folder, new OptimizationFiles.Options(TranslateCapturedNow(path, folder)));", StringComparison.Ordinal),
            "…and the start is the act that makes it real: it is recorded beside the pass", "");

        // no impasse: a pass is not started while something refuses it, and the card says which
        Program.Check(page.Contains("if (RefusalsOf(report, decided, held, operation, kinds).Count > 0) return;", StringComparison.Ordinal) && steps.Contains("refusals = OptimizationPlan.Refusals(wanted);", StringComparison.Ordinal),
            "the optimization is not started while its plan refuses it, and the card writes the first reason under the head and the step, as the extraction's does", "");

        // one door to the game: the same act, with the lines the pass takes out given to it and checked in the file as it is now
        Program.Check(page.Contains("ApplySmartFileAsync(report, file, operation)", StringComparison.Ordinal) && page.Contains("SmartCompletion.Of(mine!, json, fromZero: start == SmartStart.ZeroLinesOnly, retire: retire, validated: optimization ? OptimizationFiles.ReadHarmonized(folder) : null)", StringComparison.Ordinal)
                      && page.Contains("installer.WriteCompleted(report.Game, descriptor, completedJson", StringComparison.Ordinal) && page.Contains("FormatGuard.Refusal(report.ModReadsFormat", StringComparison.Ordinal),
            "Apply is the extraction's own act: the same completion, the same backup, the same guard of the format — the optimization only gives it the lines to take out and the validated lines it brings in line", "");
        Program.Check(page.Contains("SmartCompletion.WouldChange(File.ReadAllText(mineFile!), File.ReadAllText(passFile), start, retire, validated)", StringComparison.Ordinal),
            "a second Apply is grey when the file already holds the pass, the lines it takes out counted", "");

        // the engine is the runner's, the command line's and the screen's
        Program.Check(page.Contains("OptimizationRunner.Run(request, null, run.Stop.Token)", StringComparison.Ordinal) && verb.Contains("OptimizationRunner.Run(request", StringComparison.Ordinal),
            "the button and the verb run the same engine", "");
        Program.Check(verb.Contains("\"smart-pass\", \"optimize\"", StringComparison.Ordinal) && verb.Contains("\"optimize\" => await OptimizeAsync(args)", StringComparison.Ordinal) && verb.Contains("optimize <game> --work F", StringComparison.Ordinal),
            "the verb `optimize` is a command, is run, and is in the help, next to `smart-pass`", "");
        Program.Check(verb.Contains("string folder = operation.FolderIn(work);", StringComparison.Ordinal) && !verb.Contains("WriteCompleted", StringComparison.Ordinal),
            "the verb works in the folder it is given and writes nothing in the game", "");
    }
}
