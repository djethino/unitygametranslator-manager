using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>An answer still in the source language: read from the file's own words, asked again, and left without a line when it stays. Every text here is invented.</summary>
internal static class SourceLeftChecks
{
    private static List<(string Key, string Line)> Corpus() =>
        Enumerable.Range(0, 40).SelectMany(i => new[] { ($"open the door now {i}", $"ouvrez la porte maintenant {i}"), ($"take the key now {i}", $"prenez la clé maintenant {i}") }).ToList();

    public static void Reading()
    {
        Program.Section("Source left: an answer that stayed in the game's language");

        var side = new SourceSideWords(Corpus());
        Program.Check(side.StillSource("please open the door", "open the door") && !side.StillSource("ouvrez la porte", "open the door") && !side.StillSource("Ouvrez", "open the door"),
            "an answer whose words are mostly words the SOURCE side writes and the target side almost never is still in the source language; one with one word, or in the target's, is not", "");
        Program.Check(!side.StillSource("open ou la porte now", "open the door now"), "one word of the target among source words keeps an answer that is half and half", "");
        Program.Check(SourceSideWords.Rewords("open the door", "open the big door") && !SourceSideWords.Rewords("TRANSLATE THE FOLLOWING PHRASES", "Please provide the phrases you would like translated.") && !SourceSideWords.Rewords("", ""),
            "an answer rewords its line when the two share at least four tenths of their words (Dice); an assistant's reply beside the line does not", "");
        Program.Check(SourceSideWords.Third("NOTE", "an \"old\" answer", "English", "French") == "NOTE An earlier answer, \"an \\\"old\\\" answer\", was still written in English, not in French.",
            "the third question says the earlier answer, quoted, and that it stayed in the game's language", "");

        // in the pass: asked again under the note of a line the player reads; a third time only when the answer reworded; no line when it stays
        var keys = Corpus().Select(p => p.Key).Concat(new[] { "open the key", "take the door", "open the lock" }).ToList();
        var answers = Corpus().ToDictionary(p => p.Key, p => p.Line);
        answers["open the key"] = "please open the key";
        answers["take the door"] = "please take the door";
        answers["open the lock"] = "take the door key now";
        var asked = new List<(string Line, string? Note)>();
        var result = MainPass.Run(keys, "French", Array.Empty<string>(), _ => null,
            (line, note) =>
            {
                asked.Add((line, note));
                if (note is null) return answers[line];
                return line switch { "open the key" => "ouvrez la clé", "take the door" => "please take the door", _ => "take the door key now" };
            },
            (term, note) => null, (name, line) => null, "English");

        Program.Check(result.Lines["open the key"] == "ouvrez la clé" && asked.Count(a => a.Line == "open the key" && a.Note == LineQuestion.ReadNote("French")) == 1 && asked.Count(a => a.Line == "open the key") == 2,
            "an answer still in the source language is asked again, told it is a line the player reads, and the new answer replaces it when it is in the target", string.Join(" | ", asked.Where(a => a.Line == "open the key").Select(a => a.Note ?? "-")));
        var third = asked.Where(a => a.Line == "take the door").ToList();
        Program.Check(third.Count == 3 && third[2].Note!.Contains("An earlier answer, \"please take the door\", was still written in English, not in French.", StringComparison.Ordinal) && !result.Lines.ContainsKey("take the door") && result.SourceLeftWithoutLine >= 1,
            "an answer that reworded its line and stays in the source language is asked a third time with its earlier answer said, and gives no line when it stays", string.Join(" | ", third.Select(a => a.Note ?? "-")));
        Program.Check(asked.Count(a => a.Line == "open the lock") == 2 && !result.Lines.ContainsKey("open the lock"),
            "an answer that does not reword its line is not asked a third time", "");
        Program.Check(Corpus().All(p => result.Lines[p.Key] == p.Line) && asked.Count(a => Corpus().Any(p => p.Key == a.Line)) == Corpus().Count,
            "a text answered in the target language is not asked again", "");
    }
}
