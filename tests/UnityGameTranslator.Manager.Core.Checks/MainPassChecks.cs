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
        var earlier = new Dictionary<string, string> { ["Basic Core"] = "Cœur de base", ["Copy Core"] = "Cœur copie" };

        var result = MainPass.Run(keys, "French", tokens, k => earlier.GetValueOrDefault(k),
            (line, note) => { lineCalls.Add((line, note)); return line == "Never answered" ? null : "T:" + line; },
            (term, note) => { termCalls.Add(term); return term == "*Overclock*" ? "*Surcadence*" : "*Cœur*"; });

        Program.Check(termCalls.SequenceEqual(new[] { "*Core*", "*Overclock*" }), "the terms are asked first, once each, in the order of their lower-case form, each as the term alone", string.Join(", ", termCalls));
        Program.Check(result.Glossary.Count == 2 && result.Glossary["overclock"] == "Surcadence" && result.Glossary["core"] == "Cœur" && result.NameWordsDropped == 0,
            "a term between delimiters is kept; the word of names is kept when most of the names an earlier pass answered already hold it", string.Join(", ", result.Glossary));
        Program.Check(result.Lines["*Overclock*"] == "*Surcadence*" && lineCalls.All(c => c.Line != "*Overclock*") && result.TermAlone == 1, "a term alone is the glossary's word between its asterisks: nobody is asked", "");

        var withTerm = lineCalls.Single(c => c.Line == "Pick *Overclock* now");
        Program.Check(withTerm.Note is not null && withTerm.Note.StartsWith("The game names its terms the same way everywhere: *Overclock* is *Surcadence*.", StringComparison.Ordinal) && withTerm.Note.Contains("as French grammar requires."),
            "a text that holds a term is asked with the glossary's word for it", withTerm.Note ?? "");
        Program.Check(lineCalls.Single(c => c.Line == "Say hi to #P#").Note == "In this text, [!STR*0] stands for the game's #P#." && lineCalls.Single(c => c.Line == "Basic Core").Note is null,
            "a text that holds a token is asked with what the slot stands for; a plain text with no note", "");

        Program.Check(lineCalls.All(c => c.Line != "Hp [!v*0]") && result.Lines["Hp [!v*0]"] == "T:Hp {[!v*0]}".Replace("{[!v*0]}", "[!v*0]") && result.Lines["Basic Core+"] == "T:Basic Core+" && result.Derived == 2,
            "a text derived from another is not asked: its translation follows its source's", $"{result.Derived} derived");
        Program.Check(result.Unanswered.SequenceEqual(new[] { "Never answered" }) && !result.Lines.ContainsKey("Never answered") && result.Asked == 6,
            "a text nobody could translate is said, never invented", string.Join(", ", result.Unanswered));

        // a word of names no earlier answer holds is dropped, and said
        var firstPass = MainPass.Run(keys, "French", tokens, _ => null, (line, note) => "T:" + line, (term, note) => term == "*Overclock*" ? "*Surcadence*" : "*Cœur*");
        Program.Check(firstPass.Glossary.Count == 1 && firstPass.Glossary.ContainsKey("overclock") && firstPass.NameWordsDropped == 1,
            "on a first pass the word of names is asked and dropped: no earlier answer shows that most of its names hold it", firstPass.NameWordsDropped.ToString());
        Program.Check(TextHolds.Holds("Cœurs de reproduction", "Cœur de reproduction") && TextHolds.Holds("puis se détruit", "Détruire") && !TextHolds.Holds("Bleu", "Blanc") && !TextHolds.Holds("", "x"),
            "a translation holds a word whatever its inflection, a longer verb ending included, a shorter word stays whole", "");
    }
}
