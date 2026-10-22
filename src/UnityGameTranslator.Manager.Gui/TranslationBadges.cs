using Avalonia.Controls;
using Avalonia.Layout;
using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Model;

namespace UnityGameTranslator.Manager.Gui;

/// <summary>
/// The badge strip, drawn.
///
/// ⚠ **Everything decided is in <see cref="Badges"/>** — which chips, in which order, in what
/// words, and how loudly. This file only turns that into Avalonia controls, exactly as the mod
/// turns the same answers into uGUI. Anything decided here would be a decision the mod does not
/// share, and a strip that differs between two windows onto the same file is worse than none.
/// </summary>
public static class TranslationBadges
{
    /// <summary>
    /// A tone, in this program's palette.
    ///
    /// ⚠ Only keys that exist in ThemeResources. Naming one that does not renders in magenta and
    /// nothing else — which is exactly how "Your file" shipped unreadable, on a background that
    /// was never a colour anybody chose.
    /// </summary>
    public static string ToneKey(BadgeTone tone) => tone switch
    {
        BadgeTone.Good => "StatusSuccess",
        BadgeTone.Notice => "StatusInfo",
        BadgeTone.Attention => "StatusWarning",
        BadgeTone.Wrong => "StatusError",
        BadgeTone.Quiet => "TextMuted",
        // Plain in the primary text colour, as in the mod: the ordinary fact must not read
        // dimmer than the amber beside it.
        _ => "TextPrimary",
    };

    private static Border Chip(Badge badge)
    {
        var chip = new Border
        {
            Background = Palette.Of("SurfaceInput"),
            BorderBrush = Palette.Of("BorderSubtle"),
            BorderThickness = new Avalonia.Thickness(1),
            CornerRadius = new Avalonia.CornerRadius(3),
            Padding = new Avalonia.Thickness(7, 2),
            Child = new TextBlock
            {
                Text = badge.Text,
                FontSize = 11,
                Foreground = Palette.Of(ToneKey(badge.Tone)),
            },
        };

        ToolTip.SetTip(chip, badge.Tip);
        return chip;
    }

    /// <summary>
    /// The chip raised beside a game's title — Detected or Confirmed until a translation of it is
    /// on the site (Common.GameChoices.IdentityBadge, the mod's title wears the same). Null when
    /// there is nothing to say.
    /// </summary>
    /// <remarks>On the card's title only — not on the list's rows (user, 2026-10-05: "ça fait trop chargé").</remarks>
    public static Avalonia.Controls.Documents.Inline? GameIdentity(bool hasName, bool confirmed, bool onTheSite)
    {
        if (GameChoices.IdentityBadge(hasName, confirmed, onTheSite) is not { } badge) return null;

        // The strip's own chip, the size the mod draws on its title too.
        var chip = Chip(badge);
        chip.Margin = new Avalonia.Thickness(6, 0, 0, 0);

        // 🔴 Raised like an exponent by a RENDER transform, inside the line: aligned to the line's
        // top instead, the chip left the text's line box and the title cut its upper half off
        // (2026-10-05). A render transform moves pixels only — the line keeps its height.
        chip.RenderTransform = new Avalonia.Media.TranslateTransform(0, -6);

        return new Avalonia.Controls.Documents.InlineUIContainer(chip)
        {
            BaselineAlignment = Avalonia.Media.BaselineAlignment.Center,
        };
    }

    private static Control Strip(System.Collections.Generic.List<Badge> badges)
    {
        // Wraps, because the strip is as long as the file is interesting and the window is as
        // narrow as somebody made it.
        var strip = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            ItemSpacing = 5,
            LineSpacing = 5,
            Margin = new Avalonia.Thickness(0, 8, 0, 2),
        };

