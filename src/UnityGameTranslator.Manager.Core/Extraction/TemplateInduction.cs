using System.Text.RegularExpressions;
using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>What the induction says of one template: whether its names agreed (`accepted`), were refused (`refused`, written all the same), or it is a line (`line`), a repeated name (`repeated-name`).</summary>
/// <param name="Fields">For a repeated name, the fields its method fills.</param>
public sealed record TemplateMeta(string Oracle, int Witnesses, int Names, IReadOnlyList<string>? Fields = null);

/// <summary>The lists of the file, by name, in the order the templates read them (a name removed leaves the others where they were).</summary>
public sealed class ListBook
{
    private readonly Dictionary<string, InducedList> _by = new(StringComparer.Ordinal);
    private readonly List<string> _order = new();

    public IReadOnlyDictionary<string, InducedList> By => _by;
    public IEnumerable<KeyValuePair<string, InducedList>> InOrder => _order.Select(n => new KeyValuePair<string, InducedList>(n, _by[n]));

    public InducedList? Get(string name) => _by.TryGetValue(name, out var list) ? list : null;

    public void Add(string name, InducedList list) { _by[name] = list; _order.Add(name); }

    public void Remove(string name) { if (_by.Remove(name)) _order.Remove(name); }
}

/// <summary>What inducing the templates made.</summary>
/// <param name="Lists">The lists and what the names show of their entries.</param>
/// <param name="Lines">The written template of each template that has one, in the order they were induced: the key, then the translation written as slots.</param>
/// <param name="Meta">Each template's outcome, by its key, in the order they were induced.</param>
/// <param name="Report">One line each: accepted, refused, the witnesses seen, the noise outvoted.</param>
public sealed record InducedTemplates(ListBook Lists, IReadOnlyList<KeyValuePair<string, string>> Lines, IReadOnlyList<KeyValuePair<string, TemplateMeta>> Meta, IReadOnlyList<string> Report,
                                      int Accepted, int Refused, int Asked);

