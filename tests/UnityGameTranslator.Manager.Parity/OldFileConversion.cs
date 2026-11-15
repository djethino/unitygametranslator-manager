// BANC, not the product: puts a file the prototype left (the form of `_lists` before the socle: `lists[x].forms`, `agree`, `templates{oracle,…}`) into the
// form of the socle, through the classes the cold chain assembles its own file with (ColdFile.Compose). Not a proof of the Manager's extraction: of what the
// assembly does with real lists, and of the way the old forms become the new ones. Nothing is invented; what the socle has no place for is written in the report.
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Extraction;

internal static class OldFileConversion
{
    private sealed class OldList
    {
        public string Name = "";
        public List<string> Values = new();
        public string? Field, Row, JoinBetween, JoinNext;
        public string? JoinCase => JoinNext switch { "lower" => ListJoin.LowerFirst, "upper" => ListJoin.UpperFirst, _ => null };
        public Dictionary<string, Dictionary<string, string>> Forms = new(StringComparer.Ordinal);   // old form id → entry → text
        public Dictionary<string, Dictionary<string, string>> Agree = new(StringComparer.Ordinal);   // old template id → entry → class
    }

    private static readonly Regex Slot = new(@"\[!L\*([^\]:=*]+)(\*)?(?::([^\]=]+))?(?:=([^\]]+))?\]", RegexOptions.Compiled);

    public static int Convert(string oldPath, string tokensPath, string glossaryPath, string outPath, string reportPath, string mapPath)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var report = new List<string>();
        using var doc = JsonDocument.Parse(File.ReadAllBytes(oldPath));
        var root = doc.RootElement;
        string Str(string name) => root.GetProperty(name).GetString()!;
        var game = root.GetProperty("_game");
        var header = new ColdFileHeader(game.GetProperty("name").GetString()!, game.GetProperty("steam_id").ValueKind == JsonValueKind.Null ? null : game.GetProperty("steam_id").GetString(),
            Str("_source_language"), Str("_target_language"), Str("_uuid"));

