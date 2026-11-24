using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Install;
using UnityGameTranslator.Manager.Core.Extraction.Questions;
using UnityGameTranslator.Manager.Core.GameFiles;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// WHERE A GAME'S ANSWERS ARE KEPT, in the files the prototype left (one folder per game): what the model said at each step of the cold
/// chain. The names are the prototype's own; a step whose file is missing is NAMED when the chain is run, never stood in for.
/// Nothing in this folder is ever written to.
/// </summary>
public sealed class PrototypeRecord
{
    public PrototypeRecord(string folder) { Folder = folder; }

    public string Folder { get; }

    public string Families => Path.Combine(Folder, "hypotheses.json");
    public string FamiliesAdded => Path.Combine(Folder, "hypotheses-added.json");
    public string Routing => Path.Combine(Folder, "route-three.byquestion.json");
    public string Selection => Path.Combine(Folder, "selection-cache.json");
    public string Shaping => Path.Combine(Folder, "shaping-cache.json");
    public string Holes => Path.Combine(Folder, "holes-cache-units.json");

    /// <summary>The file a cold translation left: its final answer for each text.</summary>
    public string Translations => Path.Combine(Folder, "translations-cold.json");

    /// <summary>Every answer of the file's passes, by the question asked (a text, and its note after a mark): the prototype's `.answers.json`.</summary>
    public string Answers => Translations + ".answers.json";

    /// <summary>The glossary kept beside it: a term in lower case to its word.</summary>
    public string Glossary => Path.Combine(Folder, "translations-cold.json.glossary.json");

    /// <summary>The lexicon's questions with the answers of each of their draws, as the prototype kept them.</summary>
    public string Lexicon => Translations + ".lexicon.json";

    /// <summary>The whole names its model wrote from the pieces of the templates, by the name the game shows (and what keeps two questions about one name apart).</summary>
    public string Wholes => Translations + ".wholes-context.json";

    /// <summary>The family records alone: all a chain run through a model's door (<see cref="ColdChainAnswers.Asked"/>) still reads from files.</summary>
    public IReadOnlyList<string> MissingFamilies() => new[] { Families }.Where(f => !File.Exists(f)).ToList();

    /// <summary>The records a chain cannot start without, those of them that are not there.</summary>
    public IReadOnlyList<string> Missing() => new[] { Families, Routing, Selection, Shaping, Holes, Translations }.Where(f => !File.Exists(f)).ToList();
}

/// <summary>What the cold chain was given: the game, where its answers are, who the file is for.</summary>
/// <param name="ContextTokens">The context window the questions were asked with: the families question is cut in windows by it.</param>
/// <param name="Calibration">What the server said a prompt cost (<see cref="ITokenCalibration"/>): with it, the questions are cut by the bound and by that fact, as a product pass does; without, by the prototype's own estimate, as the bench replays it.</param>
/// <param name="Phases">Told, at the end of each phase, what it took, what it gave and what it found: how a phase is kept and read.</param>
/// <param name="Progress">Told where the pass is inside a phase (question N of M): the screen shows it.</param>
/// <param name="StopAfter">The phase to stop at the end of (<see cref="PhaseReachedStop"/>): how one phase is run alone. The phases before it are replayed from the answers kept, and ask what they lack.</param>
/// <param name="Mine">The lines of the translation a person already made, in their file's order: those they stand behind (`H` with words, `V`, `S`) are the translations the pass is given, by text: the pass is NEVER asked them again and takes them as the answer, so what follows from a text (its derived forms, the names that cite it) follows from the person's line (decided by the user, 2026-11-15: « ce qui est déjà validé reste »).</param>
/// <param name="Guard">What the pass owes the machine (no game running, memory held): checked between the steps and while the files are read; null for a bench that runs where it is told to.</param>
public sealed record ColdChainInput(string GameFolder, PrototypeRecord Record, string GameName, string? SteamId, string SourceLanguage, string TargetLanguage, string Uuid, int ContextTokens = 32768, PassGuard? Guard = null, ColdChainAnswers? Answers = null, ITokenCalibration? Calibration = null, IPhaseSink? Phases = null, string? StopAfter = null, PassProgress? Progress = null, IReadOnlyList<KeyValuePair<string, UnityGameTranslator.Common.TranslationLine>>? Mine = null, IReadOnlyList<RecordedFamily>? EarlierFamilies = null, Action<IReadOnlyList<RecordedFamily>>? FamiliesFound = null);

