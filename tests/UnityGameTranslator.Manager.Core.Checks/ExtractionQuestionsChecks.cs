using System.Security.Cryptography;
using System.Text;
using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.Extraction.Questions;
using UnityGameTranslator.Manager.Core.GameFiles;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>
/// The questions put to a model, and the replay of the answers recorded for them. Every text here is invented.
///
/// 🔴 Why: a recorded answer is good only for the question it answered, to the character; a question that is not in the
/// record must stop the replay and show WHY (the whole question, the nearest recorded one, the first difference), or the
/// next person guesses; and the record is the prototype's, which must never be changed.
/// </summary>
internal static class ExtractionQuestionsChecks
{
    public static void Record()
    {
        Program.Section("Recorded answers: found to the character, missing said whole");

        string folder = Path.Combine(Path.GetTempPath(), "ugt-check-record-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, "route-three.byquestion.json");
            // the prototype wrote the lines of a question with CRLF on Windows
            File.WriteAllText(path, "{\"Where it is\\r\\nwhat it holds\\r\\n- one\":[\"all\",\"all\"],\"Where it is\\r\\nwhat it holds\\r\\n- two\":[\"some\",\"none\",\"none\"]}");
            var before = SHA256.HashData(File.ReadAllBytes(path));

            var record = RecordedAnswers.ReadAnswers(path);
            Program.Check(record.Count == 2 && record.WithCrLf == 2, "the answers are read, and the questions written with CRLF are counted", $"{record.Count} / {record.WithCrLf}");
            Program.Check(record.TryGet("Where it is\nwhat it holds\n- one", out var one) && one.SequenceEqual(new[] { "all", "all" }), "a question written with LF finds the one recorded with CRLF", "");

            var missing = Assert.Throws<QuestionNotRecorded>(() => record.Get("Where it is\nwhat it holds\n- three"));
            Program.Check(missing is not null && missing.Message.Contains("- three") && missing.Message.Contains("- two") && missing.Message.Contains("line 3, column 4"),
                "a question that is not recorded stops the replay: shown whole, with the nearest recorded one (the longest start in common) and where they first differ", missing?.Message.Replace("\n", " / ") ?? "(nothing thrown)");
            Program.Check(missing is not null && missing.CommonLength == "Where it is\nwhat it holds\n- t".Length && missing.Message.Contains("U+0068") && missing.Message.Contains("U+0077"),
                "the first different character is named, with its code, on both sides", missing?.CommonLength.ToString() ?? "");

            var none = RecordedAnswers.ReadAnswers(WriteEmpty(folder));
            var nothing = Assert.Throws<QuestionNotRecorded>(() => none.Get("anything"));
            Program.Check(nothing is not null && nothing.Message.Contains("nothing is recorded"), "an empty record says so", nothing?.Message ?? "");

            Program.Check(before.SequenceEqual(SHA256.HashData(File.ReadAllBytes(path))), "the record is read and never changed", "");

            Program.Check(RoutingAnswer.Of(new[] { "all", "all" }) == "all" && RoutingAnswer.Of(new[] { "all", "none", "none" }) == "none"
                          && RoutingAnswer.Of(new[] { "all", "some", "none" }) == "all" && RoutingAnswer.Of(new[] { "some", "none" }) is null && RoutingAnswer.Of(new[] { "some" }) is null,
                "the answer is the majority; a three-way tie keeps more; two that differ without a third say nothing", "");

            // a question is sent with the line ends the prototype's answers were measured with: LF where its words hold one, CR LF between the lines of its list
            string asked = RoutingQuestion.Of("English", new Place { Location = "a field", Texts = new List<string> { "One text.", "Another text." } });
            Program.Check(asked == "How many of these texts are written in English?\n\nWhere the game keeps them: a field\r\nHow many: 2 texts, 2 different\r\nSome of its texts, one per line:\r\n- One text.\r\n- Another text.",
                "a routing question is written to the character as the prototype wrote it, line ends included: with LF alone the same model answers other places differently", asked.Replace("\r", "<CR>").Replace("\n", "<LF>"));
            string shaped = ShapingQuestion.Facts(Unit("field:G.C:f", "One text.", "Another text."));
            Program.Check(shaped == "Where the game keeps them: component: G.C, field: f (2 texts)\nPieces that end many texts: \"text.\" (2)\r\nTexts as stored:\r\n  One text.\r\n  Another text.\r\n",
                "the facts of a formatting question too: LF after the place, CR LF after each line of its list", shaped.Replace("\r", "<CR>").Replace("\n", "<LF>"));
        }
        finally { Directory.Delete(folder, true); }
    }

