using System.Text;
using System.Text.Json;
using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// A question put to the model that no recorded answer holds — the stop of a replay, and the tool to see why. It carries the
/// whole question, the recorded question that is closest to it and where they first differ, so that the difference between
/// what this program asks and what was asked before can be read, not guessed.
/// </summary>
public sealed class QuestionNotRecorded : Exception
{
    /// <param name="final">The model answered and its answer cannot be used (see <see cref="Final"/>); a record that does not hold the question is never final.</param>
    public QuestionNotRecorded(string asked, string source, string? nearest, int commonLength, string where, bool final = false)
        : base(Describe(asked, source, nearest, commonLength, where))
    {
        Asked = asked;
        Nearest = nearest;
        CommonLength = commonLength;
        Final = final;
        Reason = where;
    }

    /// <summary>A question a model was asked and nobody could answer: the reason (what the model said, or did not) is the message's first line.</summary>
    public QuestionNotRecorded(string asked, string reason, bool final = false) : base($"The question was not answered: {reason}\n--- the question, whole ---\n{asked}\n")
    {
        Asked = asked;
        Nearest = null;
        CommonLength = 0;
        Final = final;
        Reason = reason;
    }

    public string Asked { get; }

    /// <summary>
    /// The model wrote without reasoning and was cut at its length: the question and its answer did not fit in the context window the server gave it. A question that can be asked in parts (a
    /// window of containers, the merge of families) is asked again in two halves: the event is the cut, never a size guessed beforehand.
    /// </summary>
    public bool DidNotFit { get; init; }

    /// <summary>
    /// Whether the MODEL answered and nothing of it can be used, after every try it is given (the socle's checks refused it, it ran away to its length limit or came back empty after another
    /// draw, it is not the shape asked for): asked again as it is, it fails the same way. Kept so a later pass does not ask it again, and the step it belongs to is finished with it said.
    /// False when the SERVER gave no answer (not there, cut, an error of its own): that is asked again when the pass goes on.
    /// </summary>
    public bool Final { get; }

    /// <summary>Why, in a few words: what the model or the server did.</summary>
    public string Reason { get; }
    public string? Nearest { get; }

    /// <summary>How many characters the question and the nearest recorded one share from the start.</summary>
    public int CommonLength { get; }

    /// <summary>The same question, said final (<see cref="Final"/>) or not.</summary>
    public QuestionNotRecorded AsFinal(bool final) => final == Final ? this : new QuestionNotRecorded(Asked, Reason, final);

    private static string Describe(string asked, string source, string? nearest, int common, string where)
    {
        var sb = new StringBuilder();
        sb.Append("A question is not in ").Append(source).Append(": nothing is asked, the replay stops here.\n");
        sb.Append("--- the question, whole ---\n").Append(asked).Append('\n');
        if (nearest is null)
        {
            sb.Append("--- nothing is recorded in that file ---\n");
            return sb.ToString();
        }
        sb.Append($"--- the nearest recorded question ({common} characters alike from the start), whole ---\n").Append(nearest).Append('\n');
        sb.Append("--- where they first differ ---\n").Append(where).Append('\n');
        return sb.ToString();
    }

    /// <summary>Where two texts first differ: the line and the column, and the two lines with the first different character named.</summary>
    internal static string FirstDifference(string asked, string recorded, int common)
    {
        int line = 1, column = 1;
        for (int i = 0; i < common; i++)
        {
            if (asked[i] == '\n') { line++; column = 1; }
            else column++;
        }
        string LineOf(string s)
        {
            int start = common == 0 ? 0 : s.LastIndexOf('\n', Math.Min(common, s.Length) - 1) + 1;
            int end = s.IndexOf('\n', Math.Min(common, s.Length));
            return end < 0 ? s.Substring(start) : s.Substring(start, end - start);
        }
        string Mark(string s) => common >= s.Length ? "(the text ends here)" : $"{Printable(s[common])} (U+{(int)s[common]:X4})";
        return $"line {line}, column {column}\n  asked:    {LineOf(asked)}\n  recorded: {LineOf(recorded)}\n"
            + $"  the first different character: asked {Mark(asked)}, recorded {Mark(recorded)}";
    }

    private static string Printable(char c) => c switch { '\n' => "\\n", '\r' => "\\r", '\t' => "\\t", ' ' => "a space", _ => c.ToString() };
}

