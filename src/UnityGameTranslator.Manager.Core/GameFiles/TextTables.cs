using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.GameFiles;

/// <summary>
/// How a text that a game keeps whole is cut into the texts it holds: a JSON document by its strings, an XML one by its
/// text nodes and attributes, a table by its columns, anything else by its lines. Each reading answers null when the text
/// is not of its kind, so the next one is tried.
/// </summary>
public static class TextTables
{
    /// <summary>One text found in a document: its place as a general path (indexes `[*]` for the unit) and as a concrete one, and the text.</summary>
    public readonly record struct Found(string General, string Concrete, string Value);

    // ─── JSON ───────────────────────────────────────────────────────────────────────────────────────

    private readonly record struct JsonReading(List<Found>? Texts)
    {
        /// <summary>The text is not a JSON document.</summary>
        public static readonly JsonReading NotJson = default;
    }

    /// <summary>
    /// The strings of a JSON document, in document order, each with its path in the form Newtonsoft's tokens write
    /// (`items[3].name`, `['a b']` for a name that holds a special character). Null when the text is no JSON
    /// document. Comments and a comma before a closing bracket are read past, as most readers of game data do; a
    /// document whose root is not an object or an array (a number, a bare string) is a document with these strings only.
    /// </summary>
    public static List<Found>? JsonTexts(string text)
    {
        var reading = ReadJson(text);
        return reading.Texts;
    }

    private sealed class Frame
    {
        public bool Array;
        public int Index = -1;
        public string Name = "";
    }

