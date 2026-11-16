using System.Text.Json;
using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>The file a cold translation leaves, assembled from invented keys and answers: what is written, what is left out and why.</summary>
internal static class ColdFileChecks
{
    private static readonly ColdFileHeader Header = new("A Game", null, "English", "French", "00000000-0000-4000-8000-000000000000");

    private static RecipeTemplate Template(string key, bool line, params (string Name, string[] Values)[] lists) => new()
    {
        Key = key, Method = "G::M", Line = line,
        Lists = lists.ToDictionary(l => l.Name, l => new TemplateList { Field = "G." + l.Name, Row = "G." + l.Name, Values = l.Values.ToList() }, StringComparer.Ordinal),
    };

    /// <summary>A file made of these templates alone: what a list's name that two fields share does to the assembly.</summary>
    internal static ColdFileReading Assemble(IReadOnlyList<RecipeTemplate> templates) =>
        ColdFile.Assemble(Header, Array.Empty<string>(), new Dictionary<string, string>(), Array.Empty<GlossaryTerm>(), templates, Array.Empty<string>(), Array.Empty<PlayerVariable>());

    public static void Assembling()
    {
        Program.Section("Cold file: the lines, the lists and the tokens a translation leaves");

        var answers = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Hello"] = "Bonjour", ["Lv [!v*0]"] = "Niv [!v*0]", ["novice"] = "novice", ["master"] = "maître",
            ["[!L*Ranks] arrives"] = "[!L*Ranks] arrive", ["bad \ud800 half"] = "x", ["error [!T*0]"] = "erreur [!T*0]",
        };
        var keys = new[] { "Hello", "Lv [!v*0]", "Not answered", "bad \ud800 half" };
        var templates = new[] { Template("[!L*Ranks] arrives", false, ("Ranks", new[] { "novice", "master" })), Template("error [!T*0]", true) };
        var read = ColdFile.Assemble(Header, keys, answers, Array.Empty<GlossaryTerm>(), templates, new[] { "{p3}", "#Name#" }, Array.Empty<PlayerVariable>());
        using var doc = JsonDocument.Parse(read.Json);
        var root = doc.RootElement;

        Program.Check(read.Format == 2 && root.GetProperty("_engine_version").GetInt32() == 2, "a file with an extraction is stamped with the format 2", read.Format.ToString());
        Program.Check(read.Lines.Select(p => p.Key).SequenceEqual(new[] { "Hello", "Lv [!v*0]", "[!L*Ranks] arrives", "error [!T*0]" }),
            "the extracted texts come first in their order, then the templates", string.Join(" | ", read.Lines.Select(p => p.Key)));
        Program.Check(root.GetProperty("Hello").GetProperty("i").GetInt32() == 1 && root.GetProperty("error [!T*0]").GetProperty("i").GetInt32() == 4 && root.GetProperty("Hello").GetProperty("t").GetString() == "A",
            "each line has its capture-order index and the tag of a machine translation", root.GetProperty("Hello").ToString());
        Program.Check(root.GetProperty("error [!T*0]").GetProperty("oracle").GetString() == "line" && !root.GetProperty("Hello").TryGetProperty("oracle", out _),
            "a template of whole lines says so, and only it", root.GetProperty("error [!T*0]").ToString());
        Program.Check(read.Skipped.Any(s => s.Key == "Not answered" && s.Why == "no translation yet"), "a text with no translation is not written, and is said", string.Join(" | ", read.Skipped.Select(s => s.Key + ": " + s.Why)));
        Program.Check(read.Skipped.Any(s => s.Key == "bad \ud800 half" && s.Why.Contains("surrogate")) && read.Lines.All(p => p.Key != "bad \ud800 half"),
            "half of a surrogate pair cannot be written in a file: the text is left out, said", string.Join(" | ", read.Skipped.Select(s => s.Key)));
        var lists = root.GetProperty("_lists");
        Program.Check(lists.GetProperty("lists").GetProperty("Ranks").GetProperty("values").EnumerateArray().Select(e => e.GetString()).SequenceEqual(new[] { "novice", "master" }),
            "the lists the templates read are written beside them, with the entries in the game's order", lists.ToString());
        Program.Check(lists.GetProperty("tokens").EnumerateArray().Select(e => e.GetString()).SequenceEqual(new[] { "#Name#", "{p3}" }),
            "the tokens are written once each in the ordinal order of their texts", lists.GetProperty("tokens").ToString());

