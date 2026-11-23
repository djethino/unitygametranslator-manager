using UnityGameTranslator.Common;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>One step a model proposes to turn a stored text into what the player reads.</summary>
/// <param name="Op">regex_replace, drop_if_matches, split, trim or unescape — the closed list.</param>
public sealed record TextTransform(string Op, string? Pattern = null, string? With = null);

/// <summary>
/// The closed vocabulary of transformations a model may propose for a stored text, run by this program — never by the model:
/// regex_replace (pattern, with), drop_if_matches (a stored text that shows nothing), split (pattern), trim, unescape (a
/// line break written out becomes one). .NET regular expressions.
///
/// A pattern comes from a model and may be written so that it never ends on some text: every match is bounded in time
/// (a bound on one computation, not a wait before trying again). A pattern that is no regular expression, or that runs out
/// of time, is a transform that cannot run, said so by the caller.
/// </summary>
public static class TextTransforms
{
    public static readonly string[] Ops = { "regex_replace", "unescape", "trim", "drop_if_matches", "split" };
    private static readonly TimeSpan MatchBound = TimeSpan.FromMilliseconds(200);

    /// <summary>The texts a stored text becomes: each step applied to every text the one before gave, those left blank dropped.</summary>
    public static IEnumerable<string> Apply(IReadOnlyList<TextTransform>? transforms, string raw)
    {
        var items = new List<string> { raw };
        foreach (var t in transforms ?? Array.Empty<TextTransform>())
        {
            var next = new List<string>();
            foreach (var s in items)
            {
                switch (t.Op)
                {
                    case "regex_replace": next.Add(Regex.Replace(s, t.Pattern!, t.With ?? "", RegexOptions.None, MatchBound)); break;
                    case "unescape": next.Add(Unescape(s)); break;
                    case "trim": next.Add(s.TrimSpaces()); break;
                    case "drop_if_matches": if (!Regex.IsMatch(s, t.Pattern!, RegexOptions.None, MatchBound)) next.Add(s); break;
                    case "split": next.AddRange(Regex.Split(s, t.Pattern!, RegexOptions.None, MatchBound)); break;
                }
            }
            items = next;
        }
        return items.Where(s => !Spaces.IsBlank(s));
    }

    /// <summary>C-style escapes written in full: \n \r \t \" \' \\ \uXXXX.</summary>
    public static string Unescape(string s)
    {
        if (s.IndexOf('\\') < 0) return s;
        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c != '\\' || i + 1 >= s.Length) { sb.Append(c); continue; }
            char e = s[++i];
            switch (e)
            {
                case 'n': sb.Append('\n'); break;
                case 'r': sb.Append('\r'); break;
                case 't': sb.Append('\t'); break;
                case '"': sb.Append('"'); break;
                case '\'': sb.Append('\''); break;
                case '\\': sb.Append('\\'); break;
                case 'u' when i + 4 < s.Length && int.TryParse(s.AsSpan(i + 1, 4), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out int cp):
                    sb.Append((char)cp); i += 4; break;
                default: sb.Append('\\').Append(e); break;
            }
        }
        return sb.ToString();
    }

    /// <summary>
    /// The transforms a model's answer holds, or null and why not: an answer that is no list of transforms, a step with no
    /// operation or one outside <see cref="Ops"/>, a step that needs a pattern and has none, a pattern that is no regular expression.
    /// ⚠ A step with no pattern was read as one, then threw in <see cref="Apply"/> (2026-11-23): what cannot run is refused HERE, where
    /// the pass's second attempt is offered, never midway through applying it.
    /// </summary>
    public static List<TextTransform>? Read(string reply, out string? problem)
    {
        problem = null;
        try
        {
            using var doc = JsonDocument.Parse(reply);
            var list = new List<TextTransform>();
            foreach (var t in doc.RootElement.GetProperty("transforms").EnumerateArray())
            {
                if (!t.TryGetProperty("op", out var op) || op.ValueKind != JsonValueKind.String) throw new JsonException("a transform has no op");
                string? pattern = t.TryGetProperty("pattern", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
                string? with = t.TryGetProperty("with", out var w) && w.ValueKind == JsonValueKind.String ? w.GetString() : null;
                string name = op.GetString()!;
                if (!Ops.Contains(name, StringComparer.Ordinal)) throw new JsonException($"the operation {name} is not one of {string.Join(", ", Ops)}");
                if (pattern is null && name is "regex_replace" or "drop_if_matches" or "split") throw new JsonException($"the step {name} has no pattern");
                list.Add(new TextTransform(name, pattern, with));
            }
            foreach (var t in list.Where(t => t.Pattern != null)) _ = new Regex(t.Pattern!);
            return list;
        }
        catch (JsonException ex) { problem = ex.Message; return null; }
        catch (KeyNotFoundException ex) { problem = ex.Message; return null; }
        catch (InvalidOperationException ex) { problem = ex.Message; return null; }
        catch (ArgumentException ex) { problem = ex.Message; return null; }
    }
}
