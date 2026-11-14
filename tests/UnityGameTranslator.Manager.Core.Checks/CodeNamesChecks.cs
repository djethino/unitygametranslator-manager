using System.Text.RegularExpressions;
using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>
/// The names of the game's code: the C# rule of an identifier, and the shapes read with it, against the regular expressions they replace (`\w` of the runtime) on random texts of the first plane.
/// The one difference that is wanted: a letter number (Nl), a spacing mark (Mc) and a formatting character (Cf) belong to a name, as the language says, and `\w` leaves them out.
/// Every text here is invented.
/// </summary>
internal static class CodeNamesChecks
{
    // name -> the expression as it was written before the identifier rule (`\w` for a name, `[\w.`/+]` for a dotted type)
    private static readonly (string Name, Regex Old, Regex Now)[] Shapes =
    {
        ("ReturnOfStringOp", new(@"^return of (System\.String::\w+)"), CodeNamePatterns.ReturnOfStringOp),
        ("StaticField", new(@"^static ([\w.`/+]+)\.(\w+)$"), CodeNamePatterns.StaticField),
        ("FieldOf", new(@"^([\w.`/+]+)\.(\w+) of \((.*)\)$"), CodeNamePatterns.FieldOf),
        ("CallOf", new(@"^return of ([\w.`/+]+)::(\w+)\(\) of \((.*)\)$"), CodeNamePatterns.CallOf),
        ("ArgumentInto", new(@"^argument ""(\w+)"" of (TMPro\.TMP_Text::set_text|UnityEngine\.UI\.Text::set_text|System\.String::Format|System\.String::Concat|System\.String::Replace)$"), CodeNamePatterns.ArgumentInto),
        ("ItemsOfField", new(@"^(?:items of \()?([\w.`/+<>]+\.\w+) of \("), CodeNamePatterns.ItemsOfField),
        ("StaticList", new(@"^static ([\w.`/+<>]+)$"), CodeNamePatterns.StaticList),
        ("ReturnOfMember", new(@"^return of ([\w.`/+<>]+::[\w.<>`]+)\("), CodeNamePatterns.ReturnOfMember),
        ("OriginField", new(@"^(?:static )?([\w.`/+<>]+\.\w+)(?: of \(.*\))?$"), CodeNamePatterns.OriginField),
        ("StaticElement", new(@"static ([\w.`/+<>]+)\)*$"), CodeNamePatterns.StaticElement),
        ("ElementOfField", new(@"^element of \((?:items of \()?([\w.`/+<>]+\.\w+) of \("), CodeNamePatterns.ElementOfField),
        ("ReturnOfMethod", new(@"^return of ([\w.`/+<>]+::\w+)\("), CodeNamePatterns.ReturnOfMethod),
        ("ArgumentOf", new(@"^argument ""(\w+)"" of ([\w.`/+<>]+::[\w.<>`]+)$"), CodeNamePatterns.ArgumentOf),
        ("ReturnOfCall", new(@"^return of ([\w.`/+<>]+)::(\w+)\((?:…(?:@[0-9A-F]+)?)?\)(?: of \((.*)\))?$"), CodeNamePatterns.ReturnOfCall),
        ("NumberOrigin", new(@"^(?:new System\.(?:U?Int[0-9]+|Single|Double|Decimal)\b|int -?[0-9]+$|float |return of System\.(?:U?Int[0-9]+|Single|Double|Decimal)::ToString\()"), CodeNamePatterns.NumberOrigin),
    };

    // letters of three scripts, a mark, two digits, a connector, the signs a type name holds, and a lone surrogate
    private static readonly string[] Alphabet = { "a", "b", "Z", "é", "я", "炎", "ا", "́", "3", "٣", "_", "‿", ".", ".", "`", "/", "+", "<", ">", " ", "(", ")", "-", "ß" };

    private static string Word(Random r)
    {
        var sb = new System.Text.StringBuilder();
        for (int n = r.Next(1, 6); n > 0; n--) sb.Append(Alphabet[r.Next(Alphabet.Length)]);
        return sb.ToString();
    }

    private static readonly string[] Templates =
    {
        "return of System.String::{a}", "static {a}.{b}", "{a}.{b} of ({c}.{d})", "return of {a}::{b}() of ({c}.{d})", "argument \"{a}\" of System.String::Format",
        "argument \"{a}\" of {b}::{c}", "items of ({a}.{b} of (this", "static {a}", "return of {a}::{b}(", "static {a}.{b} of (static {c})", "element of (items of ({a}.{b} of (x",
        "return of {a}::{b}(…@A1F) of ({c}.{d})", "new System.Int32", "new System.Single{a}", "int -{a}", "float 3", "return of System.UInt16::ToString(", "static {a})",
    };

