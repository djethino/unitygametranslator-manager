using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.Extraction.Questions;
using UnityGameTranslator.Manager.Core.GameFiles;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>The families step: what a window's answer is read as, how the merge joins, and the whole step asked through its doors. Every text here is invented.</summary>
internal static class FamiliesChecks
{
    private sealed class Said<T> : IAnswers<T>
    {
        private readonly Func<string, T> _say;
        public Said(Func<string, T> say) { _say = say; }
        public List<string> Asked { get; } = new();
        public T Get(string question) { Asked.Add(question); return _say(question); }
    }

    private static GameUnit Unit(string id, params string[] texts) => new GameUnit
    {
        Id = id,
        Texts = texts.ToList(),
        Path = texts.Select((_, i) => "p" + i).ToList(),
        Last = texts.Select(_ => "").ToList(),
        Asset = texts.Select(_ => -1).ToList(),
    };

    private static string Family(string name, string[] members, string holds, string how = "stores", string where = "", string tells = "", string confirm = "") =>
        "{\"name\":\"" + name + "\",\"members\":[" + string.Join(",", members.Select(m => "\"" + m + "\"")) + "],\"how_it_stores_texts\":\"" + how + "\","
        + "\"holds_source_language_player_text\":\"" + holds + "\",\"where\":\"" + where + "\",\"what_tells_it\":\"" + tells + "\",\"what_would_confirm\":\"" + confirm + "\"}";

