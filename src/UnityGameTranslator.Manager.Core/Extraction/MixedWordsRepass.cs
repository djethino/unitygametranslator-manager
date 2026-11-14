using System.Text;
using System.Text.RegularExpressions;
using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// A WORD HALF IN ONE SCRIPT, HALF IN ANOTHER: the model started a word in the target's script and ended it in the source's (`Marrow` « मarrow », `Nectar` « नectar », `pilgrim` « पिलgrim »:
/// 59 lines of 10 610 into Hindi, the title of the first area among them). Seen without naming a script (<see cref="Of"/>), asked again told which word, kept when no word is mixed any more.
/// Last, on the line as every step left it: a note's rewriting may hold such a word too, and a line that had a note is asked without it (counted).
///
/// The earlier answer is NOT quoted: shown its own line, the model gave it back (16 of 68 lines mended). Only the word is named; and the same question at temperature 0 gives the same word,
/// so a second and a third try go at the repair temperature, each with a seed of its own.
/// </summary>
public static class MixedWordsRepass
{
    /// <summary>The name of the repass in the ledger: its first attempt. The next ones are <see cref="AttemptName"/>.</summary>
    public const string Name = "mix2";

    /// <summary>At most this many attempts: the first at the job's own warmth, the next ones at the repair temperature.</summary>
    public const int Attempts = 3;

    public static string AttemptName(int attempt) => attempt == 0 ? Name : Name + ":" + attempt;

    /// <summary>The attempt a repass name stands for, or false when it is no attempt of this repass.</summary>
    public static bool IsAttempt(string repass, out int attempt)
    {
        attempt = 0;
        if (repass == Name) return true;
        return repass.StartsWith(Name + ":", StringComparison.Ordinal) && int.TryParse(repass.AsSpan(Name.Length + 1), System.Globalization.CultureInfo.InvariantCulture, out attempt) && attempt > 0 && attempt < Attempts;
    }

    /// <summary>How an attempt is asked: the first as the job says, the next ones at the repair temperature, each with a seed of its own.</summary>
    public static ModelJob AttemptJob(ModelJob job, int attempt) => attempt == 0 ? job : new ModelJob
    {
        Instructions = job.Instructions,
        Temperature = Math.Max(job.RepairTemperature, job.Temperature),
        Seed = (job.RepairSeed ?? job.Seed) is int s ? s + attempt : null,
        RepairTemperature = job.RepairTemperature, RepairSeed = job.RepairSeed, Attempts = job.Attempts, OnAttempt = job.OnAttempt,
    };

    private static readonly Regex Markup = new(@"<[^<>]*>|\[![^\]]*\]", RegexOptions.CultureInvariant);
    private static readonly Regex Words = new(@"[\p{L}\p{M}]+", RegexOptions.CultureInvariant);

    /// <summary>A word's runs: each stretch of one script, a mark or a letter of no script staying with the run it follows.</summary>
    private static List<(string Script, string Text)> Runs(string word)
    {
        var runs = new List<(string, string)>();
        string? script = null;
        var sb = new StringBuilder();
        for (int i = 0; i < word.Length; i += TextChars.Width(word, i))
        {
            int cp = char.ConvertToUtf32(word, i);
            string? s = Writing.ScriptOfLetter(cp);
            if (s is not null && script is not null && s != script) { runs.Add((script, sb.ToString())); sb.Clear(); }
            if (s is not null) script = s;
            sb.Append(char.ConvertFromUtf32(cp));
        }

        if (sb.Length > 0 && script is not null) runs.Add((script, sb.ToString()));
        return runs;
    }

