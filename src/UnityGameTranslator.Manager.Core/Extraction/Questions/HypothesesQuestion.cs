using System.Text;
using UnityGameTranslator.Manager.Core.GameFiles;

namespace UnityGameTranslator.Manager.Core.Extraction.Questions;

/// <summary>
/// THE FAMILIES QUESTION — the one place its words are written. The model is shown the game's containers (a class of
/// objects, a file, a table, a JSON file, a code assembly), each under a short id with a few facts, and groups them into
/// families it names itself, answering for each ONE closed question: does it hold text written in the source language that
/// a player reads — yes, no or unsure — and where.
///
/// Port of the prototype's `Hypotheses.cs`. Its families were recorded (`hypotheses.json`): what is replayed here is how the
/// containers are cut into windows and what each is shown, held by the windows the prototype's own log names and by the
/// questions about code assemblies, which were recorded one by one.
/// </summary>
public static class HypothesesQuestion
{
    /// <summary>What the model is told before the containers.</summary>
    public static string Instruction(string sourceLanguage) => $"""
You look at the data files of a video game, before anyone has played it, to understand how the game stores the texts
a player reads. You are given containers (a class of the game's objects, a file, a table, a JSON file, a code
assembly) with a few facts about each: how many units (fields, columns, paths) and texts they hold, their units, and
their first texts.

Group the containers into FAMILIES: containers that store the same kind of thing, or that belong together; list each
family's members by their id (C1, C2…) exactly as given. Name each
family in your own words and describe how it stores its texts. Then answer ONE closed question about it: does it hold
text written in {sourceLanguage} that a player reads — yes, no or unsure — and if yes, exactly where (which members, units
or columns) and what in the data tells you so. Say what would CONFIRM your description if one looked closer.
A container may stay alone in a family of its own.
""";

    /// <summary>What the model is told to join the families the windows cut apart.</summary>
    public const string MergeInstruction =
        "You are given families of data containers found in a video game, each with how it stores its texts. Group the families that store their texts the SAME way (the same structure), even when their subjects differ. Every id belongs to exactly one group; a family can stay alone.";

    /// <summary>The shape of a window's answer: the families, each with the closed question answered. As the prototype sent it.</summary>
    public const string Schema = """{"type":"object","properties":{"families":{"type":"array","items":{"type":"object","properties":{"name":{"type":"string"},"members":{"type":"array","items":{"type":"string"}},"how_it_stores_texts":{"type":"string"},"holds_source_language_player_text":{"type":"string","enum":["yes","no","unsure"]},"where":{"type":"string"},"what_tells_it":{"type":"string"},"what_would_confirm":{"type":"string"}},"required":["name","members","how_it_stores_texts","holds_source_language_player_text","where","what_tells_it","what_would_confirm"]}}},"required":["families"]}""";

    /// <summary>The shape of the merge's answer: groups of family ids.</summary>
    public const string MergeSchema = """{"type":"object","properties":{"groups":{"type":"array","items":{"type":"object","properties":{"name":{"type":"string"},"ids":{"type":"array","items":{"type":"string"}}},"required":["name","ids"]}}},"required":["groups"]}""";

    /// <summary>What the model is told before a code assembly's closed question (yes or no).</summary>
    public const string CodeInstruction = "You are shown samples of texts taken from the files of a video game. Answer only yes or no.";

    /// <summary>What follows the facts of a code assembly: the one closed question it is asked alone.</summary>
    public static string CodeQuestion(string facts, string sourceLanguage) =>
        $"{facts}\n\nDoes this code hold text written in {sourceLanguage} that a player of the game reads?";

    /// <summary>The prompt room in characters: a limit of the machine (its context), not a choice of ours.</summary>
    public static int Room(PromptBudget budget) => budget.Room;

    /// <summary>Tokens, estimated: 2.8 characters per token measured on a Latin prompt; CJK counted one per character.</summary>
    public static double Tokens(string s) => PromptBudget.Prototype(0).Tokens(s);

    /// <summary>A code assembly whose literals are split by what uses them (`code:X.dll|call T::M`).</summary>
    public static bool IsCodeByUse(string container, IReadOnlyList<GameUnit> units) =>
        container.StartsWith("code:", StringComparison.Ordinal) && units.Any(u => u.Id.Length > container.Length);

    /// <summary>The containers of a game's units, in the order of their names, split into the code assemblies asked alone and the rest.</summary>
    public sealed record Containers(IReadOnlyList<(string Name, List<GameUnit> Units)> CodeByUse, IReadOnlyList<(string Name, List<GameUnit> Units)> Others);

