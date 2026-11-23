using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.Model;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>
/// What each kind of action asks of a model, in words, with one to three keywords: one word for one thing from a kind to the next, a sentence that names what the question gives and takes, and what
/// Model test says of it counted from its own cases. Nothing here ranks a model.
/// </summary>
internal static class SmartKindWordsChecks
{
    private static readonly string[] Vocabulary =
    {
        "Understanding code", "Recognising a language", "Following instructions", "Reading text as shown", "Copying exactly", "Translation", "Keeping markers", "Judging meaning", "Strict format",
    };

    public static void Words()
    {
        Program.Section("What each kind asks of a model, in words");

        var asked = SmartKinds.All.Where(k => PassSteps.All.Any(s => s.Kind == k.Id)).ToList();
        Program.Check(asked.All(k => k.Asks.Length > 0 && k.Needs.Count is >= 1 and <= 3), "every kind the chain asks says what it asks and has one to three keywords", string.Join(",", asked.Where(k => k.Needs.Count is 0 or > 3).Select(k => k.Id)));
        Program.Check(asked.SelectMany(k => k.Needs).Distinct().All(Vocabulary.Contains), "the keywords come from a closed list: the same fact has the same word from one kind to the next", string.Join(",", asked.SelectMany(k => k.Needs).Distinct().Where(w => !Vocabulary.Contains(w))));
        Program.Check(SmartKinds.Of("routing")!.Needs.Contains("Recognising a language") && SmartKinds.Of("hypotheses")!.Needs.Contains("Recognising a language") && SmartKinds.Of("translation")!.Needs.Contains("Translation") && SmartKinds.Of("glossary")!.Needs.Contains("Translation"),
            "two kinds that ask the same thing carry the same word", "");
        Program.Check(asked.All(k => !k.Asks.Contains("best", StringComparison.Ordinal) && !k.Asks.Contains("large", StringComparison.Ordinal) && !k.Asks.Contains("small", StringComparison.Ordinal)),
            "a sentence describes the task and never a size of model", "");
        var counted = UnityGameTranslator.Manager.Core.Api.SmartActionCases.Build();
        Program.Check(SmartKinds.TestedWords("routing") == $"Tested by Model test ({counted.Count(c => c.Action == "routing")} cases)."
                      && SmartKinds.All.Where(k => PassSteps.All.Any(s => s.Kind == k.Id)).All(k => SmartKinds.TestedWords(k.Id).StartsWith("Tested by Model test (", StringComparison.Ordinal))
                      && SmartKinds.TestedWords("templates") == "Not tested by Model test.",
            "what Model test measures is counted from its own cases, and what it does not is said", SmartKinds.TestedWords("routing"));
    }
}
