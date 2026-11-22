using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.GameFiles;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>The units set aside before the routing because every text is an identifier — and the ones that never are (2026-11-22).</summary>
internal static class IdentifierUnitsChecks
{
    private sealed class NeverAsked : IAnswers<IReadOnlyList<string>>
    {
        public int Asked;
        public IReadOnlyList<string> Get(string question) { Asked++; return new[] { "all", "all" }; }
    }

    public static void Run()
    {
        Program.Section("Units of identifiers set aside before the routing");
        Program.Check(new[] { "talk_0059544E27AAB44C", "video_00000002.mp4", "Prefabs/CameraEffect/Shaft_3", "SQ05_dressingroom_JP", @"ui\menu" }.All(IdentifierUnits.IsIdentifier),
            "keys, file names and paths are identifiers", "");
        Program.Check(!new[] { "Start", "OK", "Stage1", "Mr. Smith", "Are you listening?", "v2", "ÉQUIPE", "end." }.Any(IdentifierUnits.IsIdentifier),
            "a plain word, a word with a number, a sentence, a final dot: never an identifier", "");

        GameUnit Unit(string id, IEnumerable<string> texts) => new() { Id = id, Texts = texts.ToList() };
        var keys = Unit("textasset:a/Xls|column 1", Enumerable.Range(0, 40).Select(i => $"talk_{i:X16}"));
        var mixed = Unit("textasset:a/Xls|column 2", Enumerable.Range(0, 39).Select(i => $"talk_{i:X16}").Append("The invented door is locked."));
        var few = Unit("textasset:a/Xls|column 3", Enumerable.Range(0, 5).Select(i => $"talk_{i:X16}"));
        Program.Check(IdentifierUnits.IdentifiersOnly(keys) && !IdentifierUnits.IdentifiersOnly(mixed) && !IdentifierUnits.IdentifiersOnly(few),
            "a unit is set aside only when EVERY text is an identifier and it holds more than one question shows", "");

        var record = new NeverAsked();
        var routed = ExtractionReplay.Route(new[] { keys, mixed, few }, new[] { keys, mixed, few }, null, "English", record);
        Program.Check(routed.Identifiers == 1 && routed.Answers[keys.Id] == "none" && record.Asked == 2 && routed.Kept(mixed.Id) && routed.Kept(few.Id),
            "the routing asks nothing about a unit of identifiers, answers it « none » and counts it; the others are asked as before",
            $"identifiers {routed.Identifiers}, asked {record.Asked}");
    }
}
