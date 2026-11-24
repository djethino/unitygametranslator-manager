using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>A template deduced from the lines of a file.</summary>
/// <param name="Key">The key, the varying text written as an open slot (<see cref="TemplateDeduction.Slot"/>).</param>
/// <param name="Value">Its translation, deduced from the lines (never asked).</param>
/// <param name="Covered">The lines it reproduces word for word, in the file's order: what the cleanup may take out (a machine's line) or put in « to read » (a person's).</param>
/// <param name="Disagree">The lines of the same frame whose translation says something else: they stay, as they are.</param>
/// <param name="Fillers">Each covered line's varying text, by the line's key.</param>
public sealed record DeducedTemplate(string Key, string Value, IReadOnlyList<string> Covered, IReadOnlyList<string> Disagree, IReadOnlyDictionary<string, string> Fillers);

/// <summary>What deducing templates from the lines made.</summary>
/// <param name="Templates">The templates, the most lines first.</param>
/// <param name="NewLines">The varying texts no line of the file held, each with the translation read in its own sentence (key, translation), in the order found: lines to add, so that the template reproduces the sentence.</param>
/// <param name="Report">One line each: accepted, refused and why, the conflicts.</param>
public sealed record TemplateDeductionResult(IReadOnlyList<DeducedTemplate> Templates, IReadOnlyList<KeyValuePair<string, string>> NewLines, IReadOnlyList<string> Report);

/// <summary>
/// TEMPLATES DEDUCED FROM THE LINES of a file that exists, with no question to a model and no file of the game (the optimisation, É9 of
/// analyse/smart-optimisation-carte.md; the method and its reading on three files: analyse/smart-optimisation-conception.md §10):
///
///  1. a line whose key holds another key of the file at word edges (<see cref="LinkFinding.TextsWithin"/>) gives a FRAME: the key with that text
///     replaced by an open slot (« Give item (&lt;highlight&gt;[!T*0]&lt;/highlight&gt;) » from « Give item (&lt;highlight&gt;Hook&lt;/highlight&gt;) »);
///  2. a frame at least two different texts fill, whose fixed part holds a letter, is a candidate (a frame of signs alone — « [!T*0]! » — is no sentence);
///  3. its translation is read in the lines: the translation of the text that fills it, found ONCE and exactly as written in the sentence's
///     translation (<see cref="LinkFinding.WrittenIn"/>), replaced by the slot. The translated frame MORE THAN HALF of the lines that gave one give,
///     and at least two, is the template's; the others disagree and stay as they are;
///  4. a line that fits the frame with a text NO line holds (« got a ladder! »): that text's translation is read in its own sentence's, by the
///     template's translation — a line to add, never asked.
///
/// An open slot holds a text the file translates (the mod's display, `DisplayMatch` branch T), so no list is written. Nothing of a language here,
/// no length written in a constant: a word edge is the socle's (UAX #14), a majority is more than half.
/// </summary>
public static class TemplateDeduction
{
    /// <summary>The open slot the varying text becomes (spec/translation-file/schema.json, `x-markers.openSlot`).</summary>
    public const string Slot = "[!T*0]";

    public static TemplateDeductionResult Run(IReadOnlyList<KeyValuePair<string, TranslationLine>> lines)
    {
        // the lines that say something: a value, not skipped, not the mod's own interface, no marker of the format 2 in the key
        var value = new Dictionary<string, string>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var (key, line) in lines)
        {
            if (string.IsNullOrEmpty(line.Value) || line.Tag is "S" or "M" || key.Contains("[!T*", StringComparison.Ordinal) || key.Contains("[!L*", StringComparison.Ordinal)
                || key.Contains("[!g*", StringComparison.Ordinal) || line.Value.Contains("[!g*", StringComparison.Ordinal) || line.Value.Contains("[!T*", StringComparison.Ordinal)
                || value.ContainsKey(key)) continue;
            value[key] = line.Value!;
            order.Add(key);
        }
        var report = new List<string>();

