// BANC, not the product: the test cases of Smart defaults whose answer is closed (routing: all/some/none; a yes or no for the code of a family, the shaping, the wrap,
// the lexicon), asked of an Ollama DECISION model (POST /v1/systemone: a state, one question with its type, instructions and criteria) and judged by the case's own judge.
// The state is the case's question without its last line; that last line, the question itself, is the instructions. n = 0 prints what would be sent.
// --decision-bench <source> <target> <server url> <model> <n>
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using UnityGameTranslator.Manager.Core.Api;

internal static class DecisionBench
{
    private static readonly string[] Closed = { "routing", "hypotheses-code", "shaping", "wrap", "lexicon" };

    public static int Run(string[] args)
    {
        string source = args[1], url = args[3].TrimEnd('/'), model = args[4];
        int n = int.Parse(args[5]);
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        int rightCases = 0, cases = 0;
        foreach (var c in SmartActionCases.Build(source, args[2]).Where(x => Closed.Contains(x.Step)))
        {
            string q = c.Question.Replace("\r", "").TrimEnd();
            int cut = q.LastIndexOf('\n');
            string last = cut < 0 ? q : q[(cut + 1)..], state = cut < 0 ? q : q[..cut].TrimEnd();
            // a decision model writes nothing: « Answer yes or no. » after the question is how a writing model is told, and is not sent
            if (last.EndsWith(" Answer yes or no.", StringComparison.Ordinal)) last = last[..^" Answer yes or no.".Length];
            bool asks = last.EndsWith('?');
            JsonObject question;
            if (c.Step == "routing")
            {
                state = q;
                question = new JsonObject
                {
                    ["type"] = "choice",
                    ["instructions"] = $"How many of these texts, stored in one place of a video game's files, are written in {source}? Names, titles and single words written in {source} count as written in {source}.",
                    ["criteria"] = new JsonObject
                    {
                        ["all"] = $"All of the texts, or nearly all, are written in {source}.",
                        ["some"] = $"Some of the texts are written in {source}, mixed with texts that are not: other languages, identifiers, file names, code.",
                        ["none"] = $"None of the texts is written in {source}.",
                    },
                };
            }
            else
            {
                if (!asks) { Console.WriteLine($"{c.Step,-16} {c.Name}: the question does not end with a question — not asked"); continue; }
                question = new JsonObject { ["type"] = "noul", ["instructions"] = last };
            }
            if (n == 0) { Console.WriteLine($"=== {c.Step} / {c.Name}\nINSTRUCTIONS: {question["instructions"]}\nSTATE:\n{state}\n"); continue; }
            cases++;
            int right = 0;
            var said = new List<string>();
            string? why = null;
            for (int i = 0; i < n; i++)
            {
                var body = new JsonObject { ["model"] = model, ["state"] = state, ["questions"] = new JsonObject { ["q"] = question.DeepClone() } };
                var resp = http.PostAsync(url + "/v1/systemone", new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
                string text = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                if (!resp.IsSuccessStatusCode) { said.Add($"HTTP {(int)resp.StatusCode}"); why = text.Length > 200 ? text[..200] : text; continue; }
                using var doc = JsonDocument.Parse(text);
                var a = doc.RootElement.GetProperty("answers").GetProperty("q");
                string answer;
                if (c.Step == "routing")
                {
                    answer = a.GetProperty("choice").GetString()!;
                    said.Add(answer + " " + a.GetProperty("confidence").GetDouble().ToString("F2", CultureInfo.InvariantCulture));
                }
                else
                {
                    double p = a.GetProperty("noul").GetDouble();
                    answer = p >= 0.5 ? "yes" : "no";
                    said.Add(answer + " " + p.ToString("F2", CultureInfo.InvariantCulture));
                }
                string? wrong = c.Judge(JsonSerializer.Serialize(new { answer }));
                if (wrong is null) right++; else why = wrong;
            }
            if (right == n) rightCases++;
            Console.WriteLine($"{model,-18} {c.Step,-16} {right}/{n}  [{string.Join(", ", said)}]  {c.Name}" + (why is null ? "" : "   — " + why));
        }
        if (n > 0) Console.WriteLine($"{model}: {rightCases}/{cases} cases right every time");
        return 0;
    }
}
