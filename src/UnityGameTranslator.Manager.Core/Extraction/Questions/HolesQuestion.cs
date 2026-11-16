using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.GameFiles;

namespace UnityGameTranslator.Manager.Core.Extraction.Questions;

/// <summary>What the holes step made of one unit, and what it says about it.</summary>
/// <param name="Unit">The unit with the pieces the game fills with a number replaced (the filled form REPLACES the stored one).</param>
/// <param name="Log">The lines the log holds for this unit.</param>
public sealed record FilledUnit(GameUnit Unit, string Log, int Numbers, int NoDigit, int NotInTexts, int TokenPieces, int FormatHoles)
{
    /// <summary>The reply could not be read: no unit, no log — the caller says so.</summary>
    public static readonly FilledUnit? Unreadable = null;
}

/// <summary>
/// THE HOLES QUESTION — the one place its words are written. A stored text `+ [value1] to Maximum HP per level.` is shown
/// with a number the mod replaces by `[!v*N]` in its key; without replacing `[value1]` by a number the stored text never equals
/// the line the player sees. ONE question per unit: "copy, exactly as written, the pieces the game replaces with a NUMBER when
/// it shows these texts — none if there are none"; the answer "none" IS the filter. This program checks that each piece is in
/// the unit's texts, then replaces it.
///
/// Port of the prototype's `Holes.cs`, held by its log (`holes-log.txt`).
/// </summary>
public static class HolesQuestion
{
    /// <summary>What the model is told.</summary>
    public const string Instruction = "You look at texts a video game stores in its files. Answer only with what is asked.";

    /// <summary>The shape the answer must take, asked of the server as a schema: the pieces copied, as a list.</summary>
    public const string Schema = """{"type":"object","properties":{"pieces":{"type":"array","items":{"type":"string"}}},"required":["pieces"]}""";

    /// <summary>A private mark put before the number: a hole beside another (`{3}{0}`) stays a number of its own.</summary>
    public const char FormatMark = '\uE0FF';

    /// <summary>The question about one unit: where it is and twelve of its texts spread over it.</summary>
    public static string Of(GameUnit u)
    {
        var distinct = u.Texts.Distinct().ToList();
        int n = Math.Min(12, distinct.Count);
        string samples = string.Join("\n", Enumerable.Range(0, n).Select(i => "  " + GameUnits.Clip(distinct[i * distinct.Count / n].Replace("\n", "⏎"), 160)));
        return $"Where the game keeps them: {GameUnits.Location(u)}\nTexts:\n{samples}\nCopy, exactly as written, the pieces the game replaces with a NUMBER when it shows these texts. None if there are none.";
    }

    // ─── what a piece is ────────────────────────────────────────────────────────────────────────────
    // The categories come from the project's Unicode (the socle's UnicodeCategories), never from the runtime's: the same as the mod's.

    private static string Category(char c) => UnicodeCategories.Of(c);

    /// <summary>Whether a piece holds a decimal digit (Unicode Nd, any script).</summary>
    private static bool HasDigit(string piece) => piece.Any(c => Category(c) == "Nd");

    /// <summary>A piece of separators and controls alone (Unicode Z* and Cc).</summary>
    private static bool Blank(string piece) => piece.All(c => Category(c)
        is "Zs" or "Zl" or "Zp" or "Cc");

    /// <summary>A piece that opens and closes with a pair of its own (Unicode Ps … Pe): `{0}`, `[value1]`.</summary>
    private static bool Enclosed(string piece) => piece.Length >= 2
        && Category(piece[0]) == "Ps" && Category(piece[^1]) == "Pe";

    private static readonly Regex FormatHole = new(@"^\{[0-9]+(?:[:,][^}]*)?\}%?$");

    /// <summary>
    /// Whether the edge before index <paramref name="b"/> cuts inside a word: a letter, digit or mark of a script written with spaces on both sides (<see cref="WordGlue"/>: Unicode's line-break data
    /// leaves out the scripts that break between letters). ⚠ The prototype's own rule (`Holes.Glued`), not <see cref="WordGlue"/> alone: the low line is a word constituent for UAX #29 and is NOT one here —
    /// `Library_11b` has the number `11b` after an identifier's separator, and the prototype replaces it (measured: 8 keys of a game's file the Manager did not have).
    /// </summary>
    private static bool Glued(string t, int b)
    {
        if (b <= 0 || b >= t.Length) return false;
        static bool Word(char c) => WordGlue.IsGlued(c) && Category(c) is "Lu" or "Ll" or "Lt" or "Lm" or "Lo" or "Nd" or "Mn" or "Mc";
        return Word(t[b - 1]) && Word(t[b]);
    }