        // 1. the frames: a text of the file inside a key (a text with a slot of its own fills none: what it shows is computed)
        // …and a text with no letter (« ! », « ... ») fills nothing: what varies there is punctuation, not a text of the game
        var fillers = TermIndex.OfKeys(order.Where(k => !k.Contains("[!", StringComparison.Ordinal) && k.IndexOf('\n') < 0 && TextChars.HasLetter(k)));
        var frames = new Dictionary<string, List<(string Key, string Filler)>>(StringComparer.Ordinal);
        foreach (string key in order)
            foreach (var place in LinkFinding.TextsWithin(fillers, key))
            {
                string frame = key.Substring(0, place.Start) + Slot + key.Substring(place.End);
                if (!frames.TryGetValue(frame, out var at)) frames[frame] = at = new List<(string, string)>();
                at.Add((key, place.Key));
            }

        // 2-3. the candidates, the most lines first, and their translation read in the lines
        var candidates = frames.Where(f => f.Value.Select(x => x.Filler).Distinct(StringComparer.Ordinal).Count() >= 2 && TextChars.HasLetter(f.Key.Replace(Slot, "")))
                               .OrderByDescending(f => f.Value.Count).ThenBy(f => f.Key, StringComparer.Ordinal).ToList();
        var taken = new HashSet<string>(StringComparer.Ordinal);
        var templates = new List<DeducedTemplate>();
        var newLines = new List<KeyValuePair<string, string>>();
        var added = new Dictionary<string, string>(StringComparer.Ordinal);

        // the keys in the ordinal order of their text, and of their text reversed: the lines a frame's fixed start, or end, can begin
        var byStart = order.OrderBy(k => k, StringComparer.Ordinal).ToArray();
        var byEnd = order.Select(k => (Reversed: Reverse(k), Key: k)).OrderBy(p => p.Reversed, StringComparer.Ordinal).ToArray();

        foreach (var (frame, instances) in candidates)
        {
            var votes = new Dictionary<string, List<(string Key, string Filler)>>(StringComparer.Ordinal);
            int gave = 0;
            foreach (var (key, filler) in instances)
            {
                if (taken.Contains(key)) continue;
                string? translated = TranslatedFrame(value[key], value[filler]);
                if (translated is null) continue;
                gave++;
                if (!votes.TryGetValue(translated, out var v)) votes[translated] = v = new List<(string, string)>();
                v.Add((key, filler));
            }
            if (votes.Count == 0) { report.Add($"REFUSED  {frame}: no line writes the translation of what fills it, once and as written"); continue; }
            var best = votes.OrderByDescending(v => v.Value.Count).ThenBy(v => v.Key, StringComparer.Ordinal).First();
            if (best.Value.Count < 2 || best.Value.Count * 2 <= gave)
            {
                report.Add($"REFUSED  {frame}: the lines do not agree on its translation ({best.Value.Count} of {gave} give « {best.Key} »)");
                continue;
            }

            var covered = new List<string>();
            var filled = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (key, filler) in best.Value) { covered.Add(key); filled[key] = filler; taken.Add(key); }
            var disagree = instances.Select(i => i.Key).Where(k => !filled.ContainsKey(k) && !taken.Contains(k)).Distinct(StringComparer.Ordinal).ToList();

            // 4. the lines that fit the frame with a text no line holds: its translation read in the sentence's, by the template's
            int at = frame.IndexOf(Slot, StringComparison.Ordinal);
            string start = frame.Substring(0, at), end = frame.Substring(at + Slot.Length);
            int tAt = best.Key.IndexOf(Slot, StringComparison.Ordinal);
            string tStart = best.Key.Substring(0, tAt), tEnd = best.Key.Substring(tAt + Slot.Length);
            // read only through a translated frame that has words of its own: one that is the slot alone (« d: [!T*0] » → « [!T*0] ») would hand over
            // the whole sentence's translation, whatever it kept of the frame
            foreach (string key in TextChars.HasLetter(tStart + tEnd) ? Fitting(start, end, byStart, byEnd) : Enumerable.Empty<string>())
            {
                if (taken.Contains(key) || key.Length <= start.Length + end.Length) continue;
                string text = key.Substring(start.Length, key.Length - start.Length - end.Length);
                if (value.ContainsKey(text) || !OneText(key, start.Length, start.Length + text.Length)) continue;
                string sentence = value[key];
                if (sentence.Length <= tStart.Length + tEnd.Length || !sentence.StartsWith(tStart, StringComparison.Ordinal) || !sentence.EndsWith(tEnd, StringComparison.Ordinal)) continue;
                string translation = sentence.Substring(tStart.Length, sentence.Length - tStart.Length - tEnd.Length);
                if (!Unpadded(translation) || translation.IndexOf('\n') >= 0 || !TextChars.HasLetter(translation)) continue;
                if (added.TryGetValue(text, out var already))
                {
                    if (already != translation) { report.Add($"CONFLICT {key}: « {text} » reads « {translation} » here and « {already} » in an earlier sentence — the line stays"); continue; }
                }
                else { added[text] = translation; newLines.Add(new KeyValuePair<string, string>(text, translation)); }
                covered.Add(key);
                filled[key] = text;
                taken.Add(key);
            }

