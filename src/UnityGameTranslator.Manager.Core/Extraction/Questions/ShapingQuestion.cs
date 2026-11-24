using UnityGameTranslator.Common;
using System.Text;
using System.Text.RegularExpressions;
using UnityGameTranslator.Manager.Core.GameFiles;

namespace UnityGameTranslator.Manager.Core.Extraction.Questions;

/// <summary>
/// THE SHAPING QUESTIONS — the one place their words are written. A text the chain kept is stored in a form the game
/// transforms before it shows it (a speaker and an id around a line, commands, escapes written out, several lines in a
/// cell); the mod's key is the text AS SHOWN. Two questions per kept unit:
/// 1. closed, no reasoning: do these texts contain anything the player does not see on screen?
/// 2. only when yes, with reasoning: the transformations, in the closed vocabulary of <see cref="TextTransforms"/>.
/// What is shown for the unit is facts, counted and nothing named: where it is, the pieces that start and end many of its
/// texts, twelve of its texts spread over it, as stored.
///
/// Port of the prototype's `Shaping.cs`, held by its log (`shaping-log.txt`), which carries every question's facts.
/// </summary>
public static class ShapingQuestion
{
    /// <summary>The shape the answer to the first question must take, asked of the server as a schema: yes or no.</summary>
    /// <summary>The shape of the transformations' answer: a list of steps from a closed vocabulary. As the prototype sent it.</summary>
    public const string TransformsSchema = """{"type":"object","properties":{"transforms":{"type":"array","items":{"type":"object","properties":{"op":{"type":"string","enum":["regex_replace","drop_if_matches","split","trim","unescape"]},"pattern":{"type":"string"},"with":{"type":"string"}},"required":["op"]}}},"required":["transforms"]}""";

    public const string YesNoSchema = """{"type":"object","properties":{"answer":{"type":"string","enum":["yes","no"]}},"required":["answer"]}""";

    /// <summary>What the model is told before either question.</summary>
    public const string Instruction = "You look at texts a video game stores in its files. The game may not show them exactly as stored. Answer only with what is asked.";

    private static string Clip(string t, int n) => GameUnits.Clip(t.Replace("\r", "").Replace("\n", "⏎"), n);

