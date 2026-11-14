using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.GameFiles;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>
/// The tokens and the variables, from facts built by hand (invented names, nothing of a game): what makes a literal a token, which
/// markup pairs count, which path a variable may follow. The proof on real games is the comparison with the prototype's own run.
/// </summary>
internal static class GameTokensChecks
{
    private static GameUnit Unit(params string[] texts) => new() { Id = "field:Test:a", Texts = texts.ToList(), Last = texts.Select(_ => "").ToList(), Path = texts.Select(_ => "").ToList() };

    private static CodeCall Replace(string from, string to, string inMethod = "T::M") =>
        new("System.String::Replace", inMethod, new List<string> { "?", "literal " + JsonText.Quote(from), "literal " + JsonText.Quote(to) }, new List<int> { -1, -1, -1 });

    public static void Tokens()
    {
        Program.Section("Tokens: what the game fills at display");

        var facts = new CodeFacts();
        facts.Replace("#Name#", false, "static Hero.name");
        facts.Replace("#Ghost#", false, "static Hero.name");   // computed, but no text holds it
        facts.Replace("123", false, "static Hero.name");       // computed, but holds no letter
        facts.Replace("-", true, null);                        // always a literal: no token
        facts.Replace("{br}", true, null);                     // a word-like literal always replaced by a literal: no token either
        facts.Replace("{p1}", false, "static Hero.name");
        var shown = new[] { Unit("#Name# arrives", "line{br}two", "wait - what", "{p1} and {p3}", "plain 123") };
        var read = GameTokens.Find(facts, shown);

        Program.Check(read.Tokens.Contains("#Name#"), "a literal replaced by a computed text and written in the texts is a token", string.Join(", ", read.Tokens));
        Program.Check(!read.Tokens.Contains("#Ghost#"), "…but not when no extracted text holds it", string.Join(", ", read.Tokens));
        Program.Check(!read.Tokens.Contains("123"), "…nor when it holds no letter", string.Join(", ", read.Tokens));
        Program.Check(!read.Tokens.Contains("-") && !read.Tokens.Contains("{br}"), "…nor when it is only ever replaced by a literal", string.Join(", ", read.Tokens));
        Program.Check(read.Tokens.Contains("{p3}") && read.Notes.Any(n => n.Contains("numbered token's family")),
            "a numbered token brings the others of its family that the texts write, and says so", string.Join(", ", read.Tokens));
        Program.Check(read.SourcesLines.Contains("    1× static Hero.name"), "each token keeps where its replacement comes from", string.Join(" | ", read.SourcesLines));

        // the tokens a type keeps in a list of literals and replaces one by one: told from identifiers by the texts
        var listed = new CodeFacts();
        listed.Calls.Add(new CodeCall("System.String::Replace", "Fill::Run", new List<string> { "?", "element of (statics of Fill)", "static Hero.name" }, new List<int> { -1, -1, -1 }));
        listed.Calls.Add(new CodeCall("System.Collections.Generic.List`1::Add", "Fill::Setup", new List<string> { "statics of Fill", "literal \"@who\"" }, new List<int> { -1, -1 }));
        listed.Calls.Add(new CodeCall("System.Collections.Generic.List`1::Add", "Fill::Setup", new List<string> { "statics of Fill", "literal \"id_\"" }, new List<int> { -1, -1 }));
        var inSentence = GameTokens.Find(listed, new[] { Unit("hello @who my friend", "id_sword") });
        Program.Check(inSentence.Tokens.SequenceEqual(new[] { "@who" }), "a literal of a list the type walks is a token only when a text holds it inside a sentence (not an identifier's prefix)", string.Join(", ", inSentence.Tokens));
    }