/// <summary>What the chain found, step by step, and the file it ended on.</summary>
/// <param name="Steps">One line per step: what was asked, what the record answered, what it did not hold.</param>
/// <param name="Extracted">The extraction (keys, units, recipes) the file was made from.</param>
/// <param name="Glossary">The terms the file marks.</param>
/// <param name="NothingKept">Null when the file has lines; otherwise the fact that says where the chain ended up with none, and what to do about it (a pass that keeps nothing is not a result).</param>
public sealed record ColdChainResult(IReadOnlyList<string> Steps, ExtractedTexts Extracted, GlossaryReading Glossary, ColdFileReading File, string? NothingKept = null);

/// <summary>
/// THE COLD CHAIN, from a game's files to the file a cold translation leaves — every step in its own class, this one only passes
/// what each gives to the next: the units, the families, the routing, the selection of the mixed ones, the shown form, the tokens and
/// the variables, the holes, the keys, the recipes, the glossary, the assembly.
///
/// The model is not asked: each question is read from a record by its text (<see cref="RecordedAnswers{T}"/>), and a question the record
/// does not hold stops its step and is said (the units it concerns do not go on). A text's translation is the final answer the record
/// holds for its key. So this reproduces a run; it proves the steps, not the answers.
/// </summary>
public static class ColdChain
{
    /// <summary>
    /// Where a chain that ended with no line ended up with nothing, in the order it works, and what changes it: the first step whose result is empty. The words are the person's: the screens
    /// of Languages and Smart defaults are named, and so are the kinds of action (<see cref="Model.SmartKinds"/>).
    /// </summary>
    public static string WhyNothing(string sourceLanguage, IReadOnlyList<RecordedFamily> families, int placesToRoute, int placesKept, int keys) =>
        families.Count == 0 || families.All(f => f.Holds == "no") ? $"No file of the game was found to hold text in {sourceLanguage}. Check the language this game is written in, in Languages, or choose another model for Text files in Smart defaults."
        : placesToRoute == 0 ? "No place was left to look at once the files were sorted. Choose another model for Text files in Smart defaults."
        : placesKept == 0 ? $"None of {placesToRoute:N0} places was found to be written in {sourceLanguage}. Check the language this game is written in, in Languages, or choose another model for Language detection in Smart defaults."
        : keys == 0 ? "The places kept hold no text to translate. Choose another model for Text filter in Smart defaults."
        : "No text got a translation. Check the AI server and the model for Translation in Smart defaults, then press Continue.";

    private static IReadOnlyList<string> Row(params string[] cells) => cells;

    private static PhaseResult FamiliesResult(IReadOnlyList<RecordedFamily> families) =>
        new(new[] { "Family", "Holds text", "Containers", "How it stores its texts" }, families.Select(f => Row(f.Name, f.Holds, f.Members.Count.ToString("N0"), f.How)).ToList());

    /// <summary>
    /// The family a unit was found in, with the words the model gave for WHERE its text is: what a person needs to see why a place was kept (a family that says « the key links, the en column is the text »
    /// beside a place that holds the keys).
    /// </summary>
    private static string FamilyOf(IReadOnlyList<RecordedFamily> families, string unitId)
    {
        string container = GameUnits.Container(unitId);
        var family = families.FirstOrDefault(f => f.Members.Contains(container));
        if (family is null) return "none";
        var own = family.Parts?.FirstOrDefault(p => p.Members.Contains(container)) ?? family;
        return own.Where.Length > 0 ? $"{own.Name} (holds text: {own.Holds}). Where: {GameUnits.Clip(own.Where, 200)}" : $"{own.Name} (holds text: {own.Holds})";
    }

    /// <summary>Whether the selection was put to the model for a place, and what came of it: the reason a place was not asked is said, since « not asked » alone reads as an omission.</summary>
    private static string SelectionOf(KeptReplay kept, GameUnit u)
    {
        if (kept.Selection.Asked is { } asked && asked.Contains(u.Id))
        {
            int parts = kept.Selection.Parts.Count(p => p.Id.StartsWith(u.Id + "|", StringComparison.Ordinal));
            return parts == 0 ? "asked: nothing was cut out" : $"asked: {parts:N0} {(parts == 1 ? "part" : "parts")} cut out";
        }

        string word = kept.Routed.Answers.GetValueOrDefault(u.Id) ?? "";
        return word == "some" ? "not asked: nothing to cut it by (or the question did not fit)" : $"not asked: answered {(word.Length == 0 ? "nothing" : word)}, so it is kept or set aside whole";
    }

