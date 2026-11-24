using System.Text.Json;
using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Diagnostics;
using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.Model;

namespace UnityGameTranslator.Manager.Core.Install;

/// <summary>
/// WHAT A GAME'S TRANSLATION FILE HOLDS, counted from the file: its lines by who stands behind them, and the sections that are not lines
/// (fonts, font rules, image replacements, exclusions, variables, settings) and its identity (the lineage it belongs to).
///
/// Read before a Smart pass is started on a game that already has a translation (the three ways to start name what each one replaces and keeps,
/// <see cref="SmartStart"/>) and before it is written (the announcement counts). 🔴 Counted, never believed: the sentence on the screen is built from
/// THIS file's own figures, and a section the file does not hold is not listed.
/// </summary>
/// <param name="Validated">Lines a person wrote, reviewed or ruled must stay as they are: `H`, `V` and `S`.</param>
/// <param name="Unvalidated">Lines a machine wrote and nobody has validated: `A` — and a bare line, which the format reads as `A`.</param>
/// <param name="Interface">`M`, the mod's own interface lines of an older file: not lines of the game.</param>
/// <param name="HasSettings">The game's settings section (`_settings`) holds something.</param>
/// <param name="HasLink">The file is linked to a translation published on the site: it was taken from one (a fork, `_forked_from`) or sent to one (`_source`).</param>
public sealed record TranslationHeld(
    int Validated, int Unvalidated, int Interface,
    int Fonts, int FontRules, int ImageReplacements, int Exclusions, int Variables, bool HasSettings, bool HasLink)
{
    /// <summary>Lines of the game (what a pass writes): everything but the mod's interface lines.</summary>
    public int GameLines => Validated + Unvalidated;

    /// <summary>The sections that are not lines, as « fonts (3) » — only those the file holds, in a fixed order.</summary>
    public IReadOnlyList<string> Sections()
    {
        var list = new List<string>();
        if (Fonts > 0) list.Add($"fonts ({Fonts})");
        if (FontRules > 0) list.Add($"font rules ({FontRules})");
        if (ImageReplacements > 0) list.Add($"image replacements ({ImageReplacements})");
        if (Exclusions > 0) list.Add($"exclusions ({Exclusions})");
        if (Variables > 0) list.Add($"variables ({Variables})");
        if (HasSettings) list.Add("settings");
        return list;
    }

    /// <summary>The file read as JSON text; null when it is not a translation file (an object).</summary>
    public static TranslationHeld? Of(string json)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        }
        catch (JsonException)
        {
            // a file that is not JSON holds nothing this can count: the caller says « not readable », never zero lines
            Journal.Note("TranslationHeld", "a translation file that is not JSON was asked what it holds: not counted");
            return null;
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            int validated = 0, unvalidated = 0, iface = 0;
            foreach (var property in root.EnumerateObject())
            {
                if (!TranslationFileLines.IsLine(property.Name, property.Value)) continue;
                string tag = property.Value.ValueKind == JsonValueKind.Object && property.Value.TryGetProperty("t", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString()! : "A";
                string? text = property.Value.ValueKind == JsonValueKind.Object && property.Value.TryGetProperty("v", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                if (tag == "M") iface++;
                // 🔴 who stands behind a line is the socle's rule (Merge.IsByHand): an `H` with nothing in it is a text MET in the game and not yet written, so nobody stands behind it
                else if (Merge.IsByHand(tag, text ?? "")) validated++;
                else unvalidated++;   // A, a line with no tag, an empty H, and a tag nobody knows (read as the ordinary case, like the mod does)
            }

            int Count(string name) => root.TryGetProperty(name, out var section)
                ? section.ValueKind switch { JsonValueKind.Array => section.GetArrayLength(), JsonValueKind.Object => section.EnumerateObject().Count(), _ => 0 }
                : 0;

            return new TranslationHeld(validated, unvalidated, iface, Count("_fonts"), Count("_font_overrides"), Count("_image_replacements"), Count("_exclusions"), Count("_variables"),
                Count("_settings") > 0, root.TryGetProperty("_forked_from", out var forked) && forked.ValueKind == JsonValueKind.Object || root.TryGetProperty("_source", out var source) && source.ValueKind == JsonValueKind.Object);
        }
    }
}

/// <summary>The three ways to start a Smart pass on a game that already has a translation, chosen BEFORE the pass is started (decided by the user, 2026-11-15).</summary>
public enum SmartStart
{
    /// <summary>The default and the safe one: nothing is erased; the pass reads the lines a person validated and completes the file.</summary>
    FromTranslation,

    /// <summary>The lines of the game go; fonts, font rules, image replacements, exclusions, variables, settings and the translation's identity stay.</summary>
    ZeroLinesOnly,

    /// <summary>The lines and every section go, and the translation starts a line of its own.</summary>
    ZeroEverything,
}

/// <summary>The words of the three starts, from what the file holds: what is replaced and what is kept, never a sentence that says less than it does.</summary>
public static class SmartStarts
{
    public static string Label(SmartStart start) => start switch
    {
        SmartStart.FromTranslation => "Start from this game's translation",
        SmartStart.ZeroLinesOnly => "Start from zero: lines only",
        _ => "Start from zero: everything",
    };

    /// <summary>What `Apply` will do with the file of the pass, said before it is clicked: by the way the pass was started, and by whether the game has a translation at all.</summary>
    public static string WhatApplyDoes(SmartStart start, bool gameHasLines) =>
        !gameHasLines ? "Apply puts this translation in the game. It is not linked to a published translation."
        : start == SmartStart.FromTranslation ? "Apply completes this game's translation with it. Its validated lines are not changed."
        : start == SmartStart.ZeroLinesOnly ? "Apply replaces the lines of this game's translation with it. What is not a line stays."
        : "Apply replaces this game's translation with it. It becomes a new translation, not linked to a published one.";

