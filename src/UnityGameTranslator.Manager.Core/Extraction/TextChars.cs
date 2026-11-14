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

    /// <summary>Whether a text is nothing but white space and control characters (Cc), tags aside: a layout, no text.</summary>
    public static bool IsLayout(string text)
    {
        foreach (char c in text)
            if (!KeyChars.IsSpace(c) && UnicodeCategories.Of(c) != "Cc") return false;
        return true;
    }
}
