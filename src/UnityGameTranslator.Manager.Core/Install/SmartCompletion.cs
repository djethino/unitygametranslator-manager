using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Detection;
using UnityGameTranslator.Manager.Core.Diagnostics;
using UnityGameTranslator.Manager.Core.Model;

namespace UnityGameTranslator.Manager.Core.Install;

/// <summary>What completing a translation with a pass makes: the file, what became of each line, and the sentence the screen says before writing — or why nothing can be made.</summary>
public sealed record SmartCompleted(string? Json, CompletionResult? Result, string? Failure, int Retired = 0)
{
    /// <summary>« N new lines · M validated lines kept · K unvalidated lines replaced », plus the lines that received the mark of a term; null when nothing was made.</summary>
    public string? Announcement => Result is null ? null : Completion.Announcement(Result) + (Result.Marked > 0 ? " · " + Composition.Amount(Result.Marked, "line marked as a term", "lines marked as terms") : "")
        + (Retired > 0 ? " · " + Composition.Amount(Retired, "line removed", "lines removed") : "");
}

/// <summary>
/// WHAT A SMART PASS DOES TO A TRANSLATION A PERSON ALREADY MADE: the file of the game, completed by the file of the pass (decided by the user, 2026-11-15 —
/// « ce qui est déjà validé reste, ce qui n'a jamais été validé peut sauter »). The rule is the socle's (<see cref="Completion"/>); this class reads the two files,
/// asks it, and writes what it decided into the person's own file: everything of that file the rule does not touch stays as it is — its metadata (fonts, font rules,
/// image replacements, exclusions, settings, lineage, source), its validated lines and its lines the pass does not have.
///
/// 🔴 A validated line (H with words, V, S) is the SAME JSON node as in the file, not a copy rebuilt from what was read: it cannot change by being read and written.
/// ⚠ The lineage, `_source` and the ancestor are not this class's to touch: completing is a local change, like an edit.
/// ⚠ `_variables` hold numbers the lines cite (`[!STR*N]`): a pass that declares a variable the file declares otherwise is refused, said, never merged by guesswork.
/// </summary>
public static class SmartCompletion
{
    private static readonly JsonSerializerOptions Written = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <param name="mineJson">The file of the game, as it is.</param>
    /// <param name="passJson">The file the pass made.</param>
    /// <param name="fromZero">
    /// « Start from zero: lines only » (decided by the user, 2026-11-15): the lines of the game that file holds go and the pass's come in whole, the mod's own interface lines stay (they are not
    /// lines of the game), and everything that is not a line stays — fonts, font rules, image replacements, exclusions, settings, variables and the translation's identity.
    /// </param>
    /// <param name="retire">
    /// The keys of lines the optimization says a template now reproduces word for word (`retired.json` of its pass): they leave the file. 🔴 ONLY a line nobody stands behind may leave, and it is checked against the file
    /// AS IT IS NOW, not as it was when the pass was made: a line that a person has validated since, a term, anything that is not the machine's, refuses the whole act with the line named — never skipped, never removed.
    /// </param>
    /// <param name="validated">
    /// The validated lines (H, V) the optimization brings in line with the rest of a person's work (user, 2026-11-24, analyse/smart-optimisation-conception.md §18), each
    /// with the words it held when the pass read it: rewritten with the pass's words or retired, they STAY validated. 🔴 Checked against the file AS IT IS NOW: a line
    /// whose words changed since refuses the whole act, named — a person's newer decision is never overwritten by an older reading.
    /// </param>
    public static SmartCompleted Of(string mineJson, string passJson, bool fromZero = false, IReadOnlyCollection<string>? retire = null,
                                    IReadOnlyDictionary<string, string>? validated = null)
    {
        JsonNode? mineNode, passNode;
        try
        {
            mineNode = JsonNode.Parse(mineJson, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            passNode = JsonNode.Parse(passJson, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            Journal.Note("SmartCompletion", "a translation file could not be read as JSON: " + ex.GetType().Name);
            return new SmartCompleted(null, null, "This translation file cannot be read, so nothing was changed.");
        }

        if (mineNode is not JsonObject mine || passNode is not JsonObject pass)
            return new SmartCompleted(null, null, "This translation file cannot be read, so nothing was changed.");

        if (ConflictingVariables(mine, pass) is { } conflict) return new SmartCompleted(null, null, conflict);

        var mineEntries = EntriesOf(mine, out var mineNodes);
        if (fromZero) mineEntries = mineEntries.Where(e => !Merge.IsGameLine(string.IsNullOrEmpty(e.Line.Tag) ? "A" : e.Line.Tag!)).ToList();
        var passEntries = EntriesOf(pass, out var passNodes);
        var termKeys = passEntries.Where(e => e.Line.Term).Select(e => e.Key).ToHashSet(StringComparer.Ordinal);
        bool lists = mine.ContainsKey("_lists") || pass.ContainsKey("_lists");
        // the validated lines the pass may bring in line: only those whose words are still the ones it read
        var heldNow = mineEntries.GroupBy(e => e.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Line, StringComparer.Ordinal);
        if (validated is { Count: > 0 })
            foreach (var (key, seen) in validated)
                if (heldNow.TryGetValue(key, out var now) && !string.Equals(now.Value, seen, StringComparison.Ordinal))
                    return new SmartCompleted(null, null, $"The line \"{key}\" was changed after the optimization read it, so nothing was changed. Run the optimization again.");
        var harmonized = validated is null ? null : new HashSet<string>(validated.Keys, StringComparer.Ordinal);
        var result = Completion.Complete(mineEntries, passEntries, termKeys, lists, harmonized);

        int retired = 0;
        if (retire is { Count: > 0 })
        {
            var held = mineEntries.ToDictionary(e => e.Key, e => e.Line, StringComparer.Ordinal);
            foreach (var key in retire)
            {
                if (!held.TryGetValue(key, out var line)) continue;
                string tag = string.IsNullOrEmpty(line.Tag) ? "A" : line.Tag!;
                // a validated line leaves only when the pass named it among those it brings in line (its words checked above)
                bool namedValidated = harmonized is not null && harmonized.Contains(key) && (tag == "H" || tag == "V");
                if (!Merge.IsGameLine(tag) || (Merge.IsByHand(tag, line.Value ?? "") && !namedValidated) || line.Term)
                    return new SmartCompleted(null, null, $"The line \"{key}\" is no longer one this pass may remove (somebody validated it, or it is a term), so nothing was changed. Run the optimization again.");
            }

            retired = result.Lines.RemoveAll(l => retire.Contains(l.Key) && l.Verdict != CompletionVerdict.New);
            result.Format = TranslationFormat.OfContent(lists, result.Lines.Select(l => l.Line));
        }

        // the file: everything that is not a line stays where and as it is; the lines are written in the order the rule gave
        var completed = new JsonObject();
        foreach (var property in mine)
            if (!TranslationFileLines.IsLine(property.Key, property.Value)) completed[property.Key] = property.Value?.DeepClone();

        foreach (var line in result.Lines)
        {
            JsonNode written = line.Verdict switch
            {
                CompletionVerdict.Replaced => FromPass(passNodes[line.Key], line, mineNodes[line.Key]),
                CompletionVerdict.Harmonized => FromPass(passNodes[line.Key], line, mineNodes[line.Key]),
                CompletionVerdict.New => FromPass(passNodes[line.Key], line, null),
                _ => line.Marked ? Marked(mineNodes[line.Key]) : mineNodes[line.Key].DeepClone(),
            };
            completed[line.Key] = written;
        }

        // what the pass brings that the file does not hold: the lists of the game (a section the most recent extraction owns, never merged line by line) and the variables the file lacks
        if (!mine.ContainsKey("_lists") && pass["_lists"] is { } passLists) completed["_lists"] = passLists.DeepClone();
        if (pass["_variables"] is JsonArray passVariables && passVariables.Count > 0)
        {
            var merged = mine["_variables"] is JsonArray own ? (JsonArray)own.DeepClone() : new JsonArray();
            var known = merged.Select(v => v?["id"]?.ToString()).ToHashSet(StringComparer.Ordinal);
            foreach (var variable in passVariables)
                if (variable is not null && known.Add(variable["id"]?.ToString())) merged.Add(variable.DeepClone());
            completed["_variables"] = merged;
        }

        int before = mine["_local_changes"] is JsonValue count && count.TryGetValue<int>(out var n) ? n : 0;
        completed["_local_changes"] = before + result.LocalChanges + retired;
        completed["_engine_version"] = result.Format;

        string json = FormatGuard.Stamped(completed.ToJsonString(Written));
        return new SmartCompleted(json, result, null, retired);
    }

    /// <summary>
    /// Whether applying the pass the way it was started would change the game's file: false when the game's file ALREADY holds it (a second `Apply` would write the same lines again, take a backup of
    /// them and say it did something). Lines are compared as the JSON nodes the file holds; what is not a line (metadata, the count of unpublished lines) is not what a pass brings.
    /// </summary>
    /// <param name="mineJson">The game's file, or null when it has none (then there is always something to put).</param>
    public static bool WouldChange(string? mineJson, string passJson, SmartStart start, IReadOnlyCollection<string>? retire = null, IReadOnlyDictionary<string, string>? validated = null)
    {
        if (mineJson is null) return true;
        try
        {
            if (JsonNode.Parse(mineJson) is not JsonObject mine || JsonNode.Parse(passJson) is not JsonObject pass) return true;
            // « everything »: the pass's file takes the file's place, so the file must hold exactly the pass's lines
            JsonObject? target = start == SmartStart.ZeroEverything ? pass : (Of(mineJson, passJson, fromZero: start == SmartStart.ZeroLinesOnly, retire: retire, validated: validated) is { Json: { } json } ? JsonNode.Parse(json) as JsonObject : null);
            if (target is null) return true;
            var wanted = LinesOf(target);
            var held = LinesOf(mine);
            return wanted.Count != held.Count || wanted.Any(l => !held.TryGetValue(l.Key, out var node) || !JsonNode.DeepEquals(node, l.Value));
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            Journal.Note("SmartCompletion", "a translation file could not be compared with the pass: " + ex.GetType().Name);
            return true;
        }
    }

    private static Dictionary<string, JsonNode?> LinesOf(JsonObject file) =>
        file.Where(p => TranslationFileLines.IsLine(p.Key, p.Value)).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);

    /// <summary>Why two files cannot be put together: a variable both declare under the same number, differently. Null when they can.</summary>
    private static string? ConflictingVariables(JsonObject mine, JsonObject pass)
    {
        if (mine["_variables"] is not JsonArray own || pass["_variables"] is not JsonArray brought) return null;
        foreach (var variable in brought)
        {
            string? id = variable?["id"]?.ToString();
            var same = own.FirstOrDefault(v => v?["id"]?.ToString() == id);
            if (same is not null && !JsonNode.DeepEquals(same, variable))
                return "This translation and the pass declare a game variable differently (number " + id + "), so nothing was changed. The lines that cite it would read another one.";
        }

        return null;
    }

    private static List<CompletionEntry> EntriesOf(JsonObject file, out Dictionary<string, JsonNode> nodes)
    {
        nodes = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
        var entries = new List<CompletionEntry>();
        using var document = JsonDocument.Parse(file.ToJsonString());
        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (!TranslationFileLines.IsLine(property.Name, property.Value) || nodes.ContainsKey(property.Name)) continue;
            var line = LocalTranslationProbe.LineOf(property.Value);
            int rank = property.Value.ValueKind == JsonValueKind.Object && property.Value.TryGetProperty("i", out var i) && i.TryGetInt32(out var r) && r > 0 ? r : 0;
            entries.Add(new CompletionEntry { Key = property.Name, Line = line, Rank = rank });
            nodes[property.Name] = file[property.Name]!;
        }

        return entries;
    }

