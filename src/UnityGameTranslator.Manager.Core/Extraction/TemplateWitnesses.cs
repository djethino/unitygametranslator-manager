using System.Text;
using System.Text.RegularExpressions;
using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>What one whole name shows: its slots in order, the text between them, each entry as written in it.</summary>
public sealed class NameWitness
{
    /// <summary>The name as the game writes it (the template filled with entries).</summary>
    public string Source { get; set; } = "";

    /// <summary>Slot → the source entry.</summary>
    public Dictionary<string, string> Entries { get; set; } = new(StringComparer.Ordinal);

    /// <summary>The slots, left to right.</summary>
    public List<string> Order { get; init; } = new();

    /// <summary>`Order.Count + 1` literals: before the first slot, between, after the last.</summary>
    public List<string> Between { get; init; } = new();

    /// <summary>Slot → the entry as the whole name writes it.</summary>
    public Dictionary<string, string> Shown { get; init; } = new(StringComparer.Ordinal);

    /// <summary>The whole name, as the model wrote it.</summary>
    public string Whole { get; init; } = "";
}

/// <summary>
/// A list as the file keeps it once the templates are induced: its entries, where the code reads them, and what the names show of them. `Forms` and `Agree` are the shape the induction works in
/// (a form's id → entry → text; a template's id → entry → class); the file's own shape (<see cref="TemplateFileForm"/>) is made from them.
/// </summary>
public sealed class InducedList
{
    public string Field { get; init; } = "";
    public string Row { get; init; } = "";
    public List<string> Values { get; init; } = new();

    /// <summary>A form's id (`t4`, `t4.c1`, `name`) → the entry → the text of the entry in that form.</summary>
    public Dictionary<string, Dictionary<string, string>> Forms { get; } = new(StringComparer.Ordinal);

    /// <summary>A template's id (`t4`) → the entry (a noun) → its class (`c0`).</summary>
    public Dictionary<string, Dictionary<string, string>> Agree { get; } = new(StringComparer.Ordinal);

    /// <summary>How repeated entries join (a repeated name): the text between two, and `lower` / `upper` when the next one's first letter changes case.</summary>
    public string? JoinBetween { get; set; }

    public string? JoinNext { get; set; }

    public Dictionary<string, string> FormsOf(string id)
    {
        if (!Forms.TryGetValue(id, out var forms)) Forms[id] = forms = new Dictionary<string, string>(StringComparer.Ordinal);
        return forms;
    }

    public Dictionary<string, string> AgreeOf(string id)
    {
        if (!Agree.TryGetValue(id, out var agree)) Agree[id] = agree = new Dictionary<string, string>(StringComparer.Ordinal);
        return agree;
    }
}

/// <summary>
/// WHAT A WHOLE NAME SHOWS of the pieces it is made of, and how a written template is read back: the pure part of the templates' induction. Port of the prototype's `TemplateInduction`
/// (witnesses, majorities, forms, accord, composing, matching). Nothing of a language is written here: where each piece falls is read from the name, never from a grammar.
/// </summary>
public static class TemplateWitnesses
{
    private static bool IsLetter(char c) => UnicodeCategories.Of(c)[0] == 'L' && !char.IsSurrogate(c);

    /// <summary>A letter or a mark written on one: part of a word.</summary>
    private static bool InWord(char c) => !char.IsSurrogate(c) && UnicodeCategories.Of(c)[0] is 'L' or 'M';

    internal static bool HasLetter(string s) => s.Any(IsLetter);

    /// <summary>What a piece of a name is said to be when it is given as the game writes it, not translated: the model writes its translation as the name needs it.</summary>
    public const string FixedWord = "a word of the game itself: translate it as the name needs";

    private static readonly Regex WrittenSlot = new(@"\[!L\*([^\]:]+)(?::([^\]=]+)(?:=([^\]]+))?)?\]", RegexOptions.Compiled);

    /// <summary>The value more than half of <paramref name="values"/> hold; null when none does.</summary>
    public static string? Majority(IEnumerable<string> values)
    {
        var all = values.ToList();
        var top = all.GroupBy(v => v).OrderByDescending(g => g.Count()).FirstOrDefault();
        return top != null && top.Count() * 2 > all.Count ? top.Key : null;
    }

