using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>A text in capitals asked in small letters: what is one, what is asked, and when its new answer is refused. Every text here is invented.</summary>
internal static class CapitalsChecks
{
    public static void Asking()
    {
        Program.Section("Capitals: a text in capitals asked in small letters");

        Program.Check(CapitalsRepass.AllCapitals("USE KEY") && CapitalsRepass.AllCapitals("<b>WIND-UP</b> KEY [!v*0]") && CapitalsRepass.AllCapitals("ÉTÉ") && !CapitalsRepass.AllCapitals("Use Key") && !CapitalsRepass.AllCapitals("A")
                      && !CapitalsRepass.AllCapitals("WSAD 型") && !CapitalsRepass.AllCapitals("HP: 12 lv"),
            "a text is in capitals when every letter outside its markup is one, two at least; a letter without case, or one small letter, makes it none", "");
        Program.Check(CapitalsRepass.CaseOutsideMarkup("USE <B>KEY</B> [!STR*0] {x}", upper: false) == "use <B>key</B> [!STR*0] {x}" && CapitalsRepass.CaseOutsideMarkup("clé <i>x</i>", upper: true) == "CLÉ <i>X</i>",
            "the case of a text changes outside its tags, slots and holes, which stay as they are", "");

        var smallWords = CapitalsRepass.SmallWords(new[] { "Open the door", "KEY", "USE KEY" });
        Program.Check(smallWords.Contains("open") && !smallWords.Contains("key") && CapitalsRepass.NoSmallUse("KEY", smallWords) && !CapitalsRepass.NoSmallUse("OPEN", smallWords) && !CapitalsRepass.NoSmallUse("USE KEY", smallWords),
            "a text of ONE word is asked in small letters only when the game writes that word in small letters somewhere", string.Join(", ", smallWords));

        var none = new List<string>();
        string? held;
        Program.Check(CapitalsRepass.WhyNot("USE KEY", "UTILISER LA TOUTE", null, none, out held) == "no answer"
                      && CapitalsRepass.WhyNot("OVERWRITE", "OVERWRITE", "ÉCRASER", none, out held) == "kept as written"
                      && CapitalsRepass.WhyNot("STOP!", "ARRÊT !", "ARRÊT", none, out held) == "marks"
                      && CapitalsRepass.WhyNot("SUN      DEC", "SOLEIL      DÉC", "SOLEIL DÉC", none, out held) == "spaces"
                      && CapitalsRepass.WhyNot("USE KEY", "UTILISER LA CLÉ", "utiliser la clé", none, out held) is null,
            "the new answer is refused when it is none, when the earlier one kept the text as written, when it lost the text's marks or its runs of spaces; the same answer is no change", "");

        // the game's sentences that cite the text vote: more for the earlier translation, and it stays
        var citing = Enumerable.Repeat("Appuyez sur TOUCHES pour jouer", 3).Concat(new[] { "Les CLÉS ouvrent" }).ToList();
        string? voted = CapitalsRepass.WhyNot("KEYS", "TOUCHES", "CLÉS", citing, out held);
        Program.Check(voted is not null && voted.StartsWith("sentences (3 hold the earlier one, 1 the new)", StringComparison.Ordinal) && held == "4 sentences cite it: 3 hold the earlier, 1 the new"
                      && CapitalsRepass.WhyNot("KEYS", "TOUCHES", "CLÉS", Array.Empty<string>(), out held) is null && held == "0 sentences cite it: 0 hold the earlier, 0 the new",
            "sentences citing the text decide: more of them write the earlier translation and it stays; with none, the change rests on the small letters alone and is said", voted ?? "");
        var cited = CapitalsRepass.Citing("KEYS", new[] { "KEYS", "Pick the keys up", "Monkeys", "Keys’ owner" }, k => k == "Pick the keys up" ? "Ramassez les clés" : k == "Keys’ owner" ? "Le propriétaire d’une clé" : "x");
        Program.Check(cited.SequenceEqual(new[] { "Ramassez les clés", "Le propriétaire d'une clé" }), "the sentences that cite a text hold it as whole words, in any case, and never the text itself", string.Join(" | ", cited));

        // in the pass: asked in small letters, the tokens protected, the answer back in capitals, decided on every text before any is applied
        var calls = new List<(string Name, string Payload)>();
        var keys = new[] { "USE KEY", "CODE", "SAY #P# NOW", "Ok" };
        var result = MainPass.Run(keys, "French", LineQuestion.Ordered(new[] { "#P#" }), _ => null,
            (line, note) => line switch { "USE KEY" => "UTILISER LA TOUTE", "CODE" => "CODE", "SAY #P# NOW" => "DIS #P# MAINTENANT", _ => "D'accord" }, (term, note) => null,
            (name, payload) => { calls.Add((name, payload)); return name == "small" ? (payload.StartsWith("use key", StringComparison.Ordinal) ? "utiliser la clé" : payload.StartsWith("say", StringComparison.Ordinal) ? "dis [!STR*0] maintenant" : "code") : null; });
        Program.Check(calls.Select(c => c.Payload).SequenceEqual(new[] { "use key", "say [!STR*0] now" + LineQuestion.NoteMark + "In this text, [!STR*0] stands for the game's #P#." }),
            "a text in capitals is asked in small letters with its tokens protected and its note after, and a one-word text the game never writes in small letters is not asked", string.Join(" | ", calls.Select(c => c.Payload.Replace(LineQuestion.NoteMark, '|'))));
        Program.Check(result.Lines["USE KEY"] == "UTILISER LA CLÉ" && result.Lines["SAY #P# NOW"] == "DIS #P# MAINTENANT" && result.Lines["CODE"] == "CODE" && result.CapsAsked == 2 && result.CapsChanged == 1,
            "the answer comes back in capitals with its tokens, replaces the earlier one when taken, and what was not changed stays", $"{result.CapsAsked} asked, {result.CapsChanged} changed");
    }
}
