using System.Text.Json;
using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.Extraction.Questions;
using UnityGameTranslator.Manager.Core.GameFiles;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>
/// The selection, the shaping and the holes: what each asks, what it does with the answer. Every text here is invented.
///
/// 🔴 Why: each of these steps takes a model's answer and RUNS it on the game's texts — a selector, a list of
/// transformations, a list of pieces — so the check is on what the program does with an answer, whoever gave it: a selector
/// that picks the wrong texts, a transformation that writes what the game does not store, a piece replaced inside a word.
/// </summary>
internal static class ExtractionStepsChecks
{
    private static GameUnit Unit(string id, string[] texts, string[]? paths = null, int[]? assets = null) => new GameUnit
    {
        Id = id,
        Texts = texts.ToList(),
        Path = (paths ?? texts.Select((_, i) => "p" + i).ToArray()).ToList(),
        Last = texts.Select(_ => "").ToList(),
        Asset = (assets ?? texts.Select(_ => -1).ToArray()).ToList(),
    };

    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement;

    public static void Transforms()
    {
        Program.Section("Transformations a model proposes: run here, in a closed vocabulary");

        var ts = TextTransforms.Read("{\"transforms\":[{\"op\":\"regex_replace\",\"pattern\":\"^[a-z]+: \",\"with\":\"\"},{\"op\":\"split\",\"pattern\":\"\\\\|\"},{\"op\":\"trim\"}]}", out var problem)!;
        Program.Check(ts is not null && problem is null && ts.Count == 3, "an answer is read into the three steps it holds", problem ?? "");
        Program.Check(TextTransforms.Apply(ts!, "ann: Hello | World ").SequenceEqual(new[] { "Hello", "World" }), "each step runs on what the one before gave; a speaker is taken out, the rest split and trimmed", "");
        Program.Check(TextTransforms.Apply(new[] { new TextTransform("drop_if_matches", "^#") }, "# a comment").Count() == 0 && TextTransforms.Apply(new[] { new TextTransform("trim") }, "   ").Count() == 0,
            "a text that shows nothing is dropped", "");
        Program.Check(TextTransforms.Unescape("one\\ntwo \\u0041 \\q") == "one\ntwo A \\q" && TextTransforms.Unescape("no escape") == "no escape", "escapes written in full become what they say; an unknown one stays", "");
        Program.Check(TextTransforms.Read("not json", out var why1) is null && why1 is not null && TextTransforms.Read("{\"transforms\":[{\"pattern\":\"x\"}]}", out var why2) is null && why2!.Contains("op")
                      && TextTransforms.Read("{\"transforms\":[{\"op\":\"split\",\"pattern\":\"(\"}]}", out var why3) is null && why3 is not null
                      && TextTransforms.Read("{\"transforms\":[{\"op\":\"regex_replace\",\"with\":\"\"}]}", out var why4) is null && why4!.Contains("no pattern")
                      && TextTransforms.Read("{\"transforms\":[{\"op\":\"lowercase\"}]}", out var why5) is null && why5!.Contains("not one of"),
            "an answer that is no list, a step with no operation or an unknown one, a step with no pattern, a pattern that is no expression: refused, with why", why1 ?? "");

        var stored = Unit("u", new[] { "<color=red>Danger</color>: speaker_1: Hello" });
        var strip = new[] { new TextTransform("regex_replace", "speaker_\\d: ", "") };
        Program.Check(ShapingQuestion.Apply(strip, stored.Texts[0]).Single() == "<color=red>Danger</color>: Hello" && ShapingQuestion.Invents(stored, strip) is null,
            "removing a piece is shown; the engine's tags stay in the text, they are what the engine reads", ShapingQuestion.Apply(strip, stored.Texts[0]).Single());
        var rename = new[] { new TextTransform("regex_replace", "Hello", "Goodbye") };
        Program.Check(ShapingQuestion.Invents(stored, rename) is string said && said.Contains("Goodbye"), "a transform that WRITES what the game does not store is refused, and says which text became what", ShapingQuestion.Invents(stored, rename) ?? "(accepted)");
        var swallow = new[] { new TextTransform("regex_replace", "color=red", "") };
        Program.Check(ShapingQuestion.Apply(swallow, "<color=red>Hi</color>").Single() == "<color=red>Hi</color>", "a tag the engine reads is set aside while the transforms run: they cannot take it out", ShapingQuestion.Apply(swallow, "<color=red>Hi</color>").Single());
        Program.Check(JsonText.Transforms(new[] { new TextTransform("regex_replace", "a\"b\n", null), new TextTransform("trim") }) == "[{\"op\":\"regex_replace\",\"pattern\":\"a\\\"b\\n\",\"with\":null},{\"op\":\"trim\",\"pattern\":null,\"with\":null}]",
            "transforms are written in a log the way the prototype writes them", "");
    }

