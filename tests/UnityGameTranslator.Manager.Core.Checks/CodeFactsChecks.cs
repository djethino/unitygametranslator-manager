using UnityGameTranslator.Manager.Core.GameFiles;

namespace UnityGameTranslator.Manager.Core.Checks;

// Stand-ins for a game's code: the calls, writes and replaces whose origins the reader must follow. Invented.
internal static class FactsFixture
{
    public static string PlayerName = "";
    public static string Shown = "";
    public static List<string>? Names;

    public static void Make(string input)
    {
        Shown = input.Replace("#Player#", PlayerName);   // a literal replaced by a computed text: a token the game fills
        Shown = Shown.Replace("-", "+");                 // a literal replaced by a literal: no token
        var list = new List<string>();
        list.Add("alpha");
        list.Add("beta");
        Names = list;                                    // a static list filled with literals
        Take("fixed text");
    }

    public static void Take(string text) { Shown = text; }
}

/// <summary>
/// What a game's code establishes about its texts, followed in the IL with a symbolic stack: where a value came from, which call
/// answered it, what a field is written with. Built from the code of this check assembly; the proof on real games is the
/// comparison with the prototype's own reading (eleven games, eight tables each).
/// </summary>
internal static class CodeFactsChecks
{
    public static void Reading()
    {
        Program.Section("Code facts: where each text of the code comes from");

        string folder = Path.Combine(Path.GetTempPath(), "ugt-check-facts-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(folder);
            File.Copy(typeof(FactsFixture).Assembly.Location, Path.Combine(folder, "Game.dll"));
            var reading = MonoCodeFacts.Read(folder);
            var facts = reading.Facts;
            string type = typeof(FactsFixture).FullName!.Replace('+', '/');

            Program.Check(reading.Verdict == ReadVerdict.Read && reading.Assemblies == 1, "an assembly is read", reading.Verdict.ToString());
            Program.Check(facts.Replaced.GetValueOrDefault("#Player#") == (1, 0) && facts.Replaced.GetValueOrDefault("-") == (0, 1),
                "a literal replaced by a computed text is a token the game fills; replaced by a literal it is not", string.Join(", ", facts.Replaced.Select(p => $"{p.Key}={p.Value}")));
            Program.Check(facts.ReplacedFrom["#Player#"].ContainsKey($"static {type}.PlayerName"), "and where the computed text comes from is the field it is read from", string.Join(", ", facts.ReplacedFrom["#Player#"].Keys));
            Program.Check(facts.WrittenFrom[$"static {type}.Shown"].Keys.Any(o => o.StartsWith("return of System.String::Replace(…) of (", StringComparison.Ordinal) && o.EndsWith($"— in {type}::Make", StringComparison.Ordinal)),
                "a field is written with the answer of the call that made it, and the method that writes it", string.Join(" | ", facts.WrittenFrom[$"static {type}.Shown"].Keys));
            Program.Check(facts.WrittenFrom[$"static {type}.Shown"].Keys.Any(o => o.StartsWith("literal \"fixed text\"", StringComparison.Ordinal)) == false
                          && facts.PassedFrom[$"argument \"text\" of {type}::Take"].Keys.Single().StartsWith("literal \"fixed text\"", StringComparison.Ordinal),
                "what a method is handed is kept by the name of its parameter, with the literal it was handed", string.Join(" | ", facts.PassedFrom[$"argument \"text\" of {type}::Take"].Keys));
            Program.Check(facts.FieldCalls.Any(f => f.Field == $"static {type}.Shown" && f.In == $"{type}::Make" && facts.Calls[f.Call].Callee == "System.String::Replace"),
                "a field written with what a call answered keeps the call, so a table's column read into a field can be followed", facts.FieldCalls.Count.ToString());
            Program.Check(facts.FieldTypes[$"static {type}.PlayerName"] == "System.String", "the type of a field is known: a text the player fills is a string", facts.FieldTypes[$"static {type}.PlayerName"]);
            var adds = facts.Calls.Where(c => c.Callee == "System.Collections.Generic.List`1::Add" && c.In == $"{type}::Make").ToList();
            Program.Check(adds.Count == 2 && adds[0].Arguments[1] == "literal \"alpha\"" && adds[1].Arguments[1] == "literal \"beta\"" && adds[0].Arguments[0].StartsWith("new System.Collections.Generic.List`1 in ", StringComparison.Ordinal)
                          && adds[0].Arguments[0] == adds[1].Arguments[0],
                "a list the code fills: every Add names the same new object, with its literal", string.Join(" | ", adds.Select(a => string.Join(",", a.Arguments))));
            Program.Check(facts.WrittenFrom[$"static {type}.Names"].Keys.Any(o => o.StartsWith("new System.Collections.Generic.List`1 in ", StringComparison.Ordinal)),
                "and that object is what the static field is written with", string.Join(" | ", facts.WrittenFrom[$"static {type}.Names"].Keys));
            string assembly = typeof(FactsFixture).Assembly.GetName().Name!;
            Program.Check(facts.MethodNames[assembly].Contains("Make") && facts.TypeAssembly[type] == assembly, "the methods of each assembly, and the assembly of each type, are noted", assembly);
        }
        finally { Directory.Delete(folder, true); }
    }
}
