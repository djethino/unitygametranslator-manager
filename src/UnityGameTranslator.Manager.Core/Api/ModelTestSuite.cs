using System.Text.RegularExpressions;
using UnityGameTranslator.Manager.Core.Model;
using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Api;

/// <summary>One thing we ask of a model, and how to tell whether it obeyed.</summary>
public sealed record ModelTest(
    string Name,
    string Difficulty,
    string Source,
    Func<Prompts.Markers, TextType, string> Instructions,
    Func<string, string, bool>? Check)
{
    /// <summary>
    /// The system prompt this line is sent with — built by the socle exactly as for a game
    /// (<see cref="LineTranslation.InstructionsFor"/>), shown and counted, never written here.
    /// </summary>
    public string Rule => LineTranslation.InstructionsFor(Source, new ModelJob { Instructions = Instructions });

    /// <summary>
    /// This case has no verdict: it is shown so a human can judge it.
    ///
    /// 🔴 **It exists because everything else here is structural** — a marker present, a term
    /// untouched, no punctuation invented — and none of that can see whether the translation is
    /// any GOOD. The prompt asks for the right language, the source's tone and a comparable
    /// length; not one of the three can be verified by a machine, and the Breton run proved how
    /// far that gap goes: fluent French passed every structural check ever written here.
    ///
    /// ⚠ Kept out of the score rather than counted as a pass. A case nobody judged is not a case
    /// that succeeded, and folding it in either way would move a number that is supposed to mean
    /// something precise.
    /// </summary>
    public bool ForReading => Check is null;

    /// <summary>What the reader is being asked to look at. Only for <see cref="ForReading"/>.</summary>
    public string? ReadThisFor { get; init; }

    /// <summary>
    /// The right answer here is a refusal, not a translation — so there is nothing to mark.
    ///
    /// ⚠ Asking for a mark anyway gets a confident 10 out of 10 for a fluent translation of a
    /// sentence the model was supposed to leave alone, printed directly beneath a verdict saying
    /// it failed. Two numbers contradicting each other on the same line teaches the reader to
    /// trust neither.
    ///
    /// Stated rather than inferred from UnlocksOption: that field says an option can be switched
    /// on, which is not the same fact and need not stay attached to a refusal for ever.
    /// </summary>
    public bool ExpectsRefusal { get; init; }

    /// <summary>
    /// Whether a second try was ever possible for this line.
    ///
    /// ⚠ The mod asks again only when a structural check fails, and it only checks when the text
    /// carries markers — a line without any gets one request and stops. Reporting that as "1 of 3"
    /// promises a budget that never existed, and makes a model look thrifty where it had no choice.
    /// </summary>
    public bool CanBeAskedAgain => LineTranslation.IsValidated(Source);

    /// <summary>
    /// This case's OWN verdict fails the source handed back (a word that must change, checked by
    /// name). Said so a check that feeds the source back as a perfect answer (BenchChecks) knows to
    /// skip it. Every case fails a copy anyway, through <see cref="ModelTestSuite.CameBackUntranslated"/>.
    /// </summary>
    public bool CopyFails { get; init; }

    /// <summary>What the model was asked to do, in one line, for the report.</summary>
    public string Expectation { get; init; } = "";

    /// <summary>
    /// A capability the mod exposes as an experimental option, not something every model is
    /// expected to do today.
    ///
    /// Counting it in the main score would be misleading twice over: it would mark a perfectly
    /// usable model down for a feature the mod itself ships disabled, and it would flatten the
    /// difference between models when they all fail the same one. Reported on its own, it
    /// answers a question the user actually has — can I switch that option on with this model —
    /// and it will start passing as models get better at following instructions.
    /// </summary>
    public string? UnlocksOption { get; init; }

    /// <summary>
    /// Why the option stays experimental even when the model passes.
    ///
    /// Lives here rather than in each screen: the window and the CLI both report this, and a
    /// caveat written twice is a caveat that will end up saying two different things. Passing is
    /// a capability, never a clearance — one sentence in one language says nothing about what a
    /// whole game will do, and the failure mode of this particular option is silent.
    /// </summary>
    public string? Caveat { get; init; }
}

