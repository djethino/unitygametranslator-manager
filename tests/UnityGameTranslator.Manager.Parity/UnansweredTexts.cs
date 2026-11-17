// BANC, not the product: the texts of the units whose routing question the record could not answer (`--unanswered` of a replay), read from the game itself. A question says WHERE the game keeps
// its texts and how many; the unit that holds them is found by the same words, and its texts are written one per line (line ends as `\n`), with the place before them.
using System.Text;
using System.Text.RegularExpressions;
using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.GameFiles;

internal static class UnansweredTexts
{
    public static int Run(string game, string data, string unansweredFile, string outFile)
    {
        var blocks = File.ReadAllText(unansweredFile).Split("@@ ").Skip(1).Where(b => b.StartsWith("routing", StringComparison.Ordinal)).ToList();
        var inv = GameInventory.Read(game, data, GameInventory.MemoryLeft());
        var units = GameUnits.Of(inv);
        var byPlace = units.ToLookup(u => GameUnits.Location(u), StringComparer.Ordinal);
        int found = 0, missing = 0;
        long texts = 0;
        using var write = new StreamWriter(outFile, false, new UTF8Encoding(false));
        foreach (var block in blocks)
        {
            var where = Regex.Match(block, @"Where the game keeps them: (.*)").Groups[1].Value.TrimEnd('\r');
            var how = Regex.Match(block, @"How many: (\d+) texts, (\d+) different");
            int count = int.Parse(how.Groups[1].Value), different = int.Parse(how.Groups[2].Value);
            var unit = byPlace[where].FirstOrDefault(u => u.Texts.Count == count && u.Texts.Distinct(StringComparer.Ordinal).Count() == different);
            if (unit is null) { missing++; write.WriteLine("#NOT FOUND\t" + where + "\t" + count + "\t" + different); continue; }
            found++;
            write.WriteLine("#UNIT\t" + where + "\t" + count + "\t" + different);
            foreach (var t in unit.Texts.Distinct(StringComparer.Ordinal)) { write.WriteLine(t.Replace("\r", "").Replace("\n", "\\n")); texts++; }
        }

        Console.WriteLine($"UNANSWERED {blocks.Count} routing questions: {found} units found, {missing} not found; {texts} distinct texts written");
        return 0;
    }
}