    /// <summary>
    /// The words of an answer written half in one script and half in another, the source's: a word holding letters of a script the source has and of one it has not, where the part in the
    /// source's script is not a whole run of the source — « मarrow » for `Marrow` (« arrow » is no word of the line). A source word kept whole beside the target's letters is none
    /// (`加入我们的Discord`, a script written without spaces; a name left as written). Scripts from Unicode's data (<see cref="Writing.ScriptOfLetter"/>); marks and letters of no script stay with
    /// the run they follow.
    /// </summary>
    /// <param name="targetScripts">The scripts the target language is written in (the catalogue's), or none known: a part in a THIRD script glued to the target's letters is such a word too
    /// (« पилиग्रिम », Cyrillic inside Hindi).</param>
    public static IEnumerable<string> Of(string key, string answer, IReadOnlyCollection<string> targetScripts)
    {
        var sourceRuns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sourceScripts = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match m in Words.Matches(Markup.Replace(key, " ")))
            foreach (var (script, text) in Runs(m.Value)) { sourceScripts.Add(script); sourceRuns.Add(text); }

        foreach (Match m in Words.Matches(Markup.Replace(answer, " ")))
        {
            var runs = Runs(m.Value);
            if (runs.Count < 2 || !runs.Any(r => !sourceScripts.Contains(r.Script))) continue;
            if (runs.Any(r => sourceScripts.Contains(r.Script) && !sourceRuns.Contains(r.Text))) yield return m.Value;
            else if (runs.Any(r => targetScripts.Contains(r.Script)) && runs.Any(r => !targetScripts.Contains(r.Script) && !sourceScripts.Contains(r.Script))) yield return m.Value;
        }
    }

    /// <summary>The note a line is asked again with: the words named, never the earlier answer.</summary>
    public static string Note(IEnumerable<string> mixed) =>
        $"Write every word whole, in one script: an earlier answer wrote {string.Join(", ", mixed.Select(JsonText.Quote))}, a word begun in one script and ended in another.";

    /// <summary>Whether an answer ends the repass: it is a translation (not the text itself) and holds no mixed word.</summary>
    public static bool Settled(string key, string? answer, IReadOnlyCollection<string> targetScripts) =>
        answer is not null && answer != key && !Of(key, answer, targetScripts).Any();

    /// <summary>What the repass did: lines with a mixed word, the requests it cost, the lines kept, those among them that had a note.</summary>
    public sealed record Counts(int Lines, int Asked, int Kept, int HadNote);

    /// <param name="keys">The texts of the game: each non-derived one, in the order of their text.</param>
    /// <param name="isDerived">A text that follows another's translation: never asked.</param>
    /// <param name="hadNote">Whether a text was asked with a note in the main pass (counted, not a reason to leave it).</param>
    /// <param name="lines">The translations; the ones kept are written into it.</param>
    /// <param name="ask">An attempt's name (<see cref="AttemptName"/>) and the text with its note to the answer, or null.</param>
    public static Counts Run(IReadOnlyList<string> keys, Func<string, bool> isDerived, Func<string, bool> hadNote, Dictionary<string, string> lines, IReadOnlyCollection<string> targetScripts, Func<string, string, string?> ask)
    {
        int asked = 0, kept = 0, withNote = 0, found = 0;
        foreach (var key in keys.Where(k => !isDerived(k)).OrderBy(k => k, StringComparer.Ordinal))
        {
            if (!lines.TryGetValue(key, out var was) || was == key) continue;
            var mixed = Of(key, was, targetScripts).Distinct(StringComparer.Ordinal).ToList();
            if (mixed.Count == 0) continue;
            found++;
            if (hadNote(key)) withNote++;
            string payload = LineQuestion.Key(key, Note(mixed));
            string? now = null;
            for (int attempt = 0; attempt < Attempts; attempt++)
            {
                asked++;
                string? given = ask(AttemptName(attempt), payload);
                if (given is not null) now = given;
                if (Settled(key, given, targetScripts)) break;
            }

            if (Settled(key, now, targetScripts)) { lines[key] = now!.TrimSpaces(); kept++; }
        }

        return new Counts(found, asked, kept, withNote);
    }
}
