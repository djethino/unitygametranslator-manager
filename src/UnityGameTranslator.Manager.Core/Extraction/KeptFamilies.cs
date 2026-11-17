using System.Text.Json;
using System.Text.Json.Nodes;
using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// THE FAMILIES A PASS FOUND, kept in the game's folder for the next one. A pass that follows another takes them up and asks only the containers they do not name (a script read since,
/// a file the game gained): the prototype's `--reuse`, given by the state of the folder instead of a flag. They are written beside the answers they came from, for the model that gave them
/// and the language they were read for, and they go where those go: Reset of the step, or of the whole game, deletes them.
/// </summary>
public static class KeptFamilies
{
    private const string File_ = "families.kept.json";

    public static string PathIn(string folder) => Path.Combine(folder, File_);

    /// <summary>Writes what a pass found, for <paramref name="model"/> and <paramref name="sourceLanguage"/>.</summary>
    public static void Write(string folder, string model, string sourceLanguage, IReadOnlyList<RecordedFamily> families)
    {
        Directory.CreateDirectory(folder);
        var root = new JsonObject { ["model"] = model, ["source"] = sourceLanguage, ["families"] = new JsonArray(families.Select(One).ToArray()) };
        string path = PathIn(folder), temp = path + ".tmp";
        File.WriteAllText(temp, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>The families kept for this model and this language, or null: there are none, or they were found for another model or another language (their answers are not these).</summary>
    public static IReadOnlyList<RecordedFamily>? Read(string folder, string model, string sourceLanguage)
    {
        string path = PathIn(folder);
        if (!File.Exists(path)) return null;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
            var root = doc.RootElement;
            if (root.GetProperty("model").GetString() != model || root.GetProperty("source").GetString() != sourceLanguage) return null;
            using var array = JsonDocument.Parse(root.GetProperty("families").GetRawText());
            return array.RootElement.EnumerateArray().Select(RecordedFamilies.One).ToList();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or KeyNotFoundException or InvalidOperationException)
        {
            // families that cannot be read are none: the pass asks every container again, as a first pass does
            Faults.Say("KeptFamilies.Read", ex, Path.GetFileName(folder));
            return null;
        }
    }

    public static void Delete(string folder)
    {
        string path = PathIn(folder);
        if (File.Exists(path)) File.Delete(path);
    }

    private static JsonNode One(RecordedFamily f)
    {
        var node = new JsonObject
        {
            ["name"] = f.Name,
            ["members"] = new JsonArray(f.Members.Select(m => (JsonNode?)m).ToArray()),
            ["holds_source_language_player_text"] = f.Holds,
            ["how_it_stores_texts"] = f.How,
            ["where"] = f.Where,
            ["what_tells_it"] = f.WhatTells,
            ["what_would_confirm"] = f.Confirm,
        };
        if (f.Parts is not null) node["parts"] = new JsonArray(f.Parts.Select(One).ToArray());
        if (f.MergedFrom > 0) node["merged_from"] = f.MergedFrom;
        return node;
    }
}