    public static void Reading()
    {
        Program.Section("Families: a window's answer read, and the merge");

        var names = new Dictionary<string, string> { ["C1"] = "file:a", ["C2"] = "file:b", ["C3"] = "file:c" };
        var read = Families.ReadWindow("{\"families\":[" + Family("Texts", new[] { " C1 ", "C2" }, "yes", where: "col 2", confirm: "look") + "," + Family("Ghost", new[] { "C9", "C3" }, "no") + "," + Family("Empty", new string[0], "unsure") + "]}", names);
        Program.Check(read.Unreadable is null && read.Families.Count == 3 && read.Families[0].Members.SequenceEqual(new[] { "file:a", "file:b" }) && read.Families[0].Holds == "yes"
                      && read.Families[0].Where == "col 2" && read.Families[0].Confirm == "look",
            "a window's families are read with their members named by the container, the short ids trimmed", string.Join(" | ", read.Families.Select(f => f.Name + ":" + string.Join(",", f.Members))));
        Program.Check(read.UnknownIds.SequenceEqual(new[] { "C9 (in Ghost)" }) && read.Families[1].Members.SequenceEqual(new[] { "file:c" }) && read.Families[2].Members.Count == 0,
            "an id no container has is NAMED and its member left out; a family left with no member is kept, not dropped", string.Join(", ", read.UnknownIds));
        var bad = Families.ReadWindow("not json at all", names);
        var wrongShape = Families.ReadWindow("{\"groups\":[]}", names);
        Program.Check(bad.Families.Count == 0 && bad.Unreadable is not null && wrongShape.Families.Count == 0 && wrongShape.Unreadable is not null,
            "an answer that is no JSON of the schema's shape gives no family and says why, whole", bad.Unreadable ?? "");

        // the merge
        var a = new RecordedFamily("A", new[] { "file:a", "file:b" }, "yes", "how a", "", "tells a", null, "confirm");
        var b = new RecordedFamily("B", new[] { "file:b", "file:c" }, "unsure", "how b", "where b", "", null, "");
        var c = new RecordedFamily("C", new[] { "file:d" }, "yes", "how a", "where b", "tells c", null, "confirm");
        var d = new RecordedFamily("D", new[] { "file:e" }, "no", "how d");
        var list = new[] { a, b, c, d };
        var merged = Families.Merge(list, "{\"groups\":[{\"name\":\"Same\",\"ids\":[\"F3\",\"F1\",\"F9\"]},{\"name\":\"Again\",\"ids\":[\"F1\",\"F2\"]},{\"name\":\"Nothing\",\"ids\":[\"F9\"]}]}", out var unreadable);
        Program.Check(unreadable is null && merged.Count == 3 && merged[0].Name == "Same" && merged[0].MergedFrom == 2 && merged[0].Parts!.SequenceEqual(new[] { c, a })
                      && merged[0].Members.SequenceEqual(new[] { "file:d", "file:a", "file:b" }) && merged[0].Holds == "yes",
            "a group is one family holding its parts whole, in the group's order; its members are the parts' without repeats; it holds what its parts hold", string.Join(" | ", merged.Select(f => f.Name)));
        Program.Check(merged[0].How == "how a" && merged[0].Where == "where b" && merged[0].WhatTells == "tells c / tells a" && merged[0].Confirm == "confirm",
            "descriptions are joined with ' / ' without repeating, and an empty where or what-tells is left out", $"{merged[0].How} | {merged[0].Where} | {merged[0].WhatTells}");
        Program.Check(merged[1].Name == "Again" && merged[1].Parts!.SequenceEqual(new[] { b }) && merged[1].Holds == "unsure" && merged[2] == d,
            "a family already in a group stays there (the second group keeps only what is left), an id no family has is ignored, a group left with no part is dropped, and a family nobody named stays as it was, after the groups", string.Join(" | ", merged.Select(f => f.Name)));
        // 🔴 a group whose parts disagree on holding a player's text is no family: its parts stay apart, each with its own answer, and it is named (§19)
        var refused = new List<string>();
        var apart = Families.Merge(list, "{\"groups\":[{\"name\":\"Standalone\",\"ids\":[\"F3\",\"F4\"]}]}", out var whyApart, refused);
        Program.Check(whyApart is null && apart.Count == 4 && apart.Contains(c) && apart.Contains(d) && c.Holds == "yes" && d.Holds == "no" && refused.Count == 1 && refused[0].Contains("Standalone", StringComparison.Ordinal),
            "a group of a family that holds a player's text and one that does not is refused: each keeps its own answer, and the refusal is named", string.Join(" | ", refused));
        var unchanged = Families.Merge(list, "oops", out var why);
        Program.Check(unchanged.SequenceEqual(list) && why is not null, "a merge that cannot be read leaves the families as found, and says so", why ?? "");
        string user = Families.MergeUser(new[] { new RecordedFamily("A", new[] { "x" }, "yes", "line one\nline two " + new string('z', 300)) });
        Program.Check(user.StartsWith("F1 | A | line one line two z", StringComparison.Ordinal) && user.Length == "F1 | A | ".Length + 220 + 1 && user.EndsWith("…", StringComparison.Ordinal),
            "the merge is shown each family as `F1 | name | how`, the line breaks gone and the how cut to 220 characters", user.Length.ToString());
        Program.Check(Families.OfCode("code:X.dll", true) is { Holds: "yes", Members.Count: 1 } && Families.OfCode("code:Y.dll", false).Holds == "no", "a code assembly's answer is a family of one member", "");
        Program.Check(System.Text.Json.JsonDocument.Parse(HypothesesQuestion.Schema).RootElement.GetProperty("properties").GetProperty("families").GetProperty("items").GetProperty("required").GetArrayLength() == 7
                      && System.Text.Json.JsonDocument.Parse(HypothesesQuestion.MergeSchema).RootElement.GetProperty("required")[0].GetString() == "groups",
            "the two schemas are the ones the prototype sent", "");
    }

