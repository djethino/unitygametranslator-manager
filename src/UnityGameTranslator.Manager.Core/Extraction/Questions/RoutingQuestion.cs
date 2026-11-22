using System.Text;
using System.Text.RegularExpressions;
using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.GameFiles;

namespace UnityGameTranslator.Manager.Core.Extraction.Questions;

/// <summary>
/// What a routing question shows of one unit, read once from the game: where it is, what sits next to it, its texts and
/// paths, and the same records in the other copies of its file. Enough to ask again without the game.
/// </summary>
public sealed class Place
{
    public string Id { get; init; } = "";
    public string Location { get; init; } = "";
    public string? NextTo { get; init; }
    public List<string> Texts { get; init; } = new();
    public List<string> Paths { get; init; } = new();

    /// <summary>Per other copy of the file in another script: the text at each of this unit's paths (null where none), clipped.</summary>
    public List<List<string?>> Versions { get; } = new();
}

/// <summary>
/// THE ROUTING QUESTION — the one place its words are written. Asked of every place the game keeps texts in: "how many of
/// these texts are written in the source language?", answered all, some or none (<see cref="RoutingInstruction"/> says what
/// each answer does). One place per question, with its place in the game, a sample of its texts, one per line, and the other
/// copies of its file shown apart.
///
/// Port of the prototype's `RouteBench.Body` and `Languages.RouteThree`; the questions recorded by the prototype are the
/// proof (<see cref="RecordedAnswers"/>): every one of them is built here to the character, line ends included
/// (<see cref="QuestionLines.End"/>: the prototype's, written as a constant).
/// </summary>
public static class RoutingQuestion
{
    /// <summary>The shape the answer must take, asked of the server as a schema: one word, one of three.</summary>
    public const string AnswerSchema = """{"type":"object","properties":{"answer":{"type":"string","enum":["all","some","none"]}},"required":["answer"]}""";

    /// <summary>The question put to the model about one place.</summary>
    public static string Of(string sourceLanguage, Place place) =>
        $"How many of these texts are written in {sourceLanguage}?\n\n" + Body(place);

    /// <summary>The texts one question shows of a unit (the sample size measured on the labels). Also what makes a run of strings of a binary container worth a unit of its own (<see cref="GameFiles.BlobStrings.Columns"/>).</summary>
    internal const int Shown = 8;

    /// <summary>The indices of the texts a sample shows: distinct, spread over the unit, a column's header cell left out.</summary>
    private static List<int> Picked(Place p)
    {
        bool column = Regex.IsMatch(p.Id, @"\|col[0-9]+$") && p.Texts.Count > 1;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var distinct = new List<int>();
        for (int i = column ? 1 : 0; i < p.Texts.Count; i++) if (seen.Add(p.Texts[i])) distinct.Add(i);
        int n = Math.Min(Shown, distinct.Count);
        return Enumerable.Range(0, n).Select(k => distinct[k * distinct.Count / n]).ToList();
    }

    private static string Clip(string t, int n) => GameUnits.Clip(t.Replace("\r", "").Replace("\n", "⏎"), n);

    /// <summary>The place, how many texts, and the shown texts one per line, the other copies of its file apart.</summary>
    public static string Body(Place p)
    {
        bool any = p.Versions.Count > 0;
        var picked = Picked(p);
        var sb = new StringBuilder();
        const string end = QuestionLines.End;
        sb.Append($"Where the game keeps them: {p.Location}{end}");
        sb.Append($"How many: {p.Texts.Count} texts, {p.Texts.Distinct().Count()} different{end}");
        if (p.NextTo is { } n) sb.Append($"Next to them: {n}{end}");
        string OtherCopies(int i) => string.Join(" | ", p.Versions.Select(v => v[i]).Where(t => t != null).Distinct());
        sb.Append($"Some of its texts, one per line:{end}");
        foreach (int i in picked) sb.Append($"- {Clip(p.Texts[i], 90)}{end}");
        if (any)
        {
            sb.Append(end);
            sb.Append($"For comparison only: the game stores the same records in {p.Versions.Count} other file(s), in another script. They are NOT texts of this place.{end}");
            foreach (int i in picked) if (OtherCopies(i) is { Length: > 0 } r) sb.Append($"- {Clip(p.Texts[i], 40)}: {r}{end}");
        }
        return sb.ToString().TrimSpacesEnd();
    }

    // ─── what a question needs from the game ────────────────────────────────────────────────────────

    /// <summary>The unit's file without its copy number (`Goodjob#3` → `Goodjob`), then the rest of its id: the same records in every copy.</summary>
    public static string? VersionKey(string id)
    {
        int bar = id.IndexOf('|');
        return bar < 0 ? null : Regex.Replace(id.Substring(0, bar), @"#[0-9]+$", "") + id.Substring(bar);
    }

    /// <summary>The units by <see cref="VersionKey"/>, where a file has several copies.</summary>
    public static Dictionary<string, List<GameUnit>> VersionsIndex(IEnumerable<GameUnit> units) =>
        units.Where(u => VersionKey(u.Id) != null).GroupBy(u => VersionKey(u.Id)!).Where(g => g.Count() > 1)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

    /// <summary>The other copies of a file holding the same records in ANOTHER script: language versions.</summary>
    public static List<GameUnit> OtherScripts(GameUnit u, Dictionary<string, List<GameUnit>> byVersion)
    {
        if (VersionKey(u.Id) is not { } k || !byVersion.TryGetValue(k, out var all)) return new List<GameUnit>();
        string? mine = TextScripts.Main(string.Concat(u.Texts));
        return all.Where(o => o != u && TextScripts.Main(string.Concat(o.Texts)) is { } s && s != mine).ToList();
    }

    /// <summary>What a question shows of a unit, read from the game.</summary>
    public static Place PlaceOf(GameUnit u, SceneObjects? world, Dictionary<string, List<GameUnit>>? byVersion)
    {
        var p = new Place { Id = u.Id, Location = GameUnits.Location(u), NextTo = world?.Line(u, 400), Texts = u.Texts.ToList(), Paths = u.Path.ToList() };
        if (byVersion != null)
            foreach (var o in OtherScripts(u, byVersion))
            {
                var at = new Dictionary<string, string>(StringComparer.Ordinal);
                for (int k = 0; k < o.Path.Count; k++) at.TryAdd(o.Path[k], o.Texts[k]);
                p.Versions.Add(u.Path.Select(path => at.TryGetValue(path, out var t) ? Clip(t, 40) : null).ToList());
            }
        return p;
    }
}