    public static Containers Of(IEnumerable<GameUnit> units)
    {
        var all = units.GroupBy(u => GameUnits.Container(u.Id)).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => (Name: g.Key, Units: g.ToList())).ToList();
        return new Containers(all.Where(g => IsCodeByUse(g.Name, g.Units)).ToList(), all.Where(g => !IsCodeByUse(g.Name, g.Units)).ToList());
    }

    /// <summary>
    /// The facts shown for one container: its units and its first texts, nothing judged; <paramref name="room"/> bounds the
    /// list of its units, in characters.
    /// </summary>
    public static string Facts(string container, IReadOnlyList<GameUnit> units, int room, SceneObjects? world, Func<string, int>? length = null)
    {
        int Len(string s) => length?.Invoke(s) ?? s.Length;
        int texts = units.Sum(u => u.Texts.Count);
        var largest = units.OrderByDescending(u => u.Texts.Count).First();
        string Name(GameUnit u) => u.Id.Length > container.Length ? u.Id.Substring(container.Length).TrimStart(':', '|') : "(whole)";
        string Cell(string t) => GameUnits.Clip(t.Replace("\r", "").Replace("\n", "⏎"), 24);

        // A table's columns are shown ALL, in order, each with its first two cells: its header is usually there.
        bool table = units.All(u => u.Id.Contains("|col", StringComparison.Ordinal));
        if (table)
            return $"{container} — table, {units.Count} columns, {texts} cells; columns with their first cells: "
                + string.Join(", ", units.OrderBy(u => int.TryParse(u.Id.AsSpan(u.Id.LastIndexOf("|col", StringComparison.Ordinal) + 4), System.Globalization.CultureInfo.InvariantCulture, out int c) ? c : 0)
                    .Select(u => $"{Name(u)} [{string.Join(" | ", u.Texts.Take(2).Select(Cell))}]"));

        string first = string.Join(" ⏐ ", largest.Texts.Distinct().Take(3).Select(t => GameUnits.Clip(t.Replace("\r", "").Replace("\n", "⏎"), 60)));
        // what else sits on the objects of its largest unit (a component fetching a translation by a key, …)
        string neighbours = world?.Line(largest, 400) is { } n ? $"; {n}" : "";

        // EVERY unit with two of its texts, while there is room. A code assembly's units are what CONSUMES its literals.
        bool code = IsCodeByUse(container, units);
        var line = new StringBuilder(code
            ? $"{container} — code, {units.Count} uses, {texts} texts; what uses its texts, with two of them:"
            : $"{container} — {units.Count} units, {texts} texts; first texts: {first}{neighbours}; units, with two of their texts:");
        foreach (var u in units.OrderByDescending(u => u.Texts.Count))
        {
            string add = $"\n  {Name(u)} ({u.Texts.Count}) [{string.Join(" | ", u.Texts.Distinct().Take(2).Select(Cell))}]";
            if (Len(line.ToString()) + Len(add) > room) { line.Append("\n  …"); break; }
            line.Append(add);
        }
        return line.ToString();
    }

    /// <summary>The containers as the model sees them: `C1 | facts`, cut into windows that fit the room a prompt may take.</summary>
    /// <param name="answer">What the answers cost so far, once one was given (<see cref="AnswerRoom"/>): a window then also leaves the room its answer will take in the server's window.</param>
    public static List<List<string>> Windows(IReadOnlyList<(string Name, List<GameUnit> Units)> containers, PromptBudget budget, SceneObjects? world, int firstNumber = 1, AnswerRoom? answer = null)
    {
        int room = budget.Room;
        var lines = containers.Select((g, i) => $"C{firstNumber + i} | {Facts(g.Name, g.Units, room, world, budget.Length)}").ToList();
        return Cut(lines, budget, answer);
    }

    /// <summary>
    /// Lines cut into questions that fit: each at most what a prompt may take (<see cref="PromptBudget.Limit"/>) and, once the cost of an answer per line is known, the instruction, the lines and their
    /// answer within the window the server gave the model — the answer of a window grows with its lines (each is named in it), so a window sized by its prompt alone can leave its answer no room.
    /// </summary>
    public static List<List<string>> Cut(IReadOnlyList<string> lines, PromptBudget budget, AnswerRoom? answer)
    {
        var windows = new List<List<string>>();
        var cur = new List<string>();
        foreach (var l in lines)
        {
            if (cur.Count > 0)
            {
                // the prompt's own room, counted as it always was (the prototype's recorded windows are cut the same)
                double prompt = budget.Tokens(string.Join("\n", cur)) + budget.Tokens(l);
                bool tooLong = prompt > budget.Limit || (answer is not null && answer.Instruction + prompt + (cur.Count + 1) * answer.PerLine > budget.ContextTokens);
                if (tooLong) { windows.Add(cur); cur = new List<string>(); }
            }
            cur.Add(l);
        }
        if (cur.Count > 0) windows.Add(cur);
        return windows;
    }

    /// <summary>
    /// What a question's answer costs per line it was shown, in tokens: the MOST any answer so far cost (never the average: a window answered above it would be cut), with the instruction it is
    /// sent with. Measured on the answers themselves — a resumed pass reads the same answers and cuts the same questions.
    /// </summary>
    public sealed record AnswerRoom(double Instruction, double PerLine);

    /// <summary>What the model is given for a window.</summary>
    public static string User(IReadOnlyList<string> window) => "Containers:\n" + string.Join("\n", window);
}
