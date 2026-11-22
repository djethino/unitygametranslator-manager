using System.Text;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>One question put to a model, with the model's whole answer.</summary>
/// <param name="Step">The step of the chain that asked (`routing`, `selection`, `shaping`, `holes`, `translation`…): one file per step.</param>
/// <param name="Pass">The run that asked: 1, 2… Later passes add lines; they never replace one.</param>
/// <param name="Model">The model that answered, as named to the server.</param>
/// <param name="Effort">The reasoning level asked of it (`none`, `low`, or empty for the model's own default).</param>
/// <param name="Rule">The fingerprint of the instruction the step sent beside the question (<see cref="QuestionLedger.RuleOf"/>): the instruction is not in the question's text, and an answer to another instruction is not this one's.</param>
/// <param name="Question">The exact text sent, line ends as LF: what a replay is looked up by.</param>
/// <param name="Answer">The model's reply as it came, never read into anything: the step that asked reads it as it did.</param>
public sealed record LedgerEntry(string Step, int Pass, string Model, string Effort, string Rule, string Question, string Answer);

/// <summary>
/// WHAT A MODEL SAID, BY QUESTION — the record a real pass leaves and a replay reads. One file per step in a game's folder,
/// one line per answer, APPENDED: a repeated question adds a line (the latest pass is the answer), nothing is overwritten and the
/// file never shrinks, so a pass can be stopped anywhere and picked up where it was.
///
/// 🔴 It is what makes « replayed » mean « proved » later: a question found here, for the model, the level AND the instruction that are
/// asked for, was asked and answered; one found here for ANOTHER model or level is said to be (not stood in for); one not found is not asked
/// by a replay, it stops it (<see cref="QuestionNotRecorded"/>). A text of the game is in it: it stays on the machine, never in a
/// repository, never sent.
///
/// A line is `{"pass":N,"model":"…","effort":"…","rule":"…","question":"…","answer":"…"}`; a text is JSON-escaped exactly, half of a surrogate
/// pair included (a game's text may hold one, which a JSON reader refuses).
/// </summary>
public sealed class QuestionLedger
{
    private readonly string _folder;

    public QuestionLedger(string folder) { _folder = folder; }

    private string FileOf(string step) => Path.Combine(_folder, step + ".ledger.jsonl");

    /// <summary>The file a step's answers are kept in.</summary>
    public string PathOf(string step) => FileOf(step);

    /// <summary>
    /// The register beside a step that keeps the questions its model could NOT answer, each with why (<see cref="QuestionNotRecorded.Final"/>): a line like an answer's, the reason in the
    /// answer's place. A later pass meets them there and does not ask them again; the person's « Ask again » empties it for a step.
    /// </summary>
    public static string LeftOf(string step) => "left-" + step;

    /// <summary>Adds an answer to its step's file: one line, written whole.</summary>
    public void Append(LedgerEntry entry)
    {
        var bytes = LineOf(entry);
        lock (_gate)
        {
            var file = Open(FileOf(entry.Step));
            file.Write(bytes, 0, bytes.Length);
            // handed to the system, which keeps it when the program is stopped or killed; the disk is asked only by Settle, when a step or the pass ends (a failure of the system itself could lose what came after the last Settle: the answers are asked again)
            file.Flush();
        }
    }

    private static byte[] LineOf(LedgerEntry entry)
    {
        string line = "{\"pass\":" + entry.Pass + ",\"model\":" + Quote(entry.Model) + ",\"effort\":" + Quote(entry.Effort) + ",\"rule\":" + Quote(entry.Rule) + ",\"question\":" + Quote(RecordedAnswers<string>.WithLfLineEnds(entry.Question)) + ",\"answer\":" + Quote(entry.Answer) + "}\n";
        return new UTF8Encoding(false).GetBytes(line);
    }

    // 🔴 A file stays OPEN from its first answer to Settle. Opened and closed for each answer, an append cost what the file's size made it (measured on real files, 200 appends each: 5.5 ms at 0 MB,
    // 412 ms at 5 MB, 809 ms at 10 MB; kept open: 0.0, 2.1 and 4.0 ms), so a long pass slowed with every answer it gave. Shared for reading and deleting, so what reads the ledger while the pass writes it is not refused.
    private readonly object _gate = new();
    private readonly Dictionary<string, FileStream> _open = new(StringComparer.Ordinal);

    private FileStream Open(string path)
    {
        if (_open.TryGetValue(path, out var held)) return held;
        Directory.CreateDirectory(_folder);
        var file = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
        // a file stopped in the middle of a line (the program killed while writing) ends with no line end: the answer written now starts its own line, or both would be one line nobody can read
        if (file.Length > 0)
        {
            file.Seek(-1, SeekOrigin.End);
            if (file.ReadByte() != '\n') file.WriteByte((byte)'\n');
        }

        file.Seek(0, SeekOrigin.End);
        _open[path] = file;
        return file;
    }

    /// <summary>Asks the disk to keep every answer written since the last time and lets the files go: called when a step ends and when the pass stops or ends, never per answer.</summary>
    public void Settle()
    {
        lock (_gate)
        {
            foreach (var file in _open.Values)
            {
                file.Flush(true);
                file.Dispose();
            }

            _open.Clear();
        }
    }

    private void Release(string path)
    {
        lock (_gate)
        {
            if (!_open.Remove(path, out var file)) return;
            file.Flush(true);
            file.Dispose();
        }
    }

