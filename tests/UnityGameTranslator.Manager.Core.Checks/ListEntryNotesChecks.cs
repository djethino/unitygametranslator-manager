using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>What the code proves about each entry of the lists glued into names, said when the entry is asked. Every text here is invented.</summary>
internal static class ListEntryNotesChecks
{
    private static RecipeTemplate Template(string key, params (string Name, string Field, string[] Values)[] lists)
    {
        var t = new RecipeTemplate { Key = key, Method = "m" };
        foreach (var (name, field, values) in lists) t.Lists[name] = new TemplateList { Field = field, Row = "r", Values = values.ToList() };
        return t;
    }

    public static void Notes()
    {
        Program.Section("List entries: what the code proves of an entry, said when it is asked");

        var sword = Template("[!L*a]X", ("a", "Item.a", new[] { "p", "q" }));
        var notes = ListEntryNotes.Of(new[] { sword }, Array.Empty<LiteralList>());
        Program.Check(notes.Count == 2 && notes["p"] == "This text is one entry of a list of 2 the game keeps (`Item.a`). Other entries: q. The game puts it into texts such as: pX (… is another part the game fills). Its translation is used both alone and inside those texts.",
            "an entry is told its list, its field, its other entries and the texts the game makes of it", notes.TryGetValue("p", out var p) ? p : "(none)");

        // another slot of the same text is shown as `…`; two templates holding the list: one paragraph in the entry's note, the list's templates both shown
        var two = Template("[!L*a][!L*b]", ("a", "Item.a", new[] { "p", "q" }), ("b", "Item.b", new[] { "u", "v", "w" }));
        var again = Template("Z[!L*a]", ("a", "Item.a", new[] { "p", "q" }));
        var both = ListEntryNotes.Of(new[] { two, again }, Array.Empty<LiteralList>());
        Program.Check(both["p"].Contains("texts such as: p… / Zp (") && both["u"].Contains("a list of 3 the game keeps (`Item.b`). Other entries: v, w."),
            "another slot of the glued text is shown as …; every template holding the list is shown, each list has its own paragraph", both["p"]);

        // eight other entries at most, spread over the list
        var ten = Template("[!L*a]!", ("a", "Big", Enumerable.Range(0, 20).Select(i => "e" + i).ToArray()));
        var spread = ListEntryNotes.Of(new[] { ten }, Array.Empty<LiteralList>())["e0"];
        Program.Check(spread.Contains("Other entries: e1, e3, e5, e8, e10, e12, e15, e17."), "eight other entries, spread over the list", spread);

        // a free name's lists and a list of one entry (a fixed word) are told nothing; a list another template holds keeps its note
        var free = Template("[!L*f][!L*g*]", ("f", "Fam", new[] { "x", "y" }), ("g", "Giv", new[] { "m", "n" }));
        var fixedWord = Template("[!L*h]!", ("h", "Word", new[] { "only" }));
        Program.Check(ListEntryNotes.Of(new[] { free, fixedWord }, Array.Empty<LiteralList>()).Count == 0, "a free name's entries and a fixed word get no note", "");
        var held = ListEntryNotes.Of(new[] { free, Template("[!L*f] sir", ("f", "Fam", new[] { "x", "y" })) }, Array.Empty<LiteralList>());
        Program.Check(held.ContainsKey("x") && held["x"].Contains("texts such as: x sir (") && !held.ContainsKey("m"), "a list another template also holds keeps its note", string.Join(",", held.Keys));

        // a list the code builds from literals: the entry's rank; an entry already told by a template has the rank beside it, once
        var built = new LiteralList { Values = new List<string> { "p", "r", "s" } };
        var ranked = ListEntryNotes.Of(new[] { sword }, new[] { built, built });
        Program.Check(ranked["r"] == "This text is entry 2 of 3 of a list the game's code builds, in this order: p, r, s."
                      && ranked["p"].Split('\n').Length == 2 && ranked["p"].EndsWith("entry 1 of 3 of a list the game's code builds, in this order: p, r, s.", StringComparison.Ordinal),
            "an entry of a list the code builds is told its rank and the list in order; the same list twice says it once", ranked["p"]);

        // the main pass asks with it: the entry's note first, then what its tokens stand for
        var asked = new List<(string Line, string? Note)>();
        MainPass.Run(new[] { "p", "q #P#" }, "French", LineQuestion.Ordered(new[] { "#P#" }), _ => null, (line, note) => { asked.Add((line, note)); return "T:" + line; }, (term, note) => null,
            entryNotes: new Dictionary<string, string> { ["p"] = "ENTRY", ["q #P#"] = "ENTRY2" });
        Program.Check(asked.Single(c => c.Line == "p").Note == "ENTRY" && asked.Single(c => c.Line == "q #P#").Note == "ENTRY2\nIn this text, [!STR*0] stands for the game's #P#.",
            "the pass asks an entry with its note first, then the note of its tokens", string.Join(" | ", asked.Select(c => c.Note)));
    }
}