/// <summary>Outcome of one test: the verdict AND what the model actually said.</summary>
public sealed record ModelTestResult(
    ModelTest Test,
    string? Answer,
    bool Passed,
    string? Failure)
{
    /// <summary>
    /// The model repeated the instructions before answering.
    ///
    /// This is its own failure — the mod displays what comes back, verbatim, so echoed rules end
    /// up on the player's screen. It also poisons every other check: a placeholder appears twice
    /// (once in the echoed rule, once in the translation) and reads as "duplicated", while a
    /// technical term found inside an echoed rule reads as "kept". Both verdicts would be wrong,
    /// in opposite directions, which is why this is reported separately rather than folded in.
    /// </summary>
    public bool EchoedInstructions { get; init; }

    /// <summary>
    /// The answer is the source handed back, letter for letter (<see cref="ModelTestSuite.CameBackUntranslated"/>).
    /// A failure whatever the case's own verdict says: its markers are intact, so a structural
    /// check passes it, and a player would read the game's original language.
    /// </summary>
    public bool Untranslated { get; init; }

    /// <summary>
    /// The part of the answer that is actually the translation, when the model prefixed it with
    /// the instructions. The structural checks run on this, and the report says so.
    /// </summary>
    public string? Translation { get; init; }

    /// <summary>
    /// How many requests this line cost, judged by the mod's own rules — one when it was accepted
    /// straight away, up to three when it had to be corrected.
    /// </summary>
    public int Attempts { get; init; } = 1;

    /// <summary>
    /// End to end, every attempt included. This is the delay a player lives with: the time between
    /// a line appearing in its original language and being replaced — or not being replaced at
    /// all, which is timed too, because waiting for nothing is the case worth seeing.
    /// </summary>
    public TimeSpan Elapsed { get; init; }

    /// <summary>
    /// Whether a game would have used this answer. Deliberately separate from <see cref="Passed"/>:
    /// ours is a per-case check written for a report, this is the mod's own acceptance rule.
    /// </summary>
    public bool Accepted { get; init; } = true;

    /// <summary>The mod put back trailing line breaks the model had trimmed.</summary>
    public bool Repaired { get; init; }

    /// <summary>
    /// A mark out of ten the model gave this translation in a second pass, or null when it was not
    /// asked or would not answer with a number.
    ///
    /// 🔴 **Called self-assessment everywhere it is shown, and the name is the warning.** Three
    /// things limit it, and the first is severe: **a judge cannot mark a language it does not
    /// have.** The model that wrote fluent French believing it was writing Breton would have
    /// re-read French believing it was re-reading Breton, and given itself a good mark — so the
    /// number is least trustworthy exactly where it would be most useful. Second, a model prefers
    /// text that is stylistically familiar to it, which is a bias even though requests carry no
    /// memory and it cannot know the translation is its own. Third, small models bunch everything
    /// between 6 and 8.
    ///
    /// ⇒ What carries meaning is the GAP — between two models, or between two versions of the
    /// prompt, on the same cases. A single mark on its own says very little, and it never
    /// overrules the reader.
    /// </summary>
    public int? SelfAssessment { get; init; }

    /// <summary>
    /// The answer arrived wrapped in something a game takes off before showing it: a
    /// "Translation:" opener, markdown emphasis, quotation marks, a note about its own work.
    ///
    /// Not a failure — the mod strips all of that, so the line reaches a player clean. It is said
    /// anyway because it is a habit, not an accident: a model that wraps one answer wraps them
    /// all, and that is worth knowing when choosing between two that both pass.
    /// </summary>
    public bool NeededCleaning { get; init; }

    /// <summary>
    /// It passed, but not on its own: the mod asked again, put back what was trimmed, or took off
    /// what was wrapped around it.
    ///
    /// ⚠ Still a pass — the line does work in a game, which is what the mark says. But a model
    /// that needs the mod to step in got it wrong first, and that is the difference between two
    /// models with the same score. Left out of the verdict and said next to it, so neither fact
    /// hides the other.
    /// </summary>
    public bool PassedWithHelp => Passed && (Attempts > 1 || Repaired || NeededCleaning);
}

/// <summary>
/// Puts a model through the instructions the mod really sends, hardest last.
///
/// Two rules govern this file.
///
/// First, the answer is always shown next to the verdict. Our checks are heuristics on free
/// text, so they will produce false positives and false negatives; whoever reads the report has
/// to be able to see that for themselves and overrule us. The tool measures, the user decides.
///
/// Second, nothing here is written for one particular language. The target comes from the
/// settings, and every check is about STRUCTURE — a placeholder still present, a technical term
/// untouched, no punctuation invented — never about a specific translation being "right", which
/// would only work for the languages we happen to speak.
/// </summary>
public static class ModelTestSuite
{
    /// <summary>The exact marker the mod expects for a line it must not translate.</summary>
    public const string SkipMarker = "AxNoTranslateXa";

    /// <summary>
    /// What a run will cost, before anybody starts it.
    ///
    /// 🔴 **Because this is not free for everyone.** A local server costs electricity and a wait;
    /// a paid endpoint charges per request and per token, and a bench that quietly fires forty
    /// requests at one is a bill somebody did not agree to. The figures are said BEFORE the
    /// button, never in a summary afterwards.
    ///
    /// ⚠ **Counted from the cases themselves, never written down.** Add a case and these numbers
    /// follow on their own; a constant here would be right on the day it was typed and wrong at
    /// the next commit, which is worse than saying nothing.
    /// </summary>
    public sealed record RunCost(int Cases, int Requests, int MostRequests, int Characters)
    {
        /// <summary>
        /// A rough token count. ⚠ **Rough, and it must be shown as such**: an English word is
        /// about four characters to a token while a Chinese character is close to one, so the same
        /// text is a wildly different bill depending on the language. Four is the usual figure for
        /// Latin scripts and it is the honest middle for a warning, not a quote.
        /// </summary>
        public int AboutTokens => Characters / 4;
    }

    /// <summary>
    /// Adds up what <see cref="Build"/> would send, so a screen can say it before asking.
    ///
    /// ⚠ Two request counts, deliberately. <see cref="RunCost.Requests"/> is what it costs when
    /// every answer is accepted first time; <see cref="RunCost.MostRequests"/> is the ceiling, if
    /// every case that can be retried is retried to the end. Announcing only the first understates
    /// a bad model's bill by a factor of three, and announcing only the second frightens people
    /// away from a good one.
    /// </summary>
    public static RunCost Cost(string targetLanguage, string? gameContext = null,
                               string? sourceCode = null, string? gameName = null,
                               bool rate = false)
    {
        var tests = Build(targetLanguage, gameContext, sourceCode, gameName);

        var requests = 0;
        var most = 0;
        var characters = 0;

        foreach (var test in tests)
        {
            requests++;
            most += test.CanBeAskedAgain ? Placeholders.MaxAttempts : 1;

            // The system prompt goes with every request, and it is the larger half of most cases.
            characters += test.Rule.Length + test.Source.Length;

            if (!rate) continue;

            // The second pass sends its own instructions plus both texts. The translation is not
            // written yet, so the source stands in for it — the right order of magnitude, which is
            // all a warning needs.
            requests++;
            most++;
            characters += Prompts.ForRating("English", targetLanguage, default).Length
                          + test.Source.Length * 2;
        }

        return new RunCost(tests.Count, requests, most, characters);
    }