    public static void Shaping()
    {
        Program.Section("Shaping: two questions a unit, the stored form kept");

        var plain = Unit("field:G.A:name", new[] { "Start", "Quit" });
        var tagged = Unit("field:G.B:line", new[] { "ann: Hello", "bob: Goodbye", "ann: Again" });
        string FactsA = ShapingQuestion.Facts(plain), FactsB = ShapingQuestion.Facts(tagged);

        var replies = new Dictionary<string, string>
        {
            [ShapingQuestion.HiddenPartsQuestion(FactsA)] = "{\"answer\":\"no\"}",
            [ShapingQuestion.HiddenPartsQuestion(FactsB)] = "{\"answer\":\"yes\"}",
            [ShapingQuestion.TransformsQuestion(FactsB)] = "{\"transforms\":[{\"op\":\"regex_replace\",\"pattern\":\"^[a-z]+: \",\"with\":\"\"}]}",
        };
        var record = Record(replies);
        var shaped = ExtractionReplay.Shape(new[] { plain, tagged }, record);
        Program.Check(shaped.Units.Select(u => u.Id).SequenceEqual(new[] { "field:G.A:name", "field:G.B:line", "field:G.B:line|shown" }), "the stored form stays; the shown form is ADDED beside it, only for a unit with hidden parts", string.Join(", ", shaped.Units.Select(u => u.Id)));
        Program.Check(shaped.Units[2].Texts.SequenceEqual(new[] { "Hello", "Goodbye", "Again" }) && shaped.Asked == 2 && shaped.Hidden == 1 && shaped.Accepted == 1 && shaped.Missing.Count == 0, "the speakers are gone from the shown form", string.Join("|", shaped.Units[2].Texts));
        Program.Check(shaped.Log.Contains("hidden parts: yes") && shaped.Log.Contains("attempt 1: [{\"op\":\"regex_replace\"") && shaped.Log.Contains("  stored: ann: Hello\n  shown:  Hello\r\n"), "the log says what was asked and what became of it", "");

        // a first answer that writes text the game does not store is refused and asked again, the correction appended
        string retry = ShapingQuestion.TransformsQuestion(FactsB) + ShapingQuestion.Invented("\"ann: Hello\" became \"ann: Salut\"");
        var again = Record(new Dictionary<string, string>
        {
            [ShapingQuestion.HiddenPartsQuestion(FactsB)] = "{\"answer\":\"yes\"}",
            [ShapingQuestion.TransformsQuestion(FactsB)] = "{\"transforms\":[{\"op\":\"regex_replace\",\"pattern\":\"Hello\",\"with\":\"Salut\"}]}",
            [retry] = "{\"transforms\":[{\"op\":\"regex_replace\",\"pattern\":\"^[a-z]+: \",\"with\":\"\"}]}",
        });
        var second = ExtractionReplay.Shape(new[] { tagged }, again);
        Program.Check(second.InventedRefused == 1 && second.Retried == 1 && second.Units.Count == 2 && second.Log.Contains("attempt 1: refused, writes text the game does not store"),
            "a transform that writes what the game does not store is refused; the second attempt carries the reason", $"{second.InventedRefused} / {second.Retried} / {second.Units.Count}");

        // 🔴 what a person reads in View: for each unit what the model saw, the transformations kept and each attempt refused WITH its reason
        Program.Check(second.Each is { } each && each["field:G.B:line"] is { Hidden: true, Kept: not null } one && one.Kept.Contains("^[a-z]+: ", StringComparison.Ordinal)
                      && one.Refused.Count == 1 && one.Refused[0].StartsWith("attempt 1:", StringComparison.Ordinal) && one.Refused[0].Contains("refused, it writes text the game does not store", StringComparison.Ordinal) && one.Refused[0].Contains("Salut", StringComparison.Ordinal),
            "for each unit, the transformations kept and the attempt refused with its reason are kept for the person to read", string.Join(" | ", second.Each?.Values.SelectMany(v => v.Refused) ?? Array.Empty<string>()));
        Program.Check(shaped.Each is { } both && both["field:G.A:name"] is { Hidden: false, Kept: null } && both["field:G.B:line"].Hidden,
            "a unit the model saw nothing hidden in is said so, and has no transformation", "");

        var unmet = ExtractionReplay.Shape(new[] { plain }, Record(new Dictionary<string, string>()));
        Program.Check(unmet.Missing.Count == 1 && unmet.Units.Count == 1, "a question the record does not hold is said, and the unit stays as stored", unmet.Missing.Count.ToString());

        var escaped = Unit("field:G.C:text", new[] { "one\\ntwo", "plain" });
        var decoded = ExtractionReplay.Shape(new[] { escaped }, Record(new Dictionary<string, string> { [ShapingQuestion.HiddenPartsQuestion(ShapingQuestion.Facts(escaped))] = "{\"answer\":\"no\"}" }));
        Program.Check(decoded.Units.Count == 2 && decoded.Units[1].Id == "field:G.C:text|unescaped" && decoded.Units[1].Texts.SequenceEqual(new[] { "one\ntwo" }) && decoded.Decoded == 1,
            "a text whose escapes are written out is also kept decoded, asked of nobody", string.Join(", ", decoded.Units.Select(u => u.Id)));
    }

