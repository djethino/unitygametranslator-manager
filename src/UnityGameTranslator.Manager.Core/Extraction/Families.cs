using UnityGameTranslator.Common;
using System.Text.Json;
using UnityGameTranslator.Manager.Core.Extraction.Questions;
using UnityGameTranslator.Manager.Core.GameFiles;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>What one window's answer gave: the families it named, the ids it wrote that no container has, and why it could not be read.</summary>
public sealed record WindowReading(IReadOnlyList<RecordedFamily> Families, IReadOnlyList<string> UnknownIds, string? Unreadable);

/// <summary>What the families step found, and what it could not.</summary>
/// <param name="Families">The families, merged where the windows cut one apart, then the code assemblies each as a family of its own.</param>
/// <param name="Notes">What went wrong without stopping the step: ids no container has, an answer that could not be read, a merge left undone — each named.</param>
/// <param name="Missing">Questions nobody could answer; the step does not go past a window it could not read.</param>
public sealed record FamiliesReading(IReadOnlyList<RecordedFamily> Families, IReadOnlyList<string> Notes, IReadOnlyList<QuestionNotRecorded> Missing, int Windows, int CodeAsked);

/// <summary>
/// THE FAMILIES OF A GAME'S CONTAINERS, from the model's answers: the code assemblies each asked alone, the others in windows that fit the
/// prompt room, then the windows' families joined where they store their texts the same way. Port of the prototype's `Hypotheses.Run`.
///
/// 🔴 What the model writes is READ, never trusted: an id no container has is named (and the member left out), an answer that is not JSON
/// of the schema's shape is named and its window gives no family — nothing stands in for it.
/// </summary>
public static class Families
{
    /// <summary>One window's answer, read: the families it gave, their members mapped from the short ids (`C1`) to the containers' names.</summary>
    /// <param name="nameOf">The short id of each container of the window, as the model was shown it.</param>
    public static WindowReading ReadWindow(string answer, IReadOnlyDictionary<string, string> nameOf)
    {
        var families = new List<RecordedFamily>();
        var unknown = new List<string>();
        try
        {
            using var doc = JsonDocument.Parse(answer);
            foreach (var f in doc.RootElement.GetProperty("families").EnumerateArray())
            {
                string Text(string name) => f.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
                var ids = f.GetProperty("members").EnumerateArray().Select(m => (m.GetString() ?? "").TrimSpaces()).ToList();
                unknown.AddRange(ids.Where(id => !nameOf.ContainsKey(id)).Select(id => $"{id} (in {Text("name")})"));
                families.Add(new RecordedFamily(Text("name"), ids.Where(nameOf.ContainsKey).Select(id => nameOf[id]).ToList(), Text("holds_source_language_player_text"),
                    Text("how_it_stores_texts"), Text("where"), Text("what_tells_it"), null, Text("what_would_confirm")));
            }
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            // the window gives no family: the answer is named whole, the way the prototype's log kept it
            return new WindowReading(Array.Empty<RecordedFamily>(), unknown, ex.GetType().Name + ": " + ex.Message);
        }

        return new WindowReading(families, unknown, null);
    }

    /// <summary>What the merge is shown: each family under an id (`F1`), its name and how it stores its texts, cut to 220 characters.</summary>
    public static string MergeUser(IReadOnlyList<RecordedFamily> families) =>
        string.Join("\n", families.Select((f, i) => $"F{i + 1} | {f.Name} | {GameUnits.Clip(f.How.Replace("\n", " "), 220)}"));