    /// <summary>
    /// Takes the answers of a step that <paramref name="match"/> accepts out of its file, and keeps the others as they were: the one act that makes the ledger shorter (a pass only adds).
    /// The file is written whole beside itself and put in its place, so a failure leaves the old one. Returns how many questions went (a question asked twice counts once).
    /// </summary>
    public int Remove(string step, Func<LedgerEntry, bool> match)
    {
        string path = FileOf(step);
        if (!File.Exists(path)) return 0;
        Release(path);
        var entries = Read(step, out var unreadable);
        if (unreadable.Count > 0) throw new InvalidOperationException($"the answers of {step} hold a line that cannot be read ({unreadable[0]}): nothing is removed from them");
        var gone = entries.Where(match).ToList();
        if (gone.Count == 0) return 0;
        string temp = path + ".tmp";
        File.Delete(temp);
        // written under the name of a temporary step file, then put in place
        File.WriteAllBytes(temp, entries.Where(e => !match(e)).SelectMany(LineOf).ToArray());
        File.Move(temp, path, overwrite: true);
        return gone.Select(e => (e.Model, e.Effort, e.Rule, e.Question)).Distinct().Count();
    }

    // the pass may be writing this file as it is read (the writer's stream is shared): read it as shared too
    private static IEnumerable<string> ReadLinesOf(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, new UTF8Encoding(false, false));
        while (reader.ReadLine() is { } line) yield return line;
    }

    /// <summary>The number the next pass of a step takes: one more than the last it has recorded.</summary>
    public int NextPass(string step) => Read(step, out _).Select(e => e.Pass).DefaultIfEmpty(0).Max() + 1;

    /// <summary>Every answer of a step, in the order written. A line that cannot be read is NAMED in <paramref name="unreadable"/> (its number and why), never skipped quietly.</summary>
    public IReadOnlyList<LedgerEntry> Read(string step, out IReadOnlyList<string> unreadable)
    {
        var entries = new List<LedgerEntry>();
        var bad = new List<string>();
        unreadable = bad;
        string path = FileOf(step);
        if (!File.Exists(path)) return entries;
        int n = 0;
        foreach (var line in ReadLinesOf(path))
        {
            n++;
            if (line.Length == 0) continue;
            try { entries.Add(Parse(step, line)); }
            catch (FormatException ex) { bad.Add($"line {n}: {ex.Message}"); }
        }
        return entries;
    }

    /// <summary>
    /// The answers a step holds for ONE model, level and instruction, as a store a replay reads: the latest pass wins for a question asked twice.
    /// </summary>
    public RecordedAnswers<string> Store(string step, string model, string effort, string rule)
    {
        var mine = Read(step, out _).Where(e => e.Model == model && e.Effort == effort && e.Rule == rule).OrderBy(e => e.Pass)
            .Select(e => new KeyValuePair<string, string>(e.Question, e.Answer));
        return new RecordedAnswers<string>(FileOf(step), mine, 0);
    }

    /// <summary>The models and levels a question was answered by: what a replay says when it holds the question for another one.</summary>
    public IReadOnlyList<(string Model, string Effort, string Rule)> AnsweredBy(string step, string question)
    {
        string q = RecordedAnswers<string>.WithLfLineEnds(question);
        return Read(step, out _).Where(e => e.Question == q).Select(e => (e.Model, e.Effort, e.Rule)).Distinct().ToList();
    }

    /// <summary>
    /// The fingerprint of an instruction: the first sixteen hexadecimal digits of the SHA-256 of its text, line ends as LF. A step puts it
    /// in every line it records; an instruction that changes by one letter is another one, and its old answers are not read as its own.
    /// </summary>
    public static string RuleOf(string instruction) =>
        UnityGameTranslator.Common.Ascii.Lower(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(RecordedAnswers<string>.WithLfLineEnds(instruction)))).Substring(0, 16));

    // ── a line, exactly ──────────────────────────────────────────────────────────────────────────

    private static string Quote(string s)
    {
        var sb = new StringBuilder("\"");
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) { sb.Append(c).Append(s[++i]); continue; }
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < ' ' || char.IsSurrogate(c) || c == '\u0085' || c == '\u2028' || c == '\u2029') sb.Append("\\u").Append(((int)c).ToString("x4"));
                    else sb.Append(c);
                    break;
            }
        }
        return sb.Append('"').ToString();
    }

    private static LedgerEntry Parse(string step, string line)
    {
        int at = 0;
        void Expect(string text)
        {
            if (string.CompareOrdinal(line, at, text, 0, text.Length) != 0) throw new FormatException($"expected `{text}`");
            at += text.Length;
        }
        string Text()
        {
            Expect("\"");
            int start = at - 1;
            while (at < line.Length && line[at] != '"') at += line[at] == '\\' ? 2 : 1;
            if (at >= line.Length) throw new FormatException("a text is not closed");
            at++;
            return JsonText.Unquote(line.Substring(start, at - start));
        }
        Expect("{\"pass\":");
        int digits = at;
        while (at < line.Length && line[at] is >= '0' and <= '9') at++;
        if (!int.TryParse(line.AsSpan(digits, at - digits), System.Globalization.CultureInfo.InvariantCulture, out int pass)) throw new FormatException("no pass number");
        Expect(",\"model\":"); string model = Text();
        Expect(",\"effort\":"); string effort = Text();
        Expect(",\"rule\":"); string rule = Text();
        Expect(",\"question\":"); string question = Text();
        Expect(",\"answer\":"); string answer = Text();
        Expect("}");
        if (at != line.Length) throw new FormatException("something follows the line");
        return new LedgerEntry(step, pass, model, effort, rule, question, answer);
    }
}