    public static string MostCommon(IEnumerable<string> values) => values.GroupBy(v => v).OrderByDescending(g => g.Count()).First().Key;

    /// <summary>The first letter's case of a text: 0 small, 1 none, 2 capital.</summary>
    public static int FirstCase(string? s)
    {
        if (string.IsNullOrEmpty(s) || char.IsSurrogate(s[0])) return 1;
        string category = UnicodeCategories.Of(s[0]);
        return category == "Lu" ? 2 : category == "Ll" ? 0 : 1;
    }

    private static string WithFirst(string s, bool upper) => (upper ? Casing.UpperFirst(s) : Casing.LowerFirst(s))!;

    /// <summary>
    /// What a whole translation shows: each piece's translation found in it (letter case aside), longest first, never overlapping, as whole words; null when one is missing — another word, or an
    /// inflected form.
    /// </summary>
    /// <param name="constants">The slots of ONE entry (a fixed word): one of them may vanish from the name — its form then empty.</param>
    public static NameWitness? Induce(string whole, Dictionary<string, string> parts, ISet<string>? constants = null) => Verbatim(whole, parts) ?? Governed(whole, parts, constants);

    /// <summary>
    /// A whole name where every piece but ONE is written as its line, and the rest of the name is that one piece made to fit — declined, or joined with its small word. The rest is the piece's FORM,
    /// as the name shows it, its spaces included. Only when that rest is ONE run (one side of the pieces kept), and holds a letter.
    /// </summary>
    private static NameWitness? Governed(string whole, Dictionary<string, string> parts, ISet<string>? constants)
    {
        foreach (var governed in parts.Keys)
        {
            var kept = parts.Where(p => p.Key != governed).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
            var w = Verbatim(whole, kept);
            if (w == null) continue;
            // a fixed word the name does without: the name is the other pieces and their joins alone, the word's form empty
            if (constants != null && constants.Contains(governed) && w.Between.All(b => !HasLetter(b)))
            {
                w.Order.Add(governed);
                w.Between.Add("");
                w.Shown[governed] = "";
                return w;
            }
            // the rest: before the first piece kept, or after the last — never on both sides, never between
            int inner = w.Between.Skip(1).Take(w.Between.Count - 2).Count(b => !Spaces.IsBlank(b));
            string head = w.Between[0], tail = w.Between[^1];
            bool atStart = !Spaces.IsBlank(head), atEnd = !Spaces.IsBlank(tail);
            if (inner > 0 || atStart == atEnd) continue;
            string rest = atStart ? head : tail;
            if (!HasLetter(rest)) continue;
            // the spaces at the rest's edge are the JOIN, not the piece: kept as the literal between
            string piece = rest.Trim(' ');
            string lead = rest.Substring(0, rest.Length - rest.TrimStart(' ').Length), trail = rest.Substring(rest.TrimEnd(' ').Length);
            if (atStart) { w.Order.Insert(0, governed); w.Between[0] = trail; w.Between.Insert(0, lead); }
            else { w.Order.Add(governed); w.Between[^1] = lead; w.Between.Add(trail); }
            w.Shown[governed] = piece;
            return w;
        }
        return null;
    }

    private static NameWitness? Verbatim(string whole, Dictionary<string, string> parts)
    {
        var taken = new bool[whole.Length];
        // letter case aside: the same text in small letters, as long as the original, so a place in one is a place in the other
        string lowered = Casing.Lower(whole)!;
        var at = new List<(int Start, int Length, string Name)>();
        foreach (var (name, part) in parts.OrderByDescending(p => p.Value.Length))
        {
            int start = -1;
            // whole words only: a piece inside a longer word is the entry AGREED, not the entry — for a script that writes spaces; one that does not has no letter boundary to ask
            for (int from = 0; part.Length > 0 && (from = lowered.IndexOf(Casing.Lower(part)!, from, StringComparison.Ordinal)) >= 0; from++)
                if (!Enumerable.Range(from, part.Length).Any(i => taken[i]) && Bounded(whole, from, part.Length)) { start = from; break; }
            if (start < 0) return null;
            for (int i = start; i < start + part.Length; i++) taken[i] = true;
            at.Add((start, part.Length, name));
        }
        var between = new List<string>();
        var order = new List<string>();
        var shown = new Dictionary<string, string>(StringComparer.Ordinal);
        int pos = 0;
        foreach (var (start, length, name) in at.OrderBy(a => a.Start))
        {
            between.Add(whole.Substring(pos, start - pos));
            order.Add(name);
            shown[name] = whole.Substring(start, length);
            pos = start + length;
        }
        between.Add(whole.Substring(pos));
        return new NameWitness { Whole = whole, Order = order, Between = between, Shown = shown };
    }

