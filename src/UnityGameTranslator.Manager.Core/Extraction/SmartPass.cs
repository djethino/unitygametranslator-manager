using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Api;
using UnityGameTranslator.Manager.Core.Detection;
using UnityGameTranslator.Manager.Core.GameFiles;
using UnityGameTranslator.Manager.Core.Model;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>What a person can do about a refusal to start: the window that holds the answer.</summary>
public enum SmartWayOut { None, OpenSmartDefaults, OpenModDefaults }

/// <summary>One reason a pass cannot start now, said in a sentence, and where to go about it.</summary>
public sealed record SmartRefusal(string Text, SmartWayOut WayOut);

/// <summary>What a pass is about to be asked to do: the game, what the machine has, what is chosen.</summary>
/// <param name="CannotApply">Why what a pass makes could never be put in this game now (the account the game is signed in with, <c>ServerIdentity</c>), or null. 🔴 A pass of hours whose file cannot be applied is an impasse (user, 2026-11-22: « je n'aurais même pas dû pouvoir lancer le smart »): it is not started, and the reason is said.</param>
public sealed record SmartPassInputs(UnityRuntime Runtime, string GamePath, long Estimate, long FreeMemory,
                                     SmartServer Server, Func<string, SmartChoice> ChoiceOf, string? From, string? Into, string? CannotApply = null);

/// <summary>
/// WHAT A PASS NEEDS BEFORE IT STARTS, and what it does not do: said before the click, where the control is greyed — never found out by clicking.
/// </summary>
public static class SmartPassPlan
{
    /// <summary>What a pass leaves out, in words a person reads: each line is true of the file it makes today.</summary>
    public static readonly IReadOnlyList<string> NotDoneYet = new[]
    {
        // 🔴 one short fact each, in the words every program uses (user, 2026-11-24: « si tu écris un livre personne va comprendre en dehors des anglais »)
        "Capital letters are checked only if the game's language has them.",
        "A word translated two ways is found only in languages with spaces between words.",
        "Words with long endings (Finnish, Turkish, Arabic) are often missed by the checks.",
    };

    /// <summary>
    /// The `*_Data` folder of a Unity game that holds its files, or null: the one with `globalgamemanagers`, or the one that keeps everything in one `data.unity3d` (the same two the prototype looks for).
    /// A macOS game keeps them in its bundle instead (<see cref="MacBundle.DataDirectoryOf"/>), held to the same test.
    /// </summary>
    public static string? DataFolder(string gamePath) =>
        Directory.Exists(gamePath)
            ? Directory.GetDirectories(gamePath, "*_Data").Concat(MacBundle.BundlesIn(gamePath).Select(MacBundle.DataDirectoryOf))
                       .FirstOrDefault(d => File.Exists(Path.Combine(d, "globalgamemanagers")) || File.Exists(Path.Combine(d, "data.unity3d")))
            : null;

    /// <summary>Whether the game's IL2CPP code is a Linux or macOS binary: the readers read the Windows one (`GameAssembly.dll`) only.</summary>
    private static bool NativeElsewhere(string gamePath) =>
        !File.Exists(Path.Combine(gamePath, "GameAssembly.dll"))
        && (File.Exists(Path.Combine(gamePath, "GameAssembly.so")) || MacBundle.BundlesIn(gamePath).Any(b => File.Exists(Path.Combine(MacBundle.FrameworksOf(b), "GameAssembly.dylib"))));

    /// <summary>
    /// Why this game's texts cannot be read at all, or null. A game built with IL2CPP has its CODE read (<see cref="Il2CppCodeReader"/>) when its metadata is a version measured (<see cref="Il2CppMetadata.Measured"/>): another version is refused
    /// with that fact, before anything is asked. A measured version runs the same chain as a Mono game (code, script fields, units, templates).
    /// </summary>
    public static string? WhyUnreadable(UnityRuntime runtime, string gamePath)
    {
        if (runtime == UnityRuntime.Il2Cpp && Directory.Exists(gamePath) && NativeElsewhere(gamePath)) return "Smart does not read Linux or macOS games built with IL2CPP yet.";

        if (runtime == UnityRuntime.Il2Cpp && DataFolder(gamePath) is { } data && Il2CppMetadata.PathIn(data) is { } metadata && Il2CppMetadata.VersionOf(metadata) is { } version && !Il2CppMetadata.Reads(version))
            return Il2CppMetadata.WhyNotRead(version);

        if (runtime == UnityRuntime.Unknown) return "UGT Manager does not know how this game is built, so it cannot read its texts.";
        return DataFolder(gamePath) is null ? "UGT Manager cannot find the data folder of this game." : null;
    }

