using Avalonia.Controls;
using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Detection;
using UnityGameTranslator.Manager.Core.Install;
using UnityGameTranslator.Manager.Core.Model;
using UnityGameTranslator.Manager.Core.Settings;

using LanguageRules = UnityGameTranslator.Common.TranslationLanguages;

namespace UnityGameTranslator.Manager.Gui;

/// <summary>
/// THE LANGUAGES OF A GAME, answered ONCE for every tab that shows them (Set up and Smart). Which language the game translates from and into, whether it is fixed (a published translation, or a
/// translation in progress, holds it), what the sentence that says so reads, and where a change goes while it is not applied: the same pending value, the same `Apply (N)`, whichever tab it is made on.
///
/// 🔴 It used to live inside the two bricks of Set up (their closures), while the Smart tab answered the same question again from another rule: a selector that stayed free where Set up said « Stays
/// on French », and a choice « for this pass only » that no other screen knew (user, 2026-11-15: « il ne faut pas que ça bypass »). The bricks and the Smart card call these functions; none of them
/// decides anything of its own.
/// </summary>
public partial class MainWindow
{
    /// <summary>What is true of a game's two languages now. Pending choices (held, not applied) are already in <see cref="Target"/> and <see cref="Source"/>.</summary>
    /// <param name="TargetConfigured">Whether the game has a configuration file to write the target into (else the answer is kept in its preferences until the mod is installed).</param>
    /// <param name="Target">The language shown for the game's translation: fixed language, else what is held, else the game's own, else Mod defaults'.</param>
    /// <param name="TargetPinned">The language the game keeps whatever anybody picks, or null when a picker decides.</param>
    /// <param name="TargetWhy">The sentence that says why it is fixed (the same on every tab), or null.</param>
    /// <param name="SourceConfigured">Whether the game has a configuration file to write the source into.</param>
    /// <param name="Source">The language the game is written in as declared, or null when nothing says (« auto »).</param>
    /// <param name="SourcePinned">The source a published translation, or one with lines, fixes; null when it is free.</param>
    /// <param name="Strict">Whether lines in another language are skipped, as chosen.</param>
    /// <param name="Refusal">Why this account may not set the game up (read-only), or null.</param>
    private sealed record LanguageStanding(bool TargetConfigured, string? Target, string? TargetPinned, bool TargetPublished, string? TargetWhy, string? TargetInGame,
                                           bool SourceConfigured, string? Source, string? SourcePinned, string? SourceWhy, string? SourceInGame, bool Strict, bool StrictInGame, string? Refusal);