    /// <summary>
    /// The families joined as the merge's groups say: a group is ONE family holding each of its parts whole; a family the merge forgot stays as
    /// it was, after the groups. A family listed in two groups stays in the first; an id no family has is left out.
    ///
    /// 🔴 A merge joins families that STORE their texts the same way; it never changes what each says about holding a player's text. A group
    /// whose parts disagree on it (one « yes », one « no ») is not one family: its parts stay apart, each with its own answer, and the refusal is
    /// named. Measured on a real game (2026-11-24, analyse/smart-optimisation-conception.md §19): a model grouped six unrelated families under
    /// « Standalone », and the localisation table's « yes » made the input mappings, the buttons' animation triggers and the build files
    /// « yes » too — 35 339 texts kept where the prototype kept about 10 000.
    /// </summary>
    public static IReadOnlyList<RecordedFamily> Merge(IReadOnlyList<RecordedFamily> families, string answer, out string? unreadable, List<string>? refused = null)
    {
        unreadable = null;
        var byId = families.Select((f, i) => ("F" + (i + 1), f)).ToDictionary(p => p.Item1, p => p.f, StringComparer.Ordinal);
        var result = new List<RecordedFamily>();
        var used = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            using var doc = JsonDocument.Parse(answer);
            foreach (var g in doc.RootElement.GetProperty("groups").EnumerateArray())
            {
                var parts = g.GetProperty("ids").EnumerateArray().Select(x => x.GetString() ?? "").Where(id => byId.ContainsKey(id) && used.Add(id)).Select(id => byId[id]).ToList();
                if (parts.Count == 0) continue;
                if (parts.Select(p => p.Holds).Distinct(StringComparer.Ordinal).Count() > 1)
                {
                    // the parts keep their own answers: each stays a family of its own, in place of the group
                    refused?.Add($"« {g.GetProperty("name").GetString()} » was not merged: its parts do not say the same about a player's text ({string.Join(", ", parts.Select(p => p.Name + ": " + p.Holds))})");
                    result.AddRange(parts);
                    continue;
                }
                string holds = parts.Any(p => p.Holds == "yes") ? "yes" : parts.Any(p => p.Holds == "unsure") ? "unsure" : "no";
                string Joined(Func<RecordedFamily, string> of, bool skipEmpty) =>
                    string.Join(" / ", parts.Select(of).Where(w => !skipEmpty || w.Length > 0).Distinct());
                result.Add(new RecordedFamily(g.GetProperty("name").GetString() ?? "", parts.SelectMany(p => p.Members).Distinct().ToList(), holds,
                    Joined(p => p.How, false), Joined(p => p.Where, true), Joined(p => p.WhatTells, true), parts, Joined(p => p.Confirm, false), parts.Count));
            }
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            unreadable = ex.GetType().Name + ": " + ex.Message;
            return families;   // families kept as found
        }