        // a template whose slot names a list the file does not hold is refused by the socle, not written
        var orphan = ColdFile.Assemble(Header, new[] { "Hello" }, new Dictionary<string, string> { ["Hello"] = "Bonjour", ["[!L*Missing] x"] = "[!L*Missing] y" },
            Array.Empty<GlossaryTerm>(), new[] { Template("[!L*Missing] x", false) }, Array.Empty<string>(), Array.Empty<PlayerVariable>());
        Program.Check(orphan.Skipped.Any(s => s.Key == "[!L*Missing] x" && s.Why.StartsWith("slot-list-missing", StringComparison.Ordinal)),
            "a line the socle refuses is left out with the socle's own code", string.Join(" | ", orphan.Skipped.Select(s => s.Why)));

        // a token the socle refuses stops the file: nothing is handed over that it would refuse
        bool threw = false;
        try { ColdFile.Assemble(Header, keys, answers, Array.Empty<GlossaryTerm>(), templates, new[] { "bad [!token" }, Array.Empty<PlayerVariable>()); }
        catch (InvalidOperationException) { threw = true; }
        Program.Check(threw, "a game token that holds a marker stops the assembly", "");

        // the terms of the glossary: a term that is a line of the extraction is THAT line, marked; any other is a line of its own after them
        var termAnswers = new Dictionary<string, string>(StringComparer.Ordinal) { ["Core"] = "Noyau", ["Hello"] = "Bonjour" };
        var termed = ColdFile.Assemble(Header, new[] { "Hello", "Core" }, termAnswers,
            new[] { new GlossaryTerm("Core", "Cœur", TermKind.WordOfNames, 3), new GlossaryTerm("Overclock", "Surcadence", TermKind.BetweenDelimiters, 2) },
            Array.Empty<RecipeTemplate>(), Array.Empty<string>(), Array.Empty<PlayerVariable>());
        using var tdoc = JsonDocument.Parse(termed.Json);
        Program.Check(termed.Lines.Count == 3 && termed.Lines.Select(p => p.Key).SequenceEqual(new[] { "Hello", "Core", "Overclock" }), "a term is one line: the extraction's own when its key is one, else a line written after them", string.Join(" | ", termed.Lines.Select(p => p.Key)));
        Program.Check(tdoc.RootElement.GetProperty("Core").GetProperty("term").GetBoolean() && tdoc.RootElement.GetProperty("Core").GetProperty("v").GetString() == "Noyau"
                      && tdoc.RootElement.GetProperty("Overclock").GetProperty("v").GetString() == "Surcadence" && !tdoc.RootElement.GetProperty("Hello").TryGetProperty("term", out _),
            "only the terms are marked, the line of the extraction keeps its own text, a term of its own has the glossary's word", tdoc.RootElement.GetProperty("Core").ToString());
        Program.Check(termed.Notes.Any(n => n.Contains("\"Core\"") && n.Contains("Noyau") && n.Contains("Cœur")), "when the line and the glossary say two words, it is said", string.Join(" | ", termed.Notes));

