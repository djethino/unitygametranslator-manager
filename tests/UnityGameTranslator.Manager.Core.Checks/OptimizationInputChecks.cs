using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>A translation file read as the entry of the optimization: lines by who stands behind them, the sections of the format 2, and a file that cannot be read refused in words. Invented texts only.</summary>
internal static class OptimizationInputChecks
{
    private const string Version1 = """
        {
          "_uuid": "u-1",
          "_game": { "name": "The Lantern Keeper", "steam_id": "123" },
          "Open the gate": { "v": "Ouvrir le portail", "t": "H", "i": 1 },
          "Gate": { "v": "Portail", "t": "A", "i": 2 },
          "Torch": "Torche",
          "Lamp": { "v": "", "t": "H", "i": 3 },
          "Start": { "v": "Démarrer", "t": "M" },
          "Reviewed": { "v": "Revu", "t": "V" }
        }
        """;

    private const string Version2 = """
        {
          "_engine_version": 2,
          "_uuid": "u-2",
          "_game": { "name": "The Lantern Keeper", "steam_id": null },
          "_source_language": "English",
          "_target_language": "French",
          "_variables": [ { "id": 1, "name": "hero", "class": "Player", "path": "Player.name" }, { "name": "no number" } ],
          "*Coin*": { "v": "*Pièce*", "t": "A", "i": 1, "term": true, "forms": { "f1": "Pièces" } },
          "Take a coin": { "v": "Prends une pièce", "t": "A", "i": 2 },
          "[!L*metal] sword": { "v": "Épée en [!L*metal]", "t": "A", "i": 3, "oracle": "line" },
          "_lists": { "lists": { "metal": { "values": ["Iron", "Steel"], "join": " " }, "bad": { "values": [1] } }, "tokens": ["#Name#", "#Name#", ""] }
        }
        """;

    public static void Reading()
    {
        Program.Section("The optimization reads a translation file, format 1 or 2");

        var one = OptimizationFile.Read(Version1);
        var input = one.Input!;
        Program.Check(one.Refusal is null && input.Format == 1 && !input.IsFormatTwo && input.Header.GameName == "The Lantern Keeper" && input.Header.Uuid == "u-1" && input.Lists.Count == 0 && input.Tokens.Count == 0,
            "a file of the format 1 is read: its header, no list, no token", $"format {input.Format}");
        Program.Check(input.Lines.Select(p => p.Key).SequenceEqual(new[] { "Open the gate", "Gate", "Torch", "Lamp", "Reviewed" }) && input.InterfaceLines.Select(p => p.Key).SequenceEqual(new[] { "Start" }),
            "its lines are the game's, in the file's order; the mod's own interface line is kept apart", string.Join(",", input.Lines.Select(p => p.Key)));
        Program.Check(input.Given.Keys.OrderBy(k => k, StringComparer.Ordinal).SequenceEqual(new[] { "Open the gate", "Reviewed" }) && input.WithoutValue.SequenceEqual(new[] { "Lamp" }) && input.Machine == 2,
            "a person stands behind an H with words and a V; an H with nothing in it is a key captured with no value; a bare string and an A are the machine's",
            $"given {input.Given.Count}, without value {input.WithoutValue.Count}, machine {input.Machine}");

        var two = OptimizationFile.Read(Version2);
        var held = two.Input!;
        Program.Check(held.Format == 2 && held.IsFormatTwo && held.Header.SourceLanguage == "English" && held.Header.TargetLanguage == "French" && held.Header.SteamId is null && held.Header.Uuid == "u-2",
            "a file of the format 2 is read with its languages and its uuid (a null steam id stays none)", $"format {held.Format}");
        var coin = held.Lines.First(p => p.Key == "*Coin*").Value;
        Program.Check(coin.Term && coin.Forms is { Count: 1 } && held.Lines.First(p => p.Key == "[!L*metal] sword").Value.Oracle == "line",
            "the fields of the format 2 of a line come with it (term, forms, oracle)", "");
        Program.Check(held.Lists.ContainsKey("metal") && held.Lists["metal"].Values.SequenceEqual(new[] { "Iron", "Steel" }) && held.Lists["metal"].Join == " " && !held.Lists.ContainsKey("bad"),
            "the lists the templates read come with their entries and their join; a list that is not a list of texts is left out", string.Join(",", held.Lists.Keys));
        Program.Check(held.Tokens.SequenceEqual(new[] { "#Name#" }) && held.Variables.Count == 1 && held.Variables[0].Name == "hero",
            "the tokens are read as a reader takes them (once each, none empty) and the variables that are whole", $"{held.Tokens.Count} tokens, {held.Variables.Count} variables");
        Program.Check(held.Notes.Count == 3 && held.Notes.Any(n => n.Contains("\"bad\"", StringComparison.Ordinal)) && held.Notes.Any(n => n.Contains("tokens", StringComparison.Ordinal)) && held.Notes.Any(n => n.Contains("variable", StringComparison.Ordinal)),
            "everything it could not take is said, never dropped in silence", string.Join(" | ", held.Notes));

        // nothing of a person's line is altered by being read: the same text, tag and fields
        Program.Check(input.Lines.First(p => p.Key == "Open the gate").Value.Value == "Ouvrir le portail" && input.Lines.First(p => p.Key == "Open the gate").Value.Tag == "H",
            "a line is read as the file holds it", "");
    }

    public static void Refusing()
    {
        Program.Section("A file that cannot be read is refused in words, not read as an empty one");

        foreach (var (name, text) in new[] { ("not JSON", "{ \"a\": "), ("not an object", "[1, 2]"), ("a newer format", "{ \"_engine_version\": 99, \"Hello\": { \"v\": \"Bonjour\", \"t\": \"A\" } }") })
        {
            var read = OptimizationFile.Read(text);
            Program.Check(read.Input is null && !string.IsNullOrWhiteSpace(read.Refusal), $"{name}: refused, with the reason", read.Refusal ?? "(no reason)");
        }

        var empty = OptimizationFile.Read("{}");
        Program.Check(empty.Input is { Lines.Count: 0 } && empty.Refusal is null, "a file with no line is read as one with none (the plan says there is nothing to optimize, the reading does not invent a refusal)", "");

        string missing = Path.Combine(Path.GetTempPath(), "ugt-check-optimization-" + Guid.NewGuid().ToString("N") + ".json");
        var gone = OptimizationFile.ReadPath(missing);
        Program.Check(gone.Input is null && gone.Refusal is { Length: > 0 }, "a file that is not there is refused too", gone.Refusal ?? "");

        string path = missing;
        try
        {
            File.WriteAllText(path, Version1);
            Program.Check(OptimizationFile.ReadPath(path).Input?.Lines.Count == 5, "and one that is there is read from its path", "");
        }
        finally { File.Delete(path); }
    }
}
