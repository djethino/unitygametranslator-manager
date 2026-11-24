using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>
/// The terms, the checks and the links of an optimization, over translation files that exist (OptimizationPass, LineLinks). No model: every question is a stand-in that is counted, so what is proved is
/// what is ASKED and what is WRITTEN, never what a model would answer. Invented texts only.
/// </summary>
internal static class OptimizationPassChecks
{
    private static OptimizationInput Input(string lines, string extra = "") =>
        OptimizationFile.Read("{ \"_engine_version\": 1, " + extra + lines + " }").Input!;

    private sealed class Asked
    {
        public readonly List<string> Lines = new(), Terms = new(), Again = new();

        public OptimizationAsk Door(Func<string, string?>? line = null, Func<string, string?>? term = null) =>
            new((k, n) => { Lines.Add(k); return line?.Invoke(k); }, (t, n) => { Terms.Add(t); return term?.Invoke(t); }, (name, k) => { Again.Add(name + ":" + k); return null; }, null);

        public int Count => Lines.Count + Terms.Count + Again.Count;
    }

    private static string A(string key, string v) => $"\"{key}\": {{ \"v\": \"{v}\", \"t\": \"A\" }}";
    private static string H(string key, string v) => $"\"{key}\": {{ \"v\": \"{v}\", \"t\": \"H\" }}";

    public static void Terms()
    {
        Program.Section("Optimization: the word of a term is read from the file before it is asked");

        // two names that end with the same word, the machine's lines agreeing on its translation: no question at all
        var machine = Input(string.Join(", ", new[] { A("Basic Core", "Cœur de base"), A("Copy Core", "Cœur copie"), A("Open the door", "Ouvre la porte") }));
        var asked = new Asked();
        var result = OptimizationPass.Run(machine, "English", "French", "A Game", asked.Door(), translateCaptured: false);
        Program.Check(asked.Terms.Count == 0 && result.TermsByMachineLines == 1 && result.TermsByPeople == 0 && result.TermsAsked == 0 && result.Terms.Single().Word == "Cœur",
            "a term the machine's lines clearly agree on is decided by them: no question", $"{result.TermsByMachineLines} by the machine's lines, asked {asked.Terms.Count}");
        Program.Check(asked.Lines.Count == 0 && result.Main.Asked == 0, "no text of the file is asked: each already has its translation", $"{result.Main.Asked}");
        var line = result.Lines.Single(p => p.Key == "Core").Value;
        Program.Check(line.Term && line.Value == "Cœur" && line.Tag == "A" && result.Lines.Count == 4 && result.Lines.Take(3).Select(p => p.Key).SequenceEqual(new[] { "Basic Core", "Copy Core", "Open the door" }),
            "the term becomes a line of its own, marked, after the lines the file had, which keep their order", string.Join(", ", result.Lines.Select(p => p.Key)));

        // a person's lines decide before the machine's
        var people = Input(string.Join(", ", new[] { H("Basic Core", "Noyau de base"), H("Copy Core", "Noyau copie"), A("Big Core", "Cœur grand"), A("Core Box", "Boîte de cœur") }));
        asked = new Asked();
        var byPeople = OptimizationPass.Run(people, "English", "French", "A Game", asked.Door(), false);
        Program.Check(byPeople.TermsByPeople == 1 && byPeople.TermsByMachineLines == 0 && byPeople.Terms.Single().Word == "Noyau" && asked.Terms.Count == 0,
            "the lines a person stands behind decide the word, whatever the machine's lines say", $"{byPeople.Terms.SingleOrDefault()?.Word}");

        // a term the file already holds a line for is that line's word: not asked
        var held = Input(string.Join(", ", new[] { A("Basic Core", "Alpha"), A("Copy Core", "Bêta"), "\"Core\": { \"v\": \"Noyau\", \"t\": \"A\", \"term\": true }" }), "\"_lists\": { \"lists\": {} }, ");
        asked = new Asked();
        var fromFile = OptimizationPass.Run(held, "English", "French", "A Game", asked.Door(), false);
        Program.Check(fromFile.TermsFromFile == 1 && asked.Terms.Count == 0, "a term the file already has a line for is not asked again", $"{fromFile.TermsFromFile} from the file");

        // nothing says: the model is asked, ONCE
        var unknown = Input(string.Join(", ", new[] { A("Basic Core", "Alpha"), A("Copy Core", "Bêta") }));
        asked = new Asked();
        var question = OptimizationPass.Run(unknown, "English", "French", "A Game", asked.Door(term: _ => "*Cœur*"), false);
        Program.Check(asked.Terms.SequenceEqual(new[] { "*Core*" }) && question.TermsAsked == 1 && question.TermsByPeople + question.TermsByMachineLines + question.TermsFromFile == 0,
            "a term nothing in the file says is asked, once, as the term alone", string.Join(", ", asked.Terms));

        // the line of a term keeps its text and is marked; a person's line that says another word is told, never rewritten
        var lineOfTerm = Input(string.Join(", ", new[] { A("Basic Core", "Cœur de base"), A("Copy Core", "Cœur copie"), H("Core", "Noyau"), A("Open the door", "Ouvre la porte") }));
        asked = new Asked();
        // (their own line « Core » says another word, so the machine's lines are not trusted against it: the term is asked)
        var told = OptimizationPass.Run(lineOfTerm, "English", "French", "A Game", asked.Door(term: _ => "*Cœur*"), false);
        var theirs = told.Lines.Single(p => p.Key == "Core").Value;
        Program.Check(theirs.Value == "Noyau" && theirs.Tag == "H" && theirs.Term && told.ToRead.Any(t => t.Kind == "term" && t.Key == "Core" && t.Why.Contains("«Noyau»", StringComparison.Ordinal)),
            "a line of a term a person wrote keeps its text and is marked; if it says another word than the term's, that is said", string.Join(" | ", told.ToRead.Select(t => t.Why)));
    }