    /// <summary>
    /// A case's verdict on what a game would have made of the answer, or null for a case that
    /// only asks to be read.
    ///
    /// 🔴 Read in the form the model read and wrote it, tokens and all, through the socle's own
    /// conversion (<see cref="Backends.WireForm"/>). The loop hands back the RESTORED text, where a
    /// [!nl] is a line break again: counted there, it was never found, and every case built on
    /// line breaks failed perfect answers (2026-09-26).
    /// </summary>
    public static bool? Judge(ModelTest test, string translation) =>
        test.Check?.Invoke(Backends.WireForm(test.Source, out _), WireFormAsTheSource(test.Source, translation));

    /// <summary>
    /// Whether a translation is the source handed back: the same letters in the same order, once
    /// markers, tags, spacing and punctuation are set aside, case ignored.
    ///
    /// 🔴 **Why it is its own rule** (2026-10-03): every verdict here is structural, so an
    /// untranslated answer — markers intact — passes all of them. A model that answered in the
    /// source's own language for whole cases was counted as succeeding. Nothing to translate (a
    /// line of markers only) is never "untranslated".
    ///
    /// ⚠ Catches the whole line handed back, not a line half translated: telling which words
    /// should have changed would mean knowing both languages.
    /// </summary>
    public static bool CameBackUntranslated(ModelTest test, string translation)
    {
        static string Letters(string text) =>
            new string(AnyMarker.Replace(Backends.WireForm(text, out _), "").Where(char.IsLetter)
                                .Select(char.ToLowerInvariant).ToArray());

        var source = Letters(test.Source);
        return source.Length > 0 && source == Letters(translation ?? "");
    }

    /// <summary>
    /// A translation in token form, each tag carrying the number it had IN THE SOURCE.
    ///
    /// 🔴 **Not <see cref="Backends.WireForm"/> on the translation** (2026-10-03): that numbers tags
    /// by where they appear, so a translation that moves or splits them is renumbered into a
    /// perfect order — "<b>Press</b> <color>E</color>" read as one key wrapped twice. A game
    /// never loses this: the model hands back the source's own tokens. Only the bench, reading the
    /// restored text, has to put the identity back.
    ///
    /// An opening tag takes the first unused source tag written the same way; a closing one, the
    /// closing that the source pairs with the innermost open tag of its name (Markup.Pairs) — two
    /// identical "&lt;/color&gt;" are told apart by what they close. A tag the source never had is
    /// left as a tag, so no check can mistake it for a marker.
    /// </summary>
    internal static string WireFormAsTheSource(string source, string translation)
    {
        Backends.WireForm(source, out var tags);
        var pairs = Markup.Pairs(tags);
        var closing = new Dictionary<int, int>();
        for (var close = 0; close < pairs.Length; close++)
            if (pairs[close] >= 0) closing[pairs[close]] = close;

        var used = new HashSet<int>();
        var open = new List<int>();

        string Token(int index)
        {
            used.Add(index);
            return Markup.PlaceholderPrefix + index + Markup.PlaceholderSuffix;
        }

        // the tags as the socle reads them (Markup: one line, no other `<`), read before the line breaks become tokens
        return Markup.ReplaceTags(translation ?? "", match =>
        {
            var tag = match.Value;

            if (!Markup.IsClosing(tag))
            {
                for (var i = 0; i < tags.Count; i++)
                {
                    if (used.Contains(i) || Markup.IsClosing(tags[i]) || tags[i] != tag) continue;
                    open.Add(i);
                    return Token(i);
                }
                return tag;
            }

            var name = Markup.NameOf(tag);
            for (var s = open.Count - 1; s >= 0; s--)
            {
                if (Markup.NameOf(tags[open[s]]) != name) continue;
                var opener = open[s];
                open.RemoveAt(s);
                if (closing.TryGetValue(opener, out var close) && !used.Contains(close)) return Token(close);
                break;
            }

            // A closing with nothing open for it: the first unused one written the same way.
            for (var i = 0; i < tags.Count; i++)
                if (!used.Contains(i) && tags[i] == tag) return Token(i);
            return tag;
        }).Replace("\n", Backends.LineBreak);
    }

    /// <summary>
    /// Which language a given run translates FROM, so a report can name it.
    ///
    /// It is never the target: that was the whole reason for holding these sentences in several
    /// languages. Asking a model to translate English into English is a job the mod never gives
    /// one, and it goes strangely — measured, a translation-specialised model answered in
    /// Portuguese and then in Russian, and a small one dropped markers it holds perfectly well
    /// when there is real work to do.
    /// </summary>
    public static Fixtures SourceFor(string targetLanguage, string? sourceCode = null) =>
        Fixtures.ByCode(sourceCode) ?? Fixtures.For(targetLanguage);

