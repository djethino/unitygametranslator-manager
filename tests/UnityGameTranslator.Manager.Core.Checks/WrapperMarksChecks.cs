using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>A text the game wraps whole in a pair of signs comes back wrapped. Every text here is invented.</summary>
internal static class WrapperMarksChecks
{
    public static void Keeping()
    {
        Program.Section("Wrapper marks: a text wrapped whole in a pair of signs keeps them");

        Program.Check(WrapperMarks.Keep("*Get up.*", "Lève-toi") == "*Lève-toi*" && WrapperMarks.Keep("*Get up.*", "*Lève-toi*") == "*Lève-toi*" && WrapperMarks.Keep("*Get up.*", " Lève-toi. ") == "*Lève-toi.*",
            "an answer that lost the stars is wrapped again, one that wears them is left, spaces aside", WrapperMarks.Keep("*Get up.*", "Lève-toi"));
        Program.Check(WrapperMarks.Keep("*Get up.*", "*Lève-toi") == "*Lève-toi*" && WrapperMarks.Keep("*Get up.*", "Lève-toi*") == "*Lève-toi*", "a half-worn wrapper is made whole", "");
        Program.Check(WrapperMarks.Keep("~Hi~", "Salut") == "~Salut~" && WrapperMarks.Keep("…hm…", "hum") == "…hum…" && WrapperMarks.Keep("_返回_", "Retour") == "_Retour_",
            "the same sign on both sides wraps, whatever the script of the text", "");
        Program.Check(WrapperMarks.Of("(Laughs)") is null && WrapperMarks.Of("（返回）") is null,
            "an opening and a closing bracket are no pair: a language writes its own", "");
        Program.Check(WrapperMarks.Of("\"Hi\"") is null && WrapperMarks.Of("'Hi'") is null && WrapperMarks.Of("«Back»") is null && WrapperMarks.Of("“Back”") is null && WrapperMarks.Of("「返回」") is null && WrapperMarks.Keep("\"Hi!\"", "« Salut ! »") == "« Salut ! »",
            "a quotation is written as the language writes it: its mark is never put back", "");
        Program.Check(WrapperMarks.Of("*a*") is not null && WrapperMarks.Of("*3*") is not null && WrapperMarks.Of("**") is null && WrapperMarks.Of("* *") is null && WrapperMarks.Of("*a b* c*") is null && WrapperMarks.Of("* a*") is null,
            "a letter or a digit inside, no space at the inner edges, none of the pair inside", "");
        Program.Check(WrapperMarks.Of("*Get up* and *run*") is null && WrapperMarks.Of("Get up.") is null && WrapperMarks.Of("<b>Hi</b>") is null && WrapperMarks.Of("[!v*0]") is null && WrapperMarks.Of("{[!v*0]}") is null && WrapperMarks.Of("(a)b)") is null,
            "a text that only begins and ends with a sign, a tag, a slot is no wrapped text", "");
        Program.Check(WrapperMarks.Keep("Get up", "Lève-toi") == "Lève-toi" && WrapperMarks.Keep("*Get up.*", "") == "", "a plain text is answered as it is, and nothing is invented from nothing", "");

        // in the pass: the answer the model gave without the stars comes out wrapped, and an answer that wears them is not touched
        var said = MainPass.Run(new[] { "*Get up.*", "*Back.*", "Hello" }, "French", Array.Empty<string>(), _ => null, (line, note) => line switch { "*Get up.*" => "Lève-toi", "*Back.*" => "*Retour.*", _ => "Bonjour" }, (term, note) => null);
        Program.Check(said.Lines["*Get up.*"] == "*Lève-toi*" && said.Lines["*Back.*"] == "*Retour.*" && said.Lines["Hello"] == "Bonjour", "the pass writes the wrapper back, and only where it was lost", string.Join(" | ", said.Lines.Values));
    }
}
