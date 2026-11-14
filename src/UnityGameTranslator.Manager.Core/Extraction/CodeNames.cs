using System.Text;
using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// WHAT A NAME IN THE GAME'S CODE IS MADE OF, in one place: the C# rule for an identifier (ECMA-334 §6.4.3), asked of the project's Unicode (<see cref="UnicodeCategories"/>) and never of the
/// runtime that happens to run the Manager. It starts with a letter (Lu Ll Lt Lm Lo), a letter number (Nl) or `_`, and goes on with those and a combining mark (Mn Mc), a decimal digit (Nd), a
/// connecting punctuation (Pc) or a formatting character (Cf). The names our reader of the code writes (`Namespace.Class::Method`, `static X.y of (…)`) are read with it.
/// The runtime's `\w` is not this rule: it lacks Nl, Mc and Cf. What both leave out: a letter outside the first plane (a regular expression reads UTF-16 units).
/// </summary>
public static class CodeNames
{
    /// <summary>Whether a code point may begin an identifier.</summary>
    public static bool IsStart(int codePoint) => codePoint == '_' || UnicodeCategories.Of(codePoint) is { } c && (c[0] == 'L' || c == "Nl");

    /// <summary>Whether a code point may be inside an identifier.</summary>
    public static bool IsPart(int codePoint) => codePoint == '_' || UnicodeCategories.Of(codePoint) is { } c && (c[0] == 'L' || c is "Nl" or "Mn" or "Mc" or "Nd" or "Pc" or "Cf");

    /// <summary>
    /// The inside of a regular expression's character class that holds every character an identifier may be made of in the first plane, as ranges of the project's tables (built once; a class
    /// written by hand would be the runtime's again).
    /// </summary>
    public static readonly string PartClass = BuildClass(IsPart);

    /// <summary>The same for the first character of an identifier (<see cref="IsStart"/>).</summary>
    public static readonly string StartClass = BuildClass(IsStart);

    /// <summary>One character of an identifier, as a regular expression.</summary>
    public static readonly string Id = "[" + PartClass + "]";

    /// <summary>One character of a dotted type name (`Namespace.Class`, a nested `A/B`, a generic's `` `1 ``, `A+B`).</summary>
    public static readonly string TypeChar = "[" + PartClass + @".`/+]";

    /// <summary>The same, with the angle brackets a compiler-generated name carries (`&lt;&gt;c`).</summary>
    public static readonly string TypeCharAngle = "[" + PartClass + @".`/+<>]";

    /// <summary>One character of a member's name, with its generic marks (`Method&lt;T&gt;`).</summary>
    public static readonly string MemberChar = "[" + PartClass + @".<>`]";

    private static string BuildClass(Func<int, bool> member)
    {
        var sb = new StringBuilder();
        int start = -1;
        for (int cp = 0; cp <= 0x10000; cp++)
        {
            bool part = (cp < 0xD800 || cp > 0xDFFF) && cp <= 0xFFFF && member(cp);
            if (part && start < 0) start = cp;
            if (!part && start >= 0)
            {
                int end = cp - 1;
                sb.Append(Escape(start));
                if (end > start) sb.Append('-').Append(Escape(end));
                start = -1;
            }
        }

        return sb.ToString();
    }

    private static string Escape(int cp) => "\\u" + cp.ToString("X4");
}