    private static PhaseResult FilterResult(KeptReplay kept, string sourceLanguage, IReadOnlyList<RecordedFamily> families)
    {
        var rows = new List<IReadOnlyList<string>>();
        foreach (var u in kept.ToRoute)
            rows.Add(Row(GameUnits.Location(u), kept.Routed.Why(u.Id, sourceLanguage), u.Texts.Count.ToString("N0"), GameUnits.Clip(u.Texts.FirstOrDefault() ?? "", 80),
                FamilyOf(families, u.Id), kept.Routed.DrawsOf(u.Id), SelectionOf(kept, u)));
        foreach (var part in kept.Selection.Parts)
            rows.Add(Row(GameUnits.Location(part), "a part cut out: " + kept.PartsRouted.Why(part.Id, sourceLanguage), part.Texts.Count.ToString("N0"), GameUnits.Clip(part.Texts.FirstOrDefault() ?? "", 80),
                FamilyOf(families, part.Id), kept.PartsRouted.DrawsOf(part.Id), "cut out by the selection"));
        return new PhaseResult(new[] { "Place", "Language", "Texts", "Example", "Family", "Language answers", "Selection" }, rows);
    }

    private static PhaseResult FormattingResult(IReadOnlyList<GameUnit> before, IReadOnlyList<GameUnit> after, ShapingReplay shaped)
    {
        var was = before.ToDictionary(u => u.Id, u => u.Texts.Count, StringComparer.Ordinal);
        string Said(GameUnit u)
        {
            if (shaped.Each is null || !shaped.Each.TryGetValue(u.Id, out var each)) return "";
            return !each.Hidden ? "the model saw nothing the player would not see" : "the model saw hidden parts";
        }

        string Kept(GameUnit u) => shaped.Each is not null && shaped.Each.TryGetValue(u.Id, out var each) && each.Hidden ? each.Kept ?? "none could run: the stored form only" : "";
        string Refused(GameUnit u) => shaped.Each is not null && shaped.Each.TryGetValue(u.Id, out var each) ? string.Join(" | ", each.Refused) : "";
        return new PhaseResult(new[] { "Place", "Texts", "Shown forms added", "Hidden parts", "Transformations kept", "Attempts refused" },
            after.Select(u => Row(GameUnits.Location(u), (was.TryGetValue(u.Id, out var n) ? n : u.Texts.Count).ToString("N0"), Math.Max(0, u.Texts.Count - (was.TryGetValue(u.Id, out var m) ? m : u.Texts.Count)).ToString("N0"),
                Said(u), Kept(u), Refused(u))).ToList());
    }

    private static PhaseResult PlaceholdersResult(IReadOnlyList<GameUnit> before, IReadOnlyList<GameUnit> after)
    {
        var was = before.ToDictionary(u => u.Id, u => u, StringComparer.Ordinal);
        var rows = new List<IReadOnlyList<string>>();
        foreach (var u in after)
        {
            if (!was.TryGetValue(u.Id, out var b) || b.Texts.Count != u.Texts.Count) continue;
            var changed = Enumerable.Range(0, u.Texts.Count).Where(i => b.Texts[i] != u.Texts[i]).ToList();
            if (changed.Count == 0) continue;
            rows.Add(Row(GameUnits.Location(u), changed.Count.ToString("N0"), GameUnits.Clip(b.Texts[changed[0]], 60) + " → " + GameUnits.Clip(u.Texts[changed[0]], 60)));
        }

        return new PhaseResult(new[] { "Place", "Texts with a number", "Example" }, rows);
    }

