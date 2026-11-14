using System.Globalization;
using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>Which script most of a text is written in, from the socle's Unicode data (never a range written here).</summary>
public static class TextScripts
{
    /// <summary>
    /// The script (ISO 15924: "Latn", "Deva", "Hani"…) most of a text is written in; null when it has no letter of a real script.
    /// Equal counts go to the script met first.
    ///
    /// 🔴 A COMBINING MARK belongs to the script of the letter it follows (a vowel sign after a Devanagari consonant is Devanagari,
    /// an accent after a Latin letter is Latin): it counts for that script, as it is part of what is written there. Counting letters
    /// alone gives a text written in a script whose vowels are marks (Devanagari, Thai, Arabic's vowel signs) too small a share
    /// of its own — « ab कीति » is mostly Devanagari to the eye, and counted by letters it is a tie with « ab ». The letters' scripts
    /// are the socle's (<see cref="Writing.ScriptOfLetter"/>); which characters are marks comes from the runtime's Unicode data
    /// (the socle holds no category table — to ask of it the day one is added). The prototype counted a mark by its own script
    /// property, which leaves out the marks Unicode files under "Inherited" (every accent); the two agree on the test games.
    /// </summary>
    public static string? Main(string text)
    {
        var count = new Dictionary<string, int>(StringComparer.Ordinal);
        string? current = null;
        for (int i = 0; i < text.Length; i++)
        {
            int cp = char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]) ? char.ConvertToUtf32(text[i], text[++i]) : text[i];
            string? script = Writing.ScriptOfLetter(cp);
            if (script is null)
            {
                var category = CharUnicodeInfo.GetUnicodeCategory(cp);
                if (current is null || category is not (UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark)) continue;
                script = current;
            }
            current = script;
            count.TryGetValue(script, out int n);
            count[script] = n + 1;
        }
        return count.Count == 0 ? null : count.OrderByDescending(p => p.Value).First().Key;
    }
}
