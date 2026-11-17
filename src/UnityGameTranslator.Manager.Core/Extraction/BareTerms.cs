using System.Text.RegularExpressions;
using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// A TERM WRITTEN BARE: the game also writes its terms without asterisks (`Pick from [!v*0] Overclock and [!v*1] Tripower Unit.`), and such a line, asked with no glossary, named the term its own
/// way — « Suralimentation » where the glossary says « Surcadence », `Tripower` kept English (741 lines of one game). The same spelling as written between asterisks, as a whole word, outside the terms,
/// tags and slots. The same letters may be an ordinary word (`the young person behind you`), and the model, given the glossary, does not tell them apart: a sample of 40 gave « chance de vaincre » for
/// `chance to win`, « épuisera » for `will draw`. What marks a NAME in the text itself is its CAPITAL where the position does not ask for one: inside the spelling (`Attack Unit`), or on its first
/// letter away from the start of a sentence (`the highest Overclock threshold`, `[Blue]`). A term written without capitals, or in a script without case, is never read bare. Then only an answer LACKING
/// the glossary's word is asked again, the glossary given; an answer that already holds the word is kept as it was.
///
/// …and a WHOLE NAME of the file cited in a sentence (`other than Duplicate Core`) is that name: its translation as the file gives it — asked line by line, the tooltips kept « Noyau Dupliqué »
/// beside the object's « Cœur … ». Read in sentences only (a name is its own line), a name the file keeps as it is never. Only where the name's translation is the ESTABLISHED one — held by more than
/// half of the lines citing it (390 names were, 76 were not — those where the NAME is the odd one, pushed into every sentence in a sample). Such a name gives its LAST word instead, when that is a word of
/// names the name holds and the sentences write it by the same rule (an established head).
///
/// The word of a name's last word is read in names only, where it stands in them: last (`Machine` of `Overclock Machine Gun`, read inside, made « Surchargeur de Fusil Machine »).
/// </summary>
public sealed class BareTerms
{
    private static readonly Regex Slots = new(@"\[![^\]]*\]", RegexOptions.CultureInvariant);
    private static readonly Regex Tags = new(@"<[^<>]*>", RegexOptions.CultureInvariant);
    private static readonly Regex SourceWordMarkup = new(@"<[^<>]*>|\[![^\]]*\]", RegexOptions.CultureInvariant);

    private readonly IReadOnlyList<string> _keys;
    private readonly IReadOnlyCollection<string> _wholeNames;
    private readonly HashSet<string> _wholeNameSet;
    private readonly IReadOnlyDictionary<string, string> _terms;
    private readonly IReadOnlySet<string> _nameWords;
    private readonly IReadOnlyDictionary<string, string> _nameAnswers;
    private readonly IReadOnlyDictionary<string, string> _mainAnswers;
    private readonly NameRealign _realign;
    private readonly TermSyntax _syntax;
    private readonly HashSet<string> _establishedNames = new(StringComparer.Ordinal);
    private readonly HashSet<string> _establishedHeads = new(StringComparer.Ordinal);
    private readonly List<string> _spellings;
    private readonly Dictionary<string, List<int>> _byStart = new(StringComparer.Ordinal);

    /// <summary>The places (in the order the spellings are read: the longest first) of the spellings a text may hold.</summary>
    private IEnumerable<int> Candidates(string text)
    {
        var places = new SortedSet<int>();
        for (int at = 0; at < text.Length; at++)
        {
            if (at + 2 <= text.Length && _byStart.TryGetValue(text.Substring(at, 2), out var two)) places.UnionWith(two);
            if (_byStart.TryGetValue(text.Substring(at, 1), out var one)) places.UnionWith(one);
        }

        return places;
    }