    public static ColdChainResult Run(ColdChainInput input)
    {
        var guard = input.Guard;
        guard?.Check("the start");
        var steps = new List<string>();
        // where the time went, stage by stage: a stage is named when it ENDS
        var stages = new List<string>();
        var stageWatch = System.Diagnostics.Stopwatch.StartNew();
        void Took(string stage) { stages.Add($"{stage} {stageWatch.Elapsed.TotalSeconds:F1} s"); stageWatch.Restart(); }
        var record = input.Record;
        // ⚠ Answers from a record by default; given, they come from where the caller says (the one door a pass asks through) and only the families are read from files.
        var answered = input.Answers ?? ColdChainAnswers.Recorded(record);
        if ((input.Answers is null ? record.Missing() : input.Answers.Windows is null ? record.MissingFamilies() : Array.Empty<string>()) is { Count: > 0 } absent) throw new FileNotFoundException("the record is not whole: " + string.Join(", ", absent.Select(Path.GetFileName)));
        string data = SmartPassPlan.DataFolder(input.GameFolder)
            ?? throw new DirectoryNotFoundException("no `*_Data` folder with a globalgamemanagers or a data.unity3d in " + input.GameFolder);

        var reading = System.Diagnostics.Stopwatch.StartNew();
        var inv = GameInventory.Read(input.GameFolder, data, GameInventory.MemoryLeft(), progress: (_, _) => guard?.Check("reading the game's files"));
        input.Phases?.Read(reading.Elapsed, inv.Sources.Count, inv.NotRead);
        var units = GameUnits.Of(inv);
        var world = new SceneObjects(inv);
        steps.Add($"game: {inv.Sources.Count} sources, {units.Count} units, {inv.NotRead.Count} things not read");

        // the end of a phase: what it took (what the one before gave), what it gives, what it found; and where a phase run alone stops
        string taken = Fingerprint.Of(units.Select(u => u.Id + "|" + u.Texts.Count));
        // the questions a phase left: how many the SERVER gave no answer to (the phase is not done), and every one, the model's included, for the person to read
        static IReadOnlyList<LeftQuestion> Gaps(string step, IEnumerable<QuestionNotRecorded> missing) => missing.Select(m => LeftQuestion.Of(step, m)).ToList();
        void Reach(string id, string given, int count, string summary, Func<PhaseResult?> result, IReadOnlyList<LeftQuestion>? left = null)
        {
            left ??= Array.Empty<LeftQuestion>();
            input.Phases?.Reached(new PhaseReport(id, taken, given, count, summary, input.Phases is null ? null : result(), left.Count(l => !l.Final), left));
            taken = given;
            if (input.StopAfter == id && id != SmartOperations.Extraction.Last.Id) throw new PhaseReachedStop(id, steps.ToList());
        }

        Took("reading the game");
        guard?.Check("the families");
        PromptPlan plan = input.Calibration is null ? PromptPlan.Prototype(input.ContextTokens) : PromptPlan.Measured(input.ContextTokens, input.Calibration);
        List<RecordedFamily> families;
        IReadOnlyList<LeftQuestion> familiesLeft = Array.Empty<LeftQuestion>();
        input.Progress?.Begin("families", "question");
        if (answered.Windows is null)
        {
            families = RecordedFamilies.Read(record.Families).ToList();
            if (File.Exists(record.FamiliesAdded)) families.AddRange(RecordedFamilies.Read(record.FamiliesAdded));
        }
        else
        {
            var found = Families.Of(units, input.SourceLanguage, plan, world, answered.Windows, answered.WindowMerge!, answered.CodeHolds!, most => { guard?.Check($"the families, at most {most} questions"); input.Progress?.SetTotal(most); }, input.EarlierFamilies);
            families = found.Families.ToList();
            familiesLeft = Gaps("hypotheses", found.Missing);
            // a window nobody could read leaves its families out: only a whole reading is kept for the next pass
            if (familiesLeft.Count == 0) input.FamiliesFound?.Invoke(families);
            steps.Add($"families: {families.Count} ({found.Windows} windows, {found.CodeAsked} code assemblies asked alone), {found.Missing.Count} questions not answered");
            foreach (var note in found.Notes) steps.Add("families: " + note);
        }
        Reach("families", Fingerprint.Of(families.Select(f => f.Name + "|" + f.Holds + "|" + string.Join(",", f.Members))), families.Count,
            steps.LastOrDefault(l => l.StartsWith("families:", StringComparison.Ordinal)) ?? "families: read from the record", () => FamiliesResult(families), familiesLeft);
        var toRoute = ExtractionReplay.ToRoute(units, families);
        var routeRecord = answered.Routing;
        var assets = new AssetFields(inv.Assets);
        input.Progress?.Begin("filter", "place", toRoute.Count);
        var kept = ExtractionReplay.Kept(units, families, assets, world, input.SourceLanguage, plan.Later, routeRecord, answered.Selection);
        steps.Add($"routing: {toRoute.Count - kept.Routed.Identifiers} units asked, {kept.Routed.Identifiers + kept.PartsRouted.Identifiers} set aside unasked (every text an identifier), {kept.Unanswered.Count} without an answer in the record; selection: {kept.Selection.Containers} containers asked, {kept.Selection.Missing.Count} not recorded; kept {kept.Kept.Count} units, {kept.Kept.Sum(u => u.Texts.Count)} texts");

        Reach("filter", Fingerprint.Of(kept.Kept.Select(u => u.Id + "|" + u.Texts.Count)), kept.Kept.Count, steps[^1], () => FilterResult(kept, input.SourceLanguage, families),
            Gaps("routing", kept.Routed.Missing.Concat(kept.PartsRouted.Missing)).Concat(Gaps("selection", kept.Selection.Missing)).ToList());
        Took("families and routing");
        guard?.Check("the shown form");
        input.Progress?.Begin("formatting", "unit", kept.Kept.Count);
        var shaped = ExtractionReplay.Shape(kept.Kept, answered.Shaping, answered.ShapingTransforms);
        steps.Add($"shaping: {shaped.Asked} units asked, {shaped.Accepted} with a shown form, {shaped.Missing.Count} not recorded");

        Reach("formatting", Fingerprint.Of(shaped.Units.SelectMany(u => new[] { u.Id }.Concat(u.Texts))), shaped.Asked, steps[^1], () => FormattingResult(kept.Kept, shaped.Units, shaped), Gaps("shaping", shaped.Missing));
        Took("formatting");
        guard?.Check("the game's code");
        var facts = (CodeReaders.For(input.GameFolder, data) ?? throw new InvalidOperationException("no reader reads this game's code: the pass is refused before it starts")).Facts().Facts;
        var tokens = GameTokens.Find(facts, shaped.Units);
        var variables = GameVariables.Find(facts, tokens.Tokens);
        var markup = GameTokens.MarkupReplacements(facts, shaped.Units, tokens.Tokens);
        steps.Add($"tokens: {tokens.Tokens.Count}; variables the player fills: {variables.Declared.Count}; markup of the code: {markup.Count}");

        answered.TokensFound?.Invoke(LineQuestion.Ordered(tokens.Tokens));
        input.Progress?.Begin("placeholders", "unit", shaped.Units.Count);
        var holes = ExtractionReplay.Holes(shaped.Units, tokens.Tokens, answered.Holes);
        steps.Add($"holes: {holes.Asked} units asked, {holes.Found} numbers, {holes.Missing.Count} not recorded");

        Reach("placeholders", Fingerprint.Of(holes.Units.SelectMany(u => new[] { u.Id }.Concat(u.Texts))), holes.Found, steps[^1], () => PlaceholdersResult(shaped.Units, holes.Units), Gaps("holes", holes.Missing));
        Took("the code, tokens, variables and holes");
        guard?.Check("the keys");
        var extracted = GameExtraction.Build(holes.Units, kept.Kept, units, facts, GameKeys.Of(facts, tokens.Tokens, markup), inv.SerializedFields());
        steps.Add($"extraction: {extracted.Keys.Count} keys ({extracted.AddedByRecipes} from the recipes, {extracted.WrittenAsFormat} formats also as written), {extracted.Units.Count} units; {extracted.Recipes.Templates.Count} templates");

        Took("the keys and the recipes");
        var answers = new Dictionary<string, string>(StringComparer.Ordinal);
        InducedTemplates? induced = null;
        IReadOnlyList<LeftQuestion> translationLeft = Array.Empty<LeftQuestion>(), checkLeft = Array.Empty<LeftQuestion>();
        // the end of the texts' translation is step 5's end; what follows (the checks) is step 6, reached when the file is written
        bool textsReached = false;
        int leftBeforeChecks = 0;
        static bool OfTranslation(LeftQuestion l) => l.Step is "translation" or "glossary" or "lexicon" or "wrap" or "wholes";
        GlossaryReading glossary;
        // how THIS game writes its terms, measured on its own texts (never assumed): the pair of signs around texts it also writes alone, its tokens aside
        var delimiter = TermDelimiters.Find(extracted.Keys, tokens.Tokens);
        var syntax = delimiter?.Syntax ?? TermSyntax.None;
        answered.SyntaxFound?.Invoke(syntax);

        if (answered.Main is { } main)
        {
            var derivedKeys = DerivedLines.Of(extracted.Keys);
            input.Progress?.Begin("translation", "text", extracted.Keys.Count(k => !derivedKeys.IsDerived(k) && !(input.Mine is not null && SmartStarts.GivenOf(input.Mine).ContainsKey(k))));
            // 🔴 ONE door for what a person stands behind (GivenLines): the first asking and every repass alike
            var given = input.Mine is null ? null : SmartStarts.GivenOf(input.Mine);
            var askLine = GivenLines.Line(given, main.AskLine);
            var askAgain = GivenLines.Again(given, main.AskAgain);
            // the main pass of the translation: the terms, then each text with its notes, the derived ones following
            Func<IReadOnlyList<string>, IReadOnlyList<TermEvidenceResult>>? evidenceOf = input.Mine is null ? null : terms => TermEvidence.OfAll(terms, input.Mine);
            var laps = new List<string>();
            var pass = MainPass.Run(extracted.Keys, input.TargetLanguage, LineQuestion.Ordered(tokens.Tokens), main.Earlier, askLine, main.AskTerm, askAgain, input.SourceLanguage, main.OneThing, input.GameName, syntax,
                evidenceOf, ListEntryNotes.Of(extracted.Recipes.Templates, extracted.Recipes.LiteralLists),
                lap: (what, took) => laps.Add($"{what}: {took.TotalSeconds:F1} s"),
                checking: (stage, soFar) =>
                {
                    if (!textsReached)
                    {
                        textsReached = true;
                        leftBeforeChecks = answered.Left.Count;
                        Reach("translation", Fingerprint.Of(soFar.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + "\u001F" + p.Value)), soFar.Count,
                            $"translation: {soFar.Count} texts translated", () => null, answered.Left.Where(OfTranslation).ToList());
                        input.Progress?.Begin("check", "question");
                    }
                    input.Progress?.Part(stage);
                });
            steps.Add("translation timing: " + string.Join("; ", laps));
            foreach (var (k, v) in pass.Lines) answers[k] = v;
            // the questions that got no reply read (a server that failed, a reply that could not be read): a line the model answered and the checks refused is an answer, said as « left out »
            translationLeft = answered.Left.Where(OfTranslation).ToList();
            checkLeft = answered.Left.Skip(leftBeforeChecks).Where(OfTranslation).ToList();
            // the templates' translation is DEDUCED from whole names the model writes from the translations of their pieces (a template of whole lines: its frame, asked once)
            if (main.AskWhole is { } askWhole && extracted.Recipes.Templates.Count > 0)
            {
                guard?.Check("the templates");
                string? Translated(string text) => answers.TryGetValue(text, out var line) && line != text ? line.TrimSpaces() : null;
                induced = TemplateInduction.Run(extracted.Recipes.Templates, input.TargetLanguage, input.GameName, Translated,
                    (cacheKey, system, user) => WholeQuestion.Name(askWhole(system, user), cacheKey),
                    (frame, note) => askLine(frame, note) is { } frameLine && frameLine != frame ? frameLine.TrimSpaces() : null, extracted.Recipes.Renamed);
                steps.Add($"templates: {extracted.Recipes.Templates.Count} templates, {induced.Accepted} accepted, {induced.Refused} refused, {induced.Asked} whole names asked, {induced.Lines.Count} lines, {induced.Lists.By.Count} lists");
                checkLeft = answered.Left.Skip(leftBeforeChecks).Where(OfTranslation).ToList();
            }
            steps.Add($"translation: {pass.Asked} texts asked, {pass.TermAlone} terms alone, {pass.Derived} derived from another, {pass.Unanswered.Count} nobody could translate; terms: {pass.TermsAsked} asked, {pass.Glossary.Count} kept, {pass.NameWordsDropped} words of names not yet held by most of their names; sentences given back as written: {pass.GivenBackAsked} asked again, {pass.GivenBackChanged} changed; terms written bare: {pass.BareLines} lines lack a word, {pass.BareAsked} asked again, {pass.BareChanged} changed; names the lines do not follow: {pass.NamesOdd} asked again, {pass.NamesKept} kept; texts in capitals: {pass.CapsAsked} asked in small letters, {pass.CapsChanged} answers changed; words split two ways: {pass.LexiconSplits} found, {pass.LexiconOneThing} named one thing, {pass.LexiconUnanswered} unanswered, {pass.LexiconAsked} lines asked again, {pass.LexiconKept} kept; texts in another case: {pass.CaseAsked} asked again, {pass.CaseKept} kept; answers still in the game's language: {pass.SourceLeftAsked} asked again, {pass.SourceLeftWithoutLine} left without a line; words half in two scripts: {pass.MixedLines} lines, {pass.MixedAsked} asked again, {pass.MixedKept} kept, {pass.MixedHadNote} had a note; final marks: {pass.MarkAsked} asked again, {pass.MarkKept} kept");
            glossary = GameGlossary.Of(extracted.Keys, id => pass.Glossary.TryGetValue(id, out var w) ? w : null, syntax);
            // 🔴 what a person's own lines said about their terms, told as facts (a contradiction is DITE, never rewritten): a line each, read back by the screen that applies the file
            if (pass.Evidence is { Count: > 0 } evidence)
            {
                steps.Add($"terms from the person's lines: {pass.TermsFromEvidence} of {pass.TermsAsked} written with no question");
                foreach (var e in evidence.Where(e => e.Contradicted || e.Verdict is TermEvidenceVerdict.Tied))
                    steps.Add("term-contradiction: " + e.Term + " — " + (e.Verdict == TermEvidenceVerdict.Tied
                        ? string.Join(", ", e.Rivals.Select(w => $"{w.Words} ({Composition.Amount(w.Keys.Count, "line", "lines")})")) + " (tied: the pass's word is written and is to be read again)"
                        : $"{e.Word} ({Composition.Amount(e.Keys.Count, "line", "lines")}), " + string.Join(", ", e.Rivals.Select(w => $"{w.Words} ({Composition.Amount(w.Keys.Count, "line", "lines")})"))));
            }
        }
        else
        {
            // the texts, then the templates of whole lines (a template of lists has no line, so no question)
            foreach (var key in extracted.Keys.Concat(extracted.Recipes.Templates.Where(t => t.Line).Select(t => t.Key)))
                if (!answers.ContainsKey(key) && answered.Translation(key) is { } translation) answers[key] = translation;
            glossary = answered.GlossaryKept is { } keptGlossary ? GameGlossary.Of(extracted.Keys, keptGlossary, syntax) : GameGlossary.Of(extracted.Keys, answered.Glossary, syntax);
        }
        Took("the translation and the templates");
        steps.Add($"glossary: {(delimiter is null ? "No term is written between signs in this game." : $"Terms are written between {delimiter.Syntax.Pair} in this game: {glossary.Terms.Count(t => t.Kind == TermKind.BetweenDelimiters)} found.")} {glossary.Terms.Count} terms; {glossary.NotKept.Count} the glossary holds no word for, {glossary.NotWritten.Count} of its words not written by this extraction");

