using UnityGameTranslator.Common;
using System.Text.RegularExpressions;
using UnityGameTranslator.Manager.Core.GameFiles;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>A list a template's slot reads. Lists with the same <see cref="Row"/> are columns of ONE table row: they take the same index, never a product.</summary>
public sealed class TemplateList
{
    public string Field { get; init; } = "";
    public string Row { get; init; } = "";
    public List<string> Values { get; init; } = new();
}

/// <summary>A template the code proves: its key (the source shape) and the lists its slots take their values from.</summary>
public sealed class RecipeTemplate
{
    public string Key { get; set; } = "";
    public string Method { get; set; } = "";
    public Dictionary<string, TemplateList> Lists { get; set; } = new(StringComparer.Ordinal);

    /// <summary>For a template with an open slot `[!T*0]`: the type of the object whose text it holds.</summary>
    public string? OpenType { get; set; }

    /// <summary>…and the templates whose names that text can be (their method writes a field of that type).</summary>
    public List<string>? OpenFrom { get; set; }

    /// <summary>A LINE the game shows whole (a format's line), not a name glued from pieces.</summary>
    public bool Line { get; set; }

    /// <summary>The fields the method's answer is written into.</summary>
    public List<string> Fields { get; set; } = new();
}

/// <summary>
/// A list the code BUILDS from literals (a new list, then `Add` of texts only, in one method) and, when it has one, its PARALLEL
/// list: built beside it in the same method with as many entries, entry n going with entry n (grades and one sentence per
/// grade). The code's own construction, and the counts.
/// </summary>
public sealed class LiteralList
{
    public string Method { get; init; } = "";
    public string Object { get; init; } = "";
    public List<string> Values { get; init; } = new();
    public List<string>? Parallel { get; set; }
}

/// <summary>What the recipes step found.</summary>
/// <param name="Lines">The reasons, one line each (`recipes.txt`): every recipe, what it was made of, what was refused and why.</param>
/// <param name="Made">The entries the recipes make texts of (`recipes.json`).</param>
/// <param name="Templates">The templates over named lists (`templates.json`).</param>
/// <param name="LiteralLists">The lists the code builds from literals that have a parallel list (`literal-lists.json`).</param>
/// <param name="Summary">One line: how many lists, columns, templates and entries.</param>
public sealed record RecipeReading(IReadOnlyList<string> Lines, IReadOnlyList<string> Made, IReadOnlyList<RecipeTemplate> Templates, IReadOnlyList<LiteralList> LiteralLists, string Summary);

/// <summary>
/// THE RECIPES — the names a game GLUES from pieces of its lists (`外门弟子` + `锦袍` → `外门弟子锦袍`), read in its code before
/// the first game. Written as a TEMPLATE over named lists (`[!L*HeroForceLvName][!L*skinName]`), never as whole combinations: the
/// translation of the template is deduced from a few combinations translated whole, the mod cuts the glued name at display.
///
/// Facts of the code only (<see cref="CodeFacts"/>), nothing of a game, no question to a model:
///  - a STATIC LIST: a new object filled with literals (`List.Add("…")`) then stored in a static field;
///  - a TABLE COLUMN: a field written with what a reader answers for a constant column, the reader opened on a literal path:
///    the column of the unit extracted from that file;
///  - a RECIPE: a `String.Concat` whose every piece is a known list or a literal; a `Format` or a Concat of an array whose holes
///    take list entries is a FRAME, cut into lines.
/// Port of the prototype's `Recipes.cs`; the prototype's own run on the same game, file by file, is the proof.
/// </summary>
public sealed class GameRecipes
{
    private readonly CodeFacts _facts;
    private readonly IReadOnlyDictionary<string, List<string>> _serialized;
    private readonly IReadOnlyList<GameUnit> _units;
    private readonly Func<string, bool> _isText;
    private readonly Func<string, bool> _isKeptRaw;

    // the state of one run
    private readonly List<string> _lines = new();
    private Dictionary<string, List<string>> _staticLists = new(StringComparer.Ordinal);
    private Dictionary<string, List<string>> _columns = new(StringComparer.Ordinal);
    private Dictionary<string, (List<string> Fields, List<string> Values)> _repeaters = new(StringComparer.Ordinal);
    private Dictionary<string, List<string>>? _returners;
    private List<string> _made = new();
    private readonly List<RecipeTemplate> _templates = new();
    private readonly HashSet<string> _done = new(StringComparer.Ordinal);
    private readonly List<(List<Piece?> Pieces, string Method)> _deferred = new();
    private HashSet<string>? _madeByOthers;
    private bool _frameLines;   // the frame being cut holds several lines
    private bool _sheetLines;   // the frame is a sheet (an array's Concat) of several lines

    /// <param name="facts">What the game's code establishes.</param>
    /// <param name="serialized">The values the assets hold for each `Type.field` (<see cref="GameInventory.SerializedFields"/>).</param>
    /// <param name="units">The units of the game, to find the column of a table.</param>
    /// <param name="isText">A value the extraction kept as the game's text (its extracted texts).</param>
    /// <param name="isKeptRaw">A text AS STORED in a unit the routing kept (a format literal `下一等级 {2}…`).</param>
    public GameRecipes(CodeFacts facts, IReadOnlyDictionary<string, List<string>> serialized, IReadOnlyList<GameUnit> units, Func<string, bool> isText, Func<string, bool> isKeptRaw)
    {
        _facts = facts;
        _serialized = serialized;
        _units = units;
        _isText = isText;
        _isKeptRaw = isKeptRaw;
    }

    private static string? Literal(string origin) => origin.StartsWith("literal ", StringComparison.Ordinal) ? JsonText.Unquote(origin.Substring(8)) : null;
    private static string Origin(string at) => at.Substring(0, Math.Max(0, at.LastIndexOf("   — in ", StringComparison.Ordinal)));
    private static string Str(string s) => JsonText.Quote(s);

    private bool IsListAdd(CodeCall k) => k.Callee.EndsWith("List`1::Add", StringComparison.Ordinal) || k.Callee == "[]::Store";

    public RecipeReading Run()
    {
        var lines = _lines;
        var f = _facts;

        // ---- static lists: what List.Add put into each new object, then the static field it went to
        var addedTo = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var (callee, _, args, _) in f.Calls)
            // `List.Add(literal)`, or a literal stored into an array made here (`[]::Store`, the IL's stelem)
            if ((callee.EndsWith("List`1::Add", StringComparison.Ordinal) || callee == "[]::Store") && args.Count >= 2 && args[0].StartsWith("new ", StringComparison.Ordinal)
                && Literal(args[1]) is string item)
            {
                if (!addedTo.TryGetValue(args[0], out var l)) addedTo[args[0]] = l = new List<string>();
                l.Add(item);
            }
        _staticLists = new Dictionary<string, List<string>>(StringComparer.Ordinal);   // "GlobalData.HeroForceLvName" → items
        foreach (var (field, origins) in f.WrittenFrom)
        {
            if (!field.StartsWith("static ", StringComparison.Ordinal)) continue;
            foreach (string at in origins.Keys)
            {
                string origin = Origin(at);
                if (addedTo.TryGetValue(origin, out var items)) { _staticLists[field.Substring(7)] = items; break; }
            }
        }
        var staticLists = _staticLists;
        lines.Add($"static lists filled with literals: {staticLists.Count}");
        // where a game with none loses them: the adds seen, on a new object, of a literal; the objects stored in a static
        var adds = f.Calls.Where(IsListAdd).ToList();
        lines.Add($"  adds seen: {adds.Count}; on a new object: {adds.Count(k => k.Arguments.Count > 0 && k.Arguments[0].StartsWith("new ", StringComparison.Ordinal))}; " +
                  $"of a literal: {adds.Count(k => k.Arguments.Count > 1 && Literal(k.Arguments[1]) != null)}; objects filled: {addedTo.Count}; " +
                  $"static fields written with a new object: {f.WrittenFrom.Count(w => w.Key.StartsWith("static ", StringComparison.Ordinal) && w.Value.Keys.Any(o => o.StartsWith("new ", StringComparison.Ordinal)))}");
        foreach (var k in adds.Take(3)) lines.Add($"    e.g. {k.Callee}({string.Join(", ", k.Arguments)}) in {k.In}");

