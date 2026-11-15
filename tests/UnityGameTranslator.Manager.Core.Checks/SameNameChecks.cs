using UnityGameTranslator.Manager.Core.Detection;
using UnityGameTranslator.Manager.Core.Model;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>A name shared by two games gets a line telling them apart; a name that is alone gets none (user, 2026-11-15).</summary>
internal static class SameNameChecks
{
    private static string Here([System.Runtime.CompilerServices.CallerFilePath] string path = "") => path;

    public static void Notes()
    {
        Program.Section("Same name: one line under the name, only when the name is shared");

        var alone = SameNameNotes.Of([new(@"E:\Games\Alpha", "Alpha", GameStore.Steam), new(@"E:\Games\Beta", "Beta", GameStore.Steam)]);
        Program.Check(alone.Count == 0, "no line while the name is unique", string.Join(",", alone.Keys));

        var two = SameNameNotes.Of([new(@"E:\Games\Frog", "Frog", GameStore.Steam), new(@"C:\Steam\common\Frog", "frog ", GameStore.Steam), new(@"E:\Games\Other", "Other", GameStore.Steam)]);
        Program.Check(two.Count == 2 && two[@"E:\Games\Frog"] == @"E:\Games" && two[@"C:\Steam\common\Frog"] == @"C:\Steam\common",
            "two games of one name each say the folder that holds them (case and spaces do not make two names)", string.Join(" | ", two.Values));

        var stores = SameNameNotes.Of([new(@"E:\Games\Frog", "Frog", GameStore.Gog), new(@"C:\Steam\common\Frog", "Frog", GameStore.Steam)]);
        Program.Check(stores[@"E:\Games\Frog"] == @"E:\Games · GOG" && stores[@"C:\Steam\common\Frog"] == @"C:\Steam\common · Steam",
            "the store is added only when the namesakes do not come from the same one", string.Join(" | ", stores.Values));

        var sameFolder = SameNameNotes.Of([new(@"E:\Games\Frog_1", "Frog", GameStore.Unknown), new(@"E:\Games\Frog_2", "Frog", GameStore.Unknown)]);
        Program.Check(sameFolder[@"E:\Games\Frog_1"] != sameFolder[@"E:\Games\Frog_2"] && sameFolder[@"E:\Games\Frog_1"].EndsWith("Frog_1", StringComparison.Ordinal),
            "two namesakes in the same folder are told apart by the game's own folder", string.Join(" | ", sameFolder.Values));

        var removed = SameNameNotes.Of([new(@"E:\Games\Frog", "Frog", GameStore.Steam)]);
        Program.Check(removed.Count == 0, "the line goes when the namesake is removed", "");

        // the wiring the pure rule cannot see: the line is recomputed with the situations, part of what a row compares (so a row is redrawn in place when a namesake comes or goes), drawn under the name of the row and of the card
        string gui = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", "src", "UnityGameTranslator.Manager.Gui", "MainWindow.axaml.cs"));
        string window = File.ReadAllText(gui);
        Program.Check(window.Contains("SameNameNotes.Of(games.Select(", StringComparison.Ordinal) && window.Contains("string? SameName = null);", StringComparison.Ordinal)
                      && window.Contains("_sameName.TryGetValue(game.Path, out var sameName) ? sameName : null);", StringComparison.Ordinal)
                      && window.Contains("facts.SameName is { Length: > 0 } sameName", StringComparison.Ordinal) && window.Contains("_sameName.TryGetValue(game.Path, out var sameNameNote)", StringComparison.Ordinal),
            "the line is recomputed with the situations, compared by the row, drawn under the name of the row and of the card", "");
    }
}
