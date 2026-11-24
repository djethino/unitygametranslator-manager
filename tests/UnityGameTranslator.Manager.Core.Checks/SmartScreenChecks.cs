using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>
/// The Smart tab and the window of Smart defaults, read as source (the windows cannot be built here, like the neighbours' checks): what manager-ui.md and
/// name-things-in-ui.md say of every screen, held by the build rather than by a comment.
/// </summary>
internal static class SmartScreenChecks
{
    private static string Here([CallerFilePath] string path = "") => path;

    private static readonly Regex Literal = new("\"((?:[^\"\\\\\\r\\n]|\\\\.)*)\"", RegexOptions.Compiled);
    private static readonly Regex Deictic = new(@"\b(my|mine|below|above|here)\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static void Reading()
    {
        Program.Section("Smart screens: what the neighbours' rules ask of every screen");

        string gui = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", "src", "UnityGameTranslator.Manager.Gui"));
        var files = new[] { "MainWindow.Smart.cs", "SmartDefaultsWindow.cs", "SmartChoicesBlock.cs", "ModelListing.cs", "MainWindow.SmartCard.cs" }.Select(f => Path.Combine(gui, f)).ToList();
        Program.Check(files.All(File.Exists), "the sources of the Smart screens are found", string.Join(", ", files.Where(f => !File.Exists(f)).Select(Path.GetFileName)));
        if (!files.All(File.Exists)) return;

        // the page is drawn by two files of one window: the tab (MainWindow.Smart.cs) and the card of the pass (MainWindow.SmartCard.cs)
        string page = File.ReadAllText(files[0]) + "\n" + File.ReadAllText(files[4]);

        // 🔴 the wiring the pure checks cannot see: the card of the pass reads the phases WITH the start chosen now, the pass is started through the one door that records it and undoes what depended on it,
        // and the file is applied the way it was started. Without the first, a pass that is finished stays « finished » whatever the person ticks (an impasse seen on the screen, 2026-11-15).
        Program.Check(File.ReadAllText(files[4]).Contains("PhaseStates.Of(operation, folder, operation == SmartOperations.Extraction && HeldTranslation(report) is not null ? SmartStartOf(path) : null)", StringComparison.Ordinal)
                      && File.ReadAllText(files[0]).Contains("SmartStarts.Begin(smartFolder, start)", StringComparison.Ordinal) && File.ReadAllText(files[0]).Contains("SmartStarts.Recorded(folder)", StringComparison.Ordinal),
            "the card reads the steps with the start chosen now; a pass is started through Begin; the file is applied the way it was started", "");

        Program.Check(File.ReadAllText(files[4]).Contains("else if (!forThisStart) { }", StringComparison.Ordinal) && File.ReadAllText(files[0]).Contains("SmartStarts.Keeps(start, held!)", StringComparison.Ordinal),
            "a pass is announced done only for the start it was made for; the confirmation of a start from zero says what stays", "");
        string window = File.ReadAllText(Path.Combine(gui, "MainWindow.axaml.cs"));
        Program.Check(window.Contains("if (_selected is { } gone && !_games.Any(", StringComparison.Ordinal) && File.ReadAllText(files[0]).Contains("start != SmartStart.FromTranslation && report.LinesAtStake", StringComparison.Ordinal),
            "a game no longer found has no card after a scan; both starts from zero say how many lines were never published", "");
        // rule 1: nothing a person chooses on the tab is written but by its Apply (N)
        Program.Check(Regex.Matches(page, @"_preferences\.Set\(").Count == 1 && page.Contains("preference.UseSmartDefaults = ", StringComparison.Ordinal),
            "the tab writes the game's preference in ONE place, and it is Apply (N)", "");

        // 🔴 ONE rule for the languages (user, 2026-11-15: it must not bypass): Set up's two bricks and the Smart card read the same answer and hold a change in the same place; the Smart tab keeps no
        // language of its own « for this pass »
        string gui2 = gui;
        string setUp = File.ReadAllText(Path.Combine(gui2, "MainWindow.axaml.cs"));
        string rule = File.ReadAllText(Path.Combine(gui2, "MainWindow.Languages.cs"));
        Program.Check(setUp.Contains("LanguagesOfGame(report, preference)", StringComparison.Ordinal) && page.Contains("LanguagesOfGame(report, _preferences.Read(report.Game.Path))", StringComparison.Ordinal)
                      && setUp.Contains("HoldTargetLanguage(report, draft, standing)", StringComparison.Ordinal) && page.Contains("HoldTargetLanguage(report,", StringComparison.Ordinal)
                      && setUp.Contains("HoldSourceLanguage(report, draftSource, draftStrict, standing)", StringComparison.Ordinal) && page.Contains("HoldSourceLanguage(report,", StringComparison.Ordinal)
                      && rule.Contains("private LanguageStanding LanguagesOfGame(", StringComparison.Ordinal),
            "the languages are answered by ONE function and held by ONE pair of functions, called by Set up and by the Smart card", "");
        Program.Check(!page.Contains("for this pass only", StringComparison.Ordinal) && !page.Contains("held.From", StringComparison.Ordinal) && !page.Contains("held.Into", StringComparison.Ordinal)
                      && page.Contains("standing.SourcePinned is null && MaySetUp(report, from)", StringComparison.Ordinal) && page.Contains("standing.TargetPinned is null && MaySetUp(report, into)", StringComparison.Ordinal),
            "the Smart card has no language of its own for a pass, and its pickers are greyed by the same rule as Set up's", "");

        // jamais d'impasse: the control that starts is enabled by the absence of refusals and says the first one when it is not
        Program.Check(page.Contains("string? refusal = refusals.Count > 0 ? refusals[0].Text : null;", StringComparison.Ordinal) && page.Contains("SmartCard.Steps(operation, phases, withAnswers, scope, hereNow, refusal, gameNow)", StringComparison.Ordinal)
                      && page.Contains("SmartCard.Head(operation, phases, state.Answers, scope, hereNow, refusal, gameNow)", StringComparison.Ordinal),
            "no gesture that starts is offered while a refusal stands, and the first reason is written under the head and the step", "");

        // rule 3: an act on the card replaces the page in place, never the whole card with its arrival
        Program.Check(Regex.Matches(page, @"ShowTabBody\(shown, inPlace: true\)").Count == 1 && !Regex.IsMatch(page, @"ShowTabBody\([^)]*\)(?<!inPlace: true\))\s*;") ,
            "the page redraws in place, through one method", "");

        // rule 2: the program's own dropdown (a SearchPicker), never Avalonia's
        Program.Check(files.All(f => !File.ReadAllText(f).Contains("ComboBox", StringComparison.Ordinal)), "no ComboBox in the Smart screens", "");

        // names, never implied: no possessive without a referent, no « below », no « here »
        var offenders = new List<string>();
        foreach (var file in files)
        {
            int number = 0;
            foreach (var line in File.ReadLines(file))
            {
                number++;
                string code = line.TrimStart();
                if (code.StartsWith("//", StringComparison.Ordinal) || code.StartsWith("///", StringComparison.Ordinal) || code.StartsWith("*", StringComparison.Ordinal)) continue;
                foreach (Match m in Literal.Matches(line))
                    if (Deictic.IsMatch(m.Groups[1].Value)) offenders.Add($"{Path.GetFileName(file)}:{number} {m.Groups[1].Value}");
            }
        }

        Program.Check(offenders.Count == 0, "no sentence of the Smart screens says my, mine, below, above or here", string.Join(" | ", offenders));

        // a button carries a verb, a window its name: the labels the neighbours already use
        Program.Check(page.Contains("\"Open Smart defaults\"", StringComparison.Ordinal) && page.Contains("\"Open Mod defaults\"", StringComparison.Ordinal) && page.Contains("\"Reset\"", StringComparison.Ordinal)
                      && page.Contains("\"Export...\"", StringComparison.Ordinal),
            "the buttons use the words their neighbours use: Open …, Reset, Export...", "");
    }
}
