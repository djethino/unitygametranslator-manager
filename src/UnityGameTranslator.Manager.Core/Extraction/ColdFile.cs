using System.Text;
using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>Who the file is for: the game it was made from and the two languages.</summary>
/// <param name="SteamId">The Steam app id as text, or null when the game has none (written as null, never a number).</param>
public sealed record ColdFileHeader(string GameName, string? SteamId, string SourceLanguage, string TargetLanguage, string Uuid);

/// <summary>
/// A list the game's templates read, as the file holds it: its entries in the game's order and how repeated entries are joined.
/// `Field` and `Row` are provenance — where the extraction found it, and which lists are the columns of one table row — tolerated by the
/// schema and read by nobody once the extraction is done.
/// </summary>
public sealed record ColdList(IReadOnlyList<string> Values, string? Join = null, string? Field = null, string? Row = null, string? JoinCase = null);

/// <summary>Why a line is not in the file, and which line it is.</summary>
public sealed record ColdFileSkip(string Key, string Why);

/// <summary>The file assembled: its lines in order, what was left out and why, and the text to write.</summary>
/// <param name="Format">The format the file must be stamped with: that of what it CONTAINS (<see cref="TranslationFormat.OfContent"/>).</param>
/// <param name="Lines">The lines in the file's order, each with its capture-order index.</param>
/// <param name="Skipped">Every extracted text or template that is not a line of the file, with the reason: no answer yet, a lone surrogate, a refusal of the socle.</param>
/// <param name="Notes">What the assembly decided that a person may want to read: a term whose line says another word than the glossary.</param>
public sealed record ColdFileReading(int Format, IReadOnlyList<KeyValuePair<string, TranslationLine>> Lines, IReadOnlyList<ColdFileSkip> Skipped, IReadOnlyList<string> Notes, string Json);

/// <summary>
/// THE FILE A COLD TRANSLATION LEAVES — a new `translations.json` for a game (a new lineage, no link to the site): the lines the
/// extraction found, each with the translation the model gave it, the templates of the names the game glues, the lists they read,
/// the game's tokens. Assembled from what the steps before it found; it asks nothing and invents nothing: a text with no answer
/// is not written, and said.
///
/// What it owes the file is checked by the socle before a line is written (<see cref="LineWrites.Refusal"/>,
/// <see cref="GameTokenList.Refusal(IReadOnlyList{string})"/>, <see cref="TemplateIds.Collision"/>): a file the socle would refuse
/// is never handed over.
/// </summary>
public static class ColdFile
{
    /// <summary>The tag of a line the machine translated.</summary>
    public const string MachineTag = "A";