    /// <summary>A line of the pass as it comes into the file: its tag A, the rank the rule gave, the mark of a term, and the refusals of links a person made on the line it replaces.</summary>
    private static JsonNode FromPass(JsonNode fromPass, CompletionLine line, JsonNode? replaced)
    {
        var node = fromPass is JsonObject o ? (JsonObject)o.DeepClone() : new JsonObject { ["v"] = fromPass.DeepClone() };
        // the line's tag as the rule gave it: A for a replaced or new line, the person's own for one brought in line (it stays validated)
        node["t"] = string.IsNullOrEmpty(line.Line.Tag) ? "A" : line.Line.Tag;
        if (line.Rank > 0) node["i"] = line.Rank; else node.Remove("i");
        if (line.Line.Term) node["term"] = true;
        if (replaced is JsonObject old && old["unlinked"] is JsonArray refused && refused.Count > 0)
        {
            var union = (JsonArray)refused.DeepClone();
            var known = union.Select(u => u?["to"]?.ToString()).ToHashSet(StringComparer.Ordinal);
            if (node["unlinked"] is JsonArray brought)
                foreach (var entry in brought)
                    if (entry is not null && known.Add(entry["to"]?.ToString())) union.Add(entry.DeepClone());
            node["unlinked"] = union;
        }

        return node;
    }

    /// <summary>A line that stays, with the mark of a term added: its text and its tag are the file's own.</summary>
    private static JsonNode Marked(JsonNode original)
    {
        var node = original is JsonObject o ? (JsonObject)o.DeepClone() : new JsonObject { ["v"] = original.DeepClone(), ["t"] = "A" };
        node["term"] = true;
        return node;
    }
}