    public static void Checks()
    {
        Program.Section("Optimization: the checks run over the lines that exist; a person's line is never written");

        // a file already good: not one question
        var good = Input(string.Join(", ", new[] { A("Open the door", "Ouvre la porte."), A("Gate", "Portail"), H("Lamp", "Lampe") }));
        var asked = new Asked();
        var clean = OptimizationPass.Run(good, "English", "French", "A Game", asked.Door(), false);
        Program.Check(asked.Count == 0 && clean.Rewritten == 0 && clean.ToRead.Count == 0 && clean.Lines.Select(p => p.Value.Value).SequenceEqual(good.Lines.Select(p => p.Value.Value)),
            "a file already good costs no question and changes no line", $"{asked.Count} asked");

        // a machine line the game's text was given back in is asked again and REWRITTEN; the same line of a person is left, and said
        const string copy = "Open the gate and look outside";
        var mixed = Input(string.Join(", ", new[] { A(copy, copy), H("Close the gate and look inside", "Close the gate and look inside") }));
        asked = new Asked();
        var rewritten = OptimizationPass.Run(mixed, "English", "French", "A Game", asked.Door(line: k => k == copy ? "Ouvre le portail et regarde dehors" : null), false);
        Program.Check(asked.Lines.SequenceEqual(new[] { copy }) && rewritten.Lines.Single(p => p.Key == copy).Value.Value == "Ouvre le portail et regarde dehors" && rewritten.Rewritten == 1,
            "a machine line given back as the game wrote it is asked again by the checks, and the answer replaces it", string.Join(", ", asked.Lines));
        var theirLine = rewritten.Lines.Single(p => p.Key == "Close the gate and look inside").Value;
        Program.Check(theirLine.Value == "Close the gate and look inside" && theirLine.Tag == "H" && rewritten.ToRead.Any(t => t.Kind == "check" && t.Key == "Close the gate and look inside"),
            "a person's line is never rewritten and never asked: a check that would have asked it is told, with the line", string.Join(" | ", rewritten.ToRead.Select(t => t.Key + ": " + t.Why)));

        // a machine line a person linked is theirs: the answer of a check is said, not written
        var linked = OptimizationFile.Read("{ \"_engine_version\": 2, \"gate\": { \"v\": \"gate\", \"t\": \"A\", \"term\": true }, \"" + copy + "\": { \"v\": \"Open the [!g*0] and look outside\", \"t\": \"A\", \"links\": [ { \"to\": \"gate\", \"by\": \"H\", \"was\": \"gate\" } ] } }").Input!;
        asked = new Asked();
        var kept = OptimizationPass.Run(linked, "English", "French", "A Game", asked.Door(line: _ => "Ouvre le portail et regarde dehors"), false);
        Program.Check(kept.Lines.Single(p => p.Key == copy).Value.Value == "Open the [!g*0] and look outside" && kept.Lines.Single(p => p.Key == copy).Value.Links!.Count == 1
                      && kept.ToRead.Any(t => t.Key == copy && t.Why.Contains("link a person set", StringComparison.Ordinal)),
            "a machine line that holds a link a person set is not rewritten by a check: said", string.Join(" | ", kept.ToRead.Select(t => t.Key + ": " + t.Why)));

        // the keys captured with no translation: only when asked to
        var captured = Input(string.Join(", ", new[] { A("Gate", "Portail"), "\"Torch\": { \"v\": \"\", \"t\": \"H\" }" }));
        asked = new Asked();
        var off = OptimizationPass.Run(captured, "English", "French", "A Game", asked.Door(line: k => "T:" + k), translateCaptured: false);
        Program.Check(asked.Lines.Count == 0 && off.Lines.Single(p => p.Key == "Torch").Value.Value == "", "a key captured with no translation is left alone while the option is off", string.Join(", ", asked.Lines));
        asked = new Asked();
        var on = OptimizationPass.Run(captured, "English", "French", "A Game", asked.Door(line: k => "T:" + k), translateCaptured: true);
        var torch = on.Lines.Single(p => p.Key == "Torch").Value;
        Program.Check(asked.Lines.SequenceEqual(new[] { "Torch" }) && torch.Value == "T:Torch" && torch.Tag == "A" && on.Lines.Single(p => p.Key == "Gate").Value.Value == "Portail",
            "ticked, only the keys with no translation are asked, and each comes back a line of the machine", string.Join(", ", asked.Lines));
    }

