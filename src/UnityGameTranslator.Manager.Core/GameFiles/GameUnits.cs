using System.Text.RegularExpressions;

namespace UnityGameTranslator.Manager.Core.GameFiles;

/// <summary>
/// A set of texts the game keeps together — what a question about a language is put to. Read from the structure alone:
/// a component's field, the strings of one place in a JSON or XML document, one column of a table, the lines of a file.
/// </summary>
public sealed class GameUnit
{
    /// <summary>Where the game keeps it, in the form <see cref="GameUnits.Location"/> says in words: `field:Class:path`, `code:Dll|consumer`, `textasset:file/Name|items[*].name`, `…|col2`.</summary>
    public string Id { get; init; } = "";

    public List<string> Texts { get; init; } = new();

    /// <summary>For each text, the last index of its path ("" when none) — the structure's next level.</summary>
    public List<string> Last { get; init; } = new();

    /// <summary>For each text, its full path in the container (field path, JSON path, `row12`, `line3`).</summary>
    public List<string> Path { get; init; } = new();

    /// <summary>For each text, the asset (<see cref="GameInventory.Assets"/>) that holds it; -1 when none.</summary>
    public List<int> Asset { get; init; } = new();

    /// <summary>
    /// The unit split by the last index of its paths, when that index takes several values: a record that holds a text per
    /// language (`Languages.Array[0..7]`) is one unit per language. Null when nothing splits.
    /// </summary>
    public List<GameUnit>? SplitByLast()
    {
        var groups = Texts.Select((t, i) => (t, k: Last[i], a: Asset[i], p: Path[i])).GroupBy(p => p.k).ToList();
        if (groups.Count < 2 || groups.Any(g => g.Key == "")) return null;
        return groups.Select(g => new GameUnit
        {
            Id = Id + "|" + g.Key,
            Texts = g.Select(p => p.t).ToList(),
            Last = g.Select(_ => "").ToList(),
            Asset = g.Select(p => p.a).ToList(),
            Path = g.Select(p => p.p).ToList(),
        }).ToList();
    }
}

/// <summary>The units of a game's inventory, and what is said about where each one lives.</summary>
public static class GameUnits
{
    private static readonly Regex LastIndex = new(@"\[\d+\]$", RegexOptions.Compiled);
    private static string LastOf(string path) { var m = LastIndex.Match(path); return m.Success ? m.Value : ""; }

    /// <summary>
    /// What holds a unit: field:&lt;Class&gt;:&lt;path&gt; → field:&lt;Class&gt; ; &lt;file&gt;|&lt;json path or column&gt; → &lt;file&gt; ;
    /// code:&lt;assembly&gt; and the lines of a file are their own container.
    /// </summary>
    public static string Container(string unitId)
    {
        if (unitId.StartsWith("field:", StringComparison.Ordinal)) { int c = unitId.IndexOf(':', 6); return c < 0 ? unitId : unitId.Substring(0, c); }
        int bar = unitId.IndexOf('|');
        return bar < 0 ? unitId : unitId.Substring(0, bar);
    }

    /// <summary>
    /// Where the game keeps a unit, written as the game names it — the component and field, the file and column header, the
    /// file and JSON path, the code assembly. A fact for a model to read, no rule of ours.
    /// </summary>
    public static string Location(GameUnit u)
    {
        string id = u.Id;
        if (id.StartsWith("field:", StringComparison.Ordinal))
        {
            int c = id.IndexOf(':', 6);
            return c < 0 ? $"component: {id.Substring(6)}" : $"component: {id.Substring(6, c - 6)}, field: {id.Substring(c + 1)}";
        }
        if (id.StartsWith("code:", StringComparison.Ordinal))
        {
            int b = id.IndexOf('|');
            return b < 0 ? $"string literals of the code: {id.Substring(5)}"
                : $"string literals of the code: {id.Substring(5, b - 5)}, used by: {id.Substring(b + 1)}";
        }
        int bar = id.IndexOf('|');
        string file = bar < 0 ? id : id.Substring(0, bar);
        file = file.Substring(file.IndexOf(':') + 1);
        if (bar < 0) return $"file: {file} (its lines)";
        string rest = id.Substring(bar + 1);
        return rest.StartsWith("col", StringComparison.Ordinal) && int.TryParse(rest.AsSpan(3), out _)
            ? $"file: {file}, table column {rest.Substring(3)}, first cell: \"{Clip(u.Texts.FirstOrDefault() ?? "", 40)}\""
            : $"file: {file}, path: {rest}";
    }

    /// <summary>A text cut to <paramref name="length"/> characters, with an ellipsis when something was left out.</summary>
    public static string Clip(string s, int length) => s.Length <= length ? s : s.Substring(0, length) + "…";

    /// <summary>Every unit of an inventory, in the order its sources and their texts come.</summary>
    public static List<GameUnit> Of(GameInventory inventory) => Of(inventory.Sources);

    /// <summary>Every unit of these sources, in the order they and their texts come.</summary>
    public static List<GameUnit> Of(IEnumerable<InventorySource> sources)
    {
        var units = new Dictionary<string, GameUnit>(StringComparer.Ordinal);
        var order = new List<GameUnit>();
        // the same few field paths are met by millions of texts: the last index of each is worked out once, its string held once
        var lastOf = new Dictionary<string, string>(StringComparer.Ordinal);
        void Add(string id, string text, string path, int asset = -1)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (!units.TryGetValue(id, out var u)) { units[id] = u = new GameUnit { Id = id }; order.Add(u); }
            u.Texts.Add(text);
            u.Path.Add(path);
            if (!lastOf.TryGetValue(path, out var last)) lastOf[path] = last = LastOf(path);
            u.Last.Add(last);
            u.Asset.Add(asset);
        }

        foreach (var s in sources)
        {
            if (!s.IsBlob)
            {
                // a value's path is `file/object/id:field.path`: the unit's own path is what follows the colon
                foreach (var v in s.Values) Add(s.Id, v.Value, v.FieldPath, v.Asset);
                continue;
            }

            string text = s.Text!;
            var json = TextTables.JsonTexts(text);
            if (json is not null)
            {
                foreach (var t in json) Add(s.Id + "|" + t.General, t.Value, t.Concrete);
                continue;
            }
            var xml = TextTables.XmlTexts(text);
            if (xml is not null)
            {
                foreach (var t in xml) Add(s.Id + "|" + t.General, t.Value, t.Concrete);
                continue;
            }
            var rows = TextTables.TableRows(text);
            if (rows is not null)
            {
                for (int ri = 0; ri < rows.Count; ri++)
                    for (int c = 0; c < rows[ri].Length; c++) Add($"{s.Id}|col{c}", rows[ri][c], $"row{ri}");
                continue;
            }
            var lines = text.Replace("\r\n", "\n").Split('\n');
            for (int li = 0; li < lines.Length; li++) Add(s.Id, lines[li], $"line{li}");
        }
        return order;
    }
}
