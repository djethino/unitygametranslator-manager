using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>What the main pass of the cold translation made.</summary>
/// <param name="Lines">The translation of each text, asked or derived, by the text. A text with none is not here.</param>
/// <param name="Glossary">The word of each term the pass keeps, by the term in lower case.</param>
/// <param name="Unanswered">The texts nobody could translate, in order: said, never invented.</param>
/// <param name="Asked">The texts put to the model (a text already answered counts: the ledger spared the request, not the question).</param>
public sealed record MainPassResult(IReadOnlyDictionary<string, string> Lines, IReadOnlyDictionary<string, string> Glossary, IReadOnlyList<string> Unanswered,
                                    int Asked, int TermsAsked, int TermAlone, int Derived, int NameWordsDropped, int MarkAsked = 0, int MarkKept = 0, int CapsAsked = 0, int CapsChanged = 0, int SourceLeftAsked = 0, int SourceLeftWithoutLine = 0, int CaseAsked = 0, int CaseKept = 0,
                                    int LexiconSplits = 0, int LexiconOneThing = 0, int LexiconUnanswered = 0, int LexiconAsked = 0, int LexiconKept = 0,
                                    int MixedLines = 0, int MixedAsked = 0, int MixedKept = 0, int MixedHadNote = 0,
                                    int NamesOdd = 0, int NamesKept = 0,
                                    int BareLines = 0, int BareAsked = 0, int BareChanged = 0,
                                    int GivenBackAsked = 0, int GivenBackChanged = 0,
                                    IReadOnlyList<TermEvidenceResult>? Evidence = null, int TermsFromEvidence = 0);

/// <summary>
/// THE MAIN PASS OF THE COLD TRANSLATION: which texts are asked (all but the derived ones), with what they are told (a note for the tokens a text holds,
/// one for the terms), in what order (the terms first), and what is made of the answers (the derived texts follow their source).
///
/// Port of the prototype's `ColdTranslate.Run` from the terms down to the derived forms, with its repairs: a sentence given back as written, the names the lines do not follow, the capitals,
/// the answers left in the source language, the words split two ways, the same text in another case, the final mark, the words half in two scripts, the terms written bare; a line the socle refused
/// is repaired in <see cref="LineAsker"/> (<see cref="RefusedLine"/>). What it does NOT port, and a pass over a game says so: the lines of the templates (the induction). Where the order differs from the prototype's (it repairs inside the loop of the texts, a second run reads the first's answers), the pass runs once and
/// each repair reads what the texts were answered, as <c>analyse/smart-suivi-manager.md</c> says.
///
/// The model is not here: <paramref name="askLine"/> and <paramref name="askTerm"/> are the one door a pass asks through (the ledger, the guard, then a model),
/// each returning null when nobody could answer.
/// </summary>
public static class MainPass
{
    /// <summary>The lap that ends the translation of the texts: what follows checks them.</summary>
    public const string TextsAsked = "each text asked";

    /// <summary>The checks run on the texts once translated, in their order, by the names their laps carry: the screen's step 6, said one by one as each begins.</summary>
    public static readonly string[] CheckStages =
    {
        "names and sentences given back", "names asked again", "words of names", "terms written bare", "texts in capitals", "answers left in the source language",
        "words split two ways", "the same text in another case", "final marks", "words half in two scripts",
    };

    private static string? TermNote(string key, string target, IReadOnlyDictionary<string, string> terms, TermSyntax syntax)
    {
        var pairs = syntax.TermsOf(key).Distinct().Where(t => terms.ContainsKey(Casing.Lower(t)!)).Select(t => $"{syntax.Wrap(t)} is {syntax.Wrap(terms[Casing.Lower(t)!])}").ToList();
        return pairs.Count == 0 ? null
            : "The game names its terms the same way everywhere: " + string.Join(", ", pairs)
              + $". Use these names, between their {syntax.Name}; an adjective or a verb among them still agrees with this sentence (gender, number, person, mood), as {target} grammar requires.";
    }

