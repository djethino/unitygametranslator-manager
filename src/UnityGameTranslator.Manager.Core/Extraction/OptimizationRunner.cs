using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Api;
using UnityGameTranslator.Manager.Core.Diagnostics;
using UnityGameTranslator.Manager.Core.Model;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>What an optimization is run on.</summary>
/// <param name="Folder">The folder its answers and its file are kept in (<see cref="SmartGameState.Folder(Platform.IPlatform, string, SmartOperation)"/> for <see cref="SmartOperations.Optimization"/>).</param>
/// <param name="TranslationPath">The game's translation file: read, never written (the one act that writes it is Apply).</param>
/// <param name="TranslateCaptured">Whether the keys captured with no translation are translated, as chosen when the pass starts.</param>
/// <param name="Through">The phase to run alone and stop at the end of, or null for the whole chain.</param>
public sealed record OptimizationRequest(string GameName, string? SteamId, string Source, string Target, string Folder, string TranslationPath, bool TranslateCaptured, AiServerProbe Probe,
                                         SmartServer Server, Func<string, SmartChoice> ChoiceOf, string? Through = null, PassProgress? Progress = null, PassWait? Wait = null, Func<SmartServer>? ServerNow = null,
                                         Func<string?>? GameRunning = null, CancellationToken GameStop = default, LineSettings? Lines = null);