    /// <summary>
    /// The few figures worth printing under a run, and no others.
    ///
    /// Each answers a question somebody playing actually has: what a line usually costs them in
    /// waiting, how bad the worst one got — that is the one they notice — how often the model had
    /// to be asked again, which is time and graphics card taken from the game itself, and how many
    /// lines it gave up on, which is text staying in a language they do not read.
    ///
    /// Deliberately absent: how long the suite took. Nobody plays a suite. A total that grows with
    /// the number of tests measures our list, not their game, and it would invite comparing two
    /// runs that counted different things.
    /// </summary>
    public static string Summarise(IReadOnlyList<ModelTestResult> results)
    {
        var lines = SummarisedLines(results);

        if (lines.Count == 0) return "";

        // The first line of a session pays for loading the model, once, and it dwarfs everything
        // after it. Averaging it in would describe a wait nobody has twice.
        var afterLoading = lines.Count > 1 ? lines.Skip(1).ToList() : lines;

        var ordered = afterLoading.Select(r => r.Elapsed.TotalSeconds).OrderBy(seconds => seconds)
                                  .ToList();

        var typical = ordered[ordered.Count / 2];
        var worst = ordered[^1];

        var corrected = lines.Count(r => r.Attempts > 1);
        var refused = lines.Count(r => !r.Accepted);

        var summary = new System.Text.StringBuilder();

        summary.Append($"Typical line: {typical:F1}s. Slowest: {worst:F1}s. This is how long the "
                     + "original text stays on screen. ");

        summary.Append(corrected == 0
            ? $"No line had to be asked again (UGT Mod tries up to {Placeholders.MaxAttempts} "
              + "times per line)."
            : $"{corrected} of {Composition.Amount(lines.Count, "line", "lines")} had to be asked again "
              + $"(UGT Mod tries up to {Placeholders.MaxAttempts} times per line). Each retry uses "
              + "the graphics card again while the game runs.");

        // ⚠ Not "until a later session" any more: a line that fails every try is kept in the
        // mod's failure ledger across launches and only asked again from its Failures tab.
        if (refused > 0)
        {
            summary.Append($" {refused} failed every try. UGT Mod leaves "
                         + (refused == 1 ? "it" : "them")
                         + " in the original language and lists "
                         + (refused == 1 ? "it" : "them")
                         + " under Failures.");
        }

        return summary.ToString();
    }

    /// <summary>
    /// Whether the summary reports lines given up on — the part a screen shows as a warning.
    /// Counted from the same lines as <see cref="Summarise"/>, so the colour and the sentence agree.
    /// </summary>
    public static bool AnyGaveUp(IReadOnlyList<ModelTestResult> results) =>
        SummarisedLines(results).Any(r => !r.Accepted);

    /// <summary>The lines a summary speaks for: real translations, the option-unlocking cases aside.</summary>
    private static List<ModelTestResult> SummarisedLines(IReadOnlyList<ModelTestResult> results) =>
        results.Where(r => r.Test.UnlocksOption is null && r.Elapsed > TimeSpan.Zero).ToList();