        // lines with forms, `use` and `class` (what a conversion of an older file carries): written in the order of the contract, refused when the socle refuses
        string tid = UnityGameTranslator.Common.TemplateIds.Of("[!L*Ranks] [!L*Garments=Ranks]");
        var entry = new UnityGameTranslator.Common.TranslationLine("maître", "A")
        {
            Forms = new[] { new KeyValuePair<string, string>("f2", "du maître"), new KeyValuePair<string, string>("f1", "des maîtres") },
            Use = new[] { new KeyValuePair<string, UnityGameTranslator.Common.LineUse>(tid, new UnityGameTranslator.Common.LineUse { ByClass = new[] { new KeyValuePair<string, string>("c1", "f2"), new KeyValuePair<string, string>("c0", "0") } }) },
            Class = new[] { new KeyValuePair<string, string>(tid, "c1") },
        };
        var composed = ColdFile.Compose(Header, new[]
        {
            new KeyValuePair<string, UnityGameTranslator.Common.TranslationLine>("master", entry),
            new KeyValuePair<string, UnityGameTranslator.Common.TranslationLine>("[!L*Ranks] [!L*Garments=Ranks]", new UnityGameTranslator.Common.TranslationLine("[!L*Ranks] [!L*Garments=Ranks]", "A") { Oracle = "accepted" }),
        }, new Dictionary<string, ColdList> { ["Ranks"] = new ColdList(new[] { "master" }, "-", "G.Ranks", "G.Ranks"), ["Garments"] = new ColdList(new[] { "robe" }) },
            Array.Empty<string>(), Array.Empty<PlayerVariable>(), new List<ColdFileSkip>(), new List<string>());
        using var cdoc = JsonDocument.Parse(composed.Json);
        var written = cdoc.RootElement.GetProperty("master");
        Program.Check(written.GetProperty("forms").EnumerateObject().Select(f => f.Name).SequenceEqual(new[] { "f1", "f2" })
                      && written.GetProperty("use").GetProperty(tid).GetProperty("c0").GetString() == "0" && written.GetProperty("use").GetProperty(tid).GetProperty("c1").GetString() == "f2"
                      && written.GetProperty("class").GetProperty(tid).GetString() == "c1" && composed.Skipped.Count == 0,
            "forms, `use` per class and `class` are written, their keys in the ordinal order of their text", written.ToString());
        var listOut = cdoc.RootElement.GetProperty("_lists").GetProperty("lists").GetProperty("Ranks");
        Program.Check(listOut.GetProperty("join").GetString() == "-" && listOut.GetProperty("field").GetString() == "G.Ranks" && !cdoc.RootElement.GetProperty("_lists").GetProperty("lists").GetProperty("Garments").TryGetProperty("join", out _),
            "a list's join and its provenance are written when there are some, and only then", listOut.ToString());
        var badUse = ColdFile.Compose(Header, new[] { new KeyValuePair<string, UnityGameTranslator.Common.TranslationLine>("master", new UnityGameTranslator.Common.TranslationLine("maître", "A")
            { Use = new[] { new KeyValuePair<string, UnityGameTranslator.Common.LineUse>(tid, new UnityGameTranslator.Common.LineUse { Form = "f9" }) } }) },
            new Dictionary<string, ColdList>(), Array.Empty<string>(), Array.Empty<PlayerVariable>(), new List<ColdFileSkip>(), new List<string>());
        Program.Check(badUse.Lines.Count == 0 && badUse.Skipped.Any(x => x.Why.StartsWith("use-form-missing", StringComparison.Ordinal)), "a `use` that names a form the line does not hold is refused by the socle", string.Join(" | ", badUse.Skipped.Select(x => x.Why)));