    private static string WriteEmpty(string folder)
    {
        string path = Path.Combine(folder, "empty.byquestion.json");
        File.WriteAllText(path, "{}");
        return path;
    }

    private static GameUnit Unit(string id, params string[] texts) => new GameUnit
    {
        Id = id, Texts = texts.ToList(), Path = texts.Select((_, i) => "p" + i).ToList(), Last = texts.Select(_ => "").ToList(), Asset = texts.Select(_ => -1).ToList(),
    };

    public static void Routing()
    {
        Program.Section("The routing question: where, how many, a sample one per line");

        var column = new Place
        {
            Id = "textasset:f/Items|col1",
            Location = "file: f, table column 1, first cell: \"name\"",
            Texts = { "name", "Sword", "Shield", "Axe" },
            Paths = { "row0", "row1", "row2", "row3" },
        };
        Program.Check(RoutingQuestion.Of("English", column) ==
            "How many of these texts are written in English?\n\nWhere the game keeps them: file: f, table column 1, first cell: \"name\"\r\nHow many: 4 texts, 4 different\r\nSome of its texts, one per line:\r\n- Sword\r\n- Shield\r\n- Axe",
            "a column's header cell is not a text of the column; the rest, one per line", RoutingQuestion.Of("English", column).Replace("\n", " / "));

        var many = new Place { Id = "field:G.C:x", Location = "component: G.C, field: x", NextTo = "on the same objects as its 20 texts: G.D on 3 (k: v);" };
        for (int i = 0; i < 20; i++) { many.Texts.Add("text " + i); many.Paths.Add("p" + i); }
        string body = RoutingQuestion.Body(many);
        Program.Check(body.Contains("Next to them: on the same objects as its 20 texts: G.D on 3 (k: v);\r\n") && body.Contains("- text 0\r\n- text 2\r\n- text 5\r\n- text 7\r\n- text 10\r\n- text 12\r\n- text 15\r\n- text 17"),
            "eight texts spread over the place, and what sits next to it", body.Replace("\n", " / "));

        var copied = new Place { Id = "textasset:f|a", Location = "file: f, path: a", Texts = { "Sword", "Shield", "Axe" }, Paths = { "x", "y", "z" } };
        copied.Versions.Add(new List<string?> { "Epee", null, "Hache" });
        string apart = RoutingQuestion.Body(copied);
        Program.Check(apart.EndsWith("- Axe\r\n\r\nFor comparison only: the game stores the same records in 1 other file(s), in another script. They are NOT texts of this place.\r\n- Sword: Epee\r\n- Axe: Hache"),
            "the other copies of a file come APART, after the texts, said not to be texts of this place", apart.Replace("\n", " / "));

        var instruction = RoutingInstruction.Of("Space Game", "English", "French");
        Program.Check(instruction.Contains("the video game \"Space Game\" from English into French") && RoutingInstruction.Of(null, "English", "French").Contains("a video game from English"),
            "the instruction names the game, the two languages and the three answers", "");
        Program.Check(instruction.Contains("- all:") && instruction.Contains("- some:") && instruction.Contains("- none:") && instruction.EndsWith("Answer only all, some or none."), "all, some, none", "");

        var index = RoutingQuestion.VersionsIndex(new[] { Unit("textasset:L#2|items[*].n", "a"), Unit("textasset:L|items[*].n", "b"), Unit("textasset:Other|x", "c") });
        Program.Check(index.Count == 1 && index["textasset:L|items[*].n"].Count == 2, "the copies of a file (`name#2` is a copy of `name`) are found by their number-free id", string.Join(",", index.Keys));
        // The routing of whole units, replayed from a record: the copy of a file answered "some" beside a copy answered "all" is left out.
        string folder = Path.Combine(Path.GetTempPath(), "ugt-check-route-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(folder);
            var english = Unit("textasset:L|items[*].n", "Sword", "Shield");
            var copy = Unit("textasset:L#2|items[*].n", "Epee", "Bouclier");
            var other = Unit("textasset:Ids|x", "id_1", "id_2");
            var absent = Unit("textasset:New|x", "Bow");
            var all = new List<GameUnit> { english, copy, other, absent };
            string Q(GameUnit u) => RoutingQuestion.Of("English", RoutingQuestion.PlaceOf(u, null, RoutingQuestion.VersionsIndex(all)));
            string Json(string answers, GameUnit u) => System.Text.Json.JsonSerializer.Serialize(Q(u)) + ":" + answers;
            string path = Path.Combine(folder, "route-three.byquestion.json");
            File.WriteAllText(path, "{" + string.Join(",", new[] { Json("[\"all\",\"all\"]", english), Json("[\"some\",\"some\"]", copy), Json("[\"none\",\"none\",\"none\"]", other) }) + "}");
            var routed = ExtractionReplay.Route(all, all, null, "English", RecordedAnswers.ReadAnswers(path));
            Program.Check(routed.Answers["textasset:L|items[*].n"] == "all" && routed.Answers["textasset:L#2|items[*].n"] == "copy" && routed.Answers["textasset:Ids|x"] == "none",
                "the copy of a file answered some beside the copy answered all is left out; the others keep their answer", string.Join(", ", routed.Answers.Select(p => p.Key + "=" + p.Value)));
            Program.Check(routed.Kept(english.Id) && !routed.Kept(copy.Id) && !routed.Kept(other.Id) && routed.Why(copy.Id, "English") == "a copy beside the English one" && routed.Why(english.Id, "English") == "kept",
                "all goes on, a copy and none do not, each with the reason the next steps are told", "");
            Program.Check(routed.Missing.Count == 1 && routed.Missing[0].Asked.Contains("Bow") && !routed.Answers.ContainsKey(absent.Id),
                "a unit whose question is not recorded is not answered: the replay shows it, it asks no one", routed.Missing.Count.ToString());
        }
        finally { Directory.Delete(folder, true); }

                // a mark belongs to the script of the letter it follows: Devanagari vowel signs are Devanagari, an accent is Latin
        string devanagari = "ab " + "\u0915\u0940\u0924\u093F";   // क ी त ि: two consonants, two vowel signs
        string accented = "e\u0301e\u0301e\u0301 \u4E16";
        Program.Check(TextScripts.Main(devanagari) == "Deva" && TextScripts.Main("\u0915\u0940") == "Deva" && TextScripts.Main(accented) == "Latn" && TextScripts.Main("\u0301") is null,
            "a combining mark counts for the script of the letter it follows: a text of consonants and vowel signs is mostly Devanagari, not a tie with two Latin letters", TextScripts.Main(devanagari) ?? "(none)");
        Program.Check(TextScripts.Main("Hello world 世界") == "Latn" && TextScripts.Main("世界你好 ab") == "Hani" && TextScripts.Main("123 !?") is null,
            "the script of a text is the one most of its letters are in; none when it has no letter", "");
    }