    /// <summary>What both questions show of a unit.</summary>
    public static string Facts(GameUnit u)
    {
        var distinct = u.Texts.Distinct().ToList();
        var sb = new StringBuilder($"Where the game keeps them: {GameUnits.Location(u)} ({u.Texts.Count} texts)\n");
        string Top(Func<string, string?> piece) => string.Join(", ", distinct.Select(piece).Where(p => p != null).GroupBy(p => p)
            .Where(g => g.Count() > 1).OrderByDescending(g => g.Count()).Take(6).Select(g => $"\"{Clip(g.Key!, 30)}\" ({g.Count()})"));
        string first = Top(t => t.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault());
        string last = Top(t => t.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).LastOrDefault());
        if (first.Length > 0) sb.Append($"Pieces that start many texts: {first}{QuestionLines.End}");
        if (last.Length > 0) sb.Append($"Pieces that end many texts: {last}{QuestionLines.End}");
        int n = Math.Min(12, distinct.Count);
        sb.Append("Texts as stored:" + QuestionLines.End);
        for (int i = 0; i < n; i++) sb.Append("  " + Clip(distinct[i * distinct.Count / n], 160) + QuestionLines.End);
        return sb.ToString();
    }

    /// <summary>The first question: anything the player does not see?</summary>
    public static string HiddenPartsQuestion(string facts) =>
        facts + "\nDo these stored texts contain anything a player would NOT see on screen (ids, commands, speaker tags, escape codes written out, technical markers)? Answer yes or no.";

    /// <summary>The second question: the transforms that make the stored form the shown one.</summary>
    public static string TransformsQuestion(string facts) =>
        // 🔴 « a line break inside it stays a line break in that same text » (2026-11-24): « split what is shown as separate texts » alone had every model tried cut a dialogue line stored with
        // `\n` written out into two texts (0 of 6 answers right, 3 of 6 with this sentence; speaker tags 5/6 both ways, a list of choices joined by `|` 4/6 → 5/6, three models, two draws each —
        // analyse/smart-optimisation-conception.md §14). A text cut in two matches nothing the mod meets in a game, where the line arrives whole with its break.
        facts + "\nWrite the transforms that turn ONE stored text into exactly what the player reads on screen. A stored text is one text on screen: a line break inside it stays a line break in that same text. Remove what is not shown. Split only when the game shows the parts in different places (separate buttons, separate entries of a list). Use only regex_replace (pattern, with), drop_if_matches (pattern: a stored text that shows nothing), split (pattern), trim, unescape (\\n written out becomes a line break). .NET regular expressions.";

    /// <summary>What is added to the second question when a first answer cannot run.</summary>
    public static string CouldNotRun(string failure) => $"\n\nYour transforms failed: {failure}. Write them again.";

    /// <summary>What is added to the second question when a first answer writes text the game does not store.</summary>
    public static string Invented(string invented) =>
        $"\n\nYour transforms write text the game does not store: {invented}. The player only sees what is stored: remove, split or decode, never rename or add. Write them again.";

    /// <summary>
    /// The tags the text ENGINES interpret: Unity's legacy rich text (a closed set) and TextMeshPro's documented tags. Such a tag
    /// is in the component's text by construction — that is how rich text is written — so it is in the mod's key: a transform
    /// never takes it out.
    /// </summary>
    private static readonly HashSet<string> EngineTags = new(Names.Comparer)
    {
        "b", "i", "size", "color", "material", "quad",
        "align", "allcaps", "alpha", "br", "cspace", "font", "font-weight", "gradient", "indent", "line-height",
        "line-indent", "link", "lowercase", "margin", "mark", "mspace", "nobr", "noparse", "page", "pos", "rotate", "s",
        "smallcaps", "space", "sprite", "strikethrough", "style", "sub", "sup", "u", "uppercase", "voffset", "width",
    };

    private static readonly Regex Tag = new(@"</?([A-Za-z][A-Za-z\-]*)(?:[= ][^<>]*)?/?>");
    private const char Open = '\uE010', Close = '\uE011';   // private use: never in a game's text

    /// <summary>A text under its transforms, the engine tags set aside while they run and put back after.</summary>
    public static IEnumerable<string> Apply(IReadOnlyList<TextTransform> ts, string text)
    {
        var tags = new List<string>();
        string lifted = Tag.Replace(text, m =>
        {
            if (!EngineTags.Contains(m.Groups[1].Value)) return m.Value;
            tags.Add(m.Value);
            return $"{Open}{tags.Count - 1}{Close}";
        });
        if (tags.Count == 0) return TextTransforms.Apply(ts, text);
        var back = new Regex($"{Open}([0-9]+){Close}");
        return TextTransforms.Apply(ts, lifted).Select(t => back.Replace(t, m => tags[int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)]));
    }

    /// <summary>The texts of a unit as shown, under its transforms; null when a pattern takes too long on them (said by the caller).</summary>
    public static List<string>? Shown(GameUnit u, IReadOnlyList<TextTransform> ts, out string? failure)
    {
        failure = null;
        try { return u.Texts.SelectMany(t => Apply(ts, t)).ToList(); }
        catch (RegexMatchTimeoutException ex) { failure = "a pattern took too long: " + ex.Pattern; return null; }
    }

    /// <summary>
    /// The first stored text its transforms make WRITE something the game does not store — null when none does. A shown text
    /// keeps letters and digits of its stored text only, in their order (raw, or with written-out escapes decoded): the player
    /// never reads a letter the game does not hold, and what the game substitutes at run time is a variable, not a shape.
    /// </summary>
    public static string? Invents(GameUnit u, IReadOnlyList<TextTransform> ts)
    {
        static bool Within(string shown, string stored)
        {
            int j = 0;
            foreach (char c in shown)
            {
                if (!UnityGameTranslator.Common.UnicodeCategories.IsLetterOrDigit(c)) continue;
                while (j < stored.Length && stored[j] != c) j++;
                if (j == stored.Length) return false;
                j++;
            }
            return true;
        }
        foreach (string t in u.Texts.Distinct())
        {
            string decodedForm = TextTransforms.Unescape(t);
            foreach (string s in Apply(ts, t))
                if (!Within(s, t) && !Within(s, decodedForm))
                    return $"\"{Clip(t, 100)}\" became \"{Clip(s, 100)}\"";
        }
        return null;
    }

    /// <summary>Eight stored texts with what they become, as the log shows them.</summary>
    public static string Pairs(GameUnit u, IReadOnlyList<TextTransform> ts)
    {
        var distinct = u.Texts.Distinct().ToList();
        int n = Math.Min(8, distinct.Count);
        var sb = new StringBuilder();
        for (int i = 0; i < n; i++)
        {
            string raw = distinct[i * distinct.Count / n];
            var after = Apply(ts, raw).ToList();
            sb.Append($"  stored: {Clip(raw, 140)}\n  shown:  {(after.Count == 0 ? "(nothing)" : string.Join(" ⏐ ", after.Select(a => Clip(a, 140))))}{QuestionLines.End}");
        }
        return sb.ToString();
    }
}
