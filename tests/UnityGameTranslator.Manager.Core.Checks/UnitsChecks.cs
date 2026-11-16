using UnityGameTranslator.Manager.Core.GameFiles;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>
/// What a game's files say about WHERE a text lives: the order the files are met in, the way a document or a table is cut
/// into texts, and the units those texts form. Every text here is invented for the check.
///
/// 🔴 Why: the questions put to a model quote the first texts of a unit and a sample spread over it, and name the place
/// by its unit — the order and the places are part of the question. The proof against the prototype is on real games
/// (the comparison bench); these checks hold the rules on pieces small enough to read.
/// </summary>
internal static class UnitsChecks
{
    public static void FileOrder()
    {
        Program.Section("The order a game's files are met in");

        string root = Path.Combine(Path.GetTempPath(), "ugt-check-order-" + Guid.NewGuid().ToString("N"));
        try
        {
            foreach (var f in new[] { "a.txt", "B.txt", "c.txt", "Zeta/z.txt", "alpha/a.txt", "alpha/inner/i.txt", "Beta/b.txt" })
            {
                var path = Path.Combine(root, f.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, "x");
            }
            var order = GameFileOrder.Files(root).Select(p => Path.GetRelativePath(root, p).Replace('\\', '/')).ToList();
            Program.Check(order.SequenceEqual(new[] { "a.txt", "B.txt", "c.txt", "alpha/a.txt", "Beta/b.txt", "Zeta/z.txt", "alpha/inner/i.txt" }),
                "a folder's files by name without regard to case, then its subfolders in turn, their own subfolders after", string.Join(" ", order));
        }
        finally { Directory.Delete(root, true); }

        // Names with letters beyond ASCII, the Turkish i's among them: one order on every system, no culture asked.
        string accents = Path.Combine(Path.GetTempPath(), "ugt-check-order2-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(accents);
            // (a file system that ignores case holds i.txt and I.txt as one file: the case-only ties are tried on the comparison itself)
            var names = new[] { "\u0131.txt", "\u0130.txt", "i.txt", "\u00E9.txt", "\u00C4.txt", "\u00DF.txt", "a.txt", "B.txt" };
            foreach (var n in names) File.WriteAllText(Path.Combine(accents, n), "x");
            var order = GameFileOrder.Files(accents).Select(Path.GetFileName).ToList();
            var expected = new[] { "a.txt", "B.txt", "i.txt", "\u0131.txt", "\u00DF.txt", "\u00C4.txt", "\u00E9.txt", "\u0130.txt" };
            Program.Check(order.SequenceEqual(expected), "names beyond ASCII: by their capitals as Unicode gives them, whatever the runtime or the language",
                string.Join(" ", order.Select(n => string.Join("", n.Select(c => c < 128 ? c.ToString() : "\\u" + ((int)c).ToString("X4"))))));
        }
        finally { Directory.Delete(accents, true); }

        Program.Check(GameFileOrder.CompareNames("I.txt", "i.txt") < 0 && GameFileOrder.CompareNames("i.txt", "I.txt") > 0
                      && GameFileOrder.CompareNames("\u00C9.txt", "\u00E9.txt") < 0 && GameFileOrder.CompareNames("\u00E4.txt", "\u00C4.txt") > 0
                      && GameFileOrder.CompareNames("\u0131.txt", "i.txt") > 0 && GameFileOrder.CompareNames("\u0131.txt", "j.txt") < 0
                      && GameFileOrder.CompareNames("\u0130.txt", "z.txt") > 0 && GameFileOrder.CompareNames("\u00DF.txt", "sa.txt") > 0 && GameFileOrder.CompareNames("\u00DF.txt", "st.txt") < 0
                      && GameFileOrder.CompareNames("a.txt", "A.TXT") != 0,
            "names with the same capitals keep a fixed order (capital first); the dotless i goes with i (Unicode's rule, not Turkish), the dotted I stays apart, ß is Ss; no two names tie", "");
    }

