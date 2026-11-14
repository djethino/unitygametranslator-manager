using System.Text.RegularExpressions;
using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// WHICH WORDS OF A TRANSLATION FILE ARE THE SOURCE SIDE'S and which the target's — read from the file itself, no language named. A word met in five source texts or more and in a tenth
/// as many translations at most is a source word; the same the other way round is a target word. An answer is still in the source language when more than half of its words are source
/// words and they outnumber its target words three to one: `NO ou SO` holds a target word beside two that look English, and stays; « As an AI assistant, I don't have… » holds one beside
/// twenty. The thresholds are the prototype's, measured on eight files (39 flagged, 34 wrong answers; the 5 others a title in another script, identifiers and a debug label).
///
/// ⚠ A script written without spaces gives its runs of letters as words: the measure is coarse there, and an answer in a THIRD language is seen only when the source side holds that
/// language too.
/// </summary>
public sealed class SourceSideWords
{
    private static readonly Regex Word = new(@"(?:\p{L}\p{M}*){2,}", RegexOptions.Compiled);
    private static readonly Regex Markup = new(@"<[^>]*>|\[![^\]]*\]|\\n|\n", RegexOptions.Compiled);
    private static readonly Regex Spaces = new(@"^\s*$", RegexOptions.Compiled);
    private readonly Dictionary<string, int> _source = new(StringComparer.Ordinal), _target = new(StringComparer.Ordinal);

    private static string Clean(string s) => Markup.Replace(s, " ");

    public static List<string> Words(string s) => Word.Matches(Clean(s)).Select(m => m.Value.ToLowerInvariant()).ToList();

    public SourceSideWords(IEnumerable<(string Key, string Line)> lines)
    {
        foreach (var (key, line) in lines)
        {
            foreach (var w in Words(key).Distinct()) _source[w] = _source.TryGetValue(w, out int n) ? n + 1 : 1;
            foreach (var w in Words(line).Distinct()) _target[w] = _target.TryGetValue(w, out int n) ? n + 1 : 1;
        }
    }

    private int Source(string w) => _source.TryGetValue(w, out int n) ? n : 0;
    private int Target(string w) => _target.TryGetValue(w, out int n) ? n : 0;
    private bool SourceWord(string w) => Source(w) >= 5 && Target(w) * 10 <= Source(w);
    private bool TargetWord(string w) => Target(w) >= 5 && Source(w) * 10 <= Target(w);

    /// <summary>A capital followed by small letters: case is Unicode's, and a script without case has no such word.</summary>
    private static bool Titled(string w) =>
        UnicodeCategories.Of(w, 0) is "Lu" or "Lt" && w.Skip(1).Any(c => UnicodeCategories.Of(c.ToString(), 0) == "Ll");

    /// <summary>
    /// A NAME OF SEVERAL WORDS copied into an answer that translated the rest (`Happy Home Apartments` → « Appartements Happy Home ») is the name's, not the source language's: two or more
    /// words in a row, each a capital followed by small letters.
    /// </summary>
    private static HashSet<string> NameWords(string key)
    {
        string s = Clean(key);
        var names = new HashSet<string>(StringComparer.Ordinal);
        var run = new List<Match>();
        void Close() { if (run.Count >= 2) foreach (var m in run) names.Add(m.Value); }
        foreach (Match m in Word.Matches(s))
        {
            if (Titled(m.Value) && run.Count > 0 && Spaces.IsMatch(s.Substring(run[^1].Index + run[^1].Length, m.Index - run[^1].Index - run[^1].Length)))
                run.Add(m);
            else
            {
                Close();
                run.Clear();
                if (Titled(m.Value)) run.Add(m);
            }
        }

        Close();
        return names;
    }

    /// <summary>Whether an answer is still written in the source language: its words, a copied name aside only when the answer also writes a word its key does not hold.</summary>
    public bool StillSource(string answer, string key)
    {
        var shown = Word.Matches(Clean(answer)).Select(m => m.Value).ToList();
        var inKey = Words(key).ToHashSet(StringComparer.Ordinal);
        bool translatedSome = shown.Any(w => !inKey.Contains(w.ToLowerInvariant()));
        var names = translatedSome ? NameWords(key) : new HashSet<string>();
        var ws = shown.Where(w => !names.Contains(w)).Select(w => w.ToLowerInvariant()).ToList();
        if (ws.Count < 2) return false;
        int src = ws.Count(SourceWord);
        return src * 2 > ws.Count && src > 3 * ws.Count(TargetWord);
    }

    /// <summary>The texts whose answer is still in the source language: asked again, told it is a line the player reads.</summary>
    public static IReadOnlyList<(string Key, string Line)> Flagged(IEnumerable<string> keys, Func<string, bool> isDerived, Func<string, string?> line)
    {
        var all = keys.Where(k => !isDerived(k)).Select(k => (Key: k, Line: line(k))).Where(p => p.Line is not null && p.Line != p.Key).Select(p => (p.Key, Line: p.Line!)).ToList();
        var side = new SourceSideWords(all);
        return all.Where(p => side.StillSource(p.Line, p.Key)).ToList();
    }

    /// <summary>
    /// Whether an answer REWORDS its line: the words the two share, over the words of both (Dice), 0.4 at least. An answer beside the line (`TRANSLATE THE FOLLOWING PHRASES` → « Please provide the
    /// phrases you would like translated. ») was translated in turn — an assistant's reply where the game says something else.
    /// </summary>
    public static bool Rewords(string key, string earlier)
    {
        var lineWords = Words(key).ToHashSet(StringComparer.Ordinal);
        var earlierWords = Words(earlier).ToHashSet(StringComparer.Ordinal);
        return lineWords.Count + earlierWords.Count > 0 && 2.0 * lineWords.Count(earlierWords.Contains) / (lineWords.Count + earlierWords.Count) >= 0.4;
    }

    /// <summary>The note of the third question: the earlier answer, and that it stayed in the source language.</summary>
    public static string Third(string readNote, string earlier, string from, string target) =>
        $"{readNote} An earlier answer, {JsonText.Quote(earlier)}, was still written in {from}, not in {target}.";
}
