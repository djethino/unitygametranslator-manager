using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>The one door the optimization asks through, as the extraction's: a text and its note, a term, a text asked again by a check, and whether two words name one thing. Each returns null when nobody could answer.</summary>
public sealed record OptimizationAsk(Func<string, string?, string?> Line, Func<string, string?, string?> Term, Func<string, string, string?> Again, Func<string, bool?>? OneThing);

/// <summary>
/// What the terms and the checks of an optimization made.
/// </summary>
/// <param name="Main">What the main pass counted (the texts it asked, the checks it ran).</param>
/// <param name="Lines">Every line of the file in its order: those the machine wrote now rewritten where a check changed them, the terms marked (and added when the file had no line for one), a person's lines as they were but for the mark of a term.</param>
/// <param name="Terms">The terms the file holds a word for now.</param>
/// <param name="ToRead">What a check or a term would change in a line a person stands behind (or in a machine line a person linked): said, never written.</param>
/// <param name="TermsByPeople">Terms whose word their own lines (H, V) decided, with no question.</param>
/// <param name="TermsByMachineLines">Terms whose word the machine's lines clearly agree on (<see cref="TermEvidenceResult.FromMachine"/>), with no question.</param>
/// <param name="TermsFromFile">Terms the file already holds a line for, taken as the word: no question.</param>
/// <param name="TermsAsked">Terms put to the model: the questions that remain.</param>
/// <param name="Rewritten">Lines the machine had written that a check or a term changed.</param>
/// <param name="Validated">A person's lines (H, V) a repass brought in line with the clear majority of their own, each with the words they held (§18): rewritten, they stay validated, and Apply checks the words first.</param>
public sealed record OptimizationPassResult(MainPassResult Main, IReadOnlyList<KeyValuePair<string, TranslationLine>> Lines, IReadOnlyList<GlossaryTerm> Terms, IReadOnlyList<ToReadLine> ToRead,
                                            int TermsByPeople, int TermsByMachineLines, int TermsFromFile, int TermsAsked, int Rewritten,
                                            IReadOnlyDictionary<string, string>? Validated = null);

/// <summary>
/// THE TERMS AND THE CHECKS OF AN OPTIMIZATION, over a translation file that exists: the extraction's own main pass (<see cref="MainPass.Run"/>, its <c>existing</c> mode) with what the file already says —
/// no text is asked that is already answered; the word of each term is read from what the file says first (a person's lines, then the machine's when they clearly agree, then the term's own line), and only then
/// asked, once; the checks (capitals, two words for one thing, mixed scripts, the same text in another case, the answer left in the game's language, the final mark…) run over the lines.
///
/// 🔴 A line a person stands behind is NEVER written: the door that answers by their line (<see cref="GivenLines"/>) returns it to every check, and every time a check would have asked about it the fact is
/// kept (<see cref="ToReadLine"/>, `check`). A machine line may be rewritten; one that holds a link a person set is not (the person's decision is theirs), it is said. A line the checks could not give
/// a translation (its answer stayed in the game's language) stays as the file held it, said.
/// The links are the phase after this one (<see cref="LineLinks"/>), over the lines this returns.
/// </summary>
public static class OptimizationPass
{
    /// <summary>What is said of a check that would have asked about a person's line: the check by its words when it is named, else that a check would.</summary>
    private static string CheckWords(string? name) => name switch
    {
        CapitalsRepass.Name => "the check of texts in capitals would ask it again",
        FinalMark.Name => "the check of the final mark would ask it again",
        MixedWordsRepass.Name => "the check of words half in two scripts would ask it again",
        _ => "a check would ask it again",
    };

