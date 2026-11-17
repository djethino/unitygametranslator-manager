using System.Text.Json;
using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>The translation of a template, deduced from whole names a model wrote from their pieces. Every text here is invented.</summary>
internal static class TemplateInductionChecks
{
    private static RecipeTemplate Template(string key, params (string Name, string Field, string[] Values)[] lists)
    {
        var t = new RecipeTemplate { Key = key, Method = "Shop::Sell" };
        foreach (var (name, field, values) in lists) t.Lists[name] = new TemplateList { Field = field, Row = "r", Values = values.ToList() };
        return t;
    }

    private static readonly Dictionary<string, string> Pieces = new()
    {
        ["红"] = "Rouge", ["蓝"] = "Bleu", ["剑"] = "Épée", ["刀"] = "Couteau",
    };

    private static string? Translated(string entry) => Pieces.TryGetValue(entry, out var t) ? t : null;

    public static void Names()
    {
        Program.Section("Templates: the translation of a glued name, deduced from whole names");

        // an entry written otherwise in the name than as its line (a small letter) is a FORM of the entry, and the order of the pieces is the names'
        var asked = new List<(string Key, string System, string User)>();
        var wholes = new Dictionary<string, string> { ["红剑"] = "Épée rouge", ["蓝刀"] = "Couteau bleu" };
        var template = Template("[!L*a][!L*b]", ("a", "Item.color", new[] { "红", "蓝" }), ("b", "Item.kind", new[] { "剑", "刀" }));
        var done = TemplateInduction.Run(new[] { template }, "French", "Test Game", Translated, (key, system, user) => { asked.Add((key, system, user)); return wholes.GetValueOrDefault(key); }, (frame, note) => null);

        Program.Check(done.Lines.Count == 1 && done.Lines[0].Key == "[!L*a][!L*b]" && done.Lines[0].Value == "[!L*b] [!L*a:t0]",
            "the names put the kind first and write the colour in small letters: the template says it, the colour takes a form", string.Join(" | ", done.Lines.Select(l => l.Value)));
        Program.Check(done.Meta.Single().Value == new TemplateMeta("accepted", 2, 2) && done.Accepted == 1 && done.Refused == 0 && done.Asked == 2,
            "two names, both agree: the oracle accepts", done.Meta.Single().Value.ToString());
        Program.Check(done.Lists.By["a"].Forms["t0"].OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + "=" + p.Value).SequenceEqual(new[] { "红=rouge", "蓝=bleu" }),
            "each colour's form is what the names show of it", string.Join(", ", done.Lists.By["a"].Forms["t0"].Select(p => p.Key + "=" + p.Value)));
        Program.Check(asked[0].Key == "红剑" && asked[0].User.Contains("\n- \"Rouge\" (a)\n- \"Épée\" (b)\n", StringComparison.Ordinal) && asked[0].System.StartsWith("You write item names for a video game in French.\nThe video game \"Test Game\" builds this name in its code (Shop::Sell)", StringComparison.Ordinal),
            "the model is told the game, the method, each piece with its list, and writes the name from the pieces already translated", asked[0].User);

        // the file's shape: the colour's entry carries the form, the template's slot carries none
        var form = TemplateFileForm.Of(new[] { template }, done, k => Translated(k));
        string id = TemplateIds.Of("[!L*a][!L*b]");
        Program.Check(form.Templates.Single().Value == "[!L*b] [!L*a]" && form.Templates.Single().Oracle == "accepted"
                      && form.Entries["红"].Forms!.Single().Value == "rouge" && form.Entries["红"].Forms![0].Key == "f1"
                      && form.Entries["红"].Use!.Single().Key == id && form.Entries["红"].Use![0].Value.Form == "f1" && !form.Entries.ContainsKey("剑"),
            "the template's line has no form in its slots; the entry lists its writing once as f1 and says which template takes it", string.Join(" | ", form.Entries.Select(e => e.Key + ":" + e.Value.Forms?.Count)));

        // an entry whose form says the entry's own text takes the id `0`, never listed
        var same = TemplateFileForm.Of(new[] { template }, done, k => k == "红" ? "rouge" : Translated(k));
        Program.Check(same.Entries["红"].Forms is null && same.Entries["红"].Use![0].Value.Form == "0", "a form that is the entry's own line is `0`, and never listed", same.Entries["红"].Use![0].Value.Form ?? "");

        // no order holds more than half: refused, written all the same, said
        var split = new Dictionary<string, string> { ["红剑"] = "Épée rouge", ["蓝刀"] = "Bleu couteau" };
        var refused = TemplateInduction.Run(new[] { Template("[!L*a][!L*b]", ("a", "Item.color", new[] { "红", "蓝" }), ("b", "Item.kind", new[] { "剑", "刀" })) }, "French", "Test Game", Translated,
            (key, system, user) => split.GetValueOrDefault(key), (frame, note) => null);
        Program.Check(refused.Meta.Single().Value.Oracle == "refused" && refused.Lines.Count == 1 && refused.Report.Any(r => r.Contains("no order holds the majority (1 of 2)", StringComparison.Ordinal)),
            "no order holds the majority: refused and said, the template still written", string.Join(" | ", refused.Report));

