using System.Text.RegularExpressions;
using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>
/// Words in order found without a regular expression: the answer is the answer the runtime's `\p{L}\p{M}\p{Nd}\p{Pc}` regular expressions gave, on random texts of the first plane (the one place the two
/// read the same characters: the regular expression read a pair of surrogates as two characters, the sweep reads one). Every text here is invented.
/// </summary>
internal static class WordSequenceChecks
{
    private const string WordClass = @"\p{L}\p{M}\p{Nd}\p{Pc}";

    // letters of three scripts, a combining mark, two digits, a connector, the spaces of several widths, signs, an unassigned code point, a lone surrogate
    private static readonly string[] Alphabet =
    {
        "a", "b", "é", "Z", "я", "炎", "ا", "́", "3", "٣", "_", "‿", " ", " ", "\t", " ", "　", " ", "\n", "*", "-", "#", ".", "<", "'", "͸", "\uD800",
    };

    private static readonly string[] Words = { "ab", "a", "é", "abé", "я", "炎", "aZ", "b3", "ab_a" };

    private static string Text(Random r)
    {
        var sb = new System.Text.StringBuilder();
        for (int n = r.Next(0, 24); n > 0; n--) sb.Append(r.Next(4) == 0 ? Words[r.Next(Words.Length)] : Alphabet[r.Next(Alphabet.Length)]);
        return sb.ToString();
    }

    public static void SameAsTheRegularExpression()
    {
        Program.Section("Words in order: the answer of the regular expressions they replace, on random texts");
        var r = new Random(20261114);
        int texts = 0, differences = 0;
        string first = "";
        for (int n = 0; n < 6000; n++)
        {
            string text = Text(r);
            var ws = Enumerable.Range(0, r.Next(1, 4)).Select(_ => Words[r.Next(Words.Length)]).ToArray();
            string signs = r.Next(2) == 0 ? "" : @"\*";
            var syntax = signs == "" ? TermSyntax.None : TermSyntax.Between('*', '*');
            texts++;

            // 1. whole words, any run of spaces, guarded (the capitals' matcher, the bare-terms copy count)
            var old1 = new Regex("(?<![" + WordClass + signs + "])" + string.Join(@"\s+", ws.Select(Regex.Escape)) + "(?![" + WordClass + signs + "])", RegexOptions.CultureInvariant);
            var new1 = new WordSequence(ws.Select(w => new WordSequence.Part(new[] { w }, 0)).ToList(), anySpace: true, guarded: true, syntax);
            Same(old1.Matches(text).Select(m => (m.Index, m.Length)).ToList(), new1.Matches(text), "whole words", text, ws);

            // 2. a name: one space, a form of each word (at most half its length more), the first in either case
            string Forms(string w) => Regex.Escape(w) + "[" + WordClass + "]{0," + w.Length / 2 + "}";
            var old2 = new Regex("(?<![" + WordClass + signs + "])" + string.Join(" ", ws.Select(Forms)) + "(?![" + WordClass + signs + "])", RegexOptions.CultureInvariant);
            var new2 = new WordSequence(ws.Select(w => new WordSequence.Part(new[] { w }, w.Length / 2)).ToList(), anySpace: false, guarded: true, syntax);
            Same(old2.Matches(text).Select(m => (m.Index, m.Length)).ToList(), new2.Matches(text), "name forms", text, ws);

            // 3. holding: unbounded endings, any run of spaces, not guarded: where a match STARTS
            var old3 = new Regex(string.Join(@"\s+", ws.Select(w => Regex.Escape(w) + "[" + WordClass + "]*")), RegexOptions.CultureInvariant);
            var new3 = new WordSequence(ws.Select(w => new WordSequence.Part(new[] { w }, -1)).ToList(), anySpace: true, guarded: false);
            var oldStarts = new List<int>();
            for (int at = 0; at < text.Length; at++) if (old3.Match(text, at) is { Success: true } m && m.Index == at) oldStarts.Add(at);
            var newStarts = Enumerable.Range(0, text.Length).Where(at => new3.MatchAt(text, at) >= 0).ToList();
            if (!oldStarts.SequenceEqual(newStarts)) { differences++; if (first == "") first = $"holding {string.Join("+", ws)} in «{text}»"; }
        }

        void Same(List<(int, int)> was, List<(int At, int Length)> now, string what, string text, string[] ws)
        {
            if (was.SequenceEqual(now.Select(x => (x.At, x.Length)))) return;
            differences++;
            if (first == "") first = $"{what} {string.Join("+", ws)} in «{text}»: {string.Join(",", was)} / {string.Join(",", now)}";
        }

        Program.Check(differences == 0, $"{texts} random texts, three ways of reading words in order: no difference", differences == 0 ? "" : first);
    }
}
