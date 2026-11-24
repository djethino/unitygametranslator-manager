using System.Text.Json;
using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Detection;
using UnityGameTranslator.Manager.Core.Diagnostics;
using UnityGameTranslator.Manager.Core.Install;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>Who the file is for, as it says it: any of it may be missing in a file of the format 1.</summary>
public sealed record OptimizationHeader(string? GameName, string? SteamId, string? SourceLanguage, string? TargetLanguage, string? Uuid);

/// <summary>
/// A TRANSLATION FILE READ AS THE ENTRY OF THE OPTIMIZATION (format 1 or 2): the lines of the game in the file's order with everything each holds (tag, term, forms, use, class, oracle, links, unlinked),
/// the lists and tokens the game's templates read, the variables, the header. What the optimization may touch is decided from this and nothing else: <see cref="Given"/> are the lines a person stands behind
/// (never changed), <see cref="Machine"/> the lines nobody validated (may be rewritten and linked), <see cref="WithoutValue"/> the keys captured with no translation yet.
/// The mod's own interface lines (`M`) are not lines of the game: kept apart, never read as text to optimize.
/// </summary>
public sealed class OptimizationInput
{
    public OptimizationInput(int format, OptimizationHeader header, IReadOnlyList<KeyValuePair<string, TranslationLine>> lines, IReadOnlyList<KeyValuePair<string, TranslationLine>> interfaceLines,
                             IReadOnlyDictionary<string, ColdList> lists, IReadOnlyList<string> tokens, IReadOnlyList<PlayerVariable> variables, IReadOnlyList<string> notes)
    {
        Format = format; Header = header; Lines = lines; InterfaceLines = interfaceLines; Lists = lists; Tokens = tokens; Variables = variables; Notes = notes;
        Given = SmartStarts.GivenOf(lines);
        WithoutValue = lines.Where(p => string.IsNullOrEmpty(p.Value.Value) && !Given.ContainsKey(p.Key)).Select(p => p.Key).ToList();
    }

    /// <summary>The format the file is stamped with (`_engine_version`, 1 when absent).</summary>
    public int Format { get; }

    public OptimizationHeader Header { get; }

    /// <summary>The lines of the game, in the file's order, line ends as LF (<see cref="LocalTranslationProbe.ReadFile(JsonElement)"/>).</summary>
    public IReadOnlyList<KeyValuePair<string, TranslationLine>> Lines { get; }

    /// <summary>The mod's own interface lines (tag `M`): kept as they are, never optimized.</summary>
    public IReadOnlyList<KeyValuePair<string, TranslationLine>> InterfaceLines { get; }

    /// <summary>The game's lists, by name, as `_lists.lists` holds them (a format 1 file has none).</summary>
    public IReadOnlyDictionary<string, ColdList> Lists { get; }

    /// <summary>The game's tokens as a reader takes them (<see cref="GameTokenList.Read"/>).</summary>
    public IReadOnlyList<string> Tokens { get; }

    public IReadOnlyList<PlayerVariable> Variables { get; }

    /// <summary>What was in the file that this reading could not take, each said (a list whose entries are not texts, a variable with no number): never dropped without a word.</summary>
    public IReadOnlyList<string> Notes { get; }

    /// <summary>What a person stands behind (an H with words, a V, an S), by text: never changed.</summary>
    public IReadOnlyDictionary<string, string> Given { get; }

    /// <summary>The keys captured with no translation yet (a line with no words that nobody wrote): translated only when the person asked it.</summary>
    public IReadOnlyList<string> WithoutValue { get; }

    /// <summary>Lines with words that nobody validated (A, no tag): the ones the optimization may rewrite and link.</summary>
    public int Machine => Lines.Count - Given.Count - WithoutValue.Count;

    /// <summary>Whether the file holds a section or a field of the format 2 already: a pass over it is a repass.</summary>
    public bool IsFormatTwo => Format >= 2;
}

/// <summary>What reading a file gave: the entry, or why there is none, said in words a person reads.</summary>
public sealed record OptimizationRead(OptimizationInput? Input, string? Refusal);

/// <summary>
/// READS A TRANSLATION FILE AS THE ENTRY OF THE OPTIMIZATION. One reading of the file (parsed once; the lines through the Manager's one reader of lines, <see cref="LocalTranslationProbe.ReadFile(JsonElement)"/>),
/// the other sections beside it. A file that cannot be read is REFUSED with its reason and journalled, never read as an empty one: an optimization of « nothing » would offer to write a file in its place.
/// </summary>
public static class OptimizationFile
{
    /// <summary>The file at a path (the game's translation).</summary>
    public static OptimizationRead ReadPath(string path)
    {
        try
        {
            return Read(File.ReadAllText(path));
        }
        catch (Exception ex) when (Reading.Failed(ex))
        {
            Faults.Say("OptimizationFile.ReadPath", ex, Path.GetFileName(path));
            return new OptimizationRead(null, "This game's translation file cannot be read, so there is nothing to optimize.");
        }
    }

