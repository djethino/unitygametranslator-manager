using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.GameFiles;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>
/// The key of a text in a game and the extraction written from the units, from invented texts: what the game's tokens, formats
/// and markup change to the socle's shape, and which keys are written for one text. The proof on real games is the prototype's own
/// writing of the same files, from the same units.
/// </summary>
internal static class GameExtractionChecks
{
    private static GameUnit Unit(string id, params string[] texts) => new() { Id = id, Texts = texts.ToList(), Last = texts.Select(_ => "").ToList(), Path = texts.Select(_ => "f").ToList(), Asset = texts.Select(_ => -1).ToList() };

    private static GameKeys Of(string[]? tokens = null, (string, string)[]? markup = null, string[]? formats = null) =>
        new(tokens ?? Array.Empty<string>(), markup ?? Array.Empty<(string, string)>(), formats ?? Array.Empty<string>());

    public static void Keys()
    {
        Program.Section("Keys: the socle's shape with what this game's code adds");

        var plain = Of();
        Program.Check(plain.Key("Lv 5 of 10") == "Lv [!v*0] of [!v*1]" && plain.Key("  hi \r\n") == "hi", "numbers are lifted into slots, line ends made LF, the key trimmed", plain.Key("Lv 5 of 10"));

        var token = Of(tokens: new[] { "{x1}" });
        Program.Check(token.Key("pay {x1} 5") == "pay {x1} [!v*0]" && plain.Key("pay {x1} 5") == "pay {x[!v*0]} [!v*1]",
            "a token of the game stays whole in a key: its digit is no number", token.Key("pay {x1} 5"));

        var format = Of(formats: new[] { "Cycle {0}", "-{0} HP" });
        Program.Check(format.Key("Cycle {0}") == "Cycle [!v*0]" && format.KeyAsWritten("Cycle {0}") == "Cycle {[!v*0]}" && format.Key("Add {5} Max") == "Add {[!v*0]} Max",
            "a hole of a format the code passes to String.Format is a number slot; the same text elsewhere keeps its braces", format.Key("Cycle {0}") + " | " + format.Key("Add {5} Max"));
        Program.Check(format.Key("-{0} HP") == "[!v*0] HP", "a sign before a hole goes with its number", format.Key("-{0} HP"));

        var half = Of(markup: new[] { ("<term>", "<b>") });
        var whole = Of(markup: new[] { ("<term>", "<b>"), ("</term>", "</b>") });
        Program.Check(whole.Key("<term>x</term>") == "<b>x</b>", "the game's own markup is the engine's in a key", whole.Key("<term>x</term>"));
        Program.Check(half.Key("<term>x</term>") == "<term>x</term>", "…but a tag replaced by half leaves the text as the data holds it", half.Key("<term>x</term>"));
    }

    public static void Writing()
    {
        Program.Section("Extraction: the keys written for the texts a game shows");

        var facts = new CodeFacts();
        facts.Calls.Add(new CodeCall("System.String::Format", "G::Show", new List<string> { "literal " + JsonText.Quote("Hits {0}"), "int 3" }, new List<int> { -1, -1 }));
        facts.Calls.Add(new CodeCall("System.String::Format", "G::Hide", new List<string> { "literal " + JsonText.Quote("Never shown {0}"), "int 3" }, new List<int> { -1, -1 }));
        var keys = GameKeys.Of(facts, Array.Empty<string>(), Array.Empty<(string, string)>());
        var shown = new[] { Unit("field:A:name", "Hits {0}", "Cycle {5}", "Hits {0}"), Unit("field:B:name", "Lv 2") };
        var read = GameExtraction.Build(shown, shown, shown, facts, keys, null, new Dictionary<string, List<string>>());

        Program.Check(read.Keys.SequenceEqual(new[] { "Cycle [!v*0]", "Cycle {[!v*0]}", "Hits [!v*0]", "Hits {[!v*0]}", "Lv [!v*0]" }.OrderBy(k => k, StringComparer.Ordinal)),
            "a text is keyed once whatever its numbers; a braced slot is also keyed unbraced; a format string is also keyed as written, ordered by characters", string.Join(" | ", read.Keys));
        Program.Check(!read.Keys.Any(k => k.StartsWith("Never", StringComparison.Ordinal)), "a format string no text shows is no key", string.Join(" | ", read.Keys));
        Program.Check(read.WrittenAsFormat == 1, "and the formats written as they are in the code are counted", read.WrittenAsFormat.ToString());
        Program.Check(read.Units.Count == 2 && read.Units[0].Key == "field:A:name" && read.Units[0].Value.SequenceEqual(new[] { "Cycle {[!v*0]}", "Hits [!v*0]" }.OrderBy(k => k, StringComparer.Ordinal)),
            "each unit says the keys of its texts, once each, in the order of its first text", string.Join(" | ", read.Units.Select(u => u.Key + "=" + string.Join(",", u.Value))));
        Program.Check(read.Panels.Count == 0 && read.Notes.Contains("the game has no scene tree: no panels"), "a game with no scene tree has no panels, and says so", string.Join("; ", read.Notes));
    }
}