    private static List<KeyValuePair<string, TranslationLine>> Lines(OptimizationInput input) => input.Lines.ToList();

    public static void Links()
    {
        Program.Section("Optimization: the links, found last, in the text the lines end with");

        var file = Input(string.Join(", ", new[]
        {
            "\"Coin\": { \"v\": \"pièce\", \"t\": \"A\", \"term\": true }",
            A("Pick up the coin", "Ramasse la pièce"),
            H("Take a coin", "Prends une pièce"),
            "\"Refuse the coin\": { \"v\": \"Refuse la pièce\", \"t\": \"A\", \"unlinked\": [ { \"to\": \"Coin\" } ] }",
            A("Open the door", "Ouvre la porte"),
        }), "\"_lists\": { \"lists\": {} }, ").Lines;
        var made = LineLinks.Run(file);
        var byKey = made.Lines.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        Program.Check(byKey["Pick up the coin"].Value == "Ramasse la [!g*0]" && byKey["Pick up the coin"].Links!.Single().To == "Coin" && byKey["Pick up the coin"].Links!.Single().By == "A" && byKey["Pick up the coin"].Links!.Single().Was == "pièce" && made.Linked == 1,
            "a line the machine wrote is linked to the term its source cites and its text writes", byKey["Pick up the coin"].Value);
        Program.Check(byKey["Take a coin"].Value == "Prends une pièce" && byKey["Take a coin"].Links is null && made.ToRead.Single().Key == "Take a coin" && made.ToRead.Single().Kind == "link",
            "a line a person stands behind is NEVER written: the term it writes with no link is told", string.Join(" | ", made.ToRead.Select(t => t.Key + ": " + t.Why)));
        Program.Check(byKey["Refuse the coin"].Links is null && byKey["Open the door"].Links is null && byKey["Coin"].Links is null, "a term a person refused for a line is not proposed again; a line that writes no term, and a term's own line, are not linked", "");

        // linking what is linked gives the same file
        var again = LineLinks.Run(made.Lines);
        Program.Check(again.Linked == 0 && again.ToRead.Count == made.ToRead.Count && again.Lines.Select(p => p.Value.Value).SequenceEqual(made.Lines.Select(p => p.Value.Value))
                      && again.Lines.Zip(made.Lines, (x, y) => TranslationLine.SameFields(x.Value, y.Value)).All(same => same),
            "linking a file already linked changes nothing", $"{again.Linked} linked again");

        // the words of the term change: the link follows its entry, the text found again is the same sentence
        var changed = file.Select(p => p.Key == "Coin" ? new KeyValuePair<string, TranslationLine>(p.Key, new TranslationLine("pièce", "A") { Term = true, Forms = new[] { new KeyValuePair<string, string>("f1", "pièces") } }) : p).ToList();
        Program.Check(LineLinks.Run(changed).Linked == 1, "a term with a form is read all the same", "");

        // a link a person set whose words are no longer in the text: the line stays as it is, and it is said
        var lost = Input(string.Join(", ", new[]
        {
            "\"Coin\": { \"v\": \"pièce\", \"t\": \"A\", \"term\": true }",
            "\"Spend a coin\": { \"v\": \"Dépense de l'argent\", \"t\": \"A\", \"links\": [ { \"to\": \"Coin\", \"by\": \"H\", \"was\": \"pièce\" } ] }",
        }), "\"_lists\": { \"lists\": {} }, ");
        var notFound = LineLinks.Run(lost.Lines);
        Program.Check(notFound.ToRead.Count == 1 && notFound.ToRead[0].Why.Contains("a person set", StringComparison.Ordinal) && notFound.Lines.Single(p => p.Key == "Spend a coin").Value.Value == "Dépense de l'argent" && notFound.Lines.Single(p => p.Key == "Spend a coin").Value.Links!.Count == 1,
            "a link a person set that is not found again is theirs: the line stays, and it is told", string.Join(" | ", notFound.ToRead.Select(t => t.Why)));

        // a format 1 text that holds `[!g*0]` holds the game's own text: not linked, said
        var literal = LineLinks.Run(Input(A("Say [!g*0]", "Dis [!g*0]") + ", " + "\"Coin\": { \"v\": \"pièce\", \"t\": \"A\", \"term\": true }").Lines, fileFormat: 1);
        Program.Check(literal.Problems.Count == 1 && literal.Linked == 0, "a text that already holds a marker is not linked, and it is said", string.Join(" | ", literal.Problems));
    }
}
