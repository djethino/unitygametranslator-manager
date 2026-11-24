using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>Templates deduced from the lines of a file (É9, analyse/smart-optimisation-conception.md §10): what is a template, its translation read in the lines, the texts no line held. Invented texts only.</summary>
internal static class TemplateDeductionChecks
{
    private static KeyValuePair<string, TranslationLine> L(string key, string value, string tag = "A") => new(key, new TranslationLine(value, tag));

    public static void Deducing()
    {
        Program.Section("Optimization: templates deduced from the lines");

        var file = new List<KeyValuePair<string, TranslationLine>>
        {
            L("Broom", "Kvast"), L("Hook", "Krok"), L("Ladder", "Stege"),
            L("Give item (<b>Broom</b>)", "Ge föremål (<b>Kvast</b>)"),
            L("Give item (<b>Hook</b>)", "Ge föremål (<b>Krok</b>)", "H"),
            L("Give item (<b>Ladder</b>)", "Lämna (<b>Stege</b>)"),
            L("Give item (<b>Rope</b>)", "Ge föremål (<b>Rep</b>)"),
            L("What do you need?", "Vad behöver du?"), L("What do you mean?", "Vad menar du?"),
            L("Hook!", "Krok!"), L("Broom!", "Kvast!"),
        };
        var result = TemplateDeduction.Run(file);
        var give = result.Templates.SingleOrDefault(t => t.Key == "Give item (<b>[!T*0]</b>)");
        Program.Check(give is not null && give.Value == "Ge föremål (<b>[!T*0]</b>)",
            "two lines that differ only by a text of the file are one template, its translation read in their lines with the text's translation as the slot", give?.Value ?? string.Join(" | ", result.Report));
        Program.Check(give is not null && give.Covered.SequenceEqual(new[] { "Give item (<b>Broom</b>)", "Give item (<b>Hook</b>)", "Give item (<b>Rope</b>)" }),
            "it covers the lines it reproduces word for word, a person's included (the cleanup decides what it may do with each)", give is null ? "" : string.Join(" | ", give.Covered));
        Program.Check(give is not null && give.Disagree.SequenceEqual(new[] { "Give item (<b>Ladder</b>)" }),
            "a line of the same frame whose translation says something else disagrees and stays as it is", give is null ? "" : string.Join(" | ", give.Disagree));
        Program.Check(result.NewLines.SequenceEqual(new[] { new KeyValuePair<string, string>("Rope", "Rep") }) && give?.Fillers["Give item (<b>Rope</b>)"] == "Rope",
            "a line that fits the frame with a text no line holds gives that text's translation, read in its own sentence by the template — never asked", string.Join(" | ", result.NewLines));
        Program.Check(!result.Templates.Any(t => t.Key.StartsWith("What do you", StringComparison.Ordinal)),
            "two sentences that differ by a word no line holds are no template: nothing fills the slot from the file", string.Join(" | ", result.Templates.Select(t => t.Key)));
        Program.Check(!result.Templates.Any(t => t.Key == "[!T*0]!"),
            "a frame of signs alone is no sentence", string.Join(" | ", result.Templates.Select(t => t.Key)));

        // a translation at least two lines agree on: one witness is none
        var tie = TemplateDeduction.Run(new List<KeyValuePair<string, TranslationLine>>
        {
            L("Hook", "Krok"), L("Broom", "Kvast"),
            L("Take the Hook", "Ta kroken"), L("Take the Broom", "Ta Kvast"),
            L("Use the Hook", "Använd Krok"), L("Use the Broom", "Använd Kvast"),
        });
        Program.Check(tie.Templates.Any(t => t.Key == "Use the [!T*0]") && !tie.Templates.Any(t => t.Key == "Take the [!T*0]"),
            "a frame only one line of which writes the text's translation as written is refused; one whose two lines agree is a template",
            string.Join(" | ", tie.Report));

        // the case of the text: written otherwise in the sentence, it is no witness (the template would show it as its line writes it)
        var cased = TemplateDeduction.Run(new List<KeyValuePair<string, TranslationLine>>
        {
            L("Hook", "Krok"), L("Broom", "Kvast"),
            L("Get the Hook", "Ta en krok"), L("Get the Broom", "Ta en kvast"),
        });
        Program.Check(cased.Templates.Count == 0, "a text whose translation the sentence writes with another first letter is no witness: the template would show « Krok » where the line says « krok »",
            string.Join(" | ", cased.Report));
    }
}
