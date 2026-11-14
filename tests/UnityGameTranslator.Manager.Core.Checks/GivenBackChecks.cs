using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>A sentence the model gave back as it was: asked once more, told it is a line the player reads. Every text here is invented.</summary>
internal static class GivenBackChecks
{
    public static void Asking()
    {
        Program.Section("Given back as written: a sentence asked once more");

        var calls = new List<(string Key, string? Note)>();
        string? AskLine(string key, string? note)
        {
            calls.Add((key, note));
            if (note == LineQuestion.ReadNote("French")) return key == "Take the key and go on" ? "Prenez la clé et continuez" : key;
            return key switch
            {
                "Take the key and go on" or "Back To The Dawn Of Time Again" or "Open" or "Ok then you can take it" => key,
                _ => "Traduit",
            };
        }

        var keys = new[] { "Take the key and go on", "Open", "Back To The Dawn Of Time Again", "Ok then you can take it", "Another line here" };
        var result = MainPass.Run(keys, "French", Array.Empty<string>(), _ => null, AskLine, (term, note) => null, (name, line) => null, "English", null, "Back To The Dawn Of Time Again");
        var read = calls.Where(c => c.Note == LineQuestion.ReadNote("French")).Select(c => c.Key).ToList();
        Program.Check(read.SequenceEqual(new[] { "Take the key and go on", "Ok then you can take it" }) && result.GivenBackAsked == 2 && result.GivenBackChanged == 1
                      && result.Lines["Take the key and go on"] == "Prenez la clé et continuez" && result.Lines["Ok then you can take it"] == "Ok then you can take it",
            "a sentence given back as written is asked once more with the note that it is a line the player reads; a title, a name or a word is not, nor the game's own name", string.Join(" | ", read));
        Program.Check(result.Lines["Open"] == "Open" && result.Lines["Back To The Dawn Of Time Again"] == "Back To The Dawn Of Time Again" && result.Lines["Another line here"] == "Traduit",
            "what is not asked again keeps its answer, and an answer that is a translation is left alone", "");

        // asked with a note already, a text is not a sentence given back: its note said what it is
        calls.Clear();
        var withNote = MainPass.Run(new[] { "Take the #Key# and go on" }, "French", LineQuestion.Ordered(new[] { "#Key#" }), _ => null, (key, note) => { calls.Add((key, note)); return key; }, (term, note) => null, (name, line) => null, "English", null, null);
        Program.Check(withNote.GivenBackAsked == 0 && calls.Count == 1, "a text asked with a note is not asked again for being given back", calls.Count.ToString());

        // no repass is run when the pass has no way to ask again
        calls.Clear();
        MainPass.Run(keys, "French", Array.Empty<string>(), _ => null, AskLine, (term, note) => null, null, "English", null, "Back To The Dawn Of Time Again");
        Program.Check(calls.All(c => c.Note != LineQuestion.ReadNote("French")), "a pass that cannot ask again leaves the answers as they were given", "");
    }
}
