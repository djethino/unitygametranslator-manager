using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>What the merged Smart card offers: two scopes (the head runs the chain, a step acts on itself and stops), a gesture that is not offered says why, and what opens by itself.</summary>
internal static class SmartCardChecks
{
    private static IReadOnlyList<PhaseStatus> Phases(params PhaseState[] states) =>
        PassPhases.All.Select((p, i) => new PhaseStatus(p, i < states.Length ? states[i] : PhaseState.NotRun,
            i < states.Length && states[i] == PhaseState.Failed ? new PhaseRecord(p.Id, DateTimeOffset.Now, "", "", 0, "", Array.Empty<string>(), "3 questions have no answer yet.") : null, null)).ToList();

    private static string Verbs(IEnumerable<CardGesture> gestures) => string.Join("+", gestures.Select(g => g.Verb));

    public static void Offers()
    {
        Program.Section("The Smart card: two scopes, and a reason for every gesture not offered");

        var none = Phases();
        Program.Check(Verbs(SmartCard.Head(none, 0, RunScope.None, null, null).Gestures) == "Start all" && SmartCard.Head(none, 0, RunScope.None, null, null).State == "Nothing done yet",
            "nothing done: the head offers Start all alone (nothing to reset)", Verbs(SmartCard.Head(none, 0, RunScope.None, null, null).Gestures));
        Program.Check(Verbs(SmartCard.Head(none, 514, RunScope.None, null, null).Gestures) == "Resume+Reset" && Verbs(SmartCard.Head(Phases(PhaseState.Done), 5, RunScope.None, null, null).Gestures) == "Resume+Reset",
            "answers kept, or a step finished: Resume and Reset", "");
        var all = Phases(PhaseState.Done, PhaseState.Done, PhaseState.Done, PhaseState.Done, PhaseState.Done);
        Program.Check(Verbs(SmartCard.Head(all, 9, RunScope.None, null, null).Gestures) == "Reset" && SmartCard.Head(all, 9, RunScope.None, null, null).State == "All steps are finished", "everything finished: Reset only", "");

        var whole = SmartCard.Head(Phases(PhaseState.Done), 30, RunScope.Whole, "filter", null);
        var single = SmartCard.Head(Phases(PhaseState.Done), 30, RunScope.Step, "filter", null);
        Program.Check(Verbs(whole.Gestures) == "Pause" && whole.State == "Running the whole pass: step 2 of 5" && whole.Why == "Reset is off while a step runs. Pause it first."
                      && Verbs(single.Gestures) == "Pause" && single.State == "Running step 2 only",
            "while something runs the head offers Pause alone, says which scope runs, and says in words why Reset is off", whole.State + " / " + single.State);

        var refused = SmartCard.Head(none, 0, RunScope.None, null, "No AI server is set.");
        Program.Check(Verbs(refused.Gestures) == "" && refused.Why == "No AI server is set.", "a run that cannot start is not offered, and the reason is written under the head", refused.Why ?? "");

        // answers kept and no record: the card says what it keeps, and what Continue does (it reads them, asks only what is missing)
        var started = SmartCard.Steps(none, new Dictionary<string, int> { ["families"] = 78 }, RunScope.None, null, null);
        Program.Check(started[0].State == "Not finished · 78 answers kept" && started[0].Gestures[0].Verb == "Continue" && started[0].Gestures[0].Scope.StartsWith("Reads the answers kept, asks only what is missing", StringComparison.Ordinal) && started[0].CanReset,
            "a step with answers kept and no record says how many it keeps, and Continue says it asks only what is missing", started[0].State);

        // steps: nothing done — the first is offered, the others need the one before
        var none5 = SmartCard.Steps(none, new Dictionary<string, int>(), RunScope.None, null, null);
        Program.Check(Verbs(none5[0].Gestures) == "Start" && none5[0].Open && none5[1].State == "Needs step 1" && Verbs(none5[1].Gestures) == "" && !none5[1].Open && none5[0].Number == 1 && none5[0].Title == "Find the files that hold text",
            "the first step offers Start and is open; the next says « Needs step 1 » and offers nothing", string.Join(" | ", none5.Select(s => s.State)));
        Program.Check(none5[0].Gestures[0].Scope == "Runs this step, then stops." && SmartCard.Head(none, 0, RunScope.None, null, null).Gestures[0].Scope == "Runs this step and the ones after it.",
            "the scope of each gesture is said in plain words: the step stops, the head goes on", "");

        // a step that keeps answers says Continue; a failed one is open and says why
        var failed = SmartCard.Steps(Phases(PhaseState.Done, PhaseState.Failed), new Dictionary<string, int> { ["filter"] = 40 }, RunScope.None, null, null);
        Program.Check(failed[0].State == "Finished" && !failed[0].Open && failed[1].State == "Failed: 3 questions have no answer yet." && failed[1].Open && Verbs(failed[1].Gestures) == "Continue" && failed[1].CanReset && failed[2].State == "Needs step 2",
            "a failed step is open, says the fact, offers Continue and Reset; a finished one is folded; the next needs it", string.Join(" | ", failed.Select(s => s.State)));

        // 🔴 before the first step answers the pass is reading the game's files: there is no step 0 to run, and no step 0 to wait for (seen on the screen, 2026-11-15)
        var reading = SmartCard.Head(none, 0, RunScope.Whole, null, null);
        var readingSteps = SmartCard.Steps(none, new Dictionary<string, int>(), RunScope.Whole, null, null);
        Program.Check(reading.State == "Reading the game's files" && readingSteps.All(s => s.State == "Waits for the game's files to be read") && !SmartCard.Head(none, 0, RunScope.Step, null, null).State.Contains("step 0", StringComparison.Ordinal),
            "before any step answers, the pass says it reads the game's files, and the steps wait for that, not for a step 0", reading.State + " / " + readingSteps[0].State);
        // 🔴 a pass whose translation step was made for another start than the one chosen now is not finished: the head resumes it, the step says why and offers its verb (an impasse seen on the screen, 2026-11-15)
        var other = Phases(PhaseState.Done, PhaseState.Done, PhaseState.Done, PhaseState.Done, PhaseState.OtherStart);
        var otherHead = SmartCard.Head(other, 800, RunScope.None, null, null);
        var otherSteps = SmartCard.Steps(other, new Dictionary<string, int> { ["translation"] = 800 }, RunScope.None, null, null);
        Program.Check(otherHead.State == "4 of 5 steps are finished" && Verbs(otherHead.Gestures).Contains("Resume", StringComparison.Ordinal)
                      && otherSteps[4].State.StartsWith("Made for another start", StringComparison.Ordinal) && Verbs(otherSteps[4].Gestures) == "Continue" && otherSteps[4].Open,
            "a step made for another start is not finished: the head resumes, the step names why and offers Continue", otherHead.State + " / " + otherSteps[4].State + " / " + Verbs(otherSteps[4].Gestures));
        // the reason of a refusal is written once, on the step that would have been offered
        var noServer = SmartCard.Steps(none, new Dictionary<string, int>(), RunScope.None, null, "No AI server is set.");
        Program.Check(noServer[0].Why == "No AI server is set." && Verbs(noServer[0].Gestures) == "" && noServer[1].Why is null, "no server: the first step is not offered and says why, once", noServer[0].Why ?? "");

        // while the whole pass runs: the step in hand has Pause, the ones after it wait, nothing else is offered, Reset is off with its reason
        var runningWhole = SmartCard.Steps(Phases(PhaseState.Done), new Dictionary<string, int> { ["families"] = 78 }, RunScope.Whole, "filter", null);
        Program.Check(runningWhole[1].State == "Running (whole pass)" && Verbs(runningWhole[1].Gestures) == "Pause" && runningWhole[1].Open && runningWhole[2].State == "Waits for step 2" && Verbs(runningWhole[2].Gestures) == "" && !runningWhole[0].CanReset && runningWhole[0].WhyNotReset == "Reset is off while a step runs. Pause it first.",
            "the whole pass runs: the step in hand says its scope and has Pause, the later ones wait, Reset says why it is off", string.Join(" | ", runningWhole.Select(s => s.State)));

        // while ONE step runs: its scope is said, and the ones after it need it (the chain only goes forward), so nothing else is offered
        var runningOne = SmartCard.Steps(Phases(PhaseState.Done, PhaseState.Done), new Dictionary<string, int>(), RunScope.Step, "formatting", null);
        Program.Check(runningOne[2].State == "Running (this step only)" && Verbs(runningOne[2].Gestures) == "Pause" && runningOne[3].State == "Needs step 3" && Verbs(runningOne[3].Gestures) == "" && runningOne.Count(s => s.Gestures.Count > 0) == 1,
            "one step runs alone: its scope is said, it has Pause, and nothing else is offered", runningOne[2].State + " / " + runningOne[3].State);

        // out of date is open and says which step changed; Reset warns about the steps after it
        var stale = SmartCard.Steps(Phases(PhaseState.Done, PhaseState.OutOfDate), new Dictionary<string, int> { ["filter"] = 5 }, RunScope.None, null, null);
        Program.Check(stale[1].State.StartsWith("Out of date: step 1 (Find the files that hold text)", StringComparison.Ordinal) && stale[1].Open && Verbs(stale[1].Gestures) == "Continue", "an out-of-date step is open and says which step it follows", stale[1].State);
        Program.Check(SmartCard.ResetWarning(Phases(), "families") == "Steps 2 to 5 stay but become out of date: they ask again only the questions that changed." && SmartCard.ResetWarning(Phases(), "translation") == "",
            "the confirmation of a Reset says the steps after it stay, out of date", SmartCard.ResetWarning(Phases(), "families"));
    }
}
