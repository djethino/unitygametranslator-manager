using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.GameFiles;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>
/// The recipes, from facts built by hand (invented names, nothing of a game): a list the code fills, a name it glues from two
/// lists, the anchor rule, a word beside one list, a format whose hole takes a list entry, a column of a table. The proof on real
/// games is the comparison with the prototype's own run, file by file.
/// </summary>
internal static class GameRecipesChecks
{
    private const string Add = "System.Collections.Generic.List`1::Add";
    private const string Concat = "System.String::Concat";
    private const string NewList = "new System.Collections.Generic.List`1 in G::Setup @IL_000";

    private static GameUnit Unit(string id, params string[] texts) => new() { Id = id, Texts = texts.ToList(), Last = texts.Select(_ => "").ToList(), Path = texts.Select(_ => "").ToList() };

    private static int Call(CodeFacts f, string callee, string inMethod, params string[] args)
    {
        f.Calls.Add(new CodeCall(callee, inMethod, args.ToList(), args.Select(_ => -1).ToList()));
        return f.Calls.Count - 1;
    }

    private static int CallFrom(CodeFacts f, string callee, string inMethod, string[] args, int[] from)
    {
        f.Calls.Add(new CodeCall(callee, inMethod, args.ToList(), from.ToList()));
        return f.Calls.Count - 1;
    }

    private static string Lit(string s) => "literal " + JsonText.Quote(s);

    /// <summary>A static list `G.&lt;name&gt;` filled with literals in `G::Setup`.</summary>
    private static void StaticList(CodeFacts f, string name, int n, params string[] items)
    {
        string made = NewList + n;
        foreach (var i in items) Call(f, Add, "G::Setup", made, Lit(i));
        CodeFacts.Count(f.WrittenFrom, "static G." + name, made + "   — in G::Setup");
    }

    private static CodeFacts GluedNames(string word)
    {
        var f = new CodeFacts();
        StaticList(f, "Ranks", 1, "novice", "master");
        StaticList(f, "Garments", 2, "robe", "cloak");
        var pieces = new List<string> { "element of (static G.Ranks)" };
        if (word != "") pieces.Add(Lit(word));
        else pieces.Add("element of (static G.Garments)");
        Call(f, Concat, "G::FullName", pieces.ToArray());
        return f;
    }

    private static RecipeReading Read(CodeFacts f, Func<string, bool> isText, params GameUnit[] units) =>
        new GameRecipes(f, new Dictionary<string, List<string>>(), units, isText, isText).Run();

