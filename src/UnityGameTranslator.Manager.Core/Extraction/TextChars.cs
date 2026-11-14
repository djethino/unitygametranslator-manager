using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// WHAT A CHARACTER IS, asked of the socle's generated tables and never of the runtime that happens to run the Manager (the project's one Unicode version, the same answer on every machine):
/// a code point at a time, a surrogate pair read as one.
/// </summary>
public static class TextChars
{
    /// <summary>How many UTF-16 units the code point at <paramref name="i"/> takes: two for a surrogate pair.</summary>
    public static int Width(string text, int i) => char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]) ? 2 : 1;

    /// <summary>Whether a text holds a letter (Lu Ll Lt Lm Lo) of any script.</summary>
    public static bool HasLetter(string text)
    {
        for (int i = 0; i < text.Length; i += Width(text, i))
            if (UnicodeCategories.IsLetter(char.ConvertToUtf32(text, i))) return true;
        return false;
    }

    /// <summary>Whether a text holds a character a word is made of: a letter, a mark that belongs to one, a private-use letter (Lu Ll Lt Lm Lo Mn Mc Co).</summary>
    public static bool HasWordCharacter(string text)
    {
        for (int i = 0; i < text.Length; i += Width(text, i))
            if (UnicodeCategories.Of(text, i) is "Lu" or "Ll" or "Lt" or "Lm" or "Lo" or "Mn" or "Mc" or "Co") return true;
        return false;
    }

    /// <summary>A stretch of a text: where it starts, how long it is, what it says.</summary>
    public readonly record struct TextRun(int Index, int Length, string Value);

    /// <summary>
    /// The words of a text, a word being a run of letters each with the marks that follow it, at least <paramref name="minLetters"/> letters long (a mark with no letter before it is no part of a word);
    /// the project's Unicode, a surrogate pair one letter (the regular expression `(?:\p{L}\p{M}*){N,}` this replaces read the two halves of a letter outside the first plane as none).
    /// </summary>
    public static List<TextRun> Words(string text, int minLetters)
    {
        var found = new List<TextRun>();
        int i = 0;
        while (i < text.Length)
        {
            if (UnicodeCategories.Of(text, i)[0] != 'L') { i += Width(text, i); continue; }
            int start = i, letters = 0;
            while (i < text.Length && UnicodeCategories.Of(text, i)[0] == 'L')
            {
                letters++;
                i += Width(text, i);
                while (i < text.Length && UnicodeCategories.Of(text, i)[0] == 'M') i += Width(text, i);
            }

            if (letters >= minLetters) found.Add(new TextRun(start, i - start, text.Substring(start, i - start)));
        }

        return found;
    }

    /// <summary>The runs of letters and marks of a text, a mark possibly first (`[\p{L}\p{M}]+`): what a script reading looks at.</summary>
    public static List<TextRun> LetterRuns(string text)
    {
        var found = new List<TextRun>();
        int i = 0;
        while (i < text.Length)
        {
            if (UnicodeCategories.Of(text, i)[0] is not ('L' or 'M')) { i += Width(text, i); continue; }
            int start = i;
            while (i < text.Length && UnicodeCategories.Of(text, i)[0] is 'L' or 'M') i += Width(text, i);
            found.Add(new TextRun(start, i - start, text.Substring(start, i - start)));
        }

        return found;
    }

    /// <summary>
    /// The name of the tag a text IS the start of: `<` or `</`, an ASCII letter, then letters, marks, decimal digits, joining punctuation or a hyphen (the project's Unicode), followed by `>`, `=`
    /// or a space; null for anything else.
    /// </summary>
    public static string? TagNameOf(string text)
    {
        int at = text.StartsWith("</", StringComparison.Ordinal) ? 2 : text.StartsWith("<", StringComparison.Ordinal) ? 1 : -1;
        if (at < 0 || at >= text.Length || !(text[at] is >= 'A' and <= 'Z' or >= 'a' and <= 'z')) return null;
        int end = at + 1;
        while (end < text.Length && (text[end] == '-' || WordSequence.WordAt(text, end) > 0)) end += text[end] == '-' ? 1 : WordSequence.WordAt(text, end);
        return end < text.Length && (text[end] is '>' or '=' || KeyChars.IsSpace(text[end])) ? text.Substring(at, end - at) : null;
    }

    /// <summary>Whether a text holds a tag of this name, opening or closing: `<name` or `</name`, then `>`, `=` or a space.</summary>
    public static bool HoldsTag(string text, string name)
    {
        for (int at = text.IndexOf('<'); at >= 0; at = text.IndexOf('<', at + 1))
        {
            int from = at + 1 < text.Length && text[at + 1] == '/' ? at + 2 : at + 1;
            if (string.CompareOrdinal(text, from, name, 0, name.Length) != 0 || from + name.Length > text.Length) continue;
            int end = from + name.Length;
            if (end < text.Length && (text[end] is '>' or '=' || KeyChars.IsSpace(text[end]))) return true;
        }

        return false;
    }

    /// <summary>Whether a text is nothing but white space and control characters (Cc), tags aside: a layout, no text.</summary>
    public static bool IsLayout(string text)
    {
        foreach (char c in text)
            if (!KeyChars.IsSpace(c) && UnicodeCategories.Of(c) != "Cc") return false;
        return true;
    }
}
