using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>The texts whose translation is derived from another's, so never asked. Every text here is invented.</summary>
internal static class DerivedLinesChecks
{
    public static void Deriving()
    {
        Program.Section("Derived lines: the texts a model is not asked");

        string bs = "\\";
        var keys = new[]
        {
            "Line one" + bs + "nLine two", "Line one\nLine two",                  // the same line, its line break written out and not
            "Say " + bs + "\"hi" + bs + "\"", "Say \"hi\"",                      // escaped quotes: more than line escapes
            "Hp {[!v*0]}%", "Hp [!v*0]",                                         // a formatted shape and its braced one
            "Basic Core", "Basic Core+", "Basic Core++", "Command error", "Command error:", "+", "Plain",
        };
        var derived = DerivedLines.Of(keys);

        Program.Check(derived.Stored.ContainsKey("Line one" + bs + "nLine two") && derived.IsDerived("Line one" + bs + "nLine two") && !derived.IsDerived("Line one\nLine two"),
            "a stored form that differs from its decoded one by its line escapes only is derived: the DECODED one is asked", string.Join(" | ", derived.Stored.Keys));
        Program.Check(derived.Raw.ContainsKey("Say \"hi\"") && derived.IsDerived("Say \"hi\"") && !derived.IsDerived("Say " + bs + "\"hi" + bs + "\""),
            "when more than line escapes are written out, the decoded form is the derived one, from the stored text", string.Join(" | ", derived.Raw.Keys));
        Program.Check(derived.Braced.TryGetValue("Hp [!v*0]", out var source) && source == "Hp {[!v*0]}%" && derived.Bare["Hp {[!v*0]}%"] == "Hp [!v*0]" && derived.IsDerived("Hp [!v*0]") && !derived.IsDerived("Hp {[!v*0]}%"),
            "a text that is another's with its braced number slots unbraced is derived from it, and the pair is kept the other way round too", "");
        Program.Check(derived.Decorated["Basic Core+"] == ("Basic Core", "+") && derived.Decorated["Basic Core++"] == ("Basic Core", "++") && !derived.IsDerived("Basic Core"),
            "a name followed by symbols only is derived from the name", string.Join(" | ", derived.Decorated.Keys));
        Program.Check(!derived.Decorated.ContainsKey("Command error:") && !derived.Decorated.ContainsKey("+") && !derived.IsDerived("Plain") && !derived.IsDerived("Command error"),
            "punctuation is no sign, a text of signs alone has no base, an ordinary text is asked", "");
        Program.Check(DerivedLines.Decoded("  a" + bs + "tb" + bs + "r" + bs + "nc ") == "a\tb\nc", "a decoded text has its line ends as LF and its margins trimmed", "");
    }
}
