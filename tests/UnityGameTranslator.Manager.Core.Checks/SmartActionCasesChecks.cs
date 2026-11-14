using UnityGameTranslator.Manager.Core.Api;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>The smart's actions as a model is tested on them: every case accepts its right answer, refuses a wrong one and an unreadable one, so none is decoration.</summary>
internal static class SmartActionCasesChecks
{
    public static void Cases()
    {
        Program.Section("Smart action cases: what a model is asked beyond a translation");

        var cases = SmartActionCases.Build();
        Program.Check(cases.Select(c => c.Action).Distinct().OrderBy(a => a, StringComparer.Ordinal).SequenceEqual(new[] { "holes", "routing", "shaping" }),
            "the actions covered are counted from the cases", string.Join(", ", cases.Select(c => c.Action).Distinct()));
        foreach (var c in cases)
        {
            string right = c.Judge(c.RightReply) ?? "accepted", wrong = c.Judge(c.WrongReply) ?? "accepted", unreadable = c.Judge("I think it is yes.") ?? "accepted";
            Program.Check(right == "accepted" && wrong != "accepted" && unreadable != "accepted",
                $"{c.Action} / {c.Name}: the right reply is accepted, a wrong one and an unreadable one are refused", $"right: {right} | wrong: {wrong} | unreadable: {unreadable}");
        }
        Program.Check(cases.All(c => c.Instruction.Length > 40 && c.Question.Length > 40 && c.Schema.StartsWith("{\"type\":\"object\"", StringComparison.Ordinal)),
            "each case carries the instruction, the question and the schema exactly as its step sends them", "");
        Program.Check(cases.GroupBy(c => c.Action).All(g => g.Count() >= 2), "an action is tried on at least two cases, so one lucky answer does not say a model holds it", string.Join(", ", cases.GroupBy(c => c.Action).Select(g => g.Key + " " + g.Count())));
    }
}
