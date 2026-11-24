using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Diagnostics;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// ONE PHASE OF THE CHAIN, as a person runs, redoes and reads it: what the screen calls a step. A phase is one or several registers of the ledger (the questions its models are asked) and one
/// or several kinds of action (the model chosen for each): « Text filter » is the language detection and the selection, « Translation » the translation, the glossary, the lexicon and the
/// line breaks.
/// </summary>
/// <param name="Id">The phase's name in files and calls.</param>
/// <param name="Label">What the person reads.</param>
/// <param name="Steps">The registers of the ledger (<see cref="PassStep.Id"/>) this phase's questions are kept in.</param>
/// <param name="Kinds">The kinds of action (<see cref="Model.SmartKinds"/>) whose models this phase asks.</param>
/// <param name="RepassesIn">A phase that asks texts again (a check) keeps those questions in ANOTHER phase's register (`LineQuestion.RepassKey`): that register, or null. What « Ask again »
/// forgets is read from it (<see cref="SmartGameState.ForgetLeft"/>), never from a phase's name.</param>
public sealed record PassPhase(string Id, string Label, IReadOnlyList<string> Steps, IReadOnlyList<string> Kinds, string? RepassesIn = null)
{
    /// <summary>Whether this phase puts questions to a model at all. A phase that does not (reading a file, finding links) is said so where it is shown, and asks nothing of Smart defaults.</summary>
    public bool AsksAModel => Kinds.Count > 0;
}

/// <summary>
/// ONE OPERATION OF SMART, as the card, the phase records and the ledger know it: its phases in the order they run, the registers of the ledger they hold, the words a person reads for each,
/// and the folder its answers are kept in (a subfolder of the game's pass folder, or the folder itself). The extraction is the first one; nothing that draws or keeps a pass names its phases
/// but through the operation it is given.
/// </summary>
public sealed class SmartOperation
{
    /// <param name="subfolder">Where this operation keeps its answers, below the game's pass folder; null: the pass folder itself (the extraction, whose files are where they have always been).</param>
    /// <param name="startPhase">The phase from which the way the pass was started matters (<see cref="PhaseState.OtherStart"/>), or null when the way it starts changes nothing of it.</param>
    public SmartOperation(string id, IReadOnlyList<PassPhase> phases, string? subfolder, string? startPhase,
                          Func<string, string> titleOf, Func<string, int, string> leftWords, Func<string, string> leftEffect, Func<string, int, string> countWords)
    {
        Id = id; Phases = phases; Subfolder = subfolder; StartPhase = startPhase;
        TitleOf = titleOf; LeftWords = leftWords; LeftEffect = leftEffect; CountWords = countWords;
    }

    public string Id { get; }

    /// <summary>The phases, in the order the operation runs them: the one list.</summary>
    public IReadOnlyList<PassPhase> Phases { get; }

    public string? Subfolder { get; }

    public string? StartPhase { get; }

    /// <summary>The short sentence an interface shows for what a phase does.</summary>
    public Func<string, string> TitleOf { get; }

    /// <summary>What a phase left that the model could not answer, said on its « Finished » line.</summary>
    public Func<string, int, string> LeftWords { get; }

    /// <summary>What that changes in the game, in one sentence.</summary>
    public Func<string, string> LeftEffect { get; }

    /// <summary>What a phase's figure counts, as its row says it.</summary>
    public Func<string, int, string> CountWords { get; }

    /// <summary>The registers of the ledger this operation asks, in the order of its phases.</summary>
    public IReadOnlyList<string> Steps => Phases.SelectMany(p => p.Steps).ToList();

    public PassPhase Last => Phases[^1];

    public PassPhase? Of(string id) => Phases.FirstOrDefault(p => p.Id == id);

    /// <summary>The phase whose register holds this step's answers.</summary>
    public PassPhase OfStep(string step) => Phases.First(p => p.Steps.Contains(step));

    public int IndexOf(string id) => Phases.ToList().FindIndex(p => p.Id == id);

    /// <summary>The folder this operation keeps its answers and its file in, given the game's pass folder.</summary>
    public string FolderIn(string gamePassFolder) => Subfolder is null ? gamePassFolder : Path.Combine(gamePassFolder, Subfolder);
}

/// <summary>The operations of Smart, the one list.</summary>
public static class SmartOperations
{
    public static readonly SmartOperation Extraction = new("extraction", PassPhases.All, null, "translation", PassPhases.TitleOf, PassPhases.LeftWords, PassPhases.LeftEffect, PassPhases.CountWords);