        // a piece declined in the name is the entry's FORM: « rouges » is not « Rouge », the rest of the name is what the entry became
        var witness = TemplateWitnesses.Induce("Épée rouges", new Dictionary<string, string> { ["a"] = "Rouge", ["b"] = "Épée" });
        Program.Check(witness is not null && witness.Order.SequenceEqual(new[] { "b", "a" }) && witness.Shown["a"] == "rouges" && witness.Between.SequenceEqual(new[] { "", " ", "" }),
            "a declined piece is read as the rest of the name beside the pieces kept", witness is null ? "no witness" : string.Join("|", witness.Between));
        Program.Check(TemplateWitnesses.Induce("Lame", new Dictionary<string, string> { ["a"] = "Rouge", ["b"] = "Épée" }) is null
                      && TemplateWitnesses.Induce("Dagues rouges", new Dictionary<string, string> { ["a"] = "Rouge", ["b"] = "Dague" }) is null,
            "a name where no piece is found, or where two are declined, is no witness: only ONE piece may be the rest of the name", "");
        Program.Check(TemplateWitnesses.Induce("Dagues rouge", new Dictionary<string, string> { ["a"] = "Rouge", ["b"] = "Dague" })!.Shown["b"] == "Dagues",
            "a piece found inside a longer word is the entry declined, never the entry", "");

        // a whole name nobody could write, an entry with no translation: no name is made of it
        var silent = TemplateInduction.Run(new[] { template }, "French", "Test Game", k => k == "刀" ? null : Translated(k), (key, system, user) => wholes.GetValueOrDefault(key), (frame, note) => null);
        Program.Check(silent.Meta.Single().Value.Names == 1 && silent.Meta.Single().Value.Witnesses == 1, "an entry the file does not translate makes no name", silent.Meta.Single().Value.ToString());

        // a line the game shows whole: its frame translated once, each list slot sent as a text the game inserts
        var line = Template("购买[!L*a]", ("a", "Item.color", new[] { "红", "蓝" }));
        line.Line = true;
        string? frameSeen = null, noteSeen = null;
        var lined = TemplateInduction.Run(new[] { line }, "French", "Test Game", Translated, (key, system, user) => null, (frame, note) => { frameSeen = frame; noteSeen = note; return "Acheter [!STR*0]"; });
        Program.Check(frameSeen == "购买[!STR*0]" && noteSeen == "- [!STR*0] holds one name of a list of 2, for example: Rouge, Bleu"
                      && lined.Lines.Single().Value == "Acheter [!L*a]" && lined.Meta.Single().Value.Oracle == "line",
            "a line's frame is asked once, its slots sent as texts the game inserts, then put back as the slots", noteSeen ?? "");
        var lost = TemplateInduction.Run(new[] { line }, "French", "Test Game", Translated, (key, system, user) => null, (frame, note) => "Acheter");
        Program.Check(lost.Lines.Count == 0 && lost.Meta.Single().Value.Oracle == "refused", "an answer that lost its slot is refused: no line", "");

        // the file: the entry carries its form, the template has its line and its oracle, the text the template answers whole is not written, the lists keep the entries
        var header = new ColdFileHeader("Test Game", null, "Chinese", "French", "00000000-0000-4000-8000-000000000000");
        var answers = new Dictionary<string, string>(StringComparer.Ordinal) { ["红"] = "Rouge", ["蓝"] = "Bleu", ["剑"] = "Épée", ["刀"] = "Couteau", ["红剑"] = "Une épée rouge", ["Hello"] = "Bonjour" };
        var file = ColdFile.Assemble(header, new[] { "Hello", "红", "蓝", "剑", "刀", "红剑" }, answers, Array.Empty<GlossaryTerm>(), new[] { template }, Array.Empty<string>(), Array.Empty<PlayerVariable>(), done);
        var written = file.Lines.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        Program.Check(!written.ContainsKey("红剑") && file.Skipped.Any(s => s.Key == "红剑" && s.Why.StartsWith("a template answers it whole", StringComparison.Ordinal)),
            "a text the template answers whole is left to the template: the name is written once", string.Join(" | ", file.Skipped.Select(s => s.Key + ": " + s.Why)));
        Program.Check(written["[!L*a][!L*b]"].Value == "[!L*b] [!L*a]" && written["[!L*a][!L*b]"].Oracle == "accepted" && written["红"].Forms!.Single().Value == "rouge" && written["红"].Use!.Single().Key == id
                      && written["Hello"].Forms is null && file.Format == 2,
            "the file holds the template's line with its oracle, the entry's form and what the template takes from it; a text no template touches holds none", file.Json);
        using var json = JsonDocument.Parse(file.Json);
        Program.Check(json.RootElement.GetProperty("_lists").GetProperty("lists").GetProperty("a").GetProperty("values").GetArrayLength() == 2 && json.RootElement.GetProperty("_lists").GetProperty("lists").GetProperty("b").GetProperty("field").GetString() == "Item.kind",
            "the lists keep their entries and the field they come from", "");

        // a key matched whole, and a name made of repeated entries
        var matcher = TemplateWitnesses.Matcher("[!L*a][!L*b]", done.Lists.By)!;
        Program.Check(matcher.IsMatch("红剑") && !matcher.IsMatch("红") && !matcher.IsMatch("红剑x") && TemplateWitnesses.Matcher("[!L*a][!T*0]", done.Lists.By) is null,
            "a template's key matches a text whole, over its lists; an open slot matches nothing", "");
        Program.Check(TemplateKeys.IsFreeName("[!L*f][!L*g*]") && !TemplateKeys.IsFreeName("[!L*f][!L*g]") && !TemplateKeys.IsFreeName("[!L*f]x[!L*g*]"), "a free name is slots only, one of them repeated", "");
    }
}
