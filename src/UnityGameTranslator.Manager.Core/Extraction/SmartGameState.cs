using System.Text.Json;
using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Diagnostics;
using UnityGameTranslator.Manager.Core.Model;
using UnityGameTranslator.Manager.Core.Platform;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>What the answers kept for one step say: how many, how big, and the pass they come from.</summary>
/// <param name="Step">The step's name in the ledger — the id of its <see cref="SmartKind"/>.</param>
/// <param name="Answers">The answers kept, every model and every pass counted: what « delete » would remove.</param>
/// <param name="Unreadable">Lines of the step's file that could not be read, each named — never dropped.</param>
public sealed record SmartStepState(string Step, string Kind, string Label, int Answers, int Questions, long Bytes, int LastPass, IReadOnlyList<string> Unreadable, string? Found);

/// <summary>
/// What is kept, seen from the models chosen NOW: the answers a pass with them can use (same model, same level, same instruction), and those of other models, kept and not used.
/// Counted by question, so a question asked twice counts once. « Can use » is as far as the ledger can say: a question that a step puts again is the same only if what came before it is.
/// </summary>
public sealed record SmartReuse(int Usable, int Other)
{
    /// <summary>What a pass with the models chosen now takes up, in the words of the button: how many kept answers it can use, and that the others stay kept.</summary>
    public string Line
    {
        get
        {
            string usable = Composition.Amount(Usable, "answer", "answers"), others = $" Other models: {Other:N0} kept, not used.";
            if (Usable == 0) return "No kept answer is for these models: every question is asked again." + (Other > 0 ? others : "");
            return $"{usable} kept for these models can be reused." + (Other > 0 ? others : "");
        }
    }
}

/// <summary>The last time the game's files were read: when, and what each step of the chain said (<see cref="ColdChainResult.Steps"/>).</summary>
public sealed record SmartReading(DateTimeOffset At, IReadOnlyList<string> Lines);

/// <summary>
/// WHERE A GAME STANDS in the cold chain, read from what is kept for it: the answers of each step and the last reading of its files.
/// Nothing here is a setting, and nothing is recomputed: the state is what the folder holds.
///
/// ⚠ The folder is the Manager's own, per game — never the game's, never beside the published translation: it holds text of the game and
/// the raw answers of a model (<see cref="Folder"/>).
/// </summary>
public sealed class SmartGameState
{
    private const string ReadingFile = "reading.json";

    public SmartGameState(string folder, IReadOnlyList<SmartStepState> steps, SmartReading? reading)
    {
        FolderPath = folder;
        Steps = steps;
        LastReading = reading;
    }

    public string FolderPath { get; }

    /// <summary>The steps that ask a model, in the order of the chain, with what is kept for each (zero when nothing).</summary>
    public IReadOnlyList<SmartStepState> Steps { get; }

    /// <summary>The last time the game's files were read, or null when they never were.</summary>
    public SmartReading? LastReading { get; }

    public int Answers => Steps.Sum(s => s.Answers);

    public long Bytes => Steps.Sum(s => s.Bytes);

    /// <summary>Whether a pass has begun in this game: some answer is kept, or the files were read.</summary>
    public bool Started => Answers > 0 || LastReading is not null;

