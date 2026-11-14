using UnityGameTranslator.Common;
using System.Text.RegularExpressions;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// A term of the game to ask the model once: what it is called, where it is found, and the texts that show it.
/// </summary>
/// <param name="Id">The term in lower case: a term is one whatever its capitals.</param>
/// <param name="Term">The spelling the game writes most.</param>
/// <param name="Texts">For a term between delimiters, the texts holding it; for the word of names, the names that end with it.</param>
/// <param name="Spellings">Each way the game writes the term (its capitals differ): what a text may write bare.</param>
public sealed record GlossaryHolder(string Id, string Term, TermKind Kind, IReadOnlyList<string> Texts, IReadOnlyList<string>? Spellings = null);

/// <summary>
/// THE QUESTION OF A TERM: each term the game writes between its own delimiters, and each word that ends several of its names, is asked ONCE — shown the
/// texts that use it — and every line holding terms is then asked with them as a glossary (the TERM fixed, its form free: an adjective agrees with its
/// noun). Asked line by line, one term came back two ways (« Surcharge » 27 times, « Surcadence » 27) or not at all (`Tripower` kept 36 times) —
/// measured by the prototype on one game, 2026-10-31.
///
/// Port of the prototype's glossary block (`ColdTranslate.Run`): which terms there are, the two notes a term is asked with, the word taken from the
/// answer. Keeping a name's word only when more than half of its names already hold it reads the answers of the main pass: <see cref="MainPass"/> does it, after the texts.
/// </summary>
public static class GlossaryQuestions
{
    /// <summary>The terms of an extraction, in the order they are asked (by their lower-case form).</summary>
    /// <summary>
    /// The mark OUR questions put around the glossary entry they ask about, and read back around the word the model gives: a protocol of the questions, written in the notes to the model, not a fact of the
    /// game (the game's own signs are its <see cref="TermSyntax"/>).
    /// </summary>
    public static readonly TermSyntax Asked = TermSyntax.Between('*', '*');

    public static IReadOnlyList<GlossaryHolder> Holders(IReadOnlyList<string> keys, TermSyntax syntax)
    {
        var spellings = new Dictionary<string, int>(StringComparer.Ordinal);
        var textsOf = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var kinds = new Dictionary<string, TermKind>(StringComparer.Ordinal);

        foreach (var k in keys)
            foreach (string t in syntax.TermsOf(k))
            {
                string id = Casing.Lower(t)!;
                if (!textsOf.TryGetValue(id, out var l)) textsOf[id] = l = new List<string>();
                l.Add(k);
                kinds[id] = TermKind.BetweenDelimiters;
                spellings[t] = spellings.TryGetValue(t, out int n) ? n + 1 : 1;
            }

        // the word of the game's names: a word that ends several names is one thing in all of them. A name followed by signs (`Basic Core+`) is none: a sign is no word character
        var names = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var k in keys.Where(GameGlossary.IsNameText))
        {
            string head = k.Substring(k.LastIndexOf(' ') + 1), id = Casing.Lower(head)!;
            if (textsOf.ContainsKey(id)) continue;   // already a term between its delimiters
            if (!names.TryGetValue(id, out var l)) names[id] = l = new List<string>();
            l.Add(k);
            spellings[head] = spellings.TryGetValue(head, out int n) ? n + 1 : 1;
        }

        foreach (var (id, list) in names.Where(p => p.Value.Count >= 2)) { textsOf[id] = list; kinds[id] = TermKind.WordOfNames; }

        return textsOf.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p =>
        {
            string term = spellings.Where(s => Casing.Lower(s.Key) == p.Key).OrderByDescending(s => s.Value).ThenBy(s => s.Key, StringComparer.Ordinal).First().Key;
            return new GlossaryHolder(p.Key, term, kinds[p.Key], p.Value, spellings.Keys.Where(s => Casing.Lower(s) == p.Key).ToList());
        }).ToList();
    }

    /// <summary>What is asked of the model: the term between the game's own delimiters, alone.</summary>
    public static string Question(GlossaryHolder holder) => Asked.Wrap(holder.Term);

    /// <summary>
    /// What the question carries after the instructions. For the word of names: the names it ends (at most eight, the shortest, each with the translation
    /// the main pass gave it when there is one and it differs from the name). For a term: up to three texts that use it, the number slots read as « 3 ».
    /// </summary>
    /// <param name="mainPass">What the main pass answered for a text, or null: the answers of an earlier pass.</param>
    public static string Note(GlossaryHolder holder, string targetLanguage, Func<string, string?> mainPass, TermSyntax syntax)
    {
        if (holder.Kind == TermKind.WordOfNames)
        {
            var shown = holder.Texts.Distinct().OrderBy(l => l.Length).ThenBy(l => l, StringComparer.Ordinal).Take(8)
                .Select(l => mainPass(l) is { } was && was != l ? $"«{l}» → «{was}»" : $"«{l}»").ToList();
            return $"*{holder.Term}* is a word of the game's names, the same thing in each of them: {string.Join(", ", shown)}."
                + $" Give its translation into {targetLanguage}, the one these names use most, between the same asterisks.";
        }

        var samples = holder.Texts.Distinct().Where(l => !string.Equals(l, syntax.Wrap(holder.Term), StringComparison.OrdinalIgnoreCase))
            .OrderBy(l => l.Length).ThenBy(l => l, StringComparer.Ordinal).Take(3)
            .Select(l => "«" + Regex.Replace(l, @"\[!v\*\d+\]", "3").Replace("\n", " ") + "»").ToList();
        return $"*{holder.Term}* is a term of the game, the same thing everywhere it is written"
            + (samples.Count > 0 ? $", used in texts such as {string.Join(", ", samples)}" : "")
            + $". Give its translation into {targetLanguage}, the one used everywhere in the game, between the same asterisks.";
    }

    /// <summary>
    /// The word the model gives a term, asked through <paramref name="ask"/> (the question and its note to the answer, null when there is none — see
    /// <see cref="LineAsker"/>). A term is asked once: the caller does not ask one the glossary already holds.
    /// </summary>
    public static string? Ask(GlossaryHolder holder, string targetLanguage, Func<string, string?> mainPass, Func<string, string, string?> ask, TermSyntax syntax) =>
        WordOf(ask(Question(holder), Note(holder, targetLanguage, mainPass, syntax)));

    /// <summary>The word an answer gives the term: the first term between asterisks it holds, else the answer bare of its asterisks; null when it is empty.</summary>
    public static string? WordOf(string? given)
    {
        if (given is null) return null;
        string word = Asked.TermsOf(given).FirstOrDefault() ?? given.TrimSpaces().Trim(Asked.Open, Asked.Close).TrimSpaces();
        return word.Length > 0 ? word : null;
    }
}
