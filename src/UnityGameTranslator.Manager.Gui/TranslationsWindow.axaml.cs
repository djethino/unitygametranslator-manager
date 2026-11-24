using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using UnityGameTranslator.Manager.Core.Api;
using UnityGameTranslator.Manager.Core.Detection;
using UnityGameTranslator.Manager.Core.Install;
using UnityGameTranslator.Manager.Core.Model;
using UnityGameTranslator.Manager.Core.Platform;
using UnityGameTranslator.Manager.Core.Settings;
using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Gui;

/// <summary>
/// The community translations for one game, and the one place to take one.
///
/// A list rather than a best pick, and that is a decision rather than a shortcut: several
/// translations can exist for the same game AND the same target language, differing only by the
/// language they were translated FROM. No automatic choice is defensible when the thing that
/// separates two entries is invisible unless you show it.
///
/// ⚠ **The order comes from the server and is not touched.** Translation::ranking_score already
/// normalises by the best score of the game — otherwise, in a catalogue whose top score is a
/// single vote, one self-vote outranks everything nobody thought to vote for — and it excludes
/// branches. Re-sorting here would produce a different order from the website for the same data:
/// two truths, and the reader in the middle. The mod's algorithm is not copied either; three
/// copies drift faster than two.
///
/// Cards show what the mod's own list shows, in the same order of importance: the verdict first,
/// the size second. "Has anyone read this" is what separates two translations; the line count only
/// qualifies it.
/// </summary>
public sealed class TranslationsWindow : Window
{
    private readonly GameReport _report;

    /// <summary>
    /// Where this game keeps its translation, resolved by the caller from the catalog.
    ///
    /// Passed in rather than worked out here: a detected loader carries its plugin folder, but the
    /// folder a translation lives in is a separate entry in the catalog and only the caller holds
    /// it. Guessing that they are the same would write the file where the mod never looks.
    /// </summary>
    private readonly LoaderDescriptor _loader;
    private readonly CatalogApiClient _api = new();

    private readonly SettingsStore _settings;

    /// <summary>
    /// Every lineage this account takes part in — not just the one the local file belongs to.
    ///
    /// GameReport.MyPosition answers for the installed file alone, which is enough on the game card
    /// and wrong here: this list shows every translation of the game, and one of them may be a
    /// published translation of yours under a lineage you do not currently have on disk. Asked per
    /// card, from the same single fetch.
    /// </summary>
    private readonly AccountLineages _lineages;

    private StackPanel _list = null!;
    private TextBlock _status = null!;
    private SearchPicker _target = null!;
    private SearchPicker _source = null!;
    private SpinningGear _searching = null!;

    /// <summary>Everything published for this game, whatever the languages. Feeds the pickers.</summary>
    private IReadOnlyList<OnlineTranslation> _everything = Array.Empty<OnlineTranslation>();

    /// <summary>True when a choice was made here, so the caller can refresh the game card.</summary>
    public bool Changed { get; private set; }

    /// <summary>
    /// The translation chosen here — read by the caller when this window closes, and nowhere else.
    ///
    /// 🔴 **This window writes NOTHING, and it used to say so while writing.** Its own note below
    /// promised that choosing is separate from acting; the selection nevertheless went straight into
    /// game-preferences.json, on disk, the instant a card was clicked. It therefore survived the
    /// program closing, with nothing on any screen saying a choice was still waiting — so a
    /// translation looked at one evening was still being offered weeks later, over work done in the
    /// game since.
    ///
    /// ⚠ Choosing needs the translations side by side; acting needs what the game already carries,
    /// which only its card knows. So the choice goes back to the card as a pending answer and is
    /// written by the act that carries it out, like every other answer in this program.
    /// </summary>
    public int? ChosenTranslation { get; private set; }

    /// <summary>
    /// Opened with every language shown, rather than filtered on the one this game uses.
    ///
    /// Asked for by the card, which offers two doors into this same list: the everyday one, and
    /// this — for a game with nothing in your language, where the answer is somebody else's.
    /// </summary>
    private readonly bool _anyLanguage;

