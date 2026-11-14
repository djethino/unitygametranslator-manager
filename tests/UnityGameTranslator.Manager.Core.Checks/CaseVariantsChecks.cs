using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>The same text in another case: when it is asked, what it is shown, and when its new answer is refused. Every text here is invented.</summary>
internal static class CaseVariantsChecks
{
    private static (CaseVariantsRepass.Counts Counts, List<(string Key, string Note)> Calls, Dictionary<string, string> Lines) Play(string[] keys, Dictionary<string, string> lines, Func<string, string?> answer, Func<string, bool>? derived = null)
    {
        var calls = new List<(string, string)>();
        var counts = CaseVariantsRepass.Run(keys, derived ?? (_ => false), lines, "French", (k, note) => { calls.Add((k, note)); return answer(k); });
        return (counts, calls, lines);
    }

    public static void Asking()
    {
        Program.Section("Case variants: the same text written in another case");

        // most of the variants agree: the odd one is asked again, shown the others, and kept only in its own case
        var keys = new[] { "GEMS", "Gems", "gems" };
        var played = Play(keys, new() { ["GEMS"] = "PAK", ["Gems"] = "Gemmes", ["gems"] = "gemmes" }, _ => "GEMMES");
        Program.Check(played.Counts == new CaseVariantsRepass.Counts(1, 1) && played.Calls.Count == 1 && played.Calls[0].Key == "GEMS" && played.Lines["GEMS"] == "GEMMES"
                      && played.Calls[0].Note.Contains("\"Gems\" → \"Gemmes\"") && played.Calls[0].Note.Contains("\"gems\" → \"gemmes\"") && played.Calls[0].Note.EndsWith("as French writes it.", StringComparison.Ordinal),
            "the variant the others disagree with is asked again, shown how they are translated, and its answer is kept when it is theirs in its own case", string.Join(" | ", played.Calls.Select(c => c.Note)));

        // an answer in the wrong case, or another translation, is no change
        var wrongCase = Play(keys, new() { ["GEMS"] = "PAK", ["Gems"] = "Gemmes", ["gems"] = "gemmes" }, _ => "Gemmes");
        var wrongWord = Play(keys, new() { ["GEMS"] = "PAK", ["Gems"] = "Gemmes", ["gems"] = "gemmes" }, _ => "BIJOUX");
        var noAnswer = Play(keys, new() { ["GEMS"] = "PAK", ["Gems"] = "Gemmes", ["gems"] = "gemmes" }, _ => null);
        Program.Check(wrongCase.Counts == new CaseVariantsRepass.Counts(1, 0) && wrongCase.Lines["GEMS"] == "PAK" && wrongWord.Lines["GEMS"] == "PAK" && noAnswer.Lines["GEMS"] == "PAK" && noAnswer.Counts.Kept == 0,
            "an answer in another case than its text, another translation, or none leaves the earlier translation", "");

        // no majority, no question
        var split = Play(new[] { "GEMS", "gems" }, new() { ["GEMS"] = "PAK", ["gems"] = "gemmes" }, _ => "GEMMES");
        Program.Check(split.Calls.Count == 0, "two variants that disagree make no majority and nothing is asked", "");

        // a script with no case has no variants; a derived text is not asked
        var none = Play(new[] { "宝石", "宝石 ", "宝石  " }, new() { ["宝石"] = "gemme", ["宝石 "] = "gemme", ["宝石  "] = "pierre" }, _ => "x");
        var derived = Play(keys, new() { ["GEMS"] = "PAK", ["Gems"] = "Gemmes", ["gems"] = "gemmes" }, _ => "GEMMES", k => k == "GEMS");
        Program.Check(none.Calls.Count == 0 && derived.Calls.Count == 0, "a text without case has no variants, and a text derived from another is left to it", "");

        // the game's sentences decide: two of them write « gemmes », so the translation they hold stays and the one nobody writes is asked
        var sentenceKeys = new[] { "GEMS", "Gems", "gems", "Take GEMS", "Sell gems", "Find gems" };
        var voted = Play(sentenceKeys, new() { ["GEMS"] = "PAK", ["Gems"] = "Pak", ["gems"] = "gemmes", ["Take GEMS"] = "Prenez des gemmes", ["Sell gems"] = "Vendez des gemmes", ["Find gems"] = "Trouvez des gemmes" }, _ => "GEMMES");
        Program.Check(voted.Calls.Count == 2 && voted.Lines["GEMS"] == "GEMMES" && voted.Calls[0].Note.Contains("→"),
            "sentences citing the text decide which translation the variants are brought to, even when most variants hold another", string.Join(" | ", voted.Calls.Select(c => c.Key)));

        // a translation the sentences also write is a reading of its own: not asked again
        var kept = Play(new[] { "GEMS", "Gems", "gems", "Take gems" }, new() { ["GEMS"] = "PAK", ["Gems"] = "Gemmes", ["gems"] = "gemmes", ["Take gems"] = "Prenez gemmes ou PAK" }, _ => "GEMMES");
        Program.Check(kept.Calls.Count == 0, "a variant whose translation a sentence writes is a reading of its own and is not asked again", string.Join(" | ", kept.Calls.Select(c => c.Key)));
    }
}