/// <summary>
/// A QUESTION A PASS LEFT WITHOUT AN ANSWER, as a person reads it: the step, what it was about (the text to translate, the place the question showed), whether it is final (the model
/// could not: the step is finished with it said) or a failure of the server (asked again when the pass goes on), and why.
/// </summary>
public sealed record LeftQuestion(string Step, string About, bool Final, string Reason)
{
    public static LeftQuestion Of(string step, QuestionNotRecorded left) => new(step, AboutOf(step, left.Asked), left.Final, left.Reason.Split('\n')[0]);

    /// <summary>What a question was about, in one line: a text of the translation is the text itself (its note and the draw's number left out), another question the place it showed.</summary>
    public static string AboutOf(string step, string asked)
    {
        string question = AskedRoutes.Sent(asked);
        if (step is "translation" or "glossary") return LineQuestion.IsRepass(question, out _, out var payload) ? LineQuestion.Split(payload).Line : LineQuestion.Split(question).Line;
        foreach (var line in question.Split('\n'))
        {
            const string place = "Where the game keeps them: ";
            if (line.StartsWith(place, StringComparison.Ordinal)) return line.Substring(place.Length).TrimSpaces();
        }
        return question.Split('\n')[0].TrimSpaces();
    }
}

/// <summary>
/// WHERE A STEP GETS THE ANSWER to a question: from a record (<see cref="RecordedAnswers{T}"/>) or from the one door a real pass asks through
/// (<see cref="PassAsker"/>, via <see cref="AskedAnswers"/>). A step reads this and never knows which: that is what lets the same step be
/// replayed from a record and run for real.
/// </summary>
public interface IAnswers<T>
{
    /// <summary>The answer to a question, or <see cref="QuestionNotRecorded"/> when nobody can give it (nothing is asked beyond that).</summary>
    T Get(string question);
}

/// <summary>
/// The answers a model gave to questions, kept by the exact text of the question and read WITHOUT being changed: the
/// files the prototype wrote (`*.byquestion.json`). Replaying a step is asking this store instead of the model; a question
/// it does not hold stops the replay (<see cref="QuestionNotRecorded"/>), it is never asked.
///
/// A question is compared with its line ends as LF: the prototype wrote some with the system's (CRLF on Windows), and a
/// question is written with LF here, the same on every system.
/// </summary>
public sealed class RecordedAnswers<T> : IAnswers<T>
{
    private readonly Dictionary<string, T> _answers = new(StringComparer.Ordinal);
    private readonly string[] _sorted;

    internal RecordedAnswers(string source, IEnumerable<KeyValuePair<string, T>> entries, int withCrLf)
    {
        Source = source;
        WithCrLf = withCrLf;
        foreach (var (question, answer) in entries) _answers[WithLfLineEnds(question)] = answer;
        _sorted = _answers.Keys.ToArray();
        Array.Sort(_sorted, StringComparer.Ordinal);
    }

    /// <summary>The file these answers were read from, as said when a question is missing from it.</summary>
    public string Source { get; }

    public int Count => _answers.Count;

    /// <summary>How many recorded questions hold CRLF line ends: the ones the prototype wrote on Windows.</summary>
    public int WithCrLf { get; }

    /// <summary>The recorded questions, line ends as LF, in ordinal order.</summary>
    public IReadOnlyList<string> Questions => _sorted;

    /// <summary>The question with LF alone, as the socle writes line ends (a lone CR is a line end too).</summary>
    public static string WithLfLineEnds(string question) => UnityGameTranslator.Common.LineEndings.ToLf(question)!;

    public bool TryGet(string question, out T answer) => _answers.TryGetValue(WithLfLineEnds(question), out answer!);

    /// <summary>The answer recorded for a question, or <see cref="QuestionNotRecorded"/>.</summary>
    public T Get(string question)
    {
        string q = WithLfLineEnds(question);
        if (_answers.TryGetValue(q, out var answer)) return answer;
        throw Missing(q);
    }

    private QuestionNotRecorded Missing(string asked)
    {
        if (_sorted.Length == 0) return new QuestionNotRecorded(asked, Source, null, 0, "");
        // The recorded question that shares the longest start is next to where this one would sort.
        int at = Array.BinarySearch(_sorted, asked, StringComparer.Ordinal);
        if (at < 0) at = ~at;
        string? best = null;
        int bestLength = -1;
        foreach (int i in new[] { at - 1, at })
        {
            if (i < 0 || i >= _sorted.Length) continue;
            int common = CommonPrefix(asked, _sorted[i]);
            if (common > bestLength) { best = _sorted[i]; bestLength = common; }
        }
        return new QuestionNotRecorded(asked, Source, best, bestLength, QuestionNotRecorded.FirstDifference(asked, best!, bestLength));
    }

