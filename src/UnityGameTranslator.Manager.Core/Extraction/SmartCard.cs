using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>How far a run goes: nothing runs, the whole chain (from the head of the card), or one step alone (from its block).</summary>
public enum RunScope { None, Whole, Step }

/// <summary>How a state reads on the card: plain, a good result, something that needs a look.</summary>
public enum CardTone { Plain, Good, Warning, Muted }

/// <summary>A gesture the card offers, with what it does said in plain words (its scope), for the person who hovers it.</summary>
/// <param name="WhyNot">Why the gesture cannot act NOW (a game is running), or null when it can: the screen greys it and writes this on it, never lets the person find out by clicking.</param>
public sealed record CardGesture(string Verb, string Scope, string? WhyNot = null);

/// <summary>The head of the card: where the whole pass stands, the gestures of the whole chain, and the reason of a gesture that is not offered (written under the head, not only in a tip).</summary>
public sealed record CardHead(string State, IReadOnlyList<CardGesture> Gestures, string? Why);

/// <summary>One step's block: its number, its title, its state in words, whether it is open, its gestures and why one is not offered.</summary>
/// <param name="CanReset">Whether the block offers `Reset`; when it cannot, <paramref name="WhyNotReset"/> says why.</param>
/// <param name="Left">What the step's last run left without an answer, to be listed on its line (empty when nothing).</param>
/// <param name="LeftEffect">What that changes in the game, in one sentence; null when nothing is left.</param>
public sealed record CardStep(PassPhase Phase, int Number, string Title, string State, CardTone Tone, bool Open, IReadOnlyList<CardGesture> Gestures, string? Why, bool CanReset, string? WhyNotReset,
                              IReadOnlyList<LeftQuestion>? Left = null, string? LeftEffect = null);

/// <summary>
/// WHAT THE SMART CARD OFFERS, decided in one place and in plain words (the screen only draws it). Two SCOPES, said everywhere: the HEAD runs the chain (`Start all`, `Resume` do the step in hand and
/// every one after it, `Pause` stops the chain), a STEP's block acts on that step alone (`Start`, `Continue` do it and STOP, without going on to the next). Both go through the same engine
/// (<see cref="SmartPassRunner"/>, `Through` absent or the step). A gesture that cannot act is not offered AND says why, in words: none is left grey without a reason.
/// </summary>
public static class SmartCard
{
    /// <summary>The short sentence an interface shows for what a step does: what it finds, not the name of the kind of action.</summary>
    public static string TitleOf(string phaseId) => phaseId switch
    {
        "families" => "Find the files that hold text",
        "filter" => "Keep the texts in the game's language",
        "formatting" => "Find what the player really sees",
        "placeholders" => "Find the numbers and names inside texts",
        "translation" => "Translate the texts",
        "check" => "Check the translation",
        _ => phaseId,
    };

    /// <summary>How far the step in hand is: « 22 of 104 (21 %) » when the step knows its total, « 12 questions so far » when it cannot say.</summary>
    public static string CountLine(ProgressSnapshot snap) =>
        Rereading(snap) ? (snap.Total is { } all && all > 0 ? $"Already answered: {snap.Done:N0} of {all:N0} answers read back ({Math.Min(100, snap.Done * 100 / all)} %)" : $"Already answered: {snap.Done:N0} answers read back")
        : snap.Part is { } part ? $"Checking {part}: {Composition.Amount(snap.Done, snap.Unit, snap.Unit + "s")} so far"
        : snap.Total is { } total && total > 0 ? $"{snap.Done:N0} of {total:N0} ({Math.Min(100, snap.Done * 100 / total)} %)" : $"{snap.Done:N0} {snap.Unit}s so far";

    /// <summary>
    /// The step in hand is only READ BACK: every question so far had its answer kept from an earlier run, none went to the model. A pass
    /// that goes on after a pause or a reset passes again through the steps already done this way, fast — and the card says so, or the
    /// person believes it started again from zero (user, 2026-11-23: « il ne faut pas que l'utilisateur croie que ça repart à 0 »).
    /// </summary>
    public static bool Rereading(ProgressSnapshot snap) => !snap.Asked && snap.Done > 0;

    /// <summary>The task line while a step is only read back.</summary>
    public const string RereadingTask = "Current task: reading back the answers kept from the last run. Nothing done is asked again.";