/// <summary>
/// THE TRANSLATION OF A TEMPLATE, DEDUCED AND NEVER ASKED: the model WRITES whole names from the translations of their pieces (the entries are lines of the file), with what the code says of the name;
/// where each piece falls gives the template, a piece declined is a FORM of its entry. What changes from one name to the next between two pieces is a form of the entry it depends on, and so is the
/// letter case of an entry in a name. The ORACLE: every witness has the same order, and a word that changes depends on the same entry the same way — refused, the template is written all the same, marked.
/// A sample of names (every entry of every list in at least one: as many names as the longest list) keeps the cost to the longest list, never the product.
///
/// Port of the prototype's `TemplateInduction.Run`. Nothing of a language is written here, and no threshold of ours: a majority is MORE THAN HALF of the names concerned.
/// </summary>
public static class TemplateInduction
{
    /// <param name="given">The templates, with the names the file keeps (<see cref="TemplateNames.Apart"/>).</param>
    /// <param name="translated">The translation of an entry (a line of the file), or null.</param>
    /// <param name="askWhole">One question (cache key, system, user) to the whole name written, or null when nobody could answer; the door keeps the answer under its cache key.</param>
    /// <param name="askLine">A line's frame (slots written `[!STR*k]`) and the note saying what the slots hold, to its translation, or null.</param>
    /// <param name="renamed">The templates that took another field's full name for a list (<see cref="TemplateNames.Named.RenamedAt"/>): said in the report where the template is induced.</param>
    public static InducedTemplates Run(IReadOnlyList<RecipeTemplate> given, string language, string game, Func<string, string?> translated, Func<string, string, string, string?> askWhole,
                                       Func<string, string, string?> askLine, IReadOnlyList<(int Template, string Said)>? renamed = null)
    {
        var templates = given.ToList();
        var lists = new ListBook();
        var meta = new List<KeyValuePair<string, TemplateMeta>>();
        var lines = new List<(string Key, string Value)>();
        var report = new List<string>();
        int accepted = 0, refused = 0, asked = 0;

        void SetMeta(string key, TemplateMeta m)
        {
            int at = meta.FindIndex(p => p.Key == key);
            if (at >= 0) meta[at] = new KeyValuePair<string, TemplateMeta>(key, m); else meta.Add(new KeyValuePair<string, TemplateMeta>(key, m));
        }
        int LineAt(string key) => lines.FindIndex(l => l.Key == key);
        void SetLine(string key, string value)
        {
            int at = LineAt(key);
            if (at >= 0) lines[at] = (key, value); else lines.Add((key, value));
        }

        // what the code says of an OPEN template (filled by OpenTemplate), the question of the others built from the template
        var openDescribed = new Dictionary<string, string>(StringComparer.Ordinal);
        string? AskName(RecipeTemplate t, string source, Dictionary<string, string> parts)
        {
            // A FIXED word (a list of one entry) is given as the game writes it, never with its translation alone: what the word becomes in the name is the name's to say
            bool Fixed(string n) => t.Lists.TryGetValue(n, out var l) && l.Values.Count(v => v.Length > 0) == 1;
            var (system, user) = t.OpenType == null
                ? TemplateWitnesses.Question(language, TemplateWitnesses.Described(game, t), source, TemplateKeys.SlotsOf(t.Key).Distinct().Select(n =>
                    Fixed(n) ? (t.Lists[n].Values.First(v => v.Length > 0), "a word of the game itself: translate it as the name needs") : (parts[n], n)))
                : TemplateWitnesses.Question(language, openDescribed[t.Key], source, parts.Select(p => (p.Value, p.Key == "T0" ? "the item's name" : p.Key)));
            // kept apart from the answers to the question that gave the word's translation (the cache is keyed by this)
            return askWhole(TemplateKeys.SlotsOf(t.Key).Any(Fixed) ? source + "\u0001fixed-word" : source, system, user);
        }

        // A LINE the game shows whole (a format's line): its FRAME translated once, each list slot sent as a text the game inserts (`[!STR*k]`), as the mod sends a line holding one, then put back as the slot.
        // The entry shows with its list's name, the same everywhere — what the glossary is for.
        void LineTemplate(RecipeTemplate t)
        {
            // the slots in the key's order: a list's (`[!L*X]`) and a TEXT the code computes (`[!T*k]`)
            var holes = Regex.Matches(t.Key, @"\[!L\*[^\]]+\]|\[!T\*[0-9]+\]").Select(m => m.Value).Distinct().ToList();
            string frame = t.Key;
            for (int k = 0; k < holes.Count; k++) frame = frame.Replace(holes[k], $"[!STR*{k}]");
            // what each slot HOLDS, said to the model: names of its list as the file translates them, a sample spread over the list (the routing's measured size, 8)
            var note = new System.Text.StringBuilder();
            for (int k = 0; k < holes.Count; k++)
            {
                if (holes[k].StartsWith("[!T*", StringComparison.Ordinal)) { note.Append($"- [!STR*{k}] holds a text the game writes in its code (a description, an effect)").Append('\n'); continue; }
                var entries = t.Lists[TemplateKeys.SlotsOf(holes[k]).First()].Values.Where(v => v.Length > 0).Distinct().ToList();
                int n = Math.Min(8, entries.Count);
                var shown = Enumerable.Range(0, n).Select(i => entries[i * entries.Count / n]).Select(e => translated(e) ?? e);
                note.Append($"- [!STR*{k}] holds one name of a list of {entries.Count}, for example: {string.Join(", ", shown)}").Append('\n');
            }
            // a frame with no WORD (tags and slots only) has nothing to translate: written as it is, the slots filled by the mod
            bool wordless = !TemplateWitnesses.HasLetter(Regex.Replace(frame, @"<[^>]*>|\[![A-Za-z]+\*[^\]]*\]", ""));
            string? answer = wordless ? frame : askLine(frame, note.ToString().TrimSpacesEnd());
            asked++;
            bool ok = answer != null && Enumerable.Range(0, holes.Count).All(k => answer.Split($"[!STR*{k}]").Length == 2);
            string? written = null;
            if (ok)
            {
                written = answer!;
                for (int k = 0; k < holes.Count; k++) written = written.Replace($"[!STR*{k}]", holes[k]);
                lines.Add((t.Key, written));
                accepted++;
            }
            else refused++;
            SetMeta(t.Key, new TemplateMeta(ok ? "line" : "refused", 0, 0));
            report.Add(ok ? $"LINE     {t.Key} → {written}  (the frame translated once; {t.Method})"
                          : $"REFUSED  {t.Key}: the frame « {frame} » came back {(answer == null ? "with no answer" : $"without each slot once: « {answer} »")} — no line ({t.Method})");
        }

        // the templates over lists first; those with an open slot (`[!T*0]`, a text of an object) after them: their samples are the names those first ones compose, as the mod will show them
        var writtenOf = new Dictionary<string, (string Written, List<Dictionary<string, string>> Samples)>(StringComparer.Ordinal);
        foreach (int ti in Enumerable.Range(0, templates.Count).OrderBy(k => templates[k].OpenType != null ? 1 : 0))
        {
            var t = templates[ti];
            foreach (var (at, said) in renamed ?? Array.Empty<(int Template, string Said)>()) if (at == ti) report.Add(said);
            foreach (var (name, l) in t.Lists)
                if (lists.Get(name) == null) lists.Add(name, new InducedList { Field = l.Field, Row = l.Row, Values = l.Values.ToList() });
            if (t.OpenType != null) { OpenTemplate(t, ti); continue; }
            if (TemplateKeys.SlotsOf(t.Key).Any(n => n.EndsWith('*'))) { RepeatedNameTemplate(t); continue; }
            if (t.Line) { LineTemplate(t); continue; }
            // ONE list and a WORD (`[!L*SkillLvName]武功`): the word is made a piece of its own for the deduction — a list of one entry — so that the name is asked, cut and voted like any other; the written
            // template gets the word's translation (or the form the names give it) back in its place. Not a LINE: its literals are the line's own words around the entry, not a second piece of a name
            string originalKey = t.Key;
            string? word = null, wordSlot = null;
            if (TemplateKeys.SlotsOf(t.Key).Distinct().Count() == 1 && !t.Line)
            {
                var pieces = Regex.Split(t.Key, @"(\[!L\*[^\]]+\])");
                word = pieces.FirstOrDefault(p => !p.StartsWith("[!L*", StringComparison.Ordinal) && TemplateWitnesses.HasLetter(p) && translated(p) != null);
                if (word != null)
                {
                    // one per template (`w15`): its forms are this template's, and it may stay in the file (an accord)
                    wordSlot = $"w{ti}";
                    var lists1 = new Dictionary<string, TemplateList>(t.Lists, StringComparer.Ordinal)
                        { [wordSlot] = new TemplateList { Field = wordSlot, Row = wordSlot, Values = new List<string> { word } } };
                    t = new RecipeTemplate { Key = t.Key.Replace(word, $"[!L*{wordSlot}]"), Method = t.Method, Lists = lists1 };
                    lists.Add(wordSlot, new InducedList { Field = wordSlot, Row = wordSlot, Values = new List<string> { word } });
                }
            }

            // the slots of one entry (a fixed word): they may vanish from a name (Induce)
            var constants = new HashSet<string>(t.Lists.Where(p => p.Value.Values.Count(v => v.Length > 0) == 1).Select(p => p.Key), StringComparer.Ordinal);
            // the sample: index k of every dimension (lists of one row share it), k up to the longest — every entry once
            var dims = t.Lists.GroupBy(p => p.Value.Row).ToList();
            int longest = dims.Max(g => g.Min(p => p.Value.Values.Count));
            var witnesses = new List<NameWitness>();
            var notWitnesses = new List<string>();
            int names = 0;
            for (int k = 0; k < longest; k++)
            {
                var entries = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var g in dims)
                {
                    int size = g.Min(p => p.Value.Values.Count);
                    foreach (var (name, l) in g) entries[name] = l.Values[k % size];
                }
                if (entries.Values.Any(v => v.Length == 0)) continue;   // a missing cell: no name is made of it
                var parts = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var p in entries) parts[p.Key] = translated(p.Value)!;
                if (entries.Any(p => translated(p.Value) == null)) continue;
                string source = TemplateKeys.Fill(t.Key, entries);
                asked++;
                string? whole = AskName(t, source, parts);
                if (whole == null) continue;
                names++;
                var w = TemplateWitnesses.Induce(whole, parts, constants);
                if (w == null) { notWitnesses.Add($"{source}: « {whole} », pieces « {string.Join(" | ", parts.Values)} »"); continue; }
                w.Source = source; w.Entries = entries;
                witnesses.Add(w);
            }
            // A TIE asks again: an entry whose names split evenly between its two commonest forms gets one more name, until a form leads or no new name can be made of it. Only a tie: an adjective whose form
            // follows the noun splits into many, without a tie to break.
            var asked1 = new HashSet<string>(witnesses.Select(w => w.Source), StringComparer.Ordinal);
            while (true)
            {
                bool more = false;
                foreach (var (slot, l) in t.Lists)
                    foreach (var g in witnesses.GroupBy(w => w.Entries[slot]).Where(g => g.Count() >= 2))
                    {
                        var counts = g.Select(w => { int at = w.Order.IndexOf(slot); return at < 0 ? "" : w.Between[at] + "|" + w.Shown[slot] + "|" + w.Between[at + 1]; })
                            .GroupBy(x => x).Select(x => x.Count()).OrderByDescending(x => x).ToList();
                        if (counts.Count < 2 || counts[0] != counts[1]) continue;
                        // a name not asked yet with this entry: the other dimensions walked from the start
                        var dimOf = dims.First(d => d.Any(p => p.Key == slot));
                        int at0 = l.Values.IndexOf(g.Key);
                        for (int k = 0; k < longest * 4 && !more; k++)
                        {
                            var entries = new Dictionary<string, string>(StringComparer.Ordinal);
                            foreach (var d in dims)
                            {
                                int size = d.Min(p => p.Value.Values.Count);
                                foreach (var (name, dl) in d) entries[name] = dl.Values[d == dimOf ? at0 : (k % size)];
                            }
                            if (entries.Values.Any(v => v.Length == 0)) continue;
                            string source = TemplateKeys.Fill(t.Key, entries);
                            if (!asked1.Add(source)) continue;
                            if (entries.Any(p => translated(p.Value) == null)) continue;
                            var parts = new Dictionary<string, string>(StringComparer.Ordinal);
                            foreach (var p in entries) parts[p.Key] = translated(p.Value)!;
                            asked++;
                            string? whole = AskName(t, source, parts);
                            if (whole == null) continue;
                            names++;
                            more = true;
                            if (TemplateWitnesses.Induce(whole, parts, constants) is { } w) { w.Source = source; w.Entries = entries; witnesses.Add(w); }
                        }
                        if (more) break;
                    }
                if (!more) break;
            }
            string done1 = Deduce(t, ti, witnesses, names, notWitnesses);
            if (word != null)
            {
                // the word back in its place: its form when the names gave it one, else its line — unless it AGREES with the entry (`[!L*w15:t15=EquipLvName]`): then it stays a slot over its one-entry
                // list, kept in the file, the mod taking its form for the entry's class like any slot's. The key: the original
                var fixedForms = lists.Get(wordSlot!)!.Forms;
                done1 = Regex.Replace(done1, $@"\[!L\*{Regex.Escape(wordSlot!)}(?::([^\]=]+))?\]",
                    m => m.Groups[1].Success && fixedForms.TryGetValue(m.Groups[1].Value, out var byWord) && byWord.TryGetValue(word, out var f) ? f : translated(word)!);
                int at = LineAt(t.Key);
                lines[at] = (originalKey, done1);
                // the key's meta moves to the original key, at the end (the order the templates were finished in)
                int metaAt = meta.FindIndex(p => p.Key == t.Key);
                var moved = meta[metaAt].Value;
                meta.RemoveAt(metaAt);
                SetMeta(originalKey, moved);
                if (done1.IndexOf($"[!L*{wordSlot}", StringComparison.Ordinal) < 0) lists.Remove(wordSlot!);
                report.Add($"    the word « {word} » written back: {done1}");
                t = templates[ti];
            }
            writtenOf[t.Key] = (done1, witnesses.Select(w => w.Entries).ToList());
        }

        // a list holding EXACTLY a free name's entries (the 435 family names of `familyName`) holds pieces of names: its slots take the form those entries have in a name, read in the free name's answers,
        // in place of any plain form the template's own names gave. An accord (`:f=other`) is the template's own, kept. Equal sets only: four directions are given names too, and no piece of a name
        var nameLists = templates.Where(t => TemplateKeys.IsFreeName(t.Key) && LineAt(t.Key) >= 0)
            .SelectMany(t => t.Lists.Keys).Distinct().Where(n => lists.Get(n) is { } l && l.Forms.ContainsKey("name"))
            .Select(n => (Values: new HashSet<string>(lists.Get(n)!.Values.Where(v => v.Length > 0), StringComparer.Ordinal), Forms: lists.Get(n)!.Forms["name"])).ToList();
        for (int li = 0; li < lines.Count; li++)
        {
            var (key, written) = lines[li];
            if (TemplateKeys.IsFreeName(key)) continue;
            foreach (string slot in TemplateKeys.SlotsOf(key).Distinct().Where(n => !n.EndsWith('*')))
            {
                var plain = new Regex(@"\[!L\*" + Regex.Escape(slot) + @"(?::[^\]=]+)?\]");
                if (!plain.IsMatch(written) || lists.Get(slot) is not { } own) continue;
                var entries = own.Values.Where(v => v.Length > 0).Distinct().ToList();
                var named = nameLists.FirstOrDefault(n => entries.Count > 1 && n.Values.SetEquals(entries));
                if (named.Forms == null) continue;
                var byName = own.FormsOf("name");
                byName.Clear();
                foreach (var e in entries.Where(e => named.Forms.ContainsKey(e))) byName[e] = named.Forms[e];
                written = plain.Replace(written, $"[!L*{slot}:name]");
                report.Add($"    {key}: « {slot} » is made of a free name's entries — their forms in a name");
            }
            lines[li] = (key, written);
        }
        // two templates can share a key (one text read by two methods): the file holds ONE line for it — the later text, at the place of the first
        var oneEach = new List<KeyValuePair<string, string>>();
        foreach (var (key, value) in lines)
        {
            int at = oneEach.FindIndex(p => p.Key == key);
            if (at >= 0) oneEach[at] = new KeyValuePair<string, string>(key, value); else oneEach.Add(new KeyValuePair<string, string>(key, value));
        }
        return new InducedTemplates(lists, oneEach, meta, report, accepted, refused, asked);

        // A NAME of a list entry and REPEATED entries, no open text (`[!L*familyName][!L*GenerateRandomHeroGivenName*]`): a family name and one or more given-name entries glued — the name the game draws for
        // a hero. An entry of such a list is a PIECE OF A NAME, which a language may write otherwise than the same text as a word of the game. So the whole names are asked with no piece imposed, and what
        // each entry is IN A NAME is read from them: two names sharing their list entry give by their common part the ORDER, the separator and the entry's form, by their differing parts the two repeated
        // entries'; a third another list entry's; a fourth how two repeated entries JOIN. Each kept when more than half the names show it. Forms go to the lists (`forms.name`), the join to the repeated list.
        void RepeatedNameTemplate(RecipeTemplate t)
        {
            var slots = TemplateKeys.SlotsOf(t.Key).Distinct().ToList();
            string rep = slots.Single(n => n.EndsWith('*')).TrimEnd('*');
            var others = slots.Where(n => !n.EndsWith('*')).ToList();
            if (others.Count != 1 || Regex.Replace(t.Key, @"\[!L\*[^\]]+\]", "").Length > 0)
            { report.Add($"REFUSED  {t.Key}: a repeated name of one list and the repeated entries only is read"); refused++; return; }
            string list = others[0];
            var a = t.Lists[list].Values.Where(v => v.Length > 0).Distinct().ToList();
            var b = t.Lists[rep].Values.Where(v => v.Length > 0).Distinct().ToList();
            if (a.Count < 2 || b.Count < 2) { report.Add($"REFUSED  {t.Key}: fewer than two entries in a list"); refused++; return; }
            string described = $"The video game \"{game}\" builds a person's name in its code ({t.Method}) by joining an entry of the list \"{list}\" and one or more entries of the list \"{rep}\":\n"
                + $"- list \"{list}\": {string.Join(", ", a.Take(40))}\n- list \"{rep}\": {string.Join(", ", b.Take(40))}";
            bool listFirst = t.Key.StartsWith($"[!L*{list}]", StringComparison.Ordinal);
            string? Ask(string ea, IEnumerable<string> repeated)
            {
                string glued = string.Concat(repeated), source = listFirst ? ea + glued : glued + ea;
                asked++;
                return askWhole(source + "\u0001name-no-pieces", $"You write the names of characters for a video game in {language}.\n{described}",
                    $"The game shows this name as \"{source}\". Write this name in {language}.\nReply with the name only.");
            }
            var orders = new List<string>();                                              // "list|sep" or "rep|sep" per pair
            var readings = new Dictionary<string, List<string>>(StringComparer.Ordinal);   // "L\u0001entry" → its forms read
            void Read(string side, string entry, string form) { string k = side + "\u0001" + entry; if (!readings.TryGetValue(k, out var l)) readings[k] = l = new List<string>(); l.Add(form); }
            var later = new List<(string A2, string B1, string? N3, string A1, string B2, string? N4)>();
            int names = 0, pairs = 0;
            for (int k = 0; k < Math.Max(a.Count, b.Count) / 2 + Math.Max(a.Count, b.Count) % 2; k++)
            {
                string a1 = a[(2 * k) % a.Count], a2 = a[(2 * k + 1) % a.Count], b1 = b[(2 * k) % b.Count], b2 = b[(2 * k + 1) % b.Count];
                string? n1 = Ask(a1, new[] { b1 }), n2 = Ask(a1, new[] { b2 });
                if (n1 == null || n2 == null) continue;
                names += 2;
                pairs++;
                if (n1 == n2) continue;
                // the list entry is the part the two names share; where it stands is the order
                var head = SharedStart(n1, n2, listFirst);
                var tail = SharedStart(n1, n2, !listFirst);
                var cut = head ?? tail;
                if (cut == null) continue;
                var (common, sep, r1, r2) = cut.Value;
                bool entryFirst = head != null ? listFirst : !listFirst;
                orders.Add((entryFirst ? "list|" : "rep|") + sep);
                Read("L", a1, common); Read("R", b1, r1); Read("R", b2, r2);
                later.Add((a2, b1, Ask(a2, new[] { b1 }), a1, b2, Ask(a1, new[] { b1, b2 })));
                names += 2;
            }
            var order1 = orders.GroupBy(o => o).OrderByDescending(g => g.Count()).FirstOrDefault();
            if (order1 == null || order1.Count() * 2 <= pairs)
            { report.Add($"REFUSED  {t.Key}: no order in {pairs} pairs of names ({string.Join(", ", orders.GroupBy(o => o).Select(g => $"«{g.Key}»×{g.Count()}"))})"); refused++; return; }
            bool first = order1.Key.StartsWith("list|", StringComparison.Ordinal);
            string between = order1.Key.Substring(order1.Key.IndexOf('|') + 1);
            string? Form(string side, string entry) => readings.TryGetValue(side + "\u0001" + entry, out var l) ? l.GroupBy(x => x).OrderByDescending(g => g.Count()).First().Key : null;
            // the part of a name that is not the list entry's known form, in the order and with the separator found
            string? RepeatedPart(string? name, string? entryForm)
            {
                if (name == null || entryForm == null) return null;
                if (first) return name.StartsWith(entryForm + between, StringComparison.Ordinal) ? name.Substring(entryForm.Length + between.Length) : null;
                return name.EndsWith(between + entryForm, StringComparison.Ordinal) ? name.Substring(0, name.Length - between.Length - entryForm.Length) : null;
            }
            var joins = new List<string>();
            foreach (var (a2, b1, n3, a1, b2, n4) in later)
            {
                // another list entry: the name with a repeated entry whose form is known
                string? f1 = Form("R", b1), f2 = Form("R", b2);
                if (n3 != null && f1 != null)
                {
                    string? entryPart = first ? (n3.EndsWith(between + f1, StringComparison.Ordinal) ? n3.Substring(0, n3.Length - between.Length - f1.Length) : null)
                        : (n3.StartsWith(f1 + between, StringComparison.Ordinal) ? n3.Substring(f1.Length + between.Length) : null);
                    if (!string.IsNullOrEmpty(entryPart)) Read("L", a2, entryPart);
                }
                // two repeated entries: how they join
                if (RepeatedPart(n4, Form("L", a1)) is { } both && f1 != null && f2 != null)
                    foreach (var (join, text) in new[] { ("|", f1 + f2), ("|lower", f1 + Lower(f2)), (" |", f1 + " " + f2), (" |lower", f1 + " " + Lower(f2)), ("-|", f1 + "-" + f2), ("-|lower", f1 + "-" + Lower(f2)) })
                        if (both == text) { joins.Add(join); break; }
            }
            // the entries no name has read yet (an answer that did not cut, a pair whose two names agreed): each asked again in a name whose other part has its form already, so that the answer reads it
            // alone — round after round, with other partners each time, until a round reads nothing new
            string? EntryPart(string? name, string? repeatedForm)
            {
                if (name == null || repeatedForm == null) return null;
                if (first) return name.EndsWith(between + repeatedForm, StringComparison.Ordinal) ? name.Substring(0, name.Length - between.Length - repeatedForm.Length) : null;
                return name.StartsWith(repeatedForm + between, StringComparison.Ordinal) ? name.Substring(repeatedForm.Length + between.Length) : null;
            }
            for (int round = 0; ; round++)
            {
                var readA = a.Where(e => Form("L", e) != null).ToList();
                var readB = b.Where(e => Form("R", e) != null).ToList();
                var unreadA = a.Where(e => Form("L", e) == null).ToList();
                var unreadB = b.Where(e => Form("R", e) == null).ToList();
                if ((unreadA.Count == 0 && unreadB.Count == 0) || readA.Count == 0 || readB.Count == 0) break;
                int before = readings.Count;
                for (int i = 0; i < unreadB.Count; i++)
                {
                    string partner = readA[(i + round) % readA.Count];
                    string? named = Ask(partner, new[] { unreadB[i] });
                    names++;
                    if (RepeatedPart(named, Form("L", partner)) is { } part && part.Length > 0 && TemplateWitnesses.HasLetter(part)) Read("R", unreadB[i], part);
                }
                for (int i = 0; i < unreadA.Count; i++)
                {
                    string partner = readB[(i + round) % readB.Count];
                    string? named = Ask(unreadA[i], new[] { partner });
                    names++;
                    if (EntryPart(named, Form("R", partner)) is { } part && part.Length > 0 && TemplateWitnesses.HasLetter(part)) Read("L", unreadA[i], part);
                }
                report.Add($"    round {round + 1}: {readings.Count - before} more entries read ({unreadA.Count} « {list} » and {unreadB.Count} « {rep} » were unread)");
                if (readings.Count == before) break;
            }
            var join1 = joins.GroupBy(j => j).OrderByDescending(g => g.Count()).FirstOrDefault();
            if (join1 == null || join1.Count() * 2 <= later.Count)
            { report.Add($"REFUSED  {t.Key}: no join in {later.Count} two-entry names ({string.Join(", ", joins.GroupBy(j => j).Select(g => $"«{g.Key}»×{g.Count()}"))})"); refused++; return; }
            string written = first ? $"[!L*{list}:name]{between}[!L*{rep}*:name]" : $"[!L*{rep}*:name]{between}[!L*{list}:name]";
            var j = join1.Key.Split('|');
            foreach (var (side, slot) in new[] { ("L", list), ("R", rep) })
            {
                var byEntry = lists.Get(slot)!.FormsOf("name");
                foreach (var r in readings.Where(r => r.Key.StartsWith(side + "\u0001", StringComparison.Ordinal)))
                    byEntry[r.Key.Substring(2)] = Form(side, r.Key.Substring(2))!;
            }
            lists.Get(rep)!.JoinBetween = j[0];
            lists.Get(rep)!.JoinNext = j[1];
            lines.Add((t.Key, written));
            accepted++;
            SetMeta(t.Key, new TemplateMeta("repeated-name", 0, names, t.Fields.Count > 0 ? t.Fields.ToList() : null));
            int formsL = readings.Count(r => r.Key[0] == 'L'), formsR = readings.Count(r => r.Key[0] == 'R');
            report.Add($"ACCEPTED {t.Key} → {written}  join «{j[0]}»{(j[1].Length > 0 ? " next " + j[1] : "")}  ({order1.Count()} of {orders.Count} pairs in this order, {join1.Count()} of {later.Count} two-entry names so joined; forms read: {formsL} of {a.Count} « {list} », {formsR} of {b.Count} « {rep} »; {t.Method})");
            foreach (var r in readings.Where(r => r.Value.Distinct().Count() > 1))
                report.Add($"    {(r.Key[0] == 'L' ? list : rep)} « {r.Key.Substring(2)} » read {string.Join(" / ", r.Value)}");
        }

        // A template with a REPEATED slot and an OPEN one (`[!L*GetExtraAddName*][!T*0]`): each entry of the repeated list once, before a name one of the templates in OpenFrom composes (as the mod will),
        // its whole name asked with both pieces; the open slot is the pseudo-slot T0 for the deduction.
        void OpenTemplate(RecipeTemplate t, int ti)
        {
            string slot = t.Lists.Keys.Single();
            var inner = (t.OpenFrom ?? new List<string>()).Where(writtenOf.ContainsKey)
                .SelectMany(k => writtenOf[k].Samples.Select(e => (Source: TemplateKeys.Fill(k, e), Shown: TemplateWitnesses.Composed(writtenOf[k].Written, e, translated, lists.By))))
                .Where(p => p.Shown != null).ToList();
            var witnesses = new List<NameWitness>();
            var notWitnesses = new List<string>();
            int names = 0;
            if (inner.Count == 0) { report.Add($"REFUSED  {t.Key}: no name of {t.OpenType} to put after it (OpenFrom: {string.Join(", ", t.OpenFrom ?? new List<string>())})"); refused++; return; }
            openDescribed[t.Key] = $"The video game \"{game}\" builds this name in its code ({t.Method}) by putting one or more pieces from the list \"{slot}\" before an item's name. The list \"{slot}\": "
                + string.Join(", ", t.Lists[slot].Values.Where(v => v.Length > 0).Distinct()) + ".";
            var values = t.Lists[slot].Values.Where(v => v.Length > 0).Distinct().ToList();
            for (int k = 0; k < values.Count; k++)
            {
                var (innerSource, innerShown) = inner[k % inner.Count];
                string? piece = translated(values[k]);
                if (piece == null) continue;
                string source = t.Key.Replace($"[!L*{slot}*]", values[k]).Replace("[!T*0]", innerSource);
                var parts = new Dictionary<string, string>(StringComparer.Ordinal) { [slot] = piece, ["T0"] = innerShown! };
                asked++;
                string? whole = AskName(t, source, parts);
                if (whole == null) continue;
                names++;
                var w = TemplateWitnesses.Induce(whole, parts);
                if (w == null) { notWitnesses.Add($"{source}: « {whole} », pieces « {string.Join(" | ", parts.Values)} »"); continue; }
                w.Source = source; w.Entries = new Dictionary<string, string>(StringComparer.Ordinal) { [slot] = values[k], ["T0"] = innerSource };
                witnesses.Add(w);
            }
            string written = Deduce(t, ti, witnesses, names, notWitnesses);
            AgreeWithText(t, ti, slot, written, values);
        }

        // THE ACCORD WITH THE TEXT: the affix agrees with the noun of the name it follows. The inner template already sorted its nouns into classes (Agree: the form a reference entry takes beside each); one noun
        // per class stands for it, each affix asked after it; the affix's form per class is what the answer writes on its side of the inner name. Only the entries the code glues, only once per class.
        void AgreeWithText(RecipeTemplate t, int ti, string slot, string written, List<string> values)
        {
            string plainForm = $"[!L*{slot}:t{ti}]";
            int textAt = written.IndexOf("[!T*0]", StringComparison.Ordinal), slotAt = written.IndexOf(plainForm, StringComparison.Ordinal);
            if (textAt < 0 || slotAt < 0) return;
            bool after = slotAt > textAt;   // the affix after the inner name (its form: what follows it), or before
            // the classes the inner templates know, one composed name standing for each
            var standFor = new List<(string Label, string Source, string Shown)>();
            foreach (string innerKey in (t.OpenFrom ?? new List<string>()).Where(writtenOf.ContainsKey))
            {
                var (innerWritten, samples) = writtenOf[innerKey];
                var agreeing = Regex.Match(innerWritten, @":(t[0-9]+)=([^\]]+)\]");
                if (!agreeing.Success) continue;
                string form = agreeing.Groups[1].Value, noun = agreeing.Groups[2].Value;
                foreach (var e in samples)
                {
                    if (!e.TryGetValue(noun, out var entry) || lists.Get(noun) is not { } nounList || !nounList.Agree.TryGetValue(form, out var classes) || !classes.TryGetValue(entry, out var cls)) continue;
                    string label = form + "." + cls;
                    if (standFor.Any(s => s.Label == label) || TemplateWitnesses.Composed(innerWritten, e, translated, lists.By) is not { } shown) continue;
                    standFor.Add((label, TemplateKeys.Fill(innerKey, e), shown));
                }
            }
            if (standFor.Count < 2) return;   // one class or none: nothing to agree with
            var own = lists.Get(slot)!;
            int answered = 0, kept = 0;
            foreach (var (label, innerSource, innerShown) in standFor)
            {
                var byEntry = own.FormsOf($"t{ti}.{label}");
                byEntry.Clear();
                foreach (string v in values)
                {
                    if (translated(v) is not { } piece) continue;
                    string source = t.Key.Replace($"[!L*{slot}*]", v).Replace("[!T*0]", innerSource);
                    asked++;
                    string? whole = AskName(t, source, new Dictionary<string, string>(StringComparer.Ordinal) { [slot] = piece, ["T0"] = innerShown });
                    if (whole == null) continue;
                    answered++;
                    // the affix's side of the inner name, as the answer writes it; an answer that changed the inner name or put the affix on the other side tells nothing of this class
                    int at = Casing.Lower(whole)!.IndexOf(Casing.Lower(innerShown)!, StringComparison.Ordinal);
                    if (at < 0) continue;
                    string side = after ? whole.Substring(at + innerShown.Length) : whole.Substring(0, at);
                    if (Spaces.IsBlank(side) || (after ? at != 0 : at + innerShown.Length != whole.Length)) continue;
                    byEntry[v] = side;
                    kept++;
                }
            }
            // Letter case is no accord: a class's form whose word differs from the others only by its case took it from the name standing for the class. Each WORD takes the case most of this entry's forms
            // write it in (every class and the plain form): only the case moves
            own.Forms.TryGetValue($"t{ti}", out var plainForms);
            foreach (string v in values)
            {
                var holders = standFor.Select(s => own.Forms[$"t{ti}.{s.Label}"]).Where(f => f.ContainsKey(v)).ToList();
                var all = holders.Select(f => f[v]).Concat(plainForms is not null && plainForms.TryGetValue(v, out var p) ? new[] { p } : Array.Empty<string>()).ToList();
                var words = all.SelectMany(x => x.Split(' ')).Where(x => x.Length > 0).ToList();
                string Cased(string w)
                {
                    var same = words.Where(x => Casing.Lower(x) == Casing.Lower(w)).GroupBy(x => x).OrderByDescending(g => g.Count()).ToList();
                    return same.Count > 0 && same[0].Count() * 2 > same.Sum(g => g.Count()) ? same[0].Key : w;
                }
                foreach (var f in holders) f[v] = string.Join(" ", f[v].Split(' ').Select(x => x.Length == 0 ? x : Cased(x)));
            }
            SetLine(t.Key, written.Replace(plainForm, $"[!L*{slot}:t{ti}=T0]"));
            report.Add($"    accord with the text: {standFor.Count} classes ({string.Join(", ", standFor.Select(p => $"{p.Label} « {p.Shown} »"))}), {answered} names answered, {kept} forms kept");
        }

        // THE DEDUCTION, from the witnesses of one template: its order, literals and forms; written, said, counted.
        string Deduce(RecipeTemplate t, int ti, List<NameWitness> witnesses, int names, List<string> notWitnesses)
        {
            // THE MAJORITY: the model's answers are noisy — an order reversed in 1 to 8 names of 30, another small word for the same entry. The order kept is the one MORE THAN HALF the witnesses show; a literal, a
            // form, the one more than half of the names concerned show. No majority: refused, said — never a threshold of ours.
            var byOrder = witnesses.GroupBy(w => string.Join("|", w.Order)).OrderByDescending(g => g.Count()).ToList();
            string written = t.Key;
            bool ok = false;
            var why = new List<string>();
            var noise = new List<string>();
            if (byOrder.Count == 0) why.Add("no witness");
            else
            {
                var group = byOrder[0].ToList();
                var order = group[0].Order;
                if (group.Count * 2 <= witnesses.Count) why.Add($"no order holds the majority ({group.Count} of {witnesses.Count})");
                else if (byOrder.Count > 1) noise.Add($"{witnesses.Count - group.Count} witness(es) in another order, outvoted");
                // each literal: one value (fixed), or a form of the slot it depends on, or the majority's (the rest noise)
                var absorbedInto = new Dictionary<int, (string Slot, bool After)>();
                var fixedAt = new Dictionary<int, string>();
                for (int i = 0; i <= order.Count; i++)
                {
                    var values = group.Select(w => w.Between[i]).ToList();
                    if (values.Distinct().Count() == 1) { fixedAt[i] = values[0]; continue; }
                    var choice = TemplateWitnesses.Governor(group, order, i);
                    if (choice != null) { absorbedInto[i] = choice.Value; continue; }
                    // Between a list slot and the OPEN text (no form of its own), the word that changes can only be the entry's. The same between a list slot and a FIXED word (a list of one entry): what never
                    // changes cannot be what the word depends on. Said, not seen: written in noise.
                    var beside = new[] { i < order.Count ? order[i] : null, i > 0 ? order[i - 1] : null };
                    bool Constant(string s) => s == "T0" || (t.Lists.TryGetValue(s, out var cl) && cl.Values.Count(v => v.Length > 0) == 1);
                    if (beside.Any(s => s != null && Constant(s)) && beside.FirstOrDefault(s => s != null && !Constant(s)) is { } own)
                    {
                        absorbedInto[i] = (own, own == beside[0]);
                        noise.Add($"« {string.Join(" / ", values.Distinct())} » taken as {own}'s own: the other side never changes");
                        continue;
                    }
                    string? most = TemplateWitnesses.Majority(values);
                    if (most != null) { fixedAt[i] = most; noise.Add($"« {most} » outvoted « {string.Join(" / ", values.Where(v => v != most).Distinct())} »"); continue; }
                    why.Add($"« {string.Join(" / ", values.Distinct())} » depends on no single slot and holds no majority");
                    fixedAt[i] = TemplateWitnesses.MostCommon(values);
                }
                // the forms: each slot gets one when the names show it otherwise than its line (declined, a word joined, a letter case); an entry seen in several names takes the form most of them show
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i <= order.Count; i++)
                {
                    if (fixedAt.TryGetValue(i, out var literal)) sb.Append(literal);
                    if (i == order.Count) break;
                    string slot = order[i];
                    // the open slot: the text as the mod translates it, no form of ours
                    if (slot == "T0") { sb.Append("[!T*0]"); continue; }
                    bool before = absorbedInto.TryGetValue(i, out var bb) && bb.Slot == slot;            // the literal before it is its own
                    bool after = absorbedInto.TryGetValue(i + 1, out var aa) && aa.Slot == slot;         // the literal after it is its own
                    var slotWhy = new List<string>();
                    var slotNoise = new List<string>();
                    string? form = TemplateWitnesses.SlotForm(t, ti, slot, group, i, before, after, translated, lists.By, slotWhy, slotNoise);
                    // ACCORD: a form that changes for the same entry may follow the OTHER piece — the adjective agreeing with the noun. Tried before calling it noise
                    string? agreed = form != null && order.Count == 2 && !order.Contains("T0")
                        ? Agree(t, ti, slot, order.First(o => o != slot), group, i, before, after, why, noise, ref asked)
                        : null;
                    if (agreed != null) { sb.Append($"[!L*{slot}:{agreed}={order.First(o => o != slot)}]"); continue; }
                    why.AddRange(slotWhy);
                    noise.AddRange(slotNoise);
                    sb.Append(form == null ? $"[!L*{slot}]" : $"[!L*{slot}:{form}]");
                }
                written = sb.ToString();
                ok = why.Count == 0;
            }
            if (ok) accepted++; else refused++;
            lines.Add((t.Key, written));
            SetMeta(t.Key, new TemplateMeta(ok ? "accepted" : "refused", witnesses.Count, names));
            report.Add($"{(ok ? "ACCEPTED" : "REFUSED ")} {t.Key} → {written}  ({witnesses.Count} witnesses of {names} whole names; {t.Method}){(why.Count > 0 ? " — " + string.Join("; ", why) : "")}");
            foreach (var n in noise) report.Add($"    noise: {n}");
            foreach (var w in witnesses.Take(6)) report.Add($"    witness {w.Source}: « {w.Whole} »");
            foreach (var n in notWitnesses.Take(4)) report.Add($"    not a witness {n}");
            return written;
        }

        // The ACCORD of slot a with slot b: the adjective's form follows the noun — « Gantelets inférieurs », « Dague normale ». No grammar named: each noun's CLASS is the form a REFERENCE entry of a takes beside
        // it (one name asked per noun, the reference the entry most names hold), the nouns that give the same form share a class; each entry of a then takes, per class, the form most of its names show (a name asked
        // when none shows it). Written as forms `t{ti}.c{k}` of a, the class of each noun as `agree.t{ti}` of b — the mod reads both (`[!L*a:t{ti}=b]`). Null when the nouns fall in one class: no accord.
        string? Agree(RecipeTemplate t, int ti, string a, string b, List<NameWitness> group, int ia, bool before, bool after, List<string> why, List<string> noise, ref int askedCount)
        {
            // the same entry of `a` with several forms: the only sign worth asking about
            string FormOf(NameWitness w) => (before ? w.Between[ia] : "") + w.Shown[a] + (after ? w.Between[ia + 1] : "");
            if (!group.GroupBy(w => w.Entries[a]).Any(g => g.Select(FormOf).Distinct().Count() > 1)) return null;
            var order = group[0].Order;
            var known = group.ToList();
            int extra = 0;
            NameWitness? Ask(string ea, string eb)
            {
                var entries = new Dictionary<string, string> { [a] = ea, [b] = eb };
                if (entries.Any(p => translated(p.Value) == null)) return null;
                var parts = entries.ToDictionary(p => p.Key, p => translated(p.Value)!, StringComparer.Ordinal);
                string source = TemplateKeys.Fill(t.Key, entries);
                extra++;
                string? whole = AskName(t, source, parts);
                var w = whole == null ? null : TemplateWitnesses.Induce(whole, parts);
                if (w == null || !w.Order.SequenceEqual(order)) return null;   // another order: noise, not evidence
                w.Source = source; w.Entries = entries;
                known.Add(w);
                return w;
            }
            // TWO references: one answer per noun classed it, and one wrong answer misclassed it for good. Two forms per noun: a wrong one makes a class of its own, which the merge below folds back into the
            // class whose other entries take the same forms.
            var references = group.GroupBy(w => w.Entries[a]).OrderByDescending(g => g.Count()).Select(g => g.Key).Take(2).ToList();
            string reference = references[0];
            var classOf = new Dictionary<string, string>(StringComparer.Ordinal);   // noun entry → the references' forms beside it
            foreach (string noun in t.Lists[b].Values.Where(v => v.Length > 0).Distinct())
            {
                var forms1 = new List<string>();
                foreach (string r in references)
                    if ((known.FirstOrDefault(x => x.Entries[a] == r && x.Entries[b] == noun) ?? Ask(r, noun)) is { } w) forms1.Add(FormOf(w));
                if (forms1.Count == references.Count) classOf[noun] = string.Join(" / ", forms1);
            }
            var classes = classOf.Values.GroupBy(v => v).OrderByDescending(g => g.Count()).Select(g => g.Key).ToList();
            if (classes.Count < 2) { askedCount += extra; return null; }
            // each class: the form of every entry of `a` in it (the majority of its names, a name asked when none shows it)
            var entriesOfA = t.Lists[a].Values.Where(v => v.Length > 0).Distinct().ToList();
            var formsOf = new List<Dictionary<string, List<string>>>();
            foreach (string label in classes)
            {
                var byEntry = new Dictionary<string, List<string>>(StringComparer.Ordinal);
                foreach (string ea in entriesOfA)
                {
                    var seen = known.Where(x => x.Entries[a] == ea && classOf.TryGetValue(x.Entries[b], out var c) && c == label).Select(FormOf).ToList();
                    if (seen.Count == 0 && Ask(ea, classOf.First(p => p.Value == label).Key) is { } asked1) seen.Add(FormOf(asked1));
                    if (seen.Count > 0) byEntry[ea] = seen;
                }
                formsOf.Add(byEntry);
            }
            // Two classes are ONE when the OTHER entries take the same form in both: the reference alone telling them apart is its noise, not an accord. Masculine and feminine stay apart. No threshold: the forms decide
            string Most(List<string> seen) => TemplateWitnesses.Majority(seen) ?? TemplateWitnesses.MostCommon(seen);
            var into = Enumerable.Range(0, classes.Count).ToArray();
            for (int j = 1; j < classes.Count; j++)
                for (int k = 0; k < j; k++)
                {
                    if (into[k] != k) continue;
                    var common = entriesOfA.Where(e => !references.Contains(e) && formsOf[j].ContainsKey(e) && formsOf[k].ContainsKey(e)).ToList();
                    if (common.Count > 0 && common.All(e => Most(formsOf[j][e]) == Most(formsOf[k][e]))) { into[j] = k; break; }
                }
            var kept = Enumerable.Range(0, classes.Count).Where(k => into[k] == k).ToList();
            askedCount += extra;
            if (kept.Count < 2) { noise.Add($"{a} beside {b}: {classes.Count} forms of « {reference} », one class once the other entries are read — no accord"); return null; }
            var aList = lists.Get(a)!;
            for (int c = 0; c < kept.Count; c++)
            {
                var byEntry = aList.FormsOf($"t{ti}.c{c}");
                byEntry.Clear();
                foreach (string ea in entriesOfA)
                {
                    // the names of every class merged into this one
                    var seen = Enumerable.Range(0, classes.Count).Where(k => into[k] == kept[c] && formsOf[k].ContainsKey(ea)).SelectMany(k => formsOf[k][ea]).ToList();
                    if (references.Contains(ea)) seen = formsOf[kept[c]].TryGetValue(ea, out var own) ? own : seen;   // a reference: its class's own form
                    if (seen.Count == 0) continue;
                    string? most = TemplateWitnesses.Majority(seen);
                    if (most == null) { why.Add($"{a} « {ea} » in class « {classes[kept[c]]} »: no majority among « {string.Join(" / ", seen.Distinct())} »"); most = TemplateWitnesses.MostCommon(seen); }
                    byEntry[ea] = most;
                }
            }
            var agree = lists.Get(b)!.AgreeOf($"t{ti}");
            agree.Clear();
            foreach (var p in classOf) agree[p.Key] = $"c{kept.IndexOf(into[classes.IndexOf(p.Value)])}";
            noise.Add($"{a} agrees with {b}: {kept.Count} classes by the form of « {reference} » ({string.Join(" / ", kept.Select(k => $"« {classes[k]} » ×{classOf.Values.Count(v => into[classes.IndexOf(v)] == k)}"))}), {classes.Count - kept.Count} merged, {extra} names asked for it");
            return $"t{ti}";
        }
    }

    private static string Lower(string s) => Casing.LowerFirst(s)!;

    private static string Rev(string s) { var c = s.ToCharArray(); Array.Reverse(c); return new string(c); }

    private static bool InWord(char c) => !char.IsSurrogate(c) && UnicodeCategories.Of(c)[0] is 'L' or 'M';

    /// <summary>
    /// The cut between two parts of a name: the last run of non-letters inside it ending a common start (or beginning a common end) — `Qian Quan` / `Qian Xue` share « Qian » then « »; a cut inside a word is none.
    /// </summary>
    private static (string Common, string Sep, string Rest1, string Rest2)? SharedStart(string n1, string n2, bool atStart)
    {
        if (!atStart)
        {
            var r = SharedStart(Rev(n1), Rev(n2), true);
            if (r == null) return null;
            var (c, s, x1, x2) = r.Value;
            return (Rev(c), Rev(s), Rev(x1), Rev(x2));
        }
        int same = 0;
        while (same < n1.Length && same < n2.Length && n1[same] == n2[same]) same++;
        for (int cut = Math.Min(same, Math.Min(n1.Length, n2.Length) - 1); cut > 0; cut--)
        {
            if (InWord(n1[cut]) || !InWord(n1[cut - 1])) continue;
            int end = cut;
            while (end < n1.Length && !InWord(n1[end])) end++;
            int end2 = cut;
            while (end2 < n2.Length && !InWord(n2[end2])) end2++;
            if (n1.Substring(cut, end - cut) != n2.Substring(cut, end2 - cut) || end >= n1.Length || end2 >= n2.Length) return null;
            return (n1.Substring(0, cut), n1.Substring(cut, end - cut), n1.Substring(end), n2.Substring(end2));
        }
        return null;
    }
}
