using System.Text;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// The recipes' files in the shape the prototype wrote them (`recipes.json`, `templates.json`, `literal-lists.json`): indented by
/// two spaces, a property per line, `[]` and `{}` when empty, `null` written. One shape for every reader of them, and the proof
/// compares them to the prototype's by their text.
/// </summary>
public static class RecipeJson
{
    public static string Strings(IEnumerable<string> values) { var sb = new StringBuilder(); Array(sb, values.ToList(), 0); return sb.ToString(); }

    /// <summary>An object of arrays of strings, in the order given: `{ "unit": [ "key", … ] }`.</summary>
    public static string Map(IEnumerable<KeyValuePair<string, List<string>>> entries)
    {
        var list = entries.ToList();
        if (list.Count == 0) return "{}";
        var sb = new StringBuilder("{\n");
        for (int i = 0; i < list.Count; i++)
        {
            sb.Append(Indent(1)).Append(Q(list[i].Key)).Append(": "); Array(sb, list[i].Value, 1);
            sb.Append(i + 1 < list.Count ? ",\n" : "\n");
        }
        return sb.Append('}').ToString();
    }

    public static string Templates(IEnumerable<RecipeTemplate> templates)
    {
        var sb = new StringBuilder();
        Objects(sb, templates.ToList(), 0, (t, depth) =>
        {
            Member(sb, depth, "Key", Q(t.Key));
            Member(sb, depth, "Method", Q(t.Method));
            sb.Append(Indent(depth)).Append("\"Lists\": ");
            if (t.Lists.Count == 0) sb.Append("{}");
            else
            {
                sb.Append("{\n");
                int n = 0;
                foreach (var (name, list) in t.Lists)
                {
                    sb.Append(Indent(depth + 1)).Append(Q(name)).Append(": {\n");
                    Member(sb, depth + 2, "Field", Q(list.Field));
                    Member(sb, depth + 2, "Row", Q(list.Row));
                    sb.Append(Indent(depth + 2)).Append("\"Values\": "); Array(sb, list.Values, depth + 2); sb.Append('\n');
                    sb.Append(Indent(depth + 1)).Append('}').Append(++n < t.Lists.Count ? ",\n" : "\n");
                }
                sb.Append(Indent(depth)).Append('}');
            }
            sb.Append(",\n");
            Member(sb, depth, "OpenType", t.OpenType == null ? "null" : Q(t.OpenType));
            sb.Append(Indent(depth)).Append("\"OpenFrom\": ");
            if (t.OpenFrom == null) sb.Append("null"); else Array(sb, t.OpenFrom, depth);
            sb.Append(",\n");
            Member(sb, depth, "Line", t.Line ? "true" : "false");
            sb.Append(Indent(depth)).Append("\"Fields\": "); Array(sb, t.Fields, depth); sb.Append('\n');
        });
        return sb.ToString();
    }

    public static string LiteralLists(IEnumerable<LiteralList> lists)
    {
        var sb = new StringBuilder();
        Objects(sb, lists.ToList(), 0, (l, depth) =>
        {
            Member(sb, depth, "Method", Q(l.Method));
            Member(sb, depth, "Object", Q(l.Object));
            sb.Append(Indent(depth)).Append("\"Values\": "); Array(sb, l.Values, depth); sb.Append(",\n");
            sb.Append(Indent(depth)).Append("\"Parallel\": ");
            if (l.Parallel == null) sb.Append("null"); else Array(sb, l.Parallel, depth);
            sb.Append('\n');
        });
        return sb.ToString();
    }

    private static string Q(string s) => JsonText.Quote(s);
    private static string Indent(int depth) => new(' ', depth * 2);

    /// <summary>A member written on its own line, followed by the next one.</summary>
    private static void Member(StringBuilder sb, int depth, string name, string value) => sb.Append(Indent(depth)).Append(Q(name)).Append(": ").Append(value).Append(",\n");

    private static void Array(StringBuilder sb, List<string> values, int depth)
    {
        if (values.Count == 0) { sb.Append("[]"); return; }
        sb.Append("[\n");
        for (int i = 0; i < values.Count; i++) sb.Append(Indent(depth + 1)).Append(Q(values[i])).Append(i + 1 < values.Count ? ",\n" : "\n");
        sb.Append(Indent(depth)).Append(']');
    }

    /// <summary>The objects of an array: each writes its own members, one per line, the last without a comma.</summary>
    private static void Objects<T>(StringBuilder sb, List<T> items, int depth, Action<T, int> members)
    {
        if (items.Count == 0) { sb.Append("[]"); return; }
        sb.Append("[\n");
        for (int i = 0; i < items.Count; i++)
        {
            sb.Append(Indent(depth + 1)).Append("{\n");
            members(items[i], depth + 2);
            sb.Append(Indent(depth + 1)).Append('}').Append(i + 1 < items.Count ? ",\n" : "\n");
        }
        sb.Append(Indent(depth)).Append(']');
    }
}
