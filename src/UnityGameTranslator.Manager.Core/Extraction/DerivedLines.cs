using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// THE TEXTS OF AN EXTRACTION WHOSE TRANSLATION IS DERIVED FROM ANOTHER'S, not asked: the same line under the escape convention, the same text
/// with its number slots braced or unbraced, a name followed by signs. Each is a fact of the text and the extraction, no language involved, and
/// each saves a question — 21 379 of one game's 88 023 texts.
///
/// Port of the first part of the prototype's `ColdTranslate.Run`. What this says is WHICH keys are never asked of a model; how the derived
/// translation is made from the other's is a later step (it needs the answers).
/// </summary>
public sealed class DerivedLines
{
    private DerivedLines(IReadOnlyDictionary<string, string> raw, IReadOnlyDictionary<string, string> stored, IReadOnlyDictionary<string, string> braced,
                         IReadOnlyDictionary<string, (string Base, string Signs)> decorated)
    {
        Raw = raw;
        Stored = stored;
        Braced = braced;
        Decorated = decorated;
        Bare = braced.ToDictionary(p => p.Value, p => p.Key, StringComparer.Ordinal);
    }

    /// <summary>A text that is the DECODED form of another (its escapes written out), by the decoded text: the other is its source.</summary>
    public IReadOnlyDictionary<string, string> Raw { get; }

    /// <summary>A stored form that differs from its decoded one by its line escapes only (`\n`, `\r`, `\t` written out), by the stored text: the DECODED one is asked, this one derived.</summary>
    public IReadOnlyDictionary<string, string> Stored { get; }

    /// <summary>A text that is another's with its braced number slots unbraced, by the unbraced text: the braced one is its source.</summary>
    public IReadOnlyDictionary<string, string> Braced { get; }

    /// <summary>The same pairs the other way round: by the braced text, the unbraced one. Used when only the formatted shape was ever answered.</summary>
    public IReadOnlyDictionary<string, string> Bare { get; }

    /// <summary>A text that is another followed by symbols only (`Basic Core+`), by the text: the other and the signs.</summary>
    public IReadOnlyDictionary<string, (string Base, string Signs)> Decorated { get; }

    /// <summary>Whether this text's translation is derived, so it is not asked.</summary>
    public bool IsDerived(string key) => Raw.ContainsKey(key) || Braced.ContainsKey(key) || Stored.ContainsKey(key) || Decorated.ContainsKey(key);

    /// <summary>What a line is when its escapes are written out: line ends as LF, the ends trimmed.</summary>
    public static string Decoded(string key) => LineEndings.ToLf(TextTransforms.Unescape(key)).Trim();

    private static string Escaped(string decoded) => decoded.Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t");

    private static bool IsSign(char c) => UnicodeCategories.Of(c.ToString(), 0) is "Sm" or "Sc" or "Sk" or "So";

    private static bool IsWord(char c) => UnicodeCategories.Of(c.ToString(), 0) is "Lu" or "Ll" or "Lt" or "Lm" or "Lo" or "Mn" or "Mc" or "Co";

    public static DerivedLines Of(IReadOnlyList<string> keys)
    {
        var keySet = keys.ToHashSet(StringComparer.Ordinal);

        // a text kept decoded beside its stored form is the same line under the escape convention
        var raw = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var k in keys)
        {
            string d = Decoded(k);
            if (d != k && keySet.Contains(d) && !raw.ContainsKey(d)) raw[d] = k;
        }

        // …the other way round when the stored form differs by its line escapes only: the decoded form is asked, the stored one derived
        var stored = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (decoded, rawForm) in raw.ToList())
            if (Escaped(decoded) == rawForm) { stored[rawForm] = decoded; raw.Remove(decoded); }

        // a text with its braced number slots unbraced is the same text formatted by the game
        var braced = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var k in keys)
        {
            string u = KeyShape.Unbrace(k);
            if (u != k && keySet.Contains(u) && !raw.ContainsKey(u) && !braced.ContainsKey(u)) braced[u] = k;
        }

        // a name followed by symbols only is the same name with the same signs; punctuation is no sign (`Command error:` keeps its spacing)
        var decorated = new Dictionary<string, (string, string)>(StringComparer.Ordinal);
        foreach (var k in keys)
        {
            int cut = k.Length;
            while (cut > 0 && IsSign(k[cut - 1])) cut--;
            if (cut == k.Length || cut == 0) continue;
            string baseKey = k.Substring(0, cut);
            if (keySet.Contains(baseKey) && IsWord(baseKey[baseKey.Length - 1])) decorated[k] = (baseKey, k.Substring(cut));
        }

        return new DerivedLines(raw, stored, braced, decorated);
    }
}