    private static RecordedAnswers<string> Record(Dictionary<string, string> replies)
    {
        string folder = Path.Combine(Path.GetTempPath(), "ugt-check-steps-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string path = Path.Combine(folder, "record.json");
            File.WriteAllText(path, JsonSerializer.Serialize(replies));
            return RecordedAnswers.ReadReplies(path);
        }
        finally { Directory.Delete(folder, true); }
    }

    public static void Holes()
    {
        Program.Section("Holes: the pieces the game fills with a number");

        string mark = HolesQuestion.FormatMark.ToString();
        Program.Check(HolesQuestion.Replace("+ [value1] to Max HP. Total: +[sum1]", "value1") == "+ " + mark + "0 to Max HP. Total: +[sum1]",
            "a piece copied without its brackets takes them with it (the pair is the text's), and only that piece", "");
        Program.Check(HolesQuestion.Replace("Add {0} Strength", "{0}") == "Add " + mark + "0 Strength" && HolesQuestion.Replace("Cost (3)", "3") == "Cost " + mark + "0",
            "a piece copied WITH its own pair is replaced alone; one inside the text's pair takes the pair", "");
        Program.Check(HolesQuestion.Replace("THE BOX 5", "B") == "THE BOX 5", "a piece is replaced only where it stands as a word of its own, never the B of BOX", "");
        Program.Check(HolesQuestion.Replace("Level 5 of 5", "5") == "Level " + mark + "0 of " + mark + "0", "every place it stands", "");
        Program.Check(HolesQuestion.Replace("Library_11b", "11b") == "Library_" + mark + "0" && HolesQuestion.Replace("Cog_07", "07") == "Cog_" + mark + "0" && HolesQuestion.Replace("Cog07", "07") == "Cog07",
            "the low line is no word: a number after an identifier's separator is replaced, a number glued to letters is not (the prototype's rule)", "");

        var u = Unit("field:G.A:text", new[] { "Deal [dmg1] damage", "Gain 50 gold", "Hello [name] and {0}" });
        string reply = "{\"pieces\":[\"dmg1\",\"50\",\"name\",\"\",\"missing9\",\"{0}\",\"  \"]}";
        var filled = HolesQuestion.Fill(u, reply, new[] { "[name]" })!;
        Program.Check(filled.Unit.Texts[0] == "Deal " + mark + "0 damage" && filled.Unit.Texts[1] == "Gain " + mark + "0 gold", "the pieces that hold a digit and stand in the texts are numbers", string.Join("|", filled.Unit.Texts));
        Program.Check(filled.NoDigit == 1 && filled.NotInTexts == 2 && filled.TokenPieces == 0 && filled.FormatHoles == 1 && filled.Numbers == 2,
            "a word with no digit is no number, a piece not in the texts (or blank) is said, a format hole `{0}` stays braced", $"{filled.NoDigit}/{filled.NotInTexts}/{filled.TokenPieces}/{filled.FormatHoles}/{filled.Numbers}");
        Program.Check(filled.Unit.Texts[2] == "Hello [name] and {0}", "what the code replaces by a name (a game token) and the format hole are left as they are", filled.Unit.Texts[2]);
        var withToken = HolesQuestion.Fill(Unit("x", new[] { "Hi #Name1#" }), "{\"pieces\":[\"Name1\"]}", new[] { "#Name1#" })!;
        Program.Check(withToken.TokenPieces == 1 && withToken.Unit.Texts[0] == "Hi #Name1#", "a piece inside one of the game's tokens is no number, whatever the model says", withToken.Unit.Texts[0]);
        Program.Check(HolesQuestion.Fill(u, "not json", Array.Empty<string>()) is null && HolesQuestion.Fill(u, "{\"other\":[]}", Array.Empty<string>()) is null, "an unreadable answer is said", "");
        Program.Check(HolesQuestion.Of(u).StartsWith("Where the game keeps them: component: G.A, field: text\nTexts:\n  Deal [dmg1] damage\n") && HolesQuestion.Of(u).EndsWith("None if there are none."), "the question: where, twelve texts spread over, what to copy", "");
    }