    /// <param name="keys">The extracted texts (<see cref="ExtractedTexts.Keys"/>), in the order the file lists them.</param>
    /// <param name="answers">The translation of each key. A key with none is left out and said.</param>
    /// <param name="terms">The terms of the game the glossary kept (<see cref="GameGlossary"/>): each is ONE line marked `term` — the line of the extraction when its key is one, else a line of its own with the glossary's word.</param>
    /// <param name="templates">The templates of the names the game glues (<see cref="RecipeReading.Templates"/>): their lines follow the extracted texts, their lists go to `_lists`.</param>
    /// <param name="tokens">The game's tokens (<see cref="TokenReading.Tokens"/>): written in `_lists.tokens`.</param>
    /// <param name="variables">What the player types and the game writes into its texts (<see cref="VariableReading.Declared"/>): the file's `_variables`.</param>
    /// <param name="induced">What the induction made of the templates (<see cref="TemplateInduction"/>): their lines, the forms of the entries, the lists. Null when the chain was not run through a model: a template of whole lines is then the answer to its own text, and a template of lists has no line.</param>
    public static ColdFileReading Assemble(ColdFileHeader header, IReadOnlyList<string> keys, IReadOnlyDictionary<string, string> answers,
                                           IReadOnlyList<GlossaryTerm> terms, IReadOnlyList<RecipeTemplate> templates, IReadOnlyList<string> tokens, IReadOnlyList<PlayerVariable> variables,
                                           InducedTemplates? induced = null)
    {
        var skipped = new List<ColdFileSkip>();
        var notes = new List<string>();
        var lists = new Dictionary<string, ColdList>(StringComparer.Ordinal);
        foreach (var t in templates)
            foreach (var (name, list) in t.Lists)
            {
                if (lists.TryGetValue(name, out var held))
                {
                    // a name is one list in the file: the first to read it keeps it, as in the prototype's file. Several fields can still share one name AND one short field name (a game's `name` of its missions,
                    // of its weather: the recipes know them as `name` alone), so the entries can differ: said, never stopped on — a pass that went on for hours must not end in a refusal here
                    if (!held.Values.SequenceEqual(list.Values))
                        notes.Add($"the list \"{name}\" is read with other entries by the template \"{t.Key}\" (field {list.Field}, {list.Row}): the file keeps the entries of the first template that read the name");
                }
                else lists[name] = new ColdList(list.Values.ToList(), null, list.Field, list.Row);
            }

        // what the induction found, in the file's shape: the forms each entry takes, the lists with their joins
        var induction = induced is null ? null : TemplateFileForm.Of(templates, induced, k => answers.TryGetValue(k, out var own) ? own : null);
        if (induction is not null)
        {
            notes.AddRange(induction.Notes);
            lists.Clear();
            foreach (var (name, list) in induction.Lists) lists[name] = list;
        }

        var all = new List<KeyValuePair<string, TranslationLine>>();
        void Add(string key, string? oracle)
        {
            if (!answers.TryGetValue(key, out var value)) { skipped.Add(new ColdFileSkip(key, "no translation yet")); return; }
            if (LoneSurrogate(key) || LoneSurrogate(value)) { skipped.Add(new ColdFileSkip(key, "holds half of a surrogate pair: a text that cannot be written in a file")); return; }
            var line = new TranslationLine(value, MachineTag) { Oracle = oracle };
            if (induction is not null && induction.Entries.TryGetValue(key, out var fields)) { line.Forms = fields.Forms; line.Use = fields.Use; line.Class = fields.Class; }
            all.Add(new KeyValuePair<string, TranslationLine>(key, line));
        }

        // ONE source for a name a template makes: a text the template answers whole is not written (the entries stay: the templates compose with them)
        var covers = induced is null ? new List<System.Text.RegularExpressions.Regex>()
            : induced.Lines.Where(l => !TemplateKeys.IsFreeName(l.Key)).Select(l => TemplateWitnesses.Matcher(l.Key, induced.Lists.By)).Where(m => m is not null).Select(m => m!).ToList();
        var entryTexts = induced is null ? new HashSet<string>(StringComparer.Ordinal) : induced.Lists.By.Values.SelectMany(l => l.Values).ToHashSet(StringComparer.Ordinal);
        foreach (var k in keys)
        {
            if (answers.ContainsKey(k) && !entryTexts.Contains(k) && covers.Any(m => m.IsMatch(k))) { skipped.Add(new ColdFileSkip(k, "a template answers it whole: the name is written once, by the template")); continue; }
            Add(k, null);
        }
        // a term whose key is a line of the extraction is that line, marked; any other is a line of its own, written after them
        var inFile = all.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        foreach (var t in terms)
        {
            if (inFile.TryGetValue(t.Key, out var line))
            {
                if (line.Value != t.Word) notes.Add($"the term \"{t.Key}\" is a line of the extraction that says \"{line.Value}\"; the glossary says \"{t.Word}\": the line's text is kept");
                line.Term = true;
                int at = all.FindIndex(p => p.Key == t.Key);
                all[at] = new KeyValuePair<string, TranslationLine>(t.Key, line);
            }
            else
            {
                if (LoneSurrogate(t.Key) || LoneSurrogate(t.Word)) { skipped.Add(new ColdFileSkip(t.Key, "a term holding half of a surrogate pair: not written")); continue; }
                all.Add(new KeyValuePair<string, TranslationLine>(t.Key, new TranslationLine(t.Word, MachineTag) { Term = true }));
            }
        }
        if (induction is null)
        {
            // a template of lists has no line until its translation is induced; a template of whole lines is the model's own answer, said so
            foreach (var t in templates) Add(t.Key, t.Line ? "line" : null);
        }
        else
        {
            foreach (var template in induction.Templates)
            {
                if (LoneSurrogate(template.Key) || LoneSurrogate(template.Value)) { skipped.Add(new ColdFileSkip(template.Key, "holds half of a surrogate pair: a text that cannot be written in a file")); continue; }
                all.Add(new KeyValuePair<string, TranslationLine>(template.Key, new TranslationLine(template.Value, MachineTag) { Oracle = template.Oracle }));
            }

            foreach (var t in templates.Where(t => induction.Templates.All(l => l.Key != t.Key)).GroupBy(t => t.Key).Select(g => g.First()))
                skipped.Add(new ColdFileSkip(t.Key, "no line: " + (induced!.Meta.FirstOrDefault(m => m.Key == t.Key).Value?.Oracle ?? "the induction wrote none")));
        }

        return Compose(header, all, lists, tokens, variables, skipped, notes);
    }

