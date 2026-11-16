using UnityGameTranslator.Manager.Core.Model;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>The automatic width of a table's columns: what fits is whole, what does not shares the rest, and nothing is drawn under its own name.</summary>
internal static class ColumnWidthChecks
{
    private static string Here([System.Runtime.CompilerServices.CallerFilePath] string path = "") => path;

    public static void Fit()
    {
        Program.Section("Columns of a table: sized by what they hold, not by a share of the window");

        static string Said(double[] w) => string.Join(" ", w.Select(v => v.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)));

        // a place, a count, a language, an example — names of 40, 40, 60, 50
        var whole = new double[] { 900, 45, 70, 600 };
        var least = new double[] { 40, 40, 60, 50 };

        var wide = ColumnWidths.Fit(whole, least, 2000);
        Program.Check(wide.SequenceEqual(whole), "with room for everything, every column is exactly its content: the spare room is nobody's", Said(wide));

        var usual = ColumnWidths.Fit(whole, least, 915);
        Program.Check(usual[1] == 45 && usual[2] == 70 && usual[0] == 400 && usual[3] == 400, "short columns stay whole; the two too long for the room share what is left", Said(usual));

        var uneven = ColumnWidths.Fit(new double[] { 900, 45, 70, 300 }, least, 915);
        Program.Check(uneven[3] == 300 && uneven[0] == 500 && uneven[1] == 45, "a column under the level is whole, and what it did not take goes to the longer one", Said(uneven));

        var wider = ColumnWidths.Fit(whole, least, 1115);
        Program.Check(wider[1] == usual[1] && wider[2] == usual[2] && wider[0] == 500 && wider[3] == 500, "a wider window gives its room to the columns that were cut, and to no other", Said(wider));

        var tight = ColumnWidths.Fit(whole, least, 150);
        Program.Check(tight.SequenceEqual(least), "under the sum of the names, every column keeps its name: the table scrolls sideways instead", Said(tight));

        var narrow = ColumnWidths.Fit(whole, least, 230);
        Program.Check(Math.Abs(narrow.Sum() - 230) < 0.001 && narrow[0] == narrow[3] && narrow[2] >= 60 && narrow[1] >= 40, "between the two, the widths come to the room exactly, and no column is under its name", Said(narrow));

        Program.Check(ColumnWidths.Fit(Array.Empty<double>(), Array.Empty<double>(), 500).Length == 0, "a table with no column asks for nothing", "");

        string window = File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", "src", "UnityGameTranslator.Manager.Gui", "StepResultWindow.cs")));
        Program.Check(window.Contains("ColumnWidths.Fit(", StringComparison.Ordinal) && !window.Contains("ColumnDefinitions(\"", StringComparison.Ordinal),
            "the window of a step's result asks this rule, and writes no share of the window for a column", "");
    }
}
