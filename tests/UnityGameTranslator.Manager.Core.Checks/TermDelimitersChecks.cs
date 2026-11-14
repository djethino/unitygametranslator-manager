using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>Where a game writes its terms, found on its own texts. Every text here is invented.</summary>
internal static class TermDelimitersChecks
{
    private static List<string> Game(string open, string close, int terms, int alone, string pattern = "Pick {0} and go on please")
    {
        var keys = new List<string>();
        for (int i = 0; i < terms; i++)
        {
            keys.Add(string.Format(pattern, open + "Term" + i + close));
            if (i < alone) keys.Add("Term" + i);
        }

        return keys;
    }

    public static void Finding()
    {
        Program.Section("Term delimiters: the signs a game writes its terms between, measured");

        var none = Array.Empty<string>();
        var stars = TermDelimiters.Find(Game("*", "*", 30, 30), none);
        Program.Check(stars is { Open: '*', Close: '*', Wrapped: 30, Alone: 30 }, "texts a game writes alone and also between a pair of signs inside its lines give the pair", stars?.ToString() ?? "none");
        var angled = TermDelimiters.Find(Game("「", "」", 25, 25), none);
        var hash = TermDelimiters.Find(Game("#", "#", 25, 25), none);
        Program.Check(angled is { Open: '「', Close: '」' } && hash is { Open: '#', Close: '#' }, "any pair of signs, the same or an opening one and a closing one: nothing is named in the code", $"{angled?.Open}{angled?.Close} {hash?.Open}{hash?.Close}");

        // emphasis and ordinary punctuation wrap texts that are no entry of the file
        Program.Check(TermDelimiters.Find(Game("*", "*", 40, 0), none) is null && TermDelimiters.Find(Game("\"", "\"", 40, 5), none) is null,
            "stage directions between asterisks, quotes round prose: the wrapped texts are not written alone, so no pair", "");
        Program.Check(TermDelimiters.Find(Game("*", "*", 40, 34), none) is null && TermDelimiters.Find(Game("*", "*", 19, 19), none) is null,
            "below nine in ten, or below twenty texts: no pair (two figures that are not founded, said)", "");

        // a record's name between `:` and `&` is neither the same sign on both sides nor an opening and a closing sign
        var record = new List<string>();
        for (int i = 0; i < 30; i++) { record.Add("Temp:Man" + i + "&Male;1;2"); record.Add("Man" + i); }
        Program.Check(TermDelimiters.Find(record, none) is null, "a pair that does not enclose (a colon and an ampersand around a name in a record) is none", "");

        // the game's own tokens are the tokens' business
        var tokens = Enumerable.Range(0, 30).Select(i => "#Term" + i + "#").ToList();
        var withTokens = Game("#", "#", 30, 30);
        Program.Check(TermDelimiters.Find(withTokens, none) is not null && TermDelimiters.Find(withTokens, tokens) is null, "a text a game's token already names is taken out first", "");

        // the shorter pair of an inner stretch with no space at its edges, a letter inside, no bracket
        var spaced = new List<string>();
        for (int i = 0; i < 30; i++) { spaced.Add("Pick * Term" + i + " * and go on please"); spaced.Add(" Term" + i + " "); }
        Program.Check(TermDelimiters.Find(spaced, none) is null, "a wrapped text with a space at its edge is no term, even when the file holds it so", "");
        var across = new List<string>();
        for (int i = 0; i < 30; i++) { across.Add("Pick *Term" + i + " [x] more* and go on please"); across.Add("Term" + i + " [x] more"); }
        Program.Check(TermDelimiters.Find(across, none) is null, "a stretch that crosses a bracket (a slot, a tag) is no wrapped text", "");
        Program.Check(TermDelimiters.Find(Game("[", "]", 30, 30), none) is null && TermDelimiters.Find(Game("<", ">", 30, 30), none) is null, "brackets and tags are not term delimiters: they are the game's markup", "");
        Program.Check(TermDelimiters.Find(Game("*", "*", 30, 30, "{0}"), none) is null, "a text that is nothing but the wrapped one is no occurrence inside a line", "");
    }

    public static void Syntax()
    {
        Program.Section("Term syntax: what a pair of signs reads, and what none reads");

        var star = TermSyntax.Between('*', '*');
        Program.Check(star.TermsOf("Pick *Overclock* and *Tripower* [!v*0] *x y*").SequenceEqual(new[] { "Overclock", "Tripower", "x y" }) && star.Wrap("Core") == "*Core*",
            "a pair reads the terms between its signs, never across a slot or a tag, and writes one back", string.Join("|", star.TermsOf("Pick *Overclock* and *Tripower* [!v*0] *x y*")));
        var angled = TermSyntax.Between('「', '」');
        Program.Check(angled.TermsOf("拾取「超频」和「三重」").SequenceEqual(new[] { "超频", "三重" }) && angled.TermsOf("拾取*超频*").Count == 0 && angled.IsDelimiter('「') && !angled.IsDelimiter('*'),
            "another pair reads its own signs and none of the asterisks", "");
        Program.Check(TermSyntax.None.TermsOf("Pick *Overclock*").Count == 0 && TermSyntax.None.Wrap("Core") == "Core" && !TermSyntax.None.IsDelimiter('*') && TermSyntax.None.ClassChars == "",
            "a game with none has no term, writes none and treats no sign as one", "");
        var hyphen = TermSyntax.Between('-', '-');
        Program.Check(new System.Text.RegularExpressions.Regex("[a" + hyphen.ClassChars + "z]").Matches("a-z b").Count == 3 && hyphen.TermsOf("Pick -Core- now").SequenceEqual(new[] { "Core" }),
            "a pair made of a hyphen or a caret stands in a character class without making a range", "");
    }
}