    /// <summary>The span is not glued to a letter on either side — when the text writes spaces at all (a text with no space is a script that does not separate its words: every span is bounded).</summary>
    private static bool Bounded(string s, int start, int length)
    {
        if (s.IndexOf(' ') < 0) return true;
        bool before = start == 0 || !InWord(s[start - 1]);
        bool after = start + length >= s.Length || !InWord(s[start + length]);
        return before && after;
    }

    /// <summary>
    /// The slot a changing literal depends on: the one beside it (after, then before) whose entry brings the same literal in most of its names — and that is SEEN doing so (an entry in two names or
    /// more: an entry met once always "brings the same word", which proves nothing). Null when none.
    /// </summary>
    public static (string Slot, bool After)? Governor(List<NameWitness> group, List<string> order, int i)
    {
        (string, bool)? best = null;
        int bestRepeats = -1;
        foreach (var (slot, after) in new[] { (i < order.Count ? order[i] : null, true), (i > 0 ? order[i - 1] : null, false) })
        {
            if (slot == null) continue;
            var byEntry = group.GroupBy(w => w.Entries[slot]).ToList();
            if (byEntry.Any(g => Majority(g.Select(w => w.Between[i])) == null)) continue;   // the same entry, no word of its own
            int repeats = group.Count - byEntry.Count;
            if (repeats > 0 && repeats > bestRepeats) { best = (slot, after); bestRepeats = repeats; }
        }
        return best;
    }

    /// <summary>
    /// The form slot <paramref name="slot"/> takes in template <paramref name="ti"/>, written into its list's forms (`t{ti}`), or null when every name shows the entry as its line and no literal is its
    /// own. The value: the literal before it (when it is the slot's), the entry as shown, the literal after it (likewise) — taken from a witness for the entries that have one; for the others, the
    /// commonest literal and the commonest letter case.
    /// </summary>
    public static string? SlotForm(RecipeTemplate t, int ti, string slot, List<NameWitness> group, int i, bool before, bool after, Func<string, string?> translated,
                                   IReadOnlyDictionary<string, InducedList> lists, List<string> why, List<string> noise)
    {
        bool cased = group.Any(w => w.Shown[slot] != translated(w.Entries[slot]));
        if (!before && !after && !cased) return null;
        string form = $"t{ti}";
        var byValue = lists[slot].FormsOf(form);
        byValue.Clear();
        string pre = before ? MostCommon(group.Select(w => w.Between[i])) : "";
        string post = after ? MostCommon(group.Select(w => w.Between[i + 1])) : "";
        // the commonest letter case of the slot's first letter in the names: small, capital, or as the line writes it
        int lower = group.Count(w => FirstCase(w.Shown[slot]) < FirstCase(translated(w.Entries[slot])));
        int upper = group.Count(w => FirstCase(w.Shown[slot]) > FirstCase(translated(w.Entries[slot])));
        foreach (string v in t.Lists[slot].Values.Where(v => v.Length > 0).Distinct())
        {
            var seen = group.Where(x => x.Entries[slot] == v)
                .Select(x => (before ? x.Between[i] : "") + x.Shown[slot] + (after ? x.Between[i + 1] : "")).ToList();
            if (seen.Count > 0)
            {
                string? most = Majority(seen);
                if (most == null)
                {
                    // not always noise: a form that depends on the OTHER piece (an adjective agreeing with the noun) changes with it, rightly. Said, and the commonest kept
                    why.Add($"{slot} « {v} »: no majority among « {string.Join(" / ", seen.Distinct())} »");
                    most = MostCommon(seen);
                }
                else if (seen.Distinct().Count() > 1) noise.Add($"{slot} « {v} »: « {most} » outvoted « {string.Join(" / ", seen.Where(s => s != most).Distinct())} »");
                byValue[v] = most;
                continue;
            }
            if (translated(v) is not { Length: > 0 } tr) continue;
            string shown = lower > upper && lower * 2 > group.Count ? WithFirst(tr, false)
                : upper > lower && upper * 2 > group.Count ? WithFirst(tr, true) : tr;
            byValue[v] = pre + shown + post;
        }
        return form;
    }

