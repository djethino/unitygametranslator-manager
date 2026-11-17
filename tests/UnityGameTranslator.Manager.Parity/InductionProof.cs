// BANC, not the product: the induction of the templates (TemplateInduction) run on the PROTOTYPE'S OWN inputs — its templates.json, the translations of its entries (its final file), the whole names it
// asked (`.wholes-context.json`) and the lines it asked (`.answers.json`) — and what it makes put against what the prototype made from the same inputs: its `_lists` (the lists, their forms, their
// agreements, their joins; the templates' oracles), the templates' lines, its report (`.templates.txt`). No game read, no model, nothing asked: a question the record does not hold is said.
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityGameTranslator.Manager.Core.Extraction;

internal static class InductionProof
{
    public static int Run(string recordFolder, string outFolder, string? coldName)
    {
        Directory.CreateDirectory(outFolder);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        string cold = Path.Combine(recordFolder, coldName ?? "translations-cold.json");
        var file = JObject.Parse(File.ReadAllText(cold));
        string language = (string)file["_target_language"]!;
        string game = (string)file["_game"]!["name"]!;
        var templates = JsonConvert.DeserializeObject<List<RecipeTemplate>>(File.ReadAllText(Path.Combine(recordFolder, "templates.json")))!;
        var named = TemplateNames.Apart(templates);

        // what the prototype's `Answered` read: the final line of a text, unless it is the text itself
        var lineOf = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var p in file.Properties())
            if (p.Value is JObject o && o["v"] is JValue v && v.Type == JTokenType.String && !p.Name.StartsWith('_')) lineOf[p.Name] = (string)v!;
        string? Translated(string s) => lineOf.TryGetValue(s, out var a) && a != s ? a.Trim() : null;

