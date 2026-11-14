using System.Text;
using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>Who the file is for: the game it was made from and the two languages.</summary>
/// <param name="SteamId">The Steam app id as text, or null when the game has none (written as null, never a number).</param>
public sealed record ColdFileHeader(string GameName, string? SteamId, string SourceLanguage, string TargetLanguage, string Uuid);

/// <summary>Why a line is not in the file, and which line it is.</summary>
public sealed record ColdFileSkip(string Key, string Why);

/// <summary>The file assembled: its lines in order, what was left out and why, and the text to write.</summary>
/// <param name="Format">The format the file must be stamped with: that of what it CONTAINS (<see cref="TranslationFormat.OfContent"/>).</param>
/// <param name="Lines">The lines in the file's order, each with its capture-order index.</param>
/// <param name="Skipped">Every extracted text or template that is not a line of the file, with the reason: no answer yet, a lone surrogate, a refusal of the socle.</param>
/// <param name="Notes">What the assembly decided that a person may want to read: a term whose line says another word than the glossary.</param>
public sealed record ColdFileReading(int Format, IReadOnlyList<KeyValuePair<string, TranslationLine>> Lines, IReadOnlyList<ColdFileSkip> Skipped, IReadOnlyList<string> Notes, string Json);

/// <summary>
/// THE FILE A COLD TRANSLATION LEAVES — a new `translations.json` for a game (a new lineage, no link to the site): the lines the
/// extraction found, each with the translation the model gave it, the templates of the names the game glues, the lists they read,
/// the game's tokens. Assembled from what the steps before it found; it asks nothing and invents nothing: a text with no answer
/// is not written, and said.
///
/// What it owes the file is checked by the socle before a line is written (<see cref="LineWrites.Refusal"/>,
/// <see cref="GameTokenList.Refusal(IReadOnlyList{string})"/>, <see cref="TemplateIds.Collision"/>): a file the socle would refuse
/// is never handed over.
/// </summary>
public static class ColdFile
{
    /// <summary>The tag of a line the machine translated.</summary>
    public const string MachineTag = "A";

    /// <param name="keys">The extracted texts (<see cref="ExtractedTexts.Keys"/>), in the order the file lists them.</param>
    /// <param name="answers">The translation of each key. A key with none is left out and said.</param>
    /// <param name="terms">The terms of the game the glossary kept (<see cref="GameGlossary"/>): each is ONE line marked `term` — the line of the extraction when its key is one, else a line of its own with the glossary's word.</param>
    /// <param name="templates">The templates of the names the game glues (<see cref="RecipeReading.Templates"/>): their lines follow the extracted texts, their lists go to `_lists`.</param>
    /// <param name="tokens">The game's tokens (<see cref="TokenReading.Tokens"/>): written in `_lists.tokens`.</param>
    /// <param name="variables">What the player types and the game writes into its texts (<see cref="VariableReading.Declared"/>): the file's `_variables`.</param>
    public static ColdFileReading Assemble(ColdFileHeader header, IReadOnlyList<string> keys, IReadOnlyDictionary<string, string> answers,
                                           IReadOnlyList<GlossaryTerm> terms, IReadOnlyList<RecipeTemplate> templates, IReadOnlyList<string> tokens, IReadOnlyList<PlayerVariable> variables)
    {
        var skipped = new List<ColdFileSkip>();
        var notes = new List<string>();
        var lists = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var t in templates)
            foreach (var (name, list) in t.Lists)
            {
                if (lists.TryGetValue(name, out var held))
                {
                    // a name is one list: the same field gives the same entries wherever it is read
                    if (!held.SequenceEqual(list.Values)) throw new InvalidOperationException($"the list \"{name}\" holds two different sets of entries (template \"{t.Key}\")");
                }
                else lists[name] = list.Values.ToList();
            }
        var canonical = GameTokenList.Canonical(tokens);
        if (GameTokenList.Refusal(canonical) is { } badTokens) throw new InvalidOperationException(badTokens.Words);

        var all = new List<KeyValuePair<string, TranslationLine>>();
        int order = 0;
        void Add(string key, string? oracle)
        {
            if (!answers.TryGetValue(key, out var value)) { skipped.Add(new ColdFileSkip(key, "no translation yet")); return; }
            if (LoneSurrogate(key) || LoneSurrogate(value)) { skipped.Add(new ColdFileSkip(key, "holds half of a surrogate pair: a text that cannot be written in a file")); return; }
            all.Add(new KeyValuePair<string, TranslationLine>(key, new TranslationLine(value, MachineTag) { Oracle = oracle }));
        }
        foreach (var k in keys) Add(k, null);
        // a term whose key is a line of the extraction is that line, marked; any other is a line of its own, written after them
        var inFile = all.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        foreach (var t in terms)
        {
            if (inFile.TryGetValue(t.Key, out var line))
            {
                if (line.Value != t.Word) notes.Add($"the term \"{t.Key}\" is a line of the extraction that says \"{line.Value}\"; the glossary says \"{t.Word}\": the line's text is kept");
                line.Term = true;
                int at = all.FindIndex(p => p.Key == t.Key);
                all[at] = new KeyValuePair<string, TranslationLine>(t.Key, line);
            }
            else
            {
                if (LoneSurrogate(t.Key) || LoneSurrogate(t.Word)) { skipped.Add(new ColdFileSkip(t.Key, "a term holding half of a surrogate pair: not written")); continue; }
                all.Add(new KeyValuePair<string, TranslationLine>(t.Key, new TranslationLine(t.Word, MachineTag) { Term = true }));
            }
        }
        // a template of lists has no line until its translation is induced (D11); a template of whole lines is the model's own answer, said so
        foreach (var t in templates) Add(t.Key, t.Line ? "line" : null);

