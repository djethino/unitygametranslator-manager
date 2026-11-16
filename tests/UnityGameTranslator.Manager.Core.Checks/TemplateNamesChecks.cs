using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>One name, one list in the file: a template that reads a name another field already holds takes its field's full name (the prototype's rename), and the file can then be assembled.</summary>
internal static class TemplateNamesChecks
{
    private static RecipeTemplate Template(string key, params (string Name, string Field, string[] Values)[] lists)
    {
        var t = new RecipeTemplate { Key = key, Method = "m" };
        foreach (var (name, field, values) in lists) t.Lists[name] = new TemplateList { Field = field, Row = "r", Values = values.ToList() };
        return t;
    }

    public static void OneNameOneList()
    {
        Program.Section("Templates: one name, one list");

        var weapons = Template("[!L*name]X", ("name", "ItemData.name", new[] { "Sword", "Axe" }));
        var talents = Template("[!L*name]Y[!L*name*]", ("name", "TalentData.name", new[] { "Calm", "Rage" }));
        var places = Template("Z[!L*name]", ("name", "Area:name=1", new[] { "Hill" }));
        var same = Template("[!L*name] again", ("name", "ItemData.name", new[] { "Sword", "Axe" }));
        var named = TemplateNames.Apart(new[] { weapons, talents, places, same });

        Program.Check(named.Templates[0].Key == "[!L*name]X" && named.Templates[0].Lists.ContainsKey("name"), "the first template to read a name keeps it", named.Templates[0].Key);
        Program.Check(named.Templates[1].Key == "[!L*TalentData.name]Y[!L*TalentData.name*]" && named.Templates[1].Lists.Keys.SequenceEqual(new[] { "TalentData.name" }) && named.Templates[1].Lists["TalentData.name"].Values.SequenceEqual(new[] { "Calm", "Rage" }),
            "another field's name becomes the field's full name, in the key too (a repeated slot as well)", named.Templates[1].Key);
        Program.Check(named.Templates[2].Key == "Z[!L*Area.name.1]" && named.Templates[3].Key == "[!L*name] again",
            "`:` and `=` of a field's name are written `.`; the same field again keeps the name", named.Templates[2].Key + " | " + named.Templates[3].Key);
        Program.Check(named.Said.Count == 2 && named.Said[0].StartsWith("RENAMED name → TalentData.name in ", StringComparison.Ordinal), "each rename is said", string.Join(" | ", named.Said));
        Program.Check(talents.Key == "[!L*name]Y[!L*name*]" && talents.Lists.ContainsKey("name"), "what was given is never changed", talents.Key);

        // the templates over lists give their names first: one with an open slot, listed before them, does not take a name from them
        var open = Template("[!L*name] [!T*0]", ("name", "Other.name", new[] { "Q" }));
        open.OpenType = "Item";
        var plain = Template("[!L*name]!", ("name", "ItemData.name", new[] { "Sword" }));
        var open2 = Template("[!T*0]", ("m", "Other.m", new[] { "Q" }));
        open2.OpenType = "Item";
        open2.OpenFrom = new List<string> { open.Key };
        var ordered = TemplateNames.Apart(new[] { open, plain, open2 });
        Program.Check(ordered.Templates[1].Key == "[!L*name]!" && ordered.Templates[0].Key == "[!L*Other.name] [!T*0]", "a template with an open slot is named after the others", ordered.Templates[0].Key);
        Program.Check(ordered.Templates[2].OpenFrom!.SequenceEqual(new[] { "[!L*Other.name] [!T*0]" }), "a template that names another by its key follows the rename", string.Join(",", ordered.Templates[2].OpenFrom!));

        // the file can be assembled from them: before, two sets of entries under one name stopped the chain at its end
        Program.Check(Throws(() => ColdFileChecks.Assemble(new[] { weapons, talents })), "…two templates reading one name from two fields cannot be assembled as they are", "");
        Program.Check(!Throws(() => ColdFileChecks.Assemble(named.Templates)), "…and can once the name is one field's", "");
    }

    private static bool Throws(Action act)
    {
        try { act(); return false; }
        catch (InvalidOperationException) { return true; }
    }
}
