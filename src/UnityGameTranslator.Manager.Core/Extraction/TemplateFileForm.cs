using System.Text.RegularExpressions;
using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>The fields of the format 2 an entry's line takes from the templates: the writings of the entry, what each template takes from it, and the class it gives in each.</summary>
public sealed record EntryFormFields(IReadOnlyList<KeyValuePair<string, string>>? Forms, IReadOnlyList<KeyValuePair<string, LineUse>>? Use, IReadOnlyList<KeyValuePair<string, string>>? Class);

/// <summary>A template's line as the file holds it: its key, its translation written as slots with no form in them, and the oracle that says how it was reached.</summary>
public sealed record TemplateLineForm(string Key, string Value, string Oracle);

/// <summary>What the induction hands the file.</summary>
/// <param name="Entries">By entry (a line of the file): the fields it takes. An entry with none is not here.</param>
/// <param name="Templates">The templates' lines, in the order they were induced.</param>
/// <param name="Lists">The lists, by name, in the order the templates read them.</param>
/// <param name="Notes">What the writing decided that a person may want to read.</param>
public sealed record TemplateFileLines(IReadOnlyDictionary<string, EntryFormFields> Entries, IReadOnlyList<TemplateLineForm> Templates, IReadOnlyList<KeyValuePair<string, ColdList>> Lists, IReadOnlyList<string> Notes);

/// <summary>
/// THE FILE'S SHAPE OF WHAT THE INDUCTION FOUND (format 2). The induction works in the prototype's shape — a form's id, an entry, its text; a template's id, a noun, its class — and the file
/// holds it differently: an ENTRY'S line lists its writings once each (`forms`, ids `f1`, `f2`…; its own text is `0` and never listed), says what each TEMPLATE takes from it (`use`: a form, or one per
/// class) and the class it gives in each (`class`); a TEMPLATE'S line carries its slots with no form in them (`[!L*a]`, `[!L*a=b]`) and its oracle. The lists keep only their entries, field and join.
/// Each template is known by its id (<see cref="TemplateIds"/>), a hash of its key.
///
/// Nothing is invented and nothing is lost silently: what the file has no place for is said (<see cref="TemplateFileLines.Notes"/>).
/// </summary>
public static class TemplateFileForm
{
    private static readonly Regex Slot = new(@"\[!L\*([^\]:=*]+)(\*)?(?::([^\]=]+))?(?:=([^\]]+))?\]", RegexOptions.Compiled);

    /// <param name="templates">The templates in the order the induction numbered them (a form `t4` is the fifth), their keys as the file keeps them.</param>
    /// <param name="induced">What the induction made.</param>
    /// <param name="ownText">The line of the file for an entry (its translation), or null when the file holds none.</param>
    public static TemplateFileLines Of(IReadOnlyList<RecipeTemplate> templates, InducedTemplates induced, Func<string, string?> ownText)
    {
        var notes = new List<string>();
        var tid = templates.Select(t => TemplateIds.Of(t.Key)).ToList();
        string TemplateOfOld(string oldId) => oldId.Length > 1 && oldId[0] == 't' && int.TryParse(oldId.AsSpan(1), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int n) && n < tid.Count ? tid[n] : throw new InvalidOperationException("a form names a template the induction did not number: " + oldId);

        var lists = induced.Lists.InOrder.ToList();
        var byName = induced.Lists.By;

        // the forms of each entry: its writings, once each, as `fN` in the ordinal order of their old ids; the entry's own text is `0`
        var entriesWithForms = lists.SelectMany(l => l.Value.Forms.Values.SelectMany(m => m.Keys)).Distinct(StringComparer.Ordinal).ToList();
        var lacking = entriesWithForms.Where(e => ownText(e) is null).ToList();
        if (lacking.Count > 0)
            notes.Add($"{lacking.Count} entries hold forms and are no line of the file: their forms have no line to be written on and are left out ({string.Join(", ", lacking.Take(5))})");
        var carried = new HashSet<string>(entriesWithForms.Where(e => ownText(e) is not null), StringComparer.Ordinal);

        var refOf = new Dictionary<(string List, string Old, string Entry), string>();
        var entryForms = new Dictionary<string, List<KeyValuePair<string, string>>>(StringComparer.Ordinal);
        foreach (var entry in entriesWithForms.Where(carried.Contains))
        {
            string own = ownText(entry)!;
            var mine = new List<KeyValuePair<string, string>>();
            var byText = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (oldId, list, text) in lists.SelectMany(l => l.Value.Forms.Where(f => f.Value.ContainsKey(entry)).Select(f => (Old: f.Key, List: l.Key, Text: f.Value[entry])))
                         .OrderBy(x => x.Old, StringComparer.Ordinal).ThenBy(x => x.List, StringComparer.Ordinal))
            {
                string id;
                if (text == own) id = "0";
                else if (!byText.TryGetValue(text, out id!)) { id = "f" + (mine.Count + 1); mine.Add(new KeyValuePair<string, string>(id, text)); byText[text] = id; }
                refOf[(list, oldId, entry)] = id;
            }
            if (mine.Count > 0) entryForms[entry] = mine;
        }