    /// <summary>The optimization of a translation a game already has (a file of the format 1 or 2): its answers live in the `optimization` folder below the game's pass folder.</summary>
    public static readonly SmartOperation Optimization = new("optimization", OptimizationPhases.All, "optimization", null,
        OptimizationPhases.TitleOf, OptimizationPhases.LeftWords, OptimizationPhases.LeftEffect, OptimizationPhases.CountWords);

    public static readonly IReadOnlyList<SmartOperation> All = new[] { Extraction, Optimization };
}

/// <summary>The phases of the extraction, in the order the chain runs them, and the words a person reads for each. Read through <see cref="SmartOperations.Extraction"/> only.</summary>
public static class PassPhases
{
    internal static readonly IReadOnlyList<PassPhase> All = new[]
    {
        new PassPhase("families", "Text files", new[] { "hypotheses", "hypotheses-merge", "hypotheses-code" }, new[] { "hypotheses" }),
        new PassPhase("filter", "Text filter", new[] { "routing", "selection" }, new[] { "routing", "selection" }),
        new PassPhase("formatting", "Text formatting", new[] { "shaping", "shaping-transforms" }, new[] { "shaping" }),
        new PassPhase("placeholders", "Placeholders", new[] { "holes" }, new[] { "holes" }),
        // the line breaks are asked in the translation's pass, with the model of the shaping kind
        new PassPhase("translation", "Translation", new[] { "translation", "glossary", "wrap" }, new[] { "translation", "glossary", "shaping" }),
        // 🔴 what checks the texts once translated (capitals, the words of the game, names, final marks…), a step of its own (user, 2026-11-22: the translation went on long after its 100 %).
        // Its questions of a text asked again are kept in the translation's register (`LineQuestion.RepassKey`); the lexicon and the glued names in their own
        new PassPhase("check", "Translation check", new[] { "lexicon", "wholes" }, new[] { "translation", "glossary" }, RepassesIn: "translation"),
    };

    /// <summary>The short sentence an interface shows for what a step does: what it finds, not the name of the kind of action.</summary>
    internal static string TitleOf(string phaseId) => phaseId switch
    {
        "families" => "Find the files that hold text",
        "filter" => "Keep the texts in the game's language",
        "formatting" => "Find what the player really sees",
        "placeholders" => "Find the numbers and names inside texts",
        "translation" => "Translate the texts",
        "check" => "Check the translation",
        _ => phaseId,
    };

    /// <summary>What a step left that the model could not answer, said on its « Finished » line: « 2 texts not translated ».</summary>
    internal static string LeftWords(string phaseId, int count) => phaseId switch
    {
        "translation" => Composition.Amount(count, "text", "texts") + " not translated",
        "check" => Composition.Amount(count, "check", "checks") + " the model could not answer",
        "placeholders" => Composition.Amount(count, "group", "groups") + " without placeholders",
        "filter" => Composition.Amount(count, "place", "places") + " the model could not judge",
        "formatting" => Composition.Amount(count, "place", "places") + " without a shown form",
        _ => Composition.Amount(count, "question", "questions") + " the model could not answer",
    };

    /// <summary>What it changes in the game, in one sentence.</summary>
    internal static string LeftEffect(string phaseId) => phaseId switch
    {
        "translation" => "They stay untranslated in the game.",
        "check" => "Those texts keep the translation of step 5.",
        "placeholders" => "Their numbers were translated as written.",
        "filter" => "Those places were set aside: their texts are not translated.",
        "formatting" => "Those places are translated as they are stored.",
        _ => "Those files were counted as holding no text.",
    };

    /// <summary>Whether a row of the Text filter's result is something the step LEFT OUT (not in the game's language, a copy, no answer): what a person looks at to judge it.</summary>
    public static bool LeftOut(IReadOnlyList<string> row) =>
        row.Count > 1 && !(row[1] is "kept" or "mixed" || row[1].EndsWith(": kept", StringComparison.Ordinal) || row[1].EndsWith(": mixed", StringComparison.Ordinal));

    /// <summary>What a phase's figure counts, as the row says it: « 168 families », « 104 places kept », « 2,365 lines ».</summary>
    internal static string CountWords(string id, int count) => id switch
    {
        "families" => Composition.Amount(count, "family", "families"),
        "filter" => Composition.Amount(count, "place kept", "places kept"),
        "formatting" => Composition.Amount(count, "unit", "units"),
        "placeholders" => Composition.Amount(count, "number found", "numbers found"),
        _ => Composition.Amount(count, "line", "lines"),
    };
}

