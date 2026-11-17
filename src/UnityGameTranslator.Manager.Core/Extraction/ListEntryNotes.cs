using System.Text.RegularExpressions;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>What a template's KEY says, read as text: the slot names, the free names, the key filled. Port of the small readers of the prototype's `TemplateInduction`.</summary>
public static class TemplateKeys
{
    private static readonly Regex OnlySlots = new(@"^(?:\[!L\*[^\]]+\])+$", RegexOptions.Compiled);
    private static readonly Regex RepeatedSlot = new(@"\[!L\*[^\]:]+\*(?::[^\]]+)?\]", RegexOptions.Compiled);

    /// <summary>
    /// A FREE NAME: a key of list slots only, one of them repeated (`[!L*familyName][!L*GivenName*]`). Its lists combine so freely that matching a text proves nothing, so it takes no line away
    /// from the file and gives its entries no note as a list; the mod applies it only to a value read from the field its method fills.
    /// </summary>
    public static bool IsFreeName(string key) => OnlySlots.IsMatch(key) && RepeatedSlot.IsMatch(key);

    /// <summary>The slot names of a template's key, left to right (a repeated slot keeps its `*`).</summary>
    public static IEnumerable<string> SlotsOf(string key) => key.Split("[!L*").Skip(1).Select(s => s.Substring(0, s.IndexOf(']')));

    /// <summary>The template's source with each slot filled by its entry.</summary>
    public static string Fill(string template, IReadOnlyDictionary<string, string> entries)
    {
        foreach (var (name, entry) in entries) template = template.Replace($"[!L*{name}]", entry, StringComparison.Ordinal);
        return template;
    }
}

/// <summary>
/// WHAT THE CODE PROVES ABOUT EACH ENTRY of the lists the templates glue into names: the list it is one of (its field, its size, other entries — eight, as a slot's note says it) and the texts
/// the game makes of it (eight as well), the templates holding that list filled with it, any other slot shown as `…`; and what its answer is for. Asked alone, a family name glued before a
/// word came back as the word it is elsewhere; asked with this, it is a name. One paragraph per list holding the entry. The answer is kept under the entry AND this note, never under the bare
/// entry. Port of the prototype's `ColdTranslate.EntryNotes`.
/// </summary>
public static class ListEntryNotes
{
    private static readonly Regex AnySlot = new(@"\[!(?:L|T|v)\*[^\]]*\]", RegexOptions.Compiled);

    /// <param name="templates">The templates, with the names the file keeps (<see cref="TemplateNames.Apart"/>): the key an entry is shown in is the same either way, only a slot's name differs.</param>
    /// <param name="literalLists">The lists the code builds from literals, beside a list as long (<see cref="RecipeReading.LiteralLists"/>).</param>
    /// <returns>The note of each entry, by the entry as the game writes it.</returns>
    public static IReadOnlyDictionary<string, string> Of(IReadOnlyList<RecipeTemplate> templates, IReadOnlyList<LiteralList> literalLists)
    {
        // list (its field) → its entries, and the templates holding it with the slot's name in each
        var entriesOf = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var usedIn = new Dictionary<string, List<(string Key, string Slot)>>(StringComparer.Ordinal);
        // a free name's own lists get no note: its entries are only pieces of it, read as their forms in a name. A list ANOTHER template also holds keeps its note
        foreach (var t in templates.Where(t => !TemplateKeys.IsFreeName(t.Key)))
            foreach (var (slot, list) in t.Lists)
            {
                string field = list.Field;
                var values = list.Values.Where(v => v.Length > 0).Distinct(StringComparer.Ordinal).ToList();
                if (field.Length == 0 || values.Count < 2) continue;   // no field, or one value: a fixed word of its template, not a list
                if (!entriesOf.ContainsKey(field)) entriesOf[field] = values;
                if (!usedIn.TryGetValue(field, out var uses)) usedIn[field] = uses = new List<(string, string)>();
                uses.Add((t.Key, slot));
            }

        var perEntry = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var order = new List<string>();
        List<string> ParagraphsOf(string entry)
        {
            if (!perEntry.TryGetValue(entry, out var paragraphs)) { perEntry[entry] = paragraphs = new List<string>(); order.Add(entry); }
            return paragraphs;
        }

        foreach (var (field, entries) in entriesOf)
            foreach (string entry in entries)
            {
                var others = entries.Where(e => e != entry).ToList();
                int n = Math.Min(8, others.Count);
                var shown = Enumerable.Range(0, n).Select(i => others[i * others.Count / n]);
                var made = usedIn[field].Select(u => AnySlot.Replace(u.Key.Replace($"[!L*{u.Slot}]", entry, StringComparison.Ordinal), "…")).Distinct(StringComparer.Ordinal).ToList();
                // as many texts as entries shown, spread over the list's templates: fifty examples glued into sentences made the model pick a short word that glues well
                int m = Math.Min(8, made.Count);
                made = Enumerable.Range(0, m).Select(i => made[i * made.Count / m]).ToList();
                ParagraphsOf(entry).Add($"This text is one entry of a list of {entries.Count} the game keeps (`{field}`). Other entries: {string.Join(", ", shown)}. "
                                        + $"The game puts it into texts such as: {string.Join(" / ", made)} (… is another part the game fills). Its translation is used both alone and inside those texts.");
            }

        // an entry of a list the code BUILDS from literals, beside a list as long: its rank and the list in order
        foreach (var list in literalLists)
            for (int i = 0; i < list.Values.Count; i++)
            {
                string rank = $"This text is entry {i + 1} of {list.Values.Count} of a list the game's code builds, in this order: {string.Join(", ", list.Values)}.";
                var paragraphs = ParagraphsOf(list.Values[i]);
                if (!paragraphs.Contains(rank)) paragraphs.Add(rank);
            }

        return order.ToDictionary(entry => entry, entry => string.Join("\n", perEntry[entry]), StringComparer.Ordinal);
    }
}