    public static void Documents()
    {
        Program.Section("Texts of a document: by their place");

        var json = TextTables.JsonTexts("{\"items\":[{\"name\":\"Sword\",\"level\":1},{\"name\":\"Shield\"}],\"a b\":\"Spaced\",\"n\":5,\"deep\":{\"list\":[1,\"Two\"]}}");
        Program.Check(json is not null && json.Select(f => f.Concrete).SequenceEqual(new[] { "items[0].name", "items[1].name", "['a b']", "deep.list[1]" }),
            "a string's concrete path: names, positions in arrays (numbers count), a name with a space in brackets", string.Join(" | ", json?.Select(f => f.Concrete) ?? new[] { "(not JSON)" }));
        Program.Check(json is not null && json[0].General == "items[*].name" && json[1].General == "items[*].name" && json[3].General == "deep.list[*]",
            "the general path replaces each position: the unit is the place, not the position", string.Join(" | ", json?.Select(f => f.General) ?? new[] { "" }));
        Program.Check(json is not null && json.Select(f => f.Value).SequenceEqual(new[] { "Sword", "Shield", "Spaced", "Two" }), "in the order of the document", "");

        // a name inside `['…']` is written as Newtonsoft writes it: a save file whose keys hold an apostrophe names its units that way in the prototype's inventory
        var quoted = TextTables.JsonTexts("{\"You're nervous\":\"a\",\"back\\\\slash\":\"b\",\"line\\nbreak\":\"c\",\"plain\":\"d\"}");
        Program.Check(quoted is not null && quoted.Select(f => f.Concrete).SequenceEqual(new[] { @"['You\'re nervous']", @"['back\\slash']", @"['line\nbreak']", "plain" }),
            "a name with an apostrophe, a backslash or a line break is escaped inside the brackets, as the prototype's paths are", string.Join(" | ", quoted?.Select(f => f.Concrete) ?? new[] { "(not JSON)" }));

        var root = TextTables.JsonTexts("[\"one\",[\"two\"],{\"k\":\"three\"}]");
        Program.Check(root is not null && root.Select(f => f.Concrete).SequenceEqual(new[] { "[0]", "[1][0]", "[2].k" }), "a document that opens with an array: paths start with the position", string.Join(" | ", root?.Select(f => f.Concrete) ?? new[] { "" }));

        var lenient = TextTables.JsonTexts("// a note\n{\"a\":\"kept\",}");
        Program.Check(lenient is not null && lenient.Count == 1 && lenient[0].Value == "kept", "a comment and a comma before the closing bracket are read past", lenient?.Count.ToString() ?? "(not JSON)");
        Program.Check(TextTables.JsonTexts("12345")!.Count == 0, "a document that is only a number is a document with no text (not lines to cut)", "");
        Program.Check(TextTables.JsonTexts("Just a line of dialogue.") is null && TextTables.JsonTexts("{\"open\": ") is null, "what is no document says so", "");

        var xml = TextTables.XmlTexts("<entries><entry name=\"A\">First &amp; more</entry><entry name=\"B\">Second</entry><note>Hi</note></entries>");
        Program.Check(xml is not null && xml.Select(f => f.Concrete).SequenceEqual(new[] { "entries/entry[0]/@name", "entries/entry[0]/text()[0]", "entries/entry[1]/@name", "entries/entry[1]/text()[0]", "entries/note[0]/text()[0]" }),
            "an XML document: attributes and text nodes by place, positions within same-named siblings", string.Join(" | ", xml?.Select(f => f.Concrete) ?? new[] { "(not XML)" }));
        Program.Check(xml is not null && xml[1].Value == "First & more" && xml[1].General == "entries/entry/text()", "entities are decoded; the general path has no position", xml?[1].Value ?? "");
        Program.Check(TextTables.XmlTexts("not xml") is null && TextTables.XmlTexts("<broken>") is null, "what is no XML says so", "");
        Program.Check(TextTables.XmlTexts("<!DOCTYPE d [<!ENTITY x SYSTEM \"file:///does-not-exist\">]><d>&x;</d>") is null
                      || TextTables.XmlTexts("<!DOCTYPE d [<!ENTITY x SYSTEM \"file:///does-not-exist\">]><d>plain</d>") is { Count: 1 },
            "a document type is not processed: it cannot reach a file", "");
    }

    public static void Tables()
    {
        Program.Section("Texts of a table: the separator is what the lines share");

        var csv = TextTables.TableRows("id;name;text\n1;Sword;\"A sharp; old blade\"\n2;Shield;Round\n");
        Program.Check(csv is not null && csv.Count == 3 && csv[1].SequenceEqual(new[] { "1", "Sword", "A sharp; old blade" }), "the separator is the character most lines share, outside quotes", csv is null ? "(not a table)" : string.Join(" / ", csv.Select(r => string.Join("|", r))));
        Program.Check(TextTables.TableRows("One line only") is null, "a table has two lines at least", "");
        Program.Check(TextTables.TableRows("你好。\n再见。\n谢谢。") is null, "the character that closes every line is not a separator: prose is lines", "");
        var comment = TextTables.TableRows("# a comment line\na,b,c\n1,2,3\n4,5,6");
        var letters = TextTables.TableRows("Rat;Cat;Bat\nMat;Hat;Sat");
        Program.Check(letters is not null && letters.Count == 2 && letters[0].SequenceEqual(new[] { "Rat", "Cat", "Bat" }), "a letter, even one that comes back on every line, is never the separator", letters is null ? "(not a table)" : string.Join(" / ", letters.Select(r => string.Join("|", r))));
        Program.Check(comment is not null && comment.Count == 3, "lines with another count are left out (a comment)", comment?.Count.ToString() ?? "(not a table)");
    }

