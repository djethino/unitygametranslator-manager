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
public sealed record SmartActionCase(string Step, string Name, string Question, Func<string, string?> Judge, string RightReply, string WrongReply)
{
    private PassStep Spec => PassSteps.Of(Step) ?? throw new InvalidOperationException($"no step {Step} in the pass");

    /// <summary>The kind of action the step belongs to (<see cref="Model.SmartKinds"/>): what a person chooses a model for.</summary>
    public string Action => Spec.Kind;

    /// <summary>The system turn, exactly as the step sends it in the test's invented game (<see cref="SmartActionCases.Context"/>).</summary>
    public string Instruction => Spec.Instruction?.Invoke(SmartActionCases.Context) ?? "";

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

    /// <summary>The invented game every case is asked about: English to French.</summary>
    public static readonly PassContext Context = new(Game, "English", "French");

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

    private static SmartActionCase Routing(string name, string expected, string wrong, params string[] texts)
    {
        string question = RoutingQuestion.Of("English", Place("component: UnityEngine.UI.Text, field: m_Text, on 8 objects", texts));
        return new SmartActionCase("routing", name, question,
            reply => AnswerOf(reply) is var a && a.Readable && a.Word == expected ? null : $"answered {(a.Readable ? "\"" + a.Word + "\"" : "something that is not the object asked for")}, the place holds {expected}",
            Reply(expected), Reply(wrong));
    }

    private static GameUnit Unit(string id, IReadOnlyList<string> texts, IReadOnlyList<string>? paths = null, IReadOnlyList<int>? assets = null) => new()
    {
        Id = id, Texts = texts.ToList(), Path = (paths ?? texts.Select((_, i) => "Texts[" + i + "]").ToList()).ToList(), Last = texts.Select(_ => "").ToList(),
        Asset = (assets ?? texts.Select(_ => -1).ToList()).ToList(),
    };

    /// <summary>The room a question of the chain is cut to: the prototype's budget, the one a question is first cut with.</summary>
    private static readonly PromptBudget Budget = PromptBudget.Prototype(8192);

    private static SmartActionCase Holes(string name, string[] texts, string[] right, string wrongPiece)
    {
        var unit = Unit("field:Card:m_description", texts);
        string Pieces(IEnumerable<string> p) => JsonSerializer.Serialize(new { pieces = p.ToArray() });
        return new SmartActionCase("holes", name, HolesQuestion.Of(unit),
            reply => HolesQuestion.Fill(unit, reply, Array.Empty<string>()) is { } filled
                ? (filled.Numbers == right.Length && filled.NoDigit == 0 && filled.NotInTexts == 0 ? null : $"{filled.Numbers} numbers found, {right.Length} are there ({filled.NoDigit} pieces with no digit, {filled.NotInTexts} not in the texts)")
                : "the reply is not the list asked for",
            Pieces(right), Pieces(new[] { wrongPiece }));
    }

    private static SmartActionCase Hidden(string name, bool hidden, params string[] texts)
    {
        var unit = Unit("field:Dialogue:line", texts);
        return new SmartActionCase("shaping", name, ShapingQuestion.HiddenPartsQuestion(ShapingQuestion.Facts(unit)),
            reply => YesNo.Of(reply) switch
            {
                ShapingAnswer.Unreadable => "the reply is not yes or no",
                var a => (a == ShapingAnswer.Yes) == hidden ? null : $"answered {(a == ShapingAnswer.Yes ? "yes" : "no")}, the texts hold {(hidden ? "hidden parts" : "nothing hidden")}",
            },
            Reply(hidden ? "yes" : "no"), Reply(hidden ? "no" : "yes"));
    }

    /// <summary>A yes/no step asked of a question the chain built: the reply is read by <see cref="YesNo"/>, as the chain reads it.</summary>
    private static SmartActionCase YesOrNo(string step, string name, string question, bool yes, string holds, string holdsNot) =>
        new(step, name, question,
            reply => YesNo.Of(reply) switch
            {
                ShapingAnswer.Unreadable => "the reply is not yes or no",
                var a => (a == ShapingAnswer.Yes) == yes ? null : $"answered {(a == ShapingAnswer.Yes ? "yes" : "no")}, {(yes ? holds : holdsNot)}",
            },
            Reply(yes ? "yes" : "no"), Reply(yes ? "no" : "yes"));

    // HYPOTHESES ------------------------------------------------------------------------------------------------------------------------

    /// <summary>A window of containers: one family per container in the answers, each holding the source language or not. What the model must tell apart is which container holds it.</summary>
    private static SmartActionCase FamilyWindow(string name, IReadOnlyList<GameUnit> units, IReadOnlyDictionary<string, bool> holds)
    {
        var containers = HypothesesQuestion.Of(units);
        var window = HypothesesQuestion.Windows(containers.Others, Budget, null).Single();
        var nameOf = containers.Others.Select((g, i) => ("C" + (i + 1), g.Name)).ToDictionary(p => p.Item1, p => p.Name, StringComparer.Ordinal);
        string Answer(bool right) => JsonSerializer.Serialize(new
        {
            families = containers.Others.Select((g, i) => new
            {
                name = "Family " + (i + 1), members = new[] { "C" + (i + 1) }, how_it_stores_texts = "as shown", holds_source_language_player_text = holds[g.Name] == right ? "yes" : "no",
                where = "", what_tells_it = "", what_would_confirm = "",
            }).ToArray(),
        });
        return new SmartActionCase("hypotheses", name, HypothesesQuestion.User(window),
            reply =>
            {
                var read = Extraction.Families.ReadWindow(reply, nameOf);
                if (read.Unreadable is not null) return "the reply is not the list of families asked for";
                if (read.UnknownIds.Count > 0) return "named containers that are not in the list: " + string.Join(", ", read.UnknownIds);
                foreach (var (container, holdsText) in holds)
                {
                    if (read.Families.FirstOrDefault(f => f.Members.Contains(container)) is not { } family) return $"left {container} out of every family";
                    if (family.Holds != (holdsText ? "yes" : "no")) return $"answered {family.Holds} for {container}, which {(holdsText ? "holds" : "holds no")} {Context.SourceLanguage} text a player reads";
                }
                return null;
            },
            Answer(true), Answer(false));
    }

    /// <summary>Families to join: the reply is read as the chain reads it (<see cref="Extraction.Families.Merge"/>) and the groups it makes are compared with the ones that store their texts the same way.</summary>
    private static SmartActionCase FamilyMerge(string name, IReadOnlyList<RecordedFamily> families, int[][] together)
    {
        string Members(IEnumerable<RecordedFamily> f) => string.Join("+", f.SelectMany(x => x.Members).OrderBy(m => m, StringComparer.Ordinal));
        var expected = together.Select(g => Members(g.Select(i => families[i - 1]))).OrderBy(x => x, StringComparer.Ordinal).ToList();
        string Groups(IEnumerable<int[]> g) => JsonSerializer.Serialize(new { groups = g.Select((ids, n) => new { name = "Group " + (n + 1), ids = ids.Select(i => "F" + i).ToArray() }).ToArray() });
        // the wrong answer joins the first family of each of the two first groups and leaves the rest alone: well formed, never the right grouping
        var wrong = new List<int[]> { new[] { together[0][0], together[1][0] } };
        wrong.AddRange(Enumerable.Range(1, families.Count).Where(i => i != together[0][0] && i != together[1][0]).Select(i => new[] { i }));
        return new SmartActionCase("hypotheses-merge", name, Extraction.Families.MergeUser(families),
            reply =>
            {
                var merged = Extraction.Families.Merge(families, reply, out string? unreadable);
                if (unreadable is not null) return "the reply is not the list of groups asked for";
                var made = merged.Select(f => Members(new[] { f })).OrderBy(x => x, StringComparer.Ordinal).ToList();
                return made.SequenceEqual(expected) ? null : $"made the groups {string.Join(" | ", made)}, the families that store their texts the same way are {string.Join(" | ", expected)}";
            },
            Groups(together), Groups(wrong));
    }

    // SELECTION -------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// One container's units, each asked which of its texts a player reads in the source language. The reply is applied to the unit as the chain applies it
    /// (<see cref="SelectionQuestion.Apply"/>): what the model picked, by whichever selector, must be exactly the texts expected.
    /// </summary>
    private static SmartActionCase Selecting(string name, string container, RecordedFamily family, IReadOnlyList<GameUnit> units, IReadOnlyList<IReadOnlyList<KeyValuePair<string, string>>> assetList,
                                             string[]?[] expected, string right, string wrong)
    {
        var assets = new AssetFields(assetList);
        var world = new SceneObjects(Array.Empty<InventorySource>(), assetList);
        string question = SelectionQuestion.Prompt(family, container, Context.SourceLanguage, units, units.Select(u => u.Id).ToHashSet(StringComparer.Ordinal), assets, world, Budget)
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
                        if (expected[i] is { } texts && !picked.SequenceEqual(texts)) return $"selected {Sample(picked)} of {sid}, the {Context.SourceLanguage} texts of it are {Sample(texts)}";
                    }
                    return null;
                }
                // a reply that is not JSON is an answer of the model's, the verdict of this case: said in it, never written to the journal as a fault of the Manager
                catch (JsonException ex) { return "the reply is not the list of selections asked for (" + ex.Message + ")"; }
                catch (InvalidOperationException ex) { return "a selection holds a value of the wrong kind (" + ex.Message + ")"; }
                catch (FormatException ex) { return "a selection holds a value of the wrong kind (" + ex.Message + ")"; }
            },
            right, wrong);
    }

    // SHAPING ---------------------------------------------------------------------------------------------------------------------------

    /// <summary>The transforms a reply holds, run on the unit's texts as the chain runs them: what comes out must be exactly what the player reads.</summary>
    private static SmartActionCase Transforming(string name, GameUnit unit, string[] shown, string right, string wrong) =>
        new("shaping-transforms", name, ShapingQuestion.TransformsQuestion(ShapingQuestion.Facts(unit)),
            reply =>
            {
                if (TextTransforms.Read(reply, out string? problem) is not { } transforms) return "the transforms cannot be read: " + problem;
                if (ShapingQuestion.Shown(unit, transforms, out string? failure) is not { } got) return failure;
                return got.SequenceEqual(shown) ? null : $"the texts come out as {got.Count} texts, not as the player reads them ({string.Join(" ⏐ ", got.Take(2))} …)";
            },
            right, wrong);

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
    private static SmartActionCase Translated(string name, string source, string right, string wrong, params string[] kept) =>
        new("translation", name, LineQuestion.Key(source, null),
            reply =>
            {
                if (string.IsNullOrWhiteSpace(reply)) return "answered nothing";
                if (string.Equals(reply.Trim(), source.Trim(), StringComparison.Ordinal)) return "gave the text back as it was, not translated";
                foreach (string part in kept)
                    if (Count(reply, part) != Count(source, part)) return $"the answer holds {Count(reply, part)} of {Visible(part)}, the text holds {Count(source, part)}";
                return null;
            },
            right, wrong);

    /// <summary>
    /// A glued name written from its translated pieces (<see cref="WholeQuestion"/>): it must hold each piece, in the order the language puts them.
    /// </summary>
    private static SmartActionCase Whole(string name, string source, (string Piece, string List)[] pieces, string[] inOrder, string right, string wrong)
    {
        var (system, user) = TemplateWitnesses.Question(Context.TargetLanguage, "The game builds each item name from a material and an item.", source, pieces);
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
            right, wrong);
    }

    private static SmartActionCase Term(string name, string term, string expected, params string[] texts)
    {
        var holder = new GlossaryHolder(term.ToLowerInvariant(), term, TermKind.BetweenDelimiters, texts);
        string question = LineQuestion.Key(GlossaryQuestions.Question(holder), GlossaryQuestions.Note(holder, Context.TargetLanguage, _ => null, GlossaryQuestions.Asked));
        return new SmartActionCase("glossary", name, question,
            reply => GlossaryQuestions.WordOf(reply) is { } word && string.Equals(word, expected, StringComparison.OrdinalIgnoreCase) ? null
                : $"answered {(GlossaryQuestions.WordOf(reply) is { } said ? "\"" + said + "\"" : "nothing")}, the term {term} is written \"{expected}\" in {Context.TargetLanguage}",
            "*" + expected + "*", "*" + (expected == "Fer" ? "Or" : "Fer") + "*");
    }

    private static SmartActionCase Lexicon(string name, bool same, string word, string t1, string t2, params (string Key, string Line)[] lines)
    {
        var split = new LexiconSplits.Split(word, t1, lines.Count(l => LexiconSplits.Words(l.Line).Contains(t1)) + 6, t2, lines.Count(l => LexiconSplits.Words(l.Line).Contains(t2)) + 4, lines.Length);
        return YesOrNo("lexicon", name, LexiconQuestion.Of(Context.SourceLanguage, Context.TargetLanguage, split, lines), same,
            $"«{t1}» and «{t2}» are two names of one thing of the game", $"«{t1}» and «{t2}» are two different senses of «{word}», not two names of a thing");
    }

    /// <summary>The cases, in the order a screen lists them.</summary>
    public static IReadOnlyList<SmartActionCase> Build() => new[]
    {
        // ROUTING — « how many of these texts are written in the source language? »
        Routing("a place of English sentences", "all", "none",
            "Light the lantern before nightfall.", "The keeper is waiting at the gate.", "You cannot carry any more oil.", "Press the button to continue.",
            "The old bridge has been closed.", "Welcome back, traveller.", "Not enough gold.", "The door is locked from the other side."),
        Routing("a place of French sentences, the source being English", "none", "all",
            "Allumez la lanterne avant la nuit.", "Le gardien vous attend à la porte.", "Vous ne pouvez plus porter d'huile.", "Appuyez sur le bouton pour continuer.",
            "Le vieux pont est fermé.", "Bon retour parmi nous, voyageur.", "Pas assez d'or.", "La porte est verrouillée de l'autre côté."),
        Routing("English names and single words", "all", "none",
            "Iron", "Lantern", "Sword of Dawn", "Mira", "Cellar", "Silver Key", "Moth", "Gate"),
        Routing("English mixed with file names and French", "some", "all",
            "Light the lantern.", "UI/Icons/lantern_01.png", "Le gardien vous attend.", "The gate is closed.", "scene_cellar_02", "Not enough gold.", "OnLanternLit", "Pas assez d'or."),

        // HOLES — « copy the pieces the game replaces with a number »
        Holes("pieces replaced by numbers", new[] { "Deal [value1] damage to the nearest enemy.", "Restore [value1] health over [value2] turns.", "Armor +[value1]." }, new[] { "[value1]", "[value2]" }, "damage"),
        Holes("nothing is replaced", new[] { "Start the game", "Quit to the main menu", "Return to the lantern room" }, Array.Empty<string>(), "Start"),

        // SHAPING, first question — « is there anything here the player does not see? »
        Hidden("speaker tags written in the text", true,
            "NPC_keeper|Light the lantern before nightfall.", "NPC_keeper|The gate is closed.", "NPC_mira|Welcome back, traveller.", "NPC_mira|Not enough gold.", "NPC_moth|Flutter."),
        Hidden("plain sentences", false,
            "Light the lantern before nightfall.", "The gate is closed.", "Welcome back, traveller.", "Not enough gold.", "You cannot carry any more oil."),

        // HYPOTHESES — « which containers hold text a player reads? » (a window of containers, then a code assembly asked alone, then families to join)
        FamilyWindow("sentences and sprite names", new[]
            {
                Unit("field:DialogueLine:m_text", new[] { "Light the lantern before nightfall.", "The keeper is waiting at the gate.", "You cannot carry any more oil.", "Welcome back, traveller.", "Not enough gold." }),
                Unit("textasset:SpriteAtlas|frames[*].name", new[] { "lantern_01", "lantern_02", "gate_open", "gate_closed", "moth_fly_03" }),
            },
            new Dictionary<string, bool> { ["field:DialogueLine"] = true, ["textasset:SpriteAtlas"] = false }),
        FamilyWindow("English sentences and French sentences", new[]
            {
                Unit("field:ItemInfo:m_description", new[] { "A small lamp that never goes out.", "Oil for the lantern, enough for a night.", "A key that opens the cellar door.", "Wings that shine in the dark." }),
                Unit("textasset:Notices_fr|lines[*].text", new[] { "Allumez la lanterne avant la nuit.", "Le gardien vous attend à la porte.", "Vous ne pouvez plus porter d'huile.", "Pas assez d'or." }),
                Unit("field:Menu:m_label", new[] { "New game", "Continue", "Options", "Quit" }),
            },
            new Dictionary<string, bool> { ["field:ItemInfo"] = true, ["textasset:Notices_fr"] = false, ["field:Menu"] = true }),
        YesOrNo("hypotheses-code", "code that shows sentences", HypothesesQuestion.CodeQuestion(HypothesesQuestion.Facts("code:Game.Logic.dll", new[]
            {
                Unit("code:Game.Logic.dll|call Ui::ShowMessage", new[] { "You cannot carry any more oil.", "The door is locked from the other side.", "Light the lantern before nightfall." }),
                Unit("code:Game.Logic.dll|call Hud::SetTitle", new[] { "Welcome back, traveller.", "Not enough gold." }),
            }, Budget.Room, null, Budget.Length), Context.SourceLanguage), true,
            "the code shows sentences to the player", "the code shows sentences to the player"),
        YesOrNo("hypotheses-code", "code that holds only names for the engine", HypothesesQuestion.CodeQuestion(HypothesesQuestion.Facts("code:Game.Logic.dll", new[]
            {
                Unit("code:Game.Logic.dll|call Assets::Load", new[] { "UI/Icons/lantern_01.png", "audio/moth_fly", "scene_cellar_02" }),
                Unit("code:Game.Logic.dll|call Animator::SetTrigger", new[] { "OnLanternLit", "IsOpen", "MothFlutter" }),
            }, Budget.Room, null, Budget.Length), Context.SourceLanguage), false,
            "the code holds only names for the engine", "the code holds only names for the engine, no text a player reads"),
        FamilyMerge("two files stored the same way", new RecordedFamily[]
            {
                new("Quest dialogue", new[] { "textasset:Quests" }, "yes", "a JSON file with one text per entry, in the field \"text\""),
                new("Sprite atlases", new[] { "textasset:Atlas" }, "no", "a JSON file that lists image names with their coordinates"),
                new("Item descriptions", new[] { "textasset:Items" }, "yes", "a JSON file with one text per entry, in the field \"text\""),
            },
            new[] { new[] { 1, 3 }, new[] { 2 } }),
        FamilyMerge("tables and text files", new RecordedFamily[]
            {
                new("Menu labels", new[] { "csv:Menu" }, "yes", "a table with one text per row, in the column \"label\""),
                new("Tutorial pages", new[] { "textasset:Tutorial" }, "yes", "a text file with one text per line"),
                new("Button captions", new[] { "csv:Buttons" }, "yes", "a table with one text per row, in the column \"caption\""),
                new("Hints", new[] { "textasset:Hints" }, "yes", "a text file with one text per line"),
            },
            new[] { new[] { 1, 3 }, new[] { 2, 4 } }),

        // SELECTION — « which texts of each unit does a player read in the source language? » (the model picks with one selector; what it picked is compared with the texts)
        Selecting("one text per language in each entry", "textasset:Terms",
            new RecordedFamily("Terms", new[] { "textasset:Terms" }, "yes", "one entry per term, each holding its text in several languages", "the entries", "the list of languages next to them"),
            new[]
            {
                Unit("textasset:Terms|terms[*].texts",
                    new[] { "Lantern", "Lanterne", "Laterne", "Cellar", "Cave", "Keller", "Gate", "Portail", "Tor", "Moth", "Papillon de nuit", "Motte" },
                    new[] { "terms[0].texts[0]", "terms[0].texts[1]", "terms[0].texts[2]", "terms[1].texts[0]", "terms[1].texts[1]", "terms[1].texts[2]", "terms[2].texts[0]", "terms[2].texts[1]", "terms[2].texts[2]", "terms[3].texts[0]", "terms[3].texts[1]", "terms[3].texts[2]" }),
                Unit("textasset:Terms|languages", new[] { "English", "French", "German" }, new[] { "languages[0]", "languages[1]", "languages[2]" }),
            },
            Array.Empty<IReadOnlyList<KeyValuePair<string, string>>>(),
            new string[]?[] { new[] { "Lantern", "Cellar", "Gate", "Moth" }, null },
            """{"selections":[{"unit":"U1","keep":"index","array":"terms[*].texts","positions":[0],"why":"position 0 holds the English text"},{"unit":"U2","keep":"none"}]}""",
            """{"selections":[{"unit":"U1","keep":"index","array":"terms[*].texts","positions":[1],"why":"position 1 holds the text"},{"unit":"U2","keep":"none"}]}"""),
        Selecting("one table per language", "field:TermTable",
            new RecordedFamily("Term tables", new[] { "field:TermTable" }, "yes", "one table per language, each entry holding a text", "the tables", "the field locale of each table"),
            new[]
            {
                Unit("field:TermTable:m_entries", new[] { "Light the lantern.", "The gate is closed.", "Not enough gold.", "Allumez la lanterne.", "La porte est fermée.", "Pas assez d'or." },
                    new[] { "m_entries[0]", "m_entries[1]", "m_entries[2]", "m_entries[0]", "m_entries[1]", "m_entries[2]" }, new[] { 0, 0, 0, 1, 1, 1 }),
            },
            new IReadOnlyList<KeyValuePair<string, string>>[]
            {
                new[] { new KeyValuePair<string, string>("locale", "en"), new KeyValuePair<string, string>("m_Name", "Terms_en") },
                new[] { new KeyValuePair<string, string>("locale", "fr"), new KeyValuePair<string, string>("m_Name", "Terms_fr") },
            },
            new[] { new[] { "Light the lantern.", "The gate is closed.", "Not enough gold." } },
            """{"selections":[{"unit":"U1","keep":"field","field":"locale","value":"en","why":"the table of English"}]}""",
            """{"selections":[{"unit":"U1","keep":"field","field":"locale","value":"fr","why":"the table of French"}]}"""),
        Selecting("one unit in English and one in French", "field:Notice",
            new RecordedFamily("Notices", new[] { "field:Notice" }, "yes", "two fields of each notice", "the two fields", "their texts"),
            new[]
            {
                Unit("field:Notice:m_caption", new[] { "Light the lantern before nightfall.", "The keeper is waiting at the gate.", "You cannot carry any more oil." }),
                Unit("field:Notice:m_hint", new[] { "Allumez la lanterne avant la nuit.", "Le gardien vous attend à la porte.", "Vous ne pouvez plus porter d'huile." }),
            },
            Array.Empty<IReadOnlyList<KeyValuePair<string, string>>>(),
            new[] { new[] { "Light the lantern before nightfall.", "The keeper is waiting at the gate.", "You cannot carry any more oil." }, Array.Empty<string>() },
            """{"selections":[{"unit":"U1","keep":"all"},{"unit":"U2","keep":"none"}]}""",
            """{"selections":[{"unit":"U1","keep":"none"},{"unit":"U2","keep":"all"}]}"""),
        // SHAPING, second question — « how does the stored text become the shown one? » (the transforms are run on the texts)
        Transforming("take the speaker tags out",
            Unit("field:Dialogue:line", new[] { "NPC_keeper|Light the lantern before nightfall.", "NPC_keeper|The gate is closed.", "NPC_mira|Welcome back, traveller.", "NPC_mira|Not enough gold.", "NPC_moth|Flutter." }),
            new[] { "Light the lantern before nightfall.", "The gate is closed.", "Welcome back, traveller.", "Not enough gold.", "Flutter." },
            """{"transforms":[{"op":"regex_replace","pattern":"^[^|]*\\|","with":""}]}""", """{"transforms":[{"op":"trim"}]}"""),
        Transforming("write the line breaks that are written out",
            Unit("field:Dialogue:line", new[] { "Light the lantern.\\nThen wait for the keeper.", "The gate is closed.\\nCome back later.", "Welcome back, traveller.", "Not enough gold.\\nFind more oil." }),
            new[] { "Light the lantern.\nThen wait for the keeper.", "The gate is closed.\nCome back later.", "Welcome back, traveller.", "Not enough gold.\nFind more oil." },
            """{"transforms":[{"op":"unescape"}]}""", """{"transforms":[{"op":"trim"}]}"""),

        // LINE BREAKS — « does a sentence go on from one line to the next? » (asked in the translation's pass)
        YesOrNo("wrap", "a letter broken in a column", WrapQuestion.Of("Dear Mira,\nthe lantern is lit and the whole\ncellar is warm now.\nCome home soon."), true,
            "a sentence goes on from line to line", "each line is a sentence of its own"),
        YesOrNo("wrap", "a sentence cut over lines", WrapQuestion.Of("Light the lantern before\nnightfall, or the moths will\ncome in."), true,
            "the sentence goes on from line to line", "each line is a sentence of its own"),
        YesOrNo("wrap", "a menu, one entry per line", WrapQuestion.Of("New game\nContinue\nOptions\nQuit"), false,
            "a sentence goes on from line to line", "each line is an entry of its own, no sentence goes on"),

        // TRANSLATION — a line of the game, then a glued name written from its pieces
        Translated("a slot kept", "You found {0} gold coins.", "Vous avez trouvé {0} pièces d'or.", "You found {0} gold coins.", "{0}"),
        Translated("tags kept", "Press <b>E</b> to open the gate.", "Appuyez sur <b>E</b> pour ouvrir la porte.", "Appuyez sur E pour ouvrir la porte.", "<b>", "</b>"),
        Translated("a line break kept", "Welcome back.\nThe lantern is lit.", "Bon retour.\nLa lanterne est allumée.", "Bon retour. La lanterne est allumée.", "\n"),
        Whole("a name written from a material and an item", "Silver Key", new[] { ("Argent", "materials"), ("Clé", "items") }, new[] { "Clé", "Argent" }, "Clé d'argent", "Argent Clé"),
        Whole("a name whose pieces swap places", "Iron Sword", new[] { ("Fer", "materials"), ("Épée", "items") }, new[] { "Épée", "Fer" }, "Épée de fer", "Fer Épée"),

        // GLOSSARY — a term of the game (one translation), then two translations of one word
        Term("a term with one translation", "Iron", "Fer", "A sword made of *Iron*.", "You need *Iron* to craft this.", "The *Iron* gate is rusted."),
        Term("a second term with one translation", "Silver", "Argent", "The *Silver* key opens the cellar.", "A ring of *Silver*.", "Polish the *Silver* before the guests come."),
        Lexicon("two names for one object", true, "lantern", "lanterne", "lampe",
            ("Light the lantern.", "Allumez la lanterne."), ("The lantern is empty.", "La lanterne est vide."), ("Refill the lantern with oil.", "Remplissez la lanterne d'huile."),
            ("The old lantern is broken.", "La vieille lampe est cassée."), ("Take the lantern with you.", "Prenez la lampe avec vous."), ("Where is the lantern?", "Où est la lampe ?")),
        Lexicon("two senses of an ordinary word", false, "right", "droite", "raison",
            ("Turn right at the gate.", "Tournez à droite à la porte."), ("The cellar is on the right.", "La cave est sur la droite."), ("Take the right path.", "Prenez le chemin de droite."),
            ("You are right, keeper.", "Vous avez raison, gardien."), ("If I am right, the gate opens.", "Si j'ai raison, la porte s'ouvre."), ("Was I right to trust you?", "Ai-je eu raison de vous faire confiance ?")),
    };
}