    private static JsonReading ReadJson(string text)
    {
        string body = text.TrimStart('﻿');
        var bytes = Encoding.UTF8.GetBytes(body);
        var options = new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, MaxDepth = 1024 };
        var found = new List<Found>();
        var frames = new List<Frame>();   // the containers being read, outermost first
        try
        {
            var reader = new Utf8JsonReader(bytes, options);
            bool any = false;
            while (reader.Read())
            {
                any = true;
                switch (reader.TokenType)
                {
                    case JsonTokenType.PropertyName:
                        frames[^1].Name = reader.GetString()!;
                        break;
                    case JsonTokenType.StartObject:
                    case JsonTokenType.StartArray:
                        if (frames.Count > 0 && frames[^1].Array) frames[^1].Index++;
                        frames.Add(new Frame { Array = reader.TokenType == JsonTokenType.StartArray });
                        break;
                    case JsonTokenType.EndObject:
                    case JsonTokenType.EndArray:
                        frames.RemoveAt(frames.Count - 1);
                        break;
                    case JsonTokenType.String:
                    {
                        if (frames.Count > 0 && frames[^1].Array) frames[^1].Index++;
                        string path = PathOf(frames);
                        found.Add(new Found(GeneralPath(path), path, reader.GetString()!));
                        break;
                    }
                    default:   // a number, a boolean, null
                        if (frames.Count > 0 && frames[^1].Array) frames[^1].Index++;
                        break;
                }
            }
            return any ? new JsonReading(found) : JsonReading.NotJson;
        }
        catch (JsonException) { return JsonReading.NotJson; }
    }

    // The characters that make a property name be written ['like this'] in a token's path (Newtonsoft's own list).
    private static readonly char[] SpecialCharacters =
        { '.', ' ', '\'', '/', '"', '[', ']', '(', ')', '\t', '\n', '\r', '\f', '\b', '\\', '\u0085', '\u2028', '\u2029' };

    /// <summary>
    /// A name inside `['…']` as Newtonsoft writes it (measured over every character below U+3000): the quote and the backslash are escaped, the five control characters by their letter, and the three line
    /// separators by their code. A save file whose keys hold an apostrophe (`You're nervous…`) names its units this way, in the prototype's inventory.
    /// </summary>
    private static string Escaped(string name)
    {
        var sb = new StringBuilder(name.Length + 4);
        foreach (char c in name)
            switch (c)
            {
                case '\'': sb.Append("\\'"); break;
                case '\\': sb.Append("\\\\"); break;
                case '\b': sb.Append("\\b"); break;
                case '\t': sb.Append("\\t"); break;
                case '\n': sb.Append("\\n"); break;
                case '\f': sb.Append("\\f"); break;
                case '\r': sb.Append("\\r"); break;
                case '\u0085': case '\u2028': case '\u2029': sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture)); break;
                default: sb.Append(c); break;
            }
        return sb.ToString();
    }

    private static string PathOf(List<Frame> frames)
    {
        var sb = new StringBuilder();
        foreach (var f in frames)
        {
            if (f.Array) { sb.Append('[').Append(f.Index.ToString(CultureInfo.InvariantCulture)).Append(']'); continue; }
            if (f.Name.IndexOfAny(SpecialCharacters) >= 0) sb.Append("['").Append(Escaped(f.Name)).Append("']");
            else { if (sb.Length > 0) sb.Append('.'); sb.Append(f.Name); }
        }
        return sb.ToString();
    }

    private static string GeneralPath(string path) => GameInventory.Generalize(path);

    // ─── XML ────────────────────────────────────────────────────────────────────────────────────────

    private readonly record struct XmlReading(List<Found>? Texts)
    {
        /// <summary>The text is not an XML document.</summary>
        public static readonly XmlReading NotXml = default;
    }

    /// <summary>
    /// The texts of an XML document: each text node and each attribute value, by its path — general (`entries/entry`,
    /// `entries/entry/@name`: the unit) and concrete (with positions: one text). Entities are decoded. No DTD is
    /// processed: a document cannot reach outside itself. Null when the text is not XML.
    /// </summary>
    public static List<Found>? XmlTexts(string text)
    {
        string t = text.TrimStart('﻿').TrimStart();
        if (!t.StartsWith('<')) return null;
        return ReadXml(t).Texts;
    }

    private static XmlReading ReadXml(string t)
    {
        XDocument doc;
        try
        {
            using var reader = XmlReader.Create(new StringReader(t), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
            doc = XDocument.Load(reader);
        }
        catch (XmlException) { return XmlReading.NotXml; }
        if (doc.Root is null) return XmlReading.NotXml;

        var found = new List<Found>();
        void Walk(XElement e, string general, string concrete)
        {
            foreach (var a in e.Attributes().Where(a => !a.IsNamespaceDeclaration))
                found.Add(new Found(general + "/@" + a.Name.LocalName, concrete + "/@" + a.Name.LocalName, a.Value));
            var index = new Dictionary<string, int>(StringComparer.Ordinal);
            int textIndex = 0;
            foreach (var n in e.Nodes())
            {
                if (n is XText x && !string.IsNullOrWhiteSpace(x.Value))
                    found.Add(new Found(general + "/text()", concrete + $"/text()[{textIndex++}]", x.Value));
                else if (n is XElement c)
                {
                    string name = c.Name.LocalName;
                    index[name] = index.TryGetValue(name, out int i) ? i + 1 : 0;
                    Walk(c, general + "/" + name, concrete + "/" + name + $"[{index[name]}]");
                }
            }
        }
        Walk(doc.Root, doc.Root.Name.LocalName, doc.Root.Name.LocalName);
        return new XmlReading(found);
    }

    // ─── tables ─────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The rows of a text that is a table, or null. The separator is not taken from a list: it is the character — neither
    /// letter, mark nor digit — that occurs the SAME number of times (at least once) on the most lines, counted outside
    /// quoted fields. Only the lines with exactly that count are rows; the rest (a comment) are left out. A table needs
    /// two such lines at least. A quoted field spread over several lines is not joined: such a row is left out.
    ///
    /// ⚠ Which characters are letters, digits or marks comes from the runtime's Unicode data (15 on .NET 8), where the
    /// prototype's came from the mod's tables (18). The two agree on every game tested; a socle question
    /// ("the category of a character") would put one Unicode under both.
    /// </summary>
    public static List<string[]>? TableRows(string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n').Where(l => l.Length > 0).ToList();
        if (lines.Count < 2) return null;
        var tally = new Dictionary<(char, int), int>();
        var quoted = new Dictionary<(char, int), int>();   // lines where a field it splits off is a whole quoted field
        foreach (var l in lines)
        {
            var candidates = new HashSet<char>();
            foreach (char c in l)
            {
                var g = UnicodeCategories.Of(c);
                // a letter, a mark, a digit and the quote can never be the separator
                if (g[0] is 'L' or 'M' || g == "Nd" || c == '"')
                    continue;
                candidates.Add(c);
            }
            // Counted OUTSIDE quoted fields (RFC 4180): a description holding commas between quotes does not hide the real separator.
            foreach (char c in candidates)
            {
                int n = Fields(l, c).Count - 1;
                if (n <= 0) continue;
                tally.TryGetValue((c, n), out int t); tally[(c, n)] = t + 1;
                if (OpensQuote(l, c)) { quoted.TryGetValue((c, n), out int q); quoted[(c, n)] = q + 1; }
            }
        }
        if (tally.Count == 0) return null;
        // Two characters on every line the same number of times are told apart by where the quotes open: a quoted field
        // starts right after the separator (RFC 4180).
        var best = tally.OrderByDescending(p => p.Value).ThenByDescending(p => quoted.GetValueOrDefault(p.Key)).First();
        if (best.Value < 2) return null;
        var (sep, count) = best.Key;
        // The character most shared by the lines ENDS every line it is counted on: it closes lines of prose, it does not
        // separate columns — the text is lines, not a table.
        if (lines.Where(l => Fields(l, sep).Count - 1 == count).All(l => l.EndsWith(sep.ToString(), StringComparison.Ordinal))) return null;
        return lines.Select(l => Fields(l, sep)).Where(f => f.Count == count + 1).Select(f => f.ToArray()).ToList();
    }

    /// <summary>Whether a field this separator splits off a line opens with a quote right after it and closes at the next one or the end.</summary>
    private static bool OpensQuote(string line, char sep)
    {
        for (int i = 0; i < line.Length - 1; i++)
        {
            if (line[i] != sep || line[i + 1] != '"') continue;
            int close = line.IndexOf('"', i + 2);
            if (close > 0 && (close == line.Length - 1 || line[close + 1] == sep)) return true;
        }
        return false;
    }

    /// <summary>
    /// The fields of one line for a separator, RFC 4180 quoting: a quote OPENS a quoted field only at the start of a field,
    /// closes it before a separator or the end of the line, and "" inside stands for one quote. A quote anywhere else is an
    /// ordinary character.
    /// </summary>
    private static List<string> Fields(string line, char sep)
    {
        var fields = new List<string>();
        var sb = new StringBuilder();
        int i = 0;
        while (true)
        {
            sb.Clear();
            if (i < line.Length && line[i] == '"')
            {
                int j = i + 1;
                var q = new StringBuilder();
                bool closed = false;
                while (j < line.Length)
                {
                    if (line[j] == '"')
                    {
                        if (j + 1 < line.Length && line[j + 1] == '"') { q.Append('"'); j += 2; continue; }
                        if (j + 1 == line.Length || line[j + 1] == sep) { closed = true; j++; break; }
                    }
                    q.Append(line[j]); j++;
                }
                if (closed) { fields.Add(q.ToString()); i = j; }
                else { int k = line.IndexOf(sep, i); fields.Add(k < 0 ? line.Substring(i) : line.Substring(i, k - i)); i = k < 0 ? line.Length : k; }
            }
            else
            {
                int k = line.IndexOf(sep, i);
                fields.Add(k < 0 ? line.Substring(i) : line.Substring(i, k - i));
                i = k < 0 ? line.Length : k;
            }
            if (i >= line.Length) break;
            i++;   // past the separator
            if (i == line.Length) { fields.Add(""); break; }
        }
        return fields;
    }
}
