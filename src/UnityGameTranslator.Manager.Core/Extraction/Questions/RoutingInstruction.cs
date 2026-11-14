namespace UnityGameTranslator.Manager.Core.Extraction.Questions;

/// <summary>
/// THE ROUTING INSTRUCTION — what the model is told before each routing question (<see cref="RoutingQuestion"/>): the
/// game, the two languages, the three answers and what each does. One place, readable as it is sent.
/// Port of the prototype's `RouteBench.System3` (its first wording, the one the extractions were made with; the second,
/// measured on one sample and not retained, is not here).
/// </summary>
public static class RoutingInstruction
{
    /// <param name="game">The game's name as validated with its translation file; null when none is known.</param>
    public static string Of(string? game, string sourceLanguage, string targetLanguage) => $"""
=== CONTEXT ===
We are preparing the translation of {(game == null ? "a video game" : $"the video game \"{game}\"")} from {sourceLanguage} into {targetLanguage}.
Before anything is translated, every text stored in the game's files is gathered, place by place: a field of a component, a column of a table, one path of a JSON file, the lines of a file, the string literals of the code.

=== YOUR TASK ===
You are shown ONE of these places: where it is, how many texts it holds, and some of its texts.
Say how many of these texts are written in {sourceLanguage}. Names, titles and single words written in {sourceLanguage} are written in {sourceLanguage}.
- all: all of them, or nearly all — the place goes on to the translation step, where each text is translated or kept as it is
- some: some of them, mixed with texts that are not (other languages, identifiers, file names, code) — the place is cut into smaller places, and each one is looked at again
- none: none of them — the place is set aside

=== ANSWER ===
Answer only all, some or none.
""";
}