    public static void Units()
    {
        Program.Section("Units: what the game keeps together");

        var field = new InventorySource("field:Game.Item:name", false, null);
        field.Values.Add(new InventoryValue("level0/Sword/12:name", "Sword", 0));
        field.Values.Add(new InventoryValue("level0/Bow/13:name", "Bow", 1));
        var json = new InventorySource("textasset:data/Items", true, "{\"items\":[{\"name\":\"Axe\"},{\"name\":\"Pike\"}]}");
        var table = new InventorySource("file:texts.csv", true, "id,label\n1,Start\n2,Quit");
        var lines = new InventorySource("file:notes.txt", true, "Alpha\nBeta");
        var code = new InventorySource("code:Game.dll|call Game.Ui::Show", false, null);
        code.Values.Add(new InventoryValue("57", "Welcome", -1));

        var units = GameUnits.Of(new[] { field, json, table, lines, code });
        string[] ids = units.Select(u => u.Id).ToArray();
        Program.Check(ids.SequenceEqual(new[] { "field:Game.Item:name", "textasset:data/Items|items[*].name", "file:texts.csv|col0", "file:texts.csv|col1", "file:notes.txt", "code:Game.dll|call Game.Ui::Show" }),
            "a field is a unit; a document is cut by place; a table by column; a plain file is its lines", string.Join(" ; ", ids));

        var item = units[0];
        Program.Check(item.Texts.SequenceEqual(new[] { "Sword", "Bow" }) && item.Path.SequenceEqual(new[] { "name", "name" }) && item.Asset.SequenceEqual(new[] { 0, 1 }),
            "a field's path is what follows the colon, and its asset is kept", string.Join(",", item.Path));
        Program.Check(units[2].Texts.SequenceEqual(new[] { "id", "1", "2" }) && units[3].Path.SequenceEqual(new[] { "row0", "row1", "row2" }), "a table's rows are paths `row0…`, its header row included", string.Join(",", units[3].Path));
        Program.Check(units[4].Path.SequenceEqual(new[] { "line0", "line1" }), "lines are `line0…`", "");

        Program.Check(GameUnits.Container("field:Game.Item:name") == "field:Game.Item" && GameUnits.Container("textasset:data/Items|items[*].name") == "textasset:data/Items"
                      && GameUnits.Container("code:Game.dll|call X::Y") == "code:Game.dll" && GameUnits.Container("file:notes.txt") == "file:notes.txt",
            "the container is what holds a unit: the component, the file, the assembly", "");
        Program.Check(GameUnits.Location(units[0]) == "component: Game.Item, field: name"
                      && GameUnits.Location(units[1]) == "file: data/Items, path: items[*].name"
                      && GameUnits.Location(units[3]) == "file: texts.csv, table column 1, first cell: \"label\""
                      && GameUnits.Location(units[4]) == "file: notes.txt (its lines)"
                      && GameUnits.Location(units[5]) == "string literals of the code: Game.dll, used by: call Game.Ui::Show",
            "the place is written as the game names it", GameUnits.Location(units[3]));

        var record = new GameUnit { Id = "field:Game.Row:Languages" };
        foreach (var (t, p) in new[] { ("Hello", "rows[0].Languages.Array[0]"), ("Bonjour", "rows[0].Languages.Array[1]"), ("Hi", "rows[1].Languages.Array[0]"), ("Salut", "rows[1].Languages.Array[1]") })
        { record.Texts.Add(t); record.Path.Add(p); record.Last.Add(p.Substring(p.LastIndexOf('['))); record.Asset.Add(-1); }
        var split = record.SplitByLast();
        Program.Check(split is not null && split.Count == 2 && split[0].Texts.SequenceEqual(new[] { "Hello", "Hi" }) && split[1].Id == "field:Game.Row:Languages|[1]",
            "a record that holds a text per language is split by its last position", split is null ? "(not split)" : string.Join(" ; ", split.Select(u => u.Id)));
        Program.Check(new GameUnit { Id = "x", Texts = { "a" }, Last = { "" }, Path = { "a" }, Asset = { -1 } }.SplitByLast() is null, "no last position: nothing to split", "");
        var mixed = new GameUnit { Id = "y", Texts = { "a", "b" }, Last = { "[0]", "" }, Path = { "p[0]", "q" }, Asset = { -1, -1 } };
        Program.Check(mixed.SplitByLast() is null, "one text with no position among others: not a record of versions, nothing is split", "");
    }
}