    /// <param name="translateCaptured">Whether the keys captured with no translation are translated (the option the person ticked); otherwise they are left as they are.</param>
    public static OptimizationPassResult Run(OptimizationInput input, string sourceLanguage, string targetLanguage, string gameName, OptimizationAsk ask, bool translateCaptured,
                                             Action<string, TimeSpan>? lap = null, Action<string, IReadOnlyDictionary<string, string>>? checking = null,
                                             Action<IReadOnlyList<string>>? tokensFound = null, Action<TermSyntax>? syntaxFound = null, Action<IReadOnlyDictionary<string, string>>? termsKnown = null)
    {
        var byKey = new Dictionary<string, TranslationLine>(StringComparer.Ordinal);
        foreach (var p in input.Lines) byKey[p.Key] = p.Value;
        TranslationLine? EntryOf(string key) => byKey.TryGetValue(key, out var line) ? line : null;
        string ClearOf(TranslationLine line) => LinkEditing.Show(line, input.Format, EntryOf, Casing.UpperFirst!, Casing.LowerFirst!).Text;

        // what is a text of the pass: a line of the game that is not a template (its key holds a slot: the templates have their own phase), and not a captured key nobody asked to translate
        var without = new HashSet<string>(input.WithoutValue, StringComparer.Ordinal);
        var keys = input.Lines.Where(p => LineMarkers.ClosedSlots(p.Key).Count == 0 && !p.Key.Contains("[!T*", StringComparison.Ordinal) && (translateCaptured || !without.Contains(p.Key))).Select(p => p.Key).ToList();
        var keySet = new HashSet<string>(keys, StringComparer.Ordinal);
        var existing = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var p in input.Lines)
            if (keySet.Contains(p.Key) && !string.IsNullOrEmpty(p.Value.Value)) existing[p.Key] = ClearOf(p.Value);

        var tokens = LineQuestion.Ordered(input.Tokens);
        var syntax = TermDelimiters.Find(keys, input.Tokens)?.Syntax ?? TermSyntax.None;
        // a real model's door protects the game's tokens as slots and writes its terms with the signs the game does: told before any text is asked
        tokensFound?.Invoke(tokens);
        syntaxFound?.Invoke(syntax);
        var given = input.Given.Where(g => keySet.Contains(g.Key)).ToDictionary(g => g.Key, g => existing.GetValueOrDefault(g.Key) ?? g.Value, StringComparer.Ordinal);

        var toRead = new List<ToReadLine>();
        var told = new HashSet<(string, string?)>();
        void Touched(string key, string? name)
        {
            if (told.Add((key, name))) toRead.Add(new ToReadLine(key, "check", CheckWords(name)));
        }

