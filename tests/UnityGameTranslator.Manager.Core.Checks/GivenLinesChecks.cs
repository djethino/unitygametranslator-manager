using UnityGameTranslator.Common;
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

    public static void WhatTheirLinesSayAboutATermIsNotAsked()
    {
        Program.Section("A term their own lines write is not asked");
        var keys = new[] { "Big Wheel", "Small Wheel", "Rear Wheel", "Open the door and look outside" };
        var termsAsked = new List<string>();
        string? AskTerm(string term, string? note) { termsAsked.Add(term); return "*asked*"; }
        IReadOnlyList<TermEvidenceResult> Said(IReadOnlyList<string> terms, TermEvidenceVerdict verdict) =>
            terms.Select(t => new TermEvidenceResult { Term = t, Verdict = verdict, Word = verdict == TermEvidenceVerdict.Word ? "roue" : null }).ToList();

        var written = MainPass.Run(keys, "French", Array.Empty<string>(), _ => null, (key, note) => "L:" + key, AskTerm, (name, key) => "A:" + key, "English", evidenceOf: terms => Said(terms, TermEvidenceVerdict.Word));
        Program.Check(written.TermsFromEvidence == 1 && written.Glossary.Values.Contains("roue") && termsAsked.Count == 0,
            "a word their lines hold is the term's word and no question is put for it", $"{written.TermsFromEvidence} / asked {string.Join(",", termsAsked)}");

        termsAsked.Clear();
        var none = MainPass.Run(keys, "French", Array.Empty<string>(), _ => null, (key, note) => "L:" + key, AskTerm, (name, key) => "A:" + key, "English", evidenceOf: terms => Said(terms, TermEvidenceVerdict.None));
        Program.Check(none.TermsFromEvidence == 0 && termsAsked.Count == 1, "a term nobody wrote is asked as it always was", $"{none.TermsFromEvidence} / asked {termsAsked.Count}");
        termsAsked.Clear();
        var ambiguous = MainPass.Run(keys, "French", Array.Empty<string>(), _ => null, (key, note) => "L:" + key, AskTerm, (name, key) => "A:" + key, "English", evidenceOf: terms => Said(terms, TermEvidenceVerdict.Ambiguous));
        Program.Check(ambiguous.TermsFromEvidence == 0 && termsAsked.Count == 1, "so is one whose lines say nothing sure (a block shared with another term)", $"asked {termsAsked.Count}");
    }
}
