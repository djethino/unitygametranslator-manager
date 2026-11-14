using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>The main pass of the cold translation: the terms first, each text with its notes, the derived ones following. Every text here is invented.</summary>
internal static class MainPassChecks
{
    public static void Running()
    {
        Program.Section("Main pass: the terms, each text with its notes, the derived texts after");

        var keys = new[]
        {
            "Say hi to #P#", "Pick *Overclock* now", "*Overclock*", "Hp [!v*0]", "Hp {[!v*0]}", "Basic Core", "Copy Core", "Basic Core+", "Never answered",
        };
        var tokens = LineQuestion.Ordered(new[] { "#P#" });
        var lineCalls = new List<(string Line, string? Note)>();
        var termCalls = new List<string>();
        var termNotes = new List<string>();
        // the names are translated in the pass itself, with the word the names share
        string Said(string line) => line switch { "Basic Core" => "Cœur de base", "Copy Core" => "Cœur copie", "Never answered" => null!, _ => "T:" + line };

        var result = MainPass.Run(keys, "French", tokens, _ => null,
            (line, note) => { lineCalls.Add((line, note)); return Said(line); },
            (term, note) => { termCalls.Add(term); termNotes.Add(note ?? ""); return term == "*Overclock*" ? "*Surcadence*" : "*Cœur*"; }, termSyntax: TestSyntax.Star);

        Program.Check(termCalls.SequenceEqual(new[] { "*Overclock*", "*Core*" }), "a term the game writes between its delimiters is asked before the texts, the word of names after them, each once and as the term alone", string.Join(", ", termCalls));
        Program.Check(termNotes[1].Contains("«Basic Core» → «Cœur de base»") && !termNotes[0].Contains("→"),
            "the word of names is asked shown what its names were just given in this very pass", termNotes[1]);
        Program.Check(result.Glossary.Count == 2 && result.Glossary["overclock"] == "Surcadence" && result.Glossary["core"] == "Cœur" && result.NameWordsDropped == 0,
            "a term between delimiters is kept; the word of names is kept when most of the names, as this pass answered them, hold it: one Start goes to the end", string.Join(", ", result.Glossary));
        Program.Check(result.Lines["*Overclock*"] == "*Surcadence*" && lineCalls.All(c => c.Line != "*Overclock*") && result.TermAlone == 1, "a term alone is the glossary's word between its asterisks: nobody is asked", "");

        var withTerm = lineCalls.Single(c => c.Line == "Pick *Overclock* now");
        Program.Check(withTerm.Note is not null && withTerm.Note.StartsWith("The game names its terms the same way everywhere: *Overclock* is *Surcadence*.", StringComparison.Ordinal) && withTerm.Note.Contains("as French grammar requires."),
            "a text that holds a term is asked with the glossary's word for it", withTerm.Note ?? "");
        Program.Check(lineCalls.Single(c => c.Line == "Say hi to #P#").Note == "In this text, [!STR*0] stands for the game's #P#." && lineCalls.Single(c => c.Line == "Basic Core").Note is null,
            "a text that holds a token is asked with what the slot stands for; a plain text with no note", "");

        Program.Check(lineCalls.All(c => c.Line != "Hp [!v*0]") && result.Lines["Hp [!v*0]"] == "T:Hp {[!v*0]}".Replace("{[!v*0]}", "[!v*0]") && result.Lines["Basic Core+"] == "Cœur de base+" && result.Derived == 2,
            "a text derived from another is not asked: its translation follows its source's", $"{result.Derived} derived");
        Program.Check(result.Unanswered.SequenceEqual(new[] { "Never answered" }) && !result.Lines.ContainsKey("Never answered") && result.Asked == 6,
            "a text nobody could translate is said, never invented", string.Join(", ", result.Unanswered));

        // a word of names that most of its names do not hold is dropped, and said
        var notHeld = MainPass.Run(keys, "French", tokens, _ => null, (line, note) => "T:" + line, (term, note) => term == "*Overclock*" ? "*Surcadence*" : "*Cœur*", termSyntax: TestSyntax.Star);
        Program.Check(notHeld.Glossary.Count == 1 && notHeld.Glossary.ContainsKey("overclock") && notHeld.NameWordsDropped == 1,
            "a word of names that most of its names do not hold is asked and dropped", notHeld.NameWordsDropped.ToString());
        // …or held by an earlier pass's answers, when this pass has none of its own for a name
        var fromEarlier = MainPass.Run(new[] { "Basic Core", "Copy Core" }, "French", tokens, k => k == "Basic Core" ? "Cœur de base" : "Cœur copie", (line, note) => null, (term, note) => "*Cœur*");
        Program.Check(fromEarlier.Glossary.ContainsKey("core") && fromEarlier.Unanswered.Count == 2, "a name this pass could not translate is judged on what an earlier pass answered for it", string.Join(", ", fromEarlier.Glossary));
        Program.Check(TextHolds.Holds("Cœurs de reproduction", "Cœur de reproduction") && TextHolds.Holds("puis se détruit", "Détruire") && !TextHolds.Holds("Bleu", "Blanc") && !TextHolds.Holds("", "x"),
            "a translation holds a word whatever its inflection, a longer verb ending included, a shorter word stays whole", "");
    }
}