    public static void Recipes()
    {
        Program.Section("Recipes: the names a game glues from its lists");

        // lists the code fills
        var read = Read(GluedNames(""), _ => true);
        Program.Check(read.Lines[0] == "static lists filled with literals: 2", "a new object filled with literals and stored in a static field is a list", read.Lines[0]);

        // two lists glued: a template over both, the entries as texts
        Program.Check(read.Templates.Count == 1 && read.Templates[0].Key == "[!L*Ranks][!L*Garments]" && read.Templates[0].Method == "G::FullName",
            "two lists glued by a Concat are a template over their named slots", string.Join(" | ", read.Templates.Select(t => t.Key)));
        Program.Check(read.Made.OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(new[] { "cloak", "master", "novice", "robe" }),
            "the entries of the lists are texts of their own", string.Join(", ", read.Made));
        Program.Check(read.Lines.Any(l => l.StartsWith("RECIPE in G::FullName:", StringComparison.Ordinal) && l.Contains("→ 4 combinations")),
            "and the recipe says how many names it makes", string.Join(" | ", read.Lines));

        // the anchor rule: no list kept as text, no word: nothing is made
        var noAnchor = Read(GluedNames(""), _ => false);
        Program.Check(noAnchor.Templates.Count == 0 && noAnchor.Made.Count == 0 && noAnchor.Lines.Any(l => l.StartsWith("  no anchor in G::FullName", StringComparison.Ordinal)),
            "no list kept as the game's text and no word: no recipe, and it says there is no anchor", string.Join(" | ", noAnchor.Lines));
        // the same name glued in two places is one template
        var twice = GluedNames("");
        Call(twice, Concat, "G::OtherPlace", "element of (static G.Ranks)", "element of (static G.Garments)");
        var once = Read(twice, _ => true);
        Program.Check(once.Templates.Count == 1, "the same pieces glued in two places make one template", once.Templates.Count.ToString());
        // one list kept is enough: the code proves the other is glued to it
        var oneAnchor = Read(GluedNames(""), v => v is "novice" or "master");
        Program.Check(oneAnchor.Templates.Count == 1, "one list kept as text anchors the others glued to it", oneAnchor.Templates.Count.ToString());

        // one list and a word of the name kept as a text
        var word = Read(GluedNames("art"), v => v == "art");
        Program.Check(word.Templates.Count == 1 && word.Templates[0].Key == "[!L*Ranks]art", "one list and a word the game keeps as text are a template with the word fixed",
            string.Join(" | ", word.Templates.Select(t => t.Key)));
        var wordNotKept = Read(GluedNames("art"), _ => false);
        Program.Check(wordNotKept.Templates.Count == 0, "…but a word that is no text of the game is no anchor", string.Join(" | ", wordNotKept.Lines));
        // one list and nothing else is no name made of pieces
        var f = new CodeFacts();
        StaticList(f, "Ranks", 1, "novice", "master");
        Call(f, Concat, "G::Label", "element of (static G.Ranks)", Lit(" "));
        Check(Read(f, _ => true).Templates.Count == 0, "one list and no word is not a name made of pieces");

        // a list that two entries made of the same field twice is one slot, a list built beside is no product
        Program.Check(read.Templates[0].Lists.Keys.SequenceEqual(new[] { "Ranks", "Garments" }) && read.Templates[0].Lists["Ranks"].Field == "G.Ranks",
            "a slot is named by its list's last name, and says the list it reads", string.Join(", ", read.Templates[0].Lists.Keys));

        Program.Section("Recipes: a line a format shows, a column a table holds, a list built beside another");

        // a Format whose holes take a list's entry and a number: a line template, the number a slot in the line's own order
        var fmt = new CodeFacts();
        StaticList(fmt, "Ranks", 1, "novice", "master");
        Call(fmt, "System.String::Format", "G::Describe", Lit("{0} deals {1} damage"), "element of (static G.Ranks)", "int 5");
        var line = Read(fmt, v => v is "novice" or "master" || v.Contains("damage"));
        Program.Check(line.Templates.Count == 1 && line.Templates[0].Line && line.Templates[0].Key == "[!L*Ranks] deals [!v*0] damage",
            "a format whose hole takes a list's entry is a line template, its number a slot", string.Join(" | ", line.Templates.Select(t => t.Key)));
        var unkept = Read(fmt, _ => false);
        Program.Check(unkept.Templates.Count == 0, "…and not made when no list of it is kept as text", string.Join(" | ", unkept.Lines));

        // a table column read into a field, the reader opened on a literal path, the column the constant that varies
        var col = new CodeFacts();
        string reader = "new Reader in G::Load @IL_0001";
        Call(col, "Reader::.ctor", "G::Load", reader, Lit("GameData/Skins"));
        int a = Call(col, "Reader::GetValueAt", "G::Load", reader, "int 1", "int 1");
        int b = Call(col, "Reader::GetValueAt", "G::Load", reader, "int 1", "int 2");
        col.FieldCalls.Add(new FieldCall("Skin.name", a, "G::Load"));
        col.FieldCalls.Add(new FieldCall("Skin.kind", b, "G::Load"));
        var table = Read(col, _ => true, Unit("textasset:GameData/Skins|col1", "header", "red", "blue"), Unit("textasset:GameData/Skins|col2", "header2", "coat", "hat"));
        Program.Check(table.Lines.Contains("  column Skin.name ← Skins column 1: 2 rows") && table.Lines.Contains("table columns read into fields: 2"),
            "a field written with what a reader answers for the column that varies takes that column's rows (the header left out)", string.Join(" | ", table.Lines));
        // two arguments that change from one call to the next: the column cannot be told, nothing is guessed
        var ambiguous = new CodeFacts();
        Call(ambiguous, "Reader::.ctor", "G::Load", reader, Lit("GameData/Skins"));
        int p1 = Call(ambiguous, "Reader::GetValueAt", "G::Load", reader, "int 1", "int 1");
        Call(ambiguous, "Reader::GetValueAt", "G::Load", reader, "int 2", "int 2");
        ambiguous.FieldCalls.Add(new FieldCall("Skin.name", p1, "G::Load"));
        var guessed = Read(ambiguous, _ => true, Unit("textasset:GameData/Skins|col1", "header", "red"), Unit("textasset:GameData/Skins|col2", "header2", "coat"));
        Program.Check(guessed.Lines.Contains("table columns read into fields: 0"), "…and when two arguments change there is no column to take", string.Join(" | ", guessed.Lines));
        var missing = Read(col, _ => true);
        Program.Check(missing.Lines.Any(l => l.Contains("no such unit extracted")), "a column the extraction does not hold is said, not guessed", string.Join(" | ", missing.Lines));

        // literal lists: a list the code builds with literals only, and its parallel list built right after it
        var par = new CodeFacts();
        foreach (var s in new[] { "S", "A" }) Call(par, Add, "G::Grades", "new List in G::Grades @IL_0001", Lit(s));
        foreach (var s in new[] { "poor", "fine" }) Call(par, Add, "G::Grades", "new List in G::Grades @IL_0002", Lit(s));
        foreach (var s in new[] { "x", "y" }) Call(par, Add, "G::Other", "new List in G::Other @IL_0003", Lit(s));
        Call(par, Add, "G::Other", "new List in G::Other @IL_0003", "?");
        var parallel = new GameRecipes(par, new Dictionary<string, List<string>>(), new List<GameUnit>(), _ => true, _ => true).LiteralLists();
        Program.Check(parallel.Count == 2 && parallel[0].Parallel!.SequenceEqual(new[] { "poor", "fine" }) && parallel[1].Parallel!.SequenceEqual(new[] { "S", "A" }),
            "two lists of literals built side by side in one method with as many entries are each other's parallel; a list that also gets a computed entry is none",
            string.Join(" | ", parallel.Select(l => string.Join(",", l.Values))));
    }