/// <summary>What a phase gives a person to read: columns and rows, as plain words.</summary>
public sealed record PhaseResult(IReadOnlyList<string> Columns, IReadOnlyList<IReadOnlyList<string>> Rows);

/// <summary>What a phase reports when the chain reaches its end.</summary>
/// <param name="Taken">What the phase was given (the fingerprint of the previous phase's result).</param>
/// <param name="Given">What it gives the next one (the fingerprint of its own result).</param>
/// <param name="Count">The figure the row of the phase shows: families, places kept, units, units with a number, lines.</param>
/// <param name="Unanswered">The questions of the phase the SERVER gave no answer to: a phase is done only when this is zero.</param>
/// <param name="Left">Every question the phase left without an answer, the model's (final: the phase is done with them said) and the server's.</param>
public sealed record PhaseReport(string Id, string Taken, string Given, int Count, string Summary, PhaseResult? Result, int Unanswered = 0, IReadOnlyList<LeftQuestion>? Left = null);

/// <summary>Told when the chain reaches the end of a phase, and what the reading of the game's files was.</summary>
public interface IPhaseSink
{
    void Reached(PhaseReport report);

    /// <summary>The game's files were read: how long it took, how many sources, and the things it could not read, each with its reason.</summary>
    void Read(TimeSpan took, int sources, IReadOnlyList<string> notRead);
}

/// <summary>What the last reading of the game's files was: measured, never estimated.</summary>
public sealed record ReadingFacts(DateTimeOffset At, double Seconds, int Sources, IReadOnlyList<string> NotRead)
{
    /// <summary>The things not read, grouped by their reason: « its script reference is empty (a missing script) ×10 ».</summary>
    public IReadOnlyList<string> NotReadReasons => NotRead
        .GroupBy(n => { int at = n.LastIndexOf("): ", StringComparison.Ordinal); return at >= 0 ? n.Substring(at + 3) : n; }, StringComparer.Ordinal)
        .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
        .Select(g => g.Count() > 1 ? $"{g.Key} ×{g.Count():N0}" : g.Key).ToList();
}

/// <summary>The chain was asked to stop at the end of a phase and has: not a failure, the way a phase is run alone.</summary>
public sealed class PhaseReachedStop : Exception
{
    public PhaseReachedStop(string phase, IReadOnlyList<string> steps) : base("the chain stopped at the end of " + phase) { Phase = phase; Steps = steps; }

    public string Phase { get; }

    /// <summary>The lines the chain had written when it stopped.</summary>
    public IReadOnlyList<string> Steps { get; }
}

/// <summary>A fingerprint of what a phase took or gave: equal when it is the same, whatever the order it was computed in.</summary>
public static class Fingerprint
{
    public static string Of(IEnumerable<string> parts)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var part in parts)
        {
            hash.AppendData(Encoding.UTF8.GetBytes(part));
            hash.AppendData(new byte[] { 0x0A });
        }

        return UnityGameTranslator.Common.Ascii.Lower(Convert.ToHexString(hash.GetHashAndReset()).Substring(0, 16));
    }
}

/// <summary>What a phase left, kept beside the answers: when, with which models, what it took and gave, what it said, or how it failed.</summary>
/// <param name="Models">The model and level asked for each of its kinds, as « kind=model/level ».</param>
/// <param name="Failure">What stopped its last run, or null: a phase that failed keeps the result of the run before.</param>
/// <param name="Left">What the phase left without an answer in its last run (<see cref="LeftQuestion"/>): said on its line; absent in a record written before it was kept.</param>
public sealed record PhaseRecord(string Id, DateTimeOffset At, string Taken, string Given, int Count, string Summary, IReadOnlyList<string> Models, string? Failure = null, DateTimeOffset? FailedAt = null,
                                 IReadOnlyList<LeftQuestion>? Left = null);

/// <summary>The records of a game's phases (`phases.json`) and the results they gave (`&lt;phase&gt;.result.json`).</summary>
public static class PhaseStore
{
    private const string RecordsFile = "phases.json";

    private const string FactsFile = "reading-facts.json";

