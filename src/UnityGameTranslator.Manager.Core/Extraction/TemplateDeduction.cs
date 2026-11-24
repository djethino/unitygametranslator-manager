using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>A template deduced from the lines of a file.</summary>
/// <param name="Key">The key, the varying text written as an open slot (<see cref="TemplateDeduction.Slot"/>).</param>
/// <param name="Value">Its translation, deduced from the lines (never asked).</param>
/// <param name="Covered">The lines it reproduces word for word, in the file's order: what the cleanup may take out (a machine's line) or put in « to read » (a person's).</param>
/// <param name="Disagree">The lines of the same frame whose translation says something else: they stay, as they are.</param>
/// <param name="Fillers">Each covered line's varying text, by the line's key.</param>
/// <param name="Validated">Its translation is the one a clear majority of a person's own lines (H, V) give: the template is validated too, and the lines that say otherwise are brought in line (<see cref="Harmonized"/>).</param>
/// <param name="Harmonized">The lines of the same frame that say otherwise, brought in line with a validated template: they leave the file and the template shows them its way (user, 2026-11-24, analyse/smart-optimisation-conception.md §18).</param>
public sealed record DeducedTemplate(string Key, string Value, IReadOnlyList<string> Covered, IReadOnlyList<string> Disagree, IReadOnlyDictionary<string, string> Fillers,
                                     bool Validated = false, IReadOnlyList<string>? Harmonized = null)
{
    public IReadOnlyList<string> HarmonizedLines => Harmonized ?? Array.Empty<string>();
}