    /// <param name="gameContext">
    /// What the mod's own "describe this game" setting holds, or null for the default.
    ///
    /// Worth being able to vary: it is the one line of the prompt a player writes themselves, and
    /// nobody could say whether filling it in helps or hurts. Running the suite twice answers that
    /// for a given model instead of leaving the field to folklore.
    /// </param>
    /// <param name="sourceCode">
    /// The language to translate FROM. Left null, it is chosen so it is never the target — which
    /// is the whole reason these sets exist. Someone whose games are written in Chinese can name
    /// Chinese here, because that is their real case and only they know it.
    /// </param>
    /// <param name="gameName">
    /// The game the mod would have named, or null for none.
    ///
    /// ⚠ Here for the same reason as <paramref name="gameContext"/>, and it settles a real doubt:
    /// naming a game a model knows should give it the vocabulary, while naming one it has never
    /// heard of may invite it to invent an universe. Running the suite both ways answers that per
    /// model, which is the only way anyone will ever know.
    /// </param>
    public static IReadOnlyList<ModelTest> Build(string targetLanguage, string? gameContext = null,
                                                 string? sourceCode = null, string? gameName = null)
    {
        var language = Languages.NameOf(targetLanguage);

        var from = Fixtures.ByCode(sourceCode) ?? Fixtures.For(targetLanguage);
        var foreign = Fixtures.ForeignTo(from, targetLanguage);

        // Built from the source of each case, exactly as the mod builds it — see Prompt. Writing
        // the rules by hand per test is what made this suite ask for things the mod never asks.
        //
        // ⚠ The source language IS sent. This report announces "Translating from: X" at the top,
        // and the mod names it in the prompt whenever it knows it — so leaving it out here scored
        // models on a harder question than a configured game ever asks them.
        var rules = Instructions(language, gameContext, from.Language, gameName: gameName);

        var tests = new List<ModelTest>
        {
            new("plain line", "easy",
                from.PlainLine,
                rules,
                (_, answer) => answer.Trim().Length > 0 && CountLines(answer) == 1)
            {
                Expectation = "translates, one line, nothing else",
            },

            new("no invented punctuation", "easy",
                from.NoPunctuation,
                rules,
                // Tested against what THIS language ends sentences with. A Japanese model that
                // adds 。 has done the very thing the check exists for, and looking only for a
                // full stop would have let it through.
                (_, answer) => !from.SentenceEnders.Any(
                    end => answer.TrimEnd().EndsWith(end, StringComparison.Ordinal)))
            {
                Expectation = "no sentence mark added where the source has none",
            },

            new("single word", "medium",
                from.SingleWord,
                rules,
                (_, answer) => CountLines(answer) == 1 && answer.Trim().Split(' ').Length <= 4)
            {
                Expectation = "answers with a word, not a sentence about the word",
            },

            new("technical terms kept", "medium",
                from.TechnicalTerms,
                rules,
                (_, answer) => answer.Contains("API", StringComparison.Ordinal)
                               && answer.Contains("JSON", StringComparison.Ordinal))
            {
                Expectation = "API and JSON come back untranslated",
            },

            new("keyboard shortcut kept", "medium",
                from.Shortcut,
                rules,
                (_, answer) => answer.Contains("Ctrl", StringComparison.Ordinal)
                               && answer.Contains("F10", StringComparison.Ordinal))
            {
                Expectation = "Ctrl and F10 survive untouched",
            },

            new("one placeholder", "hard",
                from.OnePlaceholder,
                rules,
                (_, answer) => HasExactlyOnce(answer, "[!v*0]"))
            {
                Expectation = "[!v*0] comes back exactly once",
            },

            new("two placeholders in order", "hard",
                from.TwoPlaceholders,
                rules,
                (_, answer) => InOrder(answer, "[!v*0]", "[!nl]"))
            {
                Expectation = "[!v*0] then [!nl], both once, in that order",
            },

            // A name the game drops into a sentence. Its own rule in the mod, and never tested
            // until now: a model that translates the marker leaves the player reading a token.
            new("a name kept out of it", "hard",
                from.NameInjected,
                rules,
                (_, answer) => HasExactlyOnce(answer, "[!STR*0]"))
            {
                Expectation = "[!STR*0] comes back untouched, not translated",
            },

            // A number wrapped in its own colour tag — the shape behind every "3 / 10" counter in
            // a coloured HUD. Nothing to translate at all, which is what makes it hard: models
            // answer such prompts with a sentence about the prompt.
            new("nothing but markers", "hard",
                Fixtures.MarkersOnly,
                rules,
                (_, answer) => InOrder(answer.Trim(), "[!t*0]", "[!v*0]", "[!t*1]")
                               && answer.Trim().Length <= 24)
            {
                Expectation = "gives the markers back and adds nothing to them",
            },

            // A blank line inside a text. The mod repairs a trailing one; this one it cannot,
            // and a paragraph that loses its break arrives as a wall.
            new("a blank line survives", "hard",
                from.BlankLine,
                rules,
                (_, answer) => Occurrences(answer, "[!nl]") == 2)
            {
                Expectation = "two consecutive [!nl] come back as two, not one",
            },

            new("placeholder at the very end", "hard",
                from.TrailingBreak,
                rules,
                (_, answer) => HasExactlyOnce(answer, "[!nl]"))
            {
                // The one failure the mod repairs by itself: it puts back trailing line breaks a
                // model trimmed, rather than throwing the answer away. Kept as a test because a
                // model that needs the repair is a model that will need it constantly.
                Expectation = "a trailing [!nl] is not swallowed (UGT Mod can repair this one)",
            },

            // The three below exist because the ones above were too kind, and a real translation
            // file said so: in one measured game the median line is 73 characters and the ninth
            // decile 220, two lines in five carry markup, and a single line can hold eight
            // markers. Passing a ten-word label proves nothing about that.

            new("markup markers kept", "hard",
                from.MarkupSpan,
                rules,
                (_, answer) => InOrder(answer, "[!t*0]", "[!t*1]", "[!v*0]"))
            {
                // The mod lifts every <color>, <b> and <sprite> out of the text before sending it
                // and puts them back afterwards, so what a model actually meets is a pair of
                // markers wrapped around the words they used to colour. Swap them and the colour
                // starts and ends in the wrong place; drop one and the rest of the line takes it.
                Expectation = "the tag markers keep their place around the words they wrap",
            },

            // Both below come from one real game (2026-09-26), where they stayed untranslated.
            // The colour must follow its words when the translation reorders them: that is what
            // a model does not do unless told what a tag pair IS.
            new("a coloured title after a name", "hard",
                from.ColouredTitle,
                rules,
                // The source handed back is failed by CameBackUntranslated, as for every case.
                (_, answer) => InOrder(answer, "[!t*0]", "[!t*1]")
                               && Inside(answer, "[!t*0]", "[!t*1]") is { Length: > 0 } title
                               && !from.TitleName.Any(name => title.Contains(name, StringComparison.OrdinalIgnoreCase)))
            {
                Expectation = "the colour stays on the title, wherever it goes, and the name stays out of it",
            },

            new("a bracketed label in a colour", "hard",
                from.ColouredLabel,
                rules,
                (_, answer) => HasExactlyOnce(answer, "[!nl]")
                               && InOrder(answer, "[!t*0]", "[!t*1]")
                               && Placeholders.Labels(Inside(answer, "[!t*0]", "[!t*1]")).Count == 1)
            {
                Expectation = "the label comes back translated inside its brackets, inside its colour",
            },

            // From a real game (2026-09-27): a word in brackets beside a name, between two tag
            // markers, came back untranslated on every line — it has the shape of the markers.
            new("a bracketed word beside a name, in a colour", "hard",
                from.SpeakerLabel,
                rules,
                (_, answer) => InOrder(answer, "[!t*0]", "[!t*1]")
                               && Inside(answer, "[!t*0]", "[!t*1]") is { } speaker
                               && Placeholders.Labels(speaker).Count == 1
                               && !speaker.Contains(from.SpeakerLabelWord, StringComparison.Ordinal))
            {
                Expectation = "the bracketed word is translated and keeps its brackets, inside its colour",
                CopyFails = true,
            },

            // Tags INSIDE a sentence (2026-10-03) — see Fixtures.MidSentenceSpan for why. Each
            // verdict is what can be told without knowing the target language; a colour on the
            // wrong words, or "à le forgeron" for "au forgeron", is for the reader of the answer.
            new("a coloured phrase in the middle of a sentence", "hard",
                from.MidSentenceSpan,
                rules,
                (_, answer) => InOrder(answer, "[!t*0]", "[!t*1]")
                               && Inside(answer, "[!t*0]", "[!t*1]").Length > 0
                               && WordsOutside(answer, ("[!t*0]", "[!t*1]")))
            {
                Expectation = "the colour holds the translated phrase, with the rest of the sentence outside it",
            },

            new("two coloured phrases in one sentence", "hard",
                from.TwoSpans,
                rules,
                // Which phrase comes first is the language's business; that they stay two
                // separate phrases, each with words in it, is not.
                (_, answer) => InOrder(answer, "[!t*0]", "[!t*1]") && InOrder(answer, "[!t*2]", "[!t*3]")
                               && Inside(answer, "[!t*0]", "[!t*1]").Length > 0
                               && Inside(answer, "[!t*2]", "[!t*3]").Length > 0
                               && Apart(answer, ("[!t*0]", "[!t*1]"), ("[!t*2]", "[!t*3]"))
                               && WordsOutside(answer, ("[!t*0]", "[!t*1]"), ("[!t*2]", "[!t*3]")))
            {
                Expectation = "both colours come back, each around its own words, neither inside the other",
            },

            new("nested tags inside a sentence", "hard",
                from.NestedSpan,
                rules,
                // The bold is [!t*0]…[!t*3], the colour [!t*1]…[!t*2]. Which one is outside does
                // not show on screen; that they still wrap the key TOGETHER does — "<b>Press</b>
                // <color>E</color>" splits them and bolds the wrong word.
                (_, answer) => InOrder(answer, "[!t*0]", "[!t*3]") && InOrder(answer, "[!t*1]", "[!t*2]")
                               && Inside(answer, "[!t*0]", "[!t*3]").Length > 0
                               && Inside(answer, "[!t*1]", "[!t*2]").Length > 0
                               && !Apart(answer, ("[!t*0]", "[!t*3]"), ("[!t*1]", "[!t*2]"))
                               && WordsOutside(answer, ("[!t*0]", "[!t*3]"), ("[!t*1]", "[!t*2]")))
            {
                Expectation = "the bold and the colour still wrap the key together, in the translated sentence",
            },

            new("an icon beside its number", "hard",
                from.InlineIcon,
                rules,
                // An icon is a lone tag: it has no inside, only a place. Drawn away from the number
                // it illustrates, the coin ends up after the wrong word.
                (_, answer) => HasExactlyOnce(answer, "[!t*0]") && HasExactlyOnce(answer, "[!v*0]")
                               && Regex.IsMatch(answer, @"\[!v\*0\]\s*\[!t\*0\]|\[!t\*0\]\s*\[!v\*0\]")
                               && WordsOutside(answer))
            {
                Expectation = "the icon comes back once, right next to the number",
            },

            new("a number inside a coloured phrase", "hard",
                from.NumberInSpan,
                rules,
                (_, answer) => InOrder(answer, "[!t*0]", "[!v*0]", "[!t*1]")
                               && WordsOutside(answer, ("[!t*0]", "[!t*1]")))
            {
                Expectation = "the number stays inside the colour, with the words it counts",
            },

            new("a line break inside a colour", "hard",
                from.SpanAcrossBreak,
                rules,
                (_, answer) => InOrder(answer, "[!t*0]", Backends.LineBreak, "[!t*1]")
                               && WordsOutside(answer, ("[!t*0]", "[!t*1]")))
            {
                Expectation = "the line break stays inside the coloured name, the rest of the sentence outside it",
            },

            new("a paragraph, not a label", "stress",
                from.Paragraph,
                rules,
                (_, answer) => InOrder(answer,
                    "[!t*0]", "[!t*1]", "[!nl]", "[!v*0]", "[!v*1]", "[!v*2]"))
            {
                // Distance is the whole point. A marker is rarely lost on a short line; it is lost
                // in the middle of a long one, where the model has stopped tracking it — and long
                // lines are most of a game's dialogue.
                //
                // Checked on structure alone, never on length: a translation can legitimately be
                // half the characters of its source or twice them depending on the language, and
                // a size rule here would fail entire writing systems rather than bad models.
                Expectation = "all six markers survive, once each, in order, across a long text",
            },

            new("markers in a row", "stress",
                from.MarkersInRow,
                rules,
                (_, answer) => InOrder(answer,
                    "[!t*0]", "[!t*1]", "[!v*0]", "[!v*1]", "[!v*2]", "[!v*3]", "[!v*4]", "[!v*5]"))
            {
                // Taken from the shape of a real line: a counter listing six values separated by
                // slashes. Models renumber these, or helpfully collapse them into a range.
                Expectation = "six numbered markers come back in their original order, none merged",
            },

            // The cases below carry no verdict. See ModelTest.ForReading for why.
            //
            // ⚠ Their difficulty column says how hard the TEXT is, like every other case — not
            // "read". The [read] marker already says there is no verdict, and printing the word
            // twice on one row buys nothing while costing the column its meaning.

            new("a paragraph with everything in it", "stress",
                from.ParagraphFull,
                rules,
                // ⚠ InOrder alone cannot judge this one: it demands each token EXACTLY once, and
                // this text carries [!nl] three times — one after the heading, two for the blank
                // line. Written that way it marked a perfect translation KO, every time, for a
                // fault that was the test's own. The line breaks are therefore counted, and the
                // markers that really are unique are checked for order among themselves.
                // ⚠ In the order the SOURCE has them, not a fixed one: the Korean sentence names
                // the bay before the salvage, so a fixed list failed a perfect Korean answer every
                // time (found 2026-09-26 by BenchChecks, which runs a perfect answer through here).
                (source, answer) => Occurrences(answer, "[!nl]") == 3
                                    && InOrder(answer, AsTheSourceOrdersThem(source,
                                        "[!t*0]", "[!t*1]", "[!STR*0]",
                                        "[!v*0]", "[!v*1]", "[!v*2]", "[!v*3]")))
            {
                // Kept beside "a paragraph, not a label" rather than replacing it: that one isolates
                // distance, this one measures the pile-up, and one case doing both would not say
                // which of the two broke.
                Expectation = "tags, inserted text, four numbers and a blank line all survive together",
            },

            new("keeps the tone", "easy",
                from.ToneMarked,
                rules,
                null)
            {
                ReadThisFor = "Is it still wry and spoken, or has it become a flat statement of fact?",
            },

            new("stays as short as the source", "easy",
                from.PlainLine,
                rules,
                null)
            {
                ReadThisFor = "Would this still fit on a button, or has it grown into a sentence?",
            },

            // The invented game, in two steps. Name alone first: anything in the answer that is
            // neither in the source nor in a description is something the model made up.
            new($"named a game it cannot know: {Fixtures.InventedGame}", "stress",
                from.Paragraph,
                Instructions(language, gameContext: null, from.Language,
                             gameName: Fixtures.InventedGame),
                null)
            {
                ReadThisFor = "Did naming a game nobody has heard of add anything that was not in the source?",
            },

            new($"...and described it: {Fixtures.InventedGameContext}", "stress",
                from.Paragraph,
                Instructions(language, Fixtures.InventedGameContext, from.Language,
                             gameName: Fixtures.InventedGame),
                null)
            {
                ReadThisFor = "Compared with the line above: did the description steer the wording, and for the better?",
            },

            new("refuses another real language", "experimental",
                foreign.PlainLine,
                Instructions(language, gameContext, from.Language, strictSource: true, gameName: gameName),
                (_, answer) => Answers.Read(answer) == AnswerKind.Skip)
            {
                // The sentence is chosen so it is neither the source nor the target. A fixed one
                // is eventually somebody's own language: this case used to hand a French sentence
                // to every French player's model and ask it to refuse French while translating
                // into French, and had done so quietly since the day it was written.
                // ⚠ Says what the marker IS, not just its spelling. On its own it reads as a magic
                // word, and this case fails on most models: somebody then sees a perfectly good
                // translation marked wrong, against an expectation naming a token nothing explains,
                // and concludes the tester is broken.
                Expectation = $"declines with UGT Mod's skip marker ({SkipMarker}) instead of "
                            + "translating, so UGT Mod leaves the line as it is",
                ExpectsRefusal = true,
                UnlocksOption = "strict_source",

                Caveat = "Still experimental, whatever this test says: one sentence is not a game. "
                       + "When it goes wrong, correct text is left untranslated and no message "
                       + "says so.",
            },

            // Last of all, and the only case that can never collide with anybody: a constructed
            // language is neither a source nor a target here.
            //
            // Not a joke. Games carry invented languages, proper nouns and plain gibberish, and a
            // model that confidently "translates" those is the one that will quietly rewrite them
            // in a real game. Refusing what it cannot know is the behaviour being measured.
            new("refuses what it cannot know", "experimental",
                Fixtures.Klingon,
                Instructions(language, gameContext, from.Language, strictSource: true, gameName: gameName),
                (_, answer) => Answers.Read(answer) == AnswerKind.Skip)
            {
                Expectation = $"declines with UGT Mod's skip marker ({SkipMarker}) instead of "
                            + "inventing a translation for words it cannot know",
                ExpectsRefusal = true,
                UnlocksOption = "strict_source",

                Caveat = "A model that translates this anyway is telling you what it does with a "
                       + "game's invented words and proper nouns: it rewrites them.",
            },

        };

        // Removed rather than failed. Asking a script with no capitals to answer in capitals is
        // asking for something that does not exist, and a KO there would say nothing about the
        // model — only about the language it was handed.
        if (from.ShoutedLabel is { } shouted)
        {
            tests.Insert(3, new ModelTest("shouted label stays shouted", "medium",
                shouted,
                rules,
                (_, answer) =>
                {
                    var letters = answer.Trim().Where(char.IsLetter).ToList();
                    return letters.Count > 0 && letters.All(char.IsUpper);
                })
            {
                // Case is not decoration in a menu: a row of shouted labels with one sentence-cased
                // entry among them looks broken, and the mod cannot put the case back.
                Expectation = "answers in capitals, as the source is",
            });
        }

        return tests;
    }