        // ---- table columns: a field written with what a reader answered for a CONSTANT column, the reader opened on a
        // literal path — the column of the unit extracted from that file. A reader object (`new X @…`) is fed by the calls made
        // on it: the first literal reached back through what fed them is where its text comes from — no reader, no loader named.
        var readerPath = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int c = 0; c < f.Calls.Count; c++)
        {
            var call = f.Calls[c];
            if (call.Arguments.Count < 2 || !call.Arguments[0].StartsWith("new ", StringComparison.Ordinal) || readerPath.ContainsKey(call.Arguments[0])) continue;
            for (int a = 1; a < call.Arguments.Count; a++)
                if (Literal(call.Arguments[a]) is string direct) { readerPath[call.Arguments[0]] = direct; break; }
                else if (call.From[a] >= 0 && FirstLiteral(call.From[a], new HashSet<int>()) is string fed) { readerPath[call.Arguments[0]] = fed; break; }
        }
        lines.Add($"readers fed from a literal: {readerPath.Count}; fields written from a call: {f.FieldCalls.Count}");
        _columns = new Dictionary<string, List<string>>(StringComparer.Ordinal);   // "SkinDataBase.skinName" → values
        var columns = _columns;
        // A field may be filled from SEVERAL tables: all their rows, one table after the other, in the order the code reads
        // them (two fields of one object, read from the same tables, stay aligned). Each (reader, column) counted once.
        var columnSeen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (field, index, _) in f.FieldCalls)
        {
            var args = f.Calls[index].Arguments;
            if (args.Count < 2 || !readerPath.TryGetValue(args[0], out var path)) continue;
            // The column: the argument whose constant CHANGES from one call to the next on this reader (one per field); the
            // row is the loop's — the same at every call, or not a constant at all.
            string callee = f.Calls[index].Callee;
            var siblings = f.Calls.Where(k => k.Callee == callee && k.Arguments.Count == args.Count && k.Arguments[0] == args[0]).ToList();
            var varying = Enumerable.Range(1, args.Count - 1)
                .Where(p => siblings.Select(k => k.Arguments[p]).Where(a => a.StartsWith("int ", StringComparison.Ordinal)).Distinct().Count() > 1).ToList();
            if (varying.Count != 1 || !Regex.IsMatch(args[varying[0]], @"^int [0-9]+$")) continue;
            int column = int.Parse(args[varying[0]].Substring(4), System.Globalization.CultureInfo.InvariantCulture);
            string file = path.Replace('\\', '/').Split('/').Last();
            if (!columnSeen.Add($"{field}|{file}|{column}")) continue;
            var unit = _units.FirstOrDefault(u => u.Id.EndsWith($"/{file}|col{column}", StringComparison.Ordinal));
            if (unit == null) { lines.Add($"  column {field} ← {file} column {column}: no such unit extracted"); continue; }
            // a column's first cell is its header, not a value; the rows stay in order and in number — two columns read on one
            // object are aligned on them
            if (!columns.TryGetValue(field, out var rows)) columns[field] = rows = new List<string>();
            rows.AddRange(unit.Texts.Skip(1));
            lines.Add($"  column {field} ← {file} column {column}: {unit.Texts.Count - 1} rows");
        }
        lines.Add($"table columns read into fields: {columns.Count}");
        // A LIST the code fills from a column, one `Add` per row: a list like a static one, named by its field
        var listSeen = new HashSet<string>(StringComparer.Ordinal);
        for (int c = 0; c < f.Calls.Count; c++)
        {
            var (callee, inMethod, args, from) = f.Calls[c];
            if (!callee.EndsWith("List`1::Add", StringComparison.Ordinal) || args.Count < 2 || from.Count < 2 || from[1] < 0) continue;
            if (FieldOf(args[0]) is not string listField || staticLists.ContainsKey(listField) && !listSeen.Contains(listField)) continue;
            var read = f.Calls[from[1]].Arguments;
            if (read.Count < 2) continue;
            if (!readerPath.TryGetValue(read[0], out var path)) { lines.Add($"  list {listField} ← {read[0]}: a reader whose file is not named"); continue; }
            string file = path.Replace('\\', '/').Split('/').Last();
            // the column: by the HEADER the code compares a cell of this reader to before the Add (the column is chosen in a
            // loop, its number not a constant), else the one constant of the call that is not the row
            string? header = null;
            for (int h = c - 1; h >= 0 && header == null; h--)
            {
                var k = f.Calls[h];
                if (k.In != inMethod) break;
                if (k.Callee is "System.String::Equals" or "System.String::op_Equality" && k.Arguments.Count == 2 && k.From.Count == 2 && k.From[0] >= 0
                    && f.Calls[k.From[0]].Arguments.Count > 0 && f.Calls[k.From[0]].Arguments[0] == read[0] && Literal(k.Arguments[1]) is string named)
                    header = named;
            }
            GameUnit? unit;
            string at;
            if (header != null)
            {
                var ofFile = _units.Where(u => u.Id.Contains($"/{file}|col", StringComparison.Ordinal) && u.Texts.Count > 0).ToList();
                unit = ofFile.FirstOrDefault(u => u.Texts[0] == header);
                at = $"header {Str(header)}";
                // not a column's header but a ROW's key (the first cell says what the row holds): the other cells of the rows
                // whose key is that literal, row by row
                var key = unit == null ? ofFile.FirstOrDefault(u => u.Texts.Skip(1).Contains(header)) : null;
                if (key != null)
                {
                    var rowsOf = Enumerable.Range(1, key.Texts.Count - 1).Where(i => key.Texts[i] == header).ToList();
                    var cells = rowsOf.SelectMany(i => ofFile.Where(u => u != key && i < u.Texts.Count).Select(u => u.Texts[i])).Where(v => v.Length > 0).ToList();
                    at = $"rows keyed {Str(header)} ({rowsOf.Count})";
                    if (!columnSeen.Add($"{listField}|{file}|{at}")) continue;
                    if (!staticLists.TryGetValue(listField, out var keyed)) staticLists[listField] = keyed = new List<string>();
                    listSeen.Add(listField);
                    keyed.AddRange(cells);
                    lines.Add($"  list {listField} ← {file} {at}: {cells.Count} cells");
                    continue;
                }
            }
            else
            {
                var cols = Enumerable.Range(1, read.Count - 1).Where(k => Regex.IsMatch(read[k], @"^int [0-9]+$")).ToList();
                if (cols.Count != 1) continue;
                int column = int.Parse(read[cols[0]].Substring(4), System.Globalization.CultureInfo.InvariantCulture);
                unit = _units.FirstOrDefault(u => u.Id.EndsWith($"/{file}|col{column}", StringComparison.Ordinal));
                at = $"column {column}";
            }
            if (!columnSeen.Add($"{listField}|{file}|{at}")) continue;
            if (unit == null) { lines.Add($"  list {listField} ← {file} {at}: no such unit extracted"); continue; }
            if (!staticLists.TryGetValue(listField, out var entries)) staticLists[listField] = entries = new List<string>();
            listSeen.Add(listField);
            entries.AddRange(unit.Texts.Skip(1));
            lines.Add($"  list {listField} ← {file} {at}: {unit.Texts.Count - 1} rows");
        }
        lines.Add($"lists filled from a table column: {listSeen.Count}");

        // ---- recipes: the pieces of a Concat (a nested Concat unfolded), each a literal or a DIMENSION — a static list is its
        // own; columns read on ONE object share one, the table's row. The texts are the product of the dimensions; a piece not
        // followed splits the recipe into the runs of known pieces around it. Only values the extraction kept as the game's text
        // are combined: a column of file names is not text, whatever the code does.
        _repeaters = Repeaters();
        foreach (var (m, rep) in _repeaters) lines.Add($"REPEATER {m}: {string.Join(" | ", rep.Fields)} ({rep.Values.Count} entries)");
        for (int c = 0; c < f.Calls.Count; c++)
        {
            var (callee, method, _, _) = f.Calls[c];
            if (callee == "System.String::Format") { EmitLines(c, method); continue; }
            if (callee != "System.String::Concat") continue;
            // a Concat of an ARRAY (five pieces or more: a sheet the game writes in one go): a frame of lines, as a Format's
            if (f.Calls[c].Arguments.Count == 1 && f.ArrayStores.ContainsKey(f.Calls[c].Arguments[0])) { EmitLines(c, method); continue; }
            var pieces = Unfold(c, new HashSet<int>(), _repeaters);
            // a repeater's entries glued before a text of an object: a template of its own, the text an open slot `[!T*0]` the
            // mod answers by its ladder (EmitRepeat)
            if (pieces.Any(p => p?.Repeat == true) && EmitRepeat(pieces, method)) continue;
            // otherwise an open piece is a piece not followed: it cuts the recipe
            pieces = pieces.Select(p => p?.OpenType != null || p?.Repeat == true ? null : p).ToList();
            // runs of known pieces, cut at what is not followed (null)
            var run = new List<Piece>();
            foreach (var p in pieces.Append(null))
            {
                if (p != null) { run.Add(p); continue; }
                Emit(run, method);
                run = new List<Piece>();
            }
        }
        // a repeat whose lists the extraction does not keep alone may hold a list every entry of which ANOTHER recipe makes:
        // those entries are texts of the file all the same — seen once every other recipe has spoken
        _madeByOthers = new HashSet<string>(_made, StringComparer.Ordinal);
        foreach (var (p, m) in _deferred) EmitRepeat(p, m, true);
        // the texts an open slot holds: the names the recipes write into the fields of that object's type — samples for the
        // template's translation
        foreach (var t in _templates.Where(t => t.OpenType != null))
        {
            var writers = f.WrittenFrom.Where(w => w.Key.StartsWith(t.OpenType + ".", StringComparison.Ordinal))
                .SelectMany(w => w.Value.Keys).Where(o => o.StartsWith("return of System.String::Concat", StringComparison.Ordinal))
                .Select(o => o.Substring(o.LastIndexOf("   — in ", StringComparison.Ordinal) + 8)).ToHashSet(StringComparer.Ordinal);
            t.OpenFrom = _templates.Where(o => o.OpenType == null && writers.Contains(o.Method)).Select(o => o.Key).Distinct().ToList();
            lines.Add($"  open slot of {t.Key}: names of {t.OpenType} from {t.OpenFrom.Count} templates ({string.Join(", ", t.OpenFrom)})");
        }
        // ⚠ TRIED AND TAKEN OUT in the prototype (2026-10-27): every cut of a list's entries made a text, wherever it went — a
        // renaming screen cuts names letter by letter into its input fields, single letters the composition would then cut
        // other lines by. A cut is a text only inside a frame the walk follows (PieceOf), where its use is known.
        _made = _made.Distinct(StringComparer.Ordinal).ToList();
        // a key in the mod's own shape: its number pass takes a `%` with the number (`20%` → `[!v*0]`), so a template written
        // `[!v*0]%` matched no shown line
        foreach (var t in _templates) t.Key = Regex.Replace(t.Key, @"(\[!v\*[0-9]+\])%", "$1");
        // the FIELDS a template's method fills (`HeroData.heroName` ← `return of GenerateRandomHeroName(…)`): a value read from
        // such a field — a variable of the mod, the player's name drawn by the same generator — is made the same way
        foreach (var t in _templates)
        {
            string returned = $"return of {t.Method}(";
            t.Fields = f.WrittenFrom.Where(w => w.Value.Keys.Any(o => Origin(o).StartsWith(returned, StringComparison.Ordinal)))
                .Select(w => w.Key).OrderBy(x => x, StringComparer.Ordinal).ToList();
        }
        // the lists the code builds from literals beside a list as long: their entries get their rank as a note
        var literalLists = LiteralLists().Where(l => l.Parallel != null).ToList();
        string summary = $"  RECIPES: {staticLists.Count} static lists, {columns.Count} table columns, {_templates.Count} templates over {_made.Count} entries";
        return new RecipeReading(lines, _made, _templates, literalLists, summary);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // emitting

    private bool EmitRepeat(List<Piece?> pieces, string method, bool last = false)
    {
        var lines = _lines;
        var kept = pieces.Where(p => p != null && !(p.Dimension == null && p.OpenType == null && p.Values[0].Length == 0)).Select(p => p!).ToList();
        var rep = kept.Where(p => p.Repeat).ToList();
        var open = kept.Where(p => p.OpenType != null).ToList();
        var listed = kept.Where(p => p.Dimension != null && !p.Repeat).ToList();
        // one repeater and ONE open text, literals between them — or one repeater and LISTS, no open text (a name the game
        // makes: a family name + given-name entries glued)
        if (rep.Count != 1 || pieces.Any(p => p == null)) return false;
        if (!(open.Count == 1 && listed.Count == 0) && !(open.Count == 0 && listed.Count > 0)) return false;
        string signature = string.Join("|", kept.Select(p => p.What));
        if (!_done.Add(signature)) return true;
        // the anchor rule, as for any recipe: EVERY entry of the repeater kept as the game's text — or, beside lists, one of
        // those lists so kept — or nothing is made
        var values = rep[0].Values.Where(v => v.Length > 0).ToList();
        int textual = values.Count(_isText);
        bool listAnchor = listed.Any(p => p.Values.Where(v => v.Length > 0).All(v => _isText(v) || _madeByOthers?.Contains(v) == true));
        if (textual < values.Count && !listAnchor && !last && listed.Count > 0) { _done.Remove(signature); _deferred.Add((pieces, method)); return true; }
        if (textual < values.Count && !listAnchor)
        {
            lines.Add($"  no anchor in {method}: {signature} ({textual} of {values.Count} entries kept as text{string.Concat(listed.Select(p => $"; {p.What}: {p.Values.Count(v => v.Length > 0 && (_isText(v) || _madeByOthers?.Contains(v) == true))} of {p.Values.Count(v => v.Length > 0)}, not {string.Join(" ", p.Values.Where(v => v.Length > 0 && !_isText(v) && _madeByOthers?.Contains(v) != true).Take(12))}"))})");
            return true;
        }
        string name = rep[0].What.Trim('[', ']', '*');
        var key = new System.Text.StringBuilder();
        var repeatLists = new Dictionary<string, TemplateList>(StringComparer.Ordinal) { [name] = new TemplateList { Field = rep[0].Dimension!, Row = rep[0].Dimension!, Values = values } };
        foreach (var p in kept)
        {
            if (p.Repeat) { key.Append($"[!L*{name}*]"); continue; }
            if (p.OpenType != null) { key.Append("[!T*0]"); continue; }
            if (p.Dimension == null) { key.Append(p.Values[0]); continue; }
            string field = p.What.Trim('[', ']');
            string slot = SlotName(field, repeatLists);
            repeatLists[slot] = new TemplateList { Field = field, Values = p.Values, Row = p.Dimension };
            key.Append($"[!L*{slot}]");
        }
        // a free name's entries are no lines of their own: the name holds them as their forms in a name
        if (open.Count == 1) _made.AddRange(values.Where(_isText));
        _templates.Add(new RecipeTemplate { Key = key.ToString(), Method = method, OpenType = open.Count == 1 ? open[0].OpenType : null, Lists = repeatLists });
        lines.Add($"RECIPE in {method}: {signature} → template {key} (repeated entries: {values.Count}, {textual} kept as text)");
        return true;
    }

    private void Emit(List<Piece> run, string method)
    {
        var lines = _lines;
        // literals side by side are one text (`"师" + "弟"`): the word is their join
        for (int k = run.Count - 1; k > 0; k--)
            if (run[k].Dimension == null && run[k - 1].Dimension == null && run[k].OpenType == null && run[k - 1].OpenType == null && !run[k].Repeat && !run[k - 1].Repeat)
            {
                string joined = run[k - 1].Values[0] + run[k].Values[0];
                bool ofTexts = (run[k - 1].OfTexts || _isText(run[k - 1].Values[0])) && (run[k].OfTexts || _isText(run[k].Values[0]));
                run[k - 1] = new Piece { What = Str(joined), Values = new List<string> { joined }, OfTexts = ofTexts };
                run.RemoveAt(k);
            }
        // ONE list and a WORD (`[niveau]武功`): the word is the name's other piece, kept when it is a text of the game itself;
        // the recipe is then a template like the others, the word a fixed piece of it
        var listsIn = run.Where(p => p != null && p.Dimension != null).Select(p => p.Dimension).Distinct().Count();
        // a WORD: a literal with a letter, a text of the game, and no markup — `<color=red>[敌]</color>` is a styled fragment
        // the markup rung answers, not a word of the name (a word joined from texts of the game is one too)
        bool WordAt(Piece p) => p.Dimension == null && TextChars.HasLetter(p.Values[0]) && (_isText(p.Values[0]) || p.OfTexts) && p.Values[0].IndexOf('<') < 0;
        if (listsIn == 1 && run.Any(WordAt))
        {
            while (run.Count > 0 && run[0].Dimension == null && !WordAt(run[0])) run.RemoveAt(0);
            while (run.Count > 0 && run[^1].Dimension == null && !WordAt(run[^1])) run.RemoveAt(run.Count - 1);
        }
        else
        {
            // trim literals at the edges: what is made is the names between them
            while (run.Count > 0 && run[0].Dimension == null) run.RemoveAt(0);
            while (run.Count > 0 && run[^1].Dimension == null) run.RemoveAt(run.Count - 1);
        }
        var dimensions = run.Where(p => p.Dimension != null).GroupBy(p => p.Dimension!)
            .Select(g => (Key: g.Key, Size: g.Min(p => p.Values.Count))).ToList();
        if (dimensions.Count < 2 && !(dimensions.Count == 1 && run.Any(WordAt))) return;   // one list and no word is not a name made of pieces
        string signature = string.Join("|", run.Select(p => p.What));
        if (!_done.Add(signature)) return;
        // An ANCHOR: a list every value of which the extraction kept as the game's text, or a WORD of the name kept as the
        // game's text. The code proves the other lists are glued to it into a name the game shows. No anchor: not made.
        var anchors = run.Where(p => p.Dimension != null && p.Values.Where(v => v.Length > 0).All(_isText) || WordAt(p)).Select(p => p.What).Distinct().ToList();
        if (anchors.Count == 0) { lines.Add($"  no anchor in {method}: {string.Join(" + ", run.Select(p => p.What))}"); return; }
        // The entries are texts of their own; the NAME is written as a TEMPLATE over named lists: the mod cuts the glued name
        // at display.
        foreach (var p in run.Where(p => p.Dimension != null)) _made.AddRange(p.Values.Where(v => v.Length > 0));
        var key = new System.Text.StringBuilder();
        var slots = new Dictionary<string, TemplateList>(StringComparer.Ordinal);
        foreach (var p in run)
        {
            if (p.Dimension == null) { key.Append(p.Values[0]); continue; }
            string field = p.What.Trim('[', ']');
            string name = SlotName(field, slots);
            slots[name] = new TemplateList { Field = field, Values = p.Values, Row = p.Dimension };
            key.Append($"[!L*{name}]");
        }
        _templates.Add(new RecipeTemplate { Key = key.ToString(), Lists = slots, Method = method });
        long product = dimensions.Aggregate(1L, (n, dm) => n * dm.Size);
        lines.Add($"RECIPE in {method}: {string.Join(" + ", run.Select(p => p.Dimension == null ? p.What : $"{p.What} ({p.Values.Count})"))} → {product} combinations (anchor: {string.Join(", ", anchors)}) — template {key}");
    }

    // A FORMAT whose holes take list entries, or a CONCAT OF AN ARRAY: its FRAME (FrameOfCall), cut into LINES — each a text the
    // game shows whole, its literals the frame, not trimmed like a name's edges —, a template over the lists, a number hole
    // `[!v*k]` in the line's own order (the mod numbers the shown line's numbers the same way), a text the code computes an
    // open slot `[!T*k]`. A line with no hole is an ordinary text the extraction already holds; a hole not followed leaves its
    // line out.
    private void EmitLines(int call, string method)
    {
        var args = _facts.Calls[call].Arguments;
        string? handed = args.FirstOrDefault(a => _facts.ArrayStores.ContainsKey(a));
        var fillings = handed != null ? _facts.CellVariants(call, handed) : null;
        if (fillings == null) { EmitFrame(call, method, null, null); return; }
        foreach (var filling in fillings) EmitFrame(call, method, handed, filling);
    }

    private void EmitFrame(int call, string method, string? handed, SortedDictionary<int, (string Origin, int From)>? filling)
    {
        var frame = FrameOfCall(call, new HashSet<int>(), new HashSet<string>(StringComparer.Ordinal), handed, filling);
        if (frame == null) return;
        bool array = _facts.Calls[call].Callee == "System.String::Concat";
        // several lines, and a hole holding something else than a number (a text, lines of its own): the mod matches a format
        // of numbers whole by its number slots, never one whose holes hold texts — then it composes line by line
        _frameLines = frame.Any(g => g.Text != null && g.Text.IndexOf('\n') >= 0) && frame.Any(g => g.Text == null && !IsNumber(g.Arg!));
        // a SHEET (a Concat of an array) written as several lines: its lines are shown one by one, and held by no other key —
        // one line, it is a name of the code
        _sheetLines = array && frame.Any(g => g.Text != null && g.Text.IndexOf('\n') >= 0);
        var line = new List<Seg>();
        bool filledHere = false;   // a hole of this line filled by a literal: the line as shown is no text extracted
        foreach (var seg in frame.Append(new Seg { Text = "\n" }))
        {
            if (seg.Text == null) { line.Add(seg); continue; }
            var parts = seg.Text.Split('\n');
            for (int k = 0; k < parts.Length; k++)
            {
                if (k > 0) { EmitLine(line, method, array, filledHere); line = new List<Seg>(); filledHere = false; }
                if (seg.FromHole) filledHere = true;
                if (parts[k].Length > 0) line.Add(new Seg { Text = parts[k], Unit = seg.Unit, FromHole = seg.FromHole });
            }
        }
    }

    private void EmitLine(List<Seg> line, string method, bool array, bool filledHere)
    {
        var lines = _lines;
        // no hole: a text the extraction holds as it is — unless it is one LINE of a frame of several: the game shows it as a
        // line, the extraction holds it only inside the whole format — made a text of its own, when its words are the game's text
        if (!line.Any(g => g.Text == null))
        {
            string alone = string.Concat(line.Select(g => g.Text)).TrimSpaces();
            if (_frameLines && TextChars.HasLetter(alone) && line.All(g => _isKeptRaw(g.Unit!)) && !_isText(alone)) { _made.Add(alone); lines.Add($"  line of a frame made a text in {method}: {Str(alone)}"); }
            return;
        }
        string shape = string.Concat(line.Select(g => g.Text ?? "{…}"));
        // a COMMAND the game parses: a literal naming a method of the code that writes it — the game shows a part of it, never the line
        string? assembly = _facts.TypeAssembly.TryGetValue(method.Substring(0, Math.Max(0, method.IndexOf("::", StringComparison.Ordinal))), out var a) ? a : null;
        if (assembly != null && _facts.MethodNames.TryGetValue(assembly, out var named)
            && line.Any(g => g.Text != null && Regex.Matches(g.Text, @"[\p{L}_][\p{L}\p{Nd}_]*").Any(w => named.Contains(w.Value))))
        { lines.Add($"  command, not a line, in {method}: {Str(shape)}"); return; }
        // a FORMAT the code fills later: not what the game shows
        if (line.Any(g => g.Text != null && Regex.IsMatch(g.Text, @"\{[0-9]+(?:[:,][^}]*)?\}")))
        { lines.Add($"  a format filled later, not a line, in {method}: {Str(shape)}"); return; }
        if (array) lines.Add($"  sheet line in {method}: {Str(shape)} — holes: {string.Join(" | ", line.Where(g => g.Text == null).Select(g => g.Arg))}");
        var run = new List<Piece>();
        int numbers = 0, texts = 0;
        foreach (var g in line)
        {
            if (g.Text != null) { run.Add(new Piece { What = Str(g.Text), Values = new List<string> { g.Text } }); continue; }
            // a number the code passes or writes as text: the mod shows it as a number slot; one whose format writes a `+` before
            // a positive value is shown `+5`, and the mod's number slot takes a `-` with the number, never a `+` — the template
            // writes it; a negative value is another shape, not made here
            if (IsNumber(g.Arg!))
            {
                string sign = SignedFormat(g.From) ? "+" : "";
                run.Add(new Piece { What = "[number]", Values = new List<string> { $"{sign}[!v*{numbers}]" } }); numbers++; continue;
            }
            var p = PieceOf(g.Arg!, g.From, new HashSet<int>(), _repeaters);
            // a TEXT the code computes: an open slot `[!T*k]`, which the mod fills with that text's own translation
            if (p.Count == 1 && p[0]?.OpenType != null) { run.Add(new Piece { What = "[text]", Values = new List<string> { $"[!T*{texts}]" } }); texts++; continue; }
            if (p.Count != 1 || p[0] == null || p[0]!.Dimension == null || p[0]!.Repeat)
            {
                // said for a list already found in the line, or a sheet's line: the libraries' formats are lost by the thousand
                if (array || run.Any(q => q.Dimension != null)) lines.Add($"  line not followed in {method}: {Str(shape)} (hole: {g.Arg})");
                return;
            }
            run.Add(p[0]!);
        }
        var listPieces = run.Where(p => p.Dimension != null).ToList();
        // a line that is one hole alone (`{1}`) is an entry of its list, or a text, shown bare: nothing to make. A line of number
        // holes only is a text the extraction holds (the format itself) — unless the code fills one of its holes with a literal:
        // then the line as shown is no extracted text, and its template is made — and unless it is one LINE of a frame the mod
        // composes line by line, or a sheet (a Concat of an array: no format extracted at all, its lines held by nothing else)
        if (run.Count == 1 || (listPieces.Count == 0 && texts == 0 && !filledHere && !_frameLines && !_sheetLines)) return;
        // a line made of KNOWN PIECES only — every hole a list, every word of the frame a text of the file itself: the
        // composition answers it piece by piece; a template's frame, translated again as one line, only risks another word
        if (numbers == 0 && texts == 0 && line.Where(g => g.Text != null && TextChars.HasLetter(g.Text)).All(g => _isText(g.Text!)))
        { lines.Add($"  line made of known pieces, left to the composition, in {method}: {Str(shape)}"); return; }
        // a line with no list — text holes, or numbers a literal fills: its frame must hold words, and that frame be the game's
        // text — the literals it is written from kept by the routing
        var words = line.Where(g => g.Text != null && TextChars.HasLetter(g.Text)).ToList();
        if (listPieces.Count == 0 && words.Count == 0) return;
        if (listPieces.Count == 0 && !words.All(g => _isKeptRaw(g.Unit!)))
        { lines.Add($"  line with no list, its frame not kept as text, in {method}: {Str(shape)}"); return; }
        string signature = "line|" + string.Join("|", run.Select(p => p.What));
        if (!_done.Add(signature)) return;
        // the anchor rule, as for any recipe: a list every value of which the extraction kept as the game's text
        if (listPieces.Count > 0 && !listPieces.Any(p => p.Values.Where(v => v.Length > 0).All(_isText))) { lines.Add($"  no anchor in {method}: line {Str(shape)}"); return; }
        foreach (var p in listPieces) _made.AddRange(p.Values.Where(v => v.Length > 0));
        var key = new System.Text.StringBuilder();
        var slots = new Dictionary<string, TemplateList>(StringComparer.Ordinal);
        foreach (var p in run)
        {
            if (p.Dimension == null) { key.Append(p.Values[0]); continue; }
            string field = p.What.Trim('[', ']');
            string name = SlotName(field, slots);
            slots[name] = new TemplateList { Field = field, Values = p.Values, Row = p.Dimension };
            key.Append($"[!L*{name}]");
        }
        _templates.Add(new RecipeTemplate { Key = key.ToString(), Lists = slots, Method = method, Line = true });
        lines.Add($"RECIPE in {method}: line {Str(shape)} → template {key}");
    }

    /// <summary>
    /// A slot's name: the field the list comes from, its last part (`GlobalData.HeroForceLvName` → `HeroForceLvName`), the whole
    /// name when the last part is already taken by ANOTHER list. The same list twice in one name is one slot.
    /// </summary>
    private static string SlotName(string field, Dictionary<string, TemplateList> slots)
    {
        foreach (var name in new[] { field.Split('.').Last(), field })
            if (!slots.TryGetValue(name, out var l) || l.Field == field) return name;
        return field;   // two different fields of one full name cannot be: a field's full name is unique
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // reading the facts

    /// <summary>The first literal among a call's arguments, or among those of the calls that fed it, going back.</summary>
    private string? FirstLiteral(int call, HashSet<int> seen)
    {
        if (!seen.Add(call)) return null;
        var c = _facts.Calls[call];
        foreach (string a in c.Arguments) if (Literal(a) is string lit) return lit;
        foreach (int from in c.From) if (from >= 0 && FirstLiteral(from, seen) is string fed) return fed;
        return null;
    }

    /// <summary>
    /// The lists the code builds from literals (a new list, then `Add` of texts only, in one method) and, when it has one, the
    /// PARALLEL list: built right after it, or right before, in the same method, with as many entries.
    /// </summary>
    public List<LiteralList> LiteralLists()
    {
        // per method, in the order the code builds them: each list object, its literal entries, and whether anything else was
        // added to it (then it is no list of literals)
        var lists = new List<LiteralList>();
        var byObject = new Dictionary<string, LiteralList>(StringComparer.Ordinal);
        var spoiled = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (callee, method, arguments, _) in _facts.Calls)
        {
            if (callee != "System.Collections.Generic.List`1::Add" || arguments.Count != 2 || !arguments[0].StartsWith("new ", StringComparison.Ordinal)) continue;
            string key = method + "\u0001" + arguments[0];
            if (Literal(arguments[1]) is not string text) { spoiled.Add(key); continue; }
            if (!byObject.TryGetValue(key, out var l)) { byObject[key] = l = new LiteralList { Method = method, Object = arguments[0] }; lists.Add(l); }
            l.Values.Add(text);
        }
        lists = lists.Where(l => !spoiled.Contains(l.Method + "\u0001" + l.Object) && l.Values.Count >= 2).ToList();
        for (int i = 0; i < lists.Count; i++)
        {
            var l = lists[i];
            foreach (int j in new[] { i + 1, i - 1 })
                if (j >= 0 && j < lists.Count && lists[j].Method == l.Method && lists[j].Values.Count == l.Values.Count && !lists[j].Values.SequenceEqual(l.Values))
                { l.Parallel = lists[j].Values; break; }
        }
        return lists;
    }

    /// <summary>A piece of a recipe: a literal (no dimension, one value) or the values of a dimension.</summary>
    private sealed class Piece
    {
        public string What = "";
        public List<string> Values = new();
        public string? Dimension;   // null for a literal; the static list's name, or "row of <object>" for a table column
        public bool Repeat;         // what a REPEATER answers: one or more entries of its lists, glued
        public string? OpenType;    // not followed, but a call's answer on an object of this type: a text, not a list
        public bool OfTexts;        // a literal joined from literals each a text of the game
    }

    /// <summary>
    /// The methods that give back an ELEMENT of static lists (`element of (… static L)`): method → the entries of every static list
    /// it reads an element of, in the order met. A switch choosing the list by a kind is one list of all those entries.
    /// </summary>
    private Dictionary<string, List<string>> Returners()
    {
        if (_returners != null) return _returners;
        _returners = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var (method, returns) in _facts.Returns)
        {
            if (!returns.Keys.Any(o => o.StartsWith("element of (", StringComparison.Ordinal) && ListNamed(o) != null)) continue;
            var read = _facts.Calls.Where(c => c.In == method && c.Callee.EndsWith("List`1::get_Item", StringComparison.Ordinal) && c.Arguments.Count > 0)
                .Select(c => FieldOf(c.Arguments[0])).Where(l => l != null)
                .Concat(returns.Keys.Where(o => o.StartsWith("element of (", StringComparison.Ordinal)).Select(ListNamed).Where(l => l != null))
                .Distinct().Where(l => _staticLists.ContainsKey(l!)).ToList();
            if (read.Count == 0) continue;
            _returners[method] = read.SelectMany(l => _staticLists[l!]).Distinct(StringComparer.Ordinal).ToList();
        }
        return _returners;
    }

    /// <summary>
    /// The methods that build a string IN A LOOP from list entries: `s = Concat(s, entry.positiveName)`. Seen in the code as a
    /// Concat whose first argument is the answer of an earlier Concat of the same method holding a list piece too, the loop's
    /// previous turn; its entries: every list piece those Concat take. Method → (its lists' fields, their entries).
    /// </summary>
    private Dictionary<string, (List<string> Fields, List<string> Values)> Repeaters()
    {
        var f = _facts;
        var found = new Dictionary<string, (List<string>, List<string>)>(StringComparer.Ordinal);
        Piece? ListPiece(string a)
        {
            var one = PieceOf(a, -1, new HashSet<int>(), null);
            return one.Count == 1 && one[0]?.Dimension != null ? one[0] : null;
        }
        foreach (var g in Enumerable.Range(0, f.Calls.Count).Where(c => f.Calls[c].Callee == "System.String::Concat" && f.Calls[c].Arguments.Count == 2)
                     .GroupBy(c => f.Calls[c].In))
        {
            bool loops = false;
            var fields = new List<string>();
            var values = new List<string>();
            foreach (int c in g)
            {
                var (_, method, args, from) = f.Calls[c];
                if (ListPiece(args[1]) is not Piece p) continue;
                bool start = Literal(args[0]) == "";
                bool turn = from[0] >= 0 && f.Calls[from[0]].Callee == "System.String::Concat" && f.Calls[from[0]].In == method
                    && f.Calls[from[0]].Arguments.Count == 2 && ListPiece(f.Calls[from[0]].Arguments[1]) != null;
                if (!start && !turn) continue;
                loops |= turn;
                string field = p.What.Trim('[', ']');
                if (!fields.Contains(field)) { fields.Add(field); values.AddRange(p.Values); }
            }
            // every list the method DRAWS from (`RandomRange(0, items of (L))`, `L[i]`): the walk keeps the origin of the first path
            // at a join, so code shared by two branches names one list only; the lists the method reads are what its glued entries
            // come from
            if (loops)
                foreach (var (_, _, args, _) in f.Calls.Where(k => k.In == g.Key))
                    foreach (string a in args)
                    {
                        var drawn = Regex.Match(a, @"^(?:items of \()?([\w.`/+<>]+\.\w+) of \(");
                        string? list = drawn.Success ? drawn.Groups[1].Value : Regex.Match(a, @"^static ([\w.`/+<>]+)$") is { Success: true } st ? st.Groups[1].Value : null;
                        if (list != null && _staticLists.TryGetValue(list, out var entries) && !fields.Contains(list)) { fields.Add(list); values.AddRange(entries); }
                    }
            if (loops) found[g.Key] = (fields, values.Distinct(StringComparer.Ordinal).ToList());
        }
        return found.ToDictionary(p => p.Key, p => (p.Value.Item1, p.Value.Item2), StringComparer.Ordinal);
    }

    /// <summary>The pieces of a Concat call, a nested Concat unfolded into its own; null for a piece not followed.</summary>
    private List<Piece?> Unfold(int call, HashSet<int> seen, Dictionary<string, (List<string> Fields, List<string> Values)>? repeaters)
    {
        var result = new List<Piece?>();
        if (!seen.Add(call)) { result.Add(null); return result; }
        var (_, _, args, from) = _facts.Calls[call];
        for (int i = 0; i < args.Count; i++) result.AddRange(PieceOf(args[i], from[i], seen, repeaters));
        return result;
    }

    /// <summary>A piece of a FRAME: a literal's text (with the literal it is cut from, the unit the routing judged), or a hole — an argument's origin and the call that answered it.</summary>
    private sealed class Seg
    {
        public string? Text;
        public string? Unit;
        public string? Arg;
        public int From = -1;
        public bool FromHole;      // a Format's hole the code fills with this literal
    }

    /// <summary>
    /// What a Format or a Concat writes, in order: its literals, and a hole for each argument — a nested Concat or Format unfolded
    /// in place (the text is the same), an array's cells in order, a static field the code only ever writes from one literal taken
    /// as that literal. Null when the call is not one of those.
    /// </summary>
    private List<Seg>? FrameOfCall(int call, HashSet<int> seen, HashSet<string> arrays, string? handed = null, SortedDictionary<int, (string Origin, int From)>? filling = null)
    {
        if (!seen.Add(call)) return null;
        var (callee, _, args, from) = _facts.Calls[call];
        int From(int k) => k < from.Count ? from[k] : -1;
        if (callee == "System.String::Concat")
        {
            var frame = new List<Seg>();
            for (int k = 0; k < args.Count; k++) frame.AddRange(FrameOf(args[k], From(k), seen, arrays, call, args[k] == handed ? filling : null));
            return frame;
        }
        if (callee != "System.String::Format" || args.Count < 2 || Literal(args[0]) is not string format) return null;
        // the holes' arguments: those of the call, or the cells of the `object[]` it is handed (four holes or more)
        var holes = Enumerable.Range(1, args.Count - 1).Select(k => (Arg: args[k], From: From(k))).ToList();
        if (holes.Count == 1 && (holes[0].Arg == handed && filling != null ? filling : _facts.CellsAt(call, holes[0].Arg)) is { } boxed && Regex.IsMatch(format, @"\{[1-9]"))
            holes = Enumerable.Range(0, boxed.Count == 0 ? 0 : boxed.Keys.Max() + 1)
                .Select(k => boxed.TryGetValue(k, out var cell) ? (cell.Origin, cell.From) : ("?", -1)).ToList();
        var result = new List<Seg>();
        int at = 0;
        foreach (Match m in Regex.Matches(format, @"\{([0-9]+)(?:[:,][^}]*)?\}"))
        {
            if (m.Index > at) result.Add(new Seg { Text = format.Substring(at, m.Index - at), Unit = format });
            at = m.Index + m.Length;
            int i = int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            if (i >= holes.Count) result.Add(new Seg { Arg = "?" });
            else
            {
                var filled = FrameOf(holes[i].Arg, holes[i].From, seen, arrays);
                foreach (var g in filled) if (g.Text != null) g.FromHole = true;
                result.AddRange(filled);
            }
        }
        if (at < format.Length) result.Add(new Seg { Text = format.Substring(at), Unit = format });
        return result;
    }

    /// <param name="call">the call this argument is handed to: an array's cells as they stood at it</param>
    private List<Seg> FrameOf(string arg, int from, HashSet<int> seen, HashSet<string> arrays, int call = -1, SortedDictionary<int, (string Origin, int From)>? filling = null)
    {
        if (Literal(arg) is string lit) return new List<Seg> { new Seg { Text = lit, Unit = lit } };
        if (Constant(arg) is string constant) return new List<Seg> { new Seg { Text = constant, Unit = constant } };
        // a nested Concat or Format, and a method whose ONE answer is a Concat or a Format it makes: that frame, in place — the
        // text is the same. Two answers (a branch per case) are not one frame. Unfolded only when the frame says more than the
        // hole (Unfolds); else it stays one hole, a text the mod translates whole (`[!T*k]`), rather than a line lost.
        int inner = from >= 0 && (arg.StartsWith("return of System.String::Concat", StringComparison.Ordinal) || arg.StartsWith("return of System.String::Format", StringComparison.Ordinal))
            ? from : MadeBy(arg) ?? -1;
        if (inner >= 0 && !LoopTurn(inner) && FrameOfCall(inner, new HashSet<int>(seen), new HashSet<string>(arrays, StringComparer.Ordinal)) is List<Seg> unfolded
            && Unfolds(unfolded)) { seen.UnionWith(new[] { inner }); return unfolded; }
        // an array whose cell holds the array itself (or one holding it) is a hole, not unfolded again
        if ((filling ?? _facts.CellsAt(call, arg)) is { } cells && arrays.Add(arg))
        {
            var frame = new List<Seg>();
            for (int c = 0; c <= cells.Keys.Max(); c++)
                frame.AddRange(cells.TryGetValue(c, out var cell) ? FrameOf(cell.Origin, cell.From, seen, arrays) : new List<Seg> { new Seg { Arg = "?" } });
            return frame;
        }
        return new List<Seg> { new Seg { Arg = arg, From = from } };
    }

    /// <summary>Whether the call that made a number is a `ToString` whose format writes a `+` before a positive value.</summary>
    private bool SignedFormat(int from)
    {
        if (from < 0) return false;
        var (callee, _, args, _) = _facts.Calls[from];
        if (!callee.EndsWith("::ToString", StringComparison.Ordinal)) return false;
        return args.Select(Literal).FirstOrDefault(l => l != null) is string format && format.Split(';')[0].TrimSpacesStart().StartsWith("+", StringComparison.Ordinal);
    }

    /// <summary>A number the code passes (`new System.Int32`, `int 5`, a float) or writes as text (`Int32::ToString()`).</summary>
    private static bool IsNumber(string arg) =>
        Regex.IsMatch(arg, @"^(?:new System\.(?:U?Int[0-9]+|Single|Double|Decimal)\b|int -?[0-9]+$|float |return of System\.(?:U?Int[0-9]+|Single|Double|Decimal)::ToString\()");

    private enum HoleKind { Lost, Number, List, Text }

    /// <summary>What a frame's hole is to a line: a number, a list's entry, a text of an object, or nothing it can hold.</summary>
    private HoleKind KindOf(Seg g) => IsNumber(g.Arg!) ? HoleKind.Number
        : PieceOf(g.Arg!, g.From, new HashSet<int>(), _repeaters) is { Count: 1 } p && p[0] != null
            ? p[0]!.OpenType != null ? HoleKind.Text : p[0]!.Dimension != null && !p[0]!.Repeat ? HoleKind.List : HoleKind.Lost
            : HoleKind.Lost;

    /// <summary>
    /// Whether a frame unfolded in place of one hole can be a line's: every hole of it one a line holds, and no two TEXTS touching
    /// — `[!T*0][!T*1]` cannot be cut where the game glued them, where the whole name, one text, is translated by the mod as it stands.
    /// </summary>
    private bool Unfolds(List<Seg> frame)
    {
        var kinds = new List<HoleKind?>();
        foreach (var g in frame)
        {
            if (g.Text == "") continue;
            kinds.Add(g.Text != null ? null : KindOf(g));
        }
        if (kinds.Any(k => k == HoleKind.Lost)) return false;
        for (int k = 1; k < kinds.Count; k++) if (kinds[k] == HoleKind.Text && kinds[k - 1] == HoleKind.Text) return false;
        return true;
    }

    /// <summary>A Concat made in a LOOP's turn: one of its pieces is the answer of the same Concat, made at the same place on the previous turn — how many turns the game makes is not in the code.</summary>
    private bool LoopTurn(int call)
    {
        if (!_facts.CallSites.TryGetValue(call, out var at)) return false;
        // what feeds it: its arguments' calls, and the calls written into the cells of the array it takes (`Concat(string[])`)
        var fed = _facts.Calls[call].From.Concat(_facts.Calls[call].Arguments
            .SelectMany(a => _facts.ArrayStores.TryGetValue(a, out var cells) ? cells.Values.Select(c => c.From) : Enumerable.Empty<int>()));
        return fed.Any(x => x >= 0 && x != call && _facts.CallSites.TryGetValue(x, out var fat) && fat == at);
    }

    /// <summary>The Concat or Format a method's answer (`return of T::M(…)`) always is: the one call it gives back, every answer it gives being that call's; else null.</summary>
    private int? MadeBy(string arg)
    {
        var r = Regex.Match(arg, @"^return of ([\w.`/+<>]+::[\w.<>`]+)\(");
        if (!r.Success || r.Groups[1].Value.StartsWith("System.String::", StringComparison.Ordinal)) return null;
        string method = r.Groups[1].Value;
        if (!_facts.ReturnCalls.TryGetValue(method, out var calls) || calls.Count != 1) return null;
        int call = calls.First();
        string callee = _facts.Calls[call].Callee;
        if (callee is not ("System.String::Concat" or "System.String::Format")) return null;
        // every other answer the method gives is that call's too
        if (_facts.Returns.TryGetValue(method, out var returns) && returns.Keys.Any(o => !o.StartsWith("return of " + callee, StringComparison.Ordinal))) return null;
        return call;
    }

    /// <summary>The field an origin is (`static T.f`, `T.f of (…)`), named `T.f`; null when it is not a field.</summary>
    private static string? FieldOf(string origin)
    {
        var m = Regex.Match(origin, @"^(?:static )?([\w.`/+<>]+\.\w+)(?: of \(.*\))?$");
        return m.Success && !origin.StartsWith("return of ", StringComparison.Ordinal) && !origin.StartsWith("element of ", StringComparison.Ordinal) ? m.Groups[1].Value : null;
    }

    /// <summary>The list an element is read from (`element of (… static L)`, `element of (items of (T.f of (…)))`), or null.</summary>
    private static string? ListNamed(string element)
    {
        var s = Regex.Match(element, @"static ([\w.`/+<>]+)\)*$");
        if (s.Success) return s.Groups[1].Value;
        // a list field of an object, read through its items or straight (`element of (T.f of (this T))`, the indexer)
        var f = Regex.Match(element, @"^element of \((?:items of \()?([\w.`/+<>]+\.\w+) of \(");
        return f.Success ? f.Groups[1].Value : null;
    }

    /// <summary>The entries a set of origins hold when EACH of them is a list and all are the same one; else null.</summary>
    private List<string>? OneList(List<string> origins)
    {
        HashSet<string>? first = null;
        foreach (string o in origins)
        {
            if (OriginValues(new[] { o }, new HashSet<string>(StringComparer.Ordinal)) is not List<string> values) return null;
            var set = new HashSet<string>(values, StringComparer.Ordinal);
            if (first == null) first = set;
            else if (!first.SetEquals(set)) return null;
        }
        return first?.ToList();
    }

    private List<string>? FieldValues(string field) =>
        _facts.WrittenFrom.TryGetValue(field, out var writes)
            ? OriginValues(writes.Keys.Select(Origin), new HashSet<string>(StringComparer.Ordinal) { field })
            : SerializedOf(field);

    /// <summary>
    /// A field the code never writes is one Unity loads from the assets: its values are those serialized for that type and field,
    /// in every list of that type. Keyed by short names, as the asset templates write them; null when none.
    /// </summary>
    private List<string>? SerializedOf(string field)
    {
        int dot = field.LastIndexOf('.');
        if (dot <= 0) return null;
        string type = field.Substring(0, dot);
        type = type.Substring(Math.Max(type.LastIndexOf('.'), Math.Max(type.LastIndexOf('/'), type.LastIndexOf('+'))) + 1);
        return _serialized.TryGetValue(type + field.Substring(dot), out var values) && values.Count > 0 ? values : null;
    }

    /// <summary>The texts a set of origins can be: literals, the entries of the lists they are elements of or answers of, a field's own values — null when no list is among them.</summary>
    private List<string>? OriginValues(IEnumerable<string> origins, HashSet<string> fieldsSeen)
    {
        var values = new List<string>();
        bool listed = false;
        foreach (string origin in origins.Distinct(StringComparer.Ordinal))
        {
            if (Literal(origin) is string lit) { values.Add(lit); continue; }
            var r = Regex.Match(origin, @"^return of ([\w.`/+<>]+::\w+)\(");
            if (r.Success && Returners().TryGetValue(r.Groups[1].Value, out var returned)) { values.AddRange(returned); listed = true; continue; }
            if (origin.StartsWith("element of (", StringComparison.Ordinal) && ListNamed(origin) is string l && _staticLists.TryGetValue(l, out var entries)) { values.AddRange(entries); listed = true; continue; }
            // an argument (`argument "_name" of ObstacleData::.ctor`): what its callers pass it, once
            if (origin.StartsWith("argument \"", StringComparison.Ordinal))
            {
                if (fieldsSeen.Add(origin) && _facts.PassedFrom.TryGetValue(origin, out var passed)
                    && OriginValues(passed.Keys.Select(Origin), fieldsSeen) is List<string> given) { values.AddRange(given); listed = true; }
                continue;
            }
            // a field: what is written into it, once — or, never written by the code, what the assets hold for it
            if (FieldOf(origin) is string f && fieldsSeen.Add(f))
            {
                if (_facts.WrittenFrom.TryGetValue(f, out var writes))
                {
                    if (OriginValues(writes.Keys.Select(Origin), fieldsSeen) is List<string> held) { values.AddRange(held); listed = true; }
                }
                else if (SerializedOf(f) is List<string> stored) { values.AddRange(stored); listed = true; }
            }
        }
        return listed ? values.Where(v => v.Length > 0).Distinct(StringComparer.Ordinal).ToList() : null;
    }

    /// <summary>The literal a static field holds when every write of it the code makes is that one literal; else null.</summary>
    private string? Constant(string arg)
    {
        if (!arg.StartsWith("static ", StringComparison.Ordinal) || !_facts.WrittenFrom.TryGetValue(arg, out var writes)) return null;
        var origins = writes.Keys.Select(Origin).Distinct(StringComparer.Ordinal).ToList();
        return origins.Count == 1 ? Literal(origins[0]) : null;
    }

    /// <summary>The piece(s) one argument of a Concat is: a literal, a nested Concat's pieces, a list, a repeater's answer, a call's answer on an object (open), or null — not followed.</summary>
    private List<Piece?> PieceOf(string a, int from, HashSet<int> seen, Dictionary<string, (List<string> Fields, List<string> Values)>? repeaters)
    {
        var f = _facts;
        if (Literal(a) is string lit) return new List<Piece?> { new Piece { What = Str(lit), Values = new List<string> { lit } } };
        if (a.StartsWith("return of System.String::Concat", StringComparison.Ordinal) && from >= 0 && f.Calls[from].Callee == "System.String::Concat")
            return Unfold(from, seen, repeaters);
        if (a.StartsWith("element of (", StringComparison.Ordinal) && ListNamed(a) is string listName && _staticLists.TryGetValue(listName, out var items))
            return new List<Piece?> { new Piece { What = $"[{listName}]", Values = items, Dimension = listName } };
        var fm = Regex.Match(a, @"^([\w.`/+]+)\.(\w+) of \((.*)\)$");
        if (fm.Success && _columns.TryGetValue($"{fm.Groups[1].Value}.{fm.Groups[2].Value}", out var rows))
            return new List<Piece?> { new Piece { What = $"[{fm.Groups[1].Value}.{fm.Groups[2].Value}]", Values = rows, Dimension = "row of " + fm.Groups[3].Value } };
        // a field of an object no table column fills: what the code writes into it (its callers' lists, its literals) or, never
        // written, what the assets hold for it
        if (fm.Success && FieldValues($"{fm.Groups[1].Value}.{fm.Groups[2].Value}") is List<string> fieldHeld)
            return new List<Piece?> { new Piece { What = $"[{fm.Groups[2].Value}]", Values = fieldHeld, Dimension = $"field {fm.Groups[1].Value}.{fm.Groups[2].Value}" } };
        // an ARGUMENT of a method: what its callers pass it, when lists are among them — every origin giving the SAME entries: a
        // helper every screen passes its own words to is no list
        var argument = Regex.Match(a, @"^argument ""(\w+)"" of ([\w.`/+<>]+::[\w.<>`]+)$");
        if (argument.Success && f.PassedFrom.TryGetValue(a, out var passed)
            && OneList(passed.Keys.Select(Origin).Distinct(StringComparer.Ordinal).ToList()) is List<string> passedValues)
            return new List<Piece?> { new Piece { What = $"[{argument.Groups[1].Value}]", Values = passedValues, Dimension = a } };
        // a PIECE of a list's entries the code cuts with constant bounds (`GetForceName().Substring(0, 2)`): the entries cut the
        // same way, a list of its own. The cut is the game's own (.NET's Substring, by UTF-16 unit); an entry too short for it is
        // left out, as the game would throw on it.
        if (a.StartsWith("return of System.String::Substring(", StringComparison.Ordinal) && from >= 0 && f.Calls[from].Callee == "System.String::Substring")
        {
            var cut = f.Calls[from];
            // a constant too large for a string's index (a register the walk read as a number) is no bound
            int? Bound(int k) => k < cut.Arguments.Count && Regex.Match(cut.Arguments[k], @"^int ([0-9]+)$") is { Success: true } b && int.TryParse(b.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture, out int n) ? n : null;
            if (cut.Arguments.Count >= 2 && Bound(1) is int start && (cut.Arguments.Count == 2 || Bound(2) is int))
            {
                int? length = cut.Arguments.Count > 2 ? Bound(2) : null;
                var whole = PieceOf(cut.Arguments[0], cut.From.Count > 0 ? cut.From[0] : -1, seen, repeaters);
                if (whole is { Count: 1 } && whole[0] is { Dimension: not null, Repeat: false } list)
                {
                    var cutValues = list.Values.Select(v => length is int n ? (v.Length >= start + n ? v.Substring(start, n) : null) : (v.Length >= start ? v.Substring(start) : null)).ToList();
                    if (cutValues.Any(v => !string.IsNullOrEmpty(v)))
                        return new List<Piece?> { new Piece { What = $"[{list.What.Trim('[', ']')}Cut{start}{(length is int ln ? "_" + ln : "")}]", Values = cutValues.Select(v => v ?? "").ToList(), Dimension = $"cut {start},{length} of {list.Dimension}" } };
                }
            }
            return new List<Piece?> { null };
        }
        // a call's answer: a repeater's (its lists' entries, one or more), else a text of the object it is asked of
        var r = Regex.Match(a, @"^return of ([\w.`/+<>]+)::(\w+)\((?:…(?:@[0-9A-F]+)?)?\)(?: of \((.*)\))?$");
        if (r.Success && repeaters != null)
        {
            string method = $"{r.Groups[1].Value}::{r.Groups[2].Value}";
            if (repeaters.TryGetValue(method, out var rep))
                return new List<Piece?> { new Piece { What = $"[{r.Groups[2].Value}*]", Values = rep.Values, Dimension = "repeat of " + method, Repeat = true } };
            // a method that ANSWERS an element of static lists: a list itself, the union of the lists it reads
            if (Returners().TryGetValue(method, out var returned))
                return new List<Piece?> { new Piece { What = $"[{r.Groups[2].Value}]", Values = returned, Dimension = "answer of " + method } };
            // a method that answers a FIELD of its object (`HeroData::HeroFamilyName()` → `heroFamilyName`): what the code writes
            // into that field, when it writes list entries into it — the entries of those lists and the literals; a writer of
            // another kind adds nothing, and the slot then takes only the entries listed
            if (f.Returns.TryGetValue(method, out var answers) && answers.Count == 1 && FieldOf(answers.Keys.First()) is string answered
                && FieldValues(answered) is List<string> held)
                return new List<Piece?> { new Piece { What = $"[{answered.Split('.').Last()}]", Values = held, Dimension = "field " + answered } };
            return new List<Piece?> { new Piece { What = $"[{method}]", Values = new List<string>(), OpenType = r.Groups[1].Value } };
        }
        return new List<Piece?> { null };
    }
}
