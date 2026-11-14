using System.Text.RegularExpressions;
using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>Where a term of the game is found.</summary>
public enum TermKind
{
    /// <summary>Written by the game between its own delimiters (`*Overclock*`).</summary>
    BetweenDelimiters,

    /// <summary>The last word of several of the game's names (`Basic Core`, `Copy Core`: `Core`), one thing in all of them.</summary>
    WordOfNames,
}

/// <summary>A term of the game the glossary kept: the text as the game writes it, and the word it is given in the target language.</summary>
/// <param name="Key">The term as the game writes it (its most written spelling): the key of its line.</param>
/// <param name="Word">Its translation, as the kept glossary holds it.</param>
/// <param name="Uses">How many times the game writes that spelling (between its delimiters, or as the last word of a name).</param>
public sealed record GlossaryTerm(string Key, string Word, TermKind Kind, int Uses);

/// <summary>The terms the glossary keeps for this extraction.</summary>
/// <param name="Terms">The kept terms, ordered by their lower-case form.</param>
/// <param name="NotWritten">Terms of the kept glossary this extraction does not write (a term of an earlier extraction): they have no key, so no line, and are said.</param>
/// <param name="NotKept">Terms the extraction writes that the kept glossary holds no word for (they would be asked; never invented).</param>
public sealed record GlossaryReading(IReadOnlyList<GlossaryTerm> Terms, IReadOnlyList<string> NotWritten, IReadOnlyList<string> NotKept);

/// <summary>
/// THE GAME'S TERMS — what a name of the game is called the same way everywhere: what it writes between its own delimiters
/// (`*Overclock*`), and the word that ends several of its names (`Core` of `Basic Core`, `Sync Core`). Found in the extracted texts alone
/// (no question), then given the word the kept glossary holds for each; a term nothing in the glossary names is not a term here.
/// Port of the prototype's way of finding them (`ColdTranslate.Run`, the glossary block); the question to the model that gives each its
/// word is the prototype's glossary file, replayed.
/// </summary>
public static class GameGlossary
{
    /// <summary>The game's delimiters around a term, as the display reads them.</summary>
    private static readonly Regex Delimited = new(@"\*([^*{}\[\]<>\n]+)\*", RegexOptions.Compiled);

    /// <summary>A word character: a letter, a mark, a private-use character — never a digit or a sign.</summary>
    private static bool IsWord(string text, int i) => UnicodeCategories.Of(text, i) is "Lu" or "Ll" or "Lt" or "Lm" or "Lo" or "Mn" or "Mc" or "Co";

    private static bool IsWord(char c) => IsWord(c.ToString(), 0);

    /// <summary>The terms a text writes between the game's asterisks, in order: words, never a tag or a slot.</summary>
    public static List<string> TermsOf(string text) =>
        Delimited.Matches(text).Select(m => m.Groups[1].Value).Where(t => t.Trim() == t && t.Any(IsWord)).ToList();

    /// <summary>Three spaces or more between two word characters, outside the markup and the slots: a sentence, not a name.</summary>
    private static bool Sentence(string k)
    {
        string s = Regex.Replace(k, @"<[^<>]+>|\{[^{}]*\}|\[[^\[\]]*\]", "");
        int spaces = 0;
        for (int i = 1; i + 1 < s.Length; i++)
            if (s[i] == ' ' && IsWord(s[i - 1]) && IsWord(s[i + 1])) spaces++;
        return spaces >= 3;
    }

    /// <summary>
    /// A name: no tag, slot, asterisk or line break, no sentence, two words or more, its last word written with a capital. A capital is a
    /// sign only in a text that also writes small letters: written all in capitals, every word has one, and `A PAIR OF` was read as a name.
    /// </summary>
    public static bool IsNameText(string k) => IsName(k);

    /// <summary>Three spaces or more between two word characters, outside the markup and the slots: a sentence, not a name.</summary>
    public static bool IsSentenceText(string k) => Sentence(k);

    private static bool IsName(string k)
    {
        if (k.IndexOfAny(new[] { '<', '[', '{', '*', '\n', '\r', '\t' }) >= 0 || Sentence(k) || !k.Any(c => UnicodeCategories.Of(c.ToString(), 0) == "Ll")) return false;
        var words = k.Split(' ');
        if (words.Length < 2 || words.Any(w => w.Length == 0 || !w.All(c => IsWord(c) || c == '-' || c == '\''))) return false;
        return UnicodeCategories.Of(words[^1], 0) is "Lu" or "Lt";
    }

    /// <param name="keys">The extracted texts.</param>
    /// <param name="kept">The kept glossary: a term in lower case to its word in the target language.</param>
    public static GlossaryReading Of(IReadOnlyList<string> keys, IReadOnlyDictionary<string, string> kept) =>
        Build(keys, id => kept.TryGetValue(id, out var word) ? word : null, kept.Keys);

    /// <summary>
    /// The same reading, the word of each term asked of <paramref name="wordOf"/> (the one door a real pass asks through): null is « no
    /// word yet ». Nothing is said of the words that no text writes (<see cref="GlossaryReading.NotWritten"/> stays empty): nobody holds a
    /// list of words to compare with.
    /// </summary>
    public static GlossaryReading Of(IReadOnlyList<string> keys, Func<string, string?> wordOf) => Build(keys, wordOf, null);

    private static GlossaryReading Build(IReadOnlyList<string> keys, Func<string, string?> wordOf, IEnumerable<string>? keptIds)
    {
        var spellings = new Dictionary<string, int>(StringComparer.Ordinal);
        var kinds = new Dictionary<string, TermKind>(StringComparer.Ordinal);
        var holders = new HashSet<string>(StringComparer.Ordinal);
        foreach (var k in keys)
            foreach (string t in TermsOf(k))
            {
                string id = t.ToLowerInvariant();
                holders.Add(id);
                kinds[id] = TermKind.BetweenDelimiters;
                spellings[t] = spellings.TryGetValue(t, out int n) ? n + 1 : 1;
            }
        // the word of the game's names: a word that ends several names is one thing in all of them
        var nameCount = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var k in keys.Where(IsName))   // a name followed by symbols (`Basic Core+`) is none: a symbol is no word character
        {
            string head = k.Substring(k.LastIndexOf(' ') + 1), id = head.ToLowerInvariant();
            if (holders.Contains(id)) continue;   // already a term between its delimiters
            nameCount[id] = nameCount.TryGetValue(id, out int c) ? c + 1 : 1;
            spellings[head] = spellings.TryGetValue(head, out int n) ? n + 1 : 1;
        }
        foreach (var (id, _) in nameCount.Where(p => p.Value >= 2)) { holders.Add(id); kinds[id] = TermKind.WordOfNames; }

        var terms = new List<GlossaryTerm>();
        var notKept = new List<string>();
        foreach (var id in holders.OrderBy(i => i, StringComparer.Ordinal))
        {
            if (wordOf(id) is not { } word) { notKept.Add(id); continue; }
            var spelling = spellings.Where(p => p.Key.ToLowerInvariant() == id).OrderByDescending(p => p.Value).ThenBy(p => p.Key, StringComparer.Ordinal).First();
            terms.Add(new GlossaryTerm(spelling.Key, word, kinds[id], spelling.Value));
        }
        var notWritten = keptIds is null ? new List<string>() : keptIds.Where(id => !holders.Contains(id)).OrderBy(i => i, StringComparer.Ordinal).ToList();
        return new GlossaryReading(terms, notWritten, notKept);
    }
}
