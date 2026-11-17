using System.Text.RegularExpressions;
using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Extraction.Questions;
using UnityGameTranslator.Manager.Core.GameFiles;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// THE KEY OF A TEXT IN THIS GAME — the shape of the socle's rule (<see cref="KeyShape"/>) with what only this game's code adds:
/// its markup turned into the engine's, the holes of the formats it passes to `String.Format`, the tokens it fills. The same
/// text, shown by the game and looked up by the mod, must give the same key; the socle holds the part that is the same for every game.
/// Port of the prototype's `Program.Key`.
/// </summary>
public sealed class GameKeys
{
    private const char FormatMark = HolesQuestion.FormatMark;   // a private-use mark BEFORE a format's hole, taken out when the numbers are lifted

    private static readonly Regex FormatHole = new(@"\{[0-9]+(?:[:,][^}]*)?\}", RegexOptions.Compiled);

    private readonly List<string> _tokens;
    private readonly List<(string From, string To)> _markup;
    private readonly HashSet<string> _formats;

    /// <param name="tokens">The game's tokens: kept whole in a key (a token is a hole the game fills, never a number of the text); longest first.</param>
    /// <param name="markup">The game's own markup its code replaces by the engine's, in the order <see cref="GameTokens.MarkupReplacements"/> gives.</param>
    /// <param name="formats">The literals the game's code hands to String.Format as its format, line ends as keys have them.</param>
    public GameKeys(IEnumerable<string> tokens, IEnumerable<(string From, string To)> markup, IEnumerable<string> formats)
    {
        _tokens = tokens.OrderByDescending(t => t.Length).ToList();
        _markup = markup.ToList();
        _formats = new HashSet<string>(formats, StringComparer.Ordinal);
    }

    /// <summary>The keys of the game read from what its code establishes.</summary>
    public static GameKeys Of(CodeFacts facts, IReadOnlyList<string> tokens, IReadOnlyList<(string From, string To)> markup) =>
        new(tokens, markup, facts.Calls.Where(c => c.Callee == "System.String::Format" && c.Arguments.Count > 0 && c.Arguments[0].StartsWith("literal ", StringComparison.Ordinal))
            .Select(c => LineEndings.ToLf(JsonText.Unquote(c.Arguments[0].Substring(8)))!));

    /// <summary>How many format strings the code holds: where `{0}` is a hole of String.Format.</summary>
    public int FormatCount => _formats.Count;

    /// <summary>The literals the code hands to String.Format as its format.</summary>
    public IReadOnlyCollection<string> Formats => _formats;

    /// <summary>The key of a text, trimmed as stored.</summary>
    public string Key(string text) => KeyOf(text, asWritten: false);

    /// <summary>
    /// A format string's key as the engine shows it BEFORE the game formats it: its holes braced (`{[!v*0]}`), the shape the mod
    /// reads from `{0}` written on screen.
    /// </summary>
    public string KeyAsWritten(string text) => KeyOf(text, asWritten: true);

