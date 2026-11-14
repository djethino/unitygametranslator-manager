using System.Text.RegularExpressions;
using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.GameFiles;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>The tokens a game fills at display, found in its code, and the lines that say how.</summary>
/// <param name="Tokens">The tokens, in the order of their text.</param>
/// <param name="ReplacedLines">Every `Replace` the code makes, for review: how often the new text was computed, how often a literal.</param>
/// <param name="SourcesLines">For each token, where its replacement comes from (the field a variable of the mod would read).</param>
/// <param name="Notes">What the step found beyond the list: the tokens taken from lists of literals, and from a numbered token's family.</param>
public sealed record TokenReading(IReadOnlyList<string> Tokens, IReadOnlyList<string> ReplacedLines, IReadOnlyList<string> SourcesLines, IReadOnlyList<string> Notes);

/// <summary>
/// THE GAME'S TOKENS — the pieces a game fills with a name or a word when it shows a text (`#PlayerName#你是第一次来吧！` shown
/// `张三你是第一次来吧！`): the counterpart of the holes for numbers. Without them no line that shows a name is ever found again.
///
/// A FACT of the binary, not a question: a token is a literal the code passes as the TEXT TO REPLACE of a `String.Replace` /
/// `StringBuilder.Replace`, replaced at least once by a COMPUTED text (a name, a place — never `中年`, `.png` or `\n`, always
/// replaced by a fixed text), and that at least one extracted text contains. Port of the prototype's `Tokens.cs`.
/// </summary>
public static class GameTokens
{
    private static readonly HashSet<string> ReplaceMethods = new(StringComparer.Ordinal) { "System.String::Replace", "System.Text.StringBuilder::Replace" };

    private static bool Literal(string a) => a.StartsWith("literal ", StringComparison.Ordinal);
    private static string Unquoted(string a) => JsonText.Unquote(a.Substring("literal ".Length));

    /// <summary>
    /// Whether a token stands INSIDE a sentence of a text: the text outside it holds a space, or a letter of a script that writes no space between its words (<see cref="WordGlue"/>): an identifier's
    /// prefix is found only in identifiers, with neither. A sentence of ideographs holds no space.
    /// </summary>
    public static bool StandsInSentence(string text, string token)
    {
        string rest = text.Replace(token, "").Trim();
        if (rest.Contains(' ')) return true;
        for (int i = 0; i < rest.Length; i += char.IsSurrogatePair(rest, i) ? 2 : 1)
        {
            int cp = char.ConvertToUtf32(rest, i);
            if (UnicodeCategories.Of(cp)[0] == 'L' && !WordGlue.IsGlued(cp)) return true;
        }

        return false;
    }

    public static TokenReading Find(CodeFacts facts, IReadOnlyList<GameUnit> shown)
    {
        var texts = shown.SelectMany(u => u.Texts).Distinct().ToList();
        bool InTexts(string r) => texts.Any(t => t.Contains(r, StringComparison.Ordinal));

        var replaced = facts.Replaced.OrderByDescending(p => p.Value.Computed).ThenBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => $"computed {p.Value.Computed,3}  literal {p.Value.Literal,3}  {(InTexts(p.Key) ? "in texts" : "        ")}  {JsonText.Quote(p.Key)}").ToList();

        // a token: replaced at least once by a COMPUTED text (a fixed fallback beside it is common), holds a letter, and is
        // written in the extracted texts
        var tokens = facts.Replaced.Where(p => p.Value.Computed > 0 && p.Key.Any(char.IsLetter) && InTexts(p.Key)).Select(p => p.Key).ToList();
        var notes = new List<string>();

        // …and the tokens the code keeps in a LIST of literals and replaces one by one: a `Replace` whose old text is not a literal
        // (an element of a list it walks) and whose new text is computed, in a type that fills a list of its own with literals.
        // ⚠ The code alone does not tell such a list from a list of IDENTIFIERS: the texts tell — a token stands INSIDE a sentence
        // (a text that holds a space outside it), an identifier's prefix only in identifiers.
        bool InSentence(string r) => texts.Any(t => t.Contains(r, StringComparison.Ordinal) && StandsInSentence(t, r));
        var listed = ListedTokens(facts).Where(t => t.Any(char.IsLetter) && InSentence(t)).ToList();
        tokens = tokens.Concat(listed).Distinct(StringComparer.Ordinal).OrderBy(r => r, StringComparer.Ordinal).ToList();
        if (listed.Count > 0) notes.Add($"{listed.Count} from lists of literals a type replaces one by one (e.g. {string.Join(", ", listed.Take(3))})");