    private static string Text(Random r)
    {
        string t = Templates[r.Next(Templates.Length)];
        foreach (var hole in new[] { "{a}", "{b}", "{c}", "{d}" }) t = t.Replace(hole, Word(r));
        if (r.Next(3) == 0 && t.Length > 0) t = t.Remove(r.Next(t.Length), 1);
        if (r.Next(4) == 0) t = t.Insert(r.Next(t.Length + 1), Alphabet[r.Next(Alphabet.Length)]);
        return t;
    }

    public static void SameAsTheRegularExpressions()
    {
        Program.Section("Names in the game's code: the answer of the regular expressions they replace, on random texts");
        var r = new Random(20261117);
        int differences = 0, matched = 0;
        string first = "";
        for (int n = 0; n < 30000; n++)
        {
            string text = Text(r);
            foreach (var (name, old, now) in Shapes)
            {
                var a = old.Match(text);
                var b = now.Match(text);
                bool same = a.Success == b.Success && (!a.Success || a.Groups.Cast<Group>().Select(g => g.Value).SequenceEqual(b.Groups.Cast<Group>().Select(g => g.Value)));
                if (a.Success) matched++;
                if (!same) { differences++; if (first == "") first = name + " in «" + text + "»"; }
            }
        }

        Program.Check(differences == 0 && matched > 3000, $"30000 random texts, {Shapes.Length} shapes, {matched} matches: no difference", differences != 0 ? first : matched <= 3000 ? "too few matches: the texts do not reach the shapes" : "");
    }

    public static void TheRuleOfTheLanguage()
    {
        Program.Section("An identifier: the language's rule, over the project's Unicode");
        // a letter number (Ⅷ U+2167), a spacing mark (ा U+093E), a formatting character (zero width joiner U+200D) belong to a name; the runtime's \w leaves them out
        bool Plain(string s) => Regex.IsMatch(s, @"^\w+$");
        string[] voulues = { "a" + "Ⅷ", "a" + "ा", "a" + "‍" };
        Program.Check(voulues.All(s => !Plain(s) && CodeNamePatterns.StaticList.IsMatch("static " + s)), "a letter number, a spacing mark and a formatting character are part of a name: the runtime read them as the end of it", "");
        Program.Check(CodeNames.IsStart('_') && CodeNames.IsStart(0x2167) && !CodeNames.IsStart('3') && !CodeNames.IsStart(0x093E) && CodeNames.IsPart('3') && CodeNames.IsPart(0x093E) && CodeNames.IsPart(0x200D) && !CodeNames.IsPart('-') && !CodeNames.IsPart(' '),
            "it starts with a letter, a letter number or an underscore, and goes on with digits, marks, connectors and formatting characters", "");
    }

    public static void Identifiers()
    {
        Program.Section("Identifiers in a text: the answer of the regular expression it replaces, on random texts");
        var old = new Regex(@"[\p{L}_][\p{L}\p{Nd}_]*");
        // letters, digits and an underscore, and what separates: the characters both read the same (a mark, a connector, a letter number are the wanted difference)
        string[] pieces = { "a", "B", "é", "я", "炎", "ß", "3", "٣", "_", " ", ".", "-", "(", "+", "<", "'" };
        var r = new Random(20261118);
        int differences = 0;
        string first = "";
        for (int n = 0; n < 8000; n++)
        {
            string text = string.Concat(Enumerable.Range(0, r.Next(1, 14)).Select(_ => pieces[r.Next(pieces.Length)]));
            if (!old.Matches(text).Select(m => m.Value).SequenceEqual(CodeNamePatterns.Identifier.Matches(text).Select(m => m.Value))) { differences++; if (first == "") first = "«" + text + "»"; }
        }

        Program.Check(differences == 0, "8000 random texts of letters, digits and underscores: the same identifiers", first);
        Program.Check(CodeNamePatterns.Identifier.Match("a\u0301b \u2167x").Value == "a\u0301b" && CodeNamePatterns.Identifier.Matches("a\u0301b \u2167x").Count == 2, "a mark is inside an identifier and a letter number begins one: the wanted difference", "");
    }
}