    public static void Objects()
    {
        Program.Section("What sits on the same objects, and the panel a label belongs to");

        var label = new InventorySource("field:Game.Label:text", false, null);
        label.Values.Add(new InventoryValue("level0/A/5:text", "Start", 0));
        label.Values.Add(new InventoryValue("level0/B/6:text", "Quit", 1));
        var loc = new InventorySource("field:Game.Loc:key", false, null);
        loc.Values.Add(new InventoryValue("level0/C/7:key", "MENU_START", 2));
        KeyValuePair<string, string> P(string k, string v) => new(k, v);
        var assets = new List<IReadOnlyList<KeyValuePair<string, string>>>
        {
            new[] { P("m_GameObject.m_FileID", "0"), P("m_GameObject.m_PathID", "10") },   // Start, on object 10
            new[] { P("m_GameObject.m_FileID", "0"), P("m_GameObject.m_PathID", "11") },   // Quit, on object 11
            new[] { P("m_GameObject.m_FileID", "0"), P("m_GameObject.m_PathID", "10") },   // the key, on object 10 as well
        };
        var tree = new SceneTreeFile("level0", null, new Dictionary<long, long> { [10] = 12, [11] = 12 });
        var world = new SceneObjects(new[] { label, loc }, assets, new[] { tree });

        var unit = new GameUnit { Id = label.Id, Texts = { "Start", "Quit" }, Path = { "text", "text" }, Last = { "", "" }, Asset = { 0, 1 } };
        Program.Check(world.Neighbours(unit).SequenceEqual(new[] { ("Game.Loc", 1, (string?)"key: MENU_START") }),
            "the component of another class on the same object is a neighbour, with one of its texts", string.Join(",", world.Neighbours(unit).Select(n => n.Class)));
        Program.Check(world.Line(unit, 400) == "on the same objects as its 2 texts: Game.Loc on 1 (key: MENU_START);", "its line of facts", world.Line(unit, 400) ?? "(none)");
        Program.Check(world.Line(unit, 20) == "on the same objects as its 2 texts: …", "within the room it is given, an ellipsis says what is left out", world.Line(unit, 20) ?? "(none)");
        Program.Check(world.HasNeighbour(0) && !world.HasNeighbour(1) && world.Carries(0, "Game.Loc") && world.ClassOf(1) == "Game.Label", "who carries what", "");
        Program.Check(world.Panel(0, _ => true).SequenceEqual(new[] { 2 }), "the panel of a label: the texts on its own object, when another one is there", string.Join(",", world.Panel(0, _ => true)));
        Program.Check(world.Panel(0, m => m == 1).Count == 0, "a group found only at the top of the tree is the whole scene, not a panel", "");
    }