    public static void WriteFacts(string folder, ReadingFacts facts)
    {
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, FactsFile), temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(facts));
        File.Move(temp, path, overwrite: true);
    }

    public static ReadingFacts? ReadFacts(string folder)
    {
        string path = Path.Combine(folder, FactsFile);
        if (!File.Exists(path)) return null;
        try { return JsonSerializer.Deserialize<ReadingFacts>(File.ReadAllBytes(path)); }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Faults.Say("PhaseStore.ReadFacts", ex, Path.GetFileName(folder));
            return null;
        }
    }

    public static string ResultFile(string folder, string phase) => Path.Combine(folder, phase + ".result.json");

    public static IReadOnlyDictionary<string, PhaseRecord> Read(string folder)
    {
        string path = Path.Combine(folder, RecordsFile);
        var found = new Dictionary<string, PhaseRecord>(StringComparer.Ordinal);
        if (!File.Exists(path)) return found;
        try
        {
            var list = JsonSerializer.Deserialize<List<PhaseRecord>>(File.ReadAllBytes(path)) ?? new List<PhaseRecord>();
            foreach (var r in list) found[r.Id] = r;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // records that cannot be read are no records: the phases read as not run, and the next run writes them again
            Faults.Say("PhaseStore.Read", ex, Path.GetFileName(folder));
        }

        return found;
    }

    public static void Write(string folder, SmartOperation operation, IEnumerable<PhaseRecord> records)
    {
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, RecordsFile), temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(records.OrderBy(r => operation.IndexOf(r.Id)).ToList(), new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Makes a phase read as NOT RUN again — its record and its result gone — and keeps every answer: the next run asks only what the ledger does not hold.</summary>
    public static void Forget(string folder, SmartOperation operation, string phase)
    {
        var records = Read(folder);
        if (records.ContainsKey(phase)) Write(folder, operation, records.Values.Where(r => r.Id != phase));
        string result = ResultFile(folder, phase);
        if (File.Exists(result)) File.Delete(result);
    }

    public static void WriteResult(string folder, string phase, PhaseResult result)
    {
        Directory.CreateDirectory(folder);
        string path = ResultFile(folder, phase), temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(result));
        File.Move(temp, path, overwrite: true);
    }

    public static PhaseResult? ReadResult(string folder, string phase)
    {
        string path = ResultFile(folder, phase);
        if (!File.Exists(path)) return null;
        try { return JsonSerializer.Deserialize<PhaseResult>(File.ReadAllBytes(path)); }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Faults.Say("PhaseStore.ReadResult", ex, phase);
            return null;
        }
    }

    /// <summary>Removes every record and every result: what depends on the answers goes with them.</summary>
    public static void DeleteAll(string folder, SmartOperation operation)
    {
        string records = Path.Combine(folder, RecordsFile);
        if (File.Exists(records)) File.Delete(records);
        // the facts of the reading are no answer: they stay
        foreach (var phase in operation.Phases)
            if (File.Exists(ResultFile(folder, phase.Id))) File.Delete(ResultFile(folder, phase.Id));
    }
}

/// <summary>
/// Keeps what each phase leaves, as the chain reaches it: its record (when, with which models, what it took and gave, what it found) and the result a person can read. A phase that has not been
/// reached in this run keeps the record of the run before; one that stops the run on a fact is marked failed, and keeps its last good result.
/// </summary>
public sealed class PhaseWriter : IPhaseSink
{
    private readonly string _folder;
    private readonly SmartOperation _operation;
    private readonly Func<string, string> _modelOf;
    private int _reached;
    private readonly List<(string Phase, int Unanswered)> _incomplete = new();

    /// <summary>The phases that ended in this run with questions that have no answer, each with how many: they are not done, and the pass went on over them as the prototype did.</summary>
    public IReadOnlyList<(string Phase, int Unanswered)> Incomplete => _incomplete;

    /// <param name="modelOf">What is asked for a kind of action now, as « model/level »: written with the phase, so a person can tell which model gave a result.</param>
    public PhaseWriter(string folder, SmartOperation operation, Func<string, string> modelOf) { _folder = folder; _operation = operation; _modelOf = modelOf; }

    public void Read(TimeSpan took, int sources, IReadOnlyList<string> notRead) =>
        PhaseStore.WriteFacts(_folder, new ReadingFacts(DateTimeOffset.Now, Math.Round(took.TotalSeconds, 1), sources, notRead));

