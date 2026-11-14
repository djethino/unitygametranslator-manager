using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>The final mark: what counts as one, which answers lost theirs, and what the pass keeps. Every text here is invented.</summary>
internal static class FinalMarkChecks
{
    public static void Marking()
    {
        Program.Section("Final mark: a sentence's closing mark lost by an answer");

        string q = "\"";
        Program.Check(FinalMark.EndsMarked("Hello.") && FinalMark.EndsMarked("Où ? ") && FinalMark.EndsMarked("你好。") && FinalMark.EndsMarked("नमस्ते।") && FinalMark.EndsMarked("LONESTAR !")
                      && !FinalMark.EndsMarked("Hello") && !FinalMark.EndsMarked("") && !FinalMark.EndsMarked("12"),
            "a text ends marked when its last sign is a mark of punctuation of another kind than the closing ones — whatever the script, by Unicode's categories", "");
        Program.Check(FinalMark.EndsMarked("He said " + q + "go." + q) && FinalMark.EndsMarked("Il a dit « va. »") && FinalMark.EndsMarked("Meow~!</wave>." + q) && FinalMark.EndsMarked("Hi!<b>") && FinalMark.EndsMarked("Hi! (really)."),
            "what wraps the end — quotes of either language, closing brackets, tags, spaces — is stepped over", "");
        Program.Check(!FinalMark.EndsMarked("Hp {[!v*0]}") && !FinalMark.EndsMarked("of type '") && !FinalMark.EndsMarked("a<b") && !FinalMark.EndsMarked("Open <b>"),
            "a slot's brace, a quote that opens a fragment and a tag that holds nothing are no mark", "");

        var keys = new[] { "Hello!", "Hello", "Keep #P#!", "Same!", "Sign!+", "Where?", "Gone?" };
        var lines = new Dictionary<string, string> { ["Hello!"] = "Bonjour", ["Hello"] = "Bonjour", ["Keep #P#!"] = "Garde #P#", ["Same!"] = "Same!", ["Sign!+"] = "Signe+", ["Where?"] = "Où", ["Gone?"] = "Gone?" };
        var lost = FinalMark.Lost(keys, k => k == "Sign!+", k => lines.GetValueOrDefault(k), k => k == "Keep #P#!");
        Program.Check(lost.SequenceEqual(new[] { "Hello!", "Where?" }),
            "the texts asked again are those that end marked and whose answer does not, in the order of their letters: not a text already answered as itself, not a derived one, not one asked with a note", string.Join(", ", lost));
        Program.Check(FinalMark.Kept("Bonjour !") == "Bonjour !" && FinalMark.Kept(" Bonjour. ") == "Bonjour." && FinalMark.Kept("Bonjour") is null && FinalMark.Kept(null) is null,
            "the new answer is kept when it ends with a mark, trimmed; else the answer stays what it was", "");
        Program.Check(LineQuestion.RepassKey("mark", "Hello!") == (char)2 + "mark" + (char)1 + "Hello!" && LineQuestion.IsRepass(LineQuestion.RepassKey("mark", "a" + (char)1 + "b"), out var name, out var line) && name == "mark" && line == "a" + (char)1 + "b"
                      && !LineQuestion.IsRepass("Hello", out _, out _),
            "a repass's answer is kept under its own key, which no text of a game can be", "");

        // in the pass: the flagged texts are asked once more, and what the pass keeps shows in the lines
        var asked = new List<(string Name, string Line)>();
        var result = MainPass.Run(new[] { "Hello!", "Where?", "Keep #P#!" }, "French", LineQuestion.Ordered(new[] { "#P#" }), _ => null,
            (line, note) => line switch { "Hello!" => "Bonjour", "Where?" => "Où", _ => "Garde #P#" }, (term, note) => null,
            (name, line) => { asked.Add((name, line)); return line == "Hello!" ? "Bonjour !" : "Où"; });
        Program.Check(asked.SequenceEqual(new[] { ("mark", "Hello!"), ("mark", "Where?") }) && result.Lines["Hello!"] == "Bonjour !" && result.Lines["Where?"] == "Où" && result.Lines["Keep #P#!"] == "Garde #P#"
                      && result.MarkAsked == 2 && result.MarkKept == 1,
            "the pass asks the flagged texts once more, keeps the answer that ends marked, leaves the others, and counts both", $"{result.MarkAsked} asked, {result.MarkKept} kept");
        var none = MainPass.Run(new[] { "Hello!" }, "French", Array.Empty<string>(), _ => null, (line, note) => "Bonjour", (term, note) => null);
        Program.Check(none.MarkAsked == 0 && none.Lines["Hello!"] == "Bonjour", "with no door for a repass, none is run", "");
    }
}