        // an extraction always says what the game's lists hold, `lists` empty if there are none
        int format = TranslationFormat.OfContent(true, all.Select(p => p.Value));
        var byKey = all.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        var kept = new List<KeyValuePair<string, TranslationLine>>();
        foreach (var p in all)
        {
            if (LineWrites.Refusal(p.Key, p.Value, format, k => byKey.TryGetValue(k, out var e) ? e : (TranslationLine?)null, lists.ContainsKey, true, null) is { } refusal)
            { skipped.Add(new ColdFileSkip(p.Key, refusal.Code + ": " + refusal.Words)); continue; }
            kept.Add(p);
        }
        if (TemplateIds.Collision(kept.Select(p => p.Key)) is { } collision) throw new InvalidOperationException(collision.Words);

        return new ColdFileReading(format, kept, skipped, notes, Write(header, format, kept, variables, lists, canonical));
    }

    private static bool LoneSurrogate(string s)
    {
        for (int i = 0; i < s.Length; i++)
        {
            if (char.IsHighSurrogate(s[i])) { if (i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) i++; else return true; }
            else if (char.IsLowSurrogate(s[i])) return true;
        }
        return false;
    }

    private static string Q(string s) => JsonText.Quote(s);

    private static string Write(ColdFileHeader h, int format, IReadOnlyList<KeyValuePair<string, TranslationLine>> lines, IReadOnlyList<PlayerVariable> variables,
                                Dictionary<string, List<string>> lists, IReadOnlyList<string> tokens)
    {
        var sb = new StringBuilder("{\n");
        sb.Append("  \"_engine_version\": ").Append(format).Append(",\n");
        sb.Append("  \"_uuid\": ").Append(Q(h.Uuid)).Append(",\n");
        sb.Append("  \"_game\": {\n    \"name\": ").Append(Q(h.GameName)).Append(",\n    \"steam_id\": ").Append(h.SteamId == null ? "null" : Q(h.SteamId)).Append("\n  },\n");
        sb.Append("  \"_source_language\": ").Append(Q(h.SourceLanguage)).Append(",\n");
        sb.Append("  \"_target_language\": ").Append(Q(h.TargetLanguage)).Append(",\n");
        if (variables.Count == 0) sb.Append("  \"_variables\": [],\n");
        else
        {
            sb.Append("  \"_variables\": [\n");
            for (int i = 0; i < variables.Count; i++)
            {
                var v = variables[i];
                sb.Append("    {\n      \"id\": ").Append(v.Id).Append(",\n      \"name\": ").Append(Q(v.Name)).Append(",\n      \"class\": ").Append(Q(v.Class))
                  .Append(",\n      \"path\": ").Append(Q(v.Path)).Append("\n    }").Append(i + 1 < variables.Count ? ",\n" : "\n");
            }
            sb.Append("  ],\n");
        }
        int index = 0;
        foreach (var (key, line) in lines)
        {
            sb.Append("  ").Append(Q(key)).Append(": {\n    \"v\": ").Append(Q(line.Value)).Append(",\n    \"t\": ").Append(Q(line.Tag)).Append(",\n    \"i\": ").Append(++index);
            if (line.Term) sb.Append(",\n    \"term\": true");
            if (!string.IsNullOrEmpty(line.Oracle)) sb.Append(",\n    \"oracle\": ").Append(Q(line.Oracle!));
            sb.Append("\n  },\n");
        }
        sb.Append("  \"_lists\": {\n    \"lists\": ");
        if (lists.Count == 0) sb.Append("{}");
        else
        {
            sb.Append("{\n");
            int n = 0;
            foreach (var (name, values) in lists)
            {
                sb.Append("      ").Append(Q(name)).Append(": {\n        \"values\": ").Append(Strings(values, 8)).Append("\n      }").Append(++n < lists.Count ? ",\n" : "\n");
            }
            sb.Append("    }");
        }
        if (tokens.Count > 0) sb.Append(",\n    \"tokens\": ").Append(Strings(tokens, 4));
        sb.Append("\n  }\n}\n");
        return sb.ToString();
    }

    private static string Strings(IReadOnlyList<string> values, int depth)
    {
        if (values.Count == 0) return "[]";
        var pad = new string(' ', depth + 2);
        return "[\n" + string.Join(",\n", values.Select(v => pad + Q(v))) + "\n" + new string(' ', depth) + "]";
    }
}