    /// <summary>What a pass is estimated to need at its peak (from the size of the game's files: <see cref="PassEstimate"/>, which announces more than a game takes, rarely less) and the RAM free on the machine now.</summary>
    public static string MemoryLine(long estimate, long free) => $"It needs about {estimate / 1048576:N0} MB of RAM, estimated from the size of the game. {free / 1048576:N0} MB are free.";

    /// <summary>Every reason the pass cannot start now, in the order a person fixes them; empty when it may.</summary>
    /// <param name="kinds">The kinds of action the pass will ask a model: all of them for a whole pass, those of a phase for a phase run alone. A kind with no model chosen is a reason only if it is asked.</param>
    public static IReadOnlyList<SmartRefusal> Refusals(SmartPassInputs i, IReadOnlyCollection<string>? kinds = null)
    {
        if (WhyUnreadable(i.Runtime, i.GamePath) is { } unreadable) return new[] { new SmartRefusal(unreadable, SmartWayOut.None) };
        if (i.CannotApply is { } cannot) return new[] { new SmartRefusal(cannot, SmartWayOut.None) };
        return SetupRefusals(i.From, i.Into, i.Server, i.ChoiceOf, PassSteps.All.Select(s => s.Kind), kinds);
    }

    /// <summary>
    /// What every operation needs before it asks a model, said once: the two languages, a server, a model for each kind of action it asks. The same words for the extraction and the optimization.
    /// </summary>
    /// <param name="operationKinds">The kinds of action the operation asks.</param>
    /// <param name="kinds">Those of them asked in this run (a phase run alone), or null for all.</param>
    public static IReadOnlyList<SmartRefusal> SetupRefusals(string? from, string? into, SmartServer server, Func<string, SmartChoice> choiceOf, IEnumerable<string> operationKinds, IReadOnlyCollection<string>? kinds)
    {
        var refusals = new List<SmartRefusal>();
        if (Spaces.IsBlank(from)) refusals.Add(new SmartRefusal("Choose the language this game is written in.", SmartWayOut.None));
        else if (Spaces.IsBlank(into)) refusals.Add(new SmartRefusal("Choose the language to translate into.", SmartWayOut.None));
        else if (Names.Equals(from, into)) refusals.Add(new SmartRefusal("The game's language and the translation's are the same.", SmartWayOut.None));

        if (server.Source == SmartServerSource.NotSet || Spaces.IsBlank(server.Url))
            refusals.Add(new SmartRefusal(server.Source == SmartServerSource.NotSet ? "No AI server is set. Mod defaults has none yet." : "No AI server is set.", SmartWayOut.OpenModDefaults));

        var unset = operationKinds.Distinct().Where(k => kinds is null || kinds.Contains(k)).Where(k => choiceOf(k).Choice is null).Select(k => SmartKinds.Of(k)?.Label ?? k).ToList();
        if (unset.Count > 0) refusals.Add(new SmartRefusal($"No model is chosen for {string.Join(", ", unset)}.", SmartWayOut.OpenSmartDefaults));
        return refusals;
    }
}