    /// <summary>
    /// The file from its lines, whatever they were made from: the socle's refusals applied to each line before it is written (what is
    /// refused is left out and said), the tokens and the template ids checked, the text written. The lines are in the file's order.
    /// </summary>
    /// <param name="lines">Every line with the fields of the format 2 it holds (`term`, `forms`, `use`, `class`, `oracle`).</param>
    /// <param name="lists">The lists the templates' slots read, by name.</param>
    /// <param name="skipped">What was left out before this step; the refusals are added to it.</param>
    /// <param name="previous">A line as the file held it before, by its key, when the file is a translation being optimized: what the socle protects (a person's links and refusals, a person's text) is judged against it, so a link a person set stays writable as it was and the machine's other writes are still held to the rule. Null for a file nobody wrote before (the extraction).</param>
    public static ColdFileReading Compose(ColdFileHeader header, IReadOnlyList<KeyValuePair<string, TranslationLine>> lines, IReadOnlyDictionary<string, ColdList> lists,
                                          IReadOnlyList<string> tokens, IReadOnlyList<PlayerVariable> variables, List<ColdFileSkip> skipped, List<string> notes,
                                          Func<string, TranslationLine?>? previous = null)
    {
        var canonical = GameTokenList.Canonical(tokens);
        if (GameTokenList.Refusal(canonical) is { } badTokens) throw new InvalidOperationException(badTokens.Words);
        // an extraction always says what the game's lists hold, `lists` empty if there are none
        int format = TranslationFormat.OfContent(true, lines.Select(p => p.Value));
        var byKey = new Dictionary<string, TranslationLine>(StringComparer.Ordinal);
        foreach (var p in lines) byKey[p.Key] = p.Value;
        var kept = new List<KeyValuePair<string, TranslationLine>>();
        foreach (var p in lines)
        {
            if (LineWrites.Refusal(p.Key, p.Value, format, k => byKey.TryGetValue(k, out var e) ? e : (TranslationLine?)null, lists.ContainsKey, true, previous?.Invoke(p.Key)) is { } refusal)
            { skipped.Add(new ColdFileSkip(p.Key, refusal.Code + ": " + refusal.Words)); continue; }
            kept.Add(p);
        }
        if (TemplateIds.Collision(kept.Select(p => p.Key)) is { } collision) throw new InvalidOperationException(collision.Words);

        return new ColdFileReading(format, kept, skipped, notes, Write(header, format, kept, variables, lists, canonical));
    }

    private static bool LoneSurrogate(string s)
    {
        for (int i = 0; i < s.Length; i++)
        {
            if (char.IsHighSurrogate(s[i])) { if (i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) i++; else return true; }
            else if (char.IsLowSurrogate(s[i])) return true;
        }
        return false;
    }

    private static string Q(string s) => JsonText.Quote(s);