    /// <param name="keys">The texts of the game.</param>
    /// <param name="wholeNames">The game's whole names (not terms of the glossary).</param>
    /// <param name="terms">The word of each term, by the term in lower case: the delimited terms and the words of names the pass kept.</param>
    /// <param name="nameWords">The words of names the pass kept (in lower case): terms read in names only.</param>
    /// <param name="spellings">Each way a term of <paramref name="terms"/> is written in the game.</param>
    /// <param name="mainAnswers">The main pass's answer to each text, before any repass.</param>
    /// <param name="nameAnswers">What a name was asked again and kept as (<see cref="NameRealign.Result.Answers"/>).</param>
    public BareTerms(IReadOnlyList<string> keys, IReadOnlyCollection<string> wholeNames, IReadOnlyDictionary<string, string> terms, IReadOnlySet<string> nameWords,
                     IEnumerable<string> spellings, IReadOnlyDictionary<string, string> mainAnswers, IReadOnlyDictionary<string, string> nameAnswers, NameRealign realign, TermSyntax? syntax = null)
    {
        _syntax = syntax ?? TermSyntax.None;
        _keys = keys;
        _wholeNames = wholeNames;
        _wholeNameSet = new HashSet<string>(wholeNames, StringComparer.Ordinal);
        _terms = terms;
        _nameWords = nameWords;
        _mainAnswers = mainAnswers;
        _nameAnswers = nameAnswers;
        _realign = realign;

        // a name's translation is established when more than half of the lines citing it hold it
        foreach (var name in wholeNames)
        {
            if (NameAnswer(name) is not { } answer || answer.TrimSpaces() == name) continue;
            var citing = realign.Citing(name);
            if (realign.Holding(citing, answer.TrimSpaces()) * 2 > citing.Count) _establishedNames.Add(name);
        }

        // the LAST word of a name, in the sentences citing the names that end with it, by the same rule
        foreach (var head in nameWords)
        {
            if (!terms.TryGetValue(head, out var headWord)) continue;
            var ending = wholeNames.Where(n => Casing.Lower(n.Substring(n.LastIndexOf(' ') + 1)) == head).ToList();
            int citing = 0, holding = 0;
            foreach (var k in keys)
                if (!GameGlossary.IsNameText(k) && mainAnswers.TryGetValue(k, out var v) && ending.Any(n => realign.Cites(k, n)))
                {
                    citing++;
                    if (TextHolds.Holds(v, headWord)) holding++;
                }

            if (holding * 2 > citing) _establishedHeads.Add(head);
        }

        _spellings = spellings.Where(s => terms.ContainsKey(Casing.Lower(s)!) && s.Any(Upper)).Concat(wholeNames).Distinct(StringComparer.Ordinal)
            .OrderByDescending(s => s.Length).ThenBy(s => s, StringComparer.Ordinal).ToList();

        // a spelling can only be found in a text that holds its first characters: told by its first two (a name, by those of either case of its first word), so that a text is read only for the spellings it may hold
        for (int i = 0; i < _spellings.Count; i++)
        {
            var starts = _wholeNameSet.Contains(_spellings[i]) ? realign.Of(_spellings[i]).FirstStarts : new[] { _spellings[i] };
            foreach (var start in starts)
            {
                string prefix = start.Length >= 2 ? start.Substring(0, 2) : start;
                if (!_byStart.TryGetValue(prefix, out var same)) _byStart[prefix] = same = new List<int>();
                if (same.Count == 0 || same[^1] != i) same.Add(i);
            }
        }
    }

    private static bool Upper(char c) => UnicodeCategories.Of(c.ToString(), 0) is "Lu" or "Lt";

    private static bool InWord(char c) => UnicodeCategories.Of(c.ToString(), 0) is "Lu" or "Ll" or "Lt" or "Lm" or "Lo" or "Mn" or "Mc" or "Co";

    /// <summary>A name's translation this run: asked again and kept, or as the main pass answered it.</summary>
    public string? NameAnswer(string name) => _nameAnswers.TryGetValue(name, out var n) ? n : _mainAnswers.TryGetValue(name, out var p) ? p : null;

    /// <summary>The word the glossary gives a spelling: a whole name's translation (when it differs from the name), else the term's word; null when there is none.</summary>
    public string? TermWord(string s) => _wholeNameSet.Contains(s)
        ? (NameAnswer(s) is { } t && t.TrimSpaces() != s ? t.TrimSpaces() : null)
        : _terms.TryGetValue(Casing.Lower(s)!, out var w) ? w : null;

    /// <summary>The pair of signs the game writes its terms between (none for a game with none).</summary>
    public TermSyntax Syntax => _syntax;

    public bool IsEstablished(string name) => _establishedNames.Contains(name);
    public bool IsEstablishedHead(string head) => _establishedHeads.Contains(head);

    /// <summary>A text written with a lower-case letter somewhere: a capital is a sign only there (written all in capitals, every word has one).</summary>
    private static bool CapitalsSay(string k) => k.Any(c => UnicodeCategories.Of(c.ToString(), 0) == "Ll");

