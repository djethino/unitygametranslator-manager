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

    public static void WordsAsLetters()
    {
        Program.Section("Words as letters and marks: the answer of the regular expressions they replace, on random texts");
        var r = new Random(20261115);
        int differences = 0;
        string first = "";
        var old = new Dictionary<int, Regex> { [1] = new(@"(?:\p{L}\p{M}*){1,}"), [2] = new(@"(?:\p{L}\p{M}*){2,}"), [3] = new(@"(?:\p{L}\p{M}*){3,}"), [4] = new(@"(?:\p{L}\p{M}*){4,}") };
        var runs = new Regex(@"[\p{L}\p{M}]+");
        var blank = new Regex(@"^\s*$");
        for (int n = 0; n < 6000; n++)
        {
            string text = Text(r);
            foreach (var (min, regex) in old)
            {
                var was = regex.Matches(text).Select(m => (m.Index, m.Length)).ToList();
                var now = TextChars.Words(text, min).Select(m => (m.Index, m.Length)).ToList();
                if (!was.SequenceEqual(now)) { differences++; if (first == "") first = $"{min} letters in «{text}»"; }
            }

            if (!runs.Matches(text).Select(m => (m.Index, m.Length)).SequenceEqual(TextChars.LetterRuns(text).Select(m => (m.Index, m.Length)))) { differences++; if (first == "") first = $"runs in «{text}»"; }
            if (blank.IsMatch(text) != UnityGameTranslator.Common.Spaces.IsBlank(text)) { differences++; if (first == "") first = $"blank «{text}»"; }
        }

        Program.Check(differences == 0, "6000 random texts, letters-and-marks words of 1 to 4 letters, runs, and blank: no difference", differences == 0 ? "" : first);
        Program.Check(TextChars.Words("a 𠀀𠀁 b", 2).Count == 1 && TextChars.Words("éx ́y", 2).Select(w => w.Value).SequenceEqual(new[] { "éx" }),
            "a letter outside the first plane is a letter, a mark with no letter before it begins no word", "");
    }

    public static void TagNames()
    {
        Program.Section("Tag names: the answer of the regular expressions they replace, on random texts");
        var r = new Random(20261116);
        string[] pieces = { "<", "</", "<", ">", "=", " ", "\t", "　", "a", "B", "color", "size", "é", "炎", "_", "-", "3", "‿", "̀", "\n" };
        var tag = new Regex(@"^</?([A-Za-z][\w-]*)(?=[>=\s])");
        int differences = 0;
        string first = "";
        for (int n = 0; n < 8000; n++)
        {
            string text = string.Concat(Enumerable.Range(0, r.Next(1, 9)).Select(_ => pieces[r.Next(pieces.Length)]));
            var m = tag.Match(text);
            if ((m.Success ? m.Groups[1].Value : null) != TextChars.TagNameOf(text)) { differences++; if (first == "") first = "name of «" + text + "»"; }
            foreach (var name in new[] { "color", "a", "size" })
                if (Regex.IsMatch(text, "</?" + name + @"(?=[>=\s])") != TextChars.HoldsTag(text, name)) { differences++; if (first == "") first = name + " in «" + text + "»"; }
        }

        Program.Check(differences == 0, "8000 random texts, the name of a tag and whether a text holds one: no difference", differences == 0 ? "" : first);
        Program.Check(TextChars.TagNameOf("<a\u0903b>") == "a\u0903b", "a spacing mark is part of a name (the regular expression's class stopped at it)", "");
    }

    /// <summary>The places a match is looked for are the places the first word is written: what was found by trying every place is found, in any script, glued to a sign, a digit or another word.</summary>
    public static void SameAsEveryPlace()
    {
        Program.Section("Word sequences: looked for where the first word is written, the same matches as at every place");

        static List<(int At, int Length)> Slow(WordSequence sequence, string text)
        {
            var found = new List<(int At, int Length)>();
            for (int at = 0; at < text.Length; at++)
            {
                int n = sequence.MatchAt(text, at);
                if (n < 0) continue;
                found.Add((at, n));
                at += Math.Max(n, 1) - 1;
            }

            return found;
        }

        var sequences = new[]
        {
            new WordSequence(new[] { new WordSequence.Part(new[] { "中文" }, 0) }, anySpace: false, guarded: false),
            new WordSequence(new[] { new WordSequence.Part(new[] { "中文" }, 0) }, anySpace: false, guarded: true),
            new WordSequence(new[] { new WordSequence.Part(new[] { "aa" }, 0) }, anySpace: false, guarded: false),
            new WordSequence(new[] { new WordSequence.Part(new[] { "key", "Key" }, 1), new WordSequence.Part(new[] { "ab" }, -1) }, anySpace: true, guarded: true),
            new WordSequence(new[] { new WordSequence.Part(new[] { "Star" }, 2), new WordSequence.Part(new[] { "Coin" }, 2) }, anySpace: false, guarded: true, TestSyntax.Star),
            new WordSequence(new[] { new WordSequence.Part(new[] { "" }, 0) }, anySpace: false, guarded: false),
            new WordSequence(Array.Empty<WordSequence.Part>(), anySpace: false, guarded: false),
        };
        // text glued to a sign, a digit, a letter of another script, written with no space at all, at the very start and end, overlapping
        var pieces = new[] { "中文", "你好", "(", ")", "3", "aa", "a", "b", " ", "  ", "Key", "key", "ab", "abab", "Star", "Coins", " Coin", "*", "\n", "é", "𝒜", "ن", "ل" };
        var r = new Random(7);
        int differences = 0;
        string first = "";
        for (int n = 0; n < 6000; n++)
        {
            string text = string.Concat(Enumerable.Range(0, r.Next(0, 9)).Select(_ => pieces[r.Next(pieces.Length)]));
            foreach (var sequence in sequences)
            {
                var fast = sequence.Matches(text);
                if (!fast.SequenceEqual(Slow(sequence, text)) || sequence.IsMatch(text) != (Slow(sequence, text).Count > 0)) { differences++; if (first == "") first = $"«{text}»"; }
            }
        }

        Program.Check(differences == 0, "6000 random texts of signs, digits, letters of other scripts and unspaced runs, seven sequences: no difference to a search at every place", differences == 0 ? "" : first);
        var unspaced = sequences[0];
        Program.Check(unspaced.IsMatch("你好中文吗") && unspaced.Matches("中文中文").Count == 2 && sequences[1].IsMatch("(中文)") && !sequences[1].IsMatch("好中文") && sequences[0].IsMatch("3中文4"),
            "a word written with no space, glued to a sign or a digit, is found where it stands", "");
        Program.Check(!sequences[3].CouldMatch("only key here") && sequences[3].CouldMatch("Key ab") && !sequences[4].CouldMatch("Star only"), "a text that lacks one of the words is no match: told before it is read place by place", "");
    }
}