    /// <summary>What this start replaces, as one sentence; null when it replaces nothing.</summary>
    /// <param name="passLines">The lines of the pass's file, once there is one: said as what takes their place (« with the pass's 1,021 lines, none validated »), at the moment a person decides.</param>
    public static string? Replaces(SmartStart start, TranslationHeld held, int? passLines = null)
    {
        if (start == SmartStart.FromTranslation) return null;
        var parts = new List<string> { $"the {Composition.Amount(held.GameLines, "line", "lines")} in this game ({held.Validated} validated, {held.Unvalidated} unvalidated)" };
        if (start == SmartStart.ZeroEverything) parts.AddRange(held.Sections());

        // what becomes of the translation itself, said as what it means for the person: it is no longer the one they took or sent
        string with = passLines is { } n ? $" with the pass's {Composition.Amount(n, "line", "lines")}, none validated" : "";
        return "Replaces " + Join(parts) + with + "." + (start == SmartStart.ZeroEverything ? " It becomes a new translation" + (held.HasLink ? ", no longer linked to the published one." : ".") : "");
    }

    /// <summary>What this start keeps beyond the lines it does not touch, as one sentence; null when there is nothing to say.</summary>
    public static string? Keeps(SmartStart start, TranslationHeld held)
    {
        switch (start)
        {
            case SmartStart.FromTranslation:
                return held.GameLines == 0 ? null : $"Keeps all {Composition.Amount(held.GameLines, "line", "lines")}. The {held.Validated} validated ones are never changed; the {held.Unvalidated} unvalidated ones are replaced when the pass writes another text.";
            case SmartStart.ZeroLinesOnly:
                var kept = held.Sections().ToList();
                string? link = held.HasLink ? " It stays linked to the published translation." : null;
                return kept.Count == 0 && link is null ? null : (kept.Count == 0 ? "" : "Keeps " + Join(kept) + ".") + link;
            default:
                return null;
        }
    }

    /// <summary>The translations a person stands behind in their file (an H with words, a V, an S), by text: what a pass is given and never asks again (<see cref="GivenLines"/>). Null when the file cannot be read.</summary>
    public static IReadOnlyDictionary<string, string>? Given(string mineJson) => Lines(mineJson) is { } lines ? GivenOf(lines) : null;

    /// <summary>The lines of a translation file as this tool reads them everywhere, in the file's order; null when it is not a translation file.</summary>
    public static IReadOnlyList<KeyValuePair<string, TranslationLine>>? Lines(string mineJson)
    {
        try
        {
            return Detection.LocalTranslationProbe.ReadFile(mineJson) is { } file ? file.Lines : null;
        }
        catch (JsonException)
        {
            Journal.Note("SmartStarts", "a translation file that is not JSON was asked for its lines: none");
            return null;
        }
    }

    /// <summary>What a person stands behind among those lines, by text (an H with words, a V, an S).</summary>
    public static IReadOnlyDictionary<string, string> GivenOf(IReadOnlyList<KeyValuePair<string, TranslationLine>> lines)
    {
        {
            var given = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (key, line) in lines)
                if (line.Value is { } text && Merge.IsGameLine(string.IsNullOrEmpty(line.Tag) ? "A" : line.Tag!) && Merge.IsByHand(string.IsNullOrEmpty(line.Tag) ? "A" : line.Tag!, text))
                    given[key] = text;
            return given;
        }
    }

    private const string ModeFile = "start.txt";

    /// <summary>Written when a pass is started: the way it was started, so that its file is applied the way it was made (a pass run with a person's lines given is not the pass of a start from zero).</summary>
    public static void Remember(string folder, SmartStart start)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, ModeFile), start.ToString());
    }

    /// <summary>
    /// A pass is STARTED: the way it starts is kept with it, and when it differs from the way the pass of this folder was started the part of the pass that depended on it is made again — the translation
    /// step reads the lines a person stands behind, so its record and the file it made go (every answer the ledger holds stays: the step asks only what it lacks). True when something was undone.
    /// </summary>
    public static bool Begin(string folder, SmartStart start)
    {
        bool changed = Recorded(folder) != start && PhaseStore.Read(folder).ContainsKey(TranslationPhase);
        if (changed)
        {
            PhaseStore.Forget(folder, SmartOperations.Extraction, TranslationPhase);
            string made = Path.Combine(folder, "translation.json");
            if (File.Exists(made)) File.Delete(made);
        }

        Remember(folder, start);
        return changed;
    }

    private const string TranslationPhase = "translation";

    /// <summary>Whether the pass of this folder has gone as far as the translation step: the way it was started then matters, and changing it asks for that step again.</summary>
    public static bool Reached(string folder) => PhaseStore.Read(folder).ContainsKey(TranslationPhase);

    /// <summary>The way the pass of this folder was started; <see cref="SmartStart.FromTranslation"/> when nothing says (a pass of a game that had no translation was given nothing).</summary>
    public static SmartStart Recorded(string folder) =>
        File.Exists(Path.Combine(folder, ModeFile)) && Enum.TryParse<SmartStart>(File.ReadAllText(Path.Combine(folder, ModeFile)).Trim(), out var start) ? start : SmartStart.FromTranslation;

    private static string Join(IReadOnlyList<string> parts) =>
        parts.Count <= 1 ? string.Join("", parts) : string.Join(", ", parts.Take(parts.Count - 1)) + " and " + parts[^1];
}