    public static void Markup()
    {
        Program.Section("Markup: what the game turns into the engine's before showing");

        var facts = new CodeFacts();
        facts.Calls.Add(Replace("{b}", "<b>"));
        facts.Calls.Add(Replace("{wrap}", "\n"));
        facts.Calls.Add(Replace("{x}", "<b>"));
        facts.Calls.Add(Replace("{x}", "<i>"));            // two answers: not one pair
        facts.Calls.Add(Replace("{y}", "word"));           // a word, not layout
        facts.Calls.Add(Replace("{z}", ""));               // a removal is no markup
        facts.Calls.Add(Replace("{n}", "<b>"));
        facts.Calls.Add(new CodeCall("System.String::Replace", "T::M", new List<string> { "?", "literal \"{c}\"", "?" }, new List<int> { -1, -1, -1 }));
        var texts = new[] { Unit("{b}hi{/b}", "{wrap}", "{x}", "{y}", "{z}", "{n}", "{c}") };
        var pairs = GameTokens.MarkupReplacements(facts, texts, new[] { "{n}" });
        var told = string.Join(" | ", pairs.Select(p => $"{p.From}→{p.To}"));
        Program.Check(pairs.Any(p => p.From == "{b}" && p.To == "<b>"), "a literal always replaced by the same tags is markup", told);
        Program.Check(pairs.Any(p => p.From == "{wrap}" && p.To == "\n"), "a line break is layout", told);
        Program.Check(!pairs.Any(p => p.From == "{x}"), "not when the code puts two different things in its place", told);
        Program.Check(!pairs.Any(p => p.From == "{y}") && !pairs.Any(p => p.From == "{z}"), "not when the new text is a word, or nothing", told);
        Program.Check(!pairs.Any(p => p.From == "{n}"), "not when it is a token", told);
        Program.Check(!pairs.Any(p => p.From == "{c}"), "not when the new text is computed", told);
    }

    public static void Variables()
    {
        Program.Section("Variables: what the player types and the game writes into its texts");

        const string field = "Hero.heroName";
        var facts = new CodeFacts();
        facts.FieldTypes[field] = "System.String";
        facts.FieldTypes["Hero.age"] = "System.Int32";
        facts.FieldTypes["Hero.title"] = "System.String";
        CodeFacts.Count(facts.WrittenFrom, field, "UnityEngine.UI.InputField::get_text   — in Menu::Ok");
        CodeFacts.Count(facts.WrittenFrom, "Hero.age", "UnityEngine.UI.InputField::get_text   — in Menu::Ok");
        CodeFacts.Count(facts.WrittenFrom, "Hero.title", "literal \"Sir\"   — in Menu::Ok");

        var filled = GameVariables.PlayerFilled(facts);
        Program.Check(filled.ContainsKey(field), "a string field written with an input field's text is filled by the player", string.Join(", ", filled.Keys));
        Program.Check(!filled.ContainsKey("Hero.age"), "not a field that holds a number (a length or a position computed from it)", string.Join(", ", filled.Keys));
        Program.Check(!filled.ContainsKey("Hero.title"), "not a field written with a literal", string.Join(", ", filled.Keys));

        // paths
        Program.Check(GameVariables.PathOf(facts, "static Game.current") is { Root: "Game" } s && s.Path.SequenceEqual(new[] { "current" }) && s.Field == "Game.current", "a static is the start of a path", "");
        var chained = GameVariables.PathOf(facts, "Hero.heroName of (static Game.current)");
        Program.Check(chained is { Root: "Game", Field: field } && chained.Value.Path.SequenceEqual(new[] { "current", "heroName" }), "a field of it adds a step and is where the path ends", chained?.Field ?? "null");
        facts.Returns["Hero::Name"] = new Dictionary<string, int> { ["Hero.heroName of (this Hero)"] = 1 };
        var viaMethod = GameVariables.PathOf(facts, "return of Hero::Name() of (static Game.current)");
        Program.Check(viaMethod is { Field: field } && viaMethod.Value.Path.SequenceEqual(new[] { "current", "heroName" }), "a method that gives back a field of its object is followed into that field", viaMethod?.Field ?? "null");
        var opaque = GameVariables.PathOf(facts, "return of Hero::Other() of (static Game.current)");
        Program.Check(opaque is { Field: null } && opaque.Value.Path.SequenceEqual(new[] { "current", "Other()" }), "any other method stays a step, with no field to end on", "");
        Program.Check(GameVariables.PathOf(facts, "argument \"x\" of Hero::M") == null, "an origin that is no path is not followed", "");

        // the variable: a token whose origin ends on a filled field
        facts.Replace("#Name#", false, "Hero.heroName of (static Game.current)");
        facts.Replace("#Title#", false, "Hero.title of (static Game.current)");
        facts.Replace("#Mood#", false, "static Game.mood");
        var read = GameVariables.Find(facts, new[] { "#Mood#", "#Name#", "#Title#" });
        Program.Check(read.Declared.Count == 1 && read.Declared[0] is { Name: "heroName", Class: "Game", Path: "current.heroName", Id: 0 }, "a token read from a filled field by a followable path is the game's variable",
            string.Join(", ", read.Declared.Select(d => $"{d.Name}:{d.Class}:{d.Path}")));
        Program.Check(read.Lines.Any(l => l.Contains("#Title#") && l.Contains("not filled by the player")) && read.Lines.Any(l => l.Contains("#Mood#") && l.Contains("not filled by the player")),
            "and each token that is not says why", string.Join(" | ", read.Lines));
    }
}
