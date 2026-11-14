using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>A language the Manager already knows for a game, and where it knows it from: said on the screen, never asked again.</summary>
/// <param name="Code">The language's code.</param>
/// <param name="Origin">Where it comes from, in words a person reads.</param>
public sealed record KnownLanguage(string Code, string Origin);

/// <summary>
/// THE TWO LANGUAGES OF A PASS, taken from what the Manager already knows before it asks anyone: a game's language is set in Set up (the configuration the mod reads, or what was
/// declared for the game), else it is the one of Mod defaults; the language a game is written in comes from the same configuration, a declaration for this game, or the translation file
/// the game already holds. A language nobody has said is NOT guessed (<see cref="Languages.IsSettled"/>): the screen asks for it.
/// </summary>
public static class SmartLanguages
{
    private static KnownLanguage? Of(string? language, string origin) =>
        Languages.IsSettled(language) && Languages.CodeOf(language) is { } code ? new KnownLanguage(code, origin) : null;

    /// <summary>The language to translate INTO: the game's own (its configuration, then what was declared for it), else Mod defaults'.</summary>
    public static KnownLanguage? Target(string? configured, string? declared, string? modDefaults) =>
        Of(configured, "this game's translation language in Set up") ?? Of(declared, "this game's translation language in Set up") ?? Of(modDefaults, "the translation language of Mod defaults");

    /// <summary>The language the game is written in, when something says it: its configuration, a declaration for this game, the translation file it holds.</summary>
    public static KnownLanguage? Source(string? configured, string? declared, string? fromTranslationFile) =>
        Of(configured, "the source language set for this game in Set up") ?? Of(declared, "the source language declared for this game in Set up") ?? Of(fromTranslationFile, "this game's translation file");
}