    /// <summary>
    /// Every occurrence of a piece replaced by 0 — with the pair of punctuation that encloses it when there is one (Ps and Pe:
    /// `[`…`]`, `{`…`}`, `(`…`)`): the AI copies `value1` for `[value1]`, and `[0]` is not the number the game shows.
    /// Only a piece standing as a word of its own: never the `B` of `BOX`. A script written without spaces breaks between its
    /// letters, so its pieces are still found (<see cref="WordGlue"/>, Unicode's line-break data).
    /// </summary>
    public static string Replace(string t, string piece)
    {
        var sb = new StringBuilder();
        int at = 0;
        while (true)
        {
            int i = t.IndexOf(piece, at, StringComparison.Ordinal);
            if (i < 0) { sb.Append(t, at, t.Length - at); break; }
            int start = i, end = i + piece.Length;
            if (Glued(t, start) || Glued(t, end))
            {
                sb.Append(t, at, end - at);
                at = end;
                continue;
            }
            // a piece copied WITHOUT its own pair: `{0}` is whole already, and the pair around it is the text's
            if (start > at && end < t.Length && !Enclosed(piece)
                && Category(t[start - 1]) == "Ps" && Category(t[end]) == "Pe")
            { start--; end++; }
            sb.Append(t, at, start - at).Append(FormatMark).Append('0');
            at = end;
        }
        return sb.ToString();
    }

    /// <summary>
    /// The unit with its numbers filled, from the model's reply; null when the reply is unreadable. <paramref name="gameTokens"/>
    /// are what the game's code replaces with a name: a piece touching one is no number, whatever the model says.
    /// </summary>
    public static FilledUnit? Fill(GameUnit u, string reply, IReadOnlyList<string> gameTokens)
    {
        List<string> pieces;
        try
        {
            using var doc = JsonDocument.Parse(reply);
            if (!doc.RootElement.TryGetProperty("pieces", out var list) || list.ValueKind != JsonValueKind.Array) return FilledUnit.Unreadable;
            pieces = list.EnumerateArray().Select(p => p.GetString() ?? "").Where(p => p.Length > 0).Distinct().ToList();
        }
        catch (JsonException) { return FilledUnit.Unreadable; }

        bool TouchesToken(string p) => gameTokens.Any(t => t.Contains(p, StringComparison.Ordinal) || p.Contains(t, StringComparison.Ordinal));
        // a piece must be in the unit's texts as written, hold a digit (the stored form of a slot carries its index or a
        // sample), and be more than white space
        var present = pieces.Where(p => !Blank(p) && HasDigit(p) && u.Texts.Any(t => t.Contains(p, StringComparison.Ordinal))).ToList();
        var noDigit = pieces.Where(p => !Blank(p) && !HasDigit(p)).ToList();
        var tokenPieces = present.Where(TouchesToken).ToList();
        // a FORMAT's hole (`{0}`) is already a slot of the key, braced; the filled shape is derived from it later
        var formatHoles = present.Where(p => FormatHole.IsMatch(p)).ToList();
        var real = present.Except(tokenPieces).Except(formatHoles).OrderByDescending(p => p.Length).ToList();
        var notInTexts = pieces.Except(present).Except(noDigit).ToList();

        var log = new StringBuilder($"=== {u.Id}\n  numbers: {string.Join(" ⏐ ", real)}");
        if (noDigit.Count > 0) log.Append($"\n  no digit, not a number: {string.Join(" ⏐ ", noDigit)}");
        if (notInTexts.Count > 0) log.Append($"\n  not in the texts: {string.Join(" ⏐ ", notInTexts)}");
        if (tokenPieces.Count > 0) log.Append($"\n  game tokens, not numbers: {string.Join(" ⏐ ", tokenPieces)}");

        string FillText(string t) { foreach (var p in real) t = Replace(t, p); return t; }
        var unit = new GameUnit { Id = u.Id, Texts = u.Texts.Select(FillText).ToList(), Path = u.Path, Last = u.Last, Asset = u.Asset };
        return new FilledUnit(unit, log.ToString(), real.Count, noDigit.Count, pieces.Count - present.Count - noDigit.Count, tokenPieces.Count, formatHoles.Count);
    }
}