    public static OptimizationRead Read(string json)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        }
        catch (JsonException ex)
        {
            Journal.Note("OptimizationFile", "a translation file that is not JSON was given to the optimization: " + ex.GetType().Name);
            return new OptimizationRead(null, "This game's translation file is not valid JSON, so there is nothing to optimize.");
        }

        using (document)
        {
            var root = document.RootElement;
            if (LocalTranslationProbe.ReadFile(root) is not { } file)
            {
                Journal.Note("OptimizationFile", "a JSON text that is not a translation file (not an object) was given to the optimization");
                return new OptimizationRead(null, "This game's translation file is not a translation, so there is nothing to optimize.");
            }

            int format = root.TryGetProperty("_engine_version", out var version) && version.ValueKind == JsonValueKind.Number && version.TryGetInt32(out var number) ? TranslationFormat.OfFile(number) : 1;
            if (!TranslationFormat.Reads(TranslationFormat.Current, format))
                return new OptimizationRead(null, $"This translation uses format {format}, newer than this UGT Manager reads. Update UGT Manager.");

            var notes = new List<string>();
            var lines = new List<KeyValuePair<string, TranslationLine>>();
            var interfaceLines = new List<KeyValuePair<string, TranslationLine>>();
            foreach (var pair in file.Lines)
                (Merge.IsGameLine(string.IsNullOrEmpty(pair.Value.Tag) ? "A" : pair.Value.Tag!) ? lines : interfaceLines).Add(pair);

            var header = new OptimizationHeader(
                root.TryGetProperty("_game", out var game) && game.ValueKind == JsonValueKind.Object ? Text(game, "name") : null,
                game.ValueKind == JsonValueKind.Object ? Text(game, "steam_id") : null,
                Text(root, "_source_language"), Text(root, "_target_language"), file.Uuid);

            var lists = new Dictionary<string, ColdList>(StringComparer.Ordinal);
            var tokens = new List<string>();
            if (root.TryGetProperty("_lists", out var section) && section.ValueKind == JsonValueKind.Object)
            {
                if (section.TryGetProperty("lists", out var each) && each.ValueKind == JsonValueKind.Object)
                    foreach (var list in each.EnumerateObject())
                    {
                        if (list.Value.ValueKind != JsonValueKind.Object || !list.Value.TryGetProperty("values", out var values) || values.ValueKind != JsonValueKind.Array
                            || values.EnumerateArray().Any(v => v.ValueKind != JsonValueKind.String))
                        {
                            notes.Add($"the list \"{list.Name}\" does not hold a list of texts: it is left out");
                            continue;
                        }

                        lists[list.Name] = new ColdList(values.EnumerateArray().Select(v => v.GetString()!).ToList(), Text(list.Value, "join"), Text(list.Value, "field"), Text(list.Value, "row"), Text(list.Value, "join_case"));
                    }

                if (section.TryGetProperty("tokens", out var written) && written.ValueKind == JsonValueKind.Array)
                {
                    var asked = written.EnumerateArray().Select(t => t.ValueKind == JsonValueKind.String ? t.GetString() : null).ToList();
                    tokens.AddRange(GameTokenList.Read(asked));
                    if (tokens.Count != asked.Count) notes.Add($"{asked.Count - tokens.Count} of the file's tokens cannot be tokens (empty, repeated, or holding a slot): they are left out");
                }
            }

            var variables = new List<PlayerVariable>();
            if (root.TryGetProperty("_variables", out var declared) && declared.ValueKind == JsonValueKind.Array)
                foreach (var item in declared.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.Number && id.TryGetInt32(out var n)
                        && Text(item, "name") is { } name && Text(item, "class") is { } kind && Text(item, "path") is { } path)
                        variables.Add(new PlayerVariable(n, name, kind, path));
                    else notes.Add("a variable of the file has no number, name, class or path: it is left out");
                }

            foreach (var note in notes) Journal.Note("OptimizationFile", note);
            return new OptimizationRead(new OptimizationInput(format, header, lines, interfaceLines, lists, tokens, variables, notes), null);
        }
    }

    private static string? Text(JsonElement owner, string name) =>
        owner.ValueKind == JsonValueKind.Object && owner.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
