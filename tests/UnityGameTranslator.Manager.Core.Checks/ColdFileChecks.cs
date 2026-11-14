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
        var read = ColdFile.Assemble(Header, keys, answers, templates, new[] { "{p3}", "#Name#" }, Array.Empty<PlayerVariable>());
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
            new[] { Template("[!L*Missing] x", false) }, Array.Empty<string>(), Array.Empty<PlayerVariable>());
        Program.Check(orphan.Skipped.Any(s => s.Key == "[!L*Missing] x" && s.Why.StartsWith("slot-list-missing", StringComparison.Ordinal)),
            "a line the socle refuses is left out with the socle's own code", string.Join(" | ", orphan.Skipped.Select(s => s.Why)));

        // a token the socle refuses stops the file: nothing is handed over that it would refuse
        bool threw = false;
        try { ColdFile.Assemble(Header, keys, answers, templates, new[] { "bad [!token" }, Array.Empty<PlayerVariable>()); }
        catch (InvalidOperationException) { threw = true; }
        Program.Check(threw, "a game token that holds a marker stops the assembly", "");

        var withVariable = ColdFile.Assemble(Header, new[] { "Hello" }, answers, Array.Empty<RecipeTemplate>(), Array.Empty<string>(), new[] { new PlayerVariable(0, "heroName", "Game", "current.heroName") });
        using var vdoc = JsonDocument.Parse(withVariable.Json);
        Program.Check(vdoc.RootElement.GetProperty("_variables")[0].GetProperty("path").GetString() == "current.heroName" && vdoc.RootElement.GetProperty("_game").GetProperty("steam_id").ValueKind == JsonValueKind.Null,
            "the variables the player fills are the file's `_variables`; a game with no Steam id says null", vdoc.RootElement.GetProperty("_variables").ToString());
    }
}
