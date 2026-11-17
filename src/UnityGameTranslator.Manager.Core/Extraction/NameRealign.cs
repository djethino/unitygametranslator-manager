using UnityGameTranslator.Common;
using System.Text.RegularExpressions;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// A NAME THAT IS THE ODD ONE of the lines citing it (`Energy Resource` « Ressource énergétique », 244 of its 248 lines saying « ressource d'énergie »; `Build Scholar` « Construire un érudit »): the
/// name asked again, given how those lines write it — the lexicon corrects itself from the file's majority, never from a word written here. Kept only when MORE of its lines hold the new answer
/// than the old one.
///
/// A name is a text of two words or more whose last word is written with a capital (<see cref="GameGlossary.IsNameText"/>), that the glossary does not hold as a term. It is CITED by a text that
/// is not a name when that text writes its words in order, each the start of a word there — `Star Coins` cites `Star Coin`; never inside a longer word or between asterisks — and a word's form
/// only: an ending as long as half the word at most (`Coin` → `Coins`, `Key` → `Keys`). Any ending made `Key D` cited by `Patio Key Dug Today`, and `Security T` by `Security Terminal`.
/// The capital of a name's FIRST letter is the position's, not the name's: alone on its line a name starts with one, inside a sentence it does not; its first letter is read in either case, the
/// capitals after it are the name's own.
/// </summary>
public sealed class NameRealign
{
    /// <summary>What was asked and kept, name by name: a kept answer nobody can trace back cannot be judged afterwards.</summary>
    public sealed record Row(string Name, string Before, int HeldBefore, string? Now, int HeldNow, int Citing, bool Kept);

    public sealed record Result(IReadOnlyDictionary<string, string> Answers, IReadOnlyList<Row> Rows, int Odd);

    private readonly Dictionary<string, WordSequence> _regexes = new(StringComparer.Ordinal);
    private readonly IReadOnlyList<string> _keys;
    private readonly IReadOnlyDictionary<string, string> _answers;
    private readonly TermSyntax _syntax;

    /// <param name="keys">The texts of the game.</param>
    /// <param name="answers">The main pass's answer to each text it asked: what the names are measured against.</param>
    public NameRealign(IReadOnlyList<string> keys, IReadOnlyDictionary<string, string> answers, TermSyntax? syntax = null)
    {
        _syntax = syntax ?? TermSyntax.None;
        _keys = keys;
        _answers = answers;
    }

    private static WordSequence.Part WordForms(string w) => new(new[] { w }, w.Length / 2);

    private static WordSequence.Part EitherCase(string w)
    {
        string small = Casing.Lower(w.Substring(0, 1))!, big = Names.Fold(w.Substring(0, 1));
        if (small == big || small.Length != 1 || big.Length != 1) return WordForms(w);
        return new(new[] { small + w.Substring(1), big + w.Substring(1) }, w.Length / 2);
    }

    /// <summary>How a name is written in a text: its words in order, each a word's form, not inside a longer word nor between asterisks.</summary>
    public WordSequence Of(string name)
    {
        if (!_regexes.TryGetValue(name, out var r))
        {
            var words = name.Split(' ');
            _regexes[name] = r = new WordSequence(words.Select((w, i) => i == 0 ? EitherCase(w) : WordForms(w)).ToList(), anySpace: false, guarded: true, _syntax);
        }

        return r;
    }

    public bool Cites(string text, string name) => Of(name).IsMatch(text);

    /// <summary>The texts citing a name that are no name themselves, and that the main pass answered.</summary>
    public List<string> Citing(string name)
    {
        if (_citing.TryGetValue(name, out var held)) return held;
        // the texts that may cite anything (no name, answered) are told once; a name's citing texts are read once
        _citable ??= _keys.Where(k => !GameGlossary.IsNameText(k) && _answers.ContainsKey(k)).ToList();
        var sequence = Of(name);
        return _citing[name] = _citable.Where(k => k != name && sequence.CouldMatch(k) && sequence.IsMatch(k)).ToList();
    }

    private List<string>? _citable;
    private readonly Dictionary<string, List<string>> _citing = new(StringComparer.Ordinal);

    /// <summary>How many of the citing texts' translations hold a word (<see cref="TextHolds.Holds"/>).</summary>
    public int Holding(IReadOnlyList<string> citing, string word) => citing.Count(k => TextHolds.Holds(_answers[k], word));

    /// <summary>The names whose translation most of the lines citing them do not hold, in the order of their text: two lines at least (one sentence against its name is one guess against another).</summary>
    public List<string> Odd(IEnumerable<string> wholeNames)
    {
        var odd = new List<string>();
        foreach (var name in wholeNames.OrderBy(n => n, StringComparer.Ordinal))
        {
            if (!_answers.TryGetValue(name, out var was) || was.TrimSpaces() == name) continue;
            var citing = Citing(name);
            if (citing.Count >= 2 && Holding(citing, was.TrimSpaces()) * 2 <= citing.Count) odd.Add(name);
        }

        return odd;
    }

    /// <summary>
    /// The lines shown with a name asked again: the EIGHT SHORTEST that cite it, sentences first, their own forms derived from another left out, one per distinct translation. Measured on eight games, a
    /// draw among all of them moved 11 decisions — two for the better, six for the worse; long lines say less about the name than short ones.
    /// </summary>
    public List<string> Shown(List<string> citing, Func<string, bool> isDerived) =>
        citing.Where(k => !isDerived(k)).OrderByDescending(GameGlossary.IsSentenceText).ThenBy(k => k.Length).ThenBy(k => k, StringComparer.Ordinal)
            .GroupBy(k => _answers[k]).Select(g => g.First()).Take(8).ToList();

    public string Note(IReadOnlyList<string> shown, string targetLanguage) =>
        "This text is a name of the game. The game's lines citing it are translated so: "
        + string.Join("; ", shown.Select(k => $"{JsonText.Quote(k)} → {JsonText.Quote(_answers[k])}"))
        + $". Give this name's {targetLanguage} translation as most of these lines write it, the name standing alone.";

    /// <param name="wholeNames">The game's names, whole, without those the glossary holds as a term.</param>
    /// <param name="isDerived">A text that follows another's translation: never shown.</param>
    /// <param name="ask">A name and its note to the answer, or null.</param>
    public Result Run(IReadOnlyCollection<string> wholeNames, Func<string, bool> isDerived, string targetLanguage, Func<string, string, string?> ask)
    {
        var odd = Odd(wholeNames);
        var kept = new Dictionary<string, string>(StringComparer.Ordinal);
        var rows = new List<Row>();
        foreach (var name in odd)
        {
            string was = _answers[name].TrimSpaces();
            var citing = Citing(name);
            var shown = Shown(citing, isDerived);
            string? now = ask(name, Note(shown, targetLanguage))?.TrimSpaces();
            int before = Holding(citing, was), after = now is null ? 0 : Holding(citing, now);
            bool take = now is not null && now != was && after > before;
            if (take) kept[name] = now!;
            rows.Add(new Row(name, was, before, now, after, citing.Count, take));
        }

        return new Result(kept, rows, odd.Count);
    }
}
