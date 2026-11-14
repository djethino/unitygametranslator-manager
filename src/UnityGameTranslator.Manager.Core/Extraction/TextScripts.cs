using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>Which script most of a text's letters are written in, from the socle's Unicode data (never a range written here).</summary>
public static class TextScripts
{
    /// <summary>
    /// The script (ISO 15924: "Latn", "Hani"…) most of a text's letters are in; null when it has no letter of a real script.
    /// Equal counts go to the script met first.
    ///
    /// ⚠ Only LETTERS are counted (<see cref="Writing.ScriptOfLetter"/>); the prototype also counted the marks that follow a
    /// letter. For a script whose vowels are marks (Devanagari, Thai) the two can differ; none of the test games is written
    /// in one — to be held by a case the day one is.
    /// </summary>
    public static string? Main(string text)
    {
        var count = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < text.Length; i++)
        {
            int cp = char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]) ? char.ConvertToUtf32(text[i], text[++i]) : text[i];
            if (Writing.ScriptOfLetter(cp) is not { } script) continue;
            count.TryGetValue(script, out int n);
            count[script] = n + 1;
        }
        return count.Count == 0 ? null : count.OrderByDescending(p => p.Value).First().Key;
    }
}