        // the templates' lines: slots without their form, and what each entry takes from the template
        var use = new Dictionary<(string Entry, string Tid), List<(string List, LineUse Use)>>();
        var useOrder = new List<(string Entry, string Tid)>();
        var rewritten = new Dictionary<string, string>(StringComparer.Ordinal);
        void SetUse(string entry, string template, string list, LineUse wanted)
        {
            var key = (entry, template);
            if (!use.TryGetValue(key, out var held)) { use[key] = held = new List<(string, LineUse)>(); useOrder.Add(key); }
            if (!held.Any(h => h.List == list)) held.Add((list, wanted));
        }

        var lineOf = induced.Lines.ToDictionary(l => l.Key, l => l.Value, StringComparer.Ordinal);
        for (int ti = 0; ti < templates.Count; ti++)
        {
            string key = templates[ti].Key;
            if (!lineOf.TryGetValue(key, out var v)) continue;
            rewritten[key] = Slot.Replace(v, m => "[!L*" + m.Groups[1].Value + m.Groups[2].Value + (m.Groups[4].Success ? "=" + m.Groups[4].Value : "") + "]");
            foreach (Match m in Slot.Matches(v))
            {
                if (!m.Groups[3].Success) continue;
                string name = m.Groups[1].Value, form = m.Groups[3].Value;
                if (!byName.TryGetValue(name, out var l)) throw new InvalidOperationException($"a slot names a list the file does not hold: {name}");
                var entries = l.Forms.Where(f => f.Key == form || f.Key.StartsWith(form + ".", StringComparison.Ordinal)).SelectMany(f => f.Value.Keys).Distinct(StringComparer.Ordinal);
                foreach (var e in entries.Where(carried.Contains))
                {
                    if (m.Groups[4].Success)
                    {
                        var byClass = l.Forms.Where(f => f.Key.StartsWith(form + ".", StringComparison.Ordinal) && f.Value.ContainsKey(e))
                            .Select(f => new KeyValuePair<string, string>(f.Key.Substring(form.Length + 1), refOf[(name, f.Key, e)])).OrderBy(x => x.Key, StringComparer.Ordinal).ToList();
                        if (byClass.Count > 0) { SetUse(e, tid[ti], name, new LineUse { ByClass = byClass }); continue; }
                    }
                    if (l.Forms.TryGetValue(form, out var plain) && plain.ContainsKey(e)) SetUse(e, tid[ti], name, new LineUse { Form = refOf[(name, form, e)] });
                }
            }
        }

        // the class an entry gives in a template
        var classOf = new Dictionary<(string Entry, string Tid), string>();
        var classOrder = new List<(string Entry, string Tid)>();
        foreach (var (name, l) in lists)
            foreach (var (oldTemplate, perEntry) in l.Agree)
                foreach (var (e, cls) in perEntry)
                {
                    var key = (e, TemplateOfOld(oldTemplate));
                    if (classOf.TryGetValue(key, out var was))
                    {
                        if (was != cls) notes.Add($"the entry \"{e}\" gives two classes in one template ({was} / {cls}): the first is kept");
                    }
                    else { classOf[key] = cls; classOrder.Add(key); }
                }

        // what each entry's line takes: a template's use of it (the key of the whole template when every list wants the same, the key of a list where two lists of one template want two forms)
        string Show(LineUse u) => u.ByClass is { } bc ? string.Join(",", bc.Select(x => x.Key + "=" + x.Value)) : u.Form ?? "";
        var useBy = new Dictionary<string, List<KeyValuePair<string, LineUse>>>(StringComparer.Ordinal);
        foreach (var key in useOrder)
        {
            var reads = use[key];
            if (!useBy.TryGetValue(key.Entry, out var written)) useBy[key.Entry] = written = new List<KeyValuePair<string, LineUse>>();
            written.Add(new KeyValuePair<string, LineUse>(key.Tid, reads[0].Use));
            foreach (var other in reads.Skip(1).Where(r => Show(r.Use) != Show(reads[0].Use)))
                written.Add(new KeyValuePair<string, LineUse>(TemplateUses.Key(key.Tid, other.List), other.Use));
        }
        var classBy = new Dictionary<string, List<KeyValuePair<string, string>>>(StringComparer.Ordinal);
        foreach (var key in classOrder)
        {
            if (!classBy.TryGetValue(key.Entry, out var held)) classBy[key.Entry] = held = new List<KeyValuePair<string, string>>();
            held.Add(new KeyValuePair<string, string>(key.Tid, classOf[key]));
        }

        var entryFields = new Dictionary<string, EntryFormFields>(StringComparer.Ordinal);
        foreach (var entry in entryForms.Keys.Concat(useBy.Keys).Concat(classBy.Keys).Distinct(StringComparer.Ordinal))
            entryFields[entry] = new EntryFormFields(entryForms.GetValueOrDefault(entry), useBy.GetValueOrDefault(entry), classBy.GetValueOrDefault(entry));

        var templateLines = induced.Lines.Select(l => new TemplateLineForm(l.Key, rewritten.GetValueOrDefault(l.Key, l.Value), induced.Meta.First(p => p.Key == l.Key).Value.Oracle)).ToList();
        var coldLists = lists.Select(p => new KeyValuePair<string, ColdList>(p.Key, new ColdList(p.Value.Values, p.Value.JoinBetween, p.Value.Field, p.Value.Row,
            p.Value.JoinNext switch { "lower" => ListJoin.LowerFirst, "upper" => ListJoin.UpperFirst, _ => null }))).ToList();
        return new TemplateFileLines(entryFields, templateLines, coldLists, notes);
    }
}
