namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// ONE NAME, ONE LIST. A game keeps many fields called the same (`name` of the weapons, of the talents, of the places): the recipes name a list by its field's short name, so several
/// fields can claim one name. The file's `_lists` holds ONE list per name, so the first template to read a name keeps it, and a template that reads it from ANOTHER field takes that field's
/// full name instead, in its key too (`[!L*name]` becomes `[!L*ItemData.name]`): skipped, its names would stay untranslated. Port of the prototype's rename in `TemplateInduction.Run`
/// (`RENAMED … the name is another field's list`): the same order (templates with an open slot after the others), the same full name (`:` and `=` made `.`).
/// </summary>
public static class TemplateNames
{
    /// <param name="Templates">The templates in their own order, a renamed one a copy; the ones given are never changed.</param>
    /// <param name="RenamedAt">One line for each rename: the template (its place in the list given) and what was renamed, to what.</param>
    public sealed record Named(IReadOnlyList<RecipeTemplate> Templates, IReadOnlyList<(int Template, string Said)> RenamedAt)
    {
        /// <summary>One line for each rename: what was renamed, to what, in which template.</summary>
        public IReadOnlyList<string> Said => RenamedAt.Select(r => r.Said).ToList();
    }

    public static Named Apart(IReadOnlyList<RecipeTemplate> templates)
    {
        // copies: a rename changes a key, and what names a template by its key (an open slot's `OpenFrom`) follows it
        var result = templates.Select(t => new RecipeTemplate
        {
            Key = t.Key, Method = t.Method, Lists = new Dictionary<string, TemplateList>(t.Lists, StringComparer.Ordinal), OpenType = t.OpenType,
            OpenFrom = t.OpenFrom is null ? null : new List<string>(t.OpenFrom), Line = t.Line, Fields = new List<string>(t.Fields),
        }).ToList();
        var said = new List<(int, string)>();
        var claimed = new Dictionary<string, string>(StringComparer.Ordinal);   // a name: the field that holds it

        // the templates over lists first, those with an open slot after them (the order the names are given in)
        foreach (int ti in Enumerable.Range(0, result.Count).OrderBy(k => result[k].OpenType != null ? 1 : 0))
        {
            var t = result[ti];
            foreach (var clash in t.Lists.Where(p => claimed.TryGetValue(p.Key, out var field) && field != p.Value.Field).Select(p => p.Key).ToList())
            {
                var list = t.Lists[clash];
                string full = list.Field.Replace(':', '.').Replace('=', '.');
                string before = t.Key;
                t.Lists.Remove(clash);
                t.Lists[full] = list;
                t.Key = t.Key.Replace($"[!L*{clash}]", $"[!L*{full}]", StringComparison.Ordinal).Replace($"[!L*{clash}*]", $"[!L*{full}*]", StringComparison.Ordinal);
                foreach (var other in result.Where(o => o.OpenFrom is not null))
                    other.OpenFrom = other.OpenFrom!.Select(k => k == before ? t.Key : k).ToList();
                said.Add((ti, $"RENAMED {clash} → {full} in {t.Key}: the name is another field's list"));
            }

            foreach (var (name, list) in t.Lists) claimed.TryAdd(name, list.Field);
        }

        return new Named(result, said);
    }
}