    /// <summary>
    /// A written template composed with entries, as the mod's Fill does: `[!L*a]` the entry's line, `[!L*a:f]` its form f, `[!L*a:f=b]` its form for the class of b's entry. Null when an entry has no
    /// translation.
    /// </summary>
    public static string? Composed(string written, IReadOnlyDictionary<string, string> entries, Func<string, string?> translated, IReadOnlyDictionary<string, InducedList> lists)
    {
        string? failed = null;
        string result = WrittenSlot.Replace(written, m =>
        {
            string slot = m.Groups[1].Value;
            if (!entries.TryGetValue(slot, out var entry)) { failed = slot; return m.Value; }
            lists.TryGetValue(slot, out var list);
            if (m.Groups[2].Success)
            {
                string form = m.Groups[2].Value;
                if (m.Groups[3].Success && entries.TryGetValue(m.Groups[3].Value, out var other)
                    && lists.TryGetValue(m.Groups[3].Value, out var otherList) && otherList.Agree.TryGetValue(form, out var classes) && classes.TryGetValue(other, out var cls)
                    && list is not null && list.Forms.TryGetValue(form + "." + cls, out var byClass) && byClass.TryGetValue(entry, out var agreed))
                    return agreed;
                if (list is not null && list.Forms.TryGetValue(form, out var forms) && forms.TryGetValue(entry, out var formed)) return formed;
            }
            string? plain = translated(entry);
            if (plain == null) failed = slot;
            return plain ?? "";
        });
        return failed == null ? result : null;
    }

    /// <summary>What we know of a glued name before any play: the game, that its code builds it (the method), and each piece's list — its name in the code and EVERY entry of it, which tells what the piece is by example.</summary>
    public static string Described(string game, RecipeTemplate t) =>
        $"The video game \"{game}\" builds this name in its code ({t.Method}) by joining pieces taken from lists:\n"
        + string.Join("\n", TemplateKeys.SlotsOf(t.Key).Distinct().Select(n => $"- list \"{n}\": {string.Join(", ", t.Lists[n].Values.Where(v => v.Length > 0).Distinct())}"));

    /// <summary>
    /// The question that writes one glued name: the name WRITTEN from pieces already translated, each with its list, the game's own text and <see cref="Described"/> beside them; no translation asked, so
    /// the source's order is not copied.
    /// </summary>
    public static (string System, string User) Question(string language, string described, string source, IEnumerable<(string Piece, string List)> pieces, string what = "item names") => (
        $"You write {what} for a video game in {language}.\n{described}",
        $"The game shows this name as \"{source}\". Write its {language} name made of these pieces, in the natural {language} order, with the right small words and agreement between them:\n"
        + string.Join("\n", pieces.Select(p => $"- \"{p.Piece}\" ({p.List})"))
        + "\nReply with the name only.");

    /// <summary>What a template's key matches WHOLE, over the file's lists (`[!L*a]` an entry, `[!L*a*]` one or more); null for a key with an open slot or a list the file does not hold.</summary>
    public static Regex? Matcher(string key, IReadOnlyDictionary<string, InducedList> lists)
    {
        if (key.Contains("[!T*", StringComparison.Ordinal)) return null;
        var parts = Regex.Split(key, @"\[!L\*([^\]]+)\]");
        var rx = new StringBuilder("^");
        for (int i = 0; i < parts.Length; i++)
        {
            if (i % 2 == 0) { rx.Append(Regex.Escape(parts[i])); continue; }
            string name = parts[i].TrimEnd('*');
            if (!lists.TryGetValue(name, out var list)) return null;
            var entries = list.Values.Where(v => v.Length > 0).Distinct().OrderByDescending(v => v.Length).Select(Regex.Escape).ToList();
            if (entries.Count == 0) return null;
            rx.Append("(?:" + string.Join("|", entries) + ")" + (parts[i].EndsWith('*') ? "+" : ""));
        }
        return new Regex(rx.Append('$').ToString());
    }
}