        foreach (var badge in badges) strip.Children.Add(Chip(badge));
        return strip;
    }

    /// <summary>
    /// What a listed translation is to the reader — the one this game holds, and their own side
    /// of its lineage — in the socle's chips, the same ones the mod's community list shows on the
    /// same row. Nothing when neither is true, or when the library has not been read.
    /// </summary>
    public static Control? InListing(bool installed, bool? yoursIsMain)
    {
        var badges = Badges.InListing(installed, yoursIsMain);
        if (badges.Count == 0) return null;
        var strip = Strip(badges);
        strip.Margin = new Avalonia.Thickness(0);
        return strip;
    }

    /// <summary>The file on this machine, on a game's page.</summary>
    public static Control ForLocal(GameReport report, TagCounts counts)
    {
        var mine = report.MyPosition;
        var online = report.MatchingOnline;

        return Strip(Badges.For(
            // 🔴 **Two different questions, and this passed the wrong one.** `onTheSite` asks
            // whether the LINEAGE is published, by anybody; `mine` answers whether THIS account
            // holds a row in it — null for the ordinary case of a translation somebody else wrote
            // and this player downloaded, as MyPosition's own docstring says. So a game carrying
            // another player's published work was stamped "Never published", and its tip offered
            // to put it on the site under the reader's name for the first time.
            publication: Publications.Of(hereOnDisk: true,
                                         onTheSite: online is not null,
                                         yours: mine is not null),
            mainOwner: online?.Author,
            isMain: mine?.IsMain,
            branchesWaiting: mine?.BranchesWithWork ?? mine?.BranchesCount,
            linesAvailable: mine?.LinesAvailable,
            mainMissing: mine?.MainMissing == true,

            // The other way this lineage loses its head: the Main is still published, its owner is
            // erased. Badges ignores it when mainMissing is set — gone is the whole story.
            mainAbandoned: mine?.MainAbandoned == true,

            // 🔴 The third way this road ends, and the card said it NOWHERE. The tool knew — it
            // refuses the send with a window explaining it — but only at the moment of publishing,
            // after the work. This strip is the game page's only surface, so a state it does not
            // carry is a state nobody meets until they are turned away.
            branchFrozen: mine?.BranchFrozen == true,
            sync: report.Sync,
            stage: counts.Stage,
            completeness: counts.Completeness,
            // Nothing translated: the socle's one chip in place of the two measurements.
            captureOnly: counts.IsCaptureOnly,

            // ⚠ Votes and downloads are the SITE's tally, so they are read from the published
            // entry — never from the local file, which has none and would report zero as if it
            // were a result.
            votes: mine is not null && online is not null ? online.VoteCount : 0,
            // ⚠ Downloads are the MAIN's tally, and a branch is not downloaded by anybody: on a
            // branch the published entry is the Main, so its count was worn by the branch's card
            // here where the game's card, reading the branch's own row, showed none (2026-09-18).
            // Votes stay: a branch author rates the Main, and both cards show that tally.
            downloads: mine is { IsMain: true } && online is not null ? online.DownloadCount : 0,

            // ⚠ The author's own word, from the published entry — a local file carries no such
            // declaration, and null shows nothing rather than inventing "still writing".
            finished: online?.Status is { } status
                ? string.Equals(status, "complete", StringComparison.OrdinalIgnoreCase)
                : null,

            // The Main's other declaration. A local file carries no such thing, so it is read from
            // the site — this account's own row first, which is the lineage's own answer even when
            // the community search brought nothing back.
            acceptsContributions: mine?.AcceptsBranches ?? online?.AcceptsBranches,

            // The site's record when there is one, the file's own `_forked_from` otherwise — and
            // nothing on a branch, whose published entry is somebody else's Main. The three cases
            // are one rule in GameReport.ForkOrigin, held by the checks.
            origin: report.ForkOrigin));
    }

    /// <summary>A published translation, in the community list.</summary>
    /// <param name="readsUpTo">The format this game's mod reads (GameReport.ModReadsFormat): the format chip is red past it.</param>
    public static Control ForOnline(OnlineTranslation translation, bool installed, int readsUpTo)
    {
        var counts = TagCounts.From(translation);

        // 🔴 **No publication chip in a list of published translations** (2026-09-18). It said
        // "Published" on the row this game runs and "Not downloaded" on every other, neither of
        // which is news: everything listed here is published by definition, and the one already
        // in the game wears "Installed" from InListing just above. The mod's community list has
        // dropped it from the start; this one wore it on every row.
        return Strip(Badges.For(
            publication: Publications.Of(hereOnDisk: installed, onTheSite: true),

            // ⚠ Not said here. This window lists what OTHER people published; "Main" would be read
            // as a claim about the reader's own standing, which is a different question and one
            // this screen has no answer to.
            isMain: null,
            branchesWaiting: null,
            mainMissing: false,
            sync: null,
            stage: counts.Stage,
            completeness: translation.Completeness ?? counts.Completeness,
            captureOnly: counts.IsCaptureOnly,
            votes: translation.VoteCount,
            downloads: translation.DownloadCount,

            // Its author's own word, which is as much part of "what this is" as the measurements
            // beside it — and the one thing here that nobody can work out from the file.
            finished: translation.Status is { } status
                ? string.Equals(status, "complete", StringComparison.OrdinalIgnoreCase)
                : null,

            // Part of what a translation IS, and the one thing a would-be contributor has to know
            // before writing a line into it.
            acceptsContributions: translation.AcceptsBranches,

            // Where it came from, when it came from somebody. A fork is a Main in every other
            // respect, so nothing else in this strip distinguishes one from a translation written
            // from scratch — and whose work it started from is part of choosing between them.
            origin: translation.Origin is { } from
                ? from.ToOrigin()
                : null)
            .Where(badge => badge.Kind != BadgeKind.Publication)
            // Its file's format, always, as the mod's community list shows it (Badges.Format).
            .Append(Badges.Format(translation.FormatVersion, readsUpTo))
            .ToList());
    }
}
