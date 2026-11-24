using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.Model;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>
/// What a pass can take up of the answers kept, seen from the models chosen NOW: the word on the button (Start or Continue) and the line under it follow the models, not the mere presence of
/// answers. Every text here is invented.
/// </summary>
internal static class SmartReuseChecks
{
    private static readonly PassContext Context = new("A Game", "English", "French");

    private static Func<string, SmartChoice> Choosing(string model, string? effort = null) =>
        _ => new SmartChoice(new SmartKindChoice { Model = model, Effort = effort }, SmartChoiceSource.AllActions);

    public static void ForTheModelsChosenNow()
    {
        Program.Section("Kept answers, seen from the models chosen now");

        string folder = Path.Combine(Path.GetTempPath(), "ugt-check-reuse-" + Guid.NewGuid().ToString("N"));
        try
        {
            var ledger = new QuestionLedger(folder);
            string rule = PassSteps.RuleOf(PassSteps.Of("routing")!, Context), holesRule = PassSteps.RuleOf(PassSteps.Of("holes")!, Context);
            ledger.Append(new LedgerEntry("routing", 1, "old-model", "recommended", rule, "q1", "a"));
            ledger.Append(new LedgerEntry("routing", 1, "old-model", "recommended", rule, "q2", "a"));
            ledger.Append(new LedgerEntry("routing", 2, "old-model", "recommended", rule, "q2", "a"));
            ledger.Append(new LedgerEntry("holes", 1, "old-model", "recommended", holesRule, "q3", "a"));
            ledger.Append(new LedgerEntry("holes", 1, "new-model", "recommended", holesRule, "q4", "a"));

            var same = SmartGameState.ReuseFor(folder, SmartOperations.Extraction, Context, Choosing("old-model"));
            Program.Check(same.Usable == 3 && same.Other == 1, "the answers of the models chosen now are usable, counted by question (a question asked twice counts once)", $"{same.Usable} usable, {same.Other} other");
            var changed = SmartGameState.ReuseFor(folder, SmartOperations.Extraction, Context, Choosing("another-model"));
            Program.Check(changed.Usable == 0 && changed.Other == 4, "after a change of model, none of what is kept is for the models now chosen", $"{changed.Usable} usable, {changed.Other} other");
            Program.Check(SmartGameState.ReuseFor(folder, SmartOperations.Extraction, Context, Choosing("old-model", "low")).Usable == 0, "another level of reasoning is another question: nothing is usable", "");
            Program.Check(SmartGameState.ReuseFor(folder, SmartOperations.Extraction, Context with { TargetLanguage = "German" }, Choosing("old-model")).Usable == 1, "another instruction is another question: the language to translate into changes the routing's, not the placeholders'", "");
            var some = SmartGameState.ReuseFor(folder, SmartOperations.Extraction, Context, kind => kind == "holes" ? new SmartChoice(new SmartKindChoice { Model = "new-model" }, SmartChoiceSource.AllActions) : new SmartChoice(new SmartKindChoice { Model = "old-model" }, SmartChoiceSource.AllActions));
            Program.Check(some.Usable == 3 && some.Other == 1, "the kinds are told apart: one kind changed, the others still use what they kept", $"{some.Usable} usable, {some.Other} other");
            var unset = SmartGameState.ReuseFor(folder, SmartOperations.Extraction, Context, _ => new SmartChoice(null, SmartChoiceSource.NotSet));
            Program.Check(unset.Usable == 0 && unset.Other == 4, "a kind with no model chosen uses nothing", $"{unset.Usable} usable, {unset.Other} other");

            Program.Check(same.Line == "3 answers kept for these models can be reused. Other models: 1 kept, not used.", "the line under the button says how many can be reused, and how many of other models stay kept unused", same.Line);
            Program.Check(changed.Line == "No kept answer is for these models: every question is asked again. Other models: 4 kept, not used.", "…and, when none can, says every question is asked again", changed.Line);
            Program.Check(new SmartReuse(5, 0).Line == "5 answers kept for these models can be reused.", "…with nothing about other models when there are none", new SmartReuse(5, 0).Line);
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }
}