    public static void Families()
    {
        Program.Section("The families question: what each container shows, and the windows");

        GameUnit Unit(string id, params string[] texts) => new GameUnit { Id = id, Texts = texts.ToList(), Path = texts.Select((_, i) => "p" + i).ToList(), Last = texts.Select(_ => "").ToList(), Asset = texts.Select(_ => -1).ToList() };
        var units = new List<GameUnit>
        {
            Unit("textasset:t|col1", "label", "Start", "Quit"),
            Unit("textasset:t|col0", "id", "1", "2"),
            Unit("field:G.C:name", "One", "Two", "Three"),
            Unit("field:G.C:desc", "A long description"),
            Unit("code:G.dll|call G::Show", "Hello", "World"),
            Unit("code:G.dll|call G::Log", "Done"),
            Unit("code:Plain.dll", "x"),
        };
        var containers = HypothesesQuestion.Of(units);
        Program.Check(containers.CodeByUse.Select(c => c.Name).SequenceEqual(new[] { "code:G.dll" }) && containers.Others.Select(c => c.Name).SequenceEqual(new[] { "code:Plain.dll", "field:G.C", "textasset:t" }),
            "containers in the order of their names; a code assembly split by use is asked alone", string.Join(",", containers.Others.Select(c => c.Name)));

        string table = HypothesesQuestion.Facts("textasset:t", containers.Others[2].Units, 5000, null);
        Program.Check(table == "textasset:t — table, 2 columns, 6 cells; columns with their first cells: col0 [id | 1], col1 [label | Start]", "a table: every column in order, with its first cells", table);

        string plain = HypothesesQuestion.Facts("field:G.C", containers.Others[1].Units, 5000, null);
        Program.Check(plain == "field:G.C — 2 units, 4 texts; first texts: One ⏐ Two ⏐ Three; units, with two of their texts:\n  name (3) [One | Two]\n  desc (1) [A long description]", "any other container: its units with two texts each, the largest first", plain.Replace("\n", " / "));

        string code = HypothesesQuestion.Facts("code:G.dll", containers.CodeByUse[0].Units, 5000, null);
        Program.Check(code == "code:G.dll — code, 2 uses, 3 texts; what uses its texts, with two of them:\n  call G::Show (2) [Hello | World]\n  call G::Log (1) [Done]", "a code assembly: what uses its texts", code.Replace("\n", " / "));
        Program.Check(HypothesesQuestion.Facts("field:G.C", containers.Others[1].Units, 70, null).EndsWith("\n  …"), "a container that does not fit in the room is cut with an ellipsis", "");
        Program.Check(HypothesesQuestion.CodeQuestion(code, "English") == code + "\n\nDoes this code hold text written in English that a player of the game reads?", "the question about a code assembly", "");

        // windows: no more than the room a prompt may take, every container once, in order
        var many = Enumerable.Range(0, 30).Select(i => ($"field:G.Class{i:D2}", new List<GameUnit> { Unit($"field:G.Class{i:D2}:name", "Some text of the class", "Another one") })).ToList();
        var windows = HypothesesQuestion.Windows(many, 400, null);
        double budget = 400 * 0.35;
        Program.Check(windows.Count > 1 && windows.SelectMany(w => w).Select(l => l.Substring(0, l.IndexOf(' '))).SequenceEqual(Enumerable.Range(1, 30).Select(i => "C" + i)),
            "containers are cut into windows, each once, in order, under ids C1, C2…", $"{windows.Count} windows");
        Program.Check(windows.All(w => w.Count == 1 || HypothesesQuestion.Tokens(string.Join("\n", w)) <= budget), "a window never holds more than the room a prompt may take (but for one container alone)", "");
    }
}

/// <summary>A small helper: the exception a call throws, or null.</summary>
internal static class Assert
{
    public static T? Throws<T>(Action call) where T : Exception
    {
        try { call(); }
        catch (T ex) { return ex; }
        return null;
    }
}