    public static void Step()
    {
        Program.Section("Families: the whole step through its doors");

        // three containers, so a window each at this size, and a code assembly asked alone
        var units = new List<GameUnit>
        {
            Unit("textasset:a.json|items[*].name", "Sword of dawn and the long road home", "Shield of the old kings"),
            Unit("textasset:b.json|items[*].name", "Bow of the hunter in the deep green forest", "Quiver"),
            Unit("textasset:c.json|items[*].name", "Ring of the river under the mountain", "Cloak"),
            Unit("code:Game.dll|call Text::Set", "Hello player", "Press any key"),
        };
        var windows = new Said<string>(q =>
        {
            string who = q.Contains("a.json", StringComparison.Ordinal) ? "C1" : q.Contains("b.json", StringComparison.Ordinal) ? "C2" : "C3";
            return "{\"families\":[" + Family("Items " + who, new[] { who }, "yes", how: "a json " + who) + "]}";
        });
        var merge = new Said<string>(q => "{\"groups\":[{\"name\":\"Items\",\"ids\":[\"F1\",\"F2\"]}]}");
        var code = new Said<bool>(q => true);
        var found = Families.Of(units, "English", 300, null, windows, merge, code);

        Program.Check(found.Windows == 3 && windows.Asked.Count == 3 && code.Asked.Count == 1 && found.CodeAsked == 1 && merge.Asked.Count == 1 && merge.Asked[0].StartsWith("F1 | Items C1 | a json C1", StringComparison.Ordinal),
            "the code assembly is asked alone, the other containers in windows, and the windows' families are shown to the merge", $"windows {found.Windows}, window questions {windows.Asked.Count}, merge {merge.Asked.Count}");
        Program.Check(found.Families.Count == 3 && found.Families[0].Name == "Items" && found.Families[0].MergedFrom == 2 && found.Families[1].Name == "Items C3" && found.Families[2].Name == "code:Game.dll" && found.Families[2].Holds == "yes"
                      && found.Notes.Count == 0 && found.Missing.Count == 0,
            "the merged family comes first, the family nobody joined next, the code assemblies last", string.Join(" | ", found.Families.Select(f => f.Name)));

        // a window nobody could answer leaves its containers in no family and is said; the merge goes on with what there is
        var oneMissing = new Said<string>(q => q.Contains("b.json", StringComparison.Ordinal) ? throw new QuestionNotRecorded(q, "a record", null, 0, "") : "{\"families\":[" + Family("Items", new[] { q.Contains("a.json", StringComparison.Ordinal) ? "C1" : "C3" }, "yes") + "]}");
        var partial = Families.Of(units, "English", 300, null, oneMissing, merge, new Said<bool>(q => false));
        Program.Check(partial.Missing.Count == 1 && partial.Notes.Any(n => n.Contains("window", StringComparison.Ordinal)) && partial.Families.Count(f => f.Name == "Items") >= 1 && partial.Families.Last().Holds == "no",
            "a window nobody could answer is said and its containers are in no family; the step goes on, the code assembly answered no is a family that holds nothing", string.Join(" | ", partial.Notes));
        var nobodyCode = Families.Of(units, "English", 300, null, windows, merge, new Said<bool>(q => throw new QuestionNotRecorded(q, "a record", null, 0, "")));
        Program.Check(nobodyCode.Missing.Count == 1 && nobodyCode.Families.Last().Holds == "no" && nobodyCode.Notes.Any(n => n.Contains("code:Game.dll", StringComparison.Ordinal)),
            "a code assembly whose question nobody could answer is named, and counted as holding no text rather than invented", string.Join(" | ", nobodyCode.Notes));
    }

    private static string Whole(RecordedFamily f) => string.Join("|", f.Name, f.Holds, f.How, f.Where, f.WhatTells, f.Confirm, f.MergedFrom, string.Join(",", f.Members), f.Parts is null ? "" : string.Join(";", f.Parts.Select(Whole)));

