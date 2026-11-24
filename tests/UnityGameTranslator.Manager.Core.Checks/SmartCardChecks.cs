using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>What the merged Smart card offers: two scopes (the head runs the chain, a step acts on itself and stops), a gesture that is not offered says why, and what opens by itself.</summary>
internal static class SmartCardChecks
{
    private static IReadOnlyList<PhaseStatus> Phases(params PhaseState[] states) =>
        SmartOperations.Extraction.Phases.Select((p, i) => new PhaseStatus(p, i < states.Length ? states[i] : PhaseState.NotRun,
            i < states.Length && states[i] == PhaseState.Failed ? new PhaseRecord(p.Id, DateTimeOffset.Now, "", "", 0, "", Array.Empty<string>(), "3 questions have no answer yet.") : null, null)).ToList();

    private static string Verbs(IEnumerable<CardGesture> gestures) => string.Join("+", gestures.Select(g => g.Verb));

    /// <summary>A pass taken up with steps already in the register: the card shows them finished, the step in hand running with its task, and is drawn again when the pass moves (user, 2026-11-15, the real game's pass).</summary>
    public static void Resumed()
    {
        Program.Section("The Smart card: a pass taken up over steps already finished");

        var two = Phases(PhaseState.Done, PhaseState.Done);
        var steps = SmartCard.Steps(SmartOperations.Extraction, two, new Dictionary<string, int> { ["families"] = 85, ["filter"] = 104, ["formatting"] = 30 }, RunScope.Whole, "formatting", null);
        var head = SmartCard.Head(SmartOperations.Extraction, two, 219, RunScope.Whole, "formatting", null);
        Program.Check(steps[0].State == "Finished" && steps[1].State == "Finished" && steps[2].State == "Running (whole pass)" && steps[3].State == "Waits for step 3" && head.State == "Running the whole pass: step 3 of 6 — Find what the player really sees",
            "two steps already in the register and the third in hand: two finished, the third running, the others waiting for it, the head at step 3", string.Join(" | ", steps.Select(s => s.State)) + " / " + head.State);

        // the page is drawn again when the step in hand is no longer the one it was drawn for, and only then (no drawing at every fragment)
        Program.Check(SmartCard.StepMoved(null, "formatting", null), "the pass left the reading of the files for a step: the page is drawn again", "");
        Program.Check(!SmartCard.StepMoved("formatting", "formatting", null) && !SmartCard.StepMoved(null, null, null), "the same step in hand, or still reading: it is not (no drawing per fragment)", "");
        Program.Check(SmartCard.StepMoved("formatting", "placeholders", null), "the pass went on to the next step: it is", "");
        Program.Check(!SmartCard.StepMoved("filter", null, "filter") && !SmartCard.StepMoved("filter", "filter", "filter"), "a step started alone is the step in hand before any progress, and stays so: no drawing again and again", "");

        // the wiring the pure rule cannot see: every change of progress asks the rule, and the page records what it was drawn for
        string gui = System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Here())!, "..", "..", "src", "UnityGameTranslator.Manager.Gui"));
        string start = System.IO.File.ReadAllText(System.IO.Path.Combine(gui, "MainWindow.Smart.cs"));
        string card = System.IO.File.ReadAllText(System.IO.Path.Combine(gui, "MainWindow.SmartCard.cs"));
        Program.Check(start.Contains("SmartCard.StepMoved(run.DrawnPhase, latest.Phase, run.Through)", StringComparison.Ordinal) && card.Contains("if (run is not null) run.DrawnPhase = hereNow;", StringComparison.Ordinal),
            "each change of the pass's progress asks whether the step in hand moved, and the page records the step it was drawn for", "");
    }

    /// <summary>Where a person looks while a pass runs: the head says the step in hand BY NAME with how far it is and the silence, and only that step is open (user, 2026-11-15).</summary>
    public static void Following()
    {
        Program.Section("The Smart card: the head follows the pass, and only the step in hand is open");

        // a question is in hand: the progress says it was asked (PassProgress.Doing), as it does in every real pass
        var snap = new ProgressSnapshot("formatting", "unit", 22, 104, null, "shaping", "m: 2,411 characters received", 0, TimeSpan.FromSeconds(12), Asked: true);
        Program.Check(SmartCard.CountLine(snap) == "22 of 104 (21 %)" && SmartCard.SilentLine(snap) == "Nothing received for 12 s",
            "the head says how far the step is, and that the question in hand has said nothing for 12 s", SmartCard.CountLine(snap) + " / " + SmartCard.SilentLine(snap));
        Program.Check(SmartCard.CountLine(snap with { Total = null, Done = 12, Unit = "question" }) == "12 questions so far" && SmartCard.SilentLine(snap with { SilentFor = TimeSpan.FromMilliseconds(300) }) == "" && SmartCard.SilentLine(snap with { SilentFor = null }) == "",
            "a step that cannot say its total says how many so far; a question that spoke a moment ago says no silence", "");
        double? bar = SmartCard.StepFraction(snap);
        Program.Check(bar is { } shown && Math.Abs(shown - 22.0 / 104) < 1e-9 && SmartCard.StepFraction(snap with { Total = null }) is null && SmartCard.StepFraction(snap with { Done = 200 }) == 1.0,
            "the bar says what the number beside it says (22 of 104), head and step alike; a step that cannot say its total has a bar that only moves", bar?.ToString("0.000") ?? "(none)");

        // the folds while a pass runs: the step in hand open, every other folded, whatever was opened before; outside a pass the pass only opens what it puts the person at
        Program.Check(SmartCard.FoldSetByPass(true, true, true) == true && SmartCard.FoldSetByPass(true, false, true) == false && SmartCard.FoldSetByPass(true, false, false) == false,
            "while a pass runs only the step in hand is open", "");
        Program.Check(SmartCard.FoldSetByPass(false, false, true) == true && SmartCard.FoldSetByPass(false, false, false) is null,
            "with no pass: a step the pass puts the person at is open, and for the others the person's own choice stands", "");

        // the wiring the pure rules cannot see: the head listens to the pass, the fold is decided before the memory listens (what the pass opens is never kept as the person's), the page is brought to the step once
        string gui = System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Here())!, "..", "..", "src", "UnityGameTranslator.Manager.Gui"));
        string card = System.IO.File.ReadAllText(System.IO.Path.Combine(gui, "MainWindow.SmartCard.cs"));
        string window = System.IO.File.ReadAllText(System.IO.Path.Combine(gui, "MainWindow.axaml.cs"));
        Program.Check(card.Contains("run.ShowHead = ShowHead;", StringComparison.Ordinal) && card.Contains("run.ShowHead?.Invoke(snap);", StringComparison.Ordinal)
                      && card.Contains("SmartCard.FoldSetByPass(passRuns, hereNow, step.Open)", StringComparison.Ordinal) && card.Contains("run.BroughtPhase != phase.Id", StringComparison.Ordinal)
                      && window.Contains("expander.IsExpanded = opened ?? _openBlocks.Contains(key);", StringComparison.Ordinal) && !card.Contains("if (step.Open) fold.IsExpanded = true;", StringComparison.Ordinal),
            "the head listens to the pass, the pass's fold is set before the memory listens, and the page is brought to the step in hand once", "");
    }

    private static string Here([System.Runtime.CompilerServices.CallerFilePath] string path = "") => path;

    /// <summary>A game that runs greys the gestures that start a pass, with the reason, and a pass it paused goes on when it closes: never one the person paused (user, 2026-11-15/16).</summary>
    public static void GameRuns()
    {
        Program.Section("The Smart card: a running game greys the Start gestures with the reason, and a pass it paused goes on by itself");

        string reason = SmartCard.GameRunningReason("Some Game");
        Program.Check(reason == "Some Game is running. Close it first: a pass pauses while a game runs.", "the reason names the game and says what to do, in the words of the Apply refusal (Close it first)", reason);

        var none = Phases();
        var head = SmartCard.Head(SmartOperations.Extraction, none, 0, RunScope.None, null, null, "Some Game");
        Program.Check(Verbs(head.Gestures) == "Start all" && head.Gestures[0].WhyNot == reason && head.Why == reason,
            "a game runs: Start all stays where it is, greyed with the reason on it, and the reason is written under the head", Verbs(head.Gestures) + " / " + head.Why);
        var free = SmartCard.Head(SmartOperations.Extraction, none, 0, RunScope.None, null, null);
        Program.Check(free.Gestures[0].WhyNot is null && free.Why is null, "no game runs: nothing is greyed, nothing is said", "");

        var resume = SmartCard.Head(SmartOperations.Extraction, none, 514, RunScope.None, null, null, "Some Game");
        Program.Check(Verbs(resume.Gestures) == "Resume+Reset" && resume.Gestures[0].WhyNot == reason && resume.Gestures[1].WhyNot is null,
            "Resume is greyed too, and Reset stays: deleting what was answered writes nothing in the game", Verbs(resume.Gestures));

        var steps = SmartCard.Steps(SmartOperations.Extraction, Phases(PhaseState.Done), new Dictionary<string, int> { ["filter"] = 40 }, RunScope.None, null, null, "Some Game");
        Program.Check(Verbs(steps[1].Gestures) == "Continue" && steps[1].Gestures[0].WhyNot == reason && steps[1].Why == reason && steps[2].Why is null,
            "the step in line says it, once, and Continue is greyed on it", Verbs(steps[1].Gestures));
        var first = SmartCard.Steps(SmartOperations.Extraction, none, new Dictionary<string, int>(), RunScope.None, null, null, "Some Game");
        Program.Check(Verbs(first[0].Gestures) == "Start" && first[0].Gestures[0].WhyNot == reason && Verbs(first[1].Gestures) == "",
            "a step that has no answer kept: Start is greyed with the reason; the ones that need it offer nothing", Verbs(first[0].Gestures));

        // the reason that comes first is the one a person fixes first: a refusal is not offered at all, as before
        var refused = SmartCard.Head(SmartOperations.Extraction, none, 0, RunScope.None, null, "No AI server is set.", "Some Game");
        Program.Check(Verbs(refused.Gestures) == "" && refused.Why == "No AI server is set.", "no AI server AND a game running: the refusal is the one said, nothing is offered", refused.Why ?? "");

        // a pass that runs keeps Pause, never greyed: a game that starts is what Pause is for
        var running = SmartCard.Head(SmartOperations.Extraction, Phases(), 30, RunScope.Whole, "filter", null, "Some Game");
        Program.Check(Verbs(running.Gestures) == "Pause" && running.Gestures[0].WhyNot is null, "a running pass keeps Pause, whatever runs", Verbs(running.Gestures));

        // the pass takes itself up again: only a pass a GAME paused, only when no game runs any more
        Program.Check(SmartCard.ResumesAfterGame(false, "Some Game", null), "paused for a game, the game closed and no other runs: it goes on", "");
        Program.Check(!SmartCard.ResumesAfterGame(false, "Some Game", "Another Game"), "another game still runs: it stays paused", "");
        Program.Check(!SmartCard.ResumesAfterGame(false, null, null), "paused by the person (no game on its outcome): it never goes on by itself", "");
        Program.Check(!SmartCard.ResumesAfterGame(true, "Some Game", null), "one that runs is not started again", "");

        // the wiring the pure rules cannot see
        string core = System.IO.File.ReadAllText(System.IO.Path.Combine(CoreSrc(), "SmartPass.cs"));
        string gui = System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Here())!, "..", "..", "src", "UnityGameTranslator.Manager.Gui"));
        string smart = System.IO.File.ReadAllText(System.IO.Path.Combine(gui, "MainWindow.Smart.cs"));
        string card = System.IO.File.ReadAllText(System.IO.Path.Combine(gui, "MainWindow.SmartCard.cs"));
        string window = System.IO.File.ReadAllText(System.IO.Path.Combine(gui, "MainWindow.axaml.cs"));
        string byPerson = core.Substring(core.IndexOf("catch (OperationCanceledException) when (stop.IsCancellationRequested)", StringComparison.Ordinal));
        byPerson = byPerson.Substring(0, byPerson.IndexOf("catch (Exception ex)", StringComparison.Ordinal));
        Program.Check(System.Text.RegularExpressions.Regex.Matches(core, @"PausedForGame: (paused\.Game|game)\)").Count == 2 && !byPerson.Contains("PausedForGame", StringComparison.Ordinal),
            "both ends of a pause FOR a game say which game on the outcome; the person's Pause says none", "");
        Program.Check(window.Contains("await ResumePassesPausedByGameAsync();", StringComparison.Ordinal) && smart.Contains("SmartCard.ResumesAfterGame(run.Running, run.Outcome?.PausedForGame, RunningGameNameNow())", StringComparison.Ordinal)
                      && smart.Contains("PassJournal.Resumed(game.Name, closed);", StringComparison.Ordinal) && smart.Contains("if (RunningGameNameNow() is not null) return;", StringComparison.Ordinal),
            "the window's sweep takes up a paused pass when a game closes, journals it, and the act itself refuses while a game runs", "");
        Program.Check(card.Contains("SmartCard.Head(operation, phases, state.Answers, scope, hereNow, refusal, gameNow)", StringComparison.Ordinal) && card.Contains("SmartCard.Steps(operation, phases, withAnswers, scope, hereNow, refusal, gameNow)", StringComparison.Ordinal)
                      && System.Text.RegularExpressions.Regex.Matches(card, @"IsEnabled = gesture\.WhyNot is null").Count == 2 && card.Contains("run!.ResumedNote", StringComparison.Ordinal)
                      && window.Contains("else if (_shownReport is { } smartShown) RedrawSmart(smartShown);", StringComparison.Ordinal),
            "the page gives the card the running game, greys head and step gestures with the reason, says Resumed, and is replaced in place when the answer changes", "");
    }

    private static string CoreSrc() => System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Here())!, "..", "..", "src", "UnityGameTranslator.Manager.Core", "Extraction"));

    public static void Offers()
    {
        Program.Section("The Smart card: two scopes, and a reason for every gesture not offered");

        var none = Phases();
        Program.Check(Verbs(SmartCard.Head(SmartOperations.Extraction, none, 0, RunScope.None, null, null).Gestures) == "Start all" && SmartCard.Head(SmartOperations.Extraction, none, 0, RunScope.None, null, null).State == "Nothing done yet",
            "nothing done: the head offers Start all alone (nothing to reset)", Verbs(SmartCard.Head(SmartOperations.Extraction, none, 0, RunScope.None, null, null).Gestures));
        Program.Check(Verbs(SmartCard.Head(SmartOperations.Extraction, none, 514, RunScope.None, null, null).Gestures) == "Resume+Reset" && Verbs(SmartCard.Head(SmartOperations.Extraction, Phases(PhaseState.Done), 5, RunScope.None, null, null).Gestures) == "Resume+Reset",
            "answers kept, or a step finished: Resume and Reset", "");
        var all = Phases(PhaseState.Done, PhaseState.Done, PhaseState.Done, PhaseState.Done, PhaseState.Done, PhaseState.Done);
        Program.Check(Verbs(SmartCard.Head(SmartOperations.Extraction, all, 9, RunScope.None, null, null).Gestures) == "Reset" && SmartCard.Head(SmartOperations.Extraction, all, 9, RunScope.None, null, null).State == "All steps are finished", "everything finished: Reset only", "");

        var whole = SmartCard.Head(SmartOperations.Extraction, Phases(PhaseState.Done), 30, RunScope.Whole, "filter", null);
        var single = SmartCard.Head(SmartOperations.Extraction, Phases(PhaseState.Done), 30, RunScope.Step, "filter", null);
        Program.Check(Verbs(whole.Gestures) == "Pause" && whole.State == "Running the whole pass: step 2 of 6 — Keep the texts in the game's language" && whole.Why == "Reset is off while a step runs. Pause it first."
                      && Verbs(single.Gestures) == "Pause" && single.State == "Running step 2 only — Keep the texts in the game's language",
            "while something runs the head offers Pause alone, says which scope runs, and says in words why Reset is off", whole.State + " / " + single.State);

        var refused = SmartCard.Head(SmartOperations.Extraction, none, 0, RunScope.None, null, "No AI server is set.");
        Program.Check(Verbs(refused.Gestures) == "" && refused.Why == "No AI server is set.", "a run that cannot start is not offered, and the reason is written under the head", refused.Why ?? "");

        // answers kept and no record: the card says what it keeps, and what Continue does (it reads them, asks only what is missing)
        var started = SmartCard.Steps(SmartOperations.Extraction, none, new Dictionary<string, int> { ["families"] = 78 }, RunScope.None, null, null);
        Program.Check(started[0].State == "Not finished · 78 answers kept" && started[0].Gestures[0].Verb == "Continue" && started[0].Gestures[0].Scope.StartsWith("Reads the answers kept, asks only what is missing", StringComparison.Ordinal) && started[0].CanReset,
            "a step with answers kept and no record says how many it keeps, and Continue says it asks only what is missing", started[0].State);

        // steps: nothing done — the first is offered, the others need the one before
        var none5 = SmartCard.Steps(SmartOperations.Extraction, none, new Dictionary<string, int>(), RunScope.None, null, null);
        Program.Check(Verbs(none5[0].Gestures) == "Start" && none5[0].Open && none5[1].State == "Needs step 1" && Verbs(none5[1].Gestures) == "" && !none5[1].Open && none5[0].Number == 1 && none5[0].Title == "Find the files that hold text",
            "the first step offers Start and is open; the next says « Needs step 1 » and offers nothing", string.Join(" | ", none5.Select(s => s.State)));
        Program.Check(none5[0].Gestures[0].Scope == "Runs this step, then stops." && SmartCard.Head(SmartOperations.Extraction, none, 0, RunScope.None, null, null).Gestures[0].Scope == "Runs this step and the ones after it.",
            "the scope of each gesture is said in plain words: the step stops, the head goes on", "");

        // a step that keeps answers says Continue; a failed one is open and says why
        var failed = SmartCard.Steps(SmartOperations.Extraction, Phases(PhaseState.Done, PhaseState.Failed), new Dictionary<string, int> { ["filter"] = 40 }, RunScope.None, null, null);
        Program.Check(failed[0].State == "Finished" && !failed[0].Open && failed[1].State == "Failed: 3 questions have no answer yet." && failed[1].Open && Verbs(failed[1].Gestures) == "Continue" && failed[1].CanReset && failed[2].State == "Needs step 2",
            "a failed step is open, says the fact, offers Continue and Reset; a finished one is folded; the next needs it", string.Join(" | ", failed.Select(s => s.State)));

        // 🔴 before the first step answers the pass is reading the game's files: there is no step 0 to run, and no step 0 to wait for (seen on the screen, 2026-11-15)
        var reading = SmartCard.Head(SmartOperations.Extraction, none, 0, RunScope.Whole, null, null);
        var readingSteps = SmartCard.Steps(SmartOperations.Extraction, none, new Dictionary<string, int>(), RunScope.Whole, null, null);
        Program.Check(reading.State == "Reading the game's files" && readingSteps.All(s => s.State == "Waits for the game's files to be read") && !SmartCard.Head(SmartOperations.Extraction, none, 0, RunScope.Step, null, null).State.Contains("step 0", StringComparison.Ordinal),
            "before any step answers, the pass says it reads the game's files, and the steps wait for that, not for a step 0", reading.State + " / " + readingSteps[0].State);
        // 🔴 a pass whose translation step was made for another start than the one chosen now is not finished: the head resumes it, the step says why and offers its verb (an impasse seen on the screen, 2026-11-15)
        var other = Phases(PhaseState.Done, PhaseState.Done, PhaseState.Done, PhaseState.Done, PhaseState.OtherStart, PhaseState.OtherStart);
        var otherHead = SmartCard.Head(SmartOperations.Extraction, other, 800, RunScope.None, null, null);
        var otherSteps = SmartCard.Steps(SmartOperations.Extraction, other, new Dictionary<string, int> { ["translation"] = 800 }, RunScope.None, null, null);
        Program.Check(otherHead.State == "4 of 6 steps are finished" && Verbs(otherHead.Gestures).Contains("Resume", StringComparison.Ordinal)
                      && otherSteps[4].State.StartsWith("Made for another start", StringComparison.Ordinal) && Verbs(otherSteps[4].Gestures) == "Continue" && otherSteps[4].Open,
            "a step made for another start is not finished: the head resumes, the step names why and offers Continue", otherHead.State + " / " + otherSteps[4].State + " / " + Verbs(otherSteps[4].Gestures));
        // the reason of a refusal is written once, on the step that would have been offered
        var noServer = SmartCard.Steps(SmartOperations.Extraction, none, new Dictionary<string, int>(), RunScope.None, null, "No AI server is set.");
        Program.Check(noServer[0].Why == "No AI server is set." && Verbs(noServer[0].Gestures) == "" && noServer[1].Why is null, "no server: the first step is not offered and says why, once", noServer[0].Why ?? "");

        // while the whole pass runs: the step in hand has Pause, the ones after it wait, nothing else is offered, Reset is off with its reason
        var runningWhole = SmartCard.Steps(SmartOperations.Extraction, Phases(PhaseState.Done), new Dictionary<string, int> { ["families"] = 78 }, RunScope.Whole, "filter", null);
        Program.Check(runningWhole[1].State == "Running (whole pass)" && Verbs(runningWhole[1].Gestures) == "Pause" && runningWhole[1].Open && runningWhole[2].State == "Waits for step 2" && Verbs(runningWhole[2].Gestures) == "" && !runningWhole[0].CanReset && runningWhole[0].WhyNotReset == "Reset is off while a step runs. Pause it first.",
            "the whole pass runs: the step in hand says its scope and has Pause, the later ones wait, Reset says why it is off", string.Join(" | ", runningWhole.Select(s => s.State)));

        // while ONE step runs: its scope is said, and the ones after it need it (the chain only goes forward), so nothing else is offered
        var runningOne = SmartCard.Steps(SmartOperations.Extraction, Phases(PhaseState.Done, PhaseState.Done), new Dictionary<string, int>(), RunScope.Step, "formatting", null);
        Program.Check(runningOne[2].State == "Running (this step only)" && Verbs(runningOne[2].Gestures) == "Pause" && runningOne[3].State == "Needs step 3" && Verbs(runningOne[3].Gestures) == "" && runningOne.Count(s => s.Gestures.Count > 0) == 1,
            "one step runs alone: its scope is said, it has Pause, and nothing else is offered", runningOne[2].State + " / " + runningOne[3].State);

        // out of date is open and says which step changed; Reset warns about the steps after it
        var stale = SmartCard.Steps(SmartOperations.Extraction, Phases(PhaseState.Done, PhaseState.OutOfDate), new Dictionary<string, int> { ["filter"] = 5 }, RunScope.None, null, null);
        Program.Check(stale[1].State.StartsWith("Out of date: step 1 (Find the files that hold text)", StringComparison.Ordinal) && stale[1].Open && Verbs(stale[1].Gestures) == "Continue", "an out-of-date step is open and says which step it follows", stale[1].State);
        Program.Check(SmartCard.ResetWarning(SmartOperations.Extraction, Phases(), "families") == "Steps 2 to 6 stay but become out of date: they ask again only the questions that changed." && SmartCard.ResetWarning(SmartOperations.Extraction, Phases(), "check") == "",
            "the confirmation of a Reset says the steps after it stay, out of date", SmartCard.ResetWarning(SmartOperations.Extraction, Phases(), "families"));
    }
}