    private static int CommonPrefix(string a, string b)
    {
        int n = Math.Min(a.Length, b.Length), i = 0;
        while (i < n && a[i] == b[i]) i++;
        return i;
    }
}

/// <summary>Reads the answer files of the prototype (a JSON object: the question → its answer), never writing to them.</summary>
public static class RecordedAnswers
{
    /// <summary>The glossary a cold translation kept beside its file: a term in lower case to its word in the target language.</summary>
    public static Dictionary<string, string> ReadGlossary(string path) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllBytes(path)) ?? new Dictionary<string, string>();

    /// <summary>
    /// The translation each text of a file a cold translation left stands for: the FINAL answer of each key (what the passes after the
    /// first — capitals, final marks, the lexicon — left), not the questions asked on the way. A line of the file is an object with a `v`;
    /// the file's own metadata (`_uuid`, `_lists`…) is none. Never written to.
    /// </summary>
    public static Dictionary<string, string> ReadFinalLines(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
        var lines = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var p in doc.RootElement.EnumerateObject())
            if (p.Value.ValueKind == JsonValueKind.Object && p.Value.TryGetProperty("v", out var v) && v.ValueKind == JsonValueKind.String)
                lines[p.Name] = v.GetString()!;
        return lines;
    }

    /// <summary>Questions whose answer is yes or no (`code-holds.byquestion.json`, `route-language.byquestion.json`).</summary>
    public static RecordedAnswers<bool> ReadFlags(string path) => Read(path, e => e.GetBoolean());

    /// <summary>Questions whose answer is the model's reply, as text (`selection-cache.json`, `shaping-cache.json`, `holes-cache-units.json`).</summary>
    public static RecordedAnswers<string> ReadReplies(string path) => Read(path, e => e.GetString() ?? "");

    /// <summary>Questions asked two or three times, each answer kept (`route-three.byquestion.json`).</summary>
    public static RecordedAnswers<IReadOnlyList<string>> ReadAnswers(string path) =>
        Read<IReadOnlyList<string>>(path, e => e.EnumerateArray().Select(a => a.GetString() ?? "").ToList());

    private static RecordedAnswers<T> Read<T>(string path, Func<JsonElement, T> answer)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var doc = JsonDocument.Parse(stream);
        var entries = doc.RootElement.EnumerateObject().Select(p => new KeyValuePair<string, T>(p.Name, answer(p.Value))).ToList();
        return new RecordedAnswers<T>(Path.GetFileName(path), entries, entries.Count(p => p.Key.Contains("\r\n", StringComparison.Ordinal)));
    }
}

/// <summary>What the routing question's several answers say: the majority of the answers recorded for it.</summary>
public static class RoutingAnswer
{
    /// <summary>
    /// The word a model's reply says: « all », « some » or « none », from the object its schema asks for (`{"answer": "all"}`, written however the server spaces it); null when the reply is not that.
    /// ⚠ The record of the prototype keeps the words alone, a model sends the object: both go through here before the draws are compared, or two replies that differ by a space are two answers.
    /// </summary>
    public static string? WordOf(string reply)
    {
        // a reply that does not even look like the object is no answer, and nothing to say about
        if (!UnityGameTranslator.Common.Spaces.TrimSpacesStart(reply).StartsWith('{')) return null;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(reply);
            return doc.RootElement.TryGetProperty("answer", out var a) && a.ValueKind == System.Text.Json.JsonValueKind.String && a.GetString() is "all" or "some" or "none" ? a.GetString() : null;
        }
        catch (System.Text.Json.JsonException ex)
        {
            Faults.Say("RoutingAnswer.WordOf", ex, reply.Length > 200 ? reply[..200] + "…" : reply);
            return null;
        }
    }

    private static int Rank(string a) => a == "all" ? 0 : a == "some" ? 1 : a == "none" ? 2 : 3;

    /// <summary>
    /// "all", "some" or "none" from the recorded answers: the majority of three, the third counting only when the first two
    /// differ — which gives the same answer. A three-way tie goes to the answer that keeps more (keeping wrongly costs time,
    /// dropping shows). Null when the record is too short to say (two answers that differ, no third).
    /// </summary>
    public static string? Of(IReadOnlyList<string> answers)
    {
        if (answers.Count < 2 || answers[0] != answers[1] && answers.Count < 3) return null;
        return answers.GroupBy(a => a).OrderByDescending(g => g.Count()).ThenBy(g => Rank(g.Key)).First().Key;
    }
}
