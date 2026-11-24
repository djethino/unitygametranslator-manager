// BANC, not the product: the « language detection » questions a real pass recorded, asked again of other models through the pass's own door (PassModel.Ask),
// three times each, so that a model can be judged on the very units it will meet. --routing-sample <smart folder> <server url> <model> <place substring>...
using System.Text.Json;
using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.Model;
using UnityGameTranslator.Manager.Core.Api;

internal static class RoutingSample
{
    public static int Run(string[] args)
    {
        string folder = args[1], url = args[2], modelName = args[3];
        var wanted = args.Skip(4).ToList();
        var questions = new List<(string Place, string Question, string Was, string WasModel)>();
        foreach (var line in File.ReadLines(Path.Combine(folder, "routing.ledger.jsonl")))
        {
            using var doc = JsonDocument.Parse(line);
            string q = doc.RootElement.GetProperty("question").GetString()!;
            int mark = q.IndexOf('\u001f');
            string bare = mark < 0 ? q : q[..mark];
            foreach (var w in wanted)
                if (bare.Contains("Where the game keeps them: " + w + "\n", StringComparison.Ordinal) && !questions.Any(x => x.Place == w))
                    questions.Add((w, bare, doc.RootElement.GetProperty("answer").GetString()!, doc.RootElement.GetProperty("model").GetString()!));
        }
        var context = new PassContext("bench", "English", "Swedish");
        var server = new SmartServer(url, null, SmartServerSource.Own);
        var model = new PassModel(new AiServerProbe(), server, _ => new SmartChoice(new SmartKindChoice { Model = modelName }, SmartChoiceSource.AllActions), context);
        foreach (var w in wanted)
        {
            var found = questions.FirstOrDefault(x => x.Place == w);
            if (found.Question is null) { Console.WriteLine($"NOT IN THE RECORD  {w}"); continue; }
            var said = new List<string>();
            for (int i = 0; i < 3; i++)
            {
                string reply = model.Ask("routing", found.Question + "\u001fdraw " + (i + 1));
                try { using var r = JsonDocument.Parse(reply); said.Add(r.RootElement.GetProperty("answer").GetString() ?? "?"); }
                catch (JsonException) { said.Add("unreadable"); }
            }
            Console.WriteLine($"{modelName,-22} {string.Join(",", said),-18} (recorded {found.WasModel}: {found.Was.Replace("\n", "").Replace(" ", "")})  {w}");
        }
        return 0;
    }
}