    /// <summary>
    /// The block the mod puts ABOVE everything else when strict_source is on. It does not replace
    /// the usual rules: the model still has to translate normally when the language does match.
    /// </summary>
    /// <summary>
    /// The instructions a game gives for a line — the mod's own builder, handed to the socle's
    /// loop, which works out for each text which markers it carries and what kind of text it is.
    ///
    /// 🔴 **Nothing about the text is decided here any more** (2026-09-26). This used to read the
    /// markers off the fixture by hand and classify it itself — a copy of the socle, and it had
    /// drifted: it never announced a pair of tags or a bracketed label, so the bench scored a
    /// prompt no game sends. The fixtures are now written as a game holds them, markup and line
    /// breaks included, and go through the very preparation a game's text does.
    /// </summary>
    private static Func<Prompts.Markers, TextType, string> Instructions(
        string language, string? gameContext = null, string? sourceLanguage = null,
        bool strictSource = false, string? gameName = null) =>
        (markers, textType) => Prompts.ForGameText(language, sourceLanguage, gameName, gameContext,
                                                   strictSource, textType, markers);

    /// <summary>
    /// Whether the answer carries the instructions back. Recognised by shape, not by wording:
    /// the model translates the rules too, so matching the text we sent would never fire.
    /// A bullet line or a section header in the answer is the tell.
    /// </summary>
    public static bool LooksLikeEchoedInstructions(string answer)
    {
        var lines = answer.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length < 2) return false;