/// <summary>What a pass is run on.</summary>
/// <param name="Folder">The folder this game's answers and file are kept in (<see cref="SmartGameState.Folder"/>).</param>
/// <param name="Wait">What a pass that cannot reach its server waits with, and what the screen reads it from; null: such a pass stops and says so.</param>
/// <param name="ServerNow">The server and key as the settings hold them now, read at each try; null: the one given at the start.</param>
/// <param name="GameRunning">The name of a game that is running now, or null (<see cref="PassModel.GameRunning"/>): looked at before every request; one running pauses the pass and gives the server back. Null: not looked at (the checks, the command line).</param>
/// <param name="GameStop">Cancelled by the screen the moment it sees a game start: the question in flight is cut and its connection closed (what a Pause does), the model is let go, and the pass says it is paused for a game. Without it a game that starts while a question is being answered waits for that answer, and a server that must free memory for the game waits for the same answer: both wait.</param>
/// <param name="Lines">How a line of the game is asked: the tuning of Smart defaults or of this game (<see cref="Model.SmartTuning"/>), with the game's own context and strictness; null: as measured.</param>
/// <param name="Mine">The lines of the translation a person already made (<see cref="ColdChainInput.Mine"/>): the ones they stand behind are never asked, and what they write for a term decides it.</param>
public sealed record SmartPassRequest(string GamePath, string GameName, string? SteamId, string Source, string Target, string Folder, AiServerProbe Probe,
                                      SmartServer Server, Func<string, SmartChoice> ChoiceOf, string TranslationFile = "translation.json", string? Through = null, PassProgress? Progress = null, PassWait? Wait = null, Func<SmartServer>? ServerNow = null,
                                      IReadOnlyList<KeyValuePair<string, UnityGameTranslator.Common.TranslationLine>>? Mine = null, Func<string?>? GameRunning = null, CancellationToken GameStop = default,
                                      LineSettings? Lines = null)
{
    /// <summary>
    /// THE NAME A PASS GIVES OF A GAME — to the model, in every question that names it, and in the file it writes: what Unity recorded (`app.info`), the name the mod itself sends
    /// (`Application.productName`) and writes in a translation file. The name of a library's manifest is the display name only, used when Unity recorded none.
    ///
    /// 🔴 Not a matter of display: the name is part of what the model reads. The same places of one game, asked with the library's longer title in place of the game's own name, were
    /// answered « none » where the game's own name got « all » (15 places lost against 4, on a game whose two names differ).
    /// </summary>
    public static string NameOf(UnityGameTranslator.Manager.Core.Model.GameInstall game) => game.ProductName ?? game.Name;
}

/// <summary>How a pass ended.</summary>
/// <param name="Result">What the chain made, when it went to the end.</param>
/// <param name="Said">Why it did not (a game started, the server refused, the person stopped it, a failure), or null.</param>
/// <param name="Asked">The questions each step put to the model and read from the ledger.</param>
/// <param name="PhaseDone">The phase a run alone went to the end of, or null.</param>
/// <param name="PausedForGame">The name of the game the pass was paused FOR, or null: set only when a running game stopped it (never the person's Pause, never a refusal), the one fact that lets the window take the pass up again when that game closes.</param>
/// <param name="Done">What a pass with no chain result of the extraction says when it went to the end (the optimization: how many lines it linked…), or null.</param>
public sealed record SmartPassOutcome(ColdChainResult? Result, string? Said, bool Stopped, IReadOnlyList<(string Step, int Asked, int Reused, int Unanswered)> Asked, string? FileWritten, string? PhaseDone = null, string? PausedForGame = null, string? Done = null);