    /// <summary>
    /// The language this window was asked to open on, when the caller named one.
    ///
    /// 🔴 **Because the button that opens it says a language out loud.** Left to itself this
    /// window opens on the language of the translation the game RUNS, which is right when nobody
    /// said otherwise and wrong the moment a button reads "Choose one in French": on a game
    /// running an English translation it opened on English, under a label promising French. The
    /// caller now says which, and the window obeys.
    /// </summary>
    private readonly string? _openWith;

    /// <summary>
    /// Whether this window may CHOOSE a translation for this game.
    ///
    /// 🔴 **Looking is for everybody; choosing is not.** This window is where translations are
    /// compared — who wrote them, how much is reviewed, which language they came from — and none of
    /// that needs to be hidden because a game belongs to another user of this computer. What must
    /// not happen there is a selection: it is the first step of replacing a file somebody else set
    /// up, and the act it leads to is refused on the game's card anyway.
    ///
    /// ⚠ So the window opens for anyone and the Select buttons do not. Greying the way IN would
    /// have cost the reading as well, for no gain — the decision, not the view, is what writes.
    /// </summary>
    private readonly bool _mayChoose;

    /// <param name="chosen">
    /// What is already pending for this game, so reopening the list shows it as selected. Null when
    /// nothing has been chosen — including on a game already carrying a translation, since "which
    /// one is in the game" is read from the game itself (see the `installed` line in Card).
    /// </param>
    public TranslationsWindow(GameReport report, LoaderDescriptor loader, SettingsStore settings,
                              AccountLineages lineages, int? chosen = null,
                              bool anyLanguage = false, string? openWith = null)
    {
        _anyLanguage = anyLanguage;
        _openWith = openWith;
        _report = report;
        _loader = loader;
        _settings = settings;
        _lineages = lineages;
        ChosenTranslation = chosen;
        _mayChoose = ServerIdentity.For(settings.Current, report.SiteAccount,
                                        BuildInfo.ApiBaseUrl).CanWriteLocally;

        Title = $"Translations for {report.Game.Name}";
        Width = 860;
        Height = 720;
        MinWidth = 700;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = this.FindResource("SurfaceBase") as IBrush;

        Content = Build();
    }

    private Control Build()
    {
        var layout = new StackPanel { Spacing = 12, Margin = new Thickness(24) };

        _status = new TextBlock
        {
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush("TextSecondary"),
        };
        layout.Children.Add(_status);

        layout.Children.Add(LocalState());
        layout.Children.Add(Filters());

        _searching = new SpinningGear("Searching UGT Website...") { IsVisible = false };
        layout.Children.Add(_searching);

        _list = new StackPanel { Spacing = 10 };
        layout.Children.Add(_list);

        // What the game scan already found, shown at once. The pickers are built from it, so they
        // only ever offer languages this game actually has — a list of every language on earth
        // would be a list of ways to get nothing.
        _everything = Collect();
        ApplyDefaults();
        ShowTranslations(_everything);

        // ⚠ Asked for by name, where it used to happen by accident: preparing the two filters
        // raised a selection each, and each one searched. The local list above is what the game
        // scan already knows; this is the server's answer for the languages now on screen, and the
        // two are meant to arrive in that order.
        _ = SearchAsync();

        var close = new Button { Content = "Close", IsCancel = true };
        close.Click += (_, _) => Close();

        var bar = new Border
        {
            Background = Brush("SurfaceBar"),
            BorderBrush = Brush("BorderSubtle"),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(24, 12),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Children = { close },
            },
        };

        var root = new DockPanel();
        DockPanel.SetDock(bar, Dock.Bottom);
        root.Children.Add(bar);
        root.Children.Add(new ScrollViewer { Content = layout });