    /// <summary>« Nothing received for 12 s » once the question in hand has said nothing for a second; empty otherwise. The fact, never a verdict.</summary>
    public static string SilentLine(ProgressSnapshot snap) =>
        snap.SilentFor is { } quiet && quiet >= TimeSpan.FromSeconds(1) ? $"Nothing received for {PassProgress.Duration(quiet)}" : "";

    /// <summary>
    /// How far the step in hand is, 0 to 1, or null when it cannot say (the bar then only moves). The ONE bar of the card, the head's and the step's alike: a bar is read with the number beside it, and that number is
    /// <see cref="CountLine"/> (the first version of the head drew the five steps under the count of one, and 53 % of a step read as the place in the chain).
    /// </summary>
    public static double? StepFraction(ProgressSnapshot snap) => snap.Total is { } total && total > 0 ? Math.Min(1.0, (double)snap.Done / total) : null;

    /// <summary>
    /// Where the PASS puts a step's fold, or null when it has no say (the person's own choice stands). While a pass runs only the step in hand is open, the finished ones say what they are on their own line;
    /// otherwise a step the pass puts the person at (failed, next) is open and the rest is where they left it.
    /// </summary>
    public static bool? FoldSetByPass(bool passRuns, bool hereNow, bool open) => passRuns ? hereNow : open ? true : null;

    /// <summary>
    /// Why a pass does not start while a game runs (user, 2026-11-15: the pass gives the server back to a game, so it pauses at once and would only read the game's files for nothing).
    /// The words of <c>GameWrites.RunningRefusal</c> where they say the same thing (« Close it first »), the fact that is this screen's own after them.
    /// </summary>
    public static string GameRunningReason(string game) => $"{game} is running. Close it first: a pass pauses while a game runs.";

    /// <summary>
    /// Whether a pass paused FOR a game goes on by itself now: the pass stopped because a game ran (not because the person pressed Pause, which leaves no game on its outcome), it is not running,
    /// and no game runs any more — another one still running keeps it paused. The EVENT is the window seeing a game close; nothing waits.
    /// </summary>
    public static bool ResumesAfterGame(bool passRuns, string? pausedForGame, string? runningNow) => !passRuns && pausedForGame is not null && runningNow is null;

    public const string WholeScope = "Runs this step and the ones after it.";
    public const string StepScope = "Runs this step, then stops.";

    /// <summary>What a running pass is doing before its first step has answered.</summary>
    public const string ReadingFiles = "Reading the game's files";
    public const string ContinueScope = "Reads the answers kept, asks only what is missing, then stops. It finishes at once when nothing is missing.";

    /// <summary>« Ask again (2) »: the gesture that asks only what a step left without an answer.</summary>
    public static string AskAgainVerb(int count) => $"Ask again ({count:N0})";

    public static string AskAgainScope(int count) => $"Asks only {(count == 1 ? "this question" : $"these {count:N0} questions")} again. Nothing else is redone.";

    /// <summary>What a step left that the model could not answer, said on its « Finished » line: « 2 texts not translated ».</summary>
    public static string LeftWords(string phaseId, int count) => phaseId switch
    {
        "translation" => Composition.Amount(count, "text", "texts") + " not translated",
        "check" => Composition.Amount(count, "check", "checks") + " the model could not answer",
        "placeholders" => Composition.Amount(count, "group", "groups") + " without placeholders",
        "filter" => Composition.Amount(count, "place", "places") + " the model could not judge",
        "formatting" => Composition.Amount(count, "place", "places") + " without a shown form",
        _ => Composition.Amount(count, "question", "questions") + " the model could not answer",
    };

    /// <summary>What it changes in the game, in one sentence.</summary>
    public static string LeftEffect(string phaseId) => phaseId switch
    {
        "translation" => "They stay untranslated in the game.",
        "check" => "Those texts keep the translation of step 5.",
        "placeholders" => "Their numbers were translated as written.",
        "filter" => "Those places were set aside: their texts are not translated.",
        "formatting" => "Those places are translated as they are stored.",
        _ => "Those files were counted as holding no text.",
    };