/// <summary>
/// RUNS A PASS: the cold chain over a game's files, every question through the one door (the ledger, the guard, the model), at low priority, with what was
/// answered kept so that a pass stopped anywhere is taken up again where it stopped.
///
/// 🔴 It asks a REAL model: it is called by the screen alone. Nothing under `tests/` or the benches may build an <see cref="AiServerProbe"/> without a handler
/// of its own (<c>PassModelChecks</c> and the source scan of the checks refuse it).
/// </summary>
public static class SmartPassRunner
{
    /// <param name="progress">Told where the pass is (the stage and the questions asked so far); called from the pass's own thread.</param>
    public static SmartPassOutcome Run(SmartPassRequest request, Action<string>? progress, CancellationToken stop)
    {
        var none = Array.Empty<(string, int, int, int)>();
        string? dataFolder = SmartPassPlan.DataFolder(request.GamePath);
        if (dataFolder is null)
        {
            PassJournal.Ended("pass did not start", "no data folder was found under the game's folder");
            return new SmartPassOutcome(null, "UGT Manager cannot find the data folder of this game.", false, none, null);
        }

        var ledger = new QuestionLedger(request.Folder);
        // the extraction: the chain this runner runs is the one over a game's files
        var operation = SmartOperations.Extraction;
        var state = SmartGameState.Read(request.Folder, operation);
        // a pass finished before leaves its number behind; one that was stopped is taken up again under its own
        int last = state.Steps.Select(s => s.LastPass).DefaultIfEmpty(0).Max();
        int pass = state.LastReading is not null ? last + 1 : Math.Max(1, last);

        if (request.Through is { } through && operation.Of(through) is { } target
            && PhaseStates.Of(operation, request.Folder).First(s => s.Phase.Id == target.Id).WhyNotNow is { } cannot)
        {
            PassJournal.Ended($"pass {pass} did not start: {target.Label} is not ready", cannot);
            return new SmartPassOutcome(null, cannot, false, none, null);
        }

        var context = new PassContext(request.GameName, request.Source, request.Target, request.Lines);
        // the person's stop and a game's start cut the same way: the request in flight is cancelled, so its connection is closed
        using var halted = CancellationTokenSource.CreateLinkedTokenSource(stop, request.GameStop);
        var halt = halted.Token;
        var model = new PassModel(request.Probe, request.Server, request.ChoiceOf, context, halt, request.Wait, request.ServerNow) { GameRunning = request.GameRunning };
        // what the server says a prompt costs is kept with the answers, for the model that was asked: a resumed pass cuts its questions the same way
        var calibration = new StoredCalibration(StoredCalibration.PathIn(request.Folder), model.ModelOf("hypotheses"));
        model.Calibration = calibration;

        ColdChainAnswers? answers = null;
        string where = "";
        var guard = new PassGuard(stop: halt,
            seen: stage => { if (stage != where) ledger.Settle(); where = stage; request.Progress?.Doing(stage, null); progress?.Invoke(StageLine(stage, answers, request.Progress)); });
        // what the wait for a model is, as it goes: said beside where the pass is
        model.Progress = request.Progress;
        model.Heard = text => { request.Progress?.Doing(where, text); progress?.Invoke(StageLine(where, answers, request.Progress) + " · " + text); };
        answers = ColdChainAnswers.Asked(model.Askers(ledger, pass, guard), askFamilies: true, mainPass: true, tokensFound: tokens => model.Tokens = tokens, syntaxFound: syntax => model.TermSyntax = syntax, progress: request.Progress);
        using var lowered = PassGuard.Lowered(out _);
        var phases = new PhaseWriter(request.Folder, operation, kind => request.ChoiceOf(kind).Choice is { } chosen ? $"{chosen.Model}/{chosen.Effort ?? "recommended"}" : "none");
        // the clock of the pass: its start kept across pauses, this run's start now, the time added when it ends however it ends
        request.Progress?.Clock(PassTimes.Begin(request.Folder, DateTimeOffset.Now));

        try
        {
            // the window the server gives the families' model is read when the first question is cut (a resumed pass keeps the one it was cut for)
            calibration.ReadContext = model.ReadContext;
            var input = new ColdChainInput(request.GamePath, new PrototypeRecord(request.Folder), request.GameName, request.SteamId, request.Source, request.Target,
                                           Guid.NewGuid().ToString(), Guard: guard, Answers: answers, Calibration: calibration, Phases: phases, StopAfter: request.Through, Progress: request.Progress, Mine: request.Mine,
                                           EarlierFamilies: KeptFamilies.Read(request.Folder, model.ModelOf("hypotheses"), request.Source),
                                           FamiliesFound: families => KeptFamilies.Write(request.Folder, model.ModelOf("hypotheses"), request.Source, families));
            var result = ColdChain.Run(input);
            Directory.CreateDirectory(request.Folder);
            SmartGameState.WriteReading(request.Folder, result.Steps, DateTimeOffset.Now);
            // a file with no line is not written: it would stand in the place of the last good one, and offer to be applied
            if (result.NothingKept is { } nothing)
            {
                PassJournal.Ended($"pass {pass} ended with no file", nothing);
                return new SmartPassOutcome(result, nothing, false, answers.Counts(), null);
            }
            string written = Path.Combine(request.Folder, request.TranslationFile);
            File.WriteAllText(written, result.File.Json);
            // a pass that went to the end over questions without an answer says so: the file is what was answered, and what is missing is named
            if (Gaps(phases, request) is { } gaps)
            {
                PassJournal.Ended($"pass {pass} went to the end with gaps", gaps);
                return new SmartPassOutcome(result, gaps, true, answers.Counts(), written);
            }

            return new SmartPassOutcome(result, null, false, answers.Counts(), written);
        }
        catch (PhaseReachedStop reached)
        {
            // a phase run alone: its record and its result are written, the file of the whole pass is not
            if (Gaps(phases, request) is { } gaps)
            {
                PassJournal.Ended($"pass {pass} ended {operation.Of(reached.Phase)!.Label} with gaps", gaps);
                return new SmartPassOutcome(null, gaps, true, answers.Counts(), null);
            }

            return new SmartPassOutcome(null, null, false, answers.Counts(), null, reached.Phase);
        }
        catch (PassRefused ex)
        {
            // already in the journal, with the server's words, where it was made (PassModel.Refusal): this line only says where the pass was
            PassJournal.Ended($"pass {pass} stopped at step {ex.Step}, stage \"{where}\"", "see the SmartPass.Stopped line above");
            phases.Failed(ex.Message);
            return new SmartPassOutcome(null, ex.Message, true, answers.Counts(), null);
        }
        catch (PassPausedForGame paused)
        {
            // the pass gives the server back: the model it loaded goes, so the game can load its own at once; what was answered is kept
            PassJournal.Ended($"pass {pass} paused, a game is running ({paused.Game})", $"stage \"{where}\"");
            model.UnloadOwn();
            return new SmartPassOutcome(null, paused.Message, true, answers.Counts(), null, PausedForGame: paused.Game);
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested && request.GameStop.IsCancellationRequested)
        {
            // a game started while a question was being answered: that question is cut (its connection closed), the model goes, and nothing of it is recorded
            string game = request.GameRunning?.Invoke() ?? "A game";
            PassJournal.Ended($"pass {pass} paused, a game started ({game})", $"stage \"{where}\"");
            model.UnloadOwn();
            return new SmartPassOutcome(null, new PassPausedForGame(game).Message, true, answers.Counts(), null, PausedForGame: game);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            PassJournal.Ended($"pass {pass} stopped by the person", $"stage \"{where}\"");
            model.UnloadOwn();
            return new SmartPassOutcome(null, "Paused. What was answered is kept: Resume goes on where it stopped.", true, answers.Counts(), null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or DirectoryNotFoundException or FileNotFoundException)
        {
            // the boundary of a pass run off the screen's thread: what failed is said to the person and kept in the journal, and the answers already given stay
            Faults.Say("SmartPassRunner.Run", ex, Path.GetFileName(request.GamePath));
            return new SmartPassOutcome(null, ex.Message, false, answers.Counts(), null);
        }
        finally
        {
            // the pass ended, was stopped or failed: what it was answered is asked of the disk now, once
            ledger.Settle();
            PassTimes.End(request.Folder, DateTimeOffset.Now);
        }
    }

    /// <summary>What a pass that ended with questions unanswered says: which phases, how many, what is kept, and what to do. Null when every question was answered.</summary>
    private static string? Gaps(PhaseWriter phases, SmartPassRequest request)
    {
        if (phases.Incomplete.Count == 0) return null;
        var parts = phases.Incomplete.Select(i => $"{SmartOperations.Extraction.Of(i.Phase)!.Label}: the AI server did not answer {Composition.Amount(i.Unanswered, "question", "questions")}").ToList();
        return $"{string.Join("; ", parts)}. What was answered is kept: Ask again asks only those.";
    }

    private static string StageLine(string stage, ColdChainAnswers? answers, PassProgress? shown)
    {
        if (answers is null) return stage;
        int asked = 0, reused = 0;
        foreach (var (_, a, r, _) in answers.Counts()) { asked += a; reused += r; }
        int unanswered = answers.Counts().Sum(c => c.Unanswered);
        shown?.Unanswered(unanswered);
        // what has no answer so far is told while it happens, not at the end
        return $"{stage}: {asked} asked, {reused} already answered" + (unanswered > 0 ? $", {Composition.Amount(unanswered, "question has", "questions have")} no answer so far" : "");
    }
}
