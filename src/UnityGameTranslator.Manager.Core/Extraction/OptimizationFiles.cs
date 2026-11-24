using System.Text.Json;
using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Diagnostics;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// WHAT AN OPTIMIZATION KEEPS IN ITS FOLDER (the `optimization` folder below a game's pass folder, <see cref="SmartOperation.FolderIn"/>), besides the answers and the phase records every operation keeps: the file it leaves,
/// the lines that file takes out of the game's, the list « To review », and the option it was started with. Nothing here is written into the game: the one act that does is Apply.
/// </summary>
public static class OptimizationFiles
{
    /// <summary>The file the pass leaves (the same name the extraction's file has, in its own folder).</summary>
    public const string PassFile = "translation.json";

    private const string RetiredFile = "retired.json", ToReviewFile = "to-review.json", OptionsFile = "options.json", HarmonizedFile = "harmonized.json";

    public static string PassPath(string folder) => Path.Combine(folder, PassFile);

    /// <summary>The keys of the machine's lines a template reproduces word for word: they leave the game's file at Apply, and no other line may.</summary>
    public static void WriteRetired(string folder, IReadOnlyList<string> keys) => WriteJson(Path.Combine(folder, RetiredFile), keys);

    public static IReadOnlyList<string> ReadRetired(string folder) => ReadJson<List<string>>(Path.Combine(folder, RetiredFile)) ?? new List<string>();

    /// <summary>The validated lines (H, V) the pass brings in line with the rest of a person's work, each with the words it read (analyse/smart-optimisation-conception.md §18): what Apply checks before rewriting or retiring one.</summary>
    public static void WriteHarmonized(string folder, IReadOnlyDictionary<string, string> lines) => WriteJson(Path.Combine(folder, HarmonizedFile), lines);

    public static IReadOnlyDictionary<string, string> ReadHarmonized(string folder) => ReadJson<Dictionary<string, string>>(Path.Combine(folder, HarmonizedFile)) ?? new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>What the pass would have changed in a line a person stands behind, and did not (<see cref="ToReadLine"/>): kept to be shown under « To review ».</summary>
    public static void WriteToReview(string folder, IReadOnlyList<ToReadLine> list) => WriteJson(Path.Combine(folder, ToReviewFile), list);

    public static IReadOnlyList<ToReadLine> ReadToReview(string folder) => ReadJson<List<ToReadLine>>(Path.Combine(folder, ToReviewFile)) ?? new List<ToReadLine>();

    /// <summary>The option the pass was started with, recorded at the start (the way <see cref="Install.SmartStarts.Remember"/> records the start of the extraction): the pass is what it was started as.</summary>
    public sealed record Options(bool TranslateCaptured);

    public static Options RecordedOptions(string folder) => ReadJson<Options>(Path.Combine(folder, OptionsFile)) ?? new Options(false);

    /// <summary>
    /// A pass is STARTED with its option: kept with it, and when it differs from the one the pass of this folder was started with, the phase that depended on it is made again — the captured keys' record and what follows
    /// go out of date, every answer the ledger holds stays. True when something was undone.
    /// </summary>
    public static bool Begin(string folder, Options options)
    {
        bool changed = RecordedOptions(folder) != options && PhaseStore.Read(folder).ContainsKey(OptimizationPhases.Captured);
        if (changed)
        {
            PhaseStore.Forget(folder, SmartOperations.Optimization, OptimizationPhases.Captured);
            string made = PassPath(folder);
            if (File.Exists(made)) File.Delete(made);
        }

        Directory.CreateDirectory(folder);
        WriteJson(Path.Combine(folder, OptionsFile), options);
        return changed;
    }

    private static void WriteJson<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(value));
        File.Move(temp, path, overwrite: true);
    }

    private static T? ReadJson<T>(string path) where T : class
    {
        if (!File.Exists(path)) return null;
        try { return JsonSerializer.Deserialize<T>(File.ReadAllBytes(path)); }
        catch (Exception ex) when (Reading.Failed(ex) || ex is JsonException)
        {
            // a file that cannot be read is no record: the list reads as empty and the next run writes it again
            Faults.Say("OptimizationFiles.Read", ex, Path.GetFileName(path));
            return null;
        }
    }
}
