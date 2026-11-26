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

    /// <summary>The routing question as a decision model is asked it; the wordings measured, by number.</summary>
    public static JsonObject Routing(string source, int variant) => variant switch
    {
        0 => Choice($"How many of these texts, stored in one place of a video game's files, are written in {source}? Names, titles and single words written in {source} count as written in {source}.",
            $"All of the texts, or nearly all, are written in {source}.",
            $"Some of the texts are written in {source}, mixed with texts that are not: other languages, identifiers, file names, code.",
            $"None of the texts is written in {source}."),
        1 => Choice($"These texts are stored in one place of a video game's files. How many of them are {source} text written for a person to read: sentences, names, titles, single words?",
            $"All of the texts, or nearly all, are {source} text written for a person to read.",
            $"Some of the texts are {source} text written for a person to read, mixed with texts that are not: other languages, identifiers, file names, code.",
            $"None of the texts is {source} text written for a person to read: they are another language, or identifiers, file names, code."),
        2 => Choice($"These texts are stored in one place of a video game's files. How many of them are written in {source}? A name, a title or a single word written in {source} is written in {source}. An identifier used by the code, a file name or a code string is not, even when it is made of {source} words.",
            $"All of the texts, or nearly all, are written in {source}.",
            $"Some of the texts are written in {source}, mixed with texts that are not: other languages, identifiers, file names, code.",
            $"None of the texts is written in {source}: they are another language, or identifiers, file names, code."),
        _ => throw new ArgumentOutOfRangeException(nameof(variant)),
    };

    /// <summary>
    /// The shaping's yes/no as a decision model is asked it; the wordings measured, by number (0: the chain's question as it is). Asked as written, the question
    /// « anything a player would NOT see » is answered yes for a text that is an identifier and nothing else: true to the letter, and it opens the question of the
    /// transformations for nothing. What the step wants to know is whether a part INSIDE a shown text is hidden or removed.
    /// </summary>
    public static JsonObject? Shaping(int variant) => variant switch
    {
        0 => null,
        1 => new JsonObject
        {
            ["type"] = "noul",
            ["instructions"] = "Does the game hide or remove a part of these stored texts before it shows them to the player?",
            ["criteria"] = new JsonObject
            {
                ["true"] = "Some texts hold a part the player does not see, inside or around the words shown: a speaker tag, a command, a marker, an id, an escape code written out such as \n.",
                ["false"] = "Each text is shown exactly as it is stored, or is not shown to the player at all.",
            },
        },
        // 2: the chain's own question, and what « no » covers said in the criteria (wording 1 made the small d3 miss speaker tags)
        2 => new JsonObject
        {
            ["type"] = "noul",
            ["instructions"] = "Do these stored texts contain anything a player would NOT see on screen (ids, commands, speaker tags, escape codes written out, technical markers)?",
            ["criteria"] = new JsonObject
            {
                ["true"] = "Inside the words a player reads, some texts hold a part the player does not see: a speaker tag, a command, a marker, an id, an escape code written out.",
                ["false"] = "The texts are shown exactly as stored, or they are names and messages of the code that a player never reads.",
            },
        },
        _ => throw new ArgumentOutOfRangeException(nameof(variant)),
    };

    private static JsonObject Choice(string instructions, string all, string some, string none) =>
        new() { ["type"] = "choice", ["instructions"] = instructions, ["criteria"] = new JsonObject { ["all"] = all, ["some"] = some, ["none"] = none } };

    public static int Run(string[] args)
    {
        string source = args[1], url = args[3].TrimEnd('/'), model = args[4];
        int n = int.Parse(args[5]);
        // a 7th argument chooses the wording of the routing question (0: the first one measured), and keeps the routing cases alone
        int variant = args.Length > 6 ? int.Parse(args[6]) : 0;
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        int rightCases = 0, cases = 0;
        foreach (var c in SmartActionCases.Build(source, args[2]).Where(x => Closed.Contains(x.Step) && (args.Length <= 6 || x.Step == (args.Length > 7 ? args[7] : "routing"))))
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
                question = Routing(source, variant);
            }
            else
            {
                if (!asks) { Console.WriteLine($"{c.Step,-16} {c.Name}: the question does not end with a question — not asked"); continue; }
                question = (c.Step == "shaping" ? Shaping(variant) : null) ?? new JsonObject { ["type"] = "noul", ["instructions"] = last };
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
