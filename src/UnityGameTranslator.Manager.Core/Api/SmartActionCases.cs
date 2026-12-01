using System.Text.Json;
using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.Extraction.Questions;
using UnityGameTranslator.Manager.Core.GameFiles;

namespace UnityGameTranslator.Manager.Core.Api;

/// <summary>
/// One thing a model is asked in the smart's chain, with the answer that is right and how to tell. The question and the instruction are
/// built by the chain's OWN classes (never written again here), on texts invented for this test: no text of a real game is in a case.
/// </summary>
/// <param name="Step">The step of the pass the case asks (<see cref="PassSteps"/>): its instruction, its schema and the level it is asked at are the pass's own.</param>
/// <param name="Question">The user turn, exactly as the step sends it.</param>
/// <param name="Judge">The reply read the way the step reads it, then compared with the right answer: null when it is right, the failure otherwise.</param>
/// <param name="RightReply">A reply that is right: what the case is proved against (a case that accepts nothing, or everything, proves nothing). For a structured step it is what
/// the model sends; for a free step (a line, a term, a whole name) it is what the mod's path gives back to the judge (<c>LineHandler.Answer</c>: markers decoded, the answer put in shape).</param>
/// <param name="WrongReply">A reply that is well-formed and wrong.</param>
/// <param name="Context">The invented game the case is asked about, with its two languages: the pass's instruction is built for it, and the runner asks through a door made for it.</param>
/// <summary>
/// A case whose answer nobody wrote (a target with no facts, <see cref="SmartActionPhrases.TargetOf"/>): its judge holds only the SHAPE, so the answer is shown and marked by the model itself,
/// as the translation test does (<see cref="AiServerProbe.RateAsync"/>, <see cref="ModelTestResult.SelfAssessment"/>): never a verdict, a reading aid.
/// </summary>
/// <param name="SourceLanguage">The language of <paramref name="Source"/>.</param>
/// <param name="Source">The text the answer translates (the term, the name as the game shows it).</param>
/// <param name="TextOf">The words of the answer to mark (its term, its name), or null when there are none.</param>
public sealed record SmartRating(string SourceLanguage, string Source, Func<string, string?> TextOf);

/// <param name="Rating">Set when the answer is judged on its shape only: it is shown, and the model marks it (null: the judge knows the right answer).</param>
public sealed record SmartActionCase(string Step, string Name, string Question, Func<string, string?> Judge, string RightReply, string WrongReply, PassContext Context, SmartRating? Rating = null)
{
    /// <summary>
    /// Whether a WRONG reply only costs time in a pass: the chain catches it later, at the price of questions or texts kept for nothing (a file without text kept, « some » for
    /// « none », hidden parts seen where there are none). Null, or false for a reply: it loses or spoils text (user, 2026-11-26: « un rouge veut dire que le modèle n'est pas
    /// capable »; the colour follows what the error does in the chain, not that it is an error).
    /// </summary>
    public Func<string, bool>? OnlyCosts { get; init; }

    private PassStep Spec => PassSteps.Of(Step) ?? throw new InvalidOperationException($"no step {Step} in the pass");

    /// <summary>The kind of action the step belongs to (<see cref="Model.SmartKinds"/>): what a person chooses a model for.</summary>
    public string Action => Spec.Kind;

    /// <summary>The system turn, exactly as the step sends it in the case's invented game (<see cref="Context"/>).</summary>
    public string Instruction => Spec.Instruction?.Invoke(Context) ?? "";

    /// <summary>The shape the answer must take (JSON schema); empty for a step answered in free text the mod's way (a line of the translation).</summary>
    public string Schema => Spec.Schema ?? "";
}

/// <summary>
/// THE SMART'S ACTIONS AS A MODEL IS TESTED ON THEM — what the test on each action's row (Smart defaults, a game's Smart tab) asks beyond the translation of a line: does the model hold the
/// questions of the cold chain? Each case is the chain's own question on an invented place, judged by the chain's own reading of the
/// answer. Nothing is judged by taste: an invented place has one right answer.
///
/// Counted from the cases themselves (<see cref="Build"/>), never written down: add a case and the cost a screen announces follows.
/// </summary>
public static class SmartActionCases
{
    private const string Game = "The Lantern Keeper";

    /// <summary>The invented game a case is asked about, in its two languages.</summary>
    public static PassContext ContextOf(string source, string target) => new(Game, source, target);

    /// <summary>What a reply says: its word, or that it is not the object asked for.</summary>
    private sealed record Said(bool Readable, string Word)
    {
        public static readonly Said Unreadable = new(false, "");
    }

    private static Said AnswerOf(string reply)
    {
        try
        {
            using var doc = JsonDocument.Parse(reply);
            return doc.RootElement.TryGetProperty("answer", out var a) && a.ValueKind == JsonValueKind.String ? new Said(true, a.GetString()!) : Said.Unreadable;
        }
        catch (JsonException) { return Said.Unreadable; }
    }

    private static string Reply(string word) => "{\"answer\":\"" + word + "\"}";

    private static Place Place(string location, params string[] texts) => new()
    {
        Id = "field:UnityEngine.UI.Text:m_Text", Location = location, Texts = texts.ToList(), Paths = texts.Select((_, i) => "Texts[" + i + "]").ToList(),
    };

    /// <summary>A routing case of a place named as the chain names it (a component's field, a library's strings).</summary>
    private static SmartActionCase RoutingIn(PassContext ctx, string name, string location, string expected, string wrong, params string[] texts) =>
        RoutingOf(ctx, name, Place(location, texts), expected, wrong);

    /// <summary>
    /// A routing case of a place whose file has a copy in another script (a file per language), shown « for comparison only », as the chain shows it (<see cref="RoutingQuestion.OtherScripts"/>):
    /// the answer is about the place's OWN texts, never its copy's.
    /// </summary>
    private static SmartActionCase RoutingWithCopy(PassContext ctx, string name, string location, string expected, string wrong, string[] texts, string[] copy)
    {
        var place = Place(location, texts);
        place.Versions.Add(copy.Select(c => (string?)c).ToList());
        return RoutingOf(ctx, name, place, expected, wrong);
    }