    public static void Reusing()
    {
        Program.Section("Families: those of an earlier pass are kept, only the containers they do not know are asked");

        var units = new List<GameUnit>
        {
            Unit("textasset:a.json|items[*].name", "Sword of dawn and the long road home", "Shield of the old kings"),
            Unit("textasset:b.json|items[*].name", "Bow of the hunter in the deep green forest", "Quiver"),
            Unit("code:Game.dll|call Text::Set", "Hello player", "Press any key"),
        };
        string Answer(string q) => "{\"families\":[" + Family("Items", new[] { q.Contains("a.json", StringComparison.Ordinal) ? "C1" : "C2" }, "yes", how: "a json") + "]}";
        var merge = new Said<string>(q => "{\"groups\":[]}");
        var first = Families.Of(units, "English", 300, null, new Said<string>(Answer), merge, new Said<bool>(q => true));

        // the game gained a file: with the earlier families, ONE window is asked (the new container's), the code assembly and the two windows before are not
        units.Add(Unit("textasset:c.json|items[*].name", "Ring of the river under the mountain", "Cloak"));
        var windows = new Said<string>(q => "{\"families\":[" + Family("Rings", new[] { "C1" }, "yes", how: "a json") + "]}");
        var code = new Said<bool>(q => true);
        var kept = Families.Of(units, "English", 300, null, windows, merge, code, earlier: first.Families);
        Program.Check(windows.Asked.Count == 1 && windows.Asked[0].Contains("c.json", StringComparison.Ordinal) && !windows.Asked[0].Contains("a.json", StringComparison.Ordinal) && code.Asked.Count == 0,
            "only the container the earlier families do not know is asked: no window of the known ones, no code assembly", $"{windows.Asked.Count} windows, {code.Asked.Count} code questions");
        Program.Check(kept.Families.Take(first.Families.Count).SequenceEqual(first.Families) && kept.Families.Count == first.Families.Count + 1 && kept.Families[first.Families.Count].Name == "Rings",
            "the earlier families stay as they were, first, and the new container's family comes after them", string.Join(" | ", kept.Families.Select(f => f.Name)));

        // without them every window is asked again (what a pass over a changed game costs today)
        var again = new Said<string>(Answer);
        Families.Of(units, "English", 300, null, again, merge, new Said<bool>(q => true));
        Program.Check(again.Asked.Count == 3, "without the earlier families every container is asked again", again.Asked.Count.ToString());

        // on real files: pass 1 over two containers writes its families into the game's folder, pass 2 reads them and asks the third container alone
        string folder = Path.Combine(Path.GetTempPath(), "ugt-check-kept-" + Guid.NewGuid().ToString("N"));
        try
        {
            KeptFamilies.Write(folder, "model-a/none", "English", first.Families);
            var back = KeptFamilies.Read(folder, "model-a/none", "English");
            Program.Check(back is not null && back.Select(Whole).SequenceEqual(first.Families.Select(Whole)), "the families a pass kept are read back whole", back is null ? "(none)" : string.Join(" | ", back.Select(f => f.Name)));
            var secondPass = new Said<string>(q => "{\"families\":[" + Family("Rings", new[] { "C1" }, "yes", how: "a json") + "]}");
            var secondCode = new Said<bool>(q => true);
            Families.Of(units, "English", 300, null, secondPass, merge, secondCode, earlier: back);
            Program.Check(secondPass.Asked.Count == 1 && secondPass.Asked[0].Contains("c.json", StringComparison.Ordinal) && secondCode.Asked.Count == 0,
                "a second pass over a game that gained a container asks ONE window, read from the kept files", $"{secondPass.Asked.Count} windows, {secondCode.Asked.Count} code questions");
            Program.Check(KeptFamilies.Read(folder, "model-b/none", "English") is null && KeptFamilies.Read(folder, "model-a/none", "French") is null,
                "families found for another model, or for another language, are not taken up", "");
            SmartGameState.DeleteAnswers(folder, SmartOperations.Extraction);
            Program.Check(KeptFamilies.Read(folder, "model-a/none", "English") is null && !File.Exists(KeptFamilies.PathIn(folder)), "Reset of the game's answers deletes the kept families: the next pass asks every container", "");
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }
}