    public static void Pieces()
    {
        Program.Section("Recipes: a loop's entries, a cut of a list, a list read from a table");

        // a REPEATER: a method that builds a string in a loop from a list (`s = Concat(s, entry)`), glued before a text of an object
        var rep = new CodeFacts();
        StaticList(rep, "Affix", 1, "sharp", "heavy");
        int first = Call(rep, Concat, "G::Affixes", Lit(""), "element of (static G.Affix)");
        CallFrom(rep, Concat, "G::Affixes", new[] { "return of System.String::Concat(…)", "element of (static G.Affix)" }, new[] { first, -1 });
        Call(rep, Concat, "G::Name", "return of G::Affixes(…)", "return of Item::Name(…) of (this Item)");
        var repeated = Read(rep, _ => true);
        Program.Check(repeated.Lines.Contains("REPEATER G::Affixes: G.Affix (2 entries)"), "a method that builds a string from a list in a loop is a repeater", string.Join(" | ", repeated.Lines));
        Program.Check(repeated.Templates.Count == 1 && repeated.Templates[0].Key == "[!L*Affixes*][!T*0]" && repeated.Templates[0].OpenType == "Item",
            "its entries glued before a text of an object are a template with an open slot for that text", string.Join(" | ", repeated.Templates.Select(t => t.Key)));
        Program.Check(repeated.Made.SequenceEqual(new[] { "sharp", "heavy" }), "and the entries are texts of their own", string.Join(", ", repeated.Made));
        var unanchored = Read(rep, _ => false);
        Program.Check(unanchored.Templates.Count == 0 && unanchored.Lines.Any(l => l.StartsWith("  no anchor in G::Name", StringComparison.Ordinal)),
            "a repeater whose entries the game does not keep as text makes nothing, and says why", string.Join(" | ", unanchored.Lines));

        // a PIECE of a list's entries the code cuts with constant bounds, glued to another list
        var cut = new CodeFacts();
        StaticList(cut, "Forces", 1, "sword-sect", "fire-sect");
        StaticList(cut, "Ranks", 2, "novice", "master");
        int sub = Call(cut, "System.String::Substring", "G::Title", "element of (static G.Forces)", "int 0", "int 2");
        CallFrom(cut, Concat, "G::Title", new[] { "return of System.String::Substring(…)", "element of (static G.Ranks)" }, new[] { sub, -1 });
        var cutRead = Read(cut, _ => true);
        Program.Check(cutRead.Templates.Count == 1 && cutRead.Templates[0].Key == "[!L*ForcesCut0_2][!L*Ranks]"
                      && cutRead.Templates[0].Lists["ForcesCut0_2"].Values.SequenceEqual(new[] { "sw", "fi" }),
            "a list's entries cut by constant bounds are a list of their own, cut as the game cuts", string.Join(" | ", cutRead.Templates.Select(t => t.Key)));

        // a list the code fills from a table column, one Add per row: by the column when its number is a constant…
        var table = new CodeFacts();
        string reader = "new Reader in G::Load @IL_0001";
        Call(table, "Reader::.ctor", "G::Load", reader, Lit("Data/Names"));
        int read = Call(table, "Reader::GetValueAt", "G::Load", reader, "int 3");
        CallFrom(table, Add, "G::Load", new[] { "static G.Families", "return of Reader::GetValueAt(…)" }, new[] { -1, read });
        var byColumn = Read(table, _ => true, Unit("textasset:Data/Names|col3", "header", "wong", "li"));
        Program.Check(byColumn.Lines.Contains("  list G.Families ← Names column 3: 2 rows") && byColumn.Lines.Contains("lists filled from a table column: 1"),
            "a list the code fills from a table's column takes the column's rows", string.Join(" | ", byColumn.Lines));
        // …or by the header the code compares a cell to before the Add, when the column is chosen in a loop
        var head = new CodeFacts();
        Call(head, "Reader::.ctor", "G::Load", reader, Lit("Data/Names"));
        int cell = Call(head, "Reader::GetValueAt", "G::Load", reader, "int 0");
        CallFrom(head, "System.String::op_Equality", "G::Load", new[] { "return of Reader::GetValueAt(…)", Lit("family") }, new[] { cell, -1 });
        int row = Call(head, "Reader::GetValueAt", "G::Load", reader, "int 1");
        CallFrom(head, Add, "G::Load", new[] { "static G.Families", "return of Reader::GetValueAt(…)" }, new[] { -1, row });
        var byHeader = Read(head, _ => true, Unit("textasset:Data/Names|col1", "given", "ann"), Unit("textasset:Data/Names|col2", "family", "wong", "li"));
        Program.Check(byHeader.Lines.Contains("  list G.Families ← Names header \"family\": 2 rows"), "…or the column whose header is the one the code looks for", string.Join(" | ", byHeader.Lines));
    }

    private static void Check(bool ok, string what) => Program.Check(ok, what, "");
}