    private static string PauseScope(RunScope scope) => scope == RunScope.Whole
        ? "Pauses the pass: the question in hand is cut and asked again when you go on."
        : "Pauses this step: the question in hand is cut and asked again when you go on.";

    /// <summary>
    /// Whether the page must be drawn again because the step in hand is no longer the one it was drawn for (<paramref name="drawn"/>: what the head and the steps were given as the step in hand, null while the files are read).
    /// The step in hand is the phase the progress says, else the one a single step was started for. 🔴 Without it nothing draws the card again when the pass leaves « reading the game's files » for a step,
    /// since the details that listen to the progress exist only for a step in hand: a pass taken up with two steps already in the register stood on « Reading the game's files » while it asked its third (user, 2026-11-15).
    /// </summary>
    public static bool StepMoved(string? drawn, string? progressPhase, string? startedFor) => (progressPhase ?? startedFor) != drawn;

    /// <param name="answersKept">How many answers this game keeps, for any step.</param>
    /// <param name="scope">What runs now.</param>
    /// <param name="runningPhase">The step in hand while something runs.</param>
    /// <param name="refusal">Why a run cannot start (no server, no model, a language not chosen), or null: said once, under the head.</param>
    /// <param name="runningGame">The name of a game running now, or null: the gestures that start a pass stay in place, greyed, with the reason (<see cref="GameRunningReason"/>).</param>
    public static CardHead Head(IReadOnlyList<PhaseStatus> phases, int answersKept, RunScope scope, string? runningPhase, string? refusal, string? runningGame = null)
    {
        int done = phases.Count(p => p.State == PhaseState.Done);
        if (scope != RunScope.None)
        {
            // before the first step answers, the pass is reading the game's files: there is no step 0, and it is said as what it is
            int at = runningPhase is null ? 0 : PassPhases.IndexOf(runningPhase) + 1;
            // 🔴 the head carries the step in hand BY NAME, where the eye lands (user, 2026-11-15: « je n'ai aucun indicateur d'avancée, rien qui me dit à quelle étape je suis »)
            string state = runningPhase is null ? ReadingFiles : scope == RunScope.Whole ? $"Running the whole pass: step {at} of {phases.Count} — {TitleOf(runningPhase)}" : $"Running step {at} only — {TitleOf(runningPhase)}";
            return new CardHead(state, new[] { new CardGesture("Pause", PauseScope(scope)) }, answersKept > 0 ? "Reset is off while a step runs. Pause it first." : null);
        }

        var gestures = new List<CardGesture>();
        string said = done == phases.Count ? "All steps are finished" : done > 0 ? $"{done} of {phases.Count} steps are finished" : answersKept > 0 ? "Started: some answers are kept" : "Nothing done yet";
        string? blocked = runningGame is null ? null : GameRunningReason(runningGame);
        if (done < phases.Count && refusal is null) gestures.Add(new CardGesture(done > 0 || answersKept > 0 ? "Resume" : "Start all", WholeScope, blocked));
        if (answersKept > 0) gestures.Add(new CardGesture("Reset", "Deletes every answer kept for this game's models. The game and its translation are not touched."));
        return new CardHead(said, gestures, done < phases.Count ? refusal ?? blocked : null);
    }