        // …and a token NUMBERED is one of a family: `{p1}`, `{p2}` are literals of the code, `{p3}`… are built by it, never written —
        // the texts hold them all the same. The same text around another number is a token of that family.
        var family = new List<string>();
        foreach (var t in tokens.ToList())
        {
            var digits = Regex.Match(t, @"\d+");
            if (!digits.Success || Regex.Matches(t, @"\d+").Count != 1) continue;
            string before = t.Substring(0, digits.Index), after = t.Substring(digits.Index + digits.Length);
            if (!before.Any(char.IsLetter) && !after.Any(char.IsLetter)) continue;   // a bare number is no family
            var shape = new Regex(Regex.Escape(before) + @"\d+" + Regex.Escape(after));
            foreach (var text in texts)
                foreach (Match m in shape.Matches(text))
                    if (!tokens.Contains(m.Value) && !family.Contains(m.Value)) family.Add(m.Value);
        }
        tokens = tokens.Concat(family).Distinct(StringComparer.Ordinal).OrderBy(r => r, StringComparer.Ordinal).ToList();
        if (family.Count > 0) notes.Add($"{family.Count} more of a numbered token's family written in the texts ({string.Join(", ", family.Take(8))})");

        var sources = tokens.SelectMany(t =>
            new[] { JsonText.Quote(t) }.Concat((facts.ReplacedFrom.TryGetValue(t, out var from) ? from : new Dictionary<string, int>())
                .OrderByDescending(p => p.Value).Select(p => $"  {p.Value,3}× {p.Key}"))).ToList();
        return new TokenReading(tokens, replaced, sources, notes);
    }

    /// <summary>
    /// The game's OWN markup its code turns into the engine's before showing a text — `Replace(text, "{Wrap}", "\n")`, `"{i}"` →
    /// `"<i>"`. A pair counts when the code ALWAYS replaces that literal by the same literal, that new text is nothing but layout
    /// and tags (never a word), the old one holds a letter, is no token, and is written in the texts. Applied to every key, before
    /// the rest.
    /// </summary>
    public static List<(string From, string To)> MarkupReplacements(CodeFacts facts, IReadOnlyList<GameUnit> shown, IReadOnlyCollection<string> tokens)
    {
        var into = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var c in facts.Calls)
        {
            if (!ReplaceMethods.Contains(c.Callee) || c.Arguments.Count < 3 || !Literal(c.Arguments[1])) continue;
            string from = Unquoted(c.Arguments[1]);
            if (!into.TryGetValue(from, out var to)) into[from] = to = new HashSet<string>(StringComparer.Ordinal);
            to.Add(Literal(c.Arguments[2]) ? Unquoted(c.Arguments[2]) : "\u0000computed");
        }
        var texts = shown.SelectMany(u => u.Texts).Distinct().ToList();
        bool Layout(string s) => Regex.Replace(s, "<[^<>]+>", "").All(ch => char.IsWhiteSpace(ch) || char.IsControl(ch));
        // a removal (`.png` → "") is no markup either: the new text must hold something
        return into.Where(p => p.Value.Count == 1 && p.Value.First() is string to && to.Length > 0 && to[0] != '\u0000' && to != p.Key && Layout(to)
                && p.Key.Any(char.IsLetter) && !tokens.Contains(p.Key) && texts.Any(t => t.Contains(p.Key, StringComparison.Ordinal)))
            .Select(p => (p.Key, p.Value.First())).OrderByDescending(p => p.Key.Length).ToList();
    }

    /// <summary>
    /// The literals a type adds to a list of its own (`List.Add(statics of T | T.field, literal)`) when that type also replaces, in
    /// some text, an old text that is no literal by a computed new one.
    /// </summary>
    private static IEnumerable<string> ListedTokens(CodeFacts facts)
    {
        static string TypeOf(string method) { int at = method.IndexOf("::", StringComparison.Ordinal); return at < 0 ? method : method.Substring(0, at); }
        var replacers = new HashSet<string>(facts.Calls
            .Where(c => ReplaceMethods.Contains(c.Callee) && c.Arguments.Count >= 3 && !Literal(c.Arguments[1]) && c.Arguments[2] != "?" && !Literal(c.Arguments[2]))
            .Select(c => TypeOf(c.In)), StringComparer.Ordinal);
        foreach (var c in facts.Calls)
        {
            if (c.Callee != "System.Collections.Generic.List`1::Add" || c.Arguments.Count != 2 || !Literal(c.Arguments[1])) continue;
            string list = c.Arguments[0];
            string? owner = list.StartsWith("statics of ", StringComparison.Ordinal) ? list.Substring("statics of ".Length)
                : list.IndexOf(' ') < 0 && list.LastIndexOf('.') is int dot && dot > 0 ? list.Substring(0, dot) : null;
            if (owner == null || !replacers.Contains(owner)) continue;
            yield return Unquoted(c.Arguments[1]);
        }
    }
}