        // the lines, in the file's order
        var lines = new List<(string Key, string V, string T)>();
        foreach (var p in root.EnumerateObject())
            if (p.Value.ValueKind == JsonValueKind.Object && p.Value.TryGetProperty("v", out var v) && v.ValueKind == JsonValueKind.String)
                lines.Add((p.Name, v.GetString()!, p.Value.TryGetProperty("t", out var t) ? t.GetString()! : "A"));
        var lineIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < lines.Count; i++) lineIndex[lines[i].Key] = i;

        // the templates, in the order that numbers them (`tN` is the Nth)
        var oldLists = root.GetProperty("_lists");
        var templateKeys = new List<string>();
        var meta = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var p in oldLists.GetProperty("templates").EnumerateObject()) { templateKeys.Add(p.Name); meta[p.Name] = p.Value; }
        var tid = templateKeys.Select(TemplateIds.Of).ToList();
        string TemplateOfOld(string oldId) => oldId.Length > 1 && oldId[0] == 't' && int.TryParse(oldId.AsSpan(1), out int n) && n < tid.Count ? tid[n] : throw new InvalidOperationException("an old template id that numbers no template: " + oldId);
        var isTemplate = templateKeys.ToHashSet(StringComparer.Ordinal);

        var lists = new List<OldList>();
        foreach (var p in oldLists.GetProperty("lists").EnumerateObject())
        {
            var l = new OldList { Name = p.Name };
            foreach (var e in p.Value.GetProperty("values").EnumerateArray()) l.Values.Add(e.GetString()!);
            if (p.Value.TryGetProperty("field", out var f)) l.Field = f.GetString();
            if (p.Value.TryGetProperty("row", out var r)) l.Row = r.GetString();
            if (p.Value.TryGetProperty("join", out var j)) { l.JoinBetween = j.GetProperty("between").GetString(); l.JoinNext = j.TryGetProperty("next", out var nx) ? nx.GetString() : null; }
            if (p.Value.TryGetProperty("forms", out var forms))
                foreach (var fo in forms.EnumerateObject()) l.Forms[fo.Name] = fo.Value.EnumerateObject().ToDictionary(x => x.Name, x => x.Value.GetString()!, StringComparer.Ordinal);
            if (p.Value.TryGetProperty("agree", out var agree))
                foreach (var ag in agree.EnumerateObject()) l.Agree[ag.Name] = ag.Value.EnumerateObject().ToDictionary(x => x.Name, x => x.Value.GetString()!, StringComparer.Ordinal);
            lists.Add(l);
        }
        var listByName = lists.ToDictionary(l => l.Name, StringComparer.Ordinal);

        // COUNT 1: entries that are not a line of the file — where would their forms go?
        var entriesWithForms = lists.SelectMany(l => l.Forms.Values.SelectMany(m => m.Keys)).ToHashSet(StringComparer.Ordinal);
        var noLine = lists.SelectMany(l => l.Values.Where(e => e.Length > 0 && !lineIndex.ContainsKey(e)).Select(e => (l.Name, e))).ToList();
        var formsWithoutLine = entriesWithForms.Where(e => !lineIndex.ContainsKey(e)).ToList();
        report.Add($"COUNT 1: {lists.Sum(l => l.Values.Count(e => e.Length > 0))} entries in lists; {noLine.Count} are no line of the file (in lists: {string.Join(", ", noLine.GroupBy(x => x.Name).Select(g => g.Key + " " + g.Count()))}); entries holding forms that are no line: {formsWithoutLine.Count}");
        if (formsWithoutLine.Count > 0) { File.WriteAllLines(reportPath, report); Console.WriteLine("STOPPED: forms with no line to carry them"); return 3; }
        var collision = TemplateIds.Collision(templateKeys);
        report.Add($"COUNT 3: template ids colliding: {(collision is null ? 0 : 1)}");
        if (collision is { } c) { File.WriteAllLines(reportPath, report); Console.WriteLine("STOPPED: " + c.Words); return 3; }

        // the forms of each entry: its writings, once each, as `fN` in the ordinal order of their old ids; the entry's own text is `0`
        var refOf = new Dictionary<(string List, string Old, string Entry), string>();
        var entryForms = new Dictionary<string, List<KeyValuePair<string, string>>>(StringComparer.Ordinal);
        var mapRows = new List<string> { "list\told form id\tentry\tform id\ttext" };
        foreach (var entry in entriesWithForms.OrderBy(e => lineIndex[e]))
        {
            string own = lines[lineIndex[entry]].V;
            var mine = new List<KeyValuePair<string, string>>();
            var byText = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (oldId, l, text) in lists.SelectMany(l => l.Forms.Where(f => f.Value.ContainsKey(entry)).Select(f => (f.Key, l, f.Value[entry]))).OrderBy(x => x.Key, StringComparer.Ordinal).ThenBy(x => x.l.Name, StringComparer.Ordinal))
            {
                string id;
                if (text == own) id = "0";
                else if (!byText.TryGetValue(text, out id!)) { id = "f" + (mine.Count + 1); mine.Add(new KeyValuePair<string, string>(id, text)); byText[text] = id; }
                refOf[(l.Name, oldId, entry)] = id;
                mapRows.Add($"{l.Name}\t{oldId}\t{entry.Replace("\t", " ").Replace("\n", "\\n")}\t{id}\t{text.Replace("\t", " ").Replace("\n", "\\n")}");
            }
            if (mine.Count > 0) entryForms[entry] = mine;
        }

        // the templates' lines: slots without their form, and what each entry takes from the template
        var use = new Dictionary<(string Entry, string Tid), List<(string List, LineUse Use)>>();
        int conflicts = 0, useConflicts = 0, plainBesideClasses = 0;
        var rewritten = new Dictionary<string, string>(StringComparer.Ordinal);
        // what an entry takes from a template in the slots of one list; the key of the whole template when every list wants the same, the key of a
        // list (`T:LIST`, TemplateUses) where two lists of one template want two forms
        void SetUse(string entry, string template, string list, LineUse wanted)
        {
            var key = (entry, template);
            if (!use.TryGetValue(key, out var held)) use[key] = held = new List<(string, LineUse)>();
            if (!held.Any(h => h.List == list)) held.Add((list, wanted));
        }
        for (int ti = 0; ti < templateKeys.Count; ti++)
        {
            string key = templateKeys[ti];
            if (!lineIndex.TryGetValue(key, out int at)) continue;
            string v = lines[at].V;
            rewritten[key] = Slot.Replace(v, m => "[!L*" + m.Groups[1].Value + m.Groups[2].Value + (m.Groups[4].Success ? "=" + m.Groups[4].Value : "") + "]");
            foreach (Match m in Slot.Matches(v))
            {
                if (!m.Groups[3].Success) continue;
                string name = m.Groups[1].Value, form = m.Groups[3].Value;
                if (!listByName.TryGetValue(name, out var l)) throw new InvalidOperationException($"a slot names a list the file does not hold: {name}");
                var entries = l.Forms.Where(f => f.Key == form || f.Key.StartsWith(form + ".", StringComparison.Ordinal)).SelectMany(f => f.Value.Keys).Distinct(StringComparer.Ordinal);
                foreach (var e in entries)
                {
                    if (m.Groups[4].Success)
                    {
                        var byClass = l.Forms.Where(f => f.Key.StartsWith(form + ".", StringComparison.Ordinal) && f.Value.ContainsKey(e))
                            .Select(f => new KeyValuePair<string, string>(f.Key.Substring(form.Length + 1), refOf[(l.Name, f.Key, e)])).OrderBy(x => x.Key, StringComparer.Ordinal).ToList();
                        if (byClass.Count > 0)
                        {
                            if (l.Forms.TryGetValue(form, out var plain) && plain.ContainsKey(e)) plainBesideClasses++;
                            SetUse(e, tid[ti], name, new LineUse { ByClass = byClass });
                            continue;
                        }
                    }
                    if (l.Forms.TryGetValue(form, out var own) && own.ContainsKey(e)) SetUse(e, tid[ti], name, new LineUse { Form = refOf[(l.Name, form, e)] });
                }
            }
        }
        // the class an entry gives in a template
        var classOf = new Dictionary<(string Entry, string Tid), string>();
        foreach (var l in lists)
            foreach (var (oldTemplate, perEntry) in l.Agree)
                foreach (var (e, cls) in perEntry)
                {
                    var key = (e, TemplateOfOld(oldTemplate));
                    if (classOf.TryGetValue(key, out var was) && was != cls) { conflicts++; report.Add($"CONFLICT: entry \"{e}\" gives two classes in template {key.Item2}: {was} / {cls}"); }
                    else classOf[key] = cls;
                }
        report.Add($"COUNT 2: lists cited with a `:name` form: {string.Join(", ", templateKeys.Where(k => rewritten.ContainsKey(k)).SelectMany(k => Slot.Matches(lines[lineIndex[k]].V).Where(m => m.Groups[3].Value == "name").Select(m => (m.Groups[1].Value, k))).GroupBy(x => x.Item1).Select(g => $"{g.Key} by {g.Select(x => x.k).Distinct().Count()} templates"))}");
        report.Add($"entries with forms: {entryForms.Count}; forms written: {entryForms.Sum(f => f.Value.Count)} (+ {mapRows.Count - 1 - entryForms.Sum(f => f.Value.Count)} old forms that say the entry's own text or another form's text: referenced, not repeated); `use` entries: {use.Count}; `class` entries: {classOf.Count}; an entry whose old plain form is shadowed by its classed forms: {plainBesideClasses}; class conflicts: {conflicts}");
        if (conflicts > 0) { File.WriteAllLines(reportPath, report); Console.WriteLine($"STOPPED: {conflicts} conflicts, see the report"); return 3; }

        // the lines, as the socle's model holds them
        var built = new List<KeyValuePair<string, TranslationLine>>();
        var noOracle = new List<string>();
        string Show(LineUse u) => u.ByClass is { } bc ? string.Join(",", bc.Select(x => x.Key + "=" + x.Value)) : u.Form ?? "";
        var useBy = new Dictionary<string, List<KeyValuePair<string, LineUse>>>(StringComparer.Ordinal);
        int perList = 0;
        foreach (var ((entry, template), reads) in use)
        {
            if (!useBy.TryGetValue(entry, out var written)) useBy[entry] = written = new List<KeyValuePair<string, LineUse>>();
            written.Add(new KeyValuePair<string, LineUse>(template, reads[0].Use));
            // the other lists that want another form say so under their own key
            foreach (var other in reads.Skip(1).Where(r => Show(r.Use) != Show(reads[0].Use)))
            {
                written.Add(new KeyValuePair<string, LineUse>(TemplateUses.Key(template, other.List), other.Use));
                perList++;
            }
        }
        useConflicts = perList;
        var classBy = classOf.GroupBy(x => x.Key.Entry, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Select(x => new KeyValuePair<string, string>(x.Key.Tid, x.Value)).ToList(), StringComparer.Ordinal);
        foreach (var (key, v, t) in lines)
        {
            var line = new TranslationLine(rewritten.TryGetValue(key, out var rv) ? rv : v, t);
            if (isTemplate.Contains(key)) line.Oracle = meta[key].GetProperty("oracle").GetString();
            if (entryForms.TryGetValue(key, out var forms)) line.Forms = forms;
            if (useBy.TryGetValue(key, out var u)) line.Use = u;
            if (classBy.TryGetValue(key, out var cl)) line.Class = cl;
            built.Add(new KeyValuePair<string, TranslationLine>(key, line));
        }
        foreach (var k in templateKeys.Where(k => !lineIndex.ContainsKey(k))) noOracle.Add(k + "  [" + meta[k].GetProperty("oracle").GetString() + "]");

        // the terms: the kept glossary, found in the texts of the file (templates aside)
        var skipped = new List<ColdFileSkip>();
        var notes = new List<string>();
        var glossaryKeys = lines.Select(l => l.Key).Where(k => !isTemplate.Contains(k)).ToList();
        var glossary = GameGlossary.Of(glossaryKeys, RecordedAnswers.ReadGlossary(glossaryPath), TermDelimiters.Find(glossaryKeys, JsonSerializer.Deserialize<List<string>>(File.ReadAllBytes(tokensPath))!)?.Syntax ?? TermSyntax.None);
        var at2 = built.Select((p, i) => (p.Key, i)).ToDictionary(x => x.Key, x => x.i, StringComparer.Ordinal);
        foreach (var term in glossary.Terms)
        {
            if (at2.TryGetValue(term.Key, out int i))
            {
                var line = built[i].Value;
                if (line.Value != term.Word) notes.Add($"the term \"{term.Key}\" is a line that says \"{line.Value}\"; the glossary says \"{term.Word}\": the line's text is kept");
                line.Term = true;
                built[i] = new KeyValuePair<string, TranslationLine>(term.Key, line);
            }
            else built.Add(new KeyValuePair<string, TranslationLine>(term.Key, new TranslationLine(term.Word, ColdFile.MachineTag) { Term = true }));
        }
        report.Add($"terms: {glossary.Terms.Count} marked ({glossary.Terms.Count(t => at2.ContainsKey(t.Key))} were lines already), the glossary holds no word for {glossary.NotKept.Count}, {glossary.NotWritten.Count} of its words are not written by this file");

        var newLists = lists.ToDictionary(l => l.Name, l => new ColdList(l.Values, l.JoinBetween, l.Field, l.Row, l.JoinCase), StringComparer.Ordinal);
        var tokens = JsonSerializer.Deserialize<List<string>>(File.ReadAllBytes(tokensPath))!;
        var variables = root.TryGetProperty("_variables", out var vs)
            ? vs.EnumerateArray().Select(x => new PlayerVariable(x.GetProperty("id").GetInt32(), x.GetProperty("name").GetString()!, x.GetProperty("class").GetString()!, x.GetProperty("path").GetString()!)).ToList()
            : new List<PlayerVariable>();
        var file = ColdFile.Compose(header, built, newLists, tokens, variables, skipped, notes);
        File.WriteAllText(outPath, file.Json);

        report.Add($"FILE: format {file.Format}, {file.Lines.Count} lines (old file: {lines.Count}; added terms: {built.Count - lines.Count}), {newLists.Count} lists, {templateKeys.Count - noOracle.Count} template lines, tokens {tokens.Count}, variables {variables.Count}");
        report.Add($"      lines with forms {file.Lines.Count(l => l.Value.Forms is { Count: > 0 })}, with `use` {file.Lines.Count(l => l.Value.Use is { Count: > 0 })}, with `class` {file.Lines.Count(l => l.Value.Class is { Count: > 0 })}, terms {file.Lines.Count(l => l.Value.Term)}, with an oracle {file.Lines.Count(l => !string.IsNullOrEmpty(l.Value.Oracle))}");
        report.Add($"REFUSED BY THE SOCLE (left out of the file): {file.Skipped.Count}" + (file.Skipped.Count == 0 ? "" : " — " + string.Join("; ", file.Skipped.GroupBy(s => s.Why.Split(':')[0]).Select(g => $"{g.Key} {g.Count()}"))));
        foreach (var s in file.Skipped.Take(20)) report.Add("   refused: " + s.Key.Replace("\n", "\\n") + " — " + s.Why.Replace("\n", "\\n"));
        foreach (var n in file.Notes.Take(10)) report.Add("   note: " + n);
        report.Add("LOST, no place in the socle:");
        foreach (var l in lists.Where(l => l.JoinNext != null && l.JoinCase == null)) report.Add($"   join.next of {l.Name} = \"{l.JoinNext}\": a case the socle has no word for");
        var joinCases = string.Join(", ", lists.Where(l => l.JoinCase != null).Select(l => l.Name + " = " + l.JoinCase));
        report.Add($"CARRIED: join_case on {joinCases}; `use` per list (T:LIST) for {useConflicts} entry/template pairs where two lists of one template want two forms");
        var fields = templateKeys.Where(k => meta[k].TryGetProperty("fields", out _)).Select(k => $"{k} -> {string.Join(",", meta[k].GetProperty("fields").EnumerateArray().Select(x => x.GetString()))}").ToList();
        report.Add($"   the template meta `fields` ({fields.Count}): {string.Join(" | ", fields)}");
        report.Add($"   witnesses / names counts of the templates: {templateKeys.Sum(k => meta[k].TryGetProperty("witnesses", out var w) ? w.GetInt32() : 0)} / {templateKeys.Sum(k => meta[k].TryGetProperty("names", out var n) ? n.GetInt32() : 0)} in {templateKeys.Count} templates");
        report.Add($"   templates with no line, so no place for their oracle ({noOracle.Count}): {string.Join(" | ", noOracle.Take(12))}");
        report.Add($"   every old form id is replaced by an `fN` ({mapRows.Count - 1} rows in the map)");
        report.Add($"TOOL: {sw.Elapsed.TotalSeconds:F1}s, peak {System.Diagnostics.Process.GetCurrentProcess().PeakWorkingSet64 / 1048576} MB");
        File.WriteAllLines(reportPath, report);
        File.WriteAllLines(mapPath, mapRows);
        foreach (var l in report.Where(l => !l.StartsWith("   refused", StringComparison.Ordinal))) Console.WriteLine(l.Length > 300 ? l.Substring(0, 300) + "…" : l);
        return 0;
    }
}
