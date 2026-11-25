// BANC, not the product: routing questions a real pass recorded, asked of an Ollama DECISION model (DecisionBench.Routing, the wording by number), beside the answer the
// pass kept (the majority of its draws). The sample is every k-th question of each recorded answer, so the three are as many. One line per question in the file.
// --decision-routing-sample <smart folder> <source language> <server url> <model> <questions per answer> <out.tsv> <wording>
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

internal static class DecisionRoutingSample
{
    public static int Run(string[] args)
    {
        string folder = args[1], source = args[2], url = args[3].TrimEnd('/'), model = args[4], outPath = args[6];
        int per = int.Parse(args[5]), variant = int.Parse(args[7]);
        var draws = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var order = new List<string>();
        string recordedBy = "";
        foreach (var line in File.ReadLines(Path.Combine(folder, "routing.ledger.jsonl")))
        {
            using var doc = JsonDocument.Parse(line);
            string q = doc.RootElement.GetProperty("question").GetString()!;
            int mark = q.IndexOf('\u001f');
            if (mark >= 0) q = q[..mark];
            string answer;
            try { using var a = JsonDocument.Parse(doc.RootElement.GetProperty("answer").GetString()!); answer = a.RootElement.GetProperty("answer").GetString() ?? "?"; }
            catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { answer = "?"; }
            if (!draws.TryGetValue(q, out var list)) { draws[q] = list = new List<string>(); order.Add(q); }
            list.Add(answer);
            recordedBy = doc.RootElement.GetProperty("model").GetString()!;
        }
        string Kept(string q) => draws[q].GroupBy(a => a).OrderByDescending(g => g.Count()).First().Key;
        var sample = new List<string>();
        foreach (string answer in new[] { "all", "some", "none" })
        {
            var of = order.Where(q => Kept(q) == answer).ToList();
            int step = Math.Max(1, of.Count / per);
            sample.AddRange(of.Where((_, i) => i % step == 0).Take(per));
        }
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        using var o = new StreamWriter(outPath, false, new UTF8Encoding(false));
        o.WriteLine($"recorded ({recordedBy})\tdraws\t{model}\tconfidence\tall\tsome\tnone\tinput tokens\tquestion");
        var table = new SortedDictionary<string, int>(StringComparer.Ordinal);
        int maxTokens = 0, failed = 0;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        foreach (string q in sample)
        {
            var body = new JsonObject { ["model"] = model, ["state"] = q.Replace("\r", ""), ["questions"] = new JsonObject { ["q"] = DecisionBench.Routing(source, variant) } };
            var resp = http.PostAsync(url + "/v1/systemone", new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            string text = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            string shown = q.Replace("\r", "").Replace("\n", " ⏎ ").Replace("\t", " ");
            if (!resp.IsSuccessStatusCode) { failed++; o.WriteLine($"{Kept(q)}\t{string.Join(",", draws[q])}\tHTTP {(int)resp.StatusCode}\t\t\t\t\t\t{shown}"); if (failed == 1) Console.WriteLine("first refusal: " + (text.Length > 300 ? text[..300] : text)); continue; }
            using var doc = JsonDocument.Parse(text);
            var a = doc.RootElement.GetProperty("answers").GetProperty("q");
            string said = a.GetProperty("choice").GetString()!;
            var p = a.GetProperty("probabilities");
            string P(string k) => p.GetProperty(k).GetDouble().ToString("F2", CultureInfo.InvariantCulture);
            int tokens = doc.RootElement.GetProperty("usage").GetProperty("input_tokens").GetInt32();
            maxTokens = Math.Max(maxTokens, tokens);
            string key = $"{Kept(q),-5} -> {said}";
            table[key] = table.TryGetValue(key, out int c) ? c + 1 : 1;
            o.WriteLine($"{Kept(q)}\t{string.Join(",", draws[q])}\t{said}\t{a.GetProperty("confidence").GetDouble().ToString("F2", CultureInfo.InvariantCulture)}\t{P("all")}\t{P("some")}\t{P("none")}\t{tokens}\t{shown}");
        }
        Console.WriteLine($"{model} against {recordedBy}, {sample.Count} questions, wording {variant}, {watch.Elapsed.TotalSeconds:F0} s, {failed} refused, largest question {maxTokens} tokens");
        foreach (var (k, c) in table) Console.WriteLine($"{c,5}  {k}");
        return 0;
    }
}