    private LanguageStanding LanguagesOfGame(GameReport report, GamePreference preference)
    {
        string path = report.Game.Path;
        var descriptor = InstalledDescriptor(report);
        var settings = SettingsFor(report, preference);
        var snapshot = GameConfig(report);

        // the target: what no picker may overrule — see LanguagePinnedTo: a published translation fixes it for good, a local one until somebody retargets it inside the game
        var (pinnedTo, pinnedPublished) = LanguagePinnedTo(report, preference);
        bool targetConfigured = snapshot.Exists;
        _pendingChoices.TryGetValue(path, out var held);
        // a language chosen and not applied yet shows through a redraw — unless a translation now settles it, and then it is not a choice any more
        if (pinnedTo is not null && held?.Language is not null)
        {
            held.Language = null;
            Tidy(path);
        }

        // 🔴 The game's own file wins over anything remembered about it (a language kept in the preferences is only consulted where there is no file yet)
        var target = Languages.Canonical(pinnedTo ?? (targetConfigured ? held?.Language ?? snapshot.Values.TargetLanguage : preference.Mod?.TargetLanguage) ?? settings.TargetLanguage);
        string? targetWhy = pinnedTo is null ? null
            : pinnedPublished ? $"Stays on {pinnedTo}: this game holds a published {pinnedTo} translation. Take one in another language to change it."
            : $"Stays on {pinnedTo}: this game has a {pinnedTo} translation in progress. Change it in UGT Mod, or the lines already collected would no longer match.";

        // the source: settled by the socle's rule, the mod's Options asking the same (user, 2026-10-04): published, or named while the game's file holds lines
        bool sourceConfigured = descriptor is not null && snapshot.Exists;
        var (publishedSource, localLines, sourceInForce) = SourceStanding(report);
        string? pinned = LanguageRules.SourceLocked(publishedSource is not null, localLines, sourceInForce) ? sourceInForce : null;
        if (pinned is not null && held?.Source is not null)
        {
            held.Source = null;
            Tidy(path);
        }

        _pendingMod.TryGetValue(path, out var heldMod);
        var chosenSource = held?.Source is { } picked ? string.Equals(picked, "auto", StringComparison.OrdinalIgnoreCase) ? null : picked : snapshot.Values.SourceLanguage;
        var source = Languages.Canonical(pinned ?? (sourceConfigured ? chosenSource : heldMod?.SourceLanguage ?? preference.Mod?.SourceLanguage));
        bool inGameStrict = snapshot.Values.StrictSourceLanguage ?? false;
        bool strict = sourceConfigured ? held?.Strict ?? inGameStrict : heldMod?.StrictSourceLanguage ?? preference.Mod?.StrictSourceLanguage ?? false;
        string? sourceWhy = pinned is null ? null
            : $"Stays on {Languages.NameOf(Languages.Canonical(pinned)) ?? pinned}: " + (publishedSource is not null ? "the published translation this game holds is made from it." : "the translation this game holds already has lines.");

        return new LanguageStanding(targetConfigured, target, pinnedTo, pinnedPublished, targetWhy, Languages.Canonical(snapshot.Values.TargetLanguage),
                                    sourceConfigured, source, pinned, sourceWhy, Languages.Canonical(snapshot.Values.SourceLanguage), strict, inGameStrict, SetupRefusal(report));
    }

    /// <summary>Holds a choice of the target language: in the game's preferences while there is no file to write into, else as the pending value that Set up's `Apply (N)` and the one-click write.</summary>
    private void HoldTargetLanguage(GameReport report, string? draft, LanguageStanding standing)
    {
        string path = report.Game.Path;
        // ⚠ Only where there is no file to write into: with a config.json present it would be a rival copy of what that file already says
        if (!standing.TargetConfigured && draft is not null)
            SaveAnswer(path, p =>
            {
                p.Mod ??= new GameModOverrides();
                p.Mod.TargetLanguage = Languages.NameOf(draft);
            });

        if (standing.TargetConfigured)
        {
            bool differs = draft is not null && !string.Equals(draft, standing.TargetInGame, StringComparison.OrdinalIgnoreCase);
            Held(path).Language = differs ? Languages.NameOf(draft) : null;
            Tidy(path);
            ShowActionBar(report);
        }
    }

    /// <summary>Holds a choice of the source language (and the strictness that goes with it), the same way.</summary>
    private void HoldSourceLanguage(GameReport report, string? draftSource, bool draftStrict, LanguageStanding standing)
    {
        string path = report.Game.Path;
        if (standing.SourceConfigured)
        {
            var choices = Held(path);
            bool sourceDiffers = !string.Equals(draftSource ?? "", standing.SourceInGame ?? "", StringComparison.OrdinalIgnoreCase);
            bool strictDiffers = draftSource is not null && draftStrict != standing.StrictInGame;
            choices.Source = sourceDiffers ? draftSource is null ? "auto" : Languages.NameOf(draftSource) ?? draftSource : null;
            choices.Strict = strictDiffers ? draftStrict : null;
            Tidy(path);
            ShowActionBar(report);
            return;
        }

        var entry = _pendingMod.TryGetValue(path, out var kept) ? kept.Copy() : DecidedMod(path);
        entry.SourceLanguage = draftSource is null ? null : Languages.NameOf(draftSource);
        entry.StrictSourceLanguage = draftSource is null ? null : draftStrict;
        HoldMod(path, entry);
        ShowActionBar(report);
    }
}