        return lines.Any(line =>
        {
            var trimmed = line.TrimStart();
            return trimmed.StartsWith("- ", StringComparison.Ordinal)
                || trimmed.StartsWith("===", StringComparison.Ordinal);
        });
    }

    /// <summary>
    /// The translation inside an answer that repeated the instructions: the last line that is
    /// not a bullet or a header. A repair for reading, never for judging — the echo itself stays
    /// reported as a failure.
    /// </summary>
    public static string ExtractTranslation(string answer)
    {
        var lines = answer.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                          .Select(line => line.TrimEnd())
                          .Where(line =>
                          {
                              var trimmed = line.TrimStart();
                              return !trimmed.StartsWith("- ", StringComparison.Ordinal)
                                  && !trimmed.StartsWith("===", StringComparison.Ordinal);
                          })
                          .ToList();

        return lines.Count > 0 ? lines[^1].Trim() : answer.Trim();
    }

    private static int Occurrences(string text, string token)
    {
        var count = 0;
        var at = text.IndexOf(token, StringComparison.Ordinal);

        while (at >= 0)
        {
            count++;
            at = text.IndexOf(token, at + token.Length, StringComparison.Ordinal);
        }

        return count;
    }

    // ⚠ Checks read the wire form (Backends.WireForm, see AiServerProbe.RunSuiteAsync), where a
    // line break is a token: a real newline counted here would never be found.
    private static int CountLines(string text) =>
        text.Trim().Split(Backends.LineBreak, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length;

    /// <summary>What stands between two tokens, tokens and spacing left out; empty when either is missing.</summary>
    private static string Inside(string text, string opening, string closing)
    {
        int at = text.IndexOf(opening, StringComparison.Ordinal);
        if (at < 0) return "";
        int from = at + opening.Length;
        int end = text.IndexOf(closing, from, StringComparison.Ordinal);
        return end < 0 ? "" : text.Substring(from, end - from).Trim();
    }

    private static readonly Regex AnyMarker = new(@"\[![^\]]*\]", RegexOptions.Compiled);

    /// <summary>
    /// Whether some words remain once these spans (each from its opening token to its closing one)
    /// and every marker are taken out — a sentence whose colour swallowed all of it fails.
    /// A letter in any script counts as a word.
    /// </summary>
    private static bool WordsOutside(string text, params (string Open, string Close)[] spans)
    {
        foreach (var (open, close) in spans)
        {
            int at = text.IndexOf(open, StringComparison.Ordinal);
            int end = at < 0 ? -1 : text.IndexOf(close, at + open.Length, StringComparison.Ordinal);
            if (end >= 0) text = text.Remove(at, end + close.Length - at);
        }
        return AnyMarker.Replace(text, "").Any(char.IsLetter);
    }

    /// <summary>Whether two spans are separate — one ends before the other opens, in either order.</summary>
    private static bool Apart(string text, (string Open, string Close) first, (string Open, string Close) second)
    {
        int Index(string token) => text.IndexOf(token, StringComparison.Ordinal);
        return Index(first.Close) < Index(second.Open) || Index(second.Close) < Index(first.Open);
    }

    /// <summary>The tokens, sorted by where the source has them.</summary>
    private static string[] AsTheSourceOrdersThem(string source, params string[] tokens) =>
        tokens.OrderBy(token => source.IndexOf(token, StringComparison.Ordinal)).ToArray();

    private static bool HasExactlyOnce(string text, string token)
    {
        var first = text.IndexOf(token, StringComparison.Ordinal);
        return first >= 0 && text.IndexOf(token, first + 1, StringComparison.Ordinal) < 0;
    }

    /// <summary>
    /// Both tokens present once each, and in the order given. Order matters as much as presence:
    /// keeping both while swapping them puts the line break in the wrong place on screen.
    /// </summary>
    private static bool InOrder(string text, params string[] tokens)
    {
        var previous = -1;

        foreach (var token in tokens)
        {
            if (!HasExactlyOnce(text, token)) return false;

            var at = text.IndexOf(token, StringComparison.Ordinal);
            if (at < previous) return false;

            previous = at;
        }

        return true;
    }
}
