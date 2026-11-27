// BANC, not the product: the « Text files » windows a real pass recorded, asked again N times as they are and with « yes, no or unsure » made « yes or no »
// (the schema's enum with it), through the pass's own probe call; one line per container whose answers are not all the recorded one.
// --hypotheses-sample <smart folder> <source language> <server url> <model> <n> <out.tsv>
using System.Text.Json;
using System.Text.RegularExpressions;
using UnityGameTranslator.Manager.Core.Api;
using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.Extraction.Questions;
using UnityGameTranslator.Manager.Core.Model;

internal static class HypothesesSample
{
    public static int Run(string[] args)
    {
        string folder = args[1], source = args[2], url = args[3], model = args[4], outPath = args[6];
        int n = int.Parse(args[5]);
        // a 8th argument: at most this many windows, taken evenly through the record (a sample, not the whole pass)
        int most = args.Length > 7 ? int.Parse(args[7]) : int.MaxValue;
        // the chain's form at its temperature, against the two-answer form at 0 (user, 2026-11-26)
        double[] warmth = { AiServerProbe.StructuredTemperature, 0 };
        var probe = new AiServerProbe();
        string? field = SmartEfforts.Field(PassSteps.Of("hypotheses")!.Reasons, null);
        string asIs = HypothesesQuestion.Instruction(source), two = asIs.Replace("yes, no or unsure", "yes or no");
        string twoSchema = HypothesesQuestion.Schema.Replace("\"enum\":[\"yes\",\"no\",\"unsure\"]", "\"enum\":[\"yes\",\"no\"]");
        if (two == asIs || twoSchema == HypothesesQuestion.Schema) { Console.WriteLine("the two forms are the same: the question's words moved"); return 1; }
        using var o = new StreamWriter(outPath, false, new System.Text.UTF8Encoding(false));
        o.WriteLine("window\tcontainer\trecorded\tas it is\tyes or no\tfacts");
        int window = 0;
        var totals = new Dictionary<string, int>();
        void Count(string k) => totals[k] = totals.TryGetValue(k, out int c) ? c + 1 : 1;
        var all = File.ReadLines(Path.Combine(folder, "hypotheses.ledger.jsonl")).ToList();
        int step = Math.Max(1, (int)Math.Ceiling(all.Count / (double)Math.Min(most, all.Count)));
        foreach (var line in all.Where((_, i) => i % step == 0))
        {
            window++;
            using var doc = JsonDocument.Parse(line);
            string q = doc.RootElement.GetProperty("question").GetString()!;
            int mark = q.IndexOf('\u001f');
            if (mark >= 0) q = q[..mark];
            var nameOf = new Dictionary<string, string>(StringComparer.Ordinal);
            var facts = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (Match m in Regex.Matches(q, @"^(C\d+) \| (.+?) — (.*)$", RegexOptions.Multiline)) { nameOf[m.Groups[1].Value] = m.Groups[2].Value; facts[m.Groups[2].Value] = m.Groups[3].Value; }
            Dictionary<string, string> Read(string? reply)
            {
                var said = new Dictionary<string, string>(StringComparer.Ordinal);
                if (reply is null) return said;
                var read = Families.ReadWindow(reply, nameOf);
                if (read.Unreadable is not null) return said;
                foreach (var f in read.Families) foreach (var c in f.Members) said[c] = f.Holds;
                return said;
            }
            var recorded = Read(doc.RootElement.GetProperty("answer").GetString());
            var runs = new List<Dictionary<string, string>>[] { new(), new() };
            for (int form = 0; form < 2; form++)
                for (int i = 0; i < n; i++)
                {
                    var reply = probe.AskStructuredAsync(url, model, form == 0 ? asIs : two, q, form == 0 ? HypothesesQuestion.Schema : twoSchema, field, temperature: warmth[form]).GetAwaiter().GetResult();
                    if (reply.Reply is null) Console.WriteLine($"window {window}, {(form == 0 ? "as it is" : "yes or no")}, draw {i + 1}: no answer ({reply.Failure?.Kind}, {reply.Failure?.Characters} characters written, {reply.Failure?.ReasoningCharacters} reasoned, finish {reply.Failure?.FinishReason})");
                    runs[form].Add(Read(reply.Reply));
                    Console.WriteLine($"window {window}/{(form == 0 ? "as it is" : "yes or no")}/{i + 1} done");
                }
            foreach (var (_, container) in nameOf)
            {
                string was = recorded.TryGetValue(container, out var w) ? w : "-";
                string Said(int form) => string.Join(",", runs[form].Select(r => r.Count == 0 ? "?" : r.TryGetValue(container, out var s) ? s : "-"));
                string a = Said(0), b = Said(1);
                foreach (var s in a.Split(',')) Count("as it is: " + was + " -> " + s);
                foreach (var s in b.Split(',')) Count("yes or no: " + was + " -> " + s);
                if ((a + "," + b).Split(',').Any(s => s != was)) o.WriteLine($"{window}\t{container}\t{was}\t{a}\t{b}\t{(facts[container].Length > 300 ? facts[container][..300] : facts[container])}");
            }
            o.Flush();
        }
        foreach (var (k, c) in totals.OrderBy(p => p.Key, StringComparer.Ordinal)) Console.WriteLine($"{c,6}  {k}");
        return 0;
    }
}
