// BANC, not the product: the yes/no questions a real pass recorded in one ledger (the code of a family, the shaping, the wrap, the lexicon), asked of an Ollama
// DECISION model as a `noul` — the state is the question without its last line, that last line is the instructions — beside the answer the pass kept (the majority
// of its draws). The sample is every k-th question of each recorded answer. One line per question in the file.
// --decision-yesno-sample <ledger.jsonl> <server url> <model> <questions per answer> <out.tsv>
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

internal static class DecisionYesNoSample
{
    public static int Run(string[] args)
    {
        string ledger = args[1], url = args[2].TrimEnd('/'), model = args[3], outPath = args[5];
        int per = int.Parse(args[4]);
        // a 7th argument: the wording of the shaping's question (DecisionBench.Shaping), for a shaping ledger
        var wording = args.Length > 6 ? DecisionBench.Shaping(int.Parse(args[6])) : null;
        var draws = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var order = new List<string>();
        string recordedBy = "";
        foreach (var line in File.ReadLines(ledger))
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
        foreach (string answer in new[] { "yes", "no" })
        {
            var of = order.Where(q => Kept(q) == answer).ToList();
            int step = Math.Max(1, of.Count / per);
            sample.AddRange(of.Where((_, i) => i % step == 0).Take(per));
        }
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        using var o = new StreamWriter(outPath, false, new UTF8Encoding(false));
        o.WriteLine($"recorded ({recordedBy})\tdraws\t{model}\tP(yes)\tinput tokens\tinstructions\tstate");
        var table = new SortedDictionary<string, int>(StringComparer.Ordinal);
        int maxTokens = 0, failed = 0, notAsked = 0;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        foreach (string whole in sample)
        {
            string q = whole.Replace("\r", "").TrimEnd();
            int cut = q.LastIndexOf('\n');
            string last = cut < 0 ? q : q[(cut + 1)..], state = cut < 0 ? "" : q[..cut].TrimEnd();
            if (last.EndsWith(" Answer yes or no.", StringComparison.Ordinal)) last = last[..^" Answer yes or no.".Length];
            if (!last.EndsWith('?')) { notAsked++; continue; }
            var body = new JsonObject { ["model"] = model, ["state"] = state, ["questions"] = new JsonObject { ["q"] = wording?.DeepClone() ?? new JsonObject { ["type"] = "noul", ["instructions"] = last } } };
            var resp = http.PostAsync(url + "/v1/systemone", new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            string text = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            string shown = state.Replace("\n", " ⏎ ").Replace("\t", " ");
            if (!resp.IsSuccessStatusCode)
            {
                failed++;
                o.WriteLine($"{Kept(whole)}\t{string.Join(",", draws[whole])}\tHTTP {(int)resp.StatusCode}\t\t\t{last}\t{shown}");
                if (failed == 1) Console.WriteLine($"first refusal ({state.Length} characters of state): " + (text.Length > 300 ? text[..300] : text));
                continue;
            }
            using var doc = JsonDocument.Parse(text);
            double p = doc.RootElement.GetProperty("answers").GetProperty("q").GetProperty("noul").GetDouble();
            int tokens = doc.RootElement.GetProperty("usage").GetProperty("input_tokens").GetInt32();
            maxTokens = Math.Max(maxTokens, tokens);
            string key = $"{Kept(whole),-3} -> {(p >= 0.5 ? "yes" : "no")}";
            table[key] = table.TryGetValue(key, out int c) ? c + 1 : 1;
            o.WriteLine($"{Kept(whole)}\t{string.Join(",", draws[whole])}\t{(p >= 0.5 ? "yes" : "no")}\t{p.ToString("F3", CultureInfo.InvariantCulture)}\t{tokens}\t{last}\t{shown}");
        }
        Console.WriteLine($"{Path.GetFileName(ledger)}: {model} against {recordedBy}, {sample.Count} questions, {watch.Elapsed.TotalSeconds:F0} s, {failed} refused, {notAsked} not ending with a question, largest {maxTokens} tokens");
        foreach (var (k, c) in table) Console.WriteLine($"{c,5}  {k}");
        return 0;
    }
}
