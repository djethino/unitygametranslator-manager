using System.Text;

namespace UnityGameTranslator.Manager.Core.Extraction.Questions;

/// <summary>
/// THE QUESTION OF THE LEXICON: for a source word whose lines split between two translations (<see cref="LexiconSplits"/>), do the two NAME ONE THING OF THE GAME? Asked as a yes/no
/// (<see cref="ShapingQuestion.YesNoSchema"/>), three draws, the majority kept. A synonym forced on an ordinary word breaks sentences (`sais`/`savoir`), so a doubt is a no:
/// the form measured on 125 pairs of five games in two languages gave no false yes in 105 and found 7 of the 15 labelled yes. It shows each translation with the shortest lines that write it.
/// </summary>
public static class LexiconQuestion
{
    /// <summary>What the model is told before the question.</summary>
    public const string Instruction = "You look at the translation of a video game. Answer only with what is asked.";

    private const string Thing = "the name of a thing of this game (an object, a place, a role, something the player uses or does in the game)";

    private static string Clip(string s) => (s.Length > 140 ? s[..140] + "…" : s).Replace("\n", " ");

    /// <summary>The question for a split: the word, each translation with the lines that write it (the three shortest, then by their text), then the question itself.</summary>
    /// <param name="keyWords">The words of each text, by its place in <paramref name="lines"/>, when the caller holds them already (they are the same for every split): else read each time.</param>
    /// <param name="lineWords">The words of each translation, likewise.</param>
    public static string Of(string sourceLanguage, string targetLanguage, LexiconSplits.Split split, IReadOnlyList<(string Key, string Line)> lines,
                            Func<int, IReadOnlySet<string>>? keyWords = null, Func<int, IReadOnlySet<string>>? lineWords = null)
    {
        keyWords ??= i => LexiconSplits.Words(lines[i].Key);
        lineWords ??= i => LexiconSplits.Words(lines[i].Line);
        List<(string Key, string Line)> Way(string t) => Enumerable.Range(0, lines.Count).Where(i => keyWords(i).Contains(split.Word) && lineWords(i).Contains(t)).Select(i => lines[i])
            .OrderBy(l => l.Key.Length).ThenBy(l => l.Key, StringComparer.Ordinal).Take(3).ToList();

        var q = new StringBuilder($"In this video game's {targetLanguage} translation, lines holding the {sourceLanguage} word «{split.Word}»:\n");
        foreach (var (t, n) in new[] { (split.T1, split.C1), (split.T2, split.C2) })
        {
            q.Append($"- {n} lines write «{t}», such as:\n");
            foreach (var (s, l) in Way(t)) q.Append($"    {Clip(s)} → {Clip(l)}\n");
        }

        return q.Append($"Is «{split.Word}» in these lines {Thing}, and are «{split.T1}» and «{split.T2}» two names given to it?").ToString();
    }
}