    /// <summary>
    /// The folder a game's answers and last reading are kept in, for one operation: the Manager's data folder, a name the game's folder gives and a hash that tells two apart, and the operation's
    /// own subfolder below it when it has one (<see cref="SmartOperation.Subfolder"/>; the extraction's is the game's folder itself).
    /// </summary>
    public static string Folder(IPlatform platform, string gamePath, SmartOperation operation)
    {
        string full = Path.GetFullPath(gamePath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), key = Casing.Lower(full)!;
        string hash = UnityGameTranslator.Common.Ascii.Lower(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key))).Substring(0, 12));
        string name = new string(Path.GetFileName(full)
            .Select(c => UnityGameTranslator.Common.UnicodeCategories.IsLetterOrDigit(c) ? c : '-').ToArray()).Trim('-');
        return operation.FolderIn(Path.Combine(platform.UserDataDirectory, "smart", (name.Length == 0 ? "game" : name) + "-" + hash));
    }

    public static SmartGameState Read(string folder, SmartOperation operation)
    {
        var ledger = new QuestionLedger(folder);
        var reading = ReadingOf(folder);
        var steps = new List<SmartStepState>();
        foreach (var step in operation.Steps)
        {
            var entries = ledger.Read(step, out var unreadable);
            string path = ledger.PathOf(step);
            long bytes = File.Exists(path) ? new FileInfo(path).Length : 0;
            string kind = PassSteps.Of(step)?.Kind ?? step;
            // the chain's lines are named by what they found: the families' line is « families », the others by their kind
            string lineName = kind == "hypotheses" ? "families" : kind;
            string? found = reading?.Lines.FirstOrDefault(l => l.StartsWith(lineName + ":", StringComparison.Ordinal));
            steps.Add(new SmartStepState(step, kind, SmartKinds.Of(kind)?.Label ?? step, entries.Count, entries.Select(e => e.Question).Distinct(StringComparer.Ordinal).Count(), bytes,
                entries.Select(e => e.Pass).DefaultIfEmpty(0).Max(), unreadable, found));
        }

        return new SmartGameState(folder, steps, reading);
    }

    /// <summary>
    /// How much of what is kept the models chosen now can use (<see cref="SmartReuse"/>): by step, the answers kept under the model, the level and the fingerprint of the instruction that
    /// step would ask with now, and the rest. A kind with no model chosen uses nothing.
    /// </summary>
    public static SmartReuse ReuseFor(string folder, SmartOperation operation, PassContext context, Func<string, SmartChoice> choiceOf, IEnumerable<string>? onlySteps = null)
    {
        var ledger = new QuestionLedger(folder);
        int usable = 0, other = 0;
        foreach (var step in onlySteps ?? operation.Steps)
        {
            var spec = PassSteps.Of(step)!;
            var chosen = choiceOf(spec.Kind).Choice;
            string effort = chosen?.Effort ?? "recommended", rule = PassSteps.RuleOf(spec, context);
            var seen = new HashSet<(string, string, string, string)>();
            foreach (var entry in ledger.Read(step, out _))
            {
                if (!seen.Add((entry.Model, entry.Effort, entry.Rule, entry.Question))) continue;
                if (chosen is not null && entry.Model == chosen.Model && entry.Effort == effort && entry.Rule == rule) usable++;
                else other++;
            }
        }

        return new SmartReuse(usable, other);
    }

    /// <summary>How many lines the file a pass left holds, or zero when there is none: what decides whether it is offered at all.</summary>
    public static int TranslationLines(string folder, string file = "translation.json")
    {
        string path = Path.Combine(folder, file);
        if (!File.Exists(path)) return 0;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
            return doc.RootElement.ValueKind == JsonValueKind.Object
                ? doc.RootElement.EnumerateObject().Count(p => TranslationFileLines.IsLine(p.Name, p.Value))
                : 0;
        }
        catch (JsonException ex)
        {
            Faults.Say("SmartGameState.TranslationLines", ex, Path.GetFileName(folder));
            return 0;
        }
    }

    /// <summary>The file a pass left, as rows to read: each text of the game, its translation, and « term » for a term of the glossary.</summary>
    public static PhaseResult? TranslationRows(string folder, string file = "translation.json")
    {
        string path = Path.Combine(folder, file);
        if (!File.Exists(path)) return null;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            var rows = new List<IReadOnlyList<string>>();
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                if (!TranslationFileLines.IsLine(p.Name, p.Value)) continue;
                string text = p.Value.TryGetProperty("v", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
                bool term = p.Value.TryGetProperty("term", out var t) && t.ValueKind == JsonValueKind.True;
                rows.Add(new[] { p.Name, text, term ? "term" : "" });
            }

            return new PhaseResult(new[] { "Text", "Translation", "Kind" }, rows);
        }
        catch (JsonException ex)
        {
            Faults.Say("SmartGameState.TranslationRows", ex, Path.GetFileName(folder));
            return null;
        }
    }

    /// <summary>Keeps what the last reading of the game's files said, to be shown the next time without reading them again.</summary>
    public static void WriteReading(string folder, IReadOnlyList<string> lines, DateTimeOffset at)
    {
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, ReadingFile), temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(new { at, lines }, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, path, overwrite: true);
    }

    private static SmartReading? ReadingOf(string folder)
    {
        string path = Path.Combine(folder, ReadingFile);
        if (!File.Exists(path)) return null;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
            return new SmartReading(doc.RootElement.GetProperty("at").GetDateTimeOffset(),
                doc.RootElement.GetProperty("lines").EnumerateArray().Select(l => l.GetString() ?? "").ToList());
        }
        catch (Exception ex) when (Reading.Failed(ex) || ex is KeyNotFoundException)
        {
            // A reading that cannot be read is no reading: the page says the files were not read, and the next reading writes it again.
            Faults.Say("SmartGameState.ReadingOf", ex, Path.GetFileName(folder));
            return null;
        }
    }

    /// <summary>
    /// Removes every answer kept for the game — the only act that does. What was read of its files stays (it is no answer). Returns how many
    /// answers and how many bytes went, the figures the confirmation named.
    /// </summary>
    public static (int Answers, long Bytes) DeleteAnswers(string folder, SmartOperation operation)
    {
        var state = Read(folder, operation);
        var ledger = new QuestionLedger(folder);
        foreach (var step in operation.Steps)
        {
            if (File.Exists(ledger.PathOf(step))) File.Delete(ledger.PathOf(step));
            // what the model could not answer goes with the answers: asked again from nothing
            if (File.Exists(ledger.PathOf(QuestionLedger.LeftOf(step)))) File.Delete(ledger.PathOf(QuestionLedger.LeftOf(step)));
        }
        string calibration = StoredCalibration.PathIn(folder);
        if (File.Exists(calibration)) File.Delete(calibration);
        KeptFamilies.Delete(folder);
        // the pass begins again from nothing: so does its clock
        PassTimes.Delete(folder);
        // what the phases made of those answers goes with them
        PhaseStore.DeleteAll(folder, operation);
        return (state.Answers, state.Bytes);
    }

    /// <summary>
    /// Removes the answers of ONE phase — the same act as <see cref="DeleteAnswers(string)"/>, bounded: in each register of the phase, the answers of the model, the level and the instruction
    /// chosen now for its kind (the ones a run again would take up). The answers of another model stay kept, the other phases are not touched, and those after become out of date by their
    /// own record. Returns how many questions went.
    /// </summary>
    public static int DeletePhaseAnswers(string folder, PassPhase phase, PassContext context, Func<string, SmartChoice> choiceOf)
    {
        var ledger = new QuestionLedger(folder);
        int gone = 0;
        foreach (var step in phase.Steps)
        {
            var spec = PassSteps.Of(step)!;
            if (choiceOf(spec.Kind).Choice is not { } chosen) continue;
            string effort = chosen.Effort ?? "recommended", rule = PassSteps.RuleOf(spec, context);
            gone += ledger.Remove(step, e => e.Model == chosen.Model && e.Effort == effort && e.Rule == rule);
            ledger.Remove(QuestionLedger.LeftOf(step), e => e.Model == chosen.Model && e.Effort == effort && e.Rule == rule);
        }

        // the families this step found go with its answers: a pass that follows must ask every container again
        if (phase.Id == "families") KeptFamilies.Delete(folder);

        return gone;
    }

    /// <summary>
    /// « Ask again »: forgets, for ONE phase, the questions its models could not answer (<see cref="QuestionLedger.LeftOf"/>), so the next run of the phase asks them again — and only them: every
    /// answer stays. Returns how many questions it forgot.
    /// </summary>
    /// <param name="phases">The phases of the operation the phase belongs to: the registers a check of THAT operation shares with another phase (<see cref="PassPhase.RepassesIn"/>).</param>
    public static int ForgetLeft(string folder, PassPhase phase, IReadOnlyList<PassPhase> phases)
    {
        var ledger = new QuestionLedger(folder);
        // a text asked again by a check is kept in another phase's register: there, the texts asked again are the check's, the others that phase's own
        var shared = new HashSet<string>(phases.Where(p => p.RepassesIn is not null).Select(p => p.RepassesIn!), StringComparer.Ordinal);
        var steps = phase.RepassesIn is { } kept ? phase.Steps.Append(kept) : phase.Steps;
        return steps.Sum(step => ledger.Remove(QuestionLedger.LeftOf(step),
            e => !shared.Contains(step) || LineQuestion.IsRepass(e.Question, out _, out _) == (phase.RepassesIn == step)));
    }
}
