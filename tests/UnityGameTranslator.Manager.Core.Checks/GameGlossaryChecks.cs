using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>The game's terms found in invented texts: the word that ends several names, what is written between delimiters, what is not a term.</summary>
internal static class GameGlossaryChecks
{
    public static void Terms()
    {
        Program.Section("Glossary: the terms a game writes the same way everywhere");

        var keys = new[]
        {
            "Basic Core", "Copy Core", "Sync Core", "Basic Core+",                       // a word ending three names; the signed one is no name of its own
            "Use *overclock* and *overclock* now", "Pick *Overclock*", "Fast Overclock",    // written between the game's delimiters, two spellings; a name ending with one
            "Left Pad", "Right Pad",                                                     // a word ending two names the glossary holds no word for
            "Only One", "Start the next game now Please", "Open the next door now Please", "A PAIR OF", "Tool <b>Core</b>", "Fire bolt", "Ice bolt",   // one name; two sentences; all capitals; a tag; names ending in lower case
        };
        var kept = new Dictionary<string, string>(StringComparer.Ordinal) { ["core"] = "Cœur", ["overclock"] = "Surcadence", ["gone"] = "x" };
        var read = GameGlossary.Of(keys, kept, TestSyntax.Star);

        Program.Check(read.Terms.Select(t => t.Key).SequenceEqual(new[] { "Core", "overclock" }), "the word that ends several names and the word between delimiters are terms, each under its most written spelling",
            string.Join(" | ", read.Terms.Select(t => $"{t.Key}:{t.Kind}:{t.Uses}")));
        Program.Check(read.Terms[0].Kind == TermKind.WordOfNames && read.Terms[0].Uses == 3 && read.Terms[0].Word == "Cœur", "a name with signs after it is the same name: it does not count twice", read.Terms[0].Uses.ToString());
        Program.Check(read.Terms[1].Kind == TermKind.BetweenDelimiters && read.Terms[1].Uses == 2, "a term written two ways is one: the most written spelling", read.Terms[1].Uses.ToString());
        Program.Check(read.NotKept.SequenceEqual(new[] { "pad" }), "a term the kept glossary holds no word for is said, never given one", string.Join(", ", read.NotKept));
        Program.Check(read.NotWritten.SequenceEqual(new[] { "gone" }), "and a word of the glossary this extraction no longer writes has no key, and is said", string.Join(", ", read.NotWritten));
        Program.Check(!read.Terms.Any(t => t.Key is "One" or "Now" or "PAIR" or "OF" or "Please"), "a single name, a sentence, a text in capitals are no term", string.Join(" | ", read.Terms.Select(t => t.Key)));
    }
}