/// <summary>A value the player types, that the game writes into its texts, and the path the mod follows to read it.</summary>
public sealed record PlayerVariable(int Id, string Name, string Class, string Path);

/// <summary>What the variables step found, with its reasons.</summary>
/// <param name="Lines">The lines of the prototype's `variables.txt`: why each field and each token is or is not a variable.</param>
public sealed record VariableReading(IReadOnlyList<string> PlayerFilledFields, IReadOnlyList<PlayerVariable> Declared, IReadOnlyList<string> Lines);

/// <summary>
/// THE VARIABLES — what the player typed and the game writes into its texts (a character's name): read in the code, declared before
/// the first game. Two facts of the binary, no question to a model, nothing of one game: a field is FILLED BY THE PLAYER when the
/// code writes into it the text of an input field (directly, or by a text operation of the same method on that text); and a token of
/// the game is filled from that field by a PATH the mod can follow (a static, then fields and methods with no argument).
/// Port of the prototype's `Variables.cs`.
/// </summary>
public static class GameVariables
{
    private static readonly Regex InputText = new(@"(UnityEngine\.UI\.InputField|TMPro\.TMP_InputField)(\.m_Text|::get_text)", RegexOptions.Compiled);

    /// <summary>The fields the player fills, each with the method that writes it and how.</summary>
    public static Dictionary<string, string> PlayerFilled(CodeFacts facts)
    {
        var filled = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (field, origins) in facts.WrittenFrom)
        {
            // a text the player typed is held in a string — not a length or a caret position computed from it
            if (!facts.FieldTypes.TryGetValue(field, out var type) || type != "System.String") continue;
            foreach (var origin in origins.Keys)
            {
                int at = origin.LastIndexOf("   — in ", StringComparison.Ordinal);
                string value = at < 0 ? origin : origin.Substring(0, at), method = at < 0 ? "?" : origin.Substring(at + 8);
                if (InputText.IsMatch(value)) { filled[field] = $"{value} in {method}"; break; }
                // a text operation of the same method on a field's text: one of its text arguments, in that method, is one
                var op = Regex.Match(value, @"^return of (System\.String::\w+)");
                if (!op.Success) continue;
                foreach (var (argument, by) in facts.PassedFrom)
                {
                    if (!argument.EndsWith(" of " + op.Groups[1].Value, StringComparison.Ordinal)) continue;
                    var hit = by.Keys.FirstOrDefault(b => b.EndsWith("   — in " + method, StringComparison.Ordinal) && InputText.IsMatch(b));
                    if (hit != null) { filled[field] = $"{op.Groups[1].Value}({hit.Substring(0, hit.LastIndexOf("   — in ", StringComparison.Ordinal))}) in {method}"; break; }
                }
                if (filled.ContainsKey(field)) break;
            }
        }
        return filled;
    }

    /// <summary>
    /// An origin as a variable's path, when the mod can follow it: (root class, path, the field it ends on), the path's steps written as
    /// the mod's variables read them (`f`, `M()`); null otherwise. A method's step is followed into what it RETURNS when that is a field
    /// of the object it is called on (`HeroData::HeroName()` → `heroName`), so that the path ends on the field itself.
    /// </summary>
    public static (string Root, List<string> Path, string? Field)? PathOf(CodeFacts facts, string origin)
    {
        origin = origin.Trim();
        var st = Regex.Match(origin, @"^static ([\w.`/+]+)\.(\w+)$");
        if (st.Success) return (st.Groups[1].Value, new List<string> { st.Groups[2].Value }, $"{st.Groups[1].Value}.{st.Groups[2].Value}");
        var field = Regex.Match(origin, @"^([\w.`/+]+)\.(\w+) of \((.*)\)$");
        if (field.Success)
        {
            if (PathOf(facts, field.Groups[3].Value) is not { } inner) return null;
            inner.Path.Add(field.Groups[2].Value);
            return (inner.Root, inner.Path, $"{field.Groups[1].Value}.{field.Groups[2].Value}");
        }
        var call = Regex.Match(origin, @"^return of ([\w.`/+]+)::(\w+)\(\) of \((.*)\)$");
        if (call.Success)
        {
            if (PathOf(facts, call.Groups[3].Value) is not { } inner) return null;
            // what the method gives back: a field of the object it is called on — that field, named
            string method = $"{call.Groups[1].Value}::{call.Groups[2].Value}";
            if (facts.Returns.TryGetValue(method, out var gives) && gives.Count == 1
                && Regex.Match(gives.Keys.First(), $@"^([\w.`/+]+)\.(\w+) of \(this {Regex.Escape(call.Groups[1].Value)}\)$") is { Success: true } own)
            {
                inner.Path.Add(own.Groups[2].Value);
                return (inner.Root, inner.Path, $"{own.Groups[1].Value}.{own.Groups[2].Value}");
            }
            inner.Path.Add(call.Groups[2].Value + "()");
            return (inner.Root, inner.Path, null);
        }
        return null;
    }

    /// <summary>The variables of a game: every token whose origin is a followable path ending on a player-filled field.</summary>
    public static VariableReading Find(CodeFacts facts, IReadOnlyList<string> tokens)
    {
        var filled = PlayerFilled(facts);
        var lines = new List<string> { "fields the player fills:" };
        lines.AddRange(filled.Select(f => $"  {f.Key}  ← {f.Value}"));
        var declared = new List<PlayerVariable>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        lines.Add("tokens:");
        foreach (string token in tokens)
        {
            if (!facts.ReplacedFrom.TryGetValue(token, out var from)) continue;
            foreach (string origin in from.Keys)
            {
                var path = PathOf(facts, origin);
                string verdict = path is not { } p ? "not a path the mod follows"
                    : p.Field == null ? "ends on a method's answer, not a field"
                    : !filled.ContainsKey(p.Field) ? $"{p.Field}: not filled by the player"
                    : "VARIABLE";
                lines.Add($"  {token}  {verdict}  ← {origin}");
                if (verdict != "VARIABLE") continue;
                string root = path!.Value.Root, joined = string.Join(".", path.Value.Path);
                if (!seen.Add(root + "|" + joined)) continue;
                declared.Add(new PlayerVariable(declared.Count, path.Value.Field!.Substring(path.Value.Field.LastIndexOf('.') + 1), root, joined));
            }
        }
        // The same fact through the other ways a game puts a value into a text it shows: an argument of a text component's setter, of
        // String.Format / Concat, or the new text of a Replace — never an input field's own setter (the player's typing shown back to them).
        lines.Add("other ways into a shown text:");
        var into = new Regex(@"^argument ""(\w+)"" of (TMPro\.TMP_Text::set_text|UnityEngine\.UI\.Text::set_text|System\.String::Format|System\.String::Concat|System\.String::Replace)$");
        foreach (var (argument, by) in facts.PassedFrom)
        {
            if (!into.IsMatch(argument)) continue;
            foreach (string at in by.Keys)
            {
                string origin = at.Substring(0, Math.Max(0, at.LastIndexOf("   — in ", StringComparison.Ordinal)));
                if (PathOf(facts, origin) is not { Field: not null } p || !filled.ContainsKey(p.Field)) continue;
                lines.Add($"  {argument}  VARIABLE  ← {at}");
                string root = p.Root, joined = string.Join(".", p.Path);
                if (!seen.Add(root + "|" + joined)) continue;
                declared.Add(new PlayerVariable(declared.Count, p.Field.Substring(p.Field.LastIndexOf('.') + 1), root, joined));
            }
        }
        return new VariableReading(filled.Keys.ToList(), declared, lines);
    }
}