        // two lists of one template that want two forms: `T` for the first, `T:LIST` for the other; the case rule of the join
        var perList = new UnityGameTranslator.Common.TranslationLine("maître", "A")
        {
            Forms = new[] { new KeyValuePair<string, string>("f1", "des maîtres") },
            Use = new[]
            {
                new KeyValuePair<string, UnityGameTranslator.Common.LineUse>(tid, new UnityGameTranslator.Common.LineUse { Form = "f1" }),
                new KeyValuePair<string, UnityGameTranslator.Common.LineUse>(UnityGameTranslator.Common.TemplateUses.Key(tid, "Garments"), new UnityGameTranslator.Common.LineUse { Form = "0" }),
            },
        };
        var tpl = new KeyValuePair<string, UnityGameTranslator.Common.TranslationLine>("[!L*Ranks] [!L*Garments=Ranks]", new UnityGameTranslator.Common.TranslationLine("[!L*Ranks] [!L*Garments=Ranks]", "A") { Oracle = "accepted" });
        var twoLists = ColdFile.Compose(Header, new[] { new KeyValuePair<string, UnityGameTranslator.Common.TranslationLine>("master", perList), tpl },
            new Dictionary<string, ColdList> { ["Ranks"] = new ColdList(new[] { "master" }, " ", null, null, UnityGameTranslator.Common.ListJoin.LowerFirst), ["Garments"] = new ColdList(new[] { "robe" }) },
            Array.Empty<string>(), Array.Empty<PlayerVariable>(), new List<ColdFileSkip>(), new List<string>());
        using var tldoc = JsonDocument.Parse(twoLists.Json);
        var tlUse = tldoc.RootElement.GetProperty("master").GetProperty("use");
        Program.Check(twoLists.Skipped.Count == 0 && tlUse.GetProperty(tid).GetString() == "f1" && tlUse.GetProperty(tid + ":Garments").GetString() == "0",
            "an entry that two lists of one template read in two forms keeps `T` and `T:LIST`", twoLists.Json + " | " + string.Join(" | ", twoLists.Skipped.Select(x => x.Why)));
        Program.Check(tldoc.RootElement.GetProperty("_lists").GetProperty("lists").GetProperty("Ranks").GetProperty("join_case").GetString() == "lower-first"
                      && !tldoc.RootElement.GetProperty("_lists").GetProperty("lists").GetProperty("Garments").TryGetProperty("join_case", out _),
            "a list's case rule of the join is written when there is one, and only then", tldoc.RootElement.GetProperty("_lists").ToString());
        var noList = ColdFile.Compose(Header, new[] { new KeyValuePair<string, UnityGameTranslator.Common.TranslationLine>("master", new UnityGameTranslator.Common.TranslationLine("maître", "A")
            { Forms = perList.Forms, Use = new[] { new KeyValuePair<string, UnityGameTranslator.Common.LineUse>(UnityGameTranslator.Common.TemplateUses.Key(tid, "Nowhere"), new UnityGameTranslator.Common.LineUse { Form = "f1" }) } }), tpl },
            new Dictionary<string, ColdList> { ["Ranks"] = new ColdList(new[] { "master" }) }, Array.Empty<string>(), Array.Empty<PlayerVariable>(), new List<ColdFileSkip>(), new List<string>());
        Program.Check(noList.Skipped.Any(x => x.Why.StartsWith("slot-list-missing", StringComparison.Ordinal)), "a `T:LIST` whose list the file does not hold is refused by the socle", string.Join(" | ", noList.Skipped.Select(x => x.Why)));

        // the record of a game: the chain does not start on one that is not whole, and says which files it lacks
        string folder = Path.Combine(Path.GetTempPath(), "ugt-check-record-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "hypotheses.json"), "[]");
            var record = new PrototypeRecord(folder);
            Program.Check(record.Missing().Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).SequenceEqual(new[] { "holes-cache-units.json", "route-three.byquestion.json", "selection-cache.json", "shaping-cache.json", "translations-cold.json" }),
                "a record that lacks files is said to, by name", string.Join(", ", record.Missing().Select(Path.GetFileName)));
            bool refused = false;
            try { ColdChain.Run(new ColdChainInput(folder, record, "G", null, "English", "French", "u")); } catch (FileNotFoundException) { refused = true; }
            Program.Check(refused, "the chain does not start on a record that is not whole", "");
        }
        finally { Directory.Delete(folder, true); }

        var withVariable = ColdFile.Assemble(Header, new[] { "Hello" }, answers, Array.Empty<GlossaryTerm>(), Array.Empty<RecipeTemplate>(), Array.Empty<string>(), new[] { new PlayerVariable(0, "heroName", "Game", "current.heroName") });
        using var vdoc = JsonDocument.Parse(withVariable.Json);
        Program.Check(vdoc.RootElement.GetProperty("_variables")[0].GetProperty("path").GetString() == "current.heroName" && vdoc.RootElement.GetProperty("_game").GetProperty("steam_id").ValueKind == JsonValueKind.Null,
            "the variables the player fills are the file's `_variables`; a game with no Steam id says null", vdoc.RootElement.GetProperty("_variables").ToString());
    }
}