        Took("the glossary");
        var header = new ColdFileHeader(input.GameName, input.SteamId, input.SourceLanguage, input.TargetLanguage, input.Uuid);
        var file = ColdFile.Assemble(header, extracted.Keys, answers, glossary.Terms, extracted.Recipes.Templates, tokens.Tokens, variables.Declared, induced);
        Took("the file");
        steps.Add("timing: " + string.Join("; ", stages));
        steps.Add($"file: format {file.Format}, {file.Lines.Count} lines, {file.Skipped.Count} left out, {file.Notes.Count} notes");
        // 🔴 A file with no line is no result: where the chain ended up with nothing is said, in the order it works, with what changes it
        string? nothing = file.Lines.Count > 0 ? null : WhyNothing(input.SourceLanguage, families, toRoute.Count, kept.Kept.Count, extracted.Keys.Count);
        // a chain that did not ask the texts as a pass (a record read) reaches step 5 here, with the file
        if (!textsReached) Reach("translation", Fingerprint.Of(new[] { file.Json }), file.Lines.Count, steps[^1], () => null, translationLeft);
        Reach("check", Fingerprint.Of(new[] { file.Json }), file.Lines.Count, steps[^1], () => null, checkLeft);
        return new ColdChainResult(steps, extracted, glossary, file, nothing);
    }
}
