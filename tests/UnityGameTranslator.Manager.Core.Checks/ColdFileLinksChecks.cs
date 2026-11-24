using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Detection;
using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>The links of a sentence and the entries a person refused, written in the file: read back they are the same lines, with the same hash as the socle's; a file with none is what it always was. Invented texts only.</summary>
internal static class ColdFileLinksChecks
{
    private static readonly ColdFileHeader Header = new("A Game", null, "English", "French", "00000000-0000-4000-8000-000000000000");

    private static KeyValuePair<string, TranslationLine> Pair(string key, TranslationLine line) => new(key, line);

    private static ColdFileReading Compose(IReadOnlyList<KeyValuePair<string, TranslationLine>> lines, Func<string, TranslationLine?>? previous = null) =>
        ColdFile.Compose(Header, lines, new Dictionary<string, ColdList>(), Array.Empty<string>(), Array.Empty<PlayerVariable>(), new List<ColdFileSkip>(), new List<string>(), previous);

    public static void Writing()
    {
        Program.Section("Links and refused entries are written in the file, and a file with none is what it always was");

        // a file with no link: the very text it has always been, byte for byte
        var plain = Compose(new[] { Pair("Hello", new TranslationLine("Bonjour", "A")) });
        string expected = "{\n  \"_engine_version\": 2,\n  \"_uuid\": \"00000000-0000-4000-8000-000000000000\",\n  \"_game\": {\n    \"name\": \"A Game\",\n    \"steam_id\": null\n  },\n"
                          + "  \"_source_language\": \"English\",\n  \"_target_language\": \"French\",\n  \"_variables\": [],\n  \"Hello\": {\n    \"v\": \"Bonjour\",\n    \"t\": \"A\",\n    \"i\": 1\n  },\n"
                          + "  \"_lists\": {\n    \"lists\": {}\n  }\n}\n";
        Program.Check(plain.Json == expected && !plain.Json.Contains("links", StringComparison.Ordinal) && !plain.Json.Contains("unlinked", StringComparison.Ordinal),
            "a file with no link and no refusal is written exactly as before, byte for byte", plain.Json.Length + " characters");

        var coin = new TranslationLine("*Pièce*", "A") { Term = true, Forms = new[] { new KeyValuePair<string, string>("f1", "Pièces") } };
        var sentence = new TranslationLine("Ramasse [!g*0] et [!g*1] maintenant", "A")
        {
            Links = new[]
            {
                new LineLink { To = "*Coin*", By = "A", Was = "*Pièce*" },
                new LineLink { To = "*Coin*", Form = "f1", Case = LinkReading.UpperFirst, By = "A", Was = "Pièces", Own = "pièces" },
            },
        };
        var refusing = new TranslationLine("Prends la pièce", "A") { Unlinked = new[] { "*Coin*" } };
        var lines = new[] { Pair("*Coin*", coin), Pair("Pick *Coin* and *Coin* now", sentence), Pair("Take the coin", refusing) };

        // the machine may not say a word is not a term (only a person does) unless the line already said it
        var withoutPast = Compose(lines);
        Program.Check(withoutPast.Skipped.Count == 1 && withoutPast.Skipped[0].Key == "Take the coin" && withoutPast.Skipped[0].Why.StartsWith(LineWrites.MachineWroteUnlinked, StringComparison.Ordinal),
            "a refusal of a link that nobody made is not written: only a person says a word is not a term", string.Join(" | ", withoutPast.Skipped.Select(s => s.Why)));

        var written = Compose(lines, key => key == "Take the coin" ? refusing : (TranslationLine?)null);
        Program.Check(written.Skipped.Count == 0 && written.Json.Contains("\"links\": [", StringComparison.Ordinal) && written.Json.Contains("\"unlinked\": [", StringComparison.Ordinal),
            "a refusal the line already held is kept, and the links of a sentence are written", string.Join(" | ", written.Skipped.Select(s => s.Why)));

        // read back by the Manager's own reader: the same lines, and the socle's hash
        var read = LocalTranslationProbe.ReadFile(written.Json)!.Value;
        var back = read.Lines.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        Program.Check(TranslationLine.SameFields(back["Pick *Coin* and *Coin* now"], sentence) && back["Pick *Coin* and *Coin* now"].Value == sentence.Value
                      && back["Pick *Coin* and *Coin* now"].Links![1].Own == "pièces" && back["Pick *Coin* and *Coin* now"].Links![1].Case == LinkReading.UpperFirst && back["Pick *Coin* and *Coin* now"].Links![1].Form == "f1"
                      && TranslationLine.SameFields(back["Take the coin"], refusing) && TranslationLine.SameFields(back["*Coin*"], coin),
            "read back, a link keeps its entry, form, case, author, words and own writing, in its place; so does a refusal", "");
        Program.Check(ContentHash.Of(read.Lines, Header.Uuid) == ContentHash.Of(lines, Header.Uuid), "and the content hash of the socle is the same for what was written and for what is read",
            ContentHash.Of(read.Lines, Header.Uuid)[..12] + " / " + ContentHash.Of(lines, Header.Uuid)[..12]);
        Program.Check(FormatGuardFormat(written.Json) == 2, "the file is of the format 2", "");

        // the socle's rules still hold on what is written: a marker with no link, a link to a line the file does not hold, a link set by a person that was not there
        var noLink = Compose(new[] { Pair("*Coin*", coin), Pair("Pick", new TranslationLine("Ramasse [!g*0]", "A")) });
        Program.Check(noLink.Skipped.Count == 1 && noLink.Skipped[0].Why.StartsWith(LineWrites.MarkerWithoutLink, StringComparison.Ordinal), "a marker with no link is refused, said, and left out", string.Join(" | ", noLink.Skipped.Select(s => s.Why)));
        var missing = Compose(new[] { Pair("Pick", new TranslationLine("Ramasse [!g*0]", "A") { Links = new[] { new LineLink { To = "*Gone*", By = "A", Was = "x" } } }) });
        Program.Check(missing.Skipped.Count == 1 && missing.Skipped[0].Why.StartsWith(LineWrites.LinkEntryMissing, StringComparison.Ordinal), "a link to a line the file does not hold is refused", string.Join(" | ", missing.Skipped.Select(s => s.Why)));
        var byPerson = new TranslationLine("Ramasse [!g*0]", "A") { Links = new[] { new LineLink { To = "*Coin*", By = LinkReading.ByPerson, Was = "*Pièce*" } } };
        var forged = Compose(new[] { Pair("*Coin*", coin), Pair("Pick", byPerson) });
        var kept = Compose(new[] { Pair("*Coin*", coin), Pair("Pick", byPerson) }, key => key == "Pick" ? byPerson : (TranslationLine?)null);
        Program.Check(forged.Skipped.Count == 1 && forged.Skipped[0].Why.StartsWith(LineWrites.MachineWrotePersonLink, StringComparison.Ordinal) && kept.Skipped.Count == 0,
            "a link a person set is written only when the file held it before: the machine never makes one", string.Join(" | ", forged.Skipped.Select(s => s.Why)));
    }

    private static int FormatGuardFormat(string json) => UnityGameTranslator.Manager.Core.Install.FormatGuard.FormatOf(json);
}
