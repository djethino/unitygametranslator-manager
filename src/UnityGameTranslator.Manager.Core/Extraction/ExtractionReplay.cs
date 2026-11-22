using System.Text.Json;
using UnityGameTranslator.Manager.Core.Extraction.Questions;
using UnityGameTranslator.Manager.Core.GameFiles;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>A family of containers a model named, with its answer to the closed question (yes, no, unsure) and the words it gave.</summary>
/// <param name="Parts">The families a merge joined, each kept whole: a container is described by ITS family, not by the joined words.</param>
/// <param name="Confirm">What would confirm the description if one looked closer (`what_would_confirm`).</param>
/// <param name="MergedFrom">How many families a merge joined into this one; zero for a family no merge touched.</param>
public sealed record RecordedFamily(string Name, IReadOnlyList<string> Members, string Holds, string How = "", string Where = "", string WhatTells = "",
                                    IReadOnlyList<RecordedFamily>? Parts = null, string Confirm = "", int MergedFrom = 0);

/// <summary>The families a model gave, recorded (`hypotheses.json`): read, never changed.</summary>
public static class RecordedFamilies
{
    public static IReadOnlyList<RecordedFamily> Read(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var doc = JsonDocument.Parse(stream);
        return doc.RootElement.EnumerateArray().Select(One).ToList();
    }

    internal static RecordedFamily One(JsonElement f)
    {
        string Text(string name) => f.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        return new RecordedFamily(Text("name"), f.GetProperty("members").EnumerateArray().Select(m => m.GetString() ?? "").ToList(),
            Text("holds_source_language_player_text"), Text("how_it_stores_texts"), Text("where"), Text("what_tells_it"),
            f.TryGetProperty("parts", out var parts) && parts.ValueKind == JsonValueKind.Array ? parts.EnumerateArray().Select(One).ToList() : null,
            Text("what_would_confirm"), f.TryGetProperty("merged_from", out var from) && from.ValueKind == JsonValueKind.Number ? from.GetInt32() : 0);
    }
}

/// <summary>What replaying the code questions found: each assembly's answer from the record, and what the record lacks.</summary>
/// <param name="Missing">Questions the record does not hold, each with its diagnostic. The replay does not go past them.</param>
public sealed record CodeReplay(int Assemblies, IReadOnlyDictionary<string, bool> Holds, IReadOnlyList<QuestionNotRecorded> Missing);

/// <summary>What replaying the routing found.</summary>
/// <param name="Answers">By unit id: all, some, none — or copy, for a unit answered "some" beside another copy of its file answered "all" (the language copy is the one kept); absent when the record cannot say.</param>
/// <param name="Missing">Questions the record does not hold (or holds with too few answers), each with its diagnostic.</param>
/// <param name="Draws">By unit id: the answer of EACH draw, before the majority (what a person reads to see how sure the model was); null when not kept.</param>
public sealed record RoutingReplay(int Units, int DistinctQuestions, IReadOnlyDictionary<string, string> Answers, IReadOnlyList<QuestionNotRecorded> Missing, int TooFewAnswers,
                                   IReadOnlyDictionary<string, IReadOnlyList<string>>? Draws = null, int Identifiers = 0)
{
    /// <summary>The answer of each draw for a unit, as one line (« all, all »), or « none recorded ».</summary>
    public string DrawsOf(string unitId) => Draws is not null && Draws.TryGetValue(unitId, out var words) && words.Count > 0 ? string.Join(", ", words) : "none recorded";

    /// <summary>Whether the unit goes on: all and some do; none and copy do not.</summary>
    public bool Kept(string unitId) => Answers.TryGetValue(unitId, out var a) && a is "all" or "some";

    /// <summary>Why a unit goes on or does not, as the next steps are told it.</summary>
    public string Why(string unitId, string sourceLanguage) => Answers.GetValueOrDefault(unitId) switch
    {
        "all" => "kept",
        "some" => "mixed",
        "none" => $"not {sourceLanguage}",
        "copy" => $"a copy beside the {sourceLanguage} one",
        _ => "no answer",
    };
}

