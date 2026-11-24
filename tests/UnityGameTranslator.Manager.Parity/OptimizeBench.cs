// BANC, not the product: the terms and the checks of an OPTIMIZATION (OptimizationPass) and its links (LineLinks) run over a translation file that exists, with NO model — every question is counted and left
// unanswered, so what is counted is what the first level of questions would cost, never what the answers would change. Files only: nothing of a game is read, nothing is written.
// --optimize-bench <translations file> <source language> <target language> [--people N: every Nth line stands as a person's (H), to measure the mix of people and machine]
using System.Diagnostics;
using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.Install;

internal static class OptimizeBench
{
    public static int Run(string[] args)
    {
        string path = args[1], source = args[2], target = args[3];
        int people = args.Contains("--people") ? int.Parse(args[Array.IndexOf(args, "--people") + 1]) : 0;
        var watch = Stopwatch.StartNew();
        var read = OptimizationFile.ReadPath(path);
        if (read.Input is not { } input) { Console.WriteLine("REFUSED " + read.Refusal); return 1; }
        if (people > 0)
        {
            var tagged = input.Lines.Select((p, i) => i % people == 0 && !string.IsNullOrEmpty(p.Value.Value) ? new KeyValuePair<string, TranslationLine>(p.Key, new TranslationLine(p.Value.Value!, "H")) : p).ToList();
            input = new OptimizationInput(input.Format, input.Header, tagged, input.InterfaceLines, input.Lists, input.Tokens, input.Variables, input.Notes);
        }

        Console.WriteLine($"FILE    {input.Lines.Count:N0} lines (format {input.Format}) · by people {input.Given.Count:N0} · machine {input.Machine:N0} · without value {input.WithoutValue.Count:N0} · read {watch.Elapsed.TotalSeconds:F1} s");
        bool all = args.Contains("--all");
        var termsAsked = new List<string>();
        var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        void Count(string what) => counts[what] = counts.GetValueOrDefault(what) + 1;
        var ask = new OptimizationAsk((k, note) => { Count("line" + (note is null ? "" : " with a note")); return null; }, (t, n) => { Count("term"); termsAsked.Add(t); return null; }, (name, k) => { Count("again:" + name); return null; }, w => { Count("one thing?"); return null; });

        watch.Restart();
        long before = GC.GetTotalMemory(true);
        var result = OptimizationPass.Run(input, source, target, "bench", ask, translateCaptured: false, lap: (what, took) => { if (took.TotalSeconds >= 0.3) Console.WriteLine($"LAP     {what}: {took.TotalSeconds:F1} s"); });
        var passTook = watch.Elapsed;
        watch.Restart();
        var linking = LineLinks.Run(result.Lines);
        Console.WriteLine($"TIME    terms and checks {passTook.TotalSeconds:F1} s · links {watch.Elapsed.TotalSeconds:F1} s · managed memory +{(GC.GetTotalMemory(false) - before) / 1048576} MB");

        // É9: the templates deduced from the lines (no model), what they cover and the texts they add
        watch.Restart();
        var deduced = TemplateDeduction.Run(result.Lines);
        int covered = deduced.Templates.Sum(t => t.Covered.Count), byPeople = deduced.Templates.Sum(t => t.Covered.Count(k => result.Lines.Any(l => l.Key == k && l.Value.Tag is "H" or "V")));
        Console.WriteLine($"TEMPL   {deduced.Templates.Count:N0} templates · {covered:N0} lines covered ({byPeople:N0} by people: to read) · {deduced.NewLines.Count:N0} texts added · {deduced.Templates.Sum(t => t.Disagree.Count):N0} lines disagree · {watch.Elapsed.TotalSeconds:F1} s");
        foreach (var t in deduced.Templates.Take(all ? int.MaxValue : 25))
            Console.WriteLine($"  {t.Covered.Count,4} {t.Key}  →  {t.Value}   [{string.Join(", ", t.Fillers.Values.Distinct().Take(5))}]{(t.Disagree.Count > 0 ? $"  ({t.Disagree.Count} disagree)" : "")}");
        foreach (var n in deduced.NewLines.Take(all ? int.MaxValue : 15)) Console.WriteLine($"  +    {n.Key} → {n.Value}");

        // the words the lexicon would ask about (« two words for one thing »), from the lines as they are (the names a line cites not set aside here)
        var lexicon = LexiconSplits.Of(input.Lines.Where(l => !string.IsNullOrEmpty(l.Value.Value) && l.Value.Value != l.Key).Select(l => (l.Key, l.Value.Value!)).ToList());
        Console.WriteLine($"LEXICON {lexicon.Count:N0} words split: " + string.Join(" | ", lexicon.Select(s => $"{s.Word} «{s.T1}» {s.C1}/«{s.T2}» {s.C2}")));

        var syntax = UnityGameTranslator.Manager.Core.Extraction.TermDelimiters.Find(input.Lines.Select(l => l.Key).ToList(), input.Tokens);
        Console.WriteLine($"SYNTAX  {(syntax is null ? "no pair of signs" : $"{syntax.Syntax.Pair} ({syntax.Wrapped:N0} wrapped, {syntax.Alone:N0} also alone)")}");
        int holders = result.Main.TermsAsked;
        Console.WriteLine($"TERMS   {holders:N0} found · decided by people's lines {result.TermsByPeople:N0} · by the machine's lines (clearly agreeing) {result.TermsByMachineLines:N0} · from the file's own term line {result.TermsFromFile:N0} · QUESTIONS REMAINING {result.TermsAsked:N0} · {result.Terms.Count:N0} hold a word");
        Console.WriteLine($"ASKED   texts {result.Main.Asked:N0} (of {input.Lines.Count:N0})");
        foreach (var (what, n) in counts) Console.WriteLine($"ASK     {what}: {n:N0}");
        Console.WriteLine($"REWRITE {result.Rewritten:N0} lines the checks or the terms would change (no answer given, so only terms read from lines)");
        Console.WriteLine($"TOREAD  {result.ToRead.Count:N0} from terms and checks · {linking.ToRead.Count:N0} from links");
        foreach (var t in result.ToRead.Concat(linking.ToRead).GroupBy(t => t.Kind).SelectMany(g => g.Take(all ? 8 : 3)))
            Console.WriteLine($"        {t.Kind}: {(t.Key.Length > 70 ? t.Key.Substring(0, 70) + "…" : t.Key).Replace('\n', ' ')} — {t.Why}");
        Console.WriteLine($"LINKS   {linking.Linked:N0} lines linked · {linking.Problems.Count:N0} not linkable");
        foreach (var t in result.Terms.Take(all ? int.MaxValue : 8)) Console.WriteLine($"SAMPLE  {t.Key} → {t.Word} ({t.Kind}, {t.Uses}×)");
        if (all) Console.WriteLine("ASKED   terms: " + string.Join(", ", termsAsked));
        foreach (var l in linking.Lines.Where(p => p.Value.Links is { Count: > 0 }).Take(all ? 40 : 4)) Console.WriteLine($"LINKED  {l.Key} → {l.Value.Value}");
        return 0;
    }
}

