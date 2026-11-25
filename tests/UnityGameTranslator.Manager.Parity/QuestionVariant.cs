// BANC, not the product: a case of Smart defaults asked N times through the same probe call as the pass (AiServerProbe.AskStructuredAsync, the step's own reasoning
// field and temperature), as it is and with « yes, no or unsure » made « yes or no », each answer judged by the case. --question-variant <source> <target> <case> <url> <model> <n>
using UnityGameTranslator.Manager.Core.Api;
using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.Model;

internal static class QuestionVariant
{
    public static int Run(string[] args)
    {
        var c = SmartActionCases.Build(args[1], args[2]).Single(x => x.Name == args[3]);
        string url = args[4], model = args[5];
        int n = int.Parse(args[6]);
        var probe = new AiServerProbe();
        string? field = SmartEfforts.Field(PassSteps.Of(c.Step)!.Reasons, null);
        foreach (var (label, instruction, schema) in new[]
                 {
                     ("as it is   ", c.Instruction, c.Schema),
                     ("yes or no  ", c.Instruction.Replace("yes, no or unsure", "yes or no"), c.Schema.Replace("\"enum\":[\"yes\",\"no\",\"unsure\"]", "\"enum\":[\"yes\",\"no\"]")),
                 })
        {
            int right = 0;
            var wrongs = new List<string>();
            for (int i = 0; i < n; i++)
            {
                var reply = probe.AskStructuredAsync(url, model, instruction, c.Question, schema, field).GetAwaiter().GetResult();
                string? why = reply.Reply is { } r ? c.Judge(r) : "no answer: " + reply.Failure?.Kind;
                if (why is null) right++; else wrongs.Add(why);
            }
            Console.WriteLine($"{model,-14} {label} {right}/{n} right" + (wrongs.Count > 0 ? "   wrong: " + string.Join(" | ", wrongs.Distinct()) : ""));
        }
        return 0;
    }
}