        return root;
    }

    /// <summary>
    /// What is already in the game, stated before the list rather than after.
    ///
    /// It is the thing that decides whether taking one of these is a gain or a loss, so it belongs
    /// above them, not as a footnote under a row of tempting buttons.
    /// </summary>
    private Control LocalState()
    {
        var local = _report.LocalTranslation;

        // Same reason as on the game card: the pair is what makes the list below comparable.
        var languages = LocalTranslationProbe.DescribeLanguages(_report.Game.Path, _loader);
        var pair = languages is null ? "" : $" ({languages})";

        var text = local is null
            ? "No translation is installed for this game yet."
            : local.EntryCount < 0
                ? "This game's translation file could not be read. Taking another one backs it up "
                  + "first."
                : _report.LinesAtStake > 0
                    ? $"This game has {local.EntryCount} lines{pair}, {_report.LinesAtStake} of them not "
                      + "published. Taking another translation replaces the file: the current one is "
                      + "backed up, and merging the two is done in UGT Mod."
                    : $"This game has {local.EntryCount} lines{pair}, with no unpublished changes.";

        // Amber when taking another one costs something: work not published anywhere, or a file
        // that cannot be read. The figure is the report's (LinesAtStake), the one the game card
        // warns with — the mod's raw counter can outlive a publication.
        var risky = local is { EntryCount: < 0 } || _report.LinesAtStake > 0;

        var card = new StackPanel { Spacing = 4 };

        card.Children.Add(new TextBlock
        {
            Text = text,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush(risky ? "StatusWarning" : "TextSecondary"),
        });

        // Where the account stands in this very lineage, in the same words the game card uses —
        // it changes what "replacing this file" means. Overwriting a stranger's translation costs
        // a download; overwriting the Main one publishes costs the only copy of work other people
        // are contributing to.
        if (_report.MyPosition is { } position)
        {
            // The colour follows the sentence, as on the game card: green is "nothing to do", and
            // an owner with contributions waiting is not being told that. A branch always has
            // something to mind. The role itself is the chip's, in the socle's tone.
            var waiting = position.IsMain ? (position.BranchesWithWork ?? position.BranchesCount ?? 0) : 0;
            card.Children.Add(new TextBlock
            {
                Text = position.Describe(_report.MatchingOnline?.Author),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush(position.IsMain && waiting == 0 ? "StatusSuccess" : "StatusWarning"),
            });
        }

        return new Border
        {
            Background = Brush("SurfaceCard"),
            BorderBrush = Brush("BorderSubtle"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(14),
            Child = card,
        };
    }

    /// <summary>
    /// The two pickers, in the website's own shape: target language and source language, each
    /// with an "any".
    ///
    /// Both matter, and the second is not a refinement: a game can ship in several regional
    /// editions whose in-game text is not the same language, so "French" alone does not say which
    /// original a translation was made from — and taking one made from a text your copy does not
    /// contain gives a file that matches nothing.
    ///
    /// The target starts on the language configured in Mod defaults rather than on "any". Someone
    /// opening this screen wants what they can play, not a catalogue; the "any" entry is there for
    /// the case that actually happens — no translation in your language, and English will do.
    /// </summary>
    private Control Filters()
    {
        _target = new SearchPicker { Width = 220 };
        _source = new SearchPicker { Width = 220 };

        _target.SelectionChanged += async (_, _) => await SearchAsync();
        _source.SelectionChanged += async (_, _) => await SearchAsync();

        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 };
        // the language a game is written in, then the one it is translated into: from one to the other, as every screen of the Manager reads them
        row.Children.Add(Labelled("From", _source));
        row.Children.Add(Labelled("Into", _target));

        return row;
    }

    private static Control Labelled(string label, Control control)
    {
        var panel = new StackPanel { Spacing = 4 };
        panel.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 11,
            Foreground = Brush("TextMuted"),
        });
        panel.Children.Add(control);
        return panel;
    }

    /// <summary>Everything the scan found for this game, matching translation first.</summary>
    private IReadOnlyList<OnlineTranslation> Collect()
    {
        var all = new List<OnlineTranslation>();
        if (_report.MatchingOnline is { } mine) all.Add(mine);
        all.AddRange(_report.AlternativeOnline);
        return all;
    }

    /// <summary>
    /// Fills both pickers from the languages this game has, and preselects the configured one.
    ///
    /// ⚠ When nothing exists in that language the filter falls back to "any" and says so. Leaving
    /// it selected would show an empty screen for a game that does have translations, and an empty
    /// screen reads as "nothing here", not as "nothing in French".
    /// </summary>
    private void ApplyDefaults()
    {
        Fill(_target, _everything.Select(t => t.TargetLanguage));
        Fill(_source, _everything.Select(t => t.SourceLanguage));

        // What this game is ALREADY doing wins over the global default, and that is the point:
        // someone who took an English translation for a Japanese game — because none existed in
        // their own language — must land back on the list that contains it. Opening on the global
        // default would hide the very translation they are running and read as "it is gone".
        var (gameSource, gameTarget) = LocalTranslationProbe.ReadLanguages(_report.Game.Path, _loader);

        // The lineage in use, when the site knows it, is the most precise answer of all: it names
        // both languages of the exact file installed, which a config can only approximate.
        var installedSource = _report.MatchingOnline?.SourceLanguage;
        var installedTarget = _report.MatchingOnline?.TargetLanguage;

        // ⚠ What the caller ASKED for wins over what the game runs. See _openWith.
        var target = _openWith ?? installedTarget ?? gameTarget
                     ?? Languages.NameOf(_settings.ResolveTargetLanguage());

        var source = installedSource ?? gameSource;

        var hasTarget = !_anyLanguage && _everything.Any(t =>
            string.Equals(t.TargetLanguage, target, StringComparison.OrdinalIgnoreCase));

        Select(_target, hasTarget ? target : null);

        // Only kept when it would still leave something to look at: a source filter inherited
        // from an installed file, matching nothing on the server, would empty the screen for a
        // reason nobody could see.
        var hasSource = source is not null && _everything.Any(t =>
            string.Equals(t.SourceLanguage, source, StringComparison.OrdinalIgnoreCase));

        Select(_source, hasSource ? source : null);

        if (!hasTarget && _everything.Count > 0)
        {
            Status($"No translation into {target} for this game yet, so all languages are shown. "
                   + "You can take one in another language: the game's page then offers to switch "
                   + "the game to it.");
        }
    }

    /// <summary>
    /// ⚠ These filters carry the language NAME as their value, not a code — they are built from
    /// what this game actually has published, and the translations name their languages. Hence the
    /// (name, name) pair below rather than a lookup: the code would be an extra thing to resolve
    /// and to get wrong, for a picker whose value never leaves this window.
    /// </summary>
    private static void Fill(SearchPicker box, IEnumerable<string?> languages)
    {
        LanguageMark.Fill(box,
            languages
                .Where(l => !string.IsNullOrWhiteSpace(l))
                .Select(l => l!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(l => l, StringComparer.OrdinalIgnoreCase)
                .Select(l => (l, l)),
            new LanguageChoice("", null, "Any language"));
    }

    /// <summary>The language a filter is on, or null for "any".</summary>
    private static string? Chosen(SearchPicker box)
    {
        var code = (box.SelectedItem as LanguageChoice)?.Code;
        return string.IsNullOrEmpty(code) ? null : code;
    }

    /// <summary>
    /// Puts a filter on a language without calling it a choice.
    ///
    /// 🔴 **Reselect, and that is what removed two network calls from opening this window.** Setting
    /// the selection on the old control raised SelectionChanged, which searched the server — so
    /// preparing the two filters fired two searches nobody had asked for, on top of the local list
    /// shown a line later. Filling a form in is not somebody answering it; the search that follows
    /// is now asked for by name.
    /// </summary>
    private static void Select(SearchPicker box, string? language)
    {
        // "" is the "any language" entry; null asks for it.
        var wanted = language ?? "";

        foreach (var item in box.Items.OfType<LanguageChoice>())
        {
            if (string.Equals(item.Code, wanted, StringComparison.OrdinalIgnoreCase))
            {
                box.Reselect(item);
                return;
            }
        }

        box.Reselect(box.Items.Count > 0 ? box.Items[0] : null);
    }

    /// <summary>
    /// Asks the server again with the chosen languages.
    ///
    /// Filtered by the server, not here, because the search returns at most fifty results after
    /// ranking: on a heavily translated game, filtering a top-fifty taken across all languages
    /// could hide French ones that never made that list.
    /// </summary>
    private async Task SearchAsync()
    {
        // ⚠ "" is the "any language" entry, and the API wants null for it — an empty string would
        // be sent as a filter on a language nobody is called.
        var target = Chosen(_target);
        var source = Chosen(_source);

        _searching.IsVisible = true;
        _list.Children.Clear();

        // By the name Unity wrote, as the inventory and the online cache ask — not the display name.
        var found = _report.Game.SteamAppId is { } steamId
            ? await _api.SearchBySteamIdAsync(steamId, target, source, ApiToken())
            : await _api.SearchByNameAsync(_report.Game.ProductName ?? _report.Game.Name, target, source, ApiToken());

        _searching.IsVisible = false;

        if (_api.LastError is not null)
        {
            Status(_api.LastError, Tone.Error);
            return;
        }

        ShowTranslations(found);

        // ⚠ Here and not in ShowTranslations, which also serves Redraw: choosing a card rebuilds
        // every card so the mark can move, and the SAME translations coming back is not content
        // being replaced. A search or a language filter is — the motion says what a tab switch and
        // the game list's filter say, and it must not say it when nothing changed. See Motion.
        Motion.Arrive(_list);
    }

    /// <summary>
    /// What is on screen right now, kept so a selection can redraw the cards without asking the
    /// server again — every card carries the current choice in its own button, so one of them
    /// changing means all of them have to.
    /// </summary>
    private IReadOnlyList<OnlineTranslation> _shown = Array.Empty<OnlineTranslation>();

    private void Redraw() => ShowTranslations(_shown);

    private void ShowTranslations(IReadOnlyList<OnlineTranslation> all)
    {
        _shown = all;
        _list.Children.Clear();

        if (all.Count == 0)
        {
            if (_report.OnlineSearchError is not null)
                Status($"Could not reach UGT Website ({_report.OnlineSearchError}).", Tone.Error);
            else
                Status("No translation published for this game yet. UGT Mod builds one as you play, "
                       + "and you can be the first to share it.");
            return;
        }

        Status($"{Composition.Amount(all.Count, "translation", "translations")} for this game, "
               + "ranked as on UGT Website.");

        foreach (var translation in all) _list.Children.Add(Card(translation, all));
    }

    /// <summary>
    /// One translation, laid out as the mod lays it out: languages, then who and what is notable,
    /// then the measures, then what it is made of.
    /// </summary>
    private Control Card(OnlineTranslation translation, IReadOnlyList<OnlineTranslation> all)
    {
        var installed = _report.LocalTranslation?.Uuid is { } localUuid
                        && string.Equals(localUuid, translation.Uuid, StringComparison.OrdinalIgnoreCase);

        var body = new StackPanel { Spacing = 4 };

        // The pair of languages is what a reader scans for; the author is context. Source matters
        // as much as target here — it is sometimes the only thing separating two entries.
        //
        // ⚠ Flags AND words, never one or the other. A flag is faster to find in a list and cannot
        // always name the language on its own — ten Indian languages share one — so the words stay
        // and the pictures lead.
        var pair = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
        };

        // Each flag beside the language it names, once: "GB English -> FR French". Naming them
        // twice — two flags, then the two names — is what this replaces.
        pair.Children.Add(LanguageMark.Named(translation.SourceLanguage,
                                             translation.SourceLanguage ?? "?"));
        pair.Children.Add(new TextBlock
        {
            Text = "→",
            FontSize = 14,
            Foreground = Brush("TextMuted"),
            VerticalAlignment = VerticalAlignment.Center,
        });
        pair.Children.Add(LanguageMark.Named(translation.TargetLanguage,
                                             translation.TargetLanguage ?? "?"));

        // Where this account stands on THIS card, which "installed" does not answer: a file can sit
        // in the game without being one's own, and one's own can be published without being on this
        // machine at all.
        //
        // Matched on the site id, not on the lineage: a fork keeps the uuid of the work it came
        // from and is published too, so two cards here can share a lineage while belonging to two
        // different people. Matching on the uuid alone would hand somebody else's fork your name.
        var lineage = _lineages.For(translation.Uuid);
        var isYours = lineage is { SiteId: > 0 } && lineage.SiteId == translation.Id;

        // A branch of this lineage is never IN this list — branches are not published — so a
        // position that is not this card, on this card's lineage, is a contribution you made to it.
        var contributesHere = !isYours && lineage is { IsMain: false };

        // 🔴 **Two things can be taken from a lineage you contribute to, and only one was offered.**
        // The Main is what this card shows; your branch is your own work on it, published, never
        // listed here because branches are not public. Without this the only way back to your own
        // contribution was to publish over it or to fetch it from the website by hand.
        var ownBranchId = contributesHere && lineage is { SiteId: > 0 } ? lineage.SiteId : (int?)null;

        // Which of the two this game holds: they share the lineage, so "installed" above cannot tell
        // them apart — the hash the file was last taken at can (_source.hash).
        var heldHash = _report.LocalTranslation?.SourceHash;
        var branchHeld = installed && ownBranchId is not null && !string.IsNullOrEmpty(heldHash)
                         && string.Equals(heldHash, lineage!.FileHash, StringComparison.OrdinalIgnoreCase);
        if (branchHeld) installed = false;   // the Main is not what is in the game

        // What this card is to the reader, in the socle's chips on the first line — Installed,
        // Main (you), Branch (you) — the same three the mod's community list shows on the same
        // row. They used to be words on the author's line ("you have a branch of this",
        // "installed"), which said the same facts in another form than the mod's.
        if (TranslationBadges.InListing(installed, isYours ? true : contributesHere ? false : (bool?)null) is { } marks)
            pair.Children.Add(marks);

        body.Children.Add(pair);

        // Badges work by being rare, and each says something written nowhere else on the card.
        // ⚠ "(you)" comes from the shared rule and is part of the name itself, so the separate
        // "· yours" chip that used to follow would now say it twice.
        var by = $"by {People.MentionOf(translation.Author, _settings.Current.ApiUser)}";
        if (IsNew(translation)) by += "  ·  new";
        if (IsFurthest(translation, all)) by += "  ·  goes furthest";

        body.Children.Add(new TextBlock
        {
            Text = by,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush(isYours || contributesHere ? "StatusSuccess"
                               : installed ? "Accent"
                               : "TextSecondary"),
        });

        // Said on the card that carries them, rather than only on the game card: a Main owner
        // scrolling a list of six translations should not have to work out which one has people
        // waiting behind it.
        // ⚠ `is not null` rather than `lineage?.`: the null-conditional form leaves the compiler
        // unable to see that Describe() below is safe, and warned about it. The pattern proves it.
        if (isYours && lineage is not null
            && (lineage.BranchesWithWork ?? lineage.BranchesCount) > 0)
        {
            body.Children.Add(new TextBlock
            {
                Text = lineage.Describe(),
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("StatusSuccess"),
            });
        }

        body.Children.Add(new TextBlock
        {
            Text = Details(translation),
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush("TextSecondary"),
        });

        if (QualityBar.HasSomethingToShow(translation))
        {
            // ⚠ The same strip as the game's page, from the same rules — otherwise the same file
            // gets two descriptions depending on which window it was opened in.
            body.Children.Add(TranslationBadges.ForOnline(translation, installed, _report.ModReadsFormat));
            body.Children.Add(new QualityBar(translation) { Margin = new Thickness(0, 4, 0, 2) });
            if (QualityBar.Legend(translation) is { } legend) body.Children.Add(legend);
        }

        if (!string.IsNullOrWhiteSpace(translation.Notes))
        {
            body.Children.Add(new TextBlock
            {
                Text = translation.Notes,
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                FontStyle = FontStyle.Italic,
                Foreground = Brush("TextMuted"),
                Margin = new Thickness(0, 4, 0, 0),
            });
        }

        // ⚠ This window SELECTS. It does not write, and it used to — "Use this one" downloaded on
        // the spot whenever a mod happened to be installed, so the same screen meant two different
        // things depending on the state of the game behind it, and taking a translation happened
        // in two places with two sets of warnings.
        //
        // One rule now: choosing is done where translations can be compared, acting is done on the
        // game's card next to everything else that acts. The card is also the only place that can
        // weigh a replacement against what the game already carries.
        var selectedId = ChosenTranslation;
        var chosen = selectedId == translation.Id;

        var branchChosen = ownBranchId is { } branch && selectedId == branch;

        // A file this game's mod would read wrong and write back damaged (common/TranslationFormat):
        // not selectable, and the reason said under the button, before any click.
        bool tooNew = !TranslationFormat.Reads(_report.ModReadsFormat, translation.FormatVersion);

        var take = new Button
        {
            // Named only where there is something to tell it apart from. On every other card the
            // plain verb is right — inventing "Select the Main" everywhere would raise a question
            // about a distinction that does not exist there.
            // "Keep the Main": the Main is in the game and the branch was chosen over it — the way
            // back, which a greyed "Select the Main" did not offer (seen on screen 2026-09-28).
            Content = chosen ? "Selected"
                    : branchChosen && installed ? "Keep the Main"
                    : ownBranchId is not null ? "Select the Main"
                    : "Select",
            FontSize = 12,
            Classes = { "primary" },

            // 🔴 **Never on the one already in the game, and it used to be live there.**
            // TranslationChoice.Waiting answers null for the translation this game already runs —
            // deliberately: bringing its published version down again is the workbench's act, not a
            // second door here. So selecting it wrote an intention that produced no Apply anywhere,
            // under a message promising one on the game's page. A control that cannot lead anywhere
            // is the dead end this program refuses everywhere else.
            //
            // ⚠ Absent-in-effect rather than silently inert: the reason is written under it, with
            // where the act actually lives.
            // ⚠ See _mayChoose: the window is open to anyone, choosing is not.
            IsEnabled = !chosen && (!installed || branchChosen) && _mayChoose && !tooNew,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 8, 0, 0),
        };

        var outcome = Ui.Note("");
        outcome.IsVisible = false;
        if (tooNew) Ui.Say(outcome, TranslationFormat.UpdateTheMod, Tone.Warning);

        // ⚠ "This game" is the name of the tab on the game's page (MainWindow.GameTabs), where the
        // choice is applied — named, never "the game's card".
        if (chosen)
        {
            Ui.Say(outcome, installed
                ? "Installed in this game."
                : ChosenMessage, Tone.Success);
        }
        else if (installed)
        {
            // What to do INSTEAD, named. Taking the published version again is how somebody drops
            // what they changed locally — a real thing to want — and it is offered on the game's
            // page, where a replacement can be weighed against what the file already holds.
            Ui.Say(outcome, _report.Sync is SyncDirection.Upload or SyncDirection.Merge
                ? "Installed in this game. To discard local changes and get the published version, "
                  + "use \"Take the published version…\" in the game's \"This game\" tab."
                : "Installed in this game.");
        }

        if (branchChosen && installed)
            take.Click += (_, _) => Unselect();   // the Main is already here: nothing to take, only the choice to drop
        else
            take.Click += (_, _) => Select(translation.Id, outcome, ChosenMessage);

        body.Children.Add(take);

        if (ownBranchId is { } mine)
        {
            // Said like the Main's: what is selected, and where it is applied.
            const string BranchChosenMessage = "Your contribution is selected. Apply it in the game's \"This game\" tab.";
            if (branchChosen) Ui.Say(outcome, BranchChosenMessage, Tone.Success);
            else if (branchHeld) Ui.Say(outcome, "Your contribution is installed in this game.", Tone.Success);

            var takeMine = new Button
            {
                Content = branchChosen ? "Your contribution is selected"
                        : branchHeld ? "Your contribution is installed"
                        : "Select your contribution",
                FontSize = 12,
                // ⚠ Own work or not, selecting it points THIS game at it — the same write.
                IsEnabled = !branchChosen && !branchHeld && _mayChoose,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 6, 0, 0),
            };

            ToolTip.SetTip(takeMine,
                "Your branch, as you published it. It differs from the Main by what its owner has "
                + "not merged yet.");

            takeMine.Click += (_, _) => Select(mine, outcome, BranchChosenMessage);

            body.Children.Add(takeMine);
        }

        body.Children.Add(outcome);

        return new Border
        {
            Background = Brush("SurfaceCard"),
            BorderBrush = Brush(installed ? "AccentEdge" : "BorderSubtle"),
            BorderThickness = new Thickness(installed ? 2 : 1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(14),
            Child = body,
        };
    }

    /// <summary>
    /// The measures, verdict first. Completeness answers "is it finished", coverage answers "how
    /// much of the game does it reach", and the line count only qualifies both.
    /// </summary>
    private static string Details(OnlineTranslation translation)
    {
        var parts = new List<string>();

        if (translation.Completeness is { } completeness)
            parts.Add($"{completeness * 100:F0}% translated");

        if (translation.ReviewCoverage is { } review && review > 0)
            parts.Add($"{review * 100:F0}% reviewed by a human");

        parts.Add($"{translation.LineCount} lines");

        // Coverage is relative to the other translations of this game, so it is worded as a
        // comparison rather than as a share of the game — the game's real size is unknowable.
        if (translation.GameCoverage is { } coverage && coverage < 0.999)
            parts.Add($"reaches {coverage * 100:F0}% of what the best one reaches");

        if (translation.DownloadCount > 0) parts.Add($"{translation.DownloadCount} downloads");

        // content_updated_at, never updated_at: a vote or a download moves the latter, which would
        // dress an abandoned file up as freshly maintained.
        if (translation.ContentUpdatedAt is { } date)
            parts.Add($"last changed {date.LocalDateTime:yyyy-MM-dd}");

        return string.Join("  ·  ", parts);
    }

    /// <summary>Published within the last week — the website's reckoning, and the mod's.</summary>
    private static bool IsNew(OnlineTranslation translation) =>
        translation.CreatedAt is { } created
        && (DateTimeOffset.UtcNow - created).TotalDays <= 7;

    /// <summary>
    /// Nobody has gone further with this game.
    ///
    /// Silent when it has no rival in the list: being furthest alone is a race of one, and saying
    /// so would dress a lack of competition up as an achievement. Same rule as the mod.
    /// </summary>
    private static bool IsFurthest(OnlineTranslation translation, IReadOnlyList<OnlineTranslation> all)
    {
        if (translation.GameCoverage is not { } coverage || coverage < 0.999) return false;

        return all.Count(other => other.Id != translation.Id) > 0;
    }

    /// <summary>
    /// Remembers which translation this game should be set up with, and writes nothing.
    ///
    /// No confirmation, and none is owed: nothing on disk changes, and choosing another card
    /// undoes it. The moment something IS at stake — a file already in the game — is the moment
    /// the one-click asks, with the file in front of it to describe.
    ///
    /// 🔴 **"Writes nothing" is now true.** This method used to say exactly that and then save the
    /// choice into game-preferences.json — so it outlived the session it was made in, invisibly.
    /// The caller reads <see cref="Chosen"/> when this window closes and holds it as a pending
    /// answer, which Apply promotes and Undo drops.
    /// </summary>
    private void Select(int translationId, TextBlock outcome, string message)
    {
        ChosenTranslation = translationId;
        Changed = true;

        Ui.Say(outcome, message, Tone.Success);

        // The other cards carry the old selection in their own buttons, so the list is redrawn
        // rather than left with two of them claiming to be the chosen one.
        //
        // ⚠ The outcome line above is written before this, and this replaces the card that holds
        // it. Deliberate: the redrawn card says "Selected" on the button and repeats the sentence
        // from the preference, so nothing is lost — and leaving the old cards stale would be worse
        // than losing a line of text.
        Redraw();
    }

    /// <summary>
    /// Drops the choice made in this window — the way back when what was chosen is not what the
    /// game should get after all. Writes nothing, like choosing; the caller forgets the held answer.
    /// </summary>
    private void Unselect()
    {
        ChosenTranslation = null;
        Changed = true;
        Redraw();
    }

    /// <summary>
    /// The site token, when signed in.
    ///
    /// Sent on every download rather than only for branches: the endpoint is public for anything
    /// published and resolves the caller when a token is present, so passing it costs nothing and
    /// is what lets the author of a branch fetch their own work.
    /// </summary>
    private string? ApiToken() => _settings.Current.ApiToken;

    /// <summary>What a chosen card says, and where the choice is carried out.</summary>
    private const string ChosenMessage = "Selected. Apply it in the game's \"This game\" tab.";

    /// <summary>
    /// The line above the list: how many, or why there are none. Neutral in the reading grey of an
    /// intro — it heads the list — and red when the search itself failed.
    /// </summary>
    private void Status(string text, Tone tone = Tone.Neutral)
    {
        _status.Text = text;
        _status.Foreground = Brush(tone == Tone.Neutral ? "TextSecondary" : Ui.TextColour(tone));
    }

    /// <summary>Through Palette, which will not let an unknown key pass unnoticed.</summary>
    private static IBrush? Brush(string key) => Palette.Of(key);
}