/// <summary>What deducing templates from the lines made.</summary>
/// <param name="Templates">The templates, the most lines first.</param>
/// <param name="NewLines">The varying texts no line of the file held, each with the translation read in its own sentence (key, translation), in the order found: lines to add, so that the template reproduces the sentence.</param>
/// <param name="Report">One line each: accepted, refused and why, the conflicts.</param>
/// <param name="ValidatedNewLines">The texts added whose translation was read in a person's own sentence (H, V): validated too.</param>
public sealed record TemplateDeductionResult(IReadOnlyList<DeducedTemplate> Templates, IReadOnlyList<KeyValuePair<string, string>> NewLines, IReadOnlyList<string> Report,
                                             IReadOnlySet<string>? ValidatedNewLines = null)
{
    public bool IsValidatedNewLine(string key) => ValidatedNewLines?.Contains(key) == true;
}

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
        // the lines a person wrote or validated (H with words, V): the reference — their translation of a frame decides before the machine's
        var byHand = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (key, line) in lines)
        {
            if (string.IsNullOrEmpty(line.Value) || line.Tag is "S" or "M" || key.Contains("[!T*", StringComparison.Ordinal) || key.Contains("[!L*", StringComparison.Ordinal)
                || key.Contains("[!g*", StringComparison.Ordinal) || line.Value.Contains("[!g*", StringComparison.Ordinal) || line.Value.Contains("[!T*", StringComparison.Ordinal)
                || value.ContainsKey(key)) continue;
            value[key] = line.Value!;
            order.Add(key);
            if (line.Tag is "H" or "V" && Merge.IsByHand(line.Tag, line.Value!)) byHand.Add(key);
        }
        var report = new List<string>();

        // 1. the frames: a text of the file inside a key (a text with a slot of its own fills none: what it shows is computed)
        // …and a text with no letter (« ! », « ... ») fills nothing: what varies there is punctuation, not a text of the game
        var fillers = TermIndex.OfKeys(order.Where(k => !k.Contains("[!", StringComparison.Ordinal) && k.IndexOf('\n') < 0 && TextChars.HasLetter(k)));
        var frames = new Dictionary<string, List<(string Key, string Filler)>>(StringComparer.Ordinal);
        foreach (string key in order)
            foreach (var place in LinkFinding.TextsWithin(fillers, key))
            {
                // the text as the key writes it, letter for letter: the display looks the hole's text up as written (« Well, hi! » is not filled by « Hi! »)
                if (place.End - place.Start != place.Key.Length || string.CompareOrdinal(key, place.Start, place.Key, 0, place.Key.Length) != 0) continue;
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
        var validatedNew = new HashSet<string>(StringComparer.Ordinal);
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
            // a person's lines first (§18): a translation more than half of the validated lines that give one give, and at least two of them, is the template's
            int hvGave = votes.Sum(v => v.Value.Count(x => byHand.Contains(x.Key)));
            var hvBest = votes.Select(v => (v.Key, Count: v.Value.Count(x => byHand.Contains(x.Key)))).OrderByDescending(v => v.Count).ThenBy(v => v.Key, StringComparer.Ordinal).FirstOrDefault();
            bool validated = hvBest.Count >= 2 && hvBest.Count * 2 > hvGave;
            var best = validated ? votes.First(v => v.Key == hvBest.Key) : votes.OrderByDescending(v => v.Value.Count).ThenBy(v => v.Key, StringComparer.Ordinal).First();
            if (!validated && (best.Value.Count < 2 || best.Value.Count * 2 <= gave))
            {
                report.Add($"REFUSED  {frame}: the lines do not agree on its translation ({best.Value.Count} of {gave} give « {best.Key} »)");
                continue;
            }

            var covered = new List<string>();
            var filled = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (key, filler) in best.Value) { covered.Add(key); filled[key] = filler; taken.Add(key); }
            var disagree = instances.Select(i => i.Key).Where(k => !filled.ContainsKey(k) && !taken.Contains(k)).Distinct(StringComparer.Ordinal).ToList();
            // (a) brought in line: with a validated template, a line of the frame that says otherwise (a person's included) leaves the file and the template shows it its way
            var harmonized = new List<string>();
            // ONLY a line whose own sentence writes the text that fills it exactly as that text's line does (it gave a vote, for another frame): then only the frame changes, and
            // what the player reads of the text is still the line's own words. A line that wrote the text otherwise would be given another line's words for it — never.
            if (validated)
                foreach (var (frameOf, ballots) in votes)
                    if (frameOf != best.Key)
                        foreach (var (key, filler) in ballots)
                            if (!filled.ContainsKey(key) && !taken.Contains(key) && !harmonized.Contains(key, StringComparer.Ordinal)) { harmonized.Add(key); filled[key] = filler; taken.Add(key); }
            if (validated) disagree.Clear();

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
                else { added[text] = translation; newLines.Add(new KeyValuePair<string, string>(text, translation)); if (byHand.Contains(key)) validatedNew.Add(text); }
                covered.Add(key);
                filled[key] = text;
                taken.Add(key);
            }

            var inFileOrder = order.Where(k => filled.ContainsKey(k) && !harmonized.Contains(k, StringComparer.Ordinal)).ToList();
            templates.Add(new DeducedTemplate(frame, best.Key, inFileOrder, disagree, filled, validated, harmonized));
            report.Add($"ACCEPTED {frame} → {best.Key}  ({best.Value.Count} of {gave} lines agree{(validated ? $", decided by {hvBest.Count} of {hvGave} validated lines" : "")}, {inFileOrder.Count} covered, {harmonized.Count} brought in line, {disagree.Count} disagree)");
        }
        return Settle(lines, value, templates, newLines, report, validatedNew);
    }

    /// <summary>
    /// 5. WHAT THE DISPLAY WOULD SHOW once the covered lines are gone — the promise is « word for word », and each template was judged alone. Three
    /// ways it broke on a real file (analyse/smart-optimisation-conception.md §16): the display takes the MOST SPECIFIC template that fits (« keeper:
    /// [!T*0] » before « [!T*0] #end »), not the one that deduced the line; it looks a hole's text up as a line, a template, one level deep —
    /// so a covered line used as another's text is resolved through its own template, or not at all two levels down; and a line that differs from
    /// a kept one only by case is answered by that line before any template. So each covered line is replayed as the display does it, with the
    /// lines that stay: a line whose replay is not its own translation stays, and the replay runs again until nothing moves (a line that stays can
    /// change another's replay). A text added for lines that all stayed is no longer added. The mod's own display is the judge on a whole file
    /// (Core.Checks `retired`, over the bench's `--optimize-chain --out`); this replay follows its rungs, it does not replace them.
    /// </summary>
    private static TemplateDeductionResult Settle(IReadOnlyList<KeyValuePair<string, TranslationLine>> lines, Dictionary<string, string> value,
                                                  List<DeducedTemplate> templates, List<KeyValuePair<string, string>> newLines, List<string> report, HashSet<string> validatedNew)
    {
        // every template the display will hold, the most specific first and the first written for two as specific (the display's own order): those
        // the file already had, then the deduced ones, written after them. A key of the file with holes of another shape (« Command: [!v*0] failed:
        // [!v*1] », whose number's slot the display lets hold a word) is a template too, whose answer this replay does not
        // compute: where it fits before the one that would answer, the line's replay is unknown and the line stays
        var frames = new List<Frame>();
        for (int i = 0; i < lines.Count; i++)
        {
            var (key, line) = lines[i];
            if (string.IsNullOrEmpty(line.Value) || !Holes.IsMatch(key)) continue;
            bool open = LineMarkers.OpenSlots(key).Count == 1 && Holes.Matches(key).Count == 1 && key.Contains(Slot, StringComparison.Ordinal) && line.Value!.Contains(Slot, StringComparison.Ordinal);
            frames.Add(open ? Frame.Of(key, line.Value!, i) : Frame.Other(key, i));
        }
        for (int i = 0; i < templates.Count; i++) frames.Add(Frame.Of(templates[i].Key, templates[i].Value, lines.Count + i));
        frames.Sort((a, b) => a.Specificity != b.Specificity ? b.Specificity.CompareTo(a.Specificity) : a.Sequence.CompareTo(b.Sequence));

        var covered = templates.ToDictionary(t => t.Key, t => t.Covered.ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);
        var gone = new HashSet<string>(covered.Values.SelectMany(c => c).Concat(templates.SelectMany(t => t.HarmonizedLines)), StringComparer.Ordinal);
        // what each line must show once gone: its own words when the template reproduces it, the template's way when it is brought in line with a validated one
        var broughtBy = new Dictionary<string, DeducedTemplate>(StringComparer.Ordinal);
        foreach (var t in templates) foreach (string key in t.HarmonizedLines) broughtBy[key] = t;
        var added = newLines.ToDictionary(n => n.Key, n => n.Value, StringComparer.Ordinal);
        var stayed = new List<string>();

        for (bool moved = true; moved;)
        {
            moved = false;
            // the lines that stay, and the same keys folded: the display's case rung answers a covered line from a kept one written otherwise
            // (in capitals as the socle writes them, Names.Fold: Unicode's own mapping, never the runtime's — the display's case rung reads the same)
            var folded = new HashSet<string>(value.Keys.Where(k => !gone.Contains(k)).Concat(added.Keys).Select(k => Names.Fold(k)), StringComparer.Ordinal);
            string? Kept(string text) => !gone.Contains(text) && value.TryGetValue(text, out var v) ? v : added.TryGetValue(text, out var a) ? a : null;

            string? Shown(string text, int depth)
            {
                foreach (var f in frames)
                {
                    if (text.Length <= f.Start.Length + f.End.Length || !text.StartsWith(f.Start, StringComparison.Ordinal) || !text.EndsWith(f.End, StringComparison.Ordinal)) continue;
                    if (f.Shape is not null)
                    {
                        // a template of another shape that is still a line of the file and fits: the display tries it first, the replay cannot say what it shows
                        if (!gone.Contains(f.Key) && !string.Equals(f.Key, text, StringComparison.Ordinal) && f.Shape.IsMatch(text)) return null;
                        continue;
                    }
                    // the hole as the display cuts it: at word edges — a number's slot inside it is the hole's own (« Thanks. #[!v*0] »)
                    if (!WordGlue.EdgeBefore(text, f.Start.Length) || !WordGlue.EdgeAfter(text, text.Length - f.End.Length)) continue;
                    string hole = text.Substring(f.Start.Length, text.Length - f.Start.Length - f.End.Length);
                    string? inside = Kept(hole) ?? (depth == 0 ? Shown(hole, 1) : null);
                    if (inside is not null) return f.Value.Replace(Slot, inside, StringComparison.Ordinal);
                }
                return null;
            }

            foreach (string key in gone.ToList())
            {
                bool otherCase = folded.Contains(Names.Fold(key));
                string? shown = otherCase ? null : Shown(key, 0);
                string expected = broughtBy.TryGetValue(key, out var by) && by.Fillers.TryGetValue(key, out var filler) && Kept(filler) is { } fillerSays
                    ? by.Value.Replace(Slot, fillerSays, StringComparison.Ordinal) : value[key];
                if (shown == expected) continue;
                gone.Remove(key);
                stayed.Add(key);
                moved = true;
                report.Add(otherCase ? $"STAYS    {key}: a line that stays differs from it only by case, and answers for it first"
                                     : $"STAYS    {key}: the display would show « {shown ?? "nothing"} », not « {expected} »");
            }

            // a text added only for lines that stayed is not added: nothing would show it
            var used = new HashSet<string>(templates.SelectMany(t => t.Fillers.Where(f => gone.Contains(f.Key)).Select(f => f.Value)), StringComparer.Ordinal);
            foreach (string text in added.Keys.Where(k => !used.Contains(k)).ToList()) { added.Remove(text); moved = true; }
        }

        var settled = templates.Select(t => t with
        {
            Covered = t.Covered.Where(gone.Contains).ToList(),
            Harmonized = t.HarmonizedLines.Where(gone.Contains).ToList(),
            Fillers = t.Fillers.Where(f => gone.Contains(f.Key)).ToDictionary(f => f.Key, f => f.Value, StringComparer.Ordinal),
        }).ToList();
        report.Add($"SETTLED  {stayed.Count} lines stay: the display would not show them word for word without their own line");
        return new TemplateDeductionResult(settled, newLines.Where(n => added.ContainsKey(n.Key)).ToList(), report, validatedNew.Where(added.ContainsKey).ToHashSet(StringComparer.Ordinal));
    }

    /// <summary>A template as the display ranks it: its fixed text around the slot, its translation's, and how specific it is — the key's length less its holes.</summary>
    /// <param name="Shape">For a template of another shape (<see cref="Other"/>): what it matches, its holes each one text or more; null for one with a single open slot.</param>
    private sealed record Frame(string Key, string Start, string End, string Value, int Specificity, int Sequence, System.Text.RegularExpressions.Regex? Shape)
    {
        public static Frame Of(string key, string translation, int sequence)
        {
            int at = key.IndexOf(Slot, StringComparison.Ordinal);
            return new Frame(key, key.Substring(0, at), key.Substring(at + Slot.Length), translation, key.Length - Holes.Matches(key).Sum(m => m.Length), sequence, null);
        }

        public static Frame Other(string key, int sequence)
        {
            var holes = Holes.Matches(key);
            var pattern = new System.Text.StringBuilder("^");
            int from = 0;
            foreach (System.Text.RegularExpressions.Match m in holes) { pattern.Append(System.Text.RegularExpressions.Regex.Escape(key.Substring(from, m.Index - from))).Append("(.+?)"); from = m.Index + m.Length; }
            pattern.Append(System.Text.RegularExpressions.Regex.Escape(key.Substring(from))).Append('$');
            var first = holes[0]; var last = holes[holes.Count - 1];
            return new Frame(key, key.Substring(0, first.Index), key.Substring(last.Index + last.Length), string.Empty, key.Length - holes.Sum(m => m.Length), sequence,
                             new System.Text.RegularExpressions.Regex(pattern.ToString(), System.Text.RegularExpressions.RegexOptions.Singleline | System.Text.RegularExpressions.RegexOptions.CultureInvariant));
        }
    }

    /// <summary>A hole of a template's key, as the display counts it out of its fixed length: a marker of the format 2 (`[!T*0]`, `[!L*list]`) or a number's slot (`[!v*0]`).</summary>
    private static readonly System.Text.RegularExpressions.Regex Holes = new(@"\[![A-Za-z]\*[^\[\]]+\]", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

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
