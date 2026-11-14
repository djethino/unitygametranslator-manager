using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>The terms a pass asks once, and how it asks: which they are, the two notes, the word taken from an answer. Every text here is invented.</summary>
internal static class GlossaryQuestionsChecks
{
    public static void Asking()
    {
        Program.Section("Glossary questions: the terms asked once, with their texts");

        var keys = new[]
        {
            "Pick an *Overclock* now", "*Overclock*", "The *overclock* unit is hot", "Level [!v*0] *Overclock* kit",   // a term between delimiters, written two ways
            "Basic Core", "Copy Core", "Sync Core", "Sync Core+", "Duplicate Core", "Plain Word", "Lone Gem",         // the word of names
            "A PAIR OF Cores", "Open the door and walk through it now",                                              // a capitals text and a sentence: no name
        };
        var holders = GlossaryQuestions.Holders(keys, TestSyntax.Star);

        Program.Check(holders.Select(h => h.Id).SequenceEqual(new[] { "core", "overclock" }) && holders[0].Kind == TermKind.WordOfNames && holders[1].Kind == TermKind.BetweenDelimiters,
            "the terms are asked in the order of their lower-case form: a term between the game's delimiters, and the word that ends several names", string.Join(", ", holders.Select(h => h.Id)));
        Program.Check(holders[1].Term == "Overclock" && holders[1].Texts.Count == 4 && GlossaryQuestions.Question(holders[1]) == "*Overclock*",
            "a term is one whatever its capitals, asked under its most written spelling, between the game's delimiters", holders[1].Term);
        Program.Check(holders[0].Texts.OrderBy(t => t, StringComparer.Ordinal).SequenceEqual(new[] { "Basic Core", "Copy Core", "Duplicate Core", "Sync Core" }),
            "a name followed by signs is no name of its own and gives no word; a sentence and a text in capitals are no names", string.Join(" | ", holders[0].Texts));

        string names = GlossaryQuestions.Note(holders[0], "French", k => k == "Basic Core" ? "Cœur de base" : k == "Copy Core" ? "Copy Core" : null, TestSyntax.Star);
        Program.Check(names == "*Core* is a word of the game's names, the same thing in each of them: «Copy Core», «Sync Core», «Basic Core» → «Cœur de base», «Duplicate Core». Give its translation into French, the one these names use most, between the same asterisks.",
            "the word of names is asked with the names it ends, the shortest first (then by their letters), each shown with its earlier translation only when it differs from it", names);
        string term = GlossaryQuestions.Note(holders[1], "French", _ => null, TestSyntax.Star);
        Program.Check(term == "*Overclock* is a term of the game, the same thing everywhere it is written, used in texts such as «Pick an *Overclock* now», «The *overclock* unit is hot», «Level 3 *Overclock* kit». Give its translation into French, the one used everywhere in the game, between the same asterisks.",
            "a term is asked with up to three of the texts that use it, the number slots read as 3, and never with itself alone", term);

        Program.Check(GlossaryQuestions.WordOf("*Surcadence*") == "Surcadence" && GlossaryQuestions.WordOf("  Cœur  ") == "Cœur" && GlossaryQuestions.WordOf("a *Cœur* b") == "Cœur" && GlossaryQuestions.WordOf("") is null && GlossaryQuestions.WordOf(null) is null && GlossaryQuestions.WordOf(" ** ") is null,
            "the word is the first term between asterisks the answer holds, else the answer bare of them; an empty one is none", "");
        string? asked = null;
        string? word = GlossaryQuestions.Ask(holders[1], "French", _ => null, (question, note) => { asked = question; return "*Surcadence*"; }, TestSyntax.Star);
        Program.Check(word == "Surcadence" && asked == "*Overclock*", "asking gives the model the term alone and its note, and returns the word taken from the answer", asked ?? "");
    }
}