    /// <summary>
    /// The markup replacements applied to one text — a TAG's replacements only when they leave no half of that tag in it. The code
    /// can replace a closing tag by a fixed one and its opening by a computed one, or one opening form and not another: half
    /// applied, the key would read `&lt;highlight&gt;key&lt;/color&gt;`, neither what the data holds nor what is shown. Such a text
    /// keeps the data's form.
    /// </summary>
    private string ApplyMarkup(string text)
    {
        if (_markup.Count == 0) return text;
        var skip = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in _markup.Select(p => TextChars.TagNameOf(p.From)).Where(n => n is not null).Select(n => n!).Distinct())
        {
            string t = text;
            foreach (var (from, to) in _markup)
                if (TextChars.TagNameOf(from) == name) t = t.Replace(from, to);
            if (TextChars.HoldsTag(t, name)) skip.Add(name);
        }
        foreach (var (from, to) in _markup)
            if (!(TextChars.TagNameOf(from) is { } n && skip.Contains(n))) text = text.Replace(from, to);
        return text;
    }

    private string KeyOf(string text, bool asWritten)
    {
        text = LineEndings.ToLf(text)!;
        // the game's own markup as the engine shows it, before anything reads the text
        text = ApplyMarkup(text);
        // A FORMAT's hole (`{3}`, `{0:F1}`), the convention String.Format writes: one slot, whatever the game puts in it. Each hole a
        // number of its own: a private mark BEFORE it (`{3}{0}` is two), none after — the number pass takes a `%` with its number.
        // Only in a string the code PASSES to String.Format: elsewhere `{0}` is the game's own text, shown with its braces.
        if (!asWritten && _formats.Contains(text)) text = FormatHole.Replace(text, FormatMark + "0");
        // a sign before a hole goes with its number, as the number pass takes it (`-3`, and `2-5` read `2` and `-5`)
        text = text.Replace("-" + FormatMark, FormatMark + "-");
        if (_tokens.Count == 0) return KeyChars.Trim(KeyShape.Of(text, true, out _)!.Replace(FormatMark.ToString(), ""))!;
        // each token set aside as one private-use character, no digit the number pass could take, then put back
        for (int i = 0; i < _tokens.Count; i++) text = text.Replace(_tokens[i], ((char)(0xE100 + i)).ToString());
        text = KeyShape.Of(text, true, out _)!;
        for (int i = 0; i < _tokens.Count; i++) text = text.Replace(((char)(0xE100 + i)).ToString(), _tokens[i]);
        return KeyChars.Trim(text.Replace(FormatMark.ToString(), ""))!;
    }
}

/// <summary>What the extraction hands over: the texts the game would show before it is played, in the mod's key shape.</summary>
/// <param name="Recipes">What the recipes found: the templates and lists of the names the game glues.</param>
/// <param name="Keys">Every key, ordered by its characters.</param>
/// <param name="Units">For each unit, the keys of its texts: the texts the game itself ranges together.</param>
/// <param name="Panels">For each key, the keys of the texts shown WITH it, from the scenes' tree (the smallest panel of its occurrences).</param>
/// <param name="AddedByRecipes">How many keys the recipes' entries added.</param>
/// <param name="WrittenAsFormat">How many format strings were also keyed as written, braces and all.</param>
public sealed record ExtractedTexts(RecipeReading Recipes, IReadOnlyList<string> Keys, IReadOnlyList<KeyValuePair<string, List<string>>> Units, IReadOnlyList<KeyValuePair<string, List<string>>> Panels,
                                    int AddedByRecipes, int WrittenAsFormat, IReadOnlyList<string> Notes);