    /// <param name="tokens">The game's tokens, longest first (<see cref="LineQuestion.Ordered"/>).</param>
    /// <param name="earlier">What an earlier pass answered for a text (by the bare text): what a text of this pass falls back on, and what the words of names are shown and checked against when this pass has no answer of its own for a name.</param>
    /// <param name="askLine">A text and its note to its translation, or null.</param>
    /// <param name="askTerm">A term (between asterisks) and its note to its translation, or null.</param>
    /// <param name="askAgain">A repass: its name and a text to the answer of asking the text once more, or null; no repass is run when this is null.</param>
    /// <param name="termsKnown">Told the terms the game writes between its own delimiters once each has its word (before any text is asked): where an operation that runs the terms as a step of its own says it ended.</param>
    /// <param name="askHarmonize">The optimization's: a text and its note asked even when a person stands behind it, for a repass that brings their lines in line with the clear majority of their own (analyse/smart-optimisation-conception.md §18). Null: none (the extraction).</param>
    /// <param name="byHand">Whether a text's line is a person's (H, V): what decides the majority a repass brings lines in line with.</param>
    /// <param name="existing">The translations the texts ALREADY have (a translation file being optimized), by text: such a text is not asked, its line is the answer, and the checks that follow read it like any other. Null: every text is asked (the extraction).</param>
    public static MainPassResult Run(IReadOnlyList<string> keys, string targetLanguage, IReadOnlyList<string> tokens, Func<string, string?> earlier,
                                     Func<string, string?, string?> askLine, Func<string, string?, string?> askTerm, Func<string, string, string?>? askAgain = null, string? sourceLanguage = null,
                                     Func<string, bool?>? oneThing = null, string? gameName = null, TermSyntax? termSyntax = null,
                                     Func<IReadOnlyList<string>, IReadOnlyList<TermEvidenceResult>>? evidenceOf = null, IReadOnlyDictionary<string, string>? entryNotes = null,
                                     Action<string, TimeSpan>? lap = null, Action<string, IReadOnlyDictionary<string, string>>? checking = null,
                                     IReadOnlyDictionary<string, string>? existing = null, Action<IReadOnlyDictionary<string, string>>? termsKnown = null,
                                     Func<string, string?, string?>? askHarmonize = null, Func<string, bool>? byHand = null)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var lines = new Dictionary<string, string>(StringComparer.Ordinal);
        // each stage ends with its lap; when the texts are done, every stage that follows is a CHECK of what they were given (the screen's step 6): told by name as it begins, with the lines so far
        void Lap(string what)
        {
            lap?.Invoke(what, clock.Elapsed);
            clock.Restart();
            int at = what == TextsAsked ? 0 : Array.IndexOf(CheckStages, what) + 1;
            if ((what == TextsAsked || at > 0) && at < CheckStages.Length) checking?.Invoke(CheckStages[at], lines);
        }
        var derived = DerivedLines.Of(keys);
        var syntax = termSyntax ?? TermSyntax.None;

        // the terms the game writes between its own delimiters first: a text that holds one is asked with its word
        // 🔴 What a person's own lines say about how a term is written is read BEFORE the model is asked (the socle's `TermEvidence`, in <see cref="TermPass"/>): a word their lines hold is the term's word and no
        // question is put; a contradiction in their lines is said, and never rewritten to agree. A term nobody wrote is asked as it always was.
        var termPass = new TermPass(keys, syntax, evidenceOf);
        var holders = termPass.Holders;
        var terms = termPass.Terms;
        termPass.AskBetweenDelimiters(targetLanguage, earlier, askTerm);
        termsKnown?.Invoke(terms);

