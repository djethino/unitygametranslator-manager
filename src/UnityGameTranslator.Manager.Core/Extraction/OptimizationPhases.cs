using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// THE PHASES OF THE OPTIMIZATION, in the order they run, and the words a person reads for each (<see cref="SmartOperations.Optimization"/>). It starts from a translation file that exists and makes a file of
/// the format 2 of it: its terms and their words, its checks, the sentences that repeat as templates, its links. It never translates a line that is not translated yet, but for the keys the game captured with no
/// translation, and only when the person asked (<see cref="OptimizationPhases.Captured"/>).
///
/// ⚠ The order is the one of the DATA, not the first list drawn: the terms come first (a text is asked with the words of the terms it holds), the links LAST, because they are found in the text the lines end with
/// (a check that rewrites a line would undo the links found before it), and the templates before them (no question: they are deduced from the lines), because a line a template answers is not written twice. A phase that asks no model (<see cref="PassPhase.AsksAModel"/>) holds no register of the ledger and no kind of action.
/// There is no phase for the numbers and the names inside texts: a key of a translation file is a text the mod saw shown, with its numbers already marked; the tokens come with the file (`_lists.tokens`).
/// </summary>
public static class OptimizationPhases
{
    /// <summary>The keys the game captured with no translation yet: asked only when the person ticked it.</summary>
    public const string Captured = "captured";

    internal static readonly IReadOnlyList<PassPhase> All = new[]
    {
        new PassPhase("reading", "Translation file", Array.Empty<string>(), Array.Empty<string>()),
        new PassPhase("terms", "Terms", new[] { "glossary" }, new[] { "glossary" }),
        // asked after the terms: a text is asked with the words of the terms it holds
        new PassPhase(Captured, "Captured texts", new[] { "translation" }, new[] { "translation" }),
        // what checks the lines, as the extraction's step 6 does: a text asked again is kept in the translation's register, the lexicon in its own
        new PassPhase("controls", "Checks", new[] { "lexicon" }, new[] { "translation", "glossary" }, RepassesIn: "translation"),
        // deduced from the lines, no question
        new PassPhase("templates", "Templates", Array.Empty<string>(), Array.Empty<string>()),
        new PassPhase("links", "Links", Array.Empty<string>(), Array.Empty<string>()),
    };

    internal static string TitleOf(string phaseId) => phaseId switch
    {
        "reading" => "Read the translation file",
        Captured => "Translate the texts captured with no translation",
        "terms" => "Find the terms and their words",
        "controls" => "Check the lines",
        "templates" => "Find the sentences that repeat",
        "links" => "Link the lines to the terms",
        _ => phaseId,
    };

    internal static string LeftWords(string phaseId, int count) => phaseId switch
    {
        Captured => Composition.Amount(count, "text", "texts") + " not translated",
        "terms" => Composition.Amount(count, "term", "terms") + " without a word",
        "controls" => Composition.Amount(count, "check", "checks") + " the model could not answer",
        _ => Composition.Amount(count, "question", "questions") + " the model could not answer",
    };

    internal static string LeftEffect(string phaseId) => phaseId switch
    {
        Captured => "They stay untranslated in the game.",
        "terms" => "Those terms are not fixed: their lines keep the words they have.",
        "controls" => "Those lines keep the words they have.",
        _ => "Those questions were left without an answer.",
    };

    internal static string CountWords(string id, int count) => id switch
    {
        "reading" => Composition.Amount(count, "line", "lines"),
        Captured => Composition.Amount(count, "text", "texts"),
        "terms" => Composition.Amount(count, "term", "terms"),
        "templates" => Composition.Amount(count, "template", "templates"),
        "links" => Composition.Amount(count, "line linked", "lines linked"),
        _ => Composition.Amount(count, "line", "lines"),
    };
}
