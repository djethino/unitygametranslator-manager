using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.GameFiles;

namespace UnityGameTranslator.Manager.Core.Extraction.Questions;

/// <summary>The primitives of the assets that hold texts, looked up by field: what the selection reads about a unit's assets.</summary>
public sealed class AssetFields
{
    private readonly IReadOnlyList<IReadOnlyList<KeyValuePair<string, string>>> _assets;
    private readonly Dictionary<int, Dictionary<string, string>> _byField = new();

    public AssetFields(IReadOnlyList<IReadOnlyList<KeyValuePair<string, string>>> assets) { _assets = assets; }

    /// <summary>The fields of an asset, in the order the object holds them.</summary>
    public IEnumerable<string> Keys(int asset) => _assets[asset].Select(p => p.Key);   // outside the arrays: the inventory keeps no others

    /// <summary>The value of a field of an asset; null when it has none.</summary>
    public string? Get(int asset, string field)
    {
        if (!_byField.TryGetValue(asset, out var d))
            _byField[asset] = d = _assets[asset].ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        return d.GetValueOrDefault(field);
    }
}

/// <summary>
/// THE SELECTION QUESTION — the one place its words are written. Asked of a container whose units the routing found mixed
/// and that can be cut: for each unit the model picks, with ONE selector from a closed list (all, none, index, field,
/// component), the texts written in the source language that a player reads. What is shown for each unit is facts, nothing
/// judged: where it is, how many texts, a sample; each array of its paths with a text per position; the fields of its assets
/// whose value changes from one asset to another; what sits on the same objects; the other units of the container, shorter.
///
/// Port of the prototype's `Selection.cs`, held by its log (`selection-log.txt`), which carries every question as it was asked.
/// </summary>
public static class SelectionQuestion
{
    private static readonly Regex ArrayStep = new(@"\[(\d+)\]", RegexOptions.Compiled);

    /// <summary>What the model is told before the units.</summary>
    public static string Instruction(string sourceLanguage) => $"""
You look at the units of ONE container of a video game's data (a unit is a set of texts the game stores together).
A first look described the family this container belongs to; it is given. Your task: for every unit, select the
texts written in {sourceLanguage} that a player reads, with ONE selector from this list only:
- "all": every text of the unit;
- "none": no text of the unit;
- "index": the texts whose path has one of the given positions in the given array (name the array exactly as listed);
- "field": the texts whose asset has the given value in the given field (name the field exactly as listed);
- "component": the texts whose object carries (present true) or does not carry (present false) the given component
  (name it exactly as listed under "on the same objects").
Use what the facts show (a list of languages next to an array, a field whose values are language codes, a header, the
texts themselves). If you give a reason, a few words.
""";

    /// <summary>The shape of the answer: for each unit the one selector chosen from the closed list. As the prototype sent it.</summary>
    public const string Schema = """{"type":"object","properties":{"selections":{"type":"array","items":{"type":"object","properties":{"unit":{"type":"string"},"keep":{"type":"string","enum":["all","none","index","field","component"]},"component":{"type":"string"},"present":{"type":"boolean"},"array":{"type":"string"},"positions":{"type":"array","items":{"type":"integer"}},"field":{"type":"string"},"value":{"type":"string"},"why":{"type":"string"}},"required":["unit","keep"]}}},"required":["selections"]}""";