        var wholes = JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(cold + ".wholes-context.json"))!;
        var answers = JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(cold + ".answers.json"))!;
        // the prototype wrote the note of a template's frame with the line ends of the machine it ran on (CRLF); the Manager writes them LF
        var lineAnswers = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (k, v) in answers)
        {
            int at = k.IndexOf('\u0001');
            lineAnswers[at < 0 ? k : k.Substring(0, at + 1) + k.Substring(at + 1).Replace("\r\n", "\n")] = v;
        }

        var notRecorded = new List<string>();
        string? AskWhole(string cacheKey, string system, string user)
        {
            if (!wholes.TryGetValue(cacheKey, out var w)) { notRecorded.Add("whole: " + cacheKey); return null; }
            w = w?.Trim().Trim('"', '«', '»', ' ');
            return !string.IsNullOrEmpty(w) && w != cacheKey ? w : null;
        }
        string? AskLine(string frame, string note)
        {
            if (!lineAnswers.TryGetValue(note == null ? frame : frame + "\u0001" + note, out var known)) { notRecorded.Add("line: " + frame); return null; }
            return known != frame ? known.Trim() : null;
        }

        var induced = TemplateInduction.Run(named.Templates, language, game, Translated, AskWhole, AskLine, named.RenamedAt);
        File.WriteAllLines(Path.Combine(outFolder, "templates-ours.txt"), induced.Report);
        Console.WriteLine($"OURS    {named.Templates.Count} templates, {induced.Accepted} accepted, {induced.Refused} refused, {induced.Asked} whole names asked; {induced.Lines.Count} lines, {induced.Lists.By.Count} lists [{sw.Elapsed.TotalSeconds:F1}s]");
        Console.WriteLine($"        not recorded: {notRecorded.Count}" + (notRecorded.Count > 0 ? " e.g. " + string.Join(" | ", notRecorded.Take(3).Select(x => x.Length > 90 ? x.Substring(0, 90) : x)) : ""));

        // ---- the lists
        var theirs = (JObject)file["_lists"]!["lists"]!;
        var ours = induced.Lists.InOrder.ToList();
        bool sameOrder = theirs.Properties().Select(p => p.Name).SequenceEqual(ours.Select(p => p.Key));
        Console.WriteLine($"LISTS   prototype {theirs.Count}, ours {ours.Count}; same names in the same order: {sameOrder}");
        int same = 0, different = 0, onlyOurs = 0, onlyTheirs = 0;
        var firstDifferent = new List<string>();
        foreach (var (name, list) in ours)
        {
            if (theirs[name] is not JObject their) { onlyOurs++; continue; }
            var mine = new JObject { ["field"] = list.Field, ["row"] = list.Row, ["values"] = new JArray(list.Values) };
            if (list.Forms.Count > 0) mine["forms"] = new JObject(list.Forms.Select(f => new JProperty(f.Key, new JObject(f.Value.Select(e => new JProperty(e.Key, e.Value))))));
            if (list.Agree.Count > 0) mine["agree"] = new JObject(list.Agree.Select(f => new JProperty(f.Key, new JObject(f.Value.Select(e => new JProperty(e.Key, e.Value))))));
            if (list.JoinBetween != null) mine["join"] = new JObject { ["between"] = list.JoinBetween, ["next"] = list.JoinNext };
            if (JToken.DeepEquals(mine, their)) same++;
            else
            {
                different++;
                if (firstDifferent.Count < 5) firstDifferent.Add($"{name}: {Describe(mine, their)}");
            }
        }
        foreach (var p in theirs.Properties()) if (!ours.Any(o => o.Key == p.Name)) onlyTheirs++;
        Console.WriteLine($"LISTS   identical {same}, different {different}, only ours {onlyOurs}, only the prototype's {onlyTheirs}");
        foreach (var d in firstDifferent) Console.WriteLine("        DIFFERENT " + d);

        // ---- the templates' lines and their oracles
        var theirMeta = (JObject)file["_lists"]!["templates"]!;
        int linesSame = 0, linesDifferent = 0, linesOnlyOurs = 0, linesOnlyTheirs = 0;
        var firstLines = new List<string>();
        foreach (var (key, value) in induced.Lines)
        {
            if (!lineOf.TryGetValue(key, out var theirValue)) { linesOnlyOurs++; if (firstLines.Count < 5) firstLines.Add($"only ours {key} → {value}"); continue; }
            if (theirValue == value) linesSame++;
            else { linesDifferent++; if (firstLines.Count < 5) firstLines.Add($"{key}\n          ours   {value}\n          theirs {theirValue}"); }
        }
        foreach (var key in theirMeta.Properties().Select(p => p.Name))
            if ((string?)theirMeta[key]!["oracle"] != "refused" && lineOf.ContainsKey(key) && !induced.Lines.Any(l => l.Key == key)) { linesOnlyTheirs++; Console.WriteLine($"        only the prototype's {key} → {lineOf[key]}  [meta {theirMeta[key]!.ToString(Formatting.None)}; ours {(induced.Meta.Any(m => m.Key == key) ? induced.Meta.First(m => m.Key == key).Value.ToString() : "none")}]"); }
        Console.WriteLine($"LINES   identical {linesSame}, different {linesDifferent}, only ours {linesOnlyOurs}, only the prototype's {linesOnlyTheirs}");
        foreach (var d in firstLines) Console.WriteLine("        " + d);

        int metaSame = 0, metaDifferent = 0;
        foreach (var (key, meta) in induced.Meta)
        {
            if (theirMeta[key] is JObject their && (string?)their["oracle"] == meta.Oracle && ((int?)their["witnesses"] ?? 0) == meta.Witnesses && ((int?)their["names"] ?? 0) == meta.Names
                && JToken.DeepEquals(their["fields"] ?? JValue.CreateNull(), meta.Fields is null ? JValue.CreateNull() : new JArray(meta.Fields))) metaSame++;
            else { metaDifferent++; Console.WriteLine($"        ORACLE DIFFERENT {key}: ours {meta} / theirs {theirMeta[key]?.ToString(Formatting.None)}"); }
        }
        Console.WriteLine($"ORACLES identical {metaSame}, different {metaDifferent}; prototype {theirMeta.Count}, ours {induced.Meta.Count}; same keys in the same order: {theirMeta.Properties().Select(p => p.Name).SequenceEqual(induced.Meta.Select(m => m.Key))}");

        // ---- the report
        string reportPath = cold + ".templates.txt";
        if (File.Exists(reportPath))
        {
            // a report line may hold the text's own line breaks: both sides are read as lines of text
            var theirReport = File.ReadAllText(reportPath).Replace("\r\n", "\n").TrimEnd('\n').Split('\n');
            var myReport = induced.Report.SelectMany(l => l.Replace("\r\n", "\n").Split('\n')).ToList();
            int common = 0;
            while (common < Math.Min(theirReport.Length, myReport.Count) && theirReport[common] == myReport[common]) common++;
            Console.WriteLine($"REPORT  prototype {theirReport.Length} lines, ours {myReport.Count}; the same up to line {common}" + (common < Math.Min(theirReport.Length, myReport.Count)
                ? $"\n        theirs {Clip(theirReport[common])}\n        ours   {Clip(myReport[common])}" : ""));
            int identicalLines = myReport.Intersect(theirReport).Count();
            Console.WriteLine($"        {identicalLines} of our {myReport.Distinct().Count()} distinct report lines are in the prototype's report");
        }

        // ---- the notes of the entries: what the prototype asked each entry with, against what ours says of it
        string literalPath = Path.Combine(recordFolder, "literal-lists.json");
        var literal = File.Exists(literalPath) ? JsonConvert.DeserializeObject<List<LiteralList>>(File.ReadAllText(literalPath))! : new List<LiteralList>();
        var entryNotes = ListEntryNotes.Of(named.Templates, literal);
        int noteSame = 0, noteDifferent = 0, noteOnlyOurs = 0, noteOnlyOursAsked = 0, noteOnlyTheirs = 0;
        var byLine = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var k in answers.Keys)
        {
            int at = k.IndexOf((char)1);
            if (at < 0) continue;
            string note = k.Substring(at + 1);
            if (note.StartsWith("This text is one entry of a list", StringComparison.Ordinal) || note.StartsWith("This text is entry ", StringComparison.Ordinal))
            {
                if (!byLine.TryGetValue(k.Substring(0, at), out var held)) byLine[k.Substring(0, at)] = held = new List<string>();
                held.Add(note);
            }
        }
        var firstNotes = new List<string>();
        foreach (var (entry, note) in entryNotes)
        {
            if (!byLine.TryGetValue(entry, out var recorded)) { noteOnlyOurs++; if (lineOf.ContainsKey(entry)) noteOnlyOursAsked++; continue; }
            if (recorded.Any(r => r == note || r.StartsWith(note + "\n", StringComparison.Ordinal))) noteSame++;
            else { noteDifferent++; if (firstNotes.Count < 3) firstNotes.Add($"{entry}\n          ours   {Clip(note)}\n          theirs {Clip(recorded[0])}"); }
        }
        foreach (var line in byLine.Keys) if (!entryNotes.ContainsKey(line)) noteOnlyTheirs++;
        Console.WriteLine($"NOTES   entries told by ours {entryNotes.Count}, by the prototype's answers {byLine.Count}: identical {noteSame}, different {noteDifferent}, only ours {noteOnlyOurs} (of which lines of the file: {noteOnlyOursAsked}), only the prototype's {noteOnlyTheirs}");
        foreach (var d in firstNotes) Console.WriteLine("        " + d);

        // ---- the file's shape
        var fileLines = TemplateFileForm.Of(named.Templates, induced, k => lineOf.TryGetValue(k, out var v) ? v : null);
        Console.WriteLine($"FORM    entries with fields {fileLines.Entries.Count} (forms {fileLines.Entries.Count(e => e.Value.Forms is { Count: > 0 })}, use {fileLines.Entries.Count(e => e.Value.Use is { Count: > 0 })}, class {fileLines.Entries.Count(e => e.Value.Class is { Count: > 0 })}), template lines {fileLines.Templates.Count}, lists {fileLines.Lists.Count}, notes {fileLines.Notes.Count}");
        foreach (var n in fileLines.Notes.Take(5)) Console.WriteLine("        note: " + Clip(n));
        return 0;
    }

    private static string Clip(string s) => s.Length > 260 ? s.Substring(0, 260) + "…" : s;

    private static string Describe(JObject mine, JObject their)
    {
        var sb = new StringBuilder();
        foreach (var name in mine.Properties().Select(p => p.Name).Union(their.Properties().Select(p => p.Name)))
        {
            if (JToken.DeepEquals(mine[name], their[name])) continue;
            sb.Append(name).Append(" differs (").Append(mine[name] == null ? "none" : Clip(mine[name]!.ToString(Formatting.None))).Append(" / ").Append(their[name] == null ? "none" : Clip(their[name]!.ToString(Formatting.None))).Append("); ");
        }
        return sb.ToString();
    }
}