/// <summary>
/// The steps of the extraction that ask a model, REPLAYED from the answers recorded for them: the questions are built as the
/// program asks them, looked up in the record, and one that is not there stops the step and is shown whole, with the nearest
/// recorded one and where the two first differ. Nothing is sent to any model.
/// </summary>
public static partial class ExtractionReplay
{
    /// <summary>The code assemblies, each asked alone: does it hold text a player reads in the source language?</summary>
    public static CodeReplay Code(HypothesesQuestion.Containers containers, string sourceLanguage, int contextTokens,
                                  RecordedAnswers<bool> record, int stopAfter = int.MaxValue)
    {
        PromptBudget budget = contextTokens;
        var holds = new Dictionary<string, bool>(StringComparer.Ordinal);
        var missing = new List<QuestionNotRecorded>();
        foreach (var (name, units) in containers.CodeByUse)
        {
            string question = HypothesesQuestion.CodeQuestion(HypothesesQuestion.Facts(name, units, budget.Room, null, budget.Length), sourceLanguage);
            try { holds[name] = record.Get(question); }
            catch (QuestionNotRecorded ex) { missing.Add(ex); if (missing.Count >= stopAfter) break; }
        }
        return new CodeReplay(containers.CodeByUse.Count, holds, missing);
    }

    /// <summary>The units a family says may hold the language's text (yes or unsure): what goes on to the routing.</summary>
    public static List<GameUnit> ToRoute(IEnumerable<GameUnit> units, IEnumerable<RecordedFamily> families)
    {
        var members = families.Where(f => f.Holds != "no").SelectMany(f => f.Members).ToHashSet(StringComparer.Ordinal);
        return units.Where(u => members.Contains(GameUnits.Container(u.Id))).ToList();
    }

    /// <summary>
    /// The routing: each unit, one question — how many of its texts are written in the source language (all, some, none) —
    /// answered by the majority of the answers recorded for it.
    /// </summary>
    public static RoutingReplay Route(IReadOnlyList<GameUnit> toRoute, IReadOnlyList<GameUnit> allUnits, SceneObjects? world, string sourceLanguage,
                                      IAnswers<IReadOnlyList<string>> record, int stopAfter = int.MaxValue)
    {
        var byVersion = RoutingQuestion.VersionsIndex(allUnits);
        var answers = new Dictionary<string, string>(StringComparer.Ordinal);
        var missing = new List<QuestionNotRecorded>();
        var asked = new HashSet<string>(StringComparer.Ordinal);
        var draws = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        int tooFew = 0, identifiers = 0;
        foreach (var u in toRoute)
        {
            // every text an identifier (a key, a file name, a path): set aside with no question (IdentifierUnits)
            if (IdentifierUnits.IdentifiersOnly(u))
            {
                answers[u.Id] = "none";
                draws[u.Id] = new[] { "identifiers" };
                identifiers++;
                continue;
            }
            string question = RoutingQuestion.Of(sourceLanguage, RoutingQuestion.PlaceOf(u, world, byVersion));
            asked.Add(question);
            try
            {
                var recorded = record.Get(question);
                draws[u.Id] = recorded;
                if (RoutingAnswer.Of(recorded) is { } answer) answers[u.Id] = answer;
                else tooFew++;
            }
            catch (QuestionNotRecorded ex)
            {
                if (missing.Count < stopAfter) missing.Add(ex);
            }
        }

        // A COPY of a file answered "some" beside a copy of the same records answered "all": the language copy is the one
        // kept, and what this one holds in the language is in it already — the rest is another language.
        var asCopy = new HashSet<string>(StringComparer.Ordinal);
        foreach (var u in toRoute)
            if (answers.GetValueOrDefault(u.Id) == "some" && RoutingQuestion.VersionKey(u.Id) is { } key && byVersion.TryGetValue(key, out var same)
                && same.Any(o => o.Id != u.Id && answers.GetValueOrDefault(o.Id) == "all"))
                asCopy.Add(u.Id);
        foreach (var id in asCopy) answers[id] = "copy";
        return new RoutingReplay(toRoute.Count, asked.Count, answers, missing, tooFew, draws, identifiers);
    }
}