    /// <summary>The arrays of a path, each named by the path up to it with the earlier positions generalized.</summary>
    public static IEnumerable<(string Array, int Position)> Arrays(string path)
    {
        foreach (Match m in ArrayStep.Matches(path))
            yield return (ArrayStep.Replace(path.Substring(0, m.Index), "[*]"), int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture));
    }

    private static string Clip(string t, int n) => GameUnits.Clip(t.Replace("\r", "").Replace("\n", "⏎"), n);

    /// <summary>A few distinct texts of a unit, spread over it, clipped (the sample every question shows).</summary>
    public static string Sample(IEnumerable<string> texts, int size)
    {
        var distinct = texts.Distinct().ToList();
        int n = Math.Min(size, distinct.Count);
        var pick = Enumerable.Range(0, n).Select(i => distinct[i * distinct.Count / n]);
        return string.Join(" ⏐ ", pick.Select(t => GameUnits.Clip(t.Replace("\r", "").Replace("\n", " "), 90)));
    }

    /// <summary>What is shown of one unit under its short id, with the room a line may take.</summary>
    public static string Facts(string sid, GameUnit u, AssetFields assets, SceneObjects? world, int room, Func<string, int>? length = null)
    {
        int Len(string s) => length?.Invoke(s) ?? s.Length;
        var sb = new StringBuilder($"{sid} | {GameUnits.Location(u)} | {u.Texts.Count} texts | samples: {Sample(u.Texts, 8)}\n");
        // every array of the paths: its positions, with one text each, while the line has room
        foreach (var g in u.Path.Select((p, i) => (p, i)).SelectMany(x => Arrays(x.p).Select(a => (a.Array, a.Position, x.i))).GroupBy(a => a.Array))
        {
            var positions = g.GroupBy(a => a.Position).OrderBy(p => p.Key).ToList();
            var line = new StringBuilder($"    array \"{g.Key}\": {positions.Count} positions —");
            foreach (var p in positions)
            {
                string add = $" [{p.Key}] {Clip(u.Texts[p.First().i], 30)} ({p.Count()} texts);";
                if (Len(line.ToString()) + Len(add) > room) { line.Append(" …"); break; }
                line.Append(add);
            }
            sb.Append(line).Append('\n');
        }
        if (world?.Line(u, room) is { } neighbours) sb.Append("    ").Append(neighbours).Append('\n');
        // the fields of its assets whose value changes from one asset to another — fields of the ASSET itself: the "field"
        // selector filters by a property of the whole asset (a field of one entry of an array changes from entry to entry)
        var own = u.Asset.Where(a => a >= 0).Distinct().ToList();
        if (own.Count > 1)
            foreach (var field in own.SelectMany(a => assets.Keys(a)).Where(k => !ArrayStep.IsMatch(k)).Distinct())
            {
                var byValue = u.Asset.Where(a => a >= 0).GroupBy(a => assets.Get(a, field) ?? "(none)").ToList();
                if (byValue.Count < 2 || byValue.Count == own.Count && own.Count > 2) continue;   // constant, or one value per asset (a name, an id)
                var line = new StringBuilder($"    asset field \"{field}\":");
                foreach (var v in byValue.OrderByDescending(v => v.Count()))
                {
                    string add = $" {Clip(v.Key, 20)} ({v.Count()} texts);";
                    if (Len(line.ToString()) + Len(add) > room) { line.Append(" …"); break; }
                    line.Append(add);
                }
                sb.Append(line).Append('\n');
            }
        return sb.ToString();
    }

    /// <summary>
    /// Whether a unit can be cut into parts the routing could answer differently: a path with several levels of array (a
    /// term holding one text per language), a component that sits on the objects of some of its texts and not others, or a
    /// field of its assets whose value changes from one asset to another (one table per locale). A unit with none can only
    /// be kept or dropped whole — the routing already did that.
    /// </summary>
    public static bool HasChoice(GameUnit u, AssetFields assets, SceneObjects? world)
    {
        if (u.Path.Any(p => ArrayStep.Matches(p).Count > 1)) return true;
        if (world != null && world.Neighbours(u).Any(n => n.Texts < u.Texts.Count)) return true;
        var own = u.Asset.Where(a => a >= 0).Distinct().ToList();
        return own.Count > 1 && own.SelectMany(a => assets.Keys(a)).Where(k => !ArrayStep.IsMatch(k)).Distinct()
            .Any(f => own.Select(a => assets.Get(a, f)).Distinct().Count() is var n && n > 1 && n < own.Count);
    }

    // ─── what the data already says: a unit cut by language, without a question ──────────────────────

    /// <summary>
    /// Whether a value names a language of the catalogue: its name, its code, or a code whose first subtag is one (`English`,
    /// `en`, `en-US`, `zh_CN`), case and `_`/`-` aside.
    /// </summary>
    public static bool NamesLanguage(string? value)
    {
        if (Spaces.IsBlank(value)) return false;
        string v = value.TrimSpaces().Replace('_', '-');
        string first = v.Split('-')[0];
        foreach (string name in Languages.Names())
        {
            if (string.Equals(name, v, StringComparison.OrdinalIgnoreCase)) return true;
            string? tag = Languages.CodeOf(name);
            if (tag != null && (string.Equals(tag, v, StringComparison.OrdinalIgnoreCase) || string.Equals(tag, first, StringComparison.OrdinalIgnoreCase))) return true;
        }
        return false;
    }

    /// <summary>
    /// A FACT that a unit is cut by language, read against the catalogue: a field of its assets whose values (two at least)
    /// all name languages (one table per locale), or, in its container, a unit whose distinct texts (two at least) all name
    /// languages (a list of languages next to arrays holding one text per language). Null when none says so.
    /// </summary>
    public static string? LanguageCut(GameUnit u, IEnumerable<GameUnit> container, AssetFields assets)
    {
        var own = u.Asset.Where(a => a >= 0).Distinct().ToList();
        if (own.Count > 1)
            foreach (var field in own.SelectMany(a => assets.Keys(a)).Where(k => !ArrayStep.IsMatch(k)).Distinct())
            {
                var values = own.Select(a => assets.Get(a, field)).Where(v => v != null).Distinct().ToList();
                if (values.Count >= 2 && values.All(NamesLanguage)) return $"asset field {field}: {string.Join(", ", values.Take(6))}";
            }
        if (u.Path.Any(p => ArrayStep.Matches(p).Count > 0))
            foreach (var other in container)
            {
                if (ReferenceEquals(other, u)) continue;
                var texts = other.Texts.Distinct().ToList();
                if (texts.Count >= 2 && texts.All(NamesLanguage)) return $"next to {other.Id}: {string.Join(", ", texts.Take(6))}";
            }
        return null;
    }

    // ─── the question about one container ───────────────────────────────────────────────────────────

    /// <summary>
    /// The question for ONE container: its family's words, then its units — those to cut with all their facts, the others
    /// shorter. The whole question must fit the prompt room (a question cut by the server was answered at random): the line
    /// room shrinks, then the neighbours' facts, until it fits; null when it never does.
    /// </summary>
    public static string? Prompt(RecordedFamily own, string container, string sourceLanguage, IReadOnlyList<GameUnit> units, ISet<string> toCut,
                                 AssetFields assets, SceneObjects? world, PromptBudget budget)
    {
        int room = budget.Room / 12;   // a line's share of the prompt room — a limit of the machine
        var sid = units.Select((u, i) => ("U" + (i + 1), u)).ToList();
        string family = $"Family: {own.Name}\nHow it stores its texts: {own.How}\nWhere {sourceLanguage} was seen: {own.Where} — {own.WhatTells}";

        string Neighbour(string k, GameUnit u, int level) => level == 0 ? Facts(k, u, assets, world, room, budget.Length)
            : level == 1 ? $"{k} | {GameUnits.Location(u)} | {u.Texts.Count} texts | samples: {Sample(u.Texts, 3)}\n"
            : $"{k} | {GameUnits.Location(u)}\n";

        for (int level = 0; level <= 2; level++)
            for (int lineRoom = room; ; lineRoom = lineRoom * 3 / 4)
            {
                string prompt = family + $"\n\nContainer: {container}\nUnits:\n" + string.Concat(sid.Select(p =>
                    toCut.Contains(p.u.Id) ? Facts(p.Item1, p.u, assets, world, lineRoom, budget.Length) : Neighbour(p.Item1, p.u, level)));
                if (budget.Tokens(prompt) <= budget.Limit) return prompt;
                if (lineRoom <= 200) break;
            }
        return null;
    }

    /// <summary>The short ids a question gives its units (U1, U2…) in the order of the container's units.</summary>
    public static Dictionary<string, GameUnit> ShortIds(IReadOnlyList<GameUnit> units) =>
        units.Select((u, i) => ("U" + (i + 1), u)).ToDictionary(p => p.Item1, p => p.u);

    /// <summary>
    /// The texts one selection picks of a unit, as a unit of their own; null when it picks nothing. <paramref name="s"/> is
    /// one entry of the model's answer (`unit`, `keep`, and what the selector needs).
    /// </summary>
    public static GameUnit? Apply(GameUnit u, JsonElement s, AssetFields assets, SceneObjects? world)
    {
        string? Str(string name) => s.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        string keep = Str("keep") ?? "";
        string? array = Str("array"), field = Str("field"), value = Str("value"), component = Str("component");
        List<int>? positions = s.TryGetProperty("positions", out var ps) && ps.ValueKind == JsonValueKind.Array ? ps.EnumerateArray().Select(p => p.GetInt32()).ToList() : null;
        bool? present = s.TryGetProperty("present", out var pr) && pr.ValueKind is JsonValueKind.True or JsonValueKind.False ? pr.GetBoolean() : null;

        Func<int, bool> pick = keep switch
        {
            "all" => _ => true,
            "index" when array != null && positions != null => i => Arrays(u.Path[i]).Any(x => x.Array == array && positions.Contains(x.Position)),
            "field" when field != null && value != null => i => u.Asset[i] >= 0 && assets.Get(u.Asset[i], field) == value,
            "component" when component != null && present != null => i => world!.Carries(u.Asset[i], component) == present,
            _ => _ => false,
        };
        var idx = Enumerable.Range(0, u.Texts.Count).Where(pick).ToList();
        if (idx.Count == 0) return null;
        string tag = keep == "all" ? "" : keep == "index" ? $"|{array}[{string.Join(",", positions!)}]"
                   : keep == "component" ? $"|{(present == true ? "with" : "without")} {component}" : $"|{field}={value}";
        return new GameUnit
        {
            Id = u.Id + tag,
            Texts = idx.Select(i => u.Texts[i]).ToList(),
            Path = idx.Select(i => u.Path[i]).ToList(),
            Last = idx.Select(i => u.Last[i]).ToList(),
            Asset = idx.Select(i => u.Asset[i]).ToList(),
        };
    }
}