/// <summary>
/// RUNS AN OPTIMIZATION, as <see cref="SmartPassRunner"/> runs an extraction: every question through the one door (the ledger, the guard, the model), at low priority, with what was answered kept so that a pass stopped
/// anywhere is taken up again where it stopped — and the same guards, the same pauses for a running game, the same journal. It ends in the file of its folder, never in the game.
///
/// 🔴 It asks a REAL model: it is called by the screen (or the command line) alone, as the extraction's runner is.
/// </summary>
public static class OptimizationRunner
{
    public static SmartPassOutcome Run(OptimizationRequest request, Action<string>? progress, CancellationToken stop)
    {
        var none = Array.Empty<(string, int, int, int)>();
        var operation = SmartOperations.Optimization;
        var read = OptimizationFile.ReadPath(request.TranslationPath);
        if (read.Input is not { } file)
        {
            PassJournal.Ended("optimization did not start", read.Refusal ?? "the translation could not be read");
            return new SmartPassOutcome(null, read.Refusal, false, none, null);
        }

        // the option the pass is STARTED with is kept beside it: another one makes the phase that depends on it again (never an answer)
        OptimizationFiles.Begin(request.Folder, new OptimizationFiles.Options(request.TranslateCaptured));
        var ledger = new QuestionLedger(request.Folder);
        var state = SmartGameState.Read(request.Folder, operation);
        int last = state.Steps.Select(s => s.LastPass).DefaultIfEmpty(0).Max();
        int pass = state.LastReading is not null ? last + 1 : Math.Max(1, last);

        if (request.Through is { } through && operation.Of(through) is { } target
            && PhaseStates.Of(operation, request.Folder).First(s => s.Phase.Id == target.Id).WhyNotNow is { } cannot)
        {
            PassJournal.Ended($"optimization {pass} did not start: {target.Label} is not ready", cannot);
            return new SmartPassOutcome(null, cannot, false, none, null);
        }

        var context = new PassContext(request.GameName, request.Source, request.Target, request.Lines);
        using var halted = CancellationTokenSource.CreateLinkedTokenSource(stop, request.GameStop);
        var halt = halted.Token;
        var model = new PassModel(request.Probe, request.Server, request.ChoiceOf, context, halt, request.Wait, request.ServerNow) { GameRunning = request.GameRunning };
        var calibration = new StoredCalibration(StoredCalibration.PathIn(request.Folder), model.ModelOf("translation"));
        model.Calibration = calibration;

        ColdChainAnswers? answers = null;
        string where = "";
        var guard = new PassGuard(stop: halt,
            seen: stage => { if (stage != where) ledger.Settle(); where = stage; request.Progress?.Doing(stage, null); progress?.Invoke(stage); });
        model.Progress = request.Progress;
        model.Heard = text => { request.Progress?.Doing(where, text); progress?.Invoke(where + " · " + text); };
        answers = ColdChainAnswers.Asked(model.Askers(ledger, pass, guard), askFamilies: false, mainPass: true, tokensFound: tokens => model.Tokens = tokens, syntaxFound: syntax => model.TermSyntax = syntax, progress: request.Progress);
        using var lowered = PassGuard.Lowered(out _);
        var phases = new PhaseWriter(request.Folder, operation, kind => request.ChoiceOf(kind).Choice is { } chosen ? $"{chosen.Model}/{chosen.Effort ?? "recommended"}" : "none");
        request.Progress?.Clock(PassTimes.Begin(request.Folder, DateTimeOffset.Now));

        try
        {
            var main = answers.Main!;
            var ask = new OptimizationAsk(main.AskLine, main.AskTerm, main.AskAgain, main.OneThing);
            var chain = OptimizationChain.Run(new OptimizationChainInput(file, request.GameName, request.SteamId, request.Source, request.Target, ask, request.TranslateCaptured,
                Guard: guard, Answers: answers, Phases: phases, StopAfter: request.Through, Progress: request.Progress));
            Directory.CreateDirectory(request.Folder);
            SmartGameState.WriteReading(request.Folder, chain.Steps, DateTimeOffset.Now);
            string written = OptimizationFiles.PassPath(request.Folder);
            File.WriteAllText(written, chain.Json);
            OptimizationFiles.WriteRetired(request.Folder, chain.Retired);
            OptimizationFiles.WriteHarmonized(request.Folder, chain.Validated ?? new Dictionary<string, string>());
            OptimizationFiles.WriteToReview(request.Folder, chain.ToRead);
            string done = $"Done: {chain.Lines:N0} lines, {chain.Rewritten:N0} rewritten, {chain.Templates:N0} templates ({chain.Retired.Count:N0} lines taken out), {chain.Linked:N0} linked, {chain.ToRead.Count:N0} to review.";
            if (Gaps(phases, operation) is { } gaps)
            {
                PassJournal.Ended($"optimization {pass} went to the end with gaps", gaps);
                return new SmartPassOutcome(null, gaps, true, answers.Counts(), written, Done: done);
            }

            return new SmartPassOutcome(null, null, false, answers.Counts(), written, Done: done);
        }
        catch (PhaseReachedStop reached)
        {
            if (Gaps(phases, operation) is { } gaps)
            {
                PassJournal.Ended($"optimization {pass} ended {operation.Of(reached.Phase)!.Label} with gaps", gaps);
                return new SmartPassOutcome(null, gaps, true, answers.Counts(), null);
            }

            return new SmartPassOutcome(null, null, false, answers.Counts(), null, reached.Phase);
        }
        catch (PassRefused ex)
        {
            PassJournal.Ended($"optimization {pass} stopped at step {ex.Step}, stage \"{where}\"", "see the SmartPass.Stopped line above");
            phases.Failed(ex.Message);
            return new SmartPassOutcome(null, ex.Message, true, answers.Counts(), null);
        }
        catch (PassPausedForGame paused)
        {
            PassJournal.Ended($"optimization {pass} paused, a game is running ({paused.Game})", $"stage \"{where}\"");
            model.UnloadOwn();
            return new SmartPassOutcome(null, paused.Message, true, answers.Counts(), null, PausedForGame: paused.Game);
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested && request.GameStop.IsCancellationRequested)
        {
            string game = request.GameRunning?.Invoke() ?? "A game";
            PassJournal.Ended($"optimization {pass} paused, a game started ({game})", $"stage \"{where}\"");
            model.UnloadOwn();
            return new SmartPassOutcome(null, new PassPausedForGame(game).Message, true, answers.Counts(), null, PausedForGame: game);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            PassJournal.Ended($"optimization {pass} stopped by the person", $"stage \"{where}\"");
            model.UnloadOwn();
            return new SmartPassOutcome(null, "Paused. What was answered is kept: Resume goes on where it stopped.", true, answers.Counts(), null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or DirectoryNotFoundException or FileNotFoundException)
        {
            Faults.Say("OptimizationRunner.Run", ex, Path.GetFileName(request.TranslationPath));
            return new SmartPassOutcome(null, ex.Message, false, answers.Counts(), null);
        }
        finally
        {
            ledger.Settle();
            PassTimes.End(request.Folder, DateTimeOffset.Now);
        }
    }

    /// <summary>What a pass that ended with questions unanswered says: which phases, how many, what is kept, and what to do. Null when every question was answered.</summary>
    private static string? Gaps(PhaseWriter phases, SmartOperation operation)
    {
        if (phases.Incomplete.Count == 0) return null;
        var parts = phases.Incomplete.Select(i => $"{operation.Of(i.Phase)!.Label}: the AI server did not answer {Composition.Amount(i.Unanswered, "question", "questions")}").ToList();
        return $"{string.Join("; ", parts)}. What was answered is kept: Ask again asks only those.";
    }
}
