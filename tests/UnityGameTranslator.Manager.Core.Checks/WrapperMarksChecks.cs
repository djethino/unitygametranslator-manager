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
        Program.Check(WrapperMarks.Keep("«Back»", "Retour") == "«Retour»" && WrapperMarks.Keep("“Back”", "Retour") == "“Retour”" && WrapperMarks.Keep("（返回）", "Retour") == "（Retour）" && WrapperMarks.Keep("「返回」", "Retour") == "「Retour」",
            "an opening and a closing sign wrap as a pair, in any script", "");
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
