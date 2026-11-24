using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>One thing the optimization found and did NOT write, for a person to read: the line, what kind of thing it is (`check`, `link`, `term`), and it in words. Listed in the card of its step; never put in the file.</summary>
public sealed record ToReadLine(string Key, string Kind, string Why);

/// <summary>What linking the lines of a file made: every line of the file in its order (the machine's now linked), how many were, what was left to read, and the lines whose text could not be linked at all, each said.</summary>
public sealed record LinkingResult(IReadOnlyList<KeyValuePair<string, TranslationLine>> Lines, int Linked, IReadOnlyList<ToReadLine> ToRead, IReadOnlyList<string> Problems);

/// <summary>
/// THE LINKS OF AN OPTIMIZED FILE (the last phase): each line the machine wrote is found again in its CLEAR text against the terms the file holds NOW (after the terms and the checks have settled them),
/// by the socle's own rule (<see cref="LinkFinding.Find"/>: a term is a candidate for a sentence only if the sentence's SOURCE cites it; ONE place in the text is a link, none or several is none; nothing is
/// ever rewritten but the markers). Whatever a person decided on the line is its `before`: a link they set stays when its words are found once, a term they refused is never proposed again.
///
/// 🔴 A line a person stands behind (an H with words, a V, an S) is NEVER written: if a term is written in it with no link, that is said (<see cref="ToReadLine"/>, `link`) and nothing else. A line the
/// machine wrote that holds a link a person set is left as it is when that link's words are no longer found: the person's decision is theirs, said as « to read » (decided by the user, 2026-11-24).
/// Idempotent: linking a file already linked gives the same file.
/// </summary>
public static class LineLinks
{
    /// <param name="lines">The lines of the game as the file will hold them, in order. The terms are the lines marked `term` that hold words.</param>
    /// <param name="fileFormat">The format of the file (a format 1 text has no marker: `[!g*0]` there is the game's own text).</param>
    public static LinkingResult Run(IReadOnlyList<KeyValuePair<string, TranslationLine>> lines, int fileFormat = 2)
    {
        var byKey = new Dictionary<string, TranslationLine>(StringComparer.Ordinal);
        foreach (var p in lines) byKey[p.Key] = p.Value;
        TranslationLine? EntryOf(string key) => byKey.TryGetValue(key, out var line) ? line : null;
        var index = TermIndex.Build(lines);

        var made = new List<KeyValuePair<string, TranslationLine>>(lines.Count);
        var toRead = new List<ToReadLine>();
        var problems = new List<string>();
        int linked = 0;
        foreach (var pair in lines)
        {
            var (key, line) = (pair.Key, pair.Value);
            if (string.IsNullOrEmpty(line.Value) || line.Term || LineMarkers.ClosedSlots(key).Count > 0 || key.Contains("[!T*", StringComparison.Ordinal)) { made.Add(pair); continue; }

            string tag = string.IsNullOrEmpty(line.Tag) ? "A" : line.Tag!;
            bool person = Merge.IsByHand(tag, line.Value!);
            string clear = LinkEditing.Show(line, fileFormat, EntryOf, Casing.UpperFirst!, Casing.LowerFirst!).Text;
            var found = LinkFinding.Find(index, clear, key, line);
            if (found.Problem is not null)
            {
                problems.Add($"{key}: the text holds a link marker that points at nothing, so it is not linked");
                made.Add(pair);
                continue;
            }

            if (person)
            {
                // a person's line is never written: a term they wrote without its link is only told
                var known = (line.Links ?? Array.Empty<LineLink>()).GroupBy(l => l.To ?? "", StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
                var unseen = new List<string>();
                foreach (var group in found.Links.GroupBy(l => l.To ?? "", StringComparer.Ordinal))
                    if (group.Count() > known.GetValueOrDefault(group.Key)) unseen.Add(group.Key);
                if (unseen.Count > 0) toRead.Add(new ToReadLine(key, "link", "writes " + string.Join(", ", unseen.Select(t => "«" + t + "»")) + " with no link"));
                made.Add(pair);
                continue;
            }

            // the machine's line that holds a link a person set which is not found again: theirs to decide, the line stays as it is
            if (found.NotFound.Count > 0)
            {
                toRead.Add(new ToReadLine(key, "link", "a link a person set is not found in its words: " + string.Join(", ", found.NotFound.Select(l => "«" + l.To + "»"))));
                made.Add(pair);
                continue;
            }

            if (SameLinking(line, found))
            {
                made.Add(pair);
                continue;
            }

            var linkedLine = line;
            linkedLine.Value = found.V;
            linkedLine.Links = found.Links.Count > 0 ? found.Links.ToList() : null;
            if (found.Links.Count > 0) linked++;
            made.Add(new KeyValuePair<string, TranslationLine>(key, linkedLine));
        }

        return new LinkingResult(made, linked, toRead, problems);
    }

    /// <summary>Whether the line already holds what finding gave: the same text and the same links, position by position.</summary>
    private static bool SameLinking(TranslationLine line, FoundLinks found)
    {
        int held = line.Links?.Count ?? 0;
        if (held != found.Links.Count || !string.Equals(line.Value, found.V, StringComparison.Ordinal)) return false;
        for (int i = 0; i < held; i++)
        {
            LineLink a = line.Links![i], b = found.Links[i];
            if (a.To != b.To || a.Form != b.Form || a.Case != b.Case || a.By != b.By || a.Was != b.Was || a.Own != b.Own) return false;
        }

        return true;
    }
}