        // a term the file already holds a line for is that line's word: not asked again (a person's term line, or an earlier pass's)
        var termLines = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var p in input.Lines)
            if (p.Value.Term && !string.IsNullOrEmpty(p.Value.Value)) termLines[Casing.Lower(p.Key)!] = p.Value.Value!;
        int fromFile = 0, asked = 0;
        string? AskTerm(string term, string? note)
        {
            string bare = GlossaryQuestions.Asked.TermsOf(term).FirstOrDefault() ?? term;
            if (termLines.TryGetValue(Casing.Lower(bare)!, out var held)) { fromFile++; return GlossaryQuestions.Asked.Wrap(held); }
            asked++;
            return ask.Term(term, note);
        }

        // a person's line a repass brings in line with the clear majority of their own (§18): asked through the door that does not spare it, and remembered
        var harmonizing = new HashSet<string>(StringComparer.Ordinal);
        string? AskHarmonize(string key, string? note)
        {
            if (given.ContainsKey(key)) harmonizing.Add(key);
            return ask.Line(key, note);
        }

        var pass = MainPass.Run(keys, targetLanguage, tokens, _ => null,
            GivenLines.Line(given, ask.Line, Touched), AskTerm, GivenLines.Again(given, ask.Again, Touched), sourceLanguage, ask.OneThing, gameName, syntax,
            terms => TermEvidence.OfAll(terms, input.Lines, machineLines: true), null, lap, checking, existing, termsKnown,
            AskHarmonize, given.ContainsKey);

        var glossary = GameGlossary.Of(keys, id => pass.Glossary.TryGetValue(id, out var word) ? word : null, syntax);
        int byPeople = pass.Evidence?.Count(e => e.Verdict == TermEvidenceVerdict.Word && !e.FromMachine) ?? 0;
        int byMachine = pass.Evidence?.Count(e => e.Verdict == TermEvidenceVerdict.Word && e.FromMachine) ?? 0;

        // the lines as the file will hold them: what the machine wrote changes where the pass changed it, what a person wrote never
        int rewritten = 0;
        var validatedTouched = new Dictionary<string, string>(StringComparer.Ordinal);
        var made = new List<KeyValuePair<string, TranslationLine>>(input.Lines.Count);
        var at = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var pair in input.Lines)
        {
            var (key, line) = (pair.Key, pair.Value);
            at[key] = made.Count;
            // a person's line brought in line by a repass: the new words, their tag kept (it stays validated), the words it held remembered for Apply
            if (harmonizing.Contains(key) && pass.Lines.TryGetValue(key, out var brought) && existing.TryGetValue(key, out var was) && !string.Equals(brought, was, StringComparison.Ordinal))
            {
                var kept = line;
                kept.Value = brought;
                kept.BareString = false;
                kept.Links = null;
                validatedTouched[key] = line.Value ?? "";
                rewritten++;
                made.Add(new KeyValuePair<string, TranslationLine>(key, kept));
                continue;
            }
            if (!keySet.Contains(key) || given.ContainsKey(key) || !pass.Lines.TryGetValue(key, out var now)) { made.Add(pair); continue; }
            bool wasEmpty = string.IsNullOrEmpty(line.Value);
            if (!wasEmpty && string.Equals(now, existing[key], StringComparison.Ordinal)) { made.Add(pair); continue; }

            // a machine line that holds a link a person set is theirs: the check's answer is said, not written
            if (line.Links is { Count: > 0 } held && held.Any(l => l.By == LinkReading.ByPerson))
            {
                toRead.Add(new ToReadLine(key, "check", "a link a person set is on it: the text a check gave is not written"));
                made.Add(pair);
                continue;
            }

            var changed = line;
            changed.Value = now;
            changed.Tag = "A";
            changed.BareString = false;
            changed.Links = null;
            if (!wasEmpty) rewritten++;
            made.Add(new KeyValuePair<string, TranslationLine>(key, changed));
        }

        // an A line whose answer stayed in the game's language is left as the file held it: said
        var derived = DerivedLines.Of(keys);
        foreach (var key in keys)
            if (!pass.Lines.ContainsKey(key) && !given.ContainsKey(key) && existing.ContainsKey(key) && !derived.IsDerived(key))
                toRead.Add(new ToReadLine(key, "check", "its answer stayed in the game's language, so the line is left as it was"));

        // the terms: each one the file holds a word for is a line marked `term`
        foreach (var term in glossary.Terms)
        {
            if (at.TryGetValue(term.Key, out int place))
            {
                // the line of a term keeps ITS text, as in the extraction (a line begins with a capital where the term's word does not): the line is marked, and a person's line that says another word is told
                var held = made[place].Value;
                bool person = !string.IsNullOrEmpty(held.Value) && Merge.IsByHand(string.IsNullOrEmpty(held.Tag) ? "A" : held.Tag!, held.Value!);
                if (person && !string.Equals(Casing.LowerFirst(held.Value), Casing.LowerFirst(term.Word), StringComparison.Ordinal))
                    toRead.Add(new ToReadLine(term.Key, "term", $"their line says «{held.Value}», the word of the term is «{term.Word}»"));
                held.Term = true;
                made[place] = new KeyValuePair<string, TranslationLine>(term.Key, held);
            }
            else
            {
                at[term.Key] = made.Count;
                made.Add(new KeyValuePair<string, TranslationLine>(term.Key, new TranslationLine(term.Word, "A") { Term = true }));
            }
        }

        return new OptimizationPassResult(pass, made, glossary.Terms, toRead, byPeople, byMachine, fromFile, asked, rewritten, validatedTouched);
    }
}
