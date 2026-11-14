using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>
/// A pass that ends with no line is no result: it says where it ended up with nothing and what to do, and it offers no file. Every text here is invented.
/// </summary>
internal static class NothingKeptChecks
{
    private static RecordedFamily Family(string holds) => new("A family", new[] { "C1" }, holds);

    public static void Saying()
    {
        Program.Section("A pass that keeps nothing says where, and what to do");

        var yes = new[] { Family("yes") };
        string Why(IReadOnlyList<RecordedFamily> families, int toRoute, int kept, int keys) => ColdChain.WhyNothing("English", families, toRoute, kept, keys);

        Program.Check(Why(Array.Empty<RecordedFamily>(), 0, 0, 0).StartsWith("No file of the game was found to hold text in English.", StringComparison.Ordinal)
                      && Why(new[] { Family("no") }, 0, 0, 0).Contains("Text files in Smart defaults", StringComparison.Ordinal),
            "no family holds text: the first step is named, with the screen of the languages and the model of that step", Why(Array.Empty<RecordedFamily>(), 0, 0, 0));
        Program.Check(Why(yes, 0, 0, 0).StartsWith("No place was left", StringComparison.Ordinal), "families that hold text but no place to look at: said", Why(yes, 0, 0, 0));
        Program.Check(Why(yes, 208, 0, 0) == "None of 208 places was found to be written in English. Check the language this game is written in, in Languages, or choose another model for Language detection in Smart defaults.",
            "every place routed and none kept: the number, the language, the two ways out", Why(yes, 208, 0, 0));
        Program.Check(Why(yes, 208, 104, 0).Contains("Text filter", StringComparison.Ordinal), "places kept that hold no text: the selection's model is the one named", Why(yes, 208, 104, 0));
        Program.Check(Why(yes, 208, 104, 916).StartsWith("No text got a translation.", StringComparison.Ordinal), "keys and no line: the translation, and Continue", Why(yes, 208, 104, 916));
    }

    public static void NoFileWithoutALine()
    {
        Program.Section("A file with no line is not offered");

        string folder = Path.Combine(Path.GetTempPath(), "ugt-check-lines-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(folder);
            Program.Check(SmartGameState.TranslationLines(folder) == 0, "no file: no line", "");
            File.WriteAllText(Path.Combine(folder, "translation.json"), "{\"_uuid\":\"u\",\"_game\":{\"name\":\"G\"},\"_variables\":[]}");
            Program.Check(SmartGameState.TranslationLines(folder) == 0, "a file of metadata alone holds no line, so no card and no Apply", "");
            File.WriteAllText(Path.Combine(folder, "translation.json"), "{\"_uuid\":\"u\",\"Hello\":{\"v\":\"Bonjour\",\"t\":\"A\",\"i\":1},\"_Start\":{\"v\":\"Début\",\"t\":\"A\",\"i\":2}}");
            Program.Check(SmartGameState.TranslationLines(folder) == 2, "lines are counted by the file format's own rule: a text that begins with an underscore is one", SmartGameState.TranslationLines(folder).ToString());
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }
}