/// <summary>
/// BANC: the WHOLE optimization (OptimizationChain, then what Apply would write: SmartCompletion with the lines it takes out) over a file, with no model: what it reads, makes, takes out, and that a line a person stands behind is the same
/// in the file Apply would write. --optimize-chain <translations file> <source language> <target language> [--people N: every Nth line stands as a person's]
/// </summary>
internal static class OptimizeChain
{
    public static int Run(string[] args)
    {
        string path = args[1];
        int people = args.Contains("--people") ? int.Parse(args[Array.IndexOf(args, "--people") + 1]) : 0;
        string text = File.ReadAllText(path);
        var read = OptimizationFile.Read(text);
        if (read.Input is not { } input) { Console.WriteLine("REFUSED " + read.Refusal); return 1; }
        if (people > 0)
        {
            var tagged = input.Lines.Select((p, i) => i % people == 0 && !string.IsNullOrEmpty(p.Value.Value) ? new KeyValuePair<string, TranslationLine>(p.Key, new TranslationLine(p.Value.Value!, "H")) : p).ToList();
            input = new OptimizationInput(input.Format, input.Header, tagged, input.InterfaceLines, input.Lists, input.Tokens, input.Variables, input.Notes);
        }

        var watch = Stopwatch.StartNew();
        var asked = 0;
        var ask = new OptimizationAsk((k, n) => { asked++; return null; }, (t, n) => { asked++; return null; }, (name, k) => { asked++; return null; }, null);
        var made = OptimizationChain.Run(new OptimizationChainInput(input, "bench", null, args[2], args[3], ask, false));
        Console.WriteLine($"CHAIN   {input.Lines.Count:N0} lines in · {made.Lines:N0} out · {made.Templates:N0} templates · {made.Retired.Count:N0} taken out · {made.Linked:N0} linked · {made.Rewritten:N0} rewritten · {made.ToRead.Count:N0} to review · {made.Skipped.Count:N0} refused by the socle · {asked:N0} questions left unanswered · {watch.Elapsed.TotalSeconds:F1} s");
        foreach (var group in made.ToRead.GroupBy(t => t.Kind)) Console.WriteLine($"REVIEW  {group.Key}: {group.Count():N0}");
        foreach (var skip in made.Skipped.Take(5)) Console.WriteLine($"REFUSED {skip.Key.Replace('\n', ' ')}: {skip.Why}");

        // what Apply would write, from the file as the game holds it (the file itself, tagged as read)
        string mine = people > 0 ? Rewrite(text, input) : text;
        var applied = SmartCompletion.Of(mine, made.Json, false, made.Retired, made.Validated);
        if (applied.Json is null) { Console.WriteLine("APPLY   refused: " + applied.Failure); return 2; }
        Console.WriteLine($"APPLY   {applied.Announcement}");
        var before = OptimizationFile.Read(mine).Input!.Lines.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        var after = OptimizationFile.Read(applied.Json).Input!.Lines.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        int touched = 0, removed = 0;
        foreach (var (key, line) in before)
        {
            if (!(line.Tag is "H" or "V" or "S") || string.IsNullOrEmpty(line.Value)) continue;
            if (!after.TryGetValue(key, out var now)) { removed++; continue; }
            if (now.Value != line.Value || now.Tag != line.Tag || (now.Links?.Count ?? 0) != (line.Links?.Count ?? 0)) touched++;
        }

        Console.WriteLine($"PERSON  lines a person stands behind: {before.Count(p => p.Value.Tag is "H" or "V" or "S" && !string.IsNullOrEmpty(p.Value.Value)):N0} · changed {touched:N0} · removed {removed:N0}");
        Console.WriteLine($"FORMAT  {UnityGameTranslator.Manager.Core.Install.FormatGuard.FormatOf(applied.Json)} · {after.Count:N0} lines");
        // what the Changes window shows before Apply
        if (OptimizationChanges.Of(mine, applied.Json) is { } changes)
        {
            Console.WriteLine($"CHANGES {changes.TakenOut:N0} taken out · {changes.Added:N0} added · {changes.Changed.Count:N0} read otherwise");
            foreach (var c in changes.Changed.Take(args.Contains("--all") ? int.MaxValue : 8)) Console.WriteLine($"        {c.Key.Replace('\n', ' ')} : « {c.Before.Replace('\n', ' ')} » → « {c.Now.Replace('\n', ' ')} »");
        }

        // --out <folder>: the file Apply would write and the lines it takes out, for the mod's own display to replay (Core.Checks `retired`)
        if (args.Contains("--out"))
        {
            string folder = args[Array.IndexOf(args, "--out") + 1];
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "translation.json"), applied.Json);
            File.WriteAllText(Path.Combine(folder, "retired.json"), System.Text.Json.JsonSerializer.Serialize(made.Retired));
            Console.WriteLine($"WRITTEN {folder}");
        }
        return 0;
    }

    /// <summary>The file with the lines the bench tagged as a person's written back as such: what a game with a person's lines would hold.</summary>
    private static string Rewrite(string original, OptimizationInput tagged)
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse(original)!.AsObject();
        foreach (var (key, line) in tagged.Lines)
            if (line.Tag == "H" && node[key] is System.Text.Json.Nodes.JsonObject o) o["t"] = "H";
            else if (line.Tag == "H" && node[key] is { } bare) node[key] = new System.Text.Json.Nodes.JsonObject { ["v"] = bare.DeepClone(), ["t"] = "H" };
        return node.ToJsonString();
    }
}
