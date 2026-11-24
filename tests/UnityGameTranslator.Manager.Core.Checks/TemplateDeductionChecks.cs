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

        Settling();
    }

    /// <summary>What the Changes window lists before Apply: the lines whose text the player reads changes, and only them; the lines taken out and added, counted.</summary>
    public static void Changes()
    {
        Program.Section("Optimization: what Apply changes, read before it");
        const string mine = """{ "Hello": "Bonjour", "Big Wheel": "Grande roue", "Go": "Partir", "Bye": "Au revoir" }""";
        const string applied = """
            { "_engine_version": 2,
              "Hello": { "v": "Bonjour", "t": "A" },
              "Big Wheel": { "v": "Grande [!g*0]", "t": "A", "links": [ { "to": "Wheel", "by": "A", "was": "roue" } ] },
              "Wheel": { "v": "roue", "t": "A", "term": true },
              "Go": { "v": "Aller", "t": "A" } }
            """;
        var changes = OptimizationChanges.Of(mine, applied);
        Program.Check(changes is not null && changes.Changed.Count == 1 && changes.Changed[0] == new ChangedLine("Go", "Partir", "Aller"),
            "a line whose text changes is listed with its text before and after; a line that only gained a link reads the same and is not", changes is null ? "null" : string.Join(" | ", changes.Changed));
        Program.Check(changes is { TakenOut: 1, Added: 1 }, "a line the applied file no longer holds is counted taken out, one it holds anew counted added", changes is null ? "" : $"{changes.TakenOut} / {changes.Added}");

        // a person's lines first (§18): one brought in line, one taken out that a template now shows their way
        const string theirs = """{ "Go": { "v": "Partir", "t": "A" }, "Hi": { "v": "Hej", "t": "H" }, "Rope": { "v": "Rep", "t": "A" }, "Give (Rope)": { "v": "Lämna (Rep)", "t": "V" } }""";
        const string brought = """{ "_engine_version": 2, "Go": { "v": "Aller", "t": "A" }, "Hi": { "v": "Hallå", "t": "H" }, "Rope": { "v": "Rep", "t": "A" }, "Give ([!T*0])": { "v": "Ge ([!T*0])", "t": "H" } }""";
        var first = OptimizationChanges.Of(theirs, brought);
        Program.Check(first is not null && first.ValidatedChanged == 2 && first.Changed[0].Validated && first.Changed[1].Validated && !first.Changed[2].Validated
                      && first.Changed.Any(c => c.Key == "Give (Rope)" && c.Now == "Ge (Rep)"),
            "a person's lines that change come first: one rewritten, and one taken out with what its template now shows", first is null ? "null" : string.Join(" | ", first.Changed));
    }

    /// <summary>
    /// 5. What the display would SHOW once the covered lines are gone (§16): each case is a way a real file broke the promise « word for word »,
    /// written with invented texts. A line the display would show otherwise stays.
    /// </summary>
    private static void Settling()
    {
        Program.Section("Optimization: a covered line is one the display shows word for word");

        // the text inside the key, letter for letter: « Well, hi! » holds no line « Hi! » for the display, which looks « hi! » up as written
        var letter = TemplateDeduction.Run(new List<KeyValuePair<string, TranslationLine>>
        {
            L("Hi!", "Hej!"), L("Bye!", "Hejdå!"), L("Well, hi!", "Hej!"), L("Well, bye!", "Hejdå!"),
        });
        Program.Check(!letter.Templates.Any(t => t.Covered.Count > 0), "a text of the file found in a key written with another case fills no slot: the display would find no line for it",
            string.Join(" | ", letter.Report));

        // the display takes the most specific template that fits, not the one that deduced the line: « keeper: [!T*0] » (8 fixed characters) answers before
        // « [!T*0] #end » (5), and shows the speaker the line's translation had dropped
        var specific = TemplateDeduction.Run(new List<KeyValuePair<string, TranslationLine>>
        {
            L("Hello.", "Hej."), L("Goodbye.", "Hejdå."), L("Thanks.", "Tack."),
            L("keeper: Hello.", "keeper: Hej."), L("keeper: Goodbye.", "keeper: Hejdå."), L("keeper: Thanks.", "Tack."),
            L("Hello. #end", "Hej. #end"), L("Goodbye. #end", "Hejdå. #end"), L("keeper: Thanks. #end", "Tack. #end"),
        });
        var all = specific.Templates.SelectMany(t => t.Covered).ToList();
        Program.Check(specific.Templates.Any(t => t.Key == "[!T*0] #end") && specific.Templates.Any(t => t.Key == "keeper: [!T*0]"),
            "the two frames are templates", string.Join(" | ", specific.Report));
        Program.Check(!all.Contains("keeper: Thanks. #end") && all.Contains("Hello. #end") && all.Contains("keeper: Hello."),
            "a line one template reproduces but a more specific one would show otherwise stays; the others go", string.Join(" | ", all));

        // the display looks a hole's text up ONE level deep: a covered line whose text is covered in turn by a template is shown; two levels down it is not
        var deep = TemplateDeduction.Run(new List<KeyValuePair<string, TranslationLine>>
        {
            L("Rope", "Rep"), L("Hook", "Krok"),
            L("Note: Rope", "Obs: Rep"), L("Note: Hook", "Obs: Krok"),
            L("Rope (old)", "Rep (gammal)"), L("Hook (old)", "Krok (gammal)"),
            L("Ask: Rope", "Fråga: Rep"), L("Ask: Hook", "Fråga: Krok"),
            L("Note: Rope (old)", "Obs: Rep (gammal)"), L("Ask: Note: Rope (old)", "Fråga: Obs: Rep (gammal)"),
        });
        var deepCovered = deep.Templates.SelectMany(t => t.Covered).ToList();
        Program.Check(deepCovered.Contains("Note: Rope (old)") && deepCovered.Contains("Rope (old)"),
            "a covered line whose text is itself covered goes: the display resolves the text through its template, one level", string.Join(" | ", deepCovered));
        Program.Check(!deepCovered.Contains("Ask: Note: Rope (old)"),
            "a line that would need two levels stays: the display looks no deeper", string.Join(" | ", deep.Report));

        // a key of the file with holes of another shape is a template too, and fits first when it is as specific and written earlier: what it shows is
        // not this replay's to compute, so the line stays
        var other = TemplateDeduction.Run(new List<KeyValuePair<string, TranslationLine>>
        {
            L("Command: [!v*0] failed: [!v*1]", "Kommando: [!v*0] misslyckades: [!v*1]"),
            L("Jump", "Hopp"), L("Run", "Spring"),
            L("Command: Jump failed: [!v*0]", "Kommando: Hopp misslyckades: [!v*0]"), L("Command: Run failed: [!v*0]", "Kommando: Spring misslyckades: [!v*0]"),
        });
        Program.Check(other.Templates.Any(t => t.Key == "Command: [!T*0] failed: [!v*0]") && other.Templates.All(t => t.Covered.Count == 0),
            "a line that a template of another shape of the file fits first stays", string.Join(" | ", other.Report));
    }
}