    public void Reached(PhaseReport report)
    {
        var phase = _operation.Of(report.Id)!;
        var records = PhaseStore.Read(_folder).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        var models = phase.Kinds.Select(k => $"{k}={_modelOf(k)}").ToList();
        // 🔴 a phase with questions that have no answer is not done: it keeps its last good result and says what is missing. The pass goes on to the next phase (the prototype did: a window it could
        // not read left its families out and the steps after it ran), and the end of the pass says what is missing
        if (report.Unanswered > 0)
        {
            string fact = $"The AI server did not answer {Composition.Amount(report.Unanswered, "question", "questions")}.";
            records[report.Id] = records.TryGetValue(report.Id, out var last)
                ? last with { Failure = fact, FailedAt = DateTimeOffset.Now, Left = report.Left }
                : new PhaseRecord(report.Id, DateTimeOffset.MinValue, "", "", 0, "", models, fact, DateTimeOffset.Now, report.Left);
            PhaseStore.Write(_folder, _operation, records.Values);
            _reached++;
            _incomplete.Add((report.Id, report.Unanswered));
            return;
        }

        // the date is the date of what was given: a phase replayed from the answers, with the same models and the same result, is not made again
        var at = records.TryGetValue(report.Id, out var before) && before.Taken == report.Taken && before.Given == report.Given && before.Models.SequenceEqual(models) ? before.At : DateTimeOffset.Now;
        records[report.Id] = new PhaseRecord(report.Id, at, report.Taken, report.Given, report.Count, report.Summary, models, Left: report.Left is { Count: > 0 } left ? left : null);
        PhaseStore.Write(_folder, _operation, records.Values);
        if (report.Result is { } result) PhaseStore.WriteResult(_folder, report.Id, result);
        _reached++;
    }

    /// <summary>A run that stopped on a fact: the phase it was in, the first one the chain had not reached, says so, and keeps the result of the run before.</summary>
    public void Failed(string fact)
    {
        if (_reached >= _operation.Phases.Count) return;
        var phase = _operation.Phases[_reached];
        var records = PhaseStore.Read(_folder).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        var models = phase.Kinds.Select(k => $"{k}={_modelOf(k)}").ToList();
        records[phase.Id] = records.TryGetValue(phase.Id, out var last)
            ? last with { Failure = fact, FailedAt = DateTimeOffset.Now }
            : new PhaseRecord(phase.Id, DateTimeOffset.MinValue, "", "", 0, "", models, fact, DateTimeOffset.Now);
        PhaseStore.Write(_folder, _operation, records.Values);
    }
}

/// <summary>Where a phase stands: from the records alone, nothing recomputed.</summary>
/// <summary>`OtherStart`: the step ran to its end, but for another way of starting than the one chosen now (the lines a person stands behind were given to it, or were not): it is made again, and says so.</summary>
public enum PhaseState { NotRun, Done, OutOfDate, Failed, OtherStart }

/// <param name="WhyNotNow">Why the phase cannot be run now (the one before it is not done, or is out of date), or null.</param>
public sealed record PhaseStatus(PassPhase Phase, PhaseState State, PhaseRecord? Record, string? WhyNotNow);

/// <summary>
/// WHERE EACH PHASE STANDS. A phase is DONE when its last run reached its end, OUT OF DATE when the phase before it was run again after it (what it was given is no longer what the one before
/// gives: an equality of fingerprints, never an estimate), FAILED when its last run stopped on a fact. A phase is run only when the one before it is done.
/// </summary>
public static class PhaseStates
{
    /// <param name="chosen">The way the pass is to start NOW (null when the game has no translation to start from): a translation step made for another one is not finished.</param>
    public static IReadOnlyList<PhaseStatus> Of(SmartOperation operation, string folder, Install.SmartStart? chosen = null)
    {
        var records = PhaseStore.Read(folder);
        var statuses = new List<PhaseStatus>();
        PhaseStatus? before = null;
        int startAt = operation.StartPhase is { } startPhase ? operation.IndexOf(startPhase) : -1;
        foreach (var phase in operation.Phases)
        {
            records.TryGetValue(phase.Id, out var record);
            var state = record is null ? PhaseState.NotRun
                : record.Failure is not null && record.FailedAt > record.At ? PhaseState.Failed
                : before is { Record: { } previous } && previous.Given != record.Taken ? PhaseState.OutOfDate
                : before is not null && before.Record is null ? PhaseState.OutOfDate
                : PhaseState.Done;
            // the translation and what checks it are made from the start chosen: both are made again for another
            if (state == PhaseState.Done && chosen is { } start && startAt >= 0 && operation.IndexOf(phase.Id) >= startAt && Install.SmartStarts.Recorded(folder) != start) state = PhaseState.OtherStart;
            string? why = before is null ? null
                : before.State == PhaseState.Done ? null
                : before.State == PhaseState.OutOfDate ? $"{before.Phase.Label} is out of date. Run it again first."
                : $"Run {before.Phase.Label} first.";
            var status = new PhaseStatus(phase, state, record, why);
            statuses.Add(status);
            before = status;
        }

        return statuses;
    }
}
