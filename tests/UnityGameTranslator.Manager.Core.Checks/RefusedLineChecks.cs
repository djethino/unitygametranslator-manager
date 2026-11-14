using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.Extraction.Questions;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>The three repairs of a line the socle refused: names between brackets, a text in a column, a text of paragraphs. A stand-in server refuses as the prototype saw models do; every text here is invented.</summary>
internal static class RefusedLineChecks
{
    private static ModelJob Job() => new()
    {
        Instructions = (markers, type) => "Translate to French.",
        Temperature = 0,
        RepairTemperature = 0.3,
        Attempts = 2,
    };

    private static readonly string[] NoTokens = Array.Empty<string>();

    public static void Repairing()
    {
        Program.Section("Refused lines: names between brackets, a text in a column, a text of paragraphs");

        // — names between brackets: the model drops the brackets of the whole line, but keeps a slot
        var sent = new List<string>();
        string? Bracketing(IReadOnlyList<ChatMessage> m, double t, int max, int? seed)
        {
            string user = m[1].Content;
            sent.Add(user);
            return user switch
            {
                "Pick [One Hit Wonder] x [!v*0]" => "Choisis Un succès x [!v*0]",
                "Pick [!STR*0] x [!v*0]" => "Choisis [!STR*0] x [!v*0]",
                "One Hit Wonder" => "Succès éphémère",
                _ => null,
            };
        }

        var plain = LineAsker.Ask("Pick [One Hit Wonder] x [!v*0]", null, NoTokens, Job(), Bracketing);
        Program.Check(plain.Text is null && plain.Outcome == LineOutcome.Refused, "the stand-in refuses a line whose brackets the model drops (the case to repair)", $"{plain.Outcome} {plain.Text}");
        sent.Clear();
        var repaired = LineAsker.Ask("Pick [One Hit Wonder] x [!v*0]", null, NoTokens, Job(), Bracketing, new LineRepairs(_ => null, _ => null));
        Program.Check(repaired.Text == "Choisis [Succès éphémère] x [!v*0]" && repaired.Outcome == LineOutcome.Refused && sent.Contains("Pick [!STR*0] x [!v*0]") && sent.Contains("One Hit Wonder"),
            "the name becomes a slot, is translated alone and put back between its brackets", repaired.Text ?? "(none)");
        sent.Clear();
        var known = LineAsker.Ask("Pick [One Hit Wonder] x [!v*0]", null, NoTokens, Job(), Bracketing, new LineRepairs(n => n == "One Hit Wonder" ? "Coup unique" : null, _ => null));
        Program.Check(known.Text == "Choisis [Coup unique] x [!v*0]" && !sent.Contains("One Hit Wonder"), "a name the game already translated is taken from that answer, not asked", known.Text ?? "(none)");
        var slotted = RefusedLine.Slot("[!STR*0] and [Hello World] and [!v*1] and [12]");
        Program.Check(slotted is { } s && s.Slotted == "[!STR*0] and [!STR*1] and [!v*1] and [12]" && s.Names.SequenceEqual(new[] { "Hello World" }) && s.FirstSlot == 1 && RefusedLine.Slot("[!v*0] only") is null,
            "a bracketed name with a letter becomes the next slot; a slot, a number's brackets or a bracket with no letter is none", slotted?.Slotted ?? "(none)");

        var braced = RefusedLine.Slot("Pick {Hard} and [E] now");
        Program.Check(braced is { } b && b.Slotted == "Pick [!STR*0] and [!STR*1] now" && b.Names.SequenceEqual(new[] { "Hard", "E" }) && b.Brackets[0] == ('{', '}') && b.Brackets[1] == ('[', ']'),
            "the labels are the socle's (Placeholders.LabelsOf): braces too, each put back in its own brackets", braced?.Slotted ?? "(none)");

        // — a text in a column: the model breaks it elsewhere, its own count of breaks
        const string column = "Dear friend,\nthis letter is long\nand it goes on";
        string? Column(IReadOnlyList<ChatMessage> m, double t, int max, int? seed) => m[1].Content.Contains("Dear friend") ? "Cher ami,\nette lettre est longue et\nelle continue\nencore" : null;
        var asked = new List<string>();
        var noRepair = LineAsker.Ask(column, null, NoTokens, Job(), Column);
        var goesOn = LineAsker.Ask(column, null, NoTokens, Job(), Column, new LineRepairs(_ => null, k => { asked.Add(k); return true; }));
        var stays = LineAsker.Ask(column, null, NoTokens, Job(), Column, new LineRepairs(_ => null, _ => false));
        var nobody = LineAsker.Ask(column, null, NoTokens, Job(), Column, new LineRepairs(_ => null, _ => null));
        Program.Check(noRepair.Text is null && noRepair.Outcome == LineOutcome.Refused, "the stand-in refuses a column the model broke again (the case to repair)", $"{noRepair.Outcome} {noRepair.Text}");
        Program.Check(goesOn.Text == "Cher ami,\nette lettre est longue et\nelle continue\nencore" && asked.SequenceEqual(new[] { column }),
            "when the model says a sentence goes on across the breaks, the attempt that passes the socle's checks with its breaks read as spaces is kept, asked once", goesOn.Text ?? "(none)");
        Program.Check(stays.Text is null && nobody.Text is null, "when it says the lines stand on their own, or says nothing, the line keeps no answer", "");

        // — among the attempts, the first that keeps the source's paragraphs and passes the socle's checks once the single breaks are read as spaces
        const string twoParts = "Dear friend,\nthis is long\n\nSecond part\n\nThird part";
        int call = 0;
        string? Paragraphing(IReadOnlyList<ChatMessage> m, double t, int max, int? seed) =>
            ++call == 1 ? "Cher ami,[!nl]ceci est long[!nl][!nl][!nl][!nl]Seconde partie Troisieme partie[!nl]fin" : "Cher ami, ceci est long[!nl][!nl]Seconde partie[!nl][!nl]Troisieme partie";
        var picked = LineAsker.Ask(twoParts, null, NoTokens, Job(), Paragraphing, new LineRepairs(_ => null, _ => true));
        Program.Check(picked.Text == "Cher ami, ceci est long\n\nSeconde partie\n\nTroisieme partie", "an attempt that changed the source's paragraphs is not the one kept", picked.Text ?? "(none)");

        const string withSlot = "Dear [!v*0] friend,\nlong\nletter";
        call = 0;
        string? Slotting(IReadOnlyList<ChatMessage> m, double t, int max, int? seed) => ++call == 1 ? "Cher ami,[!nl]longue[!nl]lettre" : "Cher [!v*0] ami, longue lettre encore";
        var slotPicked = LineAsker.Ask(withSlot, null, NoTokens, Job(), Slotting, new LineRepairs(_ => null, _ => true));
        Program.Check(slotPicked.Text == "Cher [!v*0] ami, longue lettre encore", "an attempt that lost a slot is not kept, whatever its breaks", slotPicked.Text ?? "(none)");

        // — joining two lines puts a space, except beside a letter of a script that writes none (the socle's WordGlue)
        Program.Check(RefusedLine.Unwrapped("Dear[!nl]friend") == "Dear friend" && RefusedLine.Unwrapped("a,[!nl]b") == "a, b" && RefusedLine.Unwrapped("你好[!nl]世界") == "你好世界"
                      && RefusedLine.Unwrapped("你好。[!nl]世界") == "你好。世界" && RefusedLine.Unwrapped("a[!nl][!nl]b") == "a[!nl][!nl]b" && RefusedLine.Unwrapped("end[!nl]") == "end ",
            "two lines read as one are joined by a space, none between letters of a script that writes no space, and a paragraph break stays", RefusedLine.Unwrapped("你好[!nl]世界") + "|" + RefusedLine.Unwrapped("Dear[!nl]friend"));

        // — a text of paragraphs: the model gives the whole text back with other paragraphs, each paragraph alone is right
        const string letter = "First paragraph here.\n\nSecond paragraph here.";
        var parts = new List<string>();
        string? Letter(IReadOnlyList<ChatMessage> m, double t, int max, int? seed)
        {
            string user = m[1].Content;
            parts.Add(user);
            return user switch
            {
                "First paragraph here." => "Premier paragraphe ici.",
                "Second paragraph here." => "Second paragraphe ici.",
                _ => "Premier paragraphe ici.\nSecond paragraphe ici.",
            };
        }

        var wholeOnly = LineAsker.Ask(letter, null, NoTokens, Job(), Letter);
        parts.Clear();
        var paragraphed = LineAsker.Ask(letter, null, NoTokens, Job(), Letter, new LineRepairs(_ => null, _ => false));
        Program.Check(wholeOnly.Text is null && paragraphed.Text == "Premier paragraphe ici.\n\nSecond paragraphe ici." && parts.Contains("First paragraph here.") && parts.Contains("Second paragraph here."),
            "a text the model will not answer with the source's paragraphs is asked paragraph by paragraph and joined with the source's own breaks", paragraphed.Text ?? "(none)");

        string? Stubborn(IReadOnlyList<ChatMessage> m, double t, int max, int? seed) => m[1].Content.StartsWith("First", StringComparison.Ordinal) ? "Premier paragraphe ici." : null;
        var missing = LineAsker.Ask(letter, null, NoTokens, Job(), (m, t, max, seed) => m[1].Content.Contains("\n\n") ? "x" : Stubborn(m, t, max, seed), new LineRepairs(_ => null, _ => false));
        Program.Check(missing.Text is null, "a paragraph with no answer leaves the text with none", missing.Text ?? "");

        // a line that was answered is never touched, and a term is never repaired
        var fine = LineAsker.Ask("Hello", null, NoTokens, Job(), (m, t, max, seed) => "Bonjour", new LineRepairs(_ => null, _ => true));
        Program.Check(fine.Text == "Bonjour" && fine.Requests == 1, "a line the socle accepts is not repaired and costs one request", fine.Requests.ToString());
        var viaHandler = LineHandler.Answer("Pick [One Hit Wonder] x [!v*0]", false, NoTokens, Job(), (m, t, max, seed) => Bracketing(m, t, max, seed), _ => null, _ => null);
        Program.Check(viaHandler == "Choisis [Succès éphémère] x [!v*0]", "the pass reaches the repairs through the one handler of the translation step", viaHandler);
        Program.Check(Throws(() => LineHandler.Answer("Pick [One Hit Wonder] x [!v*0]", true, NoTokens, Job(), (m, t, max, seed) => Bracketing(m, t, max, seed), _ => null, _ => null)), "a term asked alone is no text: it is not repaired", "");
        Program.Check(WrapQuestion.Of("a\nb") == "Text:\na⏎\nb\n\n(⏎ is a line break.) Does a sentence of this text go on from one line to the next, a line ending in the middle of it?",
            "the wrap question shows each line break and asks whether a sentence goes on", WrapQuestion.Of("a\nb"));
        Program.Check(PassSteps.Of("wrap") is { IsAskable: true, Kind: "shaping", Reasons: false } && PassSteps.Of("wrap")!.Schema == ShapingQuestion.YesNoSchema, "the wrap question is a step of the chain: yes or no, no reasoning, chosen with the text formatting", "");
    }

    private static bool Throws(Action a)
    {
        try { a(); return false; } catch (QuestionNotRecorded) { return true; }
    }
}
