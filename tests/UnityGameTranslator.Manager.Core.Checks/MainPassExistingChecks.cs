using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>
/// The main pass over texts that ALREADY have a translation (a translation file being optimized), and the terms piece it shares with the extraction (<see cref="TermPass"/>). Every text here is invented.
/// </summary>
internal static class MainPassExistingChecks
{
    public static void Existing()
    {
        Program.Section("Main pass over a translation that already exists: nothing asked that is already answered");

        var keys = new[] { "Open the gate.", "Gate", "Torch", "Pick *Coin* now", "*Coin*" };
        var existing = new Dictionary<string, string>
        {
            ["Open the gate."] = "Ouvrir le portail.", ["Gate"] = "Portail", ["Torch"] = "Torche", ["Pick *Coin* now"] = "Ramasse *Pièce* maintenant", ["*Coin*"] = "*Pièce*",
        };
        var asked = new List<string>();
        string? Line(string key, string? note) { asked.Add("line:" + key); return "Asked: " + key; }
        string? Term(string key, string? note) { asked.Add("term:" + key); return "*Pièce*"; }
        string? Again(string name, string key) { asked.Add(name + ":" + key); return "Again: " + key; }

        // the file is already good: not one question, to the model, for a text, a term or a repass; the lines come back as they were
        var good = MainPass.Run(keys, "French", Array.Empty<string>(), _ => null, Line, Term, Again, "English", termSyntax: TestSyntax.Star, existing: existing);
        Program.Check(asked.Count == 1 && asked[0] == "term:*Coin*", "a file that is already good: the only question is the word of its term (nobody has said it), no text and no repass is asked", string.Join(", ", asked));
        Program.Check(keys.All(k => good.Lines[k] == existing[k]) && good.Asked == 0 && good.Unanswered.Count == 0, "the lines come back as they were, and the pass says it asked no text", $"{good.Asked} asked");

        // the same file with the word of its term written by a person's lines: no question at all
        asked.Clear();
        var written = MainPass.Run(keys, "French", Array.Empty<string>(), _ => null, Line, Term, Again, "English", termSyntax: TestSyntax.Star, existing: existing,
            evidenceOf: terms => terms.Select(t => new TermEvidenceResult { Term = t, Verdict = TermEvidenceVerdict.Word, Word = "Pièce" }).ToList());
        Program.Check(asked.Count == 0 && written.TermsFromEvidence == 1 && written.Glossary["coin"] == "Pièce", "and when their lines hold the word of the term, nothing is asked at all", string.Join(", ", asked));

        // a text the file does not hold is asked as ever, with its note; the others are not
        asked.Clear();
        var more = MainPass.Run(keys.Append("Lamp").ToList(), "French", Array.Empty<string>(), _ => null, Line, Term, Again, "English", termSyntax: TestSyntax.Star, existing: existing);
        Program.Check(asked.Contains("line:Lamp") && !asked.Any(a => a.StartsWith("line:Gate", StringComparison.Ordinal)) && more.Asked == 1 && more.Lines["Lamp"] == "Asked: Lamp",
            "a text the translation does not hold yet is asked like any other, and counted", string.Join(", ", asked));

        // a line that is the machine's and wrong is rewritten by a check: a sentence given back as it is, asked again once
        asked.Clear();
        var sentence = new[] { "Open the gate and look outside" };
        var copied = MainPass.Run(sentence, "French", Array.Empty<string>(), _ => null, Line, Term, Again, "English", termSyntax: TestSyntax.Star, existing: new Dictionary<string, string> { [sentence[0]] = sentence[0] });
        Program.Check(copied.GivenBackAsked == 1 && copied.Lines[sentence[0]] == "Asked: " + sentence[0], "a line the machine left as the game wrote it is asked again by the checks, and the new answer replaces it", string.Join(", ", asked));

        // …but never a line a person stands behind: the door that answers by their line comes before the model
        asked.Clear();
        var given = new Dictionary<string, string> { [sentence[0]] = sentence[0] };
        var theirs = MainPass.Run(sentence, "French", Array.Empty<string>(), _ => null, GivenLines.Line(given, Line), Term, GivenLines.Again(given, Again), "English", termSyntax: TestSyntax.Star, existing: given);
        Program.Check(asked.Count == 0 && theirs.Lines[sentence[0]] == sentence[0], "a line a person stands behind is never asked again, by a text or by a check", string.Join(", ", asked));

        // what the extraction does is what it did: no existing translation, every text is asked
        asked.Clear();
        MainPass.Run(keys, "French", Array.Empty<string>(), _ => null, Line, Term, Again, "English", termSyntax: TestSyntax.Star);
        Program.Check(asked.Count(a => a.StartsWith("line:", StringComparison.Ordinal)) == 4, "without an existing translation every text that is not a term alone is asked (the extraction is unchanged)", string.Join(", ", asked));
    }

    public static void Terms()
    {
        Program.Section("The terms piece the extraction and the optimization share");

        var keys = new[] { "Pick *Coin* now", "*Coin*", "Basic Core", "Copy Core", "Open the door" };
        var asked = new List<string>();
        string? Term(string key, string? note) { asked.Add(key); return "*word*"; }

        var pass = new TermPass(keys, TestSyntax.Star, null);
        Program.Check(pass.Holders.Select(h => h.Id).SequenceEqual(new[] { "coin", "core" }) && pass.Holders.Single(h => h.Id == "coin").Kind == TermKind.BetweenDelimiters && pass.Holders.Single(h => h.Id == "core").Kind == TermKind.WordOfNames,
            "the terms are those written between the game's signs and the word that ends several of its names", string.Join(", ", pass.Holders.Select(h => h.Id)));
        pass.AskBetweenDelimiters("French", _ => null, Term);
        Program.Check(asked.SequenceEqual(new[] { "*Coin*" }) && pass.Terms["coin"] == "word", "the term between its signs is asked once, alone", string.Join(", ", asked));
        var (dropped, kept) = pass.AskWordsOfNames("French", k => k is "Basic Core" or "Copy Core" ? "Cœur " + k : null, Term);
        Program.Check(asked.Count == 2 && dropped == 1 && kept.Count == 0 && !pass.Terms.ContainsKey("core"), "the word of names is asked after the texts and dropped when its names do not hold it", $"{dropped} dropped");

        var evidenced = new TermPass(keys, TestSyntax.Star, terms => terms.Select(t => new TermEvidenceResult { Term = t, Verdict = t == "Coin" ? TermEvidenceVerdict.Word : TermEvidenceVerdict.Tied, Word = t == "Coin" ? "Pièce" : null }).ToList());
        asked.Clear();
        evidenced.AskBetweenDelimiters("French", _ => null, Term);
        Program.Check(asked.Count == 0 && evidenced.Terms["coin"] == "Pièce" && evidenced.FromEvidence == 1, "a word their lines hold is the term's word: no question", string.Join(", ", asked));
        evidenced.AskWordsOfNames("French", _ => null, Term);
        Program.Check(asked.Count == 1 && asked[0] == "*Core*" && evidenced.FromEvidence == 1 && evidenced.Evidence.Count == 2, "a tie is no word: the term is asked, and what their lines said stays told", string.Join(", ", asked));
    }
}