        foreach (var (id, f) in byId) if (!used.Contains(id)) result.Add(f);
        return result;
    }

    /// <summary>A code assembly's answer, as a family of one member.</summary>
    public static RecordedFamily OfCode(string assembly, bool holds) =>
        new(assembly, new[] { assembly }, holds ? "yes" : "no", "string literals of the code, by what uses them", "the uses whose texts a player reads", "what uses each text");

    /// <summary>
    /// The whole step. Code assemblies first, each alone (<paramref name="code"/>); then the other containers in windows
    /// (<paramref name="windows"/> holds each window's answer), merged (<paramref name="merge"/>) when the windows cut some apart.
    /// </summary>
    /// <param name="plan">How the questions are cut: the first at the bound, the others by what the server said it cost (<see cref="PromptPlan"/>).</param>
    /// <param name="announce">Told, before the first question, the most the step may ask (the windows at the bound, plus the code assemblies): calibration can only make it fewer.</param>
    /// <param name="earlier">The families an earlier pass found: kept as they are, and only the containers none of them names are asked.</param>
    public static FamiliesReading Of(IEnumerable<GameUnit> units, string sourceLanguage, PromptPlan plan, SceneObjects? world,
                                     IAnswers<string> windows, IAnswers<string> merge, IAnswers<bool> code, Action<int>? announce = null, IReadOnlyList<RecordedFamily>? earlier = null)
    {
        var containers = HypothesesQuestion.Of(units);
        // THE FAMILIES OF AN EARLIER PASS ARE KEPT (the prototype's `--reuse`): a container they know is not asked again; only the containers they do not know — a script that failed to read, a file the game
        // has gained — are asked, and their families come after the kept ones. Without them every window from the first change on is cut again, and asked again.
        if (earlier is not null)
        {
            var known = earlier.SelectMany(f => f.Members).ToHashSet(StringComparer.Ordinal);
            containers = new HypothesesQuestion.Containers(containers.CodeByUse.Where(c => !known.Contains(c.Name)).ToList(), containers.Others.Where(c => !known.Contains(c.Name)).ToList());
        }

        var notes = new List<string>();
        var missing = new List<QuestionNotRecorded>();

        // each code assembly is asked alone: grouped, they made ONE family answered yes and the whole code went to the routing
        bool first = true;
        PromptBudget Take() { var budget = first ? plan.First : plan.Later; first = false; return budget; }
        if (plan.IsMeasured && announce is not null) announce(containers.CodeByUse.Count + HypothesesQuestion.Windows(containers.Others, plan.First, world).Count);
        var codeFamilies = new List<RecordedFamily>();
        foreach (var (name, us) in containers.CodeByUse)
        {
            var asked = Take();
            string question = HypothesesQuestion.CodeQuestion(HypothesesQuestion.Facts(name, us, asked.Room, null, asked.Length), sourceLanguage);
            try { codeFamilies.Add(OfCode(name, code.Get(question))); }
            catch (QuestionNotRecorded ex) { missing.Add(ex); codeFamilies.Add(OfCode(name, false)); notes.Add($"{name}: its question was not answered, it is counted as holding no text"); }
        }

        var nameOf = containers.Others.Select((g, i) => ("C" + (i + 1), g.Name)).ToDictionary(p => p.Item1, p => p.Name, StringComparer.Ordinal);
        // the windows are cut as they are asked: the first at the bound, the rest by what the server said that first prompt cost and by what the answers so far cost per container, so that a pass
        // resumed with the stored ratio and the same recorded answers cuts the same ones
        var shown = new List<List<string>>();
        var families = new List<RecordedFamily>();
        var parts = new Stack<List<string>>();
        double perContainer = 0;
        int done = 0;
        while (parts.Count > 0 || done < containers.Others.Count)
        {
            List<string> window;
            if (parts.Count > 0) window = parts.Pop();
            else
            {
                var budget = Take();
                // the instruction counted by the same figure as the window it goes with: a resumed pass, which has the figure from the start, cuts the same windows
                var answerRoom = plan.IsMeasured && perContainer > 0 ? new HypothesesQuestion.AnswerRoom(budget.Tokens(HypothesesQuestion.Instruction(sourceLanguage)), perContainer) : null;
                window = HypothesesQuestion.Windows(containers.Others.Skip(done).ToList(), budget, world, done + 1, answerRoom)[0];
                done += window.Count;
            }

            string answer;
            try { answer = windows.Get(HypothesesQuestion.User(window)); }
            catch (QuestionNotRecorded ex) when (ex.DidNotFit && window.Count > 1)
            {
                // the window and its answer did not fit in the server's window: asked again in two halves, the first half first
                notes.Add($"a window of {window.Count} containers did not fit in the model's context window: asked in two halves");
                Diagnostics.Journal.Note("Families.Window", $"{window.Count} containers did not fit ({ex.Reason}): asked in two halves");
                parts.Push(window.Skip(window.Count / 2).ToList());
                parts.Push(window.Take(window.Count / 2).ToList());
                continue;
            }
            catch (QuestionNotRecorded ex) { missing.Add(ex); notes.Add($"a window of {window.Count} containers was not answered: its containers are in no family"); continue; }
            shown.Add(window);
            if (plan.IsMeasured) perContainer = Math.Max(perContainer, plan.Later.Tokens(answer) / window.Count);
            var read = ReadWindow(answer, nameOf);
            if (read.UnknownIds.Count > 0) notes.Add("ids no container has: " + string.Join(", ", read.UnknownIds));
            if (read.Unreadable is { } why) notes.Add("a window's answer could not be read: " + why);
            families.AddRange(read.Families);
        }

        // the windows cut a family that spans them: the model says which families store their texts the same way
        IReadOnlyList<RecordedFamily> merged = families;
        if (shown.Count > 1 && families.Count > 1) merged = MergeAll(families, merge, plan, notes, missing);

        return new FamiliesReading((earlier ?? Array.Empty<RecordedFamily>()).Concat(merged).Concat(codeFamilies).ToList(), notes, missing, shown.Count, containers.CodeByUse.Count);
    }

    /// <summary>
    /// THE MERGE, in questions that fit. With the prototype's plan (a recorded pass replayed) it is ONE question, as it was. A product pass cuts the families into parts that fit the server's window —
    /// ranked by how they store their texts, so that the families a merge would join sit side by side — merges each part, then merges what came out, again, while that joins anything and more
    /// than one part was needed. A merge only ever JOINS families that store their texts the same way and never changes what one says about a player's text (<see cref="Merge"/>): a family two parts
    /// kept apart is one more family to ask about, never a text lost. A part that did not fit is asked in two halves.
    /// </summary>
    private static IReadOnlyList<RecordedFamily> MergeAll(List<RecordedFamily> families, IAnswers<string> merge, PromptPlan plan, List<string> notes, List<QuestionNotRecorded> missing)
    {
        if (!plan.IsMeasured) return MergeOnce(families, merge, notes, missing, out _);

        var budget = plan.Later;
        double instruction = budget.Tokens(HypothesesQuestion.MergeInstruction);
        double perFamily = 0;
        IReadOnlyList<RecordedFamily> current = families;
        while (true)
        {
            var ranked = current.OrderBy(f => f.How, StringComparer.Ordinal).ThenBy(f => f.Name, StringComparer.Ordinal).ToList();
            var lines = ranked.Select((f, i) => $"F{i + 1} | {f.Name} | {GameUnits.Clip(f.How.Replace("\n", " "), 220)}").ToList();
            var answerRoom = perFamily > 0 ? new HypothesesQuestion.AnswerRoom(instruction, perFamily) : null;
            var pending = new Stack<List<RecordedFamily>>(HypothesesQuestion.Cut(lines, budget, answerRoom).Select(window => window.Select(l => ranked[lines.IndexOf(l)]).ToList()).Reverse());
            bool many = pending.Count > 1;
            var next = new List<RecordedFamily>();
            while (pending.Count > 0)
            {
                var part = pending.Pop();
                if (part.Count < 2) { next.AddRange(part); continue; }
                var joined = MergeOnce(part, merge, notes, missing, out var answer);
                if (answer is null && missing.Count > 0 && missing[^1].DidNotFit)
                {
                    // the part and its answer did not fit: asked again in two halves, its failure no more a gap than the window's
                    missing.RemoveAt(missing.Count - 1);
                    notes.RemoveAt(notes.Count - 1);
                    notes.Add($"a merge of {part.Count} families did not fit in the model's context window: asked in two halves");
                    pending.Push(part.Skip(part.Count / 2).ToList());
                    pending.Push(part.Take(part.Count / 2).ToList());
                    continue;
                }
                if (answer is not null) perFamily = Math.Max(perFamily, budget.Tokens(answer) / part.Count);
                next.AddRange(joined);
            }

            // one part held them all, or nothing more was joined: the families are as merged as the model says they can be
            if (!many || next.Count >= current.Count) return next;
            current = next;
        }
    }

    /// <summary>One merge question over <paramref name="families"/>; the families kept as they were when it is not answered or cannot be read (each said).</summary>
    private static IReadOnlyList<RecordedFamily> MergeOnce(IReadOnlyList<RecordedFamily> families, IAnswers<string> merge, List<string> notes, List<QuestionNotRecorded> missing, out string? answer)
    {
        answer = null;
        try
        {
            answer = merge.Get(MergeUser(families));
            var refusedMerges = new List<string>();
            var merged = Merge(families, answer, out string? unreadable, refusedMerges);
            notes.AddRange(refusedMerges);
            if (unreadable is not null) notes.Add("the merge could not be read, the families are kept as found: " + unreadable);
            return merged;
        }
        catch (QuestionNotRecorded ex) { missing.Add(ex); notes.Add("the merge was not answered: the families are kept as found"); return families; }
    }
}
