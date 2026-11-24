using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Install;
using UnityGameTranslator.Manager.Core.Model;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>What an optimization is about to be asked to do: the translation file as it was read, what is chosen, and what the game's mod reads.</summary>
/// <param name="Reading">The game's translation file read (<see cref="OptimizationFile"/>), or null when the game has none.</param>
/// <param name="ModReadsFormat">The format the game's installed mod reads (<see cref="GameReport.ModReadsFormat"/>).</param>
/// <param name="CannotApply">Why what a pass makes could never be put in this game now (the account the game is signed in with), or null: said before a pass of hours, as the extraction does.</param>
public sealed record OptimizationPassInputs(OptimizationRead? Reading, string? From, string? Into, SmartServer Server, Func<string, SmartChoice> ChoiceOf, int ModReadsFormat, string? CannotApply = null);

/// <summary>
/// WHAT AN OPTIMIZATION NEEDS BEFORE IT STARTS, said before the click where the control is greyed — never found out by clicking (the extraction's rule, <see cref="SmartPassPlan"/>). It needs no game folder: it starts
/// from the translation file the game has. Every reason is a sentence with the way out; the same words as the extraction for what they share (<see cref="SmartPassPlan.SetupRefusals"/>).
/// </summary>
public static class OptimizationPlan
{
    /// <summary>What a game with no translation says: there is nothing to optimize, and where one is made.</summary>
    public const string NoFile = "This game has no translation yet, so there is nothing to optimize. Extraction makes one.";

    /// <summary>The format of the file an optimization makes: it always holds the game's lists, so it is a file of the format 2.</summary>
    public static readonly int ResultFormat = TranslationFormat.OfContent(true, Array.Empty<TranslationLine>());

    /// <summary>The kinds of action the optimization asks, all of its phases together.</summary>
    public static IEnumerable<string> Kinds => SmartOperations.Optimization.Phases.SelectMany(p => p.Kinds).Distinct();

    /// <summary>Every reason the optimization cannot start now, in the order a person fixes them; empty when it may.</summary>
    /// <param name="kinds">The kinds of action asked in this run (a phase run alone), or null for all of them.</param>
    public static IReadOnlyList<SmartRefusal> Refusals(OptimizationPassInputs i, IReadOnlyCollection<string>? kinds = null)
    {
        if (i.CannotApply is { } cannot) return new[] { new SmartRefusal(cannot, SmartWayOut.None) };
        if (i.Reading is null) return new[] { new SmartRefusal(NoFile, SmartWayOut.None) };
        if (i.Reading.Refusal is { } unreadable) return new[] { new SmartRefusal(unreadable, SmartWayOut.None) };
        if (i.Reading.Input is { Lines.Count: 0 }) return new[] { new SmartRefusal("This game's translation holds no line yet, so there is nothing to optimize.", SmartWayOut.None) };

        var refusals = SmartPassPlan.SetupRefusals(i.From, i.Into, i.Server, i.ChoiceOf, Kinds, kinds).ToList();
        // 🔴 the file it makes is of the format 2: a mod that reads less would read it as the format 1, without a word, and the pass of hours would end in a file that cannot be put in the game
        if (!TranslationFormat.Reads(i.ModReadsFormat, ResultFormat)) refusals.Add(new SmartRefusal(FormatGuard.Sentence(i.ModReadsFormat, ResultFormat), SmartWayOut.None));
        return refusals;
    }
}