/// <summary>
/// WRITING THE EXTRACTION — the texts the game shows (what the player SEES of each kept text, the holes written the mod's way),
/// the names its recipes glue, as keys; where each came from; the texts shown with each. Pure: the steps before it did the asking.
/// Port of the end of the prototype's `--hypotheses`.
/// </summary>
public static class GameExtraction
{
    /// <param name="shown">The units as they are shown, holes written (<see cref="HolesReplay.Units"/>).</param>
    /// <param name="kept">The units the routing kept, as stored: a text as stored in one of them is a text the recipes may take.</param>
    /// <param name="all">Every unit of the game (<see cref="GameUnits.Of(GameInventory)"/>), the recipes' columns are found in.</param>
    /// <param name="world">The scenes' tree; null when the game has none (no panels).</param>
    /// <param name="serialized">The values the assets hold per `Type.field` (<see cref="GameInventory.SerializedFields"/>).</param>
    public static ExtractedTexts Build(IReadOnlyList<GameUnit> shown, IReadOnlyList<GameUnit> kept, IReadOnlyList<GameUnit> all, CodeFacts facts, GameKeys keys,
                                       SceneObjects? world, IReadOnlyDictionary<string, List<string>> serialized)
    {
        var notes = new List<string>();
        var shownKeys = shown.SelectMany(u => u.Texts).Select(keys.Key).ToHashSet(StringComparer.Ordinal);

        // The names the game GLUES from its lists: combined only from values kept above as the game's text, translated like any text
        var keptRaw = kept.SelectMany(u => u.Texts).ToHashSet(StringComparer.Ordinal);
        int added = 0;
        var recipes = new GameRecipes(facts, serialized, all, shownKeys.Contains, keptRaw.Contains).Run();
        // one name, one list in the file: a template that reads a name another field already holds takes its field's full name
        var named = TemplateNames.Apart(recipes.Templates);
        recipes = recipes with { Templates = named.Templates, Renamed = named.RenamedAt };
        notes.AddRange(named.Said);
        foreach (var t in recipes.Made)
            if (shownKeys.Add(keys.Key(t))) added++;

        // A number slot in braces (`Cycle {[!v*0]}`): the game may show the braces (a text of its own, `Add {5} Max HP.`) or format
        // them away (String.Format given that text from its files, `Cycle 3`) — nothing in the text says which, so both shapes are
        // keys; the second's translation is derived from the first's, never asked
        foreach (var k in shownKeys.ToList()) if (KeyShape.Unbrace(k) is string bare && bare != k) shownKeys.Add(bare);
        // …and a string the code FORMATS may be shown before it is: a game that writes its description in stages writes the format
        // itself first, then the numbers, then their colours — each stage read back from the text shown. Both shapes here too.
        int written = 0;
        foreach (var f in keys.Formats)
            if (shownKeys.Contains(keys.Key(f)) && keys.KeyAsWritten(f) is string wk && shownKeys.Add(wk)) written++;

        var ordered = shownKeys.OrderBy(k => k, StringComparer.Ordinal).ToList();

        // where each came from: the unit and the other keys it holds
        var units = shown
            .Select(u => (u.Id, Keys: u.Texts.Select(keys.Key).Distinct().OrderBy(k => k, StringComparer.Ordinal).ToList()))
            .Where(p => p.Keys.Count > 0).GroupBy(p => p.Id)
            .Select(g => new KeyValuePair<string, List<string>>(g.Key, g.SelectMany(p => p.Keys).Distinct().ToList())).ToList();

        // …and the texts shown WITH each, from the scenes' tree: of its occurrences, the smallest panel — the other texts' keys. Texts
        // of the SAME KIND only (same component class, same field): a state machine on the same objects filled the panels with its
        // own strings.
        var panels = new List<KeyValuePair<string, List<string>>>();
        if (world != null)
        {
            var panelOf = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var order = new List<string>();
            foreach (var u in shown)
                for (int i = 0; i < u.Texts.Count; i++)
                {
                    string k = keys.Key(u.Texts[i]);
                    // a unit's path of a component's value is its field path
                    string? cls = world.ClassOf(u.Asset[i]);
                    if (cls == null) continue;
                    string field = GameInventory.Generalize(u.Path[i]);
                    string kind = cls + "|" + field;
                    bool SameKind(int a) => world.KindsOf(a).Contains(kind);
                    var around = world.Panel(u.Asset[i], SameKind)
                        .SelectMany(a => world.TextsOf(a)).Where(t => GameInventory.Generalize(t.Field) == field).Select(t => keys.Key(t.Value))
                        .Where(n => n != k).Distinct().OrderBy(n => n, StringComparer.Ordinal).ToList();
                    if (around.Count > 0 && (!panelOf.TryGetValue(k, out var was) || around.Count < was.Count))
                    {
                        if (!panelOf.ContainsKey(k)) order.Add(k);
                        panelOf[k] = around;
                    }
                }
            panels = order.Select(k => new KeyValuePair<string, List<string>>(k, panelOf[k])).ToList();
        }
        else notes.Add("the game has no scene tree: no panels");
        return new ExtractedTexts(recipes, ordered, units, panels, added, written, notes);
    }
}