    private static string Write(ColdFileHeader h, int format, IReadOnlyList<KeyValuePair<string, TranslationLine>> lines, IReadOnlyList<PlayerVariable> variables,
                                IReadOnlyDictionary<string, ColdList> lists, IReadOnlyList<string> tokens)
    {
        var sb = new StringBuilder("{\n");
        sb.Append("  \"_engine_version\": ").Append(format).Append(",\n");
        sb.Append("  \"_uuid\": ").Append(Q(h.Uuid)).Append(",\n");
        sb.Append("  \"_game\": {\n    \"name\": ").Append(Q(h.GameName)).Append(",\n    \"steam_id\": ").Append(h.SteamId == null ? "null" : Q(h.SteamId)).Append("\n  },\n");
        sb.Append("  \"_source_language\": ").Append(Q(h.SourceLanguage)).Append(",\n");
        sb.Append("  \"_target_language\": ").Append(Q(h.TargetLanguage)).Append(",\n");
        if (variables.Count == 0) sb.Append("  \"_variables\": [],\n");
        else
        {
            sb.Append("  \"_variables\": [\n");
            for (int i = 0; i < variables.Count; i++)
            {
                var v = variables[i];
                sb.Append("    {\n      \"id\": ").Append(v.Id).Append(",\n      \"name\": ").Append(Q(v.Name)).Append(",\n      \"class\": ").Append(Q(v.Class))
                  .Append(",\n      \"path\": ").Append(Q(v.Path)).Append("\n    }").Append(i + 1 < variables.Count ? ",\n" : "\n");
            }
            sb.Append("  ],\n");
        }
        int index = 0;
        foreach (var (key, line) in lines)
        {
            sb.Append("  ").Append(Q(key)).Append(": {\n    \"v\": ").Append(Q(line.Value)).Append(",\n    \"t\": ").Append(Q(line.Tag)).Append(",\n    \"i\": ").Append(++index);
            if (line.Term) sb.Append(",\n    \"term\": true");
            if (line.Forms is { Count: > 0 }) sb.Append(",\n    \"forms\": ").Append(Map(line.Forms));
            if (line.Use is { Count: > 0 })
                sb.Append(",\n    \"use\": {\n").Append(string.Join(",\n", line.Use.OrderBy(u => u.Key, StringComparer.Ordinal).Select(u => "      " + Q(u.Key) + ": "
                    + (u.Value.ByClass is { Count: > 0 } byClass ? Map(byClass, 6) : Q(u.Value.Form ?? "0"))))).Append("\n    }");
            if (line.Class is { Count: > 0 }) sb.Append(",\n    \"class\": ").Append(Map(line.Class));
            if (!string.IsNullOrEmpty(line.Oracle)) sb.Append(",\n    \"oracle\": ").Append(Q(line.Oracle!));
            if (line.Links is { Count: > 0 } links) sb.Append(",\n    \"links\": [\n").Append(string.Join(",\n", links.Select(Link))).Append("\n    ]");
            if (line.Unlinked is { Count: > 0 } refused) sb.Append(",\n    \"unlinked\": [\n").Append(string.Join(",\n", refused.Select(to => "      {\n        \"to\": " + Q(to) + "\n      }"))).Append("\n    ]");
            sb.Append("\n  },\n");
        }
        sb.Append("  \"_lists\": {\n    \"lists\": ");
        if (lists.Count == 0) sb.Append("{}");
        else
        {
            sb.Append("{\n");
            int n = 0;
            foreach (var (name, list) in lists)
            {
                sb.Append("      ").Append(Q(name)).Append(": {\n        \"values\": ").Append(Strings(list.Values, 8));
                if (list.Join != null) sb.Append(",\n        \"join\": ").Append(Q(list.Join));
                if (list.JoinCase != null) sb.Append(",\n        \"join_case\": ").Append(Q(list.JoinCase));
                if (list.Field != null) sb.Append(",\n        \"field\": ").Append(Q(list.Field));
                if (list.Row != null) sb.Append(",\n        \"row\": ").Append(Q(list.Row));
                sb.Append("\n      }").Append(++n < lists.Count ? ",\n" : "\n");
            }
            sb.Append("    }");
        }
        if (tokens.Count > 0) sb.Append(",\n    \"tokens\": ").Append(Strings(tokens, 4));
        sb.Append("\n  }\n}\n");
        return sb.ToString();
    }

    /// <summary>
    /// One link of a sentence as the file holds it (spec/translation-file/schema.json, `$defs/link`): the fields it has, in the order the hash writes them (to, form, case, by, was, own).
    /// Its position in the line's list is the N of the `[!g*N]` of its text; nothing here decides it.
    /// </summary>
    private static string Link(LineLink link)
    {
        var fields = new List<string> { "        \"to\": " + Q(link.To!) };
        if (link.Form is not null) fields.Add("        \"form\": " + Q(link.Form));
        if (link.Case is not null) fields.Add("        \"case\": " + Q(link.Case));
        if (link.By is not null) fields.Add("        \"by\": " + Q(link.By));
        if (link.Was is not null) fields.Add("        \"was\": " + Q(link.Was));
        if (link.Own is not null) fields.Add("        \"own\": " + Q(link.Own));
        return "      {\n" + string.Join(",\n", fields) + "\n      }";
    }

    /// <summary>An object of strings with its keys in the ordinal order of their text (the order the content hash reads them in).</summary>
    private static string Map(IReadOnlyList<KeyValuePair<string, string>> pairs, int depth = 4) =>
        "{\n" + string.Join(",\n", pairs.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => new string(' ', depth + 2) + Q(p.Key) + ": " + Q(p.Value))) + "\n" + new string(' ', depth) + "}";

    private static string Strings(IReadOnlyList<string> values, int depth)
    {
        if (values.Count == 0) return "[]";
        var pad = new string(' ', depth + 2);
        return "[\n" + string.Join(",\n", values.Select(v => pad + Q(v))) + "\n" + new string(' ', depth) + "]";
    }
}