    /// <param name="answers">How many answers each phase keeps for the models chosen now (a phase not in it keeps none).</param>
    /// <param name="runningGame">As for <see cref="Head"/>: the steps' Start and Continue stay in place, greyed, with the reason.</param>
    public static IReadOnlyList<CardStep> Steps(IReadOnlyList<PhaseStatus> phases, IReadOnlyDictionary<string, int> answers, RunScope scope, string? runningPhase, string? refusal, string? runningGame = null)
    {
        string? blocked = runningGame is null ? null : GameRunningReason(runningGame);
        var cards = new List<CardStep>();
        bool running = scope != RunScope.None;
        bool nextFound = false;
        for (int i = 0; i < phases.Count; i++)
        {
            var status = phases[i];
            var phase = status.Phase;
            bool previousDone = i == 0 || phases[i - 1].State == PhaseState.Done;
            int kept = answers.GetValueOrDefault(phase.Id);
            bool hasAnswers = kept > 0;
            bool hereNow = running && phase.Id == runningPhase;
            int runningAt = runningPhase is null ? -1 : PassPhases.IndexOf(runningPhase);

            // what the step's last run left: the model's (the step is finished with them said) and the server's (the step is not done)
            var left = status.Record?.Left ?? Array.Empty<LeftQuestion>();
            int modelLeft = left.Count(l => l.Final);

            string state;
            CardTone tone;
            if (hereNow) { state = scope == RunScope.Whole ? "Running (whole pass)" : "Running (this step only)"; tone = CardTone.Plain; }
            else if (running && scope == RunScope.Whole && i > runningAt && status.State != PhaseState.Done) { state = runningAt < 0 ? "Waits for the game's files to be read" : $"Waits for step {runningAt + 1}"; tone = CardTone.Muted; }
            else
                switch (status.State)
                {
                    case PhaseState.Done when modelLeft > 0: state = "Finished · " + LeftWords(phase.Id, modelLeft); tone = CardTone.Warning; break;
                    case PhaseState.Done: state = "Finished"; tone = CardTone.Good; break;
                    case PhaseState.Failed: state = "Failed: " + status.Record?.Failure; tone = CardTone.Warning; break;
                    case PhaseState.OtherStart: state = hasAnswers ? $"Made for another start · {Composition.Amount(kept, "answer", "answers")} kept" : "Made for another start"; tone = CardTone.Warning; break;
                    case PhaseState.OutOfDate: state = $"Out of date: step {i} ({TitleOf(phases[i - 1].Phase.Id)}) was run again after it"; tone = CardTone.Warning; break;
                    default:
                        // answers kept and no record that the step ended: whether a question is missing is known only by reading them, so the card says what it keeps and no more
                        state = !previousDone ? $"Needs step {i}" : hasAnswers ? $"Not finished · {Composition.Amount(kept, "answer", "answers")} kept" : "Not run";
                        tone = !previousDone ? CardTone.Muted : CardTone.Plain;
                        break;
                }

            var gestures = new List<CardGesture>();
            string? why = null;
            bool offerable = status.State != PhaseState.Done && previousDone && !hereNow;
            bool isNext = offerable && !nextFound;
            if (hereNow) gestures.Add(new CardGesture("Pause", PauseScope(scope)));
            else if (offerable && !running)
            {
                if (refusal is not null) { if (isNext) why = refusal; }
                else
                {
                    // 🔴 a step the server left questions in is asked again for those only: the gesture says it and counts them (user, 2026-11-22: « Continue » said nothing of what it would do)
                    gestures.Add(status.State == PhaseState.Failed && left.Count > 0 ? new CardGesture(AskAgainVerb(left.Count), AskAgainScope(left.Count), blocked)
                        : hasAnswers || status.State == PhaseState.Failed ? new CardGesture("Continue", ContinueScope, blocked) : new CardGesture("Start", StepScope, blocked));
                    if (isNext) why = blocked;
                }
            }
            // a finished step whose model left questions may try them again: offered, never needed
            else if (!running && status.State == PhaseState.Done && modelLeft > 0 && refusal is null)
                gestures.Add(new CardGesture(AskAgainVerb(modelLeft), AskAgainScope(modelLeft), blocked));
            if (offerable) nextFound = true;

            string? whyNotReset = running ? "Reset is off while a step runs. Pause it first." : null;
            bool canReset = !running && hasAnswers;
            bool open = hereNow || status.State is PhaseState.Failed or PhaseState.OutOfDate or PhaseState.OtherStart || (!running && isNext);
            cards.Add(new CardStep(phase, i + 1, TitleOf(phase.Id), state, tone, open, gestures, why, canReset, canReset ? null : whyNotReset,
                left, left.Count == 0 ? null : modelLeft == left.Count ? LeftEffect(phase.Id) : "The AI server gave no answer to some: Ask again asks them."));
        }

        return cards;
    }

    /// <summary>What a Reset of a step says it will do to the steps after it: they stay, and they are out of date.</summary>
    public static string ResetWarning(IReadOnlyList<PhaseStatus> phases, string phaseId)
    {
        int at = PassPhases.IndexOf(phaseId);
        int after = phases.Count - at - 1;
        if (after <= 0) return "";
        string which = after == 1 ? $"Step {phases.Count}" : $"Steps {at + 2} to {phases.Count}";
        return $"{which} stay but become out of date: they ask again only the questions that changed.";
    }
}