    /// <summary>
    /// The terms and names a text writes without asterisks, in the order they are met, each as it is reported (a name that is not established gives its last word).
    /// </summary>
    public List<string> Of(string k)
    {
        // the terms between asterisks and the slots held as content (\0), the tags as nothing (\u0001)
        var rest = Tags.Replace(Slots.Replace(_syntax.Replace(k, "\0"), "\0"), m => new string('\u0001', m.Length)).ToCharArray();
        bool Edge(int i) => i < 0 || i >= rest.Length || !(InWord(rest[i]) || _syntax.IsDelimiter(rest[i]));
        // the start of the text, of a line, or after a punctuation (`.`, `:`, `,`… Unicode Po): a capital asked by the position
        bool SentenceStart(int at)
        {
            int i = at - 1;
            while (i >= 0 && (rest[i] == '\u0001' || rest[i] == ' ' || rest[i] == '\t' || UnicodeCategories.Of(rest[i].ToString(), 0) is "Ps" or "Pi")) i--;
            return i < 0 || rest[i] == '\n' || rest[i] == '\r' || UnicodeCategories.Of(rest[i].ToString(), 0) == "Po";
        }

        var found = new List<string>();
        if (!CapitalsSay(k)) return found;   // all in capitals: no capital marks a name there
        bool isName = GameGlossary.IsNameText(k);
        foreach (int spelling in Candidates(k))
        {
            string s = _spellings[spelling];
            // a word of names is read in names only, where it stands in them: last
            bool nameWord = _nameWords.Contains(Casing.Lower(s)!);
            if (nameWord && (!isName || !k.EndsWith(" " + s, StringComparison.Ordinal))) continue;
            string report = s;
            if (_wholeNameSet.Contains(s))
            {
                if (isName || TermWord(s) is null) continue;
                if (!_establishedNames.Contains(s))
                {
                    string head = s.Substring(s.LastIndexOf(' ') + 1);
                    if (!(_establishedHeads.Contains(Casing.Lower(head)!) && TermWord(head) is { } headWord && TextHolds.Holds(TermWord(s)!, headWord))) continue;
                    report = head;
                }
            }

            // a word that is nowhere in the text as written is nowhere in what is left of it (slots and tags blanked, nothing added): not looked for place by place
            if (_wholeNameSet.Contains(s) ? !_realign.Of(s).CouldMatch(k) : !k.Contains(s, StringComparison.Ordinal)) continue;
            string now = new string(rest);
            bool inner = s.Skip(1).Any(Upper);
            // a whole name in any form its words take (`Star Coins`), as it is counted; a term as it is spelled
            var places = _wholeNameSet.Contains(s)
                ? _realign.Of(s).Matches(now)
                : Enumerable.Range(0, Math.Max(0, now.Length - s.Length + 1)).Where(i => string.CompareOrdinal(now, i, s, 0, s.Length) == 0).Select(i => (At: i, Length: s.Length)).ToList();
            foreach (var (at, length) in places)
            {
                if (rest[at] == '\0' || !Edge(at - 1) || !Edge(at + length)) continue;
                if (!inner && SentenceStart(at)) continue;
                // a longer term met first holds this place (`Attack Units` before `Attack Unit`)
                for (int i = at; i < at + length; i++) rest[i] = '\0';
                if (!found.Contains(report)) found.Add(report);
            }
        }

        return found;
    }

    /// <summary>The terms a text writes bare whose word an answer does not hold.</summary>
    public List<string> Missing(string k, string? answer) =>
        answer is null ? new List<string>() : Of(k).Where(s => !TextHolds.Holds(answer, TermWord(s)!)).ToList();

    /// <summary>
    /// The note a line is asked again with: each word named and its glossary word. Worded as the glossary of the lines with asterisks (<c>TermNote</c>, measured): the term's FORM agrees —
    /// « agreeing with the sentence » alone gave « puis Détruirez-vous »; the current translation given to amend gave « toutes les Unité d'attaque », « le Surcadence » (14 losses in 36).
    /// </summary>
    public string Note(IEnumerable<string> missing, string targetLanguage) =>
        "In this text the game writes some of its terms without asterisks: " + string.Join(", ", missing.Select(s => $"{s} is *{TermWord(s)}*"))
        + $". Where one of these words names that term of the game, use its name, without asterisks; an adjective or a verb among them still agrees with this sentence (gender, number, person, mood), and the name takes the number this sentence gives it, as {targetLanguage} grammar requires. Where it is an ordinary word, translate it as usual.";

    /// <summary>The words (three letters or more) of a text outside its tags and slots.</summary>
    public static IEnumerable<string> SourceWords(string text) =>
        TextChars.Words(SourceWordMarkup.Replace(text, " "), 3).Select(m => m.Value);
}