            var inFileOrder = order.Where(filled.ContainsKey).ToList();
            templates.Add(new DeducedTemplate(frame, best.Key, inFileOrder, disagree, filled));
            report.Add($"ACCEPTED {frame} → {best.Key}  ({best.Value.Count} of {gave} lines agree, {inFileOrder.Count} covered, {disagree.Count} disagree)");
        }
        return new TemplateDeductionResult(templates, newLines, report);
    }

    /// <summary>The sentence's translation with the text's translation — found once, written exactly as the text's line writes it — replaced by the slot; null otherwise.</summary>
    private static string? TranslatedFrame(string sentence, string filler)
    {
        var places = LinkFinding.WrittenIn(sentence, new[] { new LinkFinding.LinkWriting { Words = filler } }, null);
        if (places.Count != 1 || places[0].Case is not null) return null;
        return sentence.Substring(0, places[0].Start) + Slot + sentence.Substring(places[0].End);
    }

    /// <summary>The varying text is one text of the line: begins and ends at word edges, no white space at its ends, no line break, no slot of its own, a letter.</summary>
    private static bool OneText(string key, int from, int to)
    {
        string text = key.Substring(from, to - from);
        return Unpadded(text) && text.IndexOf('\n') < 0 && !text.Contains("[!", StringComparison.Ordinal) && TextChars.HasLetter(text)
               && WordGlue.EdgeBefore(key, from) && WordGlue.EdgeAfter(key, to);
    }

    /// <summary>No white space at either end (the socle's white space, never the runtime's).</summary>
    private static bool Unpadded(string text) => text.Length > 0 && !KeyChars.IsSpace(text[0]) && !KeyChars.IsSpace(text[text.Length - 1]);

    /// <summary>The keys that begin with <paramref name="start"/> and end with <paramref name="end"/>, read from the sorted array of the longer of the two.</summary>
    private static IEnumerable<string> Fitting(string start, string end, string[] byStart, (string Reversed, string Key)[] byEnd)
    {
        if (start.Length >= end.Length)
        {
            for (int i = LowerBound(byStart, start, s => s); i < byStart.Length && byStart[i].StartsWith(start, StringComparison.Ordinal); i++)
                if (byStart[i].EndsWith(end, StringComparison.Ordinal)) yield return byStart[i];
        }
        else
        {
            string reversed = Reverse(end);
            for (int i = LowerBound(byEnd, reversed, p => p.Reversed); i < byEnd.Length && byEnd[i].Reversed.StartsWith(reversed, StringComparison.Ordinal); i++)
                if (byEnd[i].Key.StartsWith(start, StringComparison.Ordinal)) yield return byEnd[i].Key;
        }
    }

    private static int LowerBound<T>(T[] sorted, string probe, Func<T, string> of)
    {
        int lo = 0, hi = sorted.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (string.CompareOrdinal(of(sorted[mid]), probe) < 0) lo = mid + 1; else hi = mid;
        }
        return lo;
    }

    /// <summary>The text in reverse UTF-16 order: only ever compared with another reversed text, never shown.</summary>
    private static string Reverse(string s)
    {
        var chars = s.ToCharArray();
        Array.Reverse(chars);
        return new string(chars);
    }
}