        Lap("the terms between delimiters");
        var unanswered = new List<string>();
        int asked = 0, termAlone = 0;
        var withNote = new HashSet<string>(StringComparer.Ordinal);
        var noteOf = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var key in keys)
        {
            // a term alone: the glossary's word, between its asterisks
            if (syntax.TermsOf(key) is { Count: 1 } alone && key == syntax.Wrap(alone[0]) && terms.TryGetValue(Casing.Lower(alone[0])!, out var termWord))
            {
                lines[key] = syntax.Wrap(termWord);
                termAlone++;
                continue;
            }

            if (derived.IsDerived(key)) continue;
            // the braced shape of a text whose formatted shape an earlier pass answered: derived from that answer
            if (derived.Bare.TryGetValue(key, out var bareKey) && earlier(key) is null && earlier(bareKey) is not null) continue;

            // what the code proves of an entry of a list comes first, then what its tokens stand for, then its terms (the prototype's order)
            string? note = LineQuestion.Join(entryNotes is not null && entryNotes.TryGetValue(key, out var entryNote) ? entryNote : null, LineQuestion.TokenNote(key, tokens), TermNote(key, targetLanguage, terms, syntax));
            if (note is not null) { withNote.Add(key); noteOf[key] = note; }
            // a text the translation ALREADY holds is its answer and is not asked (the optimization of a file): what follows, the checks, reads it as it reads an asked one — with the note it would have been asked with
            if (existing is not null && existing.TryGetValue(key, out var held)) { lines[key] = held; continue; }
            asked++;
            if (askLine(key, note) is { } said) lines[key] = said;
            else unanswered.Add(key);
        }

        Lap(TextsAsked);
        // THE GAME'S NAMES (a text of two words or more, its last word in a capital, that the glossary does not hold as a term): whole, with the answers the main pass gave
        var wholeNames = keys.Where(k => !derived.Decorated.ContainsKey(k) && GameGlossary.IsNameText(k) && !terms.ContainsKey(Casing.Lower(k)!)).ToList();

        // A NAME THAT IS THE ODD ONE of the lines citing it: asked again with how they write it, kept when more of them hold the new answer. Measured on what an EARLIER pass answered when there is one (the prototype's second launch), else on what this main pass answered, before any repass
        var mainAnswers = new Dictionary<string, string>(lines, StringComparer.Ordinal);
        foreach (var key in keys) if (lines.ContainsKey(key) && earlier(key) is { } before) mainAnswers[key] = before;
        var realign = new NameRealign(keys, mainAnswers, syntax);
        // A SENTENCE GIVEN BACK AS IT IS (declined): asked once more, saying it is a line the player reads. A name or a title declined again is kept as it is. A sentence is told by its spaces between
        // letters, no language involved; never the game's own name, however the file capitalises it (asked again, « Back To The Dawn » came back « Retour à l'aube »). A text asked with a note is not
        // one: its note already said what it is; nor a braced shape that has an unbraced twin (the prototype's later runs derive it from the twin's answer, never ask it)
        int givenBackAsked = 0, givenBackChanged = 0;
        if (askAgain is not null)
        {
            string read = LineQuestion.ReadNote(targetLanguage);
            foreach (var key in keys.Where(k => !derived.IsDerived(k) && !derived.Bare.ContainsKey(k) && !noteOf.ContainsKey(k) && lines.TryGetValue(k, out var l) && l == k && GameGlossary.IsSentenceText(k)
                                                && !Names.Equals(k, gameName)))
            {
                givenBackAsked++;
                if (askLine(key, read) is { } again) { if (again != lines[key]) givenBackChanged++; lines[key] = again; }
            }
        }

        Lap("names and sentences given back");
        var realigned = new NameRealign.Result(new Dictionary<string, string>(), Array.Empty<NameRealign.Row>(), 0);
        if (askAgain is not null)
        {
            realigned = realign.Run(wholeNames, derived.IsDerived, targetLanguage, askLine);
            foreach (var (name, answer) in realigned.Answers) lines[name] = answer;
        }

        Lap("names asked again");
        // The words of names AFTER the texts, so that one Start goes to the end: they are asked shown what their names were just given (as a second launch of the
        // prototype would), and kept only where most of the names hold them. No text of this pass is asked with a word of names, so nothing is asked again for it.
        string? Answered(string text) => lines.TryGetValue(text, out var t) ? t : earlier(text);
        var (dropped, nameWordIds) = termPass.AskWordsOfNames(targetLanguage, Answered, askTerm);

        Lap("words of names");
        // A TERM WRITTEN BARE: a text that writes a term, or a name, without asterisks, whose answer lacks its word, is asked again with the glossary. After the words of names (a name's last word is read in
        // names), before the derived texts follow, as the prototype's per-line repair comes before them
        var bareCounts = new BareRepass.Counts(0, 0, 0);
        if (askAgain is not null)
        {
            var bare = new BareTerms(keys, wholeNames, terms, nameWordIds, holders.SelectMany(h => h.Spellings ?? Array.Empty<string>()), mainAnswers, realigned.Answers, realign, syntax);
            bareCounts = BareRepass.Run(bare, keys, derived.IsDerived, k => noteOf.GetValueOrDefault(k), earlier, lines, targetLanguage, askLine);
        }

        Lap("terms written bare");
        // A TEXT IN CAPITALS asked in small letters: the answer is taken unless it lost the text's form or the game's sentences write the earlier one more often. Decided for
        // every text first, then applied: a decision reads the other texts' answers.
        int capsAsked = 0, capsChanged = 0;
        if (askAgain is not null)
        {
            var smallWords = CapitalsRepass.SmallWords(keys);
            var decided = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var key in CapitalsRepass.Candidates(keys, derived.IsDerived, k => lines.TryGetValue(k, out var t) ? t : null))
            {
                string before = lines[key];
                if (CapitalsRepass.NoSmallUse(key, smallWords)) continue;

                string? note = LineQuestion.Join(LineQuestion.TokenNote(key, tokens), TermNote(key, targetLanguage, terms, syntax));
                string sent = CapitalsRepass.CaseOutsideMarkup(LineQuestion.Protect(key, tokens, out var map), upper: false);
                capsAsked++;
                string? small = askAgain(CapitalsRepass.Name, CapitalsRepass.Payload(sent, note));
                string? fromSmall = small is null ? null : LineQuestion.Unprotect(CapitalsRepass.CaseOutsideMarkup(small, upper: true), map);

                var citing = CapitalsRepass.Citing(key, keys, k => lines.TryGetValue(k, out var t) ? t : null, syntax);
                string now = CapitalsRepass.WhyNot(key, before, fromSmall, citing, out _) is null ? fromSmall! : before;
                if (!CapitalsRepass.SameAnswer(now, before)) decided[key] = now.TrimSpaces();
            }

            foreach (var (key, now) in decided) lines[key] = now;
            capsChanged = decided.Count;
        }

        Lap("texts in capitals");
        // AN ANSWER STILL IN THE SOURCE LANGUAGE: a title the model read as a request to it, a line it answered as an assistant, a line rephrased in the source language. The markup and the
        // slots are right, so the socle sees none. Asked again, told it is a line the player reads; asked a third time, told its answer stayed in the source language, only when that
        // answer REWORDS the line; an answer still in the source language gives no line (the game shows its own text rather than the model's paraphrase).
        int sourceAsked = 0;
        var noLine = new List<string>();
        if (askAgain is not null)
        {
            string from = string.IsNullOrEmpty(sourceLanguage) ? "the language of the text" : sourceLanguage;
            string read = LineQuestion.ReadNote(targetLanguage);
            bool Translated(SourceSideWords side, string key, string? answer) => answer is not null && answer != key && !side.StillSource(answer, key);
            var flagged = SourceSideWords.Flagged(keys, derived.IsDerived, k => lines.TryGetValue(k, out var t) ? t : null);
            var sourceLines = keys.Where(k => !derived.IsDerived(k) && lines.TryGetValue(k, out var t) && t != k).Select(k => (Key: k, Line: lines[k])).ToList();
            var side = new SourceSideWords(sourceLines);
            foreach (var (key, was) in flagged)
            {
                sourceAsked++;
                string? now = askLine(key, read);
                string? third = null;
                string earlierAnswer = now ?? was;
                if (!Translated(side, key, now) && SourceSideWords.Rewords(key, earlierAnswer))
                {
                    sourceAsked++;
                    third = askLine(key, SourceSideWords.Third(read, earlierAnswer, from, targetLanguage));
                }

                string? best = Translated(side, key, now) ? now : Translated(side, key, third) ? third : null;
                if (best is not null) lines[key] = best.TrimSpaces();
                else { lines.Remove(key); noLine.Add(key); }
            }
        }

        Lap("answers left in the source language");
        // ONE THING OF THE GAME, TWO WORDS: a word the lines split between two translations, that the model says names one thing, is made one: the lines writing the rarer are asked again
        var lexicon = new LexiconRepass.Counts(0, 0, 0, 0, 0);
        if (askAgain is not null && oneThing is not null)
        {
            lexicon = LexiconRepass.Run(keys, derived.IsDerived, wholeNames, lines, string.IsNullOrEmpty(sourceLanguage) ? "the language of the text" : sourceLanguage, targetLanguage, oneThing, askLine,
                                        askHarmonize, byHand);
        }

        Lap("words split two ways");
        // THE SAME TEXT IN ANOTHER CASE: the variants of a text by case alone are made one translation when most of them agree
        var caseCounts = new CaseVariantsRepass.Counts(0, 0);
        if (askAgain is not null) caseCounts = CaseVariantsRepass.Run(keys, derived.IsDerived, lines, targetLanguage, askLine, syntax);

        Lap("the same text in another case");
        // THE FINAL MARK: a text whose source ends a sentence with a mark and whose answer does not is asked once more, and the new answer kept when it ends with one
        int markAsked = 0, markKept = 0;
        if (askAgain is not null)
            foreach (var key in FinalMark.Lost(keys, derived.IsDerived, k => lines.TryGetValue(k, out var t) ? t : null, withNote.Contains))
            {
                markAsked++;
                if (FinalMark.Kept(askAgain(FinalMark.Name, key)) is { } kept) { lines[key] = kept; markKept++; }
            }

        Lap("final marks");
        // A WORD HALF IN ONE SCRIPT, HALF IN ANOTHER: last, on the line as every step left it
        var mixed = new MixedWordsRepass.Counts(0, 0, 0, 0);
        if (askAgain is not null)
            mixed = MixedWordsRepass.Run(keys, derived.IsDerived, withNote.Contains, lines, Writing.ScriptsOf(Languages.ScriptOf(targetLanguage)), askAgain);

        Lap("words half in two scripts");
        // what the game wraps whole in a pair of signs comes back wrapped (a stage direction is no plain line)
        foreach (var key in keys)
            if (!derived.IsDerived(key) && lines.TryGetValue(key, out var wrapped) && WrapperMarks.Keep(key, wrapped) is { } kept && kept != wrapped) lines[key] = kept;
        var followers = derived.Translate(k => lines.TryGetValue(k, out var t) ? t : null);
        foreach (var (key, translation) in followers) lines[key] = translation;

        Lap("derived texts");
        return new MainPassResult(lines, terms, unanswered, asked, holders.Count, termAlone, followers.Count, dropped, markAsked, markKept, capsAsked, capsChanged, sourceAsked, noLine.Count, caseCounts.Asked, caseCounts.Kept,
            lexicon.Splits, lexicon.OneThing, lexicon.Unanswered, lexicon.Asked, lexicon.Kept, mixed.Lines, mixed.Asked, mixed.Kept, mixed.HadNote,
            realigned.Odd, realigned.Answers.Count, bareCounts.Lines, bareCounts.Asked, bareCounts.Changed, givenBackAsked, givenBackChanged, termPass.Evidence, termPass.FromEvidence);
    }
}
