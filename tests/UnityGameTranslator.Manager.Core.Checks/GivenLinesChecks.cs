using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>A translation a person stands behind is never asked again, and is the answer the rest of the pass follows (decided by the user, 2026-11-15). Synthetic texts: never a game's.</summary>
internal static class GivenLinesChecks
{
    public static void NeverAskedAgain()
    {
        Program.Section("A line a person stands behind is never asked again");
        var given = new Dictionary<string, string> { ["Gate."] = "Portail de la personne." };
        var asked = new List<string>();
        string? Ask(string key, string? note) { asked.Add(key); return "Machine: " + key; }
        string? Again(string name, string key) { asked.Add(name + ":" + key); return "Machine again: " + key; }

        var keys = new[] { "Gate.", "Door.", "Window." };
        var result = MainPass.Run(keys, "French", Array.Empty<string>(), _ => null, GivenLines.Line(given, Ask), (term, note) => null, GivenLines.Again(given, Again), "English");
        Program.Check(result.Lines["Gate."] == "Portail de la personne." && result.Lines["Door."] == "Machine: Door.",
            "the person's line is the answer for its text; the others are asked", $"{result.Lines["Gate."]} | {result.Lines["Door."]}");
        Program.Check(!asked.Any(a => a.EndsWith("Gate.", StringComparison.Ordinal)) && asked.Contains("Door.") && asked.Contains("Window."),
            "the model is never reached for it, by the first asking or by a repass", string.Join(", ", asked));

        var all = MainPass.Run(keys, "French", Array.Empty<string>(), _ => null, Ask, (term, note) => null, Again, "English");
        Program.Check(all.Asked == keys.Length && result.Asked == keys.Length, "the pass counts a given text as put to its door (the ledger and the model are what it spares, not the question)", $"{all.Asked}/{result.Asked}");
        Program.Check(GivenLines.Line(null, Ask)("Gate.", null) == "Machine: Gate.", "with nobody's line given a pass is what it always was", "");
    }
}