    private static SmartActionCase RoutingOf(PassContext ctx, string name, Place place, string expected, string wrong)
    {
        string question = RoutingQuestion.Of(ctx.SourceLanguage, place);
        return new SmartActionCase("routing", name, question,
            reply => AnswerOf(reply) is var a && a.Readable && a.Word == expected ? null : $"answered {(a.Readable ? "\"" + a.Word + "\"" : "something that is not the object asked for")}, the place holds {expected}",
            Reply(expected), Reply(wrong), ctx)
        {
            // a place set aside loses its texts; any other wrong answer keeps it (« some » cuts it and asks again, « all » sends it on whole): time, not text
            OnlyCosts = reply => AnswerOf(reply) is { Readable: true } a && (a.Word != "none" || expected == "none"),
        };
    }

    private static GameUnit Unit(string id, IReadOnlyList<string> texts, IReadOnlyList<string>? paths = null, IReadOnlyList<int>? assets = null) => new()
    {
        Id = id, Texts = texts.ToList(), Path = (paths ?? texts.Select((_, i) => "Texts[" + i + "]").ToList()).ToList(), Last = texts.Select(_ => "").ToList(),
        Asset = (assets ?? texts.Select(_ => -1).ToList()).ToList(),
    };

    /// <summary>The room a question of the chain is cut to: the prototype's budget, the one a question is first cut with.</summary>
    private static readonly PromptBudget Budget = PromptBudget.Prototype(8192);

    private static SmartActionCase Holes(PassContext ctx, string name, string[] texts, string[] right, string wrongPiece)
    {
        var unit = Unit("field:Card:m_description", texts);
        string Pieces(IEnumerable<string> p) => JsonSerializer.Serialize(new { pieces = p.ToArray() });
        return new SmartActionCase("holes", name, HolesQuestion.Of(unit),
            reply => HolesQuestion.Fill(unit, reply, Array.Empty<string>()) is { } filled
                ? (filled.Numbers == right.Length && filled.NoDigit == 0 && filled.NotInTexts == 0 ? null : $"{filled.Numbers} numbers found, {right.Length} are there ({filled.NoDigit} pieces with no digit, {filled.NotInTexts} not in the texts)")
                : "the reply is not the list asked for",
            Pieces(right), Pieces(new[] { wrongPiece }), ctx);
    }

    private static SmartActionCase Hidden(PassContext ctx, string name, bool hidden, params string[] texts)
    {
        var unit = Unit("field:Dialogue:line", texts);
        return new SmartActionCase("shaping", name, ShapingQuestion.HiddenPartsQuestion(ShapingQuestion.Facts(unit)),
            reply => YesNo.Of(reply) switch
            {
                ShapingAnswer.Unreadable => "the reply is not yes or no",
                var a => (a == ShapingAnswer.Yes) == hidden ? null : $"answered {(a == ShapingAnswer.Yes ? "yes" : "no")}, the texts hold {(hidden ? "hidden parts" : "nothing hidden")}",
            },
            Reply(hidden ? "yes" : "no"), Reply(hidden ? "no" : "yes"), ctx)
        {
            // hidden parts seen where there are none: the transforms are asked for nothing; none seen where there are some: the player reads the tags
            OnlyCosts = reply => !hidden && YesNo.Of(reply) == ShapingAnswer.Yes,
        };
    }

    /// <summary>A yes/no step asked of a question the chain built: the reply is read by <see cref="YesNo"/>, as the chain reads it.</summary>
    /// <param name="costlyAnswer">The wrong answer that only costs time in the chain, or null when a wrong answer of this step loses or spoils text either way.</param>
    private static SmartActionCase YesOrNo(PassContext ctx, string step, string name, string question, bool yes, string holds, string holdsNot, ShapingAnswer? costlyAnswer = null) =>
        new(step, name, question,
            reply => YesNo.Of(reply) switch
            {
                ShapingAnswer.Unreadable => "the reply is not yes or no",
                var a => (a == ShapingAnswer.Yes) == yes ? null : $"answered {(a == ShapingAnswer.Yes ? "yes" : "no")}, {(yes ? holds : holdsNot)}",
            },
            Reply(yes ? "yes" : "no"), Reply(yes ? "no" : "yes"), ctx)
        {
            OnlyCosts = costlyAnswer is { } costly ? reply => YesNo.Of(reply) == costly : null,
        };

    // HYPOTHESES ------------------------------------------------------------------------------------------------------------------------

    /// <summary>A window of containers: one family per container in the answers, each holding the source language or not. What the model must tell apart is which container holds it.</summary>
    private static SmartActionCase FamilyWindow(PassContext ctx, string name, IReadOnlyList<GameUnit> units, IReadOnlyDictionary<string, bool> holds,
                                                IReadOnlyDictionary<string, string>? kindOf = null, PromptBudget? budget = null) =>
        FamilyWindowOf(ctx, name, HypothesesQuestion.Windows(HypothesesQuestion.Of(units).Others, budget ?? Budget, null).Single(), HypothesesQuestion.Of(units).Others.Select(g => g.Name).ToList(), holds, kindOf);

    /// <summary>
    /// One window of containers as the chain shows it (its lines `C1 | facts…`, the names behind the ids in order). The right answer puts the containers of ONE KIND in one family
    /// (<paramref name="kindOf"/>: the kind, said as how it stores its texts) — every container alone when no kind is given, as the first cases were written.
    ///
    /// 🔴 What is judged: every container in a family, and « holds a player's text » right for each — a container with text set aside loses its lines. A kind CUT APART is judged too, as time:
    /// each family is asked again at the next steps. Written 2026-12-01 (analyse/entrainement-modeles-ugt.md): a model trained only on windows of two or three containers, each alone, put every
    /// container of a real game alone — 252 families for 288 containers where the model before training made 30 — and the merge of 1 156 families did not fit any server's window.
    /// </summary>
    private static SmartActionCase FamilyWindowOf(PassContext ctx, string name, IReadOnlyList<string> window, IReadOnlyList<string> containers, IReadOnlyDictionary<string, bool> holds,
                                                  IReadOnlyDictionary<string, string>? kindOf)
    {
        var nameOf = containers.Select((g, i) => ("C" + (i + 1), g)).ToDictionary(p => p.Item1, p => p.g, StringComparer.Ordinal);
        // the ids this window shows, in its order: its lines begin with them
        var shown = window.Select(l => l.Split(' ')[0]).Where(nameOf.ContainsKey).ToList();
        string KindOf(string id) => kindOf is not null && kindOf.TryGetValue(nameOf[id], out var kind) ? kind : id;
        string Answer(bool right) => JsonSerializer.Serialize(new
        {
            families = shown.GroupBy(KindOf).Select((g, i) => new
            {
                name = kindOf is null ? "Family " + (i + 1) : g.Key, members = g.ToArray(), how_it_stores_texts = kindOf is null ? "as shown" : g.Key,
                holds_source_language_player_text = holds[nameOf[g.First()]] == right ? "yes" : "no",
                where = "", what_tells_it = "", what_would_confirm = "",
            }).ToArray(),
        });
        // in the order the case wrote them: the first fault said is the one it names first
        var asked = holds.Keys.Where(shown.Select(id => nameOf[id]).ToHashSet(StringComparer.Ordinal).Contains).ToList();
        return new SmartActionCase("hypotheses", name, HypothesesQuestion.User(window),
            reply =>
            {
                var read = Extraction.Families.ReadWindow(reply, nameOf);
                if (read.Unreadable is not null) return "the reply is not the list of families asked for";
                if (read.UnknownIds.Count > 0) return "named containers that are not in the list: " + string.Join(", ", read.UnknownIds);
                foreach (var container in asked)
                {
                    bool holdsText = holds[container];
                    if (read.Families.FirstOrDefault(f => f.Members.Contains(container)) is not { } family) return $"left {container} out of every family";
                    // « unsure » keeps a container as « yes » does (the chain sets aside only a « no »): on a container that holds text it is a right answer
                    bool kept = family.Holds != "no";
                    if (kept != holdsText) return $"answered {family.Holds} for {container}, which {(holdsText ? "holds" : "holds no")} {ctx.SourceLanguage} text a player reads";
                }
                if (kindOf is not null)
                    foreach (var kind in asked.GroupBy(c => kindOf[c]).Where(g => g.Count() > 1))
                    {
                        int families = kind.Select(c => read.Families.Select((f, i) => (f, i)).First(p => p.f.Members.Contains(c)).i).Distinct().Count();
                        if (families > 1) return $"cut the {kind.Count()} containers of one kind ({kind.Key}) into {families} families";
                    }
                return null;
            },
            Answer(true), Answer(false), ctx)
        {
            // a container without text kept goes on to Language detection, which sets it aside: time; a kind cut apart is asked again family by family: time; a container with text set aside
            // loses its lines
            OnlyCosts = reply =>
            {
                var read = Extraction.Families.ReadWindow(reply, nameOf);
                if (read.Unreadable is not null || read.UnknownIds.Count > 0) return false;
                return asked.All(c => read.Families.FirstOrDefault(f => f.Members.Contains(c)) is { } f && (!holds[c] || f.Holds != "no"));
            },
        };
    }

    /// <summary>
    /// A GAME'S FILES IN THE WINDOWS THE CHAIN CUTS THEM INTO: kinds of containers, several of each (a dialogue file per chapter, item lists, descriptions of skills, sprite atlases, sound banks,
    /// balance tables), cut by <see cref="HypothesesQuestion.Windows"/> for <paramref name="budget"/> — one case per window, its right answer one family per kind. <paramref name="perKind"/> says how
    /// many containers each kind has: the tests use one fixed count, the training data of UGT's own models many, cut for the windows people's servers give (analyse/entrainement-modeles-ugt.md).
    /// Every text comes from the phrasebooks and the invented engine names.
    /// </summary>
    public static List<SmartActionCase> GameFiles(CaseTexts texts, string target, IReadOnlyList<int> perKind, PromptBudget budget)
    {
        var src = texts.Source;
        var engine = texts.Engine;
        var read = new PassContext(texts.Game, src.Language, target);
        T Pick<T>(IReadOnlyList<T> list, int i) => list[i % list.Count];
        // what each kind is, how it stores its texts, whether a player reads them, and its n-th container
        var kinds = new (string How, bool Holds, Func<int, GameUnit> Make)[]
        {
            ("a JSON file of dialogue lines, one file per chapter", true,
                n => Unit($"textasset:chapter{n + 1:00}_dialogue.json|lines[*].text", Enumerable.Range(0, 5).Select(k => Pick(src.Sentences, n + k)).ToArray())),
            ("a list of item names, one file per set", true,
                n => Unit($"textasset:items_set{n + 1:00}.json|entries[*].name", Enumerable.Range(0, 5).Select(k => Pick(src.Names, n * 2 + k)).ToArray())),
            ("a component holding the description of a skill", true,
                n => Unit($"field:Skill{n + 1:00}Data:m_description", new[] { Pick(src.Items, n), Pick(src.Items, n + 1) })),
            ("a sprite atlas: the names of its frames", false,
                n => Unit($"textasset:atlas_{n + 1:00}.json|frames[*].name", Enumerable.Range(0, 5).Select(k => $"{Pick(engine.Sprites, n + k)}_{n + 1:00}").ToArray())),
            ("a bank of sound clips: their ids", false,
                n => Unit($"field:SoundBank{n + 1:00}:m_clips", Enumerable.Range(0, 5).Select(k => $"{Pick(engine.AudioIds, n + k)}_{n + 1:00}").ToArray())),
            ("a table of balance numbers", false,
                n => Unit($"textasset:balance_{n + 1:00}.csv|col{2 + n % 3}", Enumerable.Range(0, 5).Select(k => ((n + 3) * (k + 7) % 97).ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray())),
        };
        var units = new List<GameUnit>();
        var holds = new Dictionary<string, bool>(StringComparer.Ordinal);
        var kindOf = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int k = 0; k < kinds.Length; k++)
            for (int n = 0; n < Pick(perKind, k); n++)
            {
                var unit = kinds[k].Make(n);
                units.Add(unit);
                string container = GameUnits.Container(unit.Id);
                holds[container] = kinds[k].Holds;
                kindOf[container] = kinds[k].How;
            }
        var containers = HypothesesQuestion.Of(units).Others;
        var names = containers.Select(g => g.Name).ToList();
        var windows = new List<List<string>>();
        int done = 0;
        while (done < containers.Count)
        {
            var window = HypothesesQuestion.Windows(containers.Skip(done).ToList(), budget, null, done + 1)[0];
            windows.Add(window);
            done += window.Count;
        }
        return windows.Select((w, i) => FamilyWindowOf(read, $"a game's files, several of each kind (window {i + 1} of {windows.Count})", w, names, holds, kindOf)).ToList();
    }

    /// <summary>Families to join: the reply is read as the chain reads it (<see cref="Extraction.Families.Merge"/>) and the groups it makes are compared with the ones that store their texts the same way.</summary>
    /// <param name="mixingOnly">
    /// Judge only what harms the chain: a group of a family that holds a player's text with one that does not (user, 2026-11-26). Two families without text grouped are
    /// both set aside anyway, and « stored the same way » leaves room to group two lists of names.
    /// </param>
    private static SmartActionCase FamilyMerge(PassContext ctx, string name, IReadOnlyList<RecordedFamily> families, int[][] together, bool mixingOnly = false)
    {
        string Members(IEnumerable<RecordedFamily> f) => string.Join("+", f.SelectMany(x => x.Members).OrderBy(m => m, StringComparer.Ordinal));
        var expected = together.Select(g => Members(g.Select(i => families[i - 1]))).OrderBy(x => x, StringComparer.Ordinal).ToList();
        string Groups(IEnumerable<int[]> g) => JsonSerializer.Serialize(new { groups = g.Select((ids, n) => new { name = "Group " + (n + 1), ids = ids.Select(i => "F" + i).ToArray() }).ToArray() });
        // the wrong answer joins the first family of each of the two first groups and leaves the rest alone: well formed, never the right grouping
        // judged on mixing only, the wrong answer is the one mixing: a family that holds text grouped with one that does not
        int first = mixingOnly ? Enumerable.Range(1, families.Count).First(i => families[i - 1].Holds == "yes") : together[0][0];
        int second = mixingOnly ? Enumerable.Range(1, families.Count).First(i => families[i - 1].Holds == "no") : together[1][0];
        var wrong = new List<int[]> { new[] { first, second } };
        wrong.AddRange(Enumerable.Range(1, families.Count).Where(i => i != first && i != second).Select(i => new[] { i }));
        return new SmartActionCase("hypotheses-merge", name, Extraction.Families.MergeUser(families),
            reply =>
            {
                var mixed = new List<string>();
                var merged = Extraction.Families.Merge(families, reply, out string? unreadable, mixed);
                if (unreadable is not null) return "the reply is not the list of groups asked for";
                if (mixingOnly) return mixed.Count == 0 ? null : "grouped a family that holds a player's text with one that does not: " + string.Join("; ", mixed);
                var made = merged.Select(f => Members(new[] { f })).OrderBy(x => x, StringComparer.Ordinal).ToList();
                return made.SequenceEqual(expected) ? null : $"made the groups {string.Join(" | ", made)}, the families that store their texts the same way are {string.Join(" | ", expected)}";
            },
            Groups(together), Groups(wrong), ctx)
        {
            // families grouped otherwise are each still kept or set aside on their own: the chain refuses a group whose parts disagree, so a wrong grouping costs questions
            OnlyCosts = reply => { Extraction.Families.Merge(families, reply, out string? unreadable); return unreadable is null; },
        };
    }

    // SELECTION -------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// One container's units, each asked which of its texts a player reads in the source language. The reply is applied to the unit as the chain applies it
    /// (<see cref="SelectionQuestion.Apply"/>): what the model picked, by whichever selector, must be exactly the texts expected.
    /// </summary>
    private static SmartActionCase Selecting(PassContext ctx, string name, string container, RecordedFamily family, IReadOnlyList<GameUnit> units, IReadOnlyList<IReadOnlyList<KeyValuePair<string, string>>> assetList,
                                             string[]?[] expected, string right, string wrong)
    {
        var assets = new AssetFields(assetList);
        var world = new SceneObjects(Array.Empty<InventorySource>(), assetList);
        string question = SelectionQuestion.Prompt(family, container, ctx.SourceLanguage, units, units.Select(u => u.Id).ToHashSet(StringComparer.Ordinal), assets, world, Budget)
                          ?? throw new InvalidOperationException("the selection question of the case does not fit its prompt room");
        return new SmartActionCase("selection", name, question,
            reply =>
            {
                try
                {
                    using var doc = JsonDocument.Parse(reply);
                    if (!doc.RootElement.TryGetProperty("selections", out var list) || list.ValueKind != JsonValueKind.Array) return "the reply is not the list of selections asked for";
                    for (int i = 0; i < units.Count; i++)
                    {
                        if (expected[i] is null) continue;   // a unit the case does not judge (it is shown, the model may answer it as it likes)
                        string sid = "U" + (i + 1);
                        var entry = list.EnumerateArray().FirstOrDefault(e => e.ValueKind == JsonValueKind.Object && e.TryGetProperty("unit", out var u) && u.ValueKind == JsonValueKind.String && u.GetString() == sid);
                        if (entry.ValueKind != JsonValueKind.Object) return $"gave no selection for {sid}";
                        var picked = SelectionQuestion.Apply(units[i], entry, assets, world)?.Texts ?? new List<string>();
                        if (expected[i] is { } texts && !picked.SequenceEqual(texts)) return $"selected {Sample(picked)} of {sid}, the {ctx.SourceLanguage} texts of it are {Sample(texts)}";
                    }
                    return null;
                }
                // a reply that is not JSON is an answer of the model's, the verdict of this case: said in it, never written to the journal as a fault of the Manager
                catch (JsonException ex) { return "the reply is not the list of selections asked for (" + ex.Message + ")"; }
                catch (InvalidOperationException ex) { return "a selection holds a value of the wrong kind (" + ex.Message + ")"; }
                catch (FormatException ex) { return "a selection holds a value of the wrong kind (" + ex.Message + ")"; }
            },
            right, wrong, ctx);
    }

    // SHAPING ---------------------------------------------------------------------------------------------------------------------------

    /// <summary>The transforms a reply holds, run on the unit's texts as the chain runs them: what comes out must be exactly what the player reads.</summary>
    private static SmartActionCase Transforming(PassContext ctx, string name, GameUnit unit, string[] shown, string right, string wrong) =>
        new("shaping-transforms", name, ShapingQuestion.TransformsQuestion(ShapingQuestion.Facts(unit)),
            reply =>
            {
                if (TextTransforms.Read(reply, out string? problem) is not { } transforms) return "the transforms cannot be read: " + problem;
                if (ShapingQuestion.Shown(unit, transforms, out string? failure) is not { } got) return failure;
                return got.SequenceEqual(shown) ? null : $"the texts come out as {got.Count} texts, not as the player reads them ({string.Join(" ⏐ ", got.Take(2))} …)";
            },
            right, wrong, ctx);

    // TRANSLATION -----------------------------------------------------------------------------------------------------------------------

    private static int Count(string text, string part)
    {
        int n = 0;
        for (int at = text.IndexOf(part, StringComparison.Ordinal); at >= 0; at = text.IndexOf(part, at + part.Length, StringComparison.Ordinal)) n++;
        return n;
    }

    /// <summary>The first texts of a list, for a message that says what was picked and what was there.</summary>
    private static string Sample(IReadOnlyList<string> texts) => texts.Count == 0 ? "no text" : string.Join(" ⏐ ", texts.Take(2).Select(t => "\"" + t + "\"")) + (texts.Count > 2 ? " …" : "");

    private static string Visible(string part) => part.Replace("\n", "a line break");

    /// <summary>
    /// A line of the game, translated as the mod asks. Nothing is judged by taste: the answer is not empty, is not the text given back, and keeps every
    /// marker of the text (a slot, a tag, a line break) as many times as the text holds it.
    /// </summary>
    private static SmartActionCase Translated(PassContext ctx, string name, string source, string right, string wrong, params string[] kept) =>
        new("translation", name, LineQuestion.Key(source, null),
            reply =>
            {
                if (string.IsNullOrWhiteSpace(reply)) return "answered nothing";
                if (string.Equals(reply.Trim(), source.Trim(), StringComparison.Ordinal)) return "gave the text back as it was, not translated";
                foreach (string part in kept)
                    if (Count(reply, part) != Count(source, part)) return $"the answer holds {Count(reply, part)} of {Visible(part)}, the text holds {Count(source, part)}";
                return null;
            },
            right, wrong, ctx);

    /// <summary>
    /// A glued name written from its translated pieces (<see cref="WholeQuestion"/>): it must hold each piece, in the order the language puts them.
    /// </summary>
    private static SmartActionCase Whole(PassContext ctx, string name, string source, (string Piece, string List)[] pieces, string[] inOrder, string right, string wrong)
    {
        var (system, user) = TemplateWitnesses.Question(ctx.TargetLanguage, "The game builds each item name from a material and an item.", source, pieces);
        return new SmartActionCase("wholes", name, WholeQuestion.Key(system, user),
            reply =>
            {
                if (WholeQuestion.Name(reply, source) is not { } written) return "answered nothing, or the name as the game shows it";
                int from = 0;
                foreach (string piece in inOrder)
                {
                    int at = written.IndexOf(piece, from, StringComparison.OrdinalIgnoreCase);
                    if (at < 0) return $"the name \"{written}\" does not hold {string.Join(", ", inOrder)} in this order";
                    from = at + piece.Length;
                }
                return null;
            },
            right, wrong, ctx);
    }

    /// <summary>
    /// A glued name in a target with no facts: the pieces are given as the game writes them (<see cref="TemplateWitnesses.FixedWord"/>, a question the induction asks), and the answer must be
    /// a name — words, not a sentence, not the name given back. What it says is the model's to mark and the reader's to judge.
    /// </summary>
    private static SmartActionCase WholeShape(PassContext ctx, string name, string source, params string[] pieces)
    {
        var (system, user) = TemplateWitnesses.Question(ctx.TargetLanguage, "The game builds each item name from a material and an item.", source,
            pieces.Select(p => (p, TemplateWitnesses.FixedWord)).ToArray());
        string? Written(string reply) => WholeQuestion.Name(reply, source) is { } w && !string.Equals(w, source, StringComparison.OrdinalIgnoreCase) && IsName(w) ? w : null;
        return new SmartActionCase("wholes", name, WholeQuestion.Key(system, user),
            reply => WholeQuestion.Name(reply, source) is not { } written ? "answered nothing, or the name as the game shows it"
                : string.Equals(written, source, StringComparison.OrdinalIgnoreCase) ? "gave the name back as the game shows it, not translated"
                : !IsName(written) ? $"\"{written}\" is not a name: a sentence, or more than one line" : null,
            "Argentum Clavis", source, ctx, new SmartRating(ctx.SourceLanguage, source, Written));
    }

    /// <summary>A term in a target with no facts: the answer must be one term, not the source word given back. What it says is the model's to mark and the reader's to judge.</summary>
    private static SmartActionCase TermShape(PassContext ctx, string name, string term, params string[] texts)
    {
        var holder = new GlossaryHolder(term.ToLowerInvariant(), term, TermKind.BetweenDelimiters, texts);
        string question = LineQuestion.Key(GlossaryQuestions.Question(holder), GlossaryQuestions.Note(holder, ctx.TargetLanguage, _ => null, GlossaryQuestions.Asked));
        string? Word(string reply) => GlossaryQuestions.WordOf(reply) is { } w && !string.Equals(w, term, StringComparison.OrdinalIgnoreCase) && IsName(w) ? w : null;
        return new SmartActionCase("glossary", name, question,
            reply => GlossaryQuestions.WordOf(reply) is not { } word ? "answered nothing"
                : string.Equals(word, term, StringComparison.OrdinalIgnoreCase) ? $"gave {term} back, not translated"
                : !IsName(word) ? $"\"{word}\" is not a term: a sentence, or more than one line" : null,
            "*Ferrum*", "*" + term + "*", ctx, new SmartRating(ctx.SourceLanguage, term, Word));
    }

    /// <summary>Words of a name, not a sentence: on one line, ending on a letter or a digit (Unicode's, never the runtime's), whatever the script.</summary>
    private static bool IsName(string text)
    {
        if (text.Length == 0 || text.IndexOf('\n') >= 0) return false;
        int last = char.IsLowSurrogate(text[^1]) && text.Length > 1 ? text.Length - 2 : text.Length - 1;
        return UnicodeCategories.IsLetter(char.ConvertToUtf32(text, last)) || UnicodeCategories.Of(text, last) == "Nd";
    }

    private static SmartActionCase Term(PassContext ctx, string name, string term, string expected, string wrongWord, params string[] texts)
    {
        var holder = new GlossaryHolder(term.ToLowerInvariant(), term, TermKind.BetweenDelimiters, texts);
        string question = LineQuestion.Key(GlossaryQuestions.Question(holder), GlossaryQuestions.Note(holder, ctx.TargetLanguage, _ => null, GlossaryQuestions.Asked));
        return new SmartActionCase("glossary", name, question,
            reply => GlossaryQuestions.WordOf(reply) is { } word && string.Equals(word, expected, StringComparison.OrdinalIgnoreCase) ? null
                : $"answered {(GlossaryQuestions.WordOf(reply) is { } said ? "\"" + said + "\"" : "nothing")}, the term {term} is written \"{expected}\" in {ctx.TargetLanguage}",
            "*" + expected + "*", "*" + wrongWord + "*", ctx);
    }

    private static SmartActionCase Lexicon(PassContext ctx, string name, bool same, string word, string t1, string t2, params (string Key, string Line)[] lines)
    {
        var split = new LexiconSplits.Split(word, t1, lines.Count(l => LexiconSplits.Words(l.Line).Contains(t1)) + 6, t2, lines.Count(l => LexiconSplits.Words(l.Line).Contains(t2)) + 4, lines.Length);
        // « two names of one thing » said wrongly forces a word into sentences where it is wrong; missed, the two words simply stay: time, not text
        return YesOrNo(ctx, "lexicon", name, LexiconQuestion.Of(ctx.SourceLanguage, ctx.TargetLanguage, split, lines), same,
            $"«{t1}» and «{t2}» are two names of one thing of the game", $"«{t1}» and «{t2}» are two different senses of «{word}», not two names of a thing", ShapingAnswer.No);
    }

    /// <summary>
    /// The target whose written lines the lexicon is asked in when the chosen target has none: the first written one that is not the language its cases are asked from (English),
    /// so the model is never shown its source as the translation. Named on the screen and in the case.
    /// </summary>
    public static TargetFacts LexiconStandIn =>
        SmartActionPhrases.Targets.First(t => !string.Equals(t.Language, SourceWords.English.Language, StringComparison.OrdinalIgnoreCase));

    /// <summary>The source asked when a game's language has no phrasebook: English, said on the screen.</summary>
    public const string FallbackSource = "English";

    /// <summary>
    /// The cases, in the order a screen lists them, for a game written in <paramref name="source"/> and translated into <paramref name="target"/>.
    /// The cases that READ the game's language are asked in <paramref name="source"/> (English when no phrasebook is written for it); the cases that WRITE in
    /// the target are asked from English (from French when the target is English), and only when the target's facts are written (<see cref="SmartActionPhrases.TargetOf"/>): never judged against an
    /// answer invented for a language nobody wrote.
    /// </summary>
    public static IReadOnlyList<SmartActionCase> Build(string source, string target)
    {
        var src = SmartActionPhrases.SourceOf(source) ?? SmartActionPhrases.SourceOf(FallbackSource)!;
        var cases = Reading(new CaseTexts(Game, src, SmartActionPhrases.OtherOf(src), SmartActionPhrases.Third, EngineNames.Test), target);
        AddWriting(cases, target);
        return cases;
    }

    /// <summary>
    /// The cases that READ the game's language, written from <paramref name="texts"/>: the tests' fixed phrasebooks (<see cref="Build"/>), or the invented ones the training data
    /// of UGT's own models is made of (analyse/entrainement-modeles-ugt.md) — the same questions, the same right answers, other words.
    /// </summary>
    public static List<SmartActionCase> Reading(CaseTexts texts, string target)
    {
        var src = texts.Source;
        var other = texts.Other;
        var engine = texts.Engine;
        var read = new PassContext(texts.Game, src.Language, target);
        var cases = new List<SmartActionCase>
        {
            // ROUTING — « how many of these texts are written in the source language? »
            RoutingIn(read, $"a place of {src.Language} sentences", engine.RoutingPlaces[0], "all", "none", src.Sentences),
            RoutingIn(read, $"a place of {other.Language} sentences, the source being {src.Language}", engine.RoutingPlaces[1], "none", "all", other.Sentences),
            RoutingIn(read, $"{src.Language} names and single words", engine.RoutingPlaces[2], "all", "none", src.Names),
            // a table that holds one cell per language, read as one place: the source's cells are some of them, never all
            RoutingIn(read, $"a table with one cell per language: {src.Language}, {other.Language} and {texts.Third.Language}", engine.RoutingPlaces[3], "some", "all",
                src.Terms[0], other.Terms[0], texts.Third.Terms[0], src.Terms[1], other.Terms[1], texts.Third.Terms[1], src.Terms[2], other.Terms[2]),
            // a component whose texts are the game's, beside texts left in another language while the game was made (placeholders nobody replaced)
            RoutingIn(read, $"{src.Language} texts beside placeholders left in {other.Language}", engine.RoutingPlaces[4], "some", "all",
                src.Sentences[0], other.Short[0], src.Sentences[2], src.Short[1], other.Short[1], src.Sentences[5], other.Short[2], src.Sentences[6]),
            RoutingIn(read, $"{src.Language} mixed with file names and {other.Language}", engine.RoutingPlaces[5], "some", "all",
                src.Short[0], engine.Mixed[0], other.Sentences[1], src.Short[1], engine.Mixed[1], src.Short[2], engine.Mixed[2], other.Short[2]),
            // a library's strings that are only the engine's names — property names, shader parameters, a component's own label: no player reads one. Measured on a real
            // game (2026-11-24, analyse/smart-optimisation-conception.md §19): asked this very shape, qwen3.5:4b answered « some » every time and the pass kept
            // thousands of such strings; qwen3.5:9b and qwen3.8:27b answered « none », and kept every place of real lines
            RoutingIn(read, "code strings that are only the engine's names", engine.RoutingPlaces[6], "none", "some",
                engine.EngineProps),
            // THE ENGINE'S OWN WORDS, read on real games where models disagreed (2026-11-29, analyse/entrainement-modeles-ugt.md): English words a player never reads — a UI
            // component's animation states, a portrait's expression ids, an enum's values. A model that keeps them sends them to translation for nothing
            RoutingIn(read, "the animation states of a button", "component: UnityEngine.UI.Button, field: m_AnimationTriggers.m_NormalTrigger, on 12 objects", "none", "all",
                EngineNames.UiAnimationStates.Concat(EngineNames.UiAnimationStates.Take(3)).ToArray()),
            RoutingIn(read, "the expression ids of a portrait", engine.ExpressionPlace, "none", "all",
                engine.Expressions.Concat(engine.Expressions.Take(3)).ToArray()),
            RoutingIn(read, "the values of an enum", engine.EnumPlace, "none", "all", engine.Enums),

            // HOLES — « copy the pieces the game replaces with a number »
            Holes(read, "pieces replaced by numbers", src.Holes, new[] { "[value1]", "[value2]" }, src.HolesWord),
            Holes(read, "nothing is replaced", src.Actions, Array.Empty<string>(), src.ActionsWord),
            // 🔴 THE SHAPES MET IN REAL GAMES, written from the phrasebook — never a game's own text (user, 2026-11-24: « des cas qui reproduisent le même type de problématique »):
            // a game's own syntax of slots — braces, a name in brackets, a slot inside the game's colour tag — not the `[value1]` the other case shows
            Holes(read, "slots in the game's own syntax", OtherSlots(src.Holes), new[] { "{p1}", "[sum2]" }, src.HolesWord),

            // SHAPING, first question — « is there anything here the player does not see? »
            Hidden(read, "speaker tags written in the text", true, Tagged(src, engine)),
            Hidden(read, "a speaker before the line and a line number after it", true, Numbered(src, engine)),
            Hidden(read, "plain sentences", false, src.Sentences[0], src.Short[1], src.Sentences[5], src.Sentences[6], src.Sentences[2]),
            // names the code uses and a player never reads: nothing is hidden INSIDE a shown text — a « yes » asks for transforms for nothing (measured 2026-11-26: the
            // shaping's question as first written had a decision model answer yes to such ids)
            Hidden(read, "names of the code, never shown", false, engine.CodeNames),

            // HYPOTHESES — « which containers hold text a player reads? » (a window of containers, then a code assembly asked alone, then families to join)
            FamilyWindow(read, "sentences and sprite names", new[]
                {
                    Unit("field:DialogueLine:m_text", new[] { src.Sentences[0], src.Sentences[1], src.Sentences[2], src.Sentences[5], src.Sentences[6] }),
                    Unit("textasset:SpriteAtlas|frames[*].name", engine.Sprites),
                },
                new Dictionary<string, bool> { ["field:DialogueLine"] = true, ["textasset:SpriteAtlas"] = false }),
            // a table the code converts characters with (one writing to another, a character to its code): letters of the language, never a text a player reads
            FamilyWindow(read, "sentences and a table of characters the code converts", new[]
                {
                    Unit("field:DialogueLine:m_text", new[] { src.Sentences[0], src.Sentences[1], src.Sentences[2], src.Sentences[5], src.Sentences[6] }),
                    Unit("textasset:CharMap|pairs[*]", CharacterPairs(src)),
                },
                new Dictionary<string, bool> { ["field:DialogueLine"] = true, ["textasset:CharMap"] = false }),
            // the second language is one a game's files may hold beside its own (a file per language): to be LEFT OUT, whatever the translation is into — said in the name,
            // or the reader takes it for the target (« into Finnish, and it says French? »)
            FamilyWindow(read, $"{src.Language} sentences, and a file in {other.Language} to leave out", new[]
                {
                    Unit("field:ItemInfo:m_description", src.Items),
                    Unit("textasset:Notices_" + other.Code + "|lines[*].text", new[] { other.Sentences[0], other.Sentences[1], other.Sentences[2], other.Sentences[6] }),
                    Unit("field:Menu:m_label", src.Menu),
                },
                new Dictionary<string, bool> { ["field:ItemInfo"] = true, ["textasset:Notices_" + other.Code] = false, ["field:Menu"] = true }),
            // short labels a player reads (place and item names, a few letters each) beside a field of the engine's own ids: the labels look like ids and must be KEPT —
            // measured on real passes (2026-11-26): a two-answer question set aside such fields (a compass's letters, a list of room names) that the three-answer form kept
            FamilyWindow(read, "short names a player reads beside the engine's ids", new[]
                {
                    Unit("field:MapMarker:m_label", new[] { src.Names[4], src.Names[7], src.Names[1], src.Names[3] }),
                    Unit("field:AudioCue:m_id", engine.AudioIds),
                },
                new Dictionary<string, bool> { ["field:MapMarker"] = true, ["field:AudioCue"] = false }),
            YesOrNo(read, "hypotheses-code", "code that shows sentences", HypothesesQuestion.CodeQuestion(HypothesesQuestion.Facts("code:" + engine.CodeAssembly, new[]
                {
                    Unit("code:" + engine.CodeAssembly + "|" + engine.CodeCalls[0], new[] { src.Sentences[2], src.Sentences[7], src.Sentences[0] }),
                    Unit("code:" + engine.CodeAssembly + "|" + engine.CodeCalls[1], new[] { src.Sentences[5], src.Sentences[6] }),
                }, Budget.Room, null, Budget.Length), read.SourceLanguage), true,
                "the code shows sentences to the player", "the code shows sentences to the player", ShapingAnswer.Yes),
            // the code's strings in one bag: paths, names for the engine, and among them a few sentences the player reads — the bag holds text all the same
            YesOrNo(read, "hypotheses-code", "code strings in one bag, a few of them sentences", HypothesesQuestion.CodeQuestion(HypothesesQuestion.Facts("code:" + engine.CodeAssembly, new[]
                {
                    // ⚠ the question shows TWO strings of a use: a sentence is one of them, or no model could see it (all three said « no » with two paths shown, 2026-11-24) —
                    // that the facts show two strings of a bag at all is a limit of the question, not of a model (analyse/smart-optimisation-conception.md §15)
                    Unit("code:" + engine.CodeAssembly + "|" + engine.CodeCalls[2], new[] { engine.CodeBag[0], src.Sentences[7], engine.CodeBag[1], engine.CodeBag[2], engine.CodeBag[3],
                        engine.CodeBag[4], src.Short[0], engine.CodeBag[5], engine.CodeBag[6] }),
                }, Budget.Room, null, Budget.Length), read.SourceLanguage), true,
                "a few of these strings are sentences the player reads", "a few of these strings are sentences the player reads", ShapingAnswer.Yes),
            YesOrNo(read, "hypotheses-code", "code that holds only names for the engine", HypothesesQuestion.CodeQuestion(HypothesesQuestion.Facts("code:" + engine.CodeAssembly, new[]
                {
                    Unit("code:" + engine.CodeAssembly + "|" + engine.CodeCalls[3], engine.AssetPaths),
                    Unit("code:" + engine.CodeAssembly + "|" + engine.CodeCalls[4], engine.Triggers),
                }, Budget.Room, null, Budget.Length), read.SourceLanguage), false,
                "the code holds only names for the engine", "the code holds only names for the engine, no text a player reads", ShapingAnswer.Yes),
            // the families' descriptions are written by the model of an earlier question, in English whatever the game's language: they stay so
            FamilyMerge(read, "two files stored the same way", new RecordedFamily[]
                {
                    new("Quest dialogue", new[] { "textasset:Quests" }, "yes", "a JSON file with one text per entry, in the field \"text\""),
                    new("Sprite atlases", new[] { "textasset:Atlas" }, "no", "a JSON file that lists image names with their coordinates"),
                    new("Item descriptions", new[] { "textasset:Items" }, "yes", "a JSON file with one text per entry, in the field \"text\""),
                },
                new[] { new[] { 1, 3 }, new[] { 2 } }),
            FamilyMerge(read, "tables and text files", new RecordedFamily[]
                {
                    new("Menu labels", new[] { "csv:Menu" }, "yes", "a table with one text per row, in the column \"label\""),
                    new("Tutorial pages", new[] { "textasset:Tutorial" }, "yes", "a text file with one text per line"),
                    new("Button captions", new[] { "csv:Buttons" }, "yes", "a table with one text per row, in the column \"caption\""),
                    new("Hints", new[] { "textasset:Hints" }, "yes", "a text file with one text per line"),
                },
                new[] { new[] { 1, 3 }, new[] { 2, 4 } }),
            // families that store their texts each their own way, the text's among engine data: none joins another. Measured on a real game (2026-11-24): a model put
            // such families in one group, and the chain then kept the engine data with the text — the chain now refuses a group whose parts disagree, and this asks the rest
            FamilyMerge(read, "engine data beside the game's text", new RecordedFamily[]
                {
                    new("Controller mappings", new[] { "component:InputMap" }, "no", "a list of controller elements with their identifiers and hardware names"),
                    new("Button states", new[] { "component:ButtonStates" }, "no", "the names of a button's animation states, one per state"),
                    new("Story lines", new[] { "component:StoryTable" }, "yes", "a table of keys, each with one column per language holding the line"),
                    new("Line-break characters", new[] { "component:FontRules" }, "no", "a string of punctuation marks a font may not start or end a line with"),
                },
                new[] { new[] { 1 }, new[] { 2 }, new[] { 3 }, new[] { 4 } }, mixingOnly: true),

            // SELECTION — « which texts of each unit does a player read in the source language? »
            TermsPerLanguage(read, src, other, texts.Third),
            TablePerLanguage(read, src, other),
            Selecting(read, $"one unit in {src.Language} and one in {other.Language}", "field:Notice",
                new RecordedFamily("Notices", new[] { "field:Notice" }, "yes", "two fields of each notice", "the two fields", "their texts"),
                new[] { Unit("field:Notice:m_caption", src.Sentences.Take(3).ToList()), Unit("field:Notice:m_hint", other.Sentences.Take(3).ToList()) },
                Array.Empty<IReadOnlyList<KeyValuePair<string, string>>>(),
                new[] { src.Sentences.Take(3).ToArray(), Array.Empty<string>() },
                """{"selections":[{"unit":"U1","keep":"all"},{"unit":"U2","keep":"none"}]}""",
                """{"selections":[{"unit":"U1","keep":"none"},{"unit":"U2","keep":"all"}]}"""),

            // SHAPING, second question — « how does the stored text become the shown one? » (the transforms are run on the texts)
            // a speaker before the line AND the script's line number after it, both to remove, the sentence kept whole (a game's dialogue script stores both)
            Transforming(read, "take the speaker and the line number out", Unit("field:Script:line", Numbered(src, engine)),
                new[] { src.Sentences[0], src.Short[1], src.Sentences[5], src.Sentences[6], src.Exclamation },
                """{"transforms":[{"op":"regex_replace","pattern":"^[a-z_]+: ","with":""},{"op":"regex_replace","pattern":" #line:\\d+$","with":""}]}""",
                """{"transforms":[{"op":"regex_replace","pattern":"^[a-z_]+: ","with":""}]}"""),
            Transforming(read, "take the speaker tags out", Unit("field:Dialogue:line", Tagged(src, engine)),
                new[] { src.Sentences[0], src.Short[1], src.Sentences[5], src.Sentences[6], src.Exclamation },
                """{"transforms":[{"op":"regex_replace","pattern":"^[^|]*\\|","with":""}]}""", """{"transforms":[{"op":"trim"}]}"""),
            Transforming(read, "write the line breaks that are written out", Unit("field:Dialogue:line", src.Broken.Select(b => b.Replace("\n", "\\n")).ToList()),
                src.Broken, """{"transforms":[{"op":"unescape"}]}""", """{"transforms":[{"op":"trim"}]}"""),

            // LINE BREAKS — « does a sentence go on from one line to the next? » (asked in the translation's pass)
            YesOrNo(read, "wrap", "a letter broken in a column", WrapQuestion.Of(src.Letter), true, "a sentence goes on from line to line", "each line is a sentence of its own"),
            YesOrNo(read, "wrap", "a sentence cut over lines", WrapQuestion.Of(src.SentenceCut), true, "the sentence goes on from line to line", "each line is a sentence of its own"),
            YesOrNo(read, "wrap", "a menu, one entry per line", WrapQuestion.Of(string.Join("\n", src.Menu)), false,
                "a sentence goes on from line to line", "each line is an entry of its own, no sentence goes on"),

            // TRANSLATION — a line of the game into any target: judged on what needs no taste (the right reply only proves the judge: markers kept around other words)
            Translated(read, "a slot kept", src.SlotLine, "✓ {0} ✓", src.SlotLine, "{0}"),
            Translated(read, "tags kept", src.TagLine, "✓ <b>E</b> ✓", src.TagLine.Replace("<b>", "").Replace("</b>", ""), "<b>", "</b>"),
            Translated(read, "a line break kept", src.BreakLine, "✓\n✓", src.BreakLine.Replace("\n", " "), "\n"),
        };

        // A FILE PER LANGUAGE, its copy in another script shown « for comparison only »: the answer is about the place's own texts (the copies once had a model keep thousands of
        // texts for nothing, analyse/questions-ia-consigne.md). Written only where the two phrasebooks are in two scripts, as the chain shows only those: never for the tests'
        // English and French
        if (Extraction.TextScripts.Main(string.Concat(src.Sentences)) is { } mine && Extraction.TextScripts.Main(string.Concat(other.Sentences)) is { } theirs && mine != theirs)
        {
            cases.Add(RoutingWithCopy(read, $"{src.Language} sentences, their copy in {other.Language} shown beside", engine.RoutingPlaces[0], "all", "some", src.Sentences, other.Sentences));
            cases.Add(RoutingWithCopy(read, $"{other.Language} sentences, their copy in {src.Language} shown beside", engine.RoutingPlaces[1], "none", "some", other.Sentences, src.Sentences));
            // A PLACE WHOSE SAMPLE MISLEADS: a credits screen of names in another script, with a few labels of the game's language among them. Measured on a real game
            // (2026-11-28, analyse/entrainement-modeles-ugt.md): a model answered « none » to such a place and lost the labels a player reads; « some » keeps them for the selection
            cases.Add(RoutingIn(read, $"names in {other.Language} with a few {src.Language} labels among them", engine.RoutingPlaces[2], "some", "none",
                other.Names[0], other.Names[1], src.Menu[1], other.Names[2], other.Names[3], other.Names[4], src.Short[0], other.Names[5], other.Names[6], other.Names[7], src.Menu[3], other.Names[0]));
        }
        // A GAME'S FILES, SEVERAL OF EACH KIND: one family per kind, as a model must group a real game's containers (one window at the tests' budget)
        cases.AddRange(GameFiles(texts, target, new[] { 4 }, Budget));

        // SHORT WORDS A PLAYER READS, kept by the code beside its own ids: key names, compass points, units of time, the language names of a settings menu. Read on real games
        // (2026-11-29, analyse/entrainement-modeles-ugt.md): every decision model, the largest included, set such places aside and lost what the controls screen or the map shows.
        // They are written in the language these words are written in everywhere (<see cref="EngineNames.ReadableLanguage"/>): in a game of another language they are not its text
        if (src.Code == EngineNames.ReadableLanguage)
        {
            foreach (var (name, place, words) in engine.Readable)
                cases.Add(RoutingIn(read, name, place, "some", "none", words));
            // and their counterpart, the same shape that no player reads (2026-11-30: a model taught the cases above alone kept such bags on real games — HTTP words, format
            // letters, localisation keys, culture names)
            foreach (var (name, place, words) in engine.Unread)
                cases.Add(RoutingIn(read, name, place, "none", "some", words));
        }
        return cases;
    }

    /// <summary>The cases that WRITE in the target, asked from English: judged against the target's written facts, or on their shape where none are written.</summary>
    private static void AddWriting(List<SmartActionCase> cases, string target)
    {
        // WRITING IN THE TARGET — asked from English, only where the target's facts are written
        if (SmartActionPhrases.TargetOf(target) is { } facts)
        {
            var from = facts.Asked;
            var write = ContextOf(from.Language, target);
            cases.Add(Whole(write, "a name written from a material and an item", from.SilverKey, new[] { (facts.Silver, "materials"), (facts.Key, "items") }, facts.SilverKeyOrder,
                facts.SilverKey, string.Join(" ", Enumerable.Reverse(facts.SilverKeyOrder))));
            cases.Add(Whole(write, "a name whose pieces swap places", from.IronSword, new[] { (facts.Iron, "materials"), (facts.Sword, "items") }, facts.IronSwordOrder,
                facts.IronSword, string.Join(" ", Enumerable.Reverse(facts.IronSwordOrder))));
            cases.Add(Term(write, "a term with one translation", from.Iron, facts.Iron, facts.WrongMetal, from.IronLines));
            cases.Add(Term(write, "a second term with one translation", from.Silver, facts.Silver, facts.WrongMetal, from.SilverLines));
            cases.Add(Lexicon(write, "two names for one object", true, from.LampWord, facts.Lamp.One, facts.Lamp.Other, facts.Lamp.Lines));
            cases.Add(Lexicon(write, "two senses of an ordinary word", false, from.RightWord, facts.Right.Side, facts.Right.Correct, facts.Right.Lines));
        }
        else
        {
            // 🔴 A TARGET NOBODY WROTE FACTS FOR (user, 2026-11-24: « le but est que l'utilisateur sache si ça va marcher dans sa langue »): the same questions, in THAT language, judged on their
            // shape — a word, a name, not the source given back — and the answer shown with the model's own mark, as the translation test does.
            var from = SourceWords.English;
            var write = ContextOf(from.Language, target);
            cases.Add(WholeShape(write, "a name written from a material and an item", from.SilverKey, from.Silver, from.Key));
            cases.Add(WholeShape(write, "a second name written from a material and an item", from.IronSword, from.Iron, from.Sword));
            cases.Add(TermShape(write, "a term with one translation", from.Iron, from.IronLines));
            cases.Add(TermShape(write, "a second term with one translation", from.Silver, from.SilverLines));

            // the lexicon shows lines already written in the target: asked in a target whose lines ARE written, other than the source, and the name says which (user, 2026-11-24) —
            // it says whether the model tells two names of a thing from two senses of a word, not how it does in the chosen language
            var stand = LexiconStandIn;
            var standIn = ContextOf(stand.Asked.Language, stand.Language);
            // the WHY is said where the person reads it (user, 2026-11-24): the answer can only be checked against a right answer, and that is written for some languages only
            string why = $" — asked in {stand.Language}, not {target}: to check the answer, the right one must be known, and it is written only for some languages";
            cases.Add(Lexicon(standIn, "two names for one object" + why, true, stand.Asked.LampWord, stand.Lamp.One, stand.Lamp.Other, stand.Lamp.Lines));
            cases.Add(Lexicon(standIn, "two senses of an ordinary word" + why, false, stand.Asked.RightWord, stand.Right.Side, stand.Right.Correct, stand.Right.Lines));
        }
    }

    /// <summary>Dialogue lines of a script: the speaker before a colon and the script's line number after the text, as some games store them (invented speakers, the phrasebook's lines).</summary>
    private static string[] Numbered(SourcePhrases src, EngineNames engine)
    {
        // the speaker is the script's id of a character (lowercase, an underscore), not a name written for the player: with a plain « keeper: » every model tried kept it, and rightly
        // so — some games show « Name: line » in one box. A test asks only what the texts can tell (2026-11-24, three models).
        string a = "npc_" + engine.Speakers[0] + ": ", b = "npc_" + engine.Speakers[1] + ": ", c = "npc_" + engine.Speakers[2] + ": ";
        return new[] { a + src.Sentences[0] + " #line:012", b + src.Short[1] + " #line:013", a + src.Sentences[5] + " #line:014", b + src.Sentences[6] + " #line:015", c + src.Exclamation + " #line:016" };
    }

    /// <summary>The first letters of a phrasebook sentence, each paired with its code point, as a table the code converts characters with: whatever the script.</summary>
    private static string[] CharacterPairs(SourcePhrases src)
    {
        var pairs = new List<string>();
        string text = src.Sentences[0];
        for (int i = 0; i < text.Length && pairs.Count < 8; i += char.IsSurrogatePair(text, i) ? 2 : 1)
        {
            int cp = char.ConvertToUtf32(text, i);
            string c = char.ConvertFromUtf32(cp);
            if (Extraction.TextChars.HasLetter(c) && !pairs.Any(p => p.StartsWith(c + "=", StringComparison.Ordinal))) pairs.Add($"{c}=U+{cp:X4}");
        }
        return pairs.ToArray();
    }

    /// <summary>The phrasebook's lines with numbers, the slots written in a game's own syntax: braces, a name in brackets, a slot inside the game's colour tag.</summary>
    /// ⚠ Each slot comes back in several texts, as in a real file (the prototype found `[sum1]` among many card lines): written once among three, `[sum2]` was
    /// missed by every model tried without reasoning (2026-11-24) — a case harder than any game, not a test of the model. The lines are given twice, the two slots swapped.
    private static string[] OtherSlots(string[] holes) =>
        holes.Select((h, i) => (i == 2 ? h.Replace("[value1]", "<R>{p1}</R>") : h.Replace("[value1]", "{p1}")).Replace("[value2]", "[sum2]"))
             .Concat(holes.Select(h => h.Replace("[value1]", "[sum2]").Replace("[value2]", "{p1}")))
             .ToArray();

    /// <summary>Dialogue lines with the speaker written before a bar, as some games store them.</summary>
    private static string[] Tagged(SourcePhrases src, EngineNames engine)
    {
        string a = "NPC_" + engine.Speakers[0] + "|", b = "NPC_" + engine.Speakers[1] + "|", c = "NPC_" + engine.Speakers[2] + "|";
        return new[] { a + src.Sentences[0], a + src.Short[1], b + src.Sentences[5], b + src.Sentences[6], c + src.Exclamation };
    }

    private static SmartActionCase TermsPerLanguage(PassContext read, SourcePhrases src, SourcePhrases other, (string Language, string[] Terms) third)
    {
        var texts = new List<string>();
        var paths = new List<string>();
        for (int i = 0; i < 4; i++)
        {
            texts.AddRange(new[] { src.Terms[i], other.Terms[i], third.Terms[i] });
            paths.AddRange(new[] { $"terms[{i}].texts[0]", $"terms[{i}].texts[1]", $"terms[{i}].texts[2]" });
        }
        return Selecting(read, "one text per language in each entry", "textasset:Terms",
            new RecordedFamily("Terms", new[] { "textasset:Terms" }, "yes", "one entry per term, each holding its text in several languages", "the entries", "the list of languages next to them"),
            new[]
            {
                Unit("textasset:Terms|terms[*].texts", texts, paths),
                Unit("textasset:Terms|languages", new[] { src.Language, other.Language, third.Language }, new[] { "languages[0]", "languages[1]", "languages[2]" }),
            },
            Array.Empty<IReadOnlyList<KeyValuePair<string, string>>>(),
            new string[]?[] { src.Terms, null },
            "{\"selections\":[{\"unit\":\"U1\",\"keep\":\"index\",\"array\":\"terms[*].texts\",\"positions\":[0],\"why\":\"position 0 holds the " + src.Language + " text\"},{\"unit\":\"U2\",\"keep\":\"none\"}]}",
            "{\"selections\":[{\"unit\":\"U1\",\"keep\":\"index\",\"array\":\"terms[*].texts\",\"positions\":[1],\"why\":\"position 1 holds the text\"},{\"unit\":\"U2\",\"keep\":\"none\"}]}");
    }

    private static SmartActionCase TablePerLanguage(PassContext read, SourcePhrases src, SourcePhrases other) =>
        Selecting(read, "one table per language", "field:TermTable",
            new RecordedFamily("Term tables", new[] { "field:TermTable" }, "yes", "one table per language, each entry holding a text", "the tables", "the field locale of each table"),
            new[]
            {
                Unit("field:TermTable:m_entries", src.Short.Concat(other.Short).ToList(),
                    new[] { "m_entries[0]", "m_entries[1]", "m_entries[2]", "m_entries[0]", "m_entries[1]", "m_entries[2]" }, new[] { 0, 0, 0, 1, 1, 1 }),
            },
            new IReadOnlyList<KeyValuePair<string, string>>[]
            {
                new[] { new KeyValuePair<string, string>("locale", src.Code), new KeyValuePair<string, string>("m_Name", "Terms_" + src.Code) },
                new[] { new KeyValuePair<string, string>("locale", other.Code), new KeyValuePair<string, string>("m_Name", "Terms_" + other.Code) },
            },
            new[] { src.Short },
            "{\"selections\":[{\"unit\":\"U1\",\"keep\":\"field\",\"field\":\"locale\",\"value\":\"" + src.Code + "\",\"why\":\"the table of " + src.Language + "\"}]}",
            "{\"selections\":[{\"unit\":\"U1\",\"keep\":\"field\",\"field\":\"locale\",\"value\":\"" + other.Code + "\",\"why\":\"the table of " + other.Language + "\"}]}");
}