    public static void Selection()
    {
        Program.Section("Selection: a model's selector, run on the texts of a unit");

        var u = Unit("field:G.Row:Languages", new[] { "Hello", "Bonjour", "Salut", "Hi" },
            new[] { "rows[0].Languages.Array[0]", "rows[0].Languages.Array[1]", "rows[1].Languages.Array[0]", "rows[1].Languages.Array[1]" }, new[] { 0, 0, 1, 1 });
        var assets = new AssetFields(new List<IReadOnlyList<KeyValuePair<string, string>>>
        {
            new[] { new KeyValuePair<string, string>("m_Locale", "en"), new KeyValuePair<string, string>("m_Id", "a") },
            new[] { new KeyValuePair<string, string>("m_Locale", "fr"), new KeyValuePair<string, string>("m_Id", "b") },
        });

        Program.Check(SelectionQuestion.Apply(u, Json("{\"unit\":\"U1\",\"keep\":\"index\",\"array\":\"rows[*].Languages.Array\",\"positions\":[0]}"), assets, null)!.Texts.SequenceEqual(new[] { "Hello", "Salut" }),
            "index: the texts at those positions of the array, named as the path names it", "");
        var byField = SelectionQuestion.Apply(u, Json("{\"unit\":\"U1\",\"keep\":\"field\",\"field\":\"m_Locale\",\"value\":\"fr\"}"), assets, null)!;
        Program.Check(byField.Texts.SequenceEqual(new[] { "Salut", "Hi" }) && byField.Id == "field:G.Row:Languages|m_Locale=fr", "field: the texts whose asset has that value in that field; the part is named after its selector", byField.Id);
        Program.Check(SelectionQuestion.Apply(u, Json("{\"unit\":\"U1\",\"keep\":\"all\"}"), assets, null)!.Texts.Count == 4 && SelectionQuestion.Apply(u, Json("{\"unit\":\"U1\",\"keep\":\"none\"}"), assets, null) is null
                      && SelectionQuestion.Apply(u, Json("{\"unit\":\"U1\",\"keep\":\"index\",\"array\":\"nowhere\",\"positions\":[0]}"), assets, null) is null && SelectionQuestion.Apply(u, Json("{\"unit\":\"U1\",\"keep\":\"index\"}"), assets, null) is null,
            "all keeps everything; none, a selector that matches nothing and one with no arguments keep nothing", "");

        Program.Check(SelectionQuestion.Arrays("a.b[2].c[5]").SequenceEqual(new[] { ("a.b", 2), ("a.b[*].c", 5) }), "an array is named by its path with the earlier positions generalized", "");
        Program.Check(SelectionQuestion.HasChoice(Unit("x", new[] { "a", "b" }, new[] { "r[0].l[0]", "r[1].l[1]" }), assets, null), "a path with several levels of array can be cut", "");
        Program.Check(SelectionQuestion.HasChoice(u, assets, null) && !SelectionQuestion.HasChoice(Unit("y", new[] { "a" }), assets, null), "a unit over assets whose field changes can be cut; a bare one cannot", "");
        Program.Check(SelectionQuestion.NamesLanguage("en") && SelectionQuestion.NamesLanguage("English") && SelectionQuestion.NamesLanguage("en-US") && SelectionQuestion.NamesLanguage("zh_CN") && !SelectionQuestion.NamesLanguage("hello") && !SelectionQuestion.NamesLanguage(""),
            "a value names a language by its name, its code, or a code with a region", "");
        Program.Check(SelectionQuestion.LanguageCut(u, new[] { u }, assets)?.StartsWith("asset field m_Locale") == true && SelectionQuestion.LanguageCut(Unit("z", new[] { "a" }), Array.Empty<GameUnit>(), assets) is null,
            "a unit cut by language is known from its assets' values, with no question", SelectionQuestion.LanguageCut(u, new[] { u }, assets) ?? "(none)");

        string prompt = SelectionQuestion.Prompt(new RecordedFamily("Texts", new[] { "field:G.Row" }, "yes", "a table", "the languages", "its header"), "field:G.Row", "English", new[] { u }, new HashSet<string> { u.Id }, assets, null, 32768)!;
        Program.Check(prompt.StartsWith("Family: Texts\nHow it stores its texts: a table\nWhere English was seen: the languages — its header\n\nContainer: field:G.Row\nUnits:\nU1 | component: G.Row, field: Languages | 4 texts | samples: Hello ⏐ Bonjour ⏐ Salut ⏐ Hi\n")
                      && prompt.Contains("    array \"rows[*].Languages.Array\": 2 positions — [0] Hello (2 texts); [1] Bonjour (2 texts);\r\n") && prompt.Contains("    asset field \"m_Locale\": en (2 texts); fr (2 texts);\r\n"),
            "the question: the family's words, then each unit with its facts — arrays by position, fields that change", prompt.Replace("\n", " / "));
        Program.Check(SelectionQuestion.Prompt(new RecordedFamily("T", new[] { "c" }, "yes"), "c", "English", new[] { u }, new HashSet<string> { u.Id }, assets, null, 40) is null,
            "a question that does not fit the room a prompt may take is not asked, never cut", "");
    }
}
