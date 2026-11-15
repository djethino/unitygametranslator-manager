using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using UnityGameTranslator.Manager.Core.Api;
using UnityGameTranslator.Manager.Core.Catalog;
using UnityGameTranslator.Manager.Core.Detection;
using UnityGameTranslator.Manager.Core.Install;
using UnityGameTranslator.Manager.Core.Model;
using UnityGameTranslator.Manager.Core.Platform;
using UnityGameTranslator.Manager.Core.Settings;
using UnityGameTranslator.Manager.Core.Update;
using UnityGameTranslator.Common;
using static UnityGameTranslator.Manager.Gui.Ui;
// The socle's class: this window has a method of the same name (the language pair of a card).
using LanguageRules = UnityGameTranslator.Common.TranslationLanguages;

namespace UnityGameTranslator.Manager.Gui;

/// <summary>
/// The window. It renders what Core decided and calls back into Core — it holds no rule of its
/// own, which is why the command line and this show the same thing.
/// </summary>
public partial class MainWindow : Window
{
    private readonly IPlatform _platform;
    private LoaderCatalogDocument _catalog = null!;
    private GameInventory _inventory = null!;

    private readonly List<GameInstall> _games = new();
    private GameInstall? _selected;

    private SettingsStore _settings = null!;
    private OnlineCatalogCache _online = null!;
    private CancellationTokenSource? _sweep;

    /// <summary>
    /// The account's place in the lineages it takes part in, read once and kept for the life of
    /// this window. Dropped when the account changes — see <see cref="OpenToolSettingsAsync"/>.
    /// </summary>
    private readonly AccountLineages _lineages = new();

    /// <summary>
    /// The newest published plugin build, looked up once and compared against every game.
    ///
    /// Held by the window rather than by the inventory it feeds, because the inventory is rebuilt
    /// on every scan and this answer is about the internet, not about this machine's drives.
    /// </summary>
    /// <summary>
    /// Who is asked whether a newer mod exists.
    ///
    /// 🔴 **Eight seconds, not thirty.** The shared release client waits thirty, which is right for
    /// DOWNLOADING a build and absurd for a line on a card: opening the first game took twelve
    /// seconds on a slow answer, for a nicety. The download path keeps its own client and its own
    /// patience — this one only decides whether a sentence can be written.
    /// </summary>
    private readonly PluginReleases _releases =
        new(GitHubReleaseClient.ForMod(
            Core.Net.Http.Create(TimeSpan.FromSeconds(8))));

    /// <summary>
    /// What was decided for each game: apply the defaults here, start translating here, what this
    /// game is about, which translation was picked. Loaded once — it is a small file, and every
    /// card rendering reads from it.
    /// </summary>
    private GamePreferences _preferences = null!;

    /// <summary>
    /// Whether the one-click should also bring a translation down, for the card being shown.
    ///
    /// ⚠ Held here rather than read from the preferences on every draw, and the difference matters.
    /// The stored answer is honoured only where nothing is at stake (see
    /// <see cref="TranslationOffers.StartsTicked"/>); on a game carrying unpublished work the
    /// box starts unticked whatever was stored, because that "yes" was given about a game in
    /// another state. Once somebody ticks it here, it has to STAY ticked — recomputing the safe
    /// default on the redraw their own click causes would untick it under their hand.
    ///
    /// Set in <see cref="RenderReport"/> and nowhere else.
    /// </summary>
    private bool _takeTranslation;

    /// <summary>Which games are open right now. Never null: an unswept machine is an empty answer.</summary>
    private RunningGames _running = RunningGames.None;

    /// <summary>
    /// Games Play was pressed for, not seen running yet — counted as running from the click, so
    /// nothing writes into a game that is loading (see LaunchWatch).
    /// </summary>
    private readonly LaunchWatch _launches = new();

    private DispatcherTimer? _runningClock;

    /// <summary>
    /// When each watched game's translation file was last seen to change, by game path.
    ///
    /// Only games being played are in here, and they leave it when they close. It is what turns a
    /// ten-second question into a directory lookup instead of a file read.
    /// </summary>
    private readonly Dictionary<string, DateTime> _watchedStamps =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// ⚠ The beginning of an orchestration, and deliberately still small.
    ///
    /// Three cadences on one clock, because three questions have different costs and different
    /// worth: which games are open is asked every four seconds because it is nearly free, whether a
    /// played game's file has moved is asked every twelve because that is as often as it can
    /// usefully change — the mod's own save is debounced to thirty seconds — and whether what came
    /// off the network has aged out is asked every five minutes, because it can only happen once
    /// every six hours and answering it costs a dictionary lookup.
    ///
    /// One clock rather than two, because two clocks drift apart and nothing then knows the whole
    /// picture. When the periodic checks of versions, translations and branches arrive, they join
    /// this counter instead of starting their own — see the note in TODO.md about the tray, which is
    /// the point at which registering services would stop being an abstraction.
    /// </summary>
    private int _clockTicks;

    private const int TicksBetweenFileChecks = 3;   // 4 s per tick → about twelve seconds

    /// <summary>
    /// How often the tool checks whether a network answer has aged past its freshness.
    ///
    /// ⚠ Not how often it ASKS: <see cref="LoaderBuildResolver.Freshness"/> decides that, and this
    /// only decides how soon after an answer goes stale somebody notices. Five minutes against six
    /// hours costs nothing and keeps the delay invisible.
    /// </summary>
    private const int TicksBetweenStaleChecks = 75;  // 4 s per tick → about five minutes

    /// <summary>Situation per game path, so a row can be redrawn without redoing the work.</summary>
    private readonly Dictionary<string, GameSituationInfo> _situations =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// What the list is being asked to show. Not a <see cref="Situation"/>: those describe a game,
    /// and one of these describes the person — which games they take part in — so it could not be
    /// expressed as one without inventing a state a game does not have.
    /// </summary>
    private enum Lens { All, ReadyToPlay, Ready, Mine, TranslationAvailable, NoTranslationYet }

    private Lens _lens = Lens.All;

    /// <summary>
    /// Games whose installed translation belongs to a lineage this account takes part in, by path.
    ///
    /// Gathered while the situations are computed, where the local file is read anyway. Asking the
    /// question per row at filter time would re-read a file from disk on every keystroke in the
    /// search box.
    /// </summary>
    private readonly HashSet<string> _mine = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The site account each game is signed in with, by game path. Absent means signed in with
    /// none, which is the ordinary case.
    ///
    /// It is a fact about the GAME, not about this tool: somebody signs in from inside the mod,
    /// per game, and with twenty games installed there is otherwise no way to know which of them
    /// can publish.
    ///
    /// 🔴 **The SERVER is held with the name, and dropping it was the defect.** This used to keep
    /// the name alone — "only the name is ever held", said as though it were obvious — so the card
    /// compared that name with this tool's own and wrote "(you)" whenever the two matched. Two
    /// sites can carry the same user name and mean two different people, which is precisely why
    /// <see cref="ServerIdentity"/> checks the server FIRST. The card, holding half the fact, could
    /// not: a game linked on one instance and a tool pointed at another agreed on screen, in green,
    /// with a tooltip promising it "can publish" — while every tab refused every act.
    ///
    /// ⚠ The pair is what makes that impossible to write again: there is no bare name here to
    /// compare, so a comparison by name does not compile. That is the guard, not this comment —
    /// the previous one said the right thing and was read past.
    /// </summary>
    private readonly Dictionary<string, (string? User, string? Server)> _accounts =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The rows currently in the list, by game path, with what each was saying when it was built.
    ///
    /// ⚠ These belong to the ListBox. They are here to be UPDATED in place, never to be handed
    /// back through a new ItemsSource: an item carries its visual parent, and reusing one across
    /// two sources leaves the virtualising panel unable to anchor it — the window then goes down
    /// with no message at all.
    /// </summary>
    private readonly Dictionary<string, (RowFacts Facts, ListBoxItem Item)> _rows =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// True while the list is putting the selection back after being rebuilt.
    ///
    /// The event cannot tell a player's click from our own housekeeping, and treating the second
    /// as the first meant redrawing the card on the right for nothing — repeatedly, while the
    /// sweep was still running.
    /// </summary>
    private bool _restoringSelection;

    /// <summary>
    /// The window opens as large as this screen comfortably allows, rather than at a size someone
    /// guessed once.
    ///
    /// ⚠ A fixed default cannot be right for everybody, and picking a bigger number only moves who
    /// it is wrong for. The figures that matter are not the ones a hardware survey reports: those
    /// are PHYSICAL pixels, while everything here is measured in LOGICAL ones. A 1920x1080 screen
    /// at 150% scaling is 1280x720 to us — around 670 once the taskbar is out — so the person who
    /// shows up in the statistics as comfortably full-HD is the one a taller window would push off
    /// their own screen, with the bottom of the panel and its buttons simply unreachable.
    ///
    /// Below the comfortable size there are real machines, not rounding errors: about one Steam
    /// user in thirty has a screen 800 logical pixels tall or less (1366x768 alone is 2.5%), and
    /// the Steam Deck's 1280x800 is one of them — a platform this tool targets.
    ///
    /// So: ask the screen, take most of its working area, and never go under the minimum the
    /// layout needs. A large screen stops showing scrollbars for content that would have fitted;
    /// a small one keeps a window it can actually display.
    /// </summary>
    private void FitToScreen()
    {
        // Comfortable rather than maximal: a window that fills the screen edge to edge reads as
        // one that took over the machine, and leaves nowhere to grab it.
        const double comfortableWidth = 1220;
        const double comfortableHeight = 940;
        const double margin = 0.92;

        var screen = Screens?.ScreenFromWindow(this) ?? Screens?.Primary;
        if (screen is null) return;   // No screen to ask: the XAML defaults stand.

        // WorkingArea excludes taskbars and panels, and comes in physical pixels; Scaling turns it
        // into the units Width and Height are expressed in.
        var scaling = screen.Scaling > 0 ? screen.Scaling : 1.0;
        var availableWidth = screen.WorkingArea.Width / scaling;
        var availableHeight = screen.WorkingArea.Height / scaling;

        Width = Math.Max(MinWidth, Math.Min(comfortableWidth, availableWidth * margin));
        Height = Math.Max(MinHeight, Math.Min(comfortableHeight, availableHeight * margin));
    }

    public MainWindow()
    {
        // InitializeComponent is generated by the Avalonia XAML compiler, and it is what wires
        // up the x:Name fields. Declaring one by hand hides it, leaving every named control
        // null — which fails at construction, not at build.
        InitializeComponent();

        FitToScreen();

        _platform = PlatformFactory.Create();
        UiStalls.Start(_platform.UserDataDirectory);

        SearchBox.TextChanged += (_, _) => RefreshList();
        RescanButton.Click += async (_, _) => await ScanAsync();
        FoldersButton.Click += async (_, _) => await OpenFoldersAsync();
        SettingsButton.Click += async (_, _) => await OpenSettingsAsync();
        SmartDefaultsButton.Click += async (_, _) => await OpenSmartDefaultsAsync();
        ModelTestButton.Click += async (_, _) => await OpenModelTestAsync();
        ToolSettingsButton.Click += async (_, _) => await OpenToolSettingsAsync();
        AboutButton.Click += async (_, _) => await new AboutWindow().ShowDialog(this);

        AdornToolbar();

        // 🔴 A window closed while a browser editor is open used to leave that session running.
        // The follower lives in a detached task, so the process exiting simply took it — the site
        // kept the session for its whole inactivity window, the page still open on it went on
        // accepting saves, and nothing on this machine was ever going to fetch them.
        Closing += OnClosingWithEditorOpen;

        // ⚠ Nothing to manage until the machine has been read once: the folder list is read by the
        // inventory, and the inventory does not exist until the first scan has run. Pressing this
        // during the opening sweep — several seconds, with the window fully up — went straight into
        // a null reference. Disabled rather than guarded silently, so the button says why it cannot
        // be pressed instead of doing nothing when it is. ScanAsync turns it on.
        FoldersButton.IsEnabled = false;
        ToolTip.SetTip(FoldersButton, "Available once the search for games is done.");
        GameList.SelectionChanged += async (_, _) =>
        {
            if (_restoringSelection) return;

            // ⚠ Back to Home on every game. The tab is a place in ONE card, not a preference about
            // the tool: carried across a click in the list, it would drop somebody into the
            // machinery of a game they have not looked at yet.
            _gameTab = GameTab.Home;
            _openBlocks.Clear();

            await ShowSelectedAsync();
        };

        // Escape closes the card, like it closes everything else. Tunnelling rather than bubbling
        // so it is heard even while the search box or the list has the focus, which is where the
        // focus actually is when someone wants out.
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Avalonia.Input.Key.Escape) return;
            if (_selected is null) return;

            CloseCard();
            e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);

        _settings = new SettingsStore(_platform);
        _preferences = new GamePreferences(_platform);
        _online = new OnlineCatalogCache(_platform);

        // After the settings exist, not while the buttons are being wired: this reads the stored
        // token, and reading it a line too early is a null reference at startup rather than a
        // wrong pixel.
        ShowAccount();

        BuildLanguageBox();
        BuildFilterBar();

        // ⚠ The give at the end of a scroll is NOT hooked up here any more: it is declared once, on
        // every ScrollViewer in the program, by a style in App.axaml. Two lines here were two
        // windows out of nine that had it.

        Loaded += async (_, _) =>
        {
            // 🔴 Before the scan and before anything is asked of anybody. The scan itself sends
            // nothing, but the window that follows it does, and a question asked afterwards would
            // be asked about something already done.
            await AskAboutGoingOnlineAsync();

            // After the answer, before the scan: the first thing drawn is already right, rather
            // than a bar that says one thing and corrects itself once the list arrives.
            RefreshOnlineIndicator();

            await ScanAsync();

            // A pack double-clicked to open this window, or while it was searching: there are
            // games to offer now. Later ones arrive through the event.
            PackInbox.Arrived += OnPackArrived;
            await OpenArrivedPacksAsync();

            // After the scan, never before: the games are what someone opened the tool for, and a
            // question put to GitHub must not delay the list by so much as a frame.
            await LookForToolUpdateAsync();
        };

        // Some of this program's files are read on first use, after the strip was drawn: a file found
        // unreadable then is told at once, not at the next visit to the overview.
        Reading.OwnFileTroubled += OnOwnFileTroubled;

        Closed += (_, _) =>
        {
            PackInbox.Arrived -= OnPackArrived;
            Reading.OwnFileTroubled -= OnOwnFileTroubled;
        };
    }

    private void OnOwnFileTroubled() =>
        Dispatcher.UIThread.Post(() =>
        {
            if (OverviewTop.IsVisible) BuildOverviewTop();
        });

    /// <summary>
    /// Puts a mark on each toolbar button.
    ///
    /// Here rather than in the XAML because the paths live in Glyphs, and a second copy of a mark
    /// written in markup is a copy free to drift from the first. It also keeps the markup readable:
    /// a row of buttons still reads as a row of buttons with their labels on.
    ///
    /// ⚠ The row has to keep fitting at the minimum window width. It does because "Add a folder..."
    /// left it for the window it belongs to — five marks cost about what that one button did. Adding
    /// a seventh control here means measuring again, not assuming.
    /// </summary>
    /// <summary>Written once: the button says this again once the first scan has run.</summary>
    private const string FoldersTip = "Folders to search for games, besides Steam, Epic and GOG";

    private void AdornToolbar()
    {
        Glyphs.Adorn(FoldersButton, Glyphs.Folder());
        Glyphs.Adorn(RescanButton, Glyphs.Refresh());
        Glyphs.Adorn(SettingsButton, Glyphs.Sliders());
        Glyphs.Adorn(ToolSettingsButton, Glyphs.Gear());
        Glyphs.Adorn(AboutButton, Glyphs.Info());

        // Said once here rather than in five places: which of the two settings windows a button
        // opens is the one thing about this row people get wrong.
        ToolTip.SetTip(FoldersButton, FoldersTip);
        ToolTip.SetTip(RescanButton, "Search for games again");
        ToolTip.SetTip(SettingsButton, "Settings written into your games");
        ToolTip.SetTip(ToolSettingsButton, "Settings for UGT Manager itself");
        ToolTip.SetTip(AboutButton, "About UnityGameTranslator Manager");
    }

    // ---------------------------------------------------------------- this tool's own updates

    /// <summary>
    /// Asks once, at startup, whether a newer build of the tool exists — and says so with a notice
    /// that leads somewhere rather than a box to dismiss.
    ///
    /// Silent when there is nothing new: "up to date" on every launch is a line people stop seeing,
    /// and then it is not there when it matters.
    ///
    /// ⚠ NOT silent when the check failed, and that distinction was got wrong here first. A tool
    /// that says nothing after a blocked request is telling someone it looked, when it did not —
    /// and a firewall prompt that was refused, or never appeared, looks exactly like this. The same
    /// rule as everywhere else in this window: name it, and put the way out one click away. There
    /// is no automatic retry, on purpose — a connection a firewall is refusing does not become
    /// available by being asked again a second later, and asking on a timer is how a tool ends up
    /// looking like the thing the firewall was right to stop.
    /// </summary>
    private async Task LookForToolUpdateAsync()
    {
        var settings = _settings.Current;
        if (!settings.OnlineMode || !settings.CheckToolUpdates) return;

        SelfUpdateCheck result;
        try
        {
            result = await new SelfUpdater(_platform).CheckAsync(settings.ToolReleaseChannel);
        }
        catch (Exception ex)
        {
            result = new SelfUpdateCheck(SelfUpdateState.CheckFailed, null, ex.Message);
        }

        ShowUpdateNotice(result);
    }

    /// <summary>
    /// Puts the toolbar notice in step with an answer about tool updates — whichever answer, and
    /// from wherever it came.
    ///
    /// 🔴 **Written from the STATE, not from the event.** It used to be a switch inside the startup
    /// check, and "up to date" did nothing at all — which is fine the first time, when the slot is
    /// empty, and wrong every time after: a failure notice put there at launch survived a later
    /// check that succeeded, and stayed for the whole session. So this method clears as
    /// deliberately as it writes.
    ///
    /// The same shape of defect this project keeps meeting — see the Settings window's LastCheck,
    /// which is what lets the answer travel back here at all.
    /// </summary>
    /// <summary>
    /// The most recent answer about this tool's own updates, from wherever it came — the check at
    /// startup, or a "Check now" pressed in the Settings window.
    ///
    /// 🔴 Kept because TWO screens render from it and neither owned it: the toolbar notice, written
    /// once at launch, and the Updates card in Settings, which was handed whatever the caller
    /// happened to hold. Both went stale after a re-check, in opposite ways — one kept saying the
    /// check had failed, the other showed nothing at all.
    /// </summary>
    private SelfUpdateCheck? _lastToolCheck;

    private void ShowUpdateNotice(SelfUpdateCheck result)
    {
        // One place records it, and it is the one place every answer passes through.
        _lastToolCheck = result;

        switch (result.State)
        {
            // Which copy is behind — this one, the installed one, or both — is named (InstalledCopy).
            case SelfUpdateState.Available when result.Offer is not null:
            case SelfUpdateState.UpToDate:
                if (InstalledCopy.For(new SelfInstaller(_platform), result) is { } notice)
                {
                    ShowUpdateNotice(notice.Label, notice.Tip, notice.Primary, result);
                    break;
                }

                // Nothing to say, and saying nothing means REMOVING whatever was there. An empty
                // slot is the honest rendering of "this tool is current".
                UpdateSlot.Content = null;
                break;

            // GitHub's hourly limit, reached: the message says when it lifts, and nothing on this
            // machine is to blame — no firewall advice, which sent people looking for a fault.
            case SelfUpdateState.CheckFailed when result.RateLimited:
                ShowUpdateNotice("Couldn't check for updates",
                    $"Updates to UGT Manager, not UGT Mod.\n\n{result.Message}",
                    primary: false, result);
                break;

            default:
                ShowUpdateNotice("Couldn't check for updates",
                    $"Updates to UGT Manager, not UGT Mod.\n\n{result.Message}\n\nA firewall, "
                    + "antivirus or proxy may be blocking UGT Manager. Open Settings to try again "
                    + "or set a proxy.",
                    primary: false, result);
                break;
        }
    }

    private void ShowUpdateNotice(string label, string tip, bool primary, SelfUpdateCheck found)
    {
        var notice = new Button { Content = label, FontSize = 12 };
        if (primary) notice.Classes.Add("primary");

        // A failed check is a warning: amber, like every warning in this program, so it is not read
        // as one more toolbar button.
        else notice.Foreground = Brush("StatusWarning");

        ToolTip.SetTip(notice, tip);

        // The answer travels with the click: someone who opened this window to find out why must
        // land on the reason, not on an empty panel and a button to press again.
        notice.Click += (_, _) => OpenToolSettings(found);

        UpdateSlot.Content = notice;

        // ⚠ It ARRIVES rather than appearing. This lands in a bar the reader is already looking at,
        // minutes after the window opened, and a control that blinks into an unchanged row is
        // indistinguishable from one that was always there — which is how an update notice goes
        // unread. Same movement as any replaced content in this window; see Motion.
        Motion.Arrive(notice);
    }

    // ---------------------------------------------------------------- scanning

    /// <summary>
    /// The reader of games, rebuilt from whatever catalogue is in force.
    ///
    /// ⚠ Its own method because the catalogue can change under it: the window starts on the copy
    /// this machine already had and asks the publisher afterwards, so a newer one lands while the
    /// list is on screen and everything derived from it has to be made again.
    /// </summary>
    private void BuildInventory()
    {
        _inventory = new GameInventory(_platform, _catalog, new CatalogApiClient(),
                                       _settings.Current.ApiToken)
        {
            Lineages = _lineages,

            // 🔴 What lets a ROW be built from the same report the card is built from. Without it
            // the list had to build its own — nine fields out of twenty-three — and every field
            // added afterwards had to be copied across by hand. See GameInventory.Online.
            Online = _online,

            // ⚠ Same answer as the loader lookup: both are "what newer build exists for a game",
            // asked before anybody clicked. Leaving one on while the other is off would make the
            // setting mean half of what it says.
            Releases = _settings.Current.OnlineMode && _settings.Current.CheckContentUpdates
                ? _releases
                : null,
            Channel = string.Equals(_settings.Current.Channel, "beta", StringComparison.OrdinalIgnoreCase)
                ? ReleaseChannel.Beta
                : ReleaseChannel.Stable,

            // Which BepInEx 6 stream to measure "up to date" against. Read once here rather than
            // per report: the settings window rebuilds the reports when it changes.
            BepInEx6Channel = _settings.Current.BepInEx6Channel,
        };

    }

    /// <summary>
    /// Asks the publisher for a newer catalogue once the window is up, and redraws if one arrives.
    ///
    /// ⚠ Silent when nothing changes, and silent on failure: not having today's catalogue costs a
    /// loader version nobody has asked about yet, and the copy in force is always a real one.
    /// </summary>
    private async Task RefreshCatalogAsync()
    {
        if (!_settings.Current.OnlineMode) return;

        var fresh = await Task.Run(() => new CatalogProvider(_platform).Get());

        // Only when it actually reached somebody. Cache and Embedded are what we already started
        // from, so applying them again would redraw the whole list to change nothing.
        if (fresh.Source is CatalogSource.Cache or CatalogSource.Embedded) return;

        _catalog = fresh.Document;
        BuildInventory();

        await RepublishAsync();
    }

    private async Task ScanAsync()
    {
        Busy(true, "Searching for games...");
        ShowScanning();

        _sweep?.Cancel();

        // 🔴 **The catalogue is read off this machine, and asked for over the network afterwards.**
        // CatalogProvider tries GitHub, then the site mirror, and only then falls back to the cache
        // it already has — which is right for a CLI with nothing else to do, and wrong here: it put
        // two network timeouts in front of the first thing anybody sees. Measured on this machine,
        // "manager scan" takes 0.4s offline and 6.3s online, and the sweep of the drives is 0.2s of
        // that. The whole wait was one HTTP request nobody was waiting for.
        //
        // ⚠ There is always something to start from: the cache from last time, or the copy compiled
        // into this binary. A loader published this morning is the only thing missing, for a few
        // seconds, on a screen that is not yet showing loaders.
        var result = await Task.Run(() => new CatalogProvider(_platform).Get(offline: true));
        _catalog = result.Document;
        // Asked once and shared by every report built from here — see PluginReleases. Forgotten
        // first because reaching this method IS the gesture that means "look again": a rescan
        // that re-read the drives and kept yesterday's idea of the newest plugin would be a
        // refresh button that refreshes some things.
        _releases.Forget();

        // ⚠ **And the loader builds with it, which is exactly what "some things" meant.** The
        // resolver holds its answers for six hours, so a rescan two hours after the last one asked
        // the publishers nothing at all — the one gesture that means "look again" quietly refreshed
        // the mod's version and not the loaders'.
        //
        // ⚠ Only what is more than a minute old. Four loaders is up to four GitHub requests against
        // sixty an hour for this whole address, and a rescan is a button somebody can lean on;
        // forgetting everything unconditionally would let an afternoon of testing spend the
        // allowance, after which every answer is a refusal cached as the catalogue's pin.
        LoaderBuildResolver.Forget(TimeSpan.FromMinutes(1));

        // ⚠ The token goes with the search, and only so the answer carries this account's own vote.
        // Without it every arrow drew neutral whatever somebody had chosen, so a second click
        // withdrew the vote they meant to confirm.
        BuildInventory();

        // There is a folder list to show from here on — see the note where it is switched off.
        FoldersButton.IsEnabled = true;

        ToolTip.SetTip(FoldersButton, FoldersTip);

        // Which copy of the catalogue is in force is for the CLI's `catalog` verb, not the status bar.
        Status("Searching your drives for games...");

        // ⚠ **Ten seconds of nothing is what makes ten seconds feel long.** The gear has a second
        // line for exactly this — see SpinningGear.Detail, which exists so the caption can stay
        // still while something under it moves. Posted, because the sweep reports from its own
        // thread.
        _inventory.Report = where => Dispatcher.UIThread.Post(() =>
        {
            if (_scanGear is not null) _scanGear.Detail = where;
        });

        var found = await Task.Run(() => _inventory.ScanAll());

        _inventory.Report = null;

        // The games themselves are being replaced, so rows built for the previous set have nothing
        // left to describe.
        _rows.Clear();

        _games.Clear();
        _games.AddRange(found.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase));
        _scannedOnce = true;

        // Before the rows are built, so the first thing drawn is already right rather than correct
        // itself four seconds later.
        var toSweep = _games.ToList();
        _running = await Task.Run(() => RunningGames.Sweep(toSweep));
        WatchForRunningGames();

        // 🔴 **The first reading of every game's files, off this thread** (2026-10-22). The reports
        // remember what they read against each file's stamp, so every pass after the first costs
        // 60-160 ms — but the first one read 69 translation files cold, on this thread, and froze
        // the window close to four seconds just as the list appeared (ui-stalls.log: translation
        // 9.5 s summed over threads, runtime libraries 1.5 s). Read here, under the gear, and the
        // pass below only finds what is already remembered. The reports themselves are thrown
        // away: RepublishRows builds the ones it shows, after SettleSetupWay.
        if (_scanGear is not null) _scanGear.Detail = "Reading translations...";
        var toRead = _games.ToArray();
        var warm = await Task.Run(() =>
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Parallel.ForEach(toRead, game => _inventory.BuildReport(game));
            return clock.ElapsedMilliseconds;
        });
        UiStalls.Note(warm, $"first reading of {toRead.Length} games, off the interface thread: {warm} ms; "
                            + $"report steps: {ReportTimings.TakeSummary()}");

        BuildFilterBar();
        RepublishRows();

        // ⚠ The overview rather than RepublishAsync, and deliberately: a rescan lands on the
        // summary. Restoring a card for whatever happened to be selected before would answer a
        // question nobody asked, on a list that has just been rebuilt from the drives.
        ShowOverview();
        Busy(false, "Ready.");

        // ⚠ Not in WarmInBackground: that list asks the network and waits for the person's answer
        // about going online, and this reads the disk only. Nothing to republish either — no row
        // shows where libraries come from; it only spares the first card of such a game its
        // seconds of reading (GameInventory.WarmRuntimeLibrarySources).
        var inventory = _inventory;
        _ = Task.Run(inventory.WarmRuntimeLibrarySources);

        WarmInBackground();
    }

    /// <summary>
    /// Every answer that comes from somewhere other than this machine, asked after the first paint.
    ///
    /// 🔴 **Block on the disk, never on the network.** These were once awaited between the scan and
    /// the first paint — ten seconds of patience holding back a list already read off the disk and
    /// with nothing to learn from them. What the window IS comes from the machine; what somebody
    /// else has to say about it sharpens the rows afterwards.
    ///
    /// 🔴 **Every warmer here ends with <see cref="RepublishAsync"/>, and that is the whole
    /// contract.** A row is drawn from what was known when it was drawn; an answer arriving later
    /// changes nothing on screen unless somebody republishes. Three separate defects have been this
    /// exact omission, each found by a person clicking things one at a time to make the list tell
    /// the truth:
    ///   · the loader tag that appeared only on a SELECTED game (see WarmLoaderBuildsAsync);
    ///   · the sync verdict missing from the rows;
    ///   · the mod update nobody was told about until they had clicked every game in the library.
    ///
    /// ⚠ **It used to be two calls to make in the right order, written here as a rule.** A rule in
    /// a comment is obeyed by whoever reads it, and thirteen places had to: some did one of the two,
    /// some left the card out. One call now does the whole thing, and doing it twice costs a redraw
    /// and breaks nothing.
    ///
    /// ⚠ **So this list is the place to add a source, and the only one.** A lookup started anywhere
    /// else is a lookup nobody republishes for — which does not fail, does not log, and shows a
    /// stale screen to somebody who has no reason to doubt it. Adding a warmer is one line here plus
    /// a method that ends like its neighbours.
    ///
    /// ⚠ Nothing lies in the meantime: each source distinguishes "not asked yet" from "nothing to
    /// report", which is why those properties exist at all.
    /// </summary>
    /// <summary>
    /// Puts the question once, on the first launch that has never had an answer.
    ///
    /// ⚠ Awaited, and it is the only thing on this path that is: everything else about the first
    /// paint exists to avoid making somebody wait. But the answer decides whether the calls that
    /// follow may happen at all, so there is nothing to overlap it with.
    ///
    /// ⚠ A window closed without choosing leaves the flag false and writes nothing — so the tool
    /// stays offline for this session and asks again next time. Dismissing a question is not
    /// answering it.
    /// </summary>
    private async Task AskAboutGoingOnlineAsync()
    {
        if (_settings.Current.OnlineAsked) return;

        var answer = await FirstRunWindow.AskAsync(this);
        if (answer is not { } online) return;

        var settings = _settings.Current;
        settings.OnlineAsked = true;
        settings.OnlineMode = online;
        _settings.Save(settings);
    }

    /// <summary>
    /// Says, permanently, whether this tool may ask anybody anything.
    ///
    /// 🔴 **A program that decides on its own whether to reach the network owes an answer to
    /// "which one am I in?" without being asked.** Nothing said it: the switch was three clicks
    /// away in a settings window, under a name that spoke of catalogues, and a library showing no
    /// community translations looked identical whether nobody had published any or this tool had
    /// simply never asked.
    ///
    /// ### The colours are the ones the notices use, and grey is not a downgrade
    ///
    /// ⚠ **Offline by choice is NOT red.** Red means nothing here can work; offline, everything
    /// except lookups still does — games are found, the mod installs, what is on this machine is
    /// managed. Painting a legitimate choice as a fault is how a colour scheme stops being read.
    /// Amber is kept for the one case that is genuinely unresolved: the question was closed rather
    /// than answered, so the tool is offline by default and not by decision.
    /// </summary>
    private void RefreshOnlineIndicator()
    {
        var settings = _settings.Current;

        var (label, colour, why) = !settings.OnlineAsked
            ? ("Offline", "StatusWarning",
               "The question about going online was not answered, so UGT Manager stays offline. "
               + "It is asked again at the next launch, or tick \"Work online\" in Settings.")
            : settings.OnlineMode
                ? ("Online", "StatusSuccess",
                   "UGT Manager asks UGT Website for translations of your games (it sends their "
                   + "names or Steam IDs) and checks for new versions. To stop it, untick \"Work "
                   + "online\" in Settings.")
                : ("Offline", "StatusNeutral",
                   "UGT Manager sends nothing. Finding games, installing UGT Mod and managing local "
                   + "files still work. To go online, tick \"Work online\" in Settings.");

        OnlineLabel.Text = label;
        OnlineDot.Fill = Brush(colour);
        ToolTip.SetTip(OnlineIndicator, why);
    }

    private void WarmInBackground()
    {
        using var stall = UiStalls.Doing("WarmInBackground");
        // 🔴 The gate, and it belongs here rather than in each warmer. Every source below already
        // refuses when OnlineMode is off; none of them knows the difference between "answered no"
        // and "never asked", and the second must behave like the first until somebody has said
        // otherwise — including when the question was closed rather than answered.
        if (!_settings.Current.OnlineAsked) return;

        _ = FillLineagesAsync();

        // ⚠ Before the loader builds, which measure themselves against the catalogue it refreshes.
        _ = RefreshCatalogAsync();

        _ = WarmLoaderBuildsAsync();

        _ = WarmPluginReleaseAsync();

        StartOnlineSweep();
    }

    /// <summary>
    /// Asks the site which lineages belong to this account, and sharpens the rows when it answers.
    ///
    /// ⚠ One call for the whole library, so it is worth making early — just not worth waiting for.
    /// The filter "My translations" and the count of contributions waiting both read it, and both
    /// already know how to say "not asked yet" rather than "none".
    /// </summary>
    /// <summary>
    /// The token to ask the site with — none when this tool is not allowed to ask anything.
    ///
    /// 🔴 **The lineage lookup was the one network call that ignored the switch.** Every other
    /// warmer opens with `if (!OnlineMode) return`; this one went straight to `/me/translations`,
    /// so somebody signed in who had turned the community catalog OFF still had their account
    /// queried at every launch. The settings screen says in as many words that off means this tool
    /// never asks the site anything, and it was not true.
    ///
    /// ⚠ Written as one named property rather than a guard copied into the three call sites — the
    /// warmer, the sign-in/out refresh and the game card. Three copies is three places to forget,
    /// and forgetting is exactly what happened here.
    ///
    /// ⚠ Passing null rather than skipping the call: EnsureAsync(null) clears the index, which is
    /// the honest state — "we do not know whose these are" — where leaving a previous answer in
    /// place would keep claiming roles read before the switch was turned off.
    /// </summary>
    private string? ApiTokenForLookups =>
        _settings.Current.OnlineMode ? _settings.Current.ApiToken : null;

    private async Task FillLineagesAsync()
    {
        await _lineages.EnsureAsync(ApiTokenForLookups);

        // 🔴 The site refused the token: it was revoked from the account, or it expired. Keeping it
        // would leave this tool claiming to be signed in with a credential that no longer opens
        // anything — and the person who cut it from their account would see nothing change here.
        //
        // ⚠ Forgotten locally and not handed back: there is nothing left to revoke, and asking
        // would only tell a site that has already decided.
        if (_lineages.TokenRefused)
        {
            var settings = _settings.Current;
            settings.ApiToken = null;
            settings.ApiUser = null;
            settings.ApiTokenServer = null;
            _settings.Save(settings);
        }

        // Redrawn because the answer changes what a row says — the same reason the loader builds
        // redraw, and the same shape.
        BuildFilterBar();
        await RepublishAsync();
    }

    /// <summary>
    /// Fills in what the community has, in the background.
    ///
    /// The window is usable immediately and rows sharpen as answers arrive, rather than the list
    /// staying empty until every game has been looked up. Only Steam gives us an id to look up
    /// with, so the others simply say so instead of pretending to know.
    /// </summary>
    private void StartOnlineSweep()
    {
        if (!_settings.Current.OnlineMode) return;
        using var stall = UiStalls.Doing("StartOnlineSweep");

        // Every moddable game, not just the Steam ones: a library bought on Epic or installed
        // by hand would otherwise read "no translation yet" for ever.
        var ids = _games.Where(g => g.IsModdable)
                        .Select(OnlineCatalogCache.KeyFor)
                        .Distinct()
                        .ToList();
        if (ids.Count == 0) return;

        _sweep = new CancellationTokenSource();
        var token = _sweep.Token;

        // The lineage each game is running, so the answer can name a translation that has left the
        // catalogue and is still the one installed — a Main delisted for holding no translated line
        // is out of every listing, and losing it would take the author, the sync verdict and the
        // votes off the card of the very file in front of the reader.
        //
        // ⚠ Read once, off the same reports the rows are built from. Asking per game inside the
        // sweep would parse every translation file again.
        var lineages = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        // And the card its player confirmed (`game_choice`), from the same reports: the site then
        // answers for that card rather than for what the folder says (2026-10-05).
        var cards = new Dictionary<string, long?>(StringComparer.OrdinalIgnoreCase);
        var moddable = _games.Where(g => g.IsModdable).ToList();

        _ = Task.Run(async () =>
        {
            // 🔴 **Off the interface thread** (2026-10-22, measured: 353 ms of a 1 s freeze just
            // after the list appeared). Sixty-nine reports one after the other, on the window's
            // thread, to read two fields each; BuildReport touches no control and runs off it
            // everywhere else.
            foreach (var game in moddable)
            {
                var key = OnlineCatalogCache.KeyFor(game);
                if (lineages.ContainsKey(key)) continue;

                var built = _inventory.BuildReport(game);
                lineages[key] = built.LocalTranslation?.Uuid;
                cards[key] = built.ConfirmedGame is { Source: GameCandidates.CatalogueSource } chosen
                             && long.TryParse(chosen.Id, out var card) ? card : null;
            }

            var done = 0;
            await _online.RefreshAsync(ids, async (appId, _) =>
            {
                done++;
                var progress = done;
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    // 🔴 Requested, not run: answers arrive one per game, a whole batch at once,
                    // and redrawing the list for each froze the window for seconds just after it
                    // appeared. See RequestRepublishRows.
                    RequestRepublishRows();

                    Status($"Checking community translations... {progress}/{ids.Count}");
                });
            }, token, key => lineages.TryGetValue(key, out var uuid) ? uuid : null,
               key => cards.TryGetValue(key, out var card) ? card : null);

            if (!token.IsCancellationRequested)
                await Dispatcher.UIThread.InvokeAsync(() => Status("Ready."));
        }, token);
    }

    /// <summary>
    /// Makes the whole window say what is currently known. **The one way to do that.**
    ///
    /// 🔴 **It replaces a sequence copied by hand into thirteen places.** The rule was written down
    /// — "every warmer ends with RecomputeSituations() and RefreshList()" — and a written rule is
    /// obeyed by whoever reads it. Some sites did one of the two, some forgot the card, and the
    /// comment that stated the rule also listed three defects that were this exact omission: a
    /// loader tag, a sync verdict and a mod update, each of them a fact this window held and did not
    /// show until somebody clicked every game in their library.
    ///
    /// ⚠ **Reconciles from the state; it is not a transition.** Whatever changed and wherever it
    /// came from, this makes the screen match what is known now — so a source that answers late has
    /// exactly one thing to call, and calling it twice costs a redraw and breaks nothing.
    ///
    /// ⚠ The filter bar is deliberately NOT here: it answers which LENSES exist, which changes when
    /// somebody signs in or a game starts, not when an answer arrives about a game. Its three
    /// callers say so themselves.
    /// </summary>
    private async Task RepublishAsync()
    {
        RepublishRows();

        // Whatever is on the right, which is the overview when no game is selected. The card was
        // the half most often forgotten by the hand-written version, and the overview was never
        // refreshed by any of them.
        await ShowWhateverIsOnTheRightAsync();
    }

    /// <summary>
    /// The same reconciliation, stopping short of the card.
    ///
    /// ⚠ **One caller, and it has a reason rather than an excuse**: the community sweep answers
    /// once per game, so up to forty times in a few seconds. Rebuilding the card that often would
    /// throw away a loader picked in a dropdown while somebody was looking at it — the same reason
    /// the running-games clock only redraws the card when the game it is about has started or
    /// stopped.
    /// </summary>
    /// <summary>
    /// Asks for <see cref="RepublishRows"/> once, however many answers ask for it before it runs.
    ///
    /// 🔴 **Measured, and it was the freeze after the list appeared.** The community lookup answers
    /// per game — forty callbacks for one batch — and each rebuilt every game's report and every
    /// row on this thread: 250 ms a pass on 62 games, forty passes in a row. Any number of answers
    /// now raises one flag, and one redraw serves them all.
    ///
    /// ⚠ Not a timer: the redraw is posted at Background priority, so it runs as soon as input and
    /// painting are served — the answers that land meanwhile ride on it, and nothing waits.
    ///
    /// ⚠ The flag is lowered by the redraw itself, immediately before a pass that has no condition
    /// left to refuse on — so a request cannot be swallowed. Interface thread only.
    /// </summary>
    private void RequestRepublishRows()
    {
        if (_rowsRepublishPending) return;
        _rowsRepublishPending = true;

        Dispatcher.UIThread.Post(() =>
        {
            _rowsRepublishPending = false;
            RepublishRows();
        }, DispatcherPriority.Background);
    }

    private bool _rowsRepublishPending;

    private void RepublishRows()
    {
        using var stall = UiStalls.Doing("RepublishRows");
        RecomputeSituations();

        // Contents rather than a rebuild wherever membership cannot move — which is everywhere
        // except under a filter, where learning something about a game can put it in or out of the
        // visible set. Rebuilding drops the selection and restores it, and doing that on every
        // answer is what used to make the list flash.
        //
        // 🔴 **And only when there are rows to update at all.** RefreshRowContents walks the rows
        // the list already holds: it can change what one SAYS, never bring one into being. With
        // none it walks nothing, builds nothing, and says nothing about it.
        //
        // ⚠ That is not a hypothetical — it shipped. A scan clears the rows and then asks for this,
        // so the first paint showed an EMPTY list under a subtitle reading "58 Unity games found",
        // and clicking any lens filled it, because a lens is the one case that rebuilds. The old
        // code was safe by accident: this choice lived in the community sweep, which only ever runs
        // once a list exists.
        if (_lens == Lens.All && _rows.Count > 0) RefreshRowContents();
        else RefreshList();

        // ⚠ Counted here, with the rows, and not once at the scan: overruling a refusal ("Let me
        // try anyway") or taking the overrule back changes it, and the subtitle went on counting
        // the game among those that cannot be modded (2026-09-21).
        UpdateSubtitle();
    }

    /// <summary>
    /// Rebuilds every row's situation from what is currently known. Cheap: it reads the caches,
    /// it does not go looking again.
    ///
    /// ⚠ Call <see cref="RepublishAsync"/> instead unless you are one of the two methods above:
    /// this only refreshes what is REMEMBERED, and nothing on screen changes until somebody redraws.
    /// </summary>
    private void RecomputeSituations()
    {
        _situations.Clear();
        _playStates.Clear();
        _mine.Clear();
        _accounts.Clear();
        _confirmedNames.Clear();

        // Where the time goes, per step — see UiStalls. A freeze here was measured once and fixed
        // (2026-09-19), then came back unnoticed (2026-09-27): the breakdown stays.
        var clock = System.Diagnostics.Stopwatch.StartNew();

        // Before any row is read, so each is drawn from the settled answer. See SettleSetupWay:
        // at launch this is the first place to see a Setup answered while the tool was closed.
        // ⚠ On this thread and in order: it writes the preferences and the held drafts.
        foreach (var game in _games) SettleSetupWay(game);
        var settle = clock.ElapsedMilliseconds;

        // 🔴 **Read in parallel, recorded in order** (2026-09-27). ReadSituation touches no control
        // and no shared state — it already runs off this thread for a game being played — so the
        // sixty-odd reports, each a handful of small files, are read side by side; only the
        // recording below touches the window's collections. A pass went from ~400 ms to what the
        // slowest few games cost, and the start of the tool runs five of them.
        var games = _games.ToArray();
        var read = new (GameSituationInfo Situation, bool Mine, (string? User, string? Server) Account, PlayState Play, string? Confirmed, string? SyncedWith)[games.Length];
        Parallel.For(0, games.Length, i => read[i] = ReadSituation(games[i]));

        for (var i = 0; i < games.Length; i++)
        {
            var (situation, mine, account, play, confirmed, _) = read[i];
            var path = games[i].Path;
            _situations[path] = situation;
            _playStates[path] = play;
            if (mine) _mine.Add(path);
            if (account.User is not null) _accounts[path] = account;
            if (confirmed is not null) _confirmedNames[path] = confirmed;
        }

        UiStalls.Note(clock.ElapsedMilliseconds,
            $"RecomputeSituations {clock.ElapsedMilliseconds} ms over {games.Length} games: SettleSetupWay {settle} ms; "
            + $"summed over threads: report {_readReport} ms, situation {_readSituation} ms, play {_readPlay} ms; "
            + $"report steps: {ReportTimings.TakeSummary()}");
        _readReport = _readSituation = _readPlay = 0;
    }

    private long _readReport, _readSituation, _readPlay;

    /// <summary>
    /// One game's situation, read from the disk and from what the community lookup already said.
    ///
    /// Pulled out of the loop so a single game can be re-read on its own — which is what a game
    /// being played needs, since the mod is writing to its translation file while somebody plays.
    /// Nothing here touches the network: the online answer comes from the cache and never from a
    /// fresh request, so re-reading one game costs a file and no quota.
    ///
    /// ⚠ Touches no control AND no shared state: it runs on a background thread while a game is
    /// being played, and _mine is a set the interface thread edits elsewhere. Whether this game
    /// belongs to the account is therefore RETURNED rather than recorded, and the caller writes it
    /// down where doing so is safe. Reaching into that set from here was a race with a full
    /// recompute — rare, and the kind that corrupts a collection rather than failing cleanly.
    /// </summary>
    private (GameSituationInfo Situation, bool Mine, (string? User, string? Server) Account, PlayState Play, string? Confirmed, string? SyncedWith)
        ReadSituation(GameInstall game)
    {
        // 🔴 **The same report the card is built from — there is no longer a second builder.**
        // This method used to assemble its own GameReport, filling nine of its twenty-three fields,
        // and every field added to the real one afterwards had to be copied here by hand. Three
        // defects were that copy being forgotten; a fourth was MyPosition, never copied at all, so
        // "contribution frozen" and its two neighbours had no path to a row while the card showed
        // them. Nothing is copied now, so nothing can be missed.
        //
        // ⚠ Asks nobody: BuildReport reads the disk and the community cache and makes no request.
        // That is what allows this to run for every game on every answer the sweep brings back.
        var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var report = _inventory.BuildReport(game);
        var t1 = System.Diagnostics.Stopwatch.GetTimestamp();

        // "We asked and nobody has published anything" is only true if we asked. A tool that may
        // ask nobody has legitimately finished asking, which is the second half of this.
        var checkedOnline = report.OnlineChecked || !_settings.Current.OnlineMode;

        // ⚠ Only when the account's lineages have actually been read. Unknown and none look
        // identical from here, and announcing "nobody is waiting" on that basis would be a guess
        // dressed as a fact — the reason AccountLineages exposes Known at all.
        var waiting = _lineages.Known
            ? report.MyPosition?.BranchesWithWork ?? report.MyPosition?.BranchesCount
            : null;

        var situation = SituationReader.Read(report, _settings.ResolveTargetLanguage(),
                                             checkedOnline, waiting, _settings.Current.ApiUser);
        var t2 = System.Diagnostics.Stopwatch.GetTimestamp();
        var play = PlayStateOf(report);
        var t3 = System.Diagnostics.Stopwatch.GetTimestamp();

        // Atomic: this also runs off the UI thread, for a game being played.
        double ms = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        System.Threading.Interlocked.Add(ref _readReport, (long)((t1 - t0) * ms));
        System.Threading.Interlocked.Add(ref _readSituation, (long)((t2 - t1) * ms));
        System.Threading.Interlocked.Add(ref _readPlay, (long)((t3 - t2) * ms));

        // All RETURNED rather than recorded, for the reason given above this method.
        // The title as every product shows it, with its names in the other stores (GameChoice.Title).
        return (situation, report.MyPosition is not null, report.SiteAccount, play, report.ConfirmedGame?.Title,
                report.SyncedWithAnother);
    }

    /// <summary>
    /// Opens the defaults, and re-reads the list when they change.
    ///
    /// The language lives in two places on purpose — the header, for a quick switch while
    /// looking at the list, and the settings, because a screen called "defaults for every game"
    /// that does not hold the language would send the reader looking for it. They stay in step
    /// because the settings are a modal dialog: nothing can drift while it is open.
    /// </summary>
    /// <summary>
    /// What the last AI server search found, for as long as this window lives.
    ///
    /// Held here rather than in the settings dialog because the dialog is built anew every time it
    /// is opened, which is exactly the thing that was making it re-probe six ports on each visit.
    /// </summary>
    private readonly AiServerMemory _aiServers = new();

    private async Task OpenSettingsAsync()
    {
        var window = new SettingsWindow(_platform, _settings, _aiServers);
        await window.ShowDialog(this);

        if (!window.Saved) return;

        SyncLanguageBox();
        await RepublishAsync();
    }

    /// <summary>
    /// Opens Smart defaults: what the Manager asks an AI outside the game. Global, beside Mod defaults, and not the same question.
    /// Nothing is redrawn afterwards: no card on the main window shows these settings yet.
    /// </summary>
    private async Task OpenSmartDefaultsAsync()
    {
        var window = new SmartDefaultsWindow(_platform, _settings, _aiServers);
        await window.ShowDialog(this);
    }

    /// <summary>
    /// Opens the model test — the only way to start it.
    ///
    /// Nothing is read back afterwards: the window sets nothing, so there is nothing to redraw.
    /// It shares the search for a local AI server with Mod defaults (<see cref="_aiServers"/>), for
    /// the same reason: servers do not come and go while a dialog is closed.
    /// </summary>
    private async Task OpenModelTestAsync()
    {
        var window = new ModelTestWindow(_platform, _settings, _aiServers);
        await window.ShowDialog(this);
    }

    /// <summary>
    /// Redraws the right-hand side, whichever of its two faces is showing.
    ///
    /// ⚠ It used to redraw the game's card and nothing else, so with no game selected — the state
    /// somebody is in when they open the settings from the overview — nothing was redrawn at all.
    /// The notice saying nothing had been decided about the games stayed up after deciding it.
    ///
    /// Worth noticing that this only became visible once applying stopped closing the window: the
    /// two changes are a day apart and the second one exposed the first.
    /// </summary>
    private async Task ShowWhateverIsOnTheRightAsync()
    {
        if (_selected is null) { ShowOverview(); return; }

        await ShowSelectedAsync();
    }

    /// <summary>
    /// Asks the community site again after a failure.
    ///
    /// Cheap by construction: a failed lookup is never cached as "no translations", so the entry
    /// is still stale and a plain sweep retries it. Nothing about the games, the choices or the
    /// scan is redone — which is the whole point. Someone who has just allowed us through their
    /// firewall should be one click from carrying on, not from starting over.
    /// </summary>
    private async Task RetryOnlineAsync()
    {
        Status("Checking UGT Website again...");
        StartOnlineSweep();
        await ShowSelectedAsync();
    }

    /// <summary>
    /// What the community has published for this game: how many, and in which languages.
    ///
    /// 🔴 **Written once for both tabs, because it was written twice and differently.** Home said
    /// "3 translations are published for this game" and listed the languages; Set up said "From the
    /// community: 2 in French, 1 in German" — one fact, two vocabularies, and on Set up it sat
    /// THREE blocks below the button that opens them. A button whose subject is announced further
    /// down the page is a button nobody can read.
    ///
    /// ⚠ **With the flags**, like every other language in this product — the community list, the
    /// pair on the card, the picker. A row of bare names was the one place they were missing.
    /// </summary>
    /// <param name="target">The language this person reads, so theirs comes first.</param>
    private IEnumerable<Control> CommunityPublished(GameReport report, string target)
    {
        var published = report.OnlineTranslations;
        if (published.Count == 0) yield break;

        // 🔴 **How many OTHERS, when one of them is the one this game runs.** The plain total
        // answers a question nobody is asking: somebody reading this block has just read what their
        // own file is, and wants to know whether there is anything else. "3 translations are
        // published" over a game running one of the three leaves them to work out that there are
        // two alternatives.
        //
        // ⚠ The total does not disappear — it is on the button below, which opens all of them,
        // theirs included. Saying "2 other" and opening 3 is deliberate and readable; hiding the
        // third would not be.
        var others = report.MatchingOnline is null ? published.Count : published.Count - 1;

        yield return new TextBlock
        {
            Text = report.MatchingOnline is null
                ? published.Count == 1
                    ? "One translation is published for this game."
                    : $"{published.Count} translations are published for this game."
                : others switch
                {
                    // Only theirs. "0 other translations" is a sentence about nothing; what a reader
                    // needs to know is that there is nowhere else to look.
                    0 => "This game's translation is the only one published.",
                    1 => "One other translation is published for this game.",
                    _ => $"{others} other translations are published for this game.",
                },
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush("TextPrimary"),
        };

        // The languages themselves, yours first when there is one. A list somebody can read and
        // judge, rather than a verdict about a language we may have resolved wrongly.
        var byLanguage = published
            .GroupBy(t => t.TargetLanguage ?? "unknown")
            .OrderByDescending(g => Languages.Matches(g.Key, target))
            .ThenByDescending(g => g.Count())
            .ToList();

        var chips = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            ItemSpacing = 10,
            LineSpacing = 4,
            Margin = new Avalonia.Thickness(0, 2, 0, 0),
        };

        foreach (var group in byLanguage)
        {
            var label = group.Count() == 1 ? group.Key : $"{group.Key} ({group.Count()})";

            // ⚠ **"installed", the word the list of translations already puts on that very card** —
            // not "same", which would be a second name for one thing. It says which of these
            // languages the reader is already playing in, so the row stops being a list of
            // possibilities among which theirs is hidden.
            if (report.MatchingOnline is { } here
                && group.Any(t => t.Id == here.Id))
            {
                label += "  ·  installed";
            }

            var chip = LanguageMark.Named(group.Key, label);

            // ⚠ Only the reader's own language is coloured, and only when something IS in it: the
            // colour answers "can I play", which is one question about one language. Colouring the
            // whole row — what the plain text used to do — said it about all of them at once.
            if (Languages.Matches(group.Key, target)
                && chip is StackPanel row
                && row.Children.LastOrDefault() is TextBlock name)
            {
                name.Foreground = Brush("StatusSuccess");
                name.FontWeight = FontWeight.SemiBold;
            }

            chips.Children.Add(chip);
        }

        yield return chips;

        if (!published.Any(t => Languages.Matches(t.TargetLanguage, target)))
        {
            yield return Ui.Note(
                $"None is in {Languages.NameOf(target)}, your language in Mod defaults. You can "
                + "still take one: the game can be switched to its language.");
        }
    }

    /// <summary>
    /// Opens the list of community translations for a game.
    ///
    /// The loader is resolved here because only this window holds the catalog, and because the
    /// folder a translation lives in is a catalog entry of its own — a detected loader knows where
    /// its plugins go, not where the mod keeps its file. Writing to the wrong one would put a
    /// translation somewhere the mod never looks, and it would read as "the download did nothing".
    /// </summary>
    /// <param name="openWith">
    /// The language to open the list on, when a button named one. Null lets the window fall back
    /// to the language this game runs — see TranslationsWindow._openWith.
    /// </param>
    private async Task OpenTranslationsAsync(GameReport report, bool anyLanguage = false,
                                             string? openWith = null)
    {
        var loaderId = report.InstalledLoader?.Id ?? report.RecommendedLoader?.Id;
        var descriptor = _catalog.Loaders.FirstOrDefault(l => l.Id == loaderId);

        if (descriptor is null)
        {
            Status("No mod loader is set up for this game yet, so a translation cannot be installed.");
            return;
        }

        var window = new TranslationsWindow(report, descriptor, _settings, _lineages,
                                            ChosenTranslation(report.Game.Path), anyLanguage, openWith);
        await window.ShowDialog(this);

        // Only when a choice was actually made: re-reading the game on every close would rescan for
        // nothing each time somebody just looked.
        if (!window.Changed) return;

        // ⚠ Held, not saved. The window used to write it to disk itself, which is how a choice
        // outlived the session that made it — see _pendingTranslation.
        if (window.ChosenTranslation is { } picked) _pendingTranslation[report.Game.Path] = picked;
        else _pendingTranslation.Remove(report.Game.Path);   // the choice was dropped in the window

        await RepublishAsync();
    }

    /// <summary>
    /// Whether we are signed in, said on the screen people actually look at.
    ///
    /// Until now this only appeared inside a settings window, so the answer to "am I signed in"
    /// required opening a dialog to find out — and someone who had signed in three days earlier
    /// had no way of knowing it still held.
    ///
    /// Signed out it opens the settings, which is where signing in happens. Signed in it opens the
    /// account on the site, because everything one does with an account — revoking a token,
    /// renaming, looking at one's translations — lives there and not here.
    /// </summary>
    private void ShowAccount()
    {
        var settings = _settings.Current;

        if (!settings.SignedIn)
        {
            var signIn = new Button { Content = "Sign in", FontSize = 12 };
            signIn.Click += async (_, _) => await OpenToolSettingsAsync();
            ToolTip.SetTip(signIn, "Optional. Downloading translations works without an account.");
            AccountSlot.Content = signIn;
            return;
        }

        var name = settings.ApiUser ?? "your account";

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
        };

        row.Children.Add(Avatar(name));
        row.Children.Add(new TextBlock
        {
            Text = name,
            FontSize = 12,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Foreground = Brush("TextSecondary"),
        });

        var button = new Button
        {
            Content = row,
            Padding = new Avalonia.Thickness(6, 2),
            Background = Avalonia.Media.Brushes.Transparent,
            BorderThickness = new Avalonia.Thickness(0),
            Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
        };

        ToolTip.SetTip(button, "Open your account on UGT Website");
        button.Click += (_, _) => OpenUrl($"{BuildInfo.WebsiteBaseUrl}/profile");

        AccountSlot.Content = button;
    }

    /// <summary>
    /// An initial in a coloured disc.
    ///
    /// Deliberately NOT the website's avatar: those are drawn by DiceBear in the browser from a
    /// seed, and reproducing that here would be a lot of work for a 26-pixel dot — and the seed is
    /// not even in the API. An initial claims nothing it cannot deliver.
    ///
    /// The colour comes from the name, so it is the same disc every time rather than a shade that
    /// moves between launches for no reason anybody could explain.
    /// </summary>
    private static Control Avatar(string name)
    {
        var initial = name.Trim().Length > 0 ? char.ToUpperInvariant(name.Trim()[0]).ToString() : "?";

        // A stable hash of our own: string.GetHashCode is randomised per process in .NET, so it
        // would give a different colour on every launch.
        var hash = name.Aggregate(17, (current, c) => current * 31 + c);
        // Six shades of the product's own palette rather than six hexadecimals of nobody's: these
        // were Tailwind v3 values, which the site has not used since it moved to v4.
        var hues = new[]
        {
            Common.Theme.Accent, Common.Theme.QualityValidated, Common.Theme.QualityHuman,
            Common.Theme.QualityAi, Common.Theme.AccentEdge, Common.Theme.TagModUi,
        };
        var hue = hues[Math.Abs(hash) % hues.Length];

        return new Border
        {
            Width = 26,
            Height = 26,
            CornerRadius = new Avalonia.CornerRadius(13),
            Background = new Avalonia.Media.SolidColorBrush(
                Avalonia.Media.Color.FromRgb(hue.R, hue.G, hue.B)),
            Child = new TextBlock
            {
                Text = initial,
                FontSize = 13,
                FontWeight = FontWeight.SemiBold,
                Foreground = Avalonia.Media.Brushes.White,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            },
        };
    }

    private static void OpenUrl(string url) => Shell.OpenUrl(url);

    /// <summary>
    /// This tool's own settings — account and network.
    ///
    /// A second window rather than a section of the first: what goes into a game and what this
    /// program does are two subjects, and someone changing a value has to know which one they are
    /// touching without reading a heading.
    /// </summary>
    private void OpenToolSettings(SelfUpdateCheck? found) =>
        _ = OpenToolSettingsAsync(found);

    private async Task OpenToolSettingsAsync(SelfUpdateCheck? found = null)
    {
        // 🔴 **The LATEST answer, not the one this door was opened with.**
        //
        // `found` is whatever the caller had: the startup result for the toolbar notice, and
        // nothing at all for the Settings button beside it. Both go stale the moment somebody
        // presses "Check now" inside — so closing that window and opening it again showed either
        // an empty Updates card or the answer from launch, and the person had to ask a third time
        // to be told what they had just been told twice.
        //
        // Same defect as the notice below, one door further in, and the same cure: keep the state,
        // render from it.
        var window = new ToolSettingsWindow(_platform, _settings, found ?? _lastToolCheck, _catalog);
        await window.ShowDialog(this);

        // 🔴 **The update notice is RECONCILED from the last answer, not left where startup put it.**
        //
        // It is written once by LookForToolUpdateAsync, from a check that may have failed — and a
        // failure there is common by design: a firewall, an antivirus or a company proxy produces
        // exactly it. Someone who then opens this window, presses "Check now" and is told the tool
        // is up to date used to go back to a main window still saying "Couldn't check for updates",
        // for the rest of the session, with nothing left on screen that could correct it.
        //
        // ⚠ The answer is carried out of that window rather than fetched again: asking GitHub a
        // second time would spend a request to learn what we already know — and would fail on its
        // own for the very people this repairs.
        if (window.LastCheck is { } rechecked) ShowUpdateNotice(rechecked);


        // Redrawn whatever was saved: signing in and out both happen in that window, and the
        // header would otherwise keep claiming the opposite until the next launch.
        ShowAccount();

        // Same reason, for the switch that window carries: leaving the status bar on its previous
        // answer would have it contradict the box somebody has just ticked.
        RefreshOnlineIndicator();

        // The roles belong to whoever was signed in. Keeping them after a sign-out would leave a
        // card claiming "you are the Main here" to nobody in particular, and after a switch of
        // account it would claim it for the wrong person.
        _lineages.Forget();
        await _lineages.EnsureAsync(ApiTokenForLookups);

        // "My translations" appears on signing in and goes away on signing out, so the bar has to
        // be rebuilt — and the list with it, since what belongs to whom has just changed.
        if (_lens == Lens.Mine && !_settings.Current.SignedIn) _lens = Lens.All;

        BuildFilterBar();

        // ⚠ The strip above the summary answers questions about this program — where it lives,
        // which channel it follows — and every one of them can have changed in that window. Redrawn
        // even when nothing was saved: installing or removing the tool happens immediately, with no
        // Apply of its own. RepublishAsync covers it, since it refreshes whatever is on the right.
        await RepublishAsync();

        if (!window.Saved) return;

        // Signing in or changing the proxy both change what the community lookup can answer, so
        // what is on screen has to be asked again rather than left as it was.
        await RetryOnlineAsync();
    }

    /// <summary>
    /// Puts the header picker back in step with what was just saved.
    ///
    /// 🔴 **It did nothing at all, and nothing said so.** It walked the entries as ComboBoxItems
    /// while the list has always held LanguageChoice, so the match never fired: changing the
    /// language in the settings window left the header still showing the previous one, until
    /// something else happened to rebuild it.
    ///
    /// ⚠ Reselect, through the shared helper: putting a picker back where the settings just put it
    /// is not somebody choosing, and raising a choice here would save the answer a second time —
    /// and, through the handler below, redraw the whole window for it.
    /// </summary>
    private void SyncLanguageBox() =>
        ModSettingControls.Select(LanguageBox, _settings.Current.TargetLanguage);

    // ---------------------------------------------------------------- language and filters

    private void BuildLanguageBox()
    {
        // "auto" first: following the system is a legitimate answer, and it is the mod's default.
        //
        // ⚠ The LANGUAGE leads and the reason follows — "French (system language)", not "System
        // language (French)". Every other line in this list is a language name, so putting the
        // machinery first made the one entry that matters most read as a setting rather than as an
        // answer; and it is the entry most likely to be selected, so it is the one the closed box
        // shows, where the language was pushed past the edge and cut off entirely.
        // ⚠ Each entry gets its own control, never a shared one: a control belongs to one place in
        // the tree, and the closed box renders the selected entry a second time. Handing it the
        // same instance empties whichever of the two claimed it first.
        var detected = Languages.FromLocale(_platform.SystemLanguage());
        var autoName = detected is not null ? Languages.NameOf(detected) : null;
        var autoLabel = autoName is not null ? $"{autoName} (system language)" : "System language";

        // ⚠ Filled through LanguageMark like every other language list in this product — the same
        // order, the same template, the same "follow the system" entry first. It used to build its
        // own, three lines from the shared one, which is how a list ends up differing from itself.
        LanguageMark.Fill(LanguageBox, Languages.All(),
                          new LanguageChoice("auto", autoName, autoLabel));

        ModSettingControls.Select(LanguageBox, _settings.Current.TargetLanguage);

        LanguageBox.SelectionChanged += (_, _) =>
        {
            if (LanguageBox.SelectedItem is not LanguageChoice { Code: var code }) return;
            if (code == _settings.Current.TargetLanguage) return;

            var updated = _settings.Current;
            updated.TargetLanguage = code;
            updated.Reviewed = true;
            _settings.Save(updated);

            // 🔴 **The list AND whatever is open on the right.** The language is the context for
            // every row and for every line of the card — which translation is "in your language",
            // which target would be written, what the differences with Mod defaults are. Refreshing
            // the list alone left the card showing an answer computed against the language before
            // last: a game whose card read "Breton -> English" while the picker said French.
            //
            // Same call as OpenSettingsAsync, and for the same reason: this changes the same
            // setting that window changes, so it cannot redraw less than that window does.
            _ = RepublishAsync();
        };
    }

    /// <summary>
    /// A filter's name as its button reads — one spelling, because the subtitle names the filter in
    /// force and has to use the word the person can see on the bar.
    /// </summary>
    private static string LensLabel(Lens lens) => lens switch
    {
        Lens.ReadyToPlay => "Ready to play",
        Lens.TranslationAvailable => "Translation available",
        Lens.NoTranslationYet => "No translation yet",
        Lens.Ready => "Set up",
        Lens.Mine => "Mine",
        _ => "All",
    };

    /// <summary>
    /// The line under the title: how many games were found — and, whenever a filter or a search is
    /// narrowing the list, how many of them are shown and why.
    ///
    /// 🔴 **Why the second half exists** (2026-09-25). A filter left on survives a rescan, as it
    /// should — it is somebody's choice. But nothing on screen said the list was partial, so games
    /// installed since were found and then hidden, and the rescan read as broken until a restart put
    /// the filter back on All. The count comes from the rows actually drawn, never from a second
    /// reading of the filter.
    /// </summary>
    private void UpdateSubtitle()
    {
        // Before the first scan the line says "Scanning..." (the markup's), and a keystroke in the
        // search box must not replace it with "0 Unity games found".
        if (!_scannedOnce) return;

        var search = SearchBox.Text?.Trim() ?? "";
        var narrowing = new List<string>();
        if (_lens != Lens.All) narrowing.Add($"filter: {LensLabel(_lens)}");
        if (search.Length > 0) narrowing.Add($"search: \"{search}\"");

        // ⚠ The partial count LEADS when there is one: the line is cut with an ellipsis in a narrow
        // column, and "12 of 60" at its end would be the part cut off.
        if (narrowing.Count > 0)
        {
            SubtitleText.Text = $"Showing {_rows.Count} of {_games.Count} Unity games ({string.Join(", ", narrowing)})";
            return;
        }

        var blocked = _games.Count(g => !g.IsModdable);
        SubtitleText.Text = blocked == 0
            ? $"{_games.Count} Unity games found"
            : $"{_games.Count} Unity games found, {blocked} that cannot be modded";
    }

    /// <summary>Whether a scan has filled the list yet — see UpdateSubtitle.</summary>
    private bool _scannedOnce;

    private void BuildFilterBar()
    {
        FilterBar.Children.Clear();

        // Short on the tag, whole in the tooltip. Six tags at their full wording wrapped onto three
        // lines in a 370px column, which costs a row of the game list to say what a hover already
        // says — and the sentences were there for readers who did not need them by their second
        // visit.
        // 🔴 **What I have, then what I can get** (user's order, 2026-09-25): playing, my installs,
        // my translations — then a translation to install, then none yet. "Running" and "Not
        // moddable" are gone: a running game is marked on its own row (RunningMark and its tint),
        // and the games no loader can run in are in All with their reason, counted by the subtitle.
        var filters = new List<(string Label, string Meaning, Lens Value)>
        {
            (LensLabel(Lens.All), "Every game found, whatever its state.", Lens.All),
            (LensLabel(Lens.ReadyToPlay), "Games that play in your language: a translation is in them, or they translate as you play.", Lens.ReadyToPlay),
            (LensLabel(Lens.Ready), "Games with UGT Mod installed.", Lens.Ready),
        };

        // Only offered when there is an account to answer it. A filter that can only ever return
        // nothing is worse than an absent one: it reads as "you have none" rather than "we cannot
        // know". The bar is rebuilt when the account changes, so it appears on signing in.
        if (_settings.Current.SignedIn)
        {
            filters.Add((LensLabel(Lens.Mine), "Games with a translation you publish (Main) or contribute to "
                                               + "(branch).", Lens.Mine));
        }

        filters.Add((LensLabel(Lens.TranslationAvailable), "Games with a community translation in your language to install.",
                     Lens.TranslationAvailable));
        filters.Add((LensLabel(Lens.NoTranslationYet), "Games with no translation in your language, here or on the website.",
                     Lens.NoTranslationYet));

        foreach (var (label, meaning, value) in filters)
        {
            var button = new Button
            {
                Content = label,
                Tag = value,
                Classes = { "filter" },
                Margin = new Avalonia.Thickness(0, 0, 6, 6),

                // Filling its cell, so the three columns line up and a tag's width says nothing
                // about its importance. Centred inside, since a stretched button with left-aligned
                // text drifts away from the column it belongs to.
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
                HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                Padding = new Avalonia.Thickness(6, 4),
            };

            ToolTip.SetTip(button, meaning);
            button.Click += (_, _) =>
            {
                _lens = value;
                foreach (var other in FilterBar.Children.OfType<Button>())
                    other.Classes.Set("selected", ReferenceEquals(other, button));

                RefreshList();

                // ⚠ **Here and not inside RefreshList.** The same method rebuilds the list on every
                // keystroke in the search box and on every answer the site brings back; playing
                // this there would strobe while somebody types and twitch on its own for the first
                // few seconds. A lens is a change SOMEBODY ASKED FOR, which is the whole condition
                // for moving at all — see Motion.
                Motion.Arrive(GameList);
            };
            FilterBar.Children.Add(button);
        }

        foreach (var button in FilterBar.Children.OfType<Button>())
            button.Classes.Set("selected", (Lens?)button.Tag == _lens);
    }

    /// <summary>
    /// The folders this tool was told to look in — added, listed and removed in one window.
    ///
    /// ⚠ Both halves used to be here: a toolbar button that opened a folder picker, and a second
    /// one that opened a list which could only take things away. Adding and managing are the same
    /// subject, so they are one window now, and this method does nothing but open it and act on
    /// what came back.
    ///
    /// The rescan happens once, here, and only when something actually changed — a folder added or
    /// removed changes which games exist, and nothing short of reading the drives again can say
    /// what the list should now contain.
    /// </summary>
    private async Task OpenFoldersAsync()
    {
        var window = new FoldersWindow(_inventory.Folders, _games);
        await window.ShowDialog(this);

        if (!window.Changed) return;

        await ScanAsync();

        // Somebody who pointed us at a folder was pointing at a game. Landing on it is the answer
        // to that; leaving them to find it in a list of eighty is not.
        if (window.FirstGameFound is { } path) SelectByPath(path);
    }

    private void RefreshList()
    {
        using var stall = UiStalls.Doing("RefreshList");
        var filter = SearchBox.Text ?? "";
        var previous = _selected?.Path;

        _rows.Clear();

        var items = _games
            // Found under either name: the one confirmed, which the row shows, and the detected one.
            .Where(g => filter.Length == 0 || g.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                        || ShownName(g).Contains(filter, StringComparison.OrdinalIgnoreCase))
            .Where(MatchesFilter)
            .Select(game =>
            {
                var facts = FactsFor(game);
                var item = BuildListItem(game, facts);
                _rows[game.Path] = (facts, item);
                return item;
            })
            .ToList();

        // 🔴 **The guard goes up BEFORE the assignment, not after it.** Replacing ItemsSource drops
        // the selection, which raises SelectionChanged on its own — unguarded, and one line too
        // early to be caught. The handler then did what a real click does: back to the This game
        // tab, folds shut. So refreshing the list threw somebody out of the Set up tab they were
        // reading, and they had to click back in and scroll down again to see the very change they
        // had just asked for.
        //
        // ⚠ It looked guarded, and the comment below says why it has to be — the guard was simply
        // covering the restore and not the loss that precedes it. Both are bookkeeping; neither is
        // a choice the player made.
        _restoringSelection = true;

        GameList.ItemsSource = items;

        // Restoring the selection is bookkeeping, not a choice the player made. Left unguarded it
        // raised SelectionChanged, which rebuilt the whole card on the right — fifty-three times
        // during the opening sweep, which is what made it flash.
        if (previous is not null) SelectByPath(previous);

        _restoringSelection = false;

        // Every search keystroke and every filter change comes through here, and each changes how
        // many rows are shown.
        UpdateSubtitle();
    }

    /// <summary>
    /// Watches for games opening and closing, while this window is open and no longer.
    ///
    /// ⚠ A clock, which this project avoids on principle — and here there is nothing else. Windows
    /// will tell you when a process YOU HOLD ends, but there is no cheap way to be told that some
    /// process started, and "some process" is the half that matters: someone launches a game and
    /// the buttons must go grey without them wondering why they failed.
    ///
    /// So it is a clock made cheap enough to be uninteresting. Measured on a real machine: 20 ms
    /// for 764 processes and 38 games, because the sweep needs no handle to read a name and only
    /// opens one for a process whose name could be a game (see RunningGames). Four seconds between
    /// looks is slower than a person can notice and far below anything a machine would feel.
    ///
    /// Off the interface thread, because 20 ms is small and not zero, and a list that stutters
    /// every four seconds would be a worse bargain than the badge is worth.
    /// </summary>
    private void WatchForRunningGames()
    {
        _runningClock?.Stop();

        _runningClock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _runningClock.Tick += async (_, _) => await OnClockTickAsync();
        _runningClock.Start();

        // Coming back to the window is the one moment the answer is certainly stale — somebody was
        // away, and away is where games get started and stopped. Asked once here rather than
        // waited for, so what they see on returning is already right.
        Activated -= OnActivated;
        Activated += OnActivated;
    }

    private async void OnActivated(object? sender, EventArgs e)
    {
        await LookForRunningGamesAsync();

        // Coming back is also the moment a network answer is most likely to have aged out, since
        // being away is what takes hours. Checking costs a dictionary lookup and asks nobody
        // anything unless something really has expired.
        await RefreshStaleLookupsAsync();
    }

    /// <summary>
    /// One beat, three questions, each asked as often as it is worth asking.
    ///
    /// Which games are open: every beat, because a name comparison over the process list is nearly
    /// free. Whether a played game's file has moved: every third, because it cannot usefully change
    /// faster than the mod saves it. Whether what came off the network has aged out: every
    /// seventy-fifth, because it can only happen once every six hours.
    /// </summary>
    private async Task OnClockTickAsync()
    {
        _clockTicks++;

        await LookForRunningGamesAsync();

        // ⚠ Before the early return below, which is only about games being played. Put after it,
        // this would never run on a machine where nobody is playing — which is most of them.
        if (_clockTicks % TicksBetweenStaleChecks == 0) await RefreshStaleLookupsAsync();

        if (_clockTicks % TicksBetweenFileChecks != 0) return;
        if (WindowState == WindowState.Minimized) return;

        await FollowGamesBeingPlayedAsync();
    }

    /// <summary>Stops two stale checks overlapping — the warm-up takes seconds, the clock beats.</summary>
    private bool _refreshingLookups;

    /// <summary>
    /// Asks the publishers again once what we hold about them has aged past its freshness.
    ///
    /// 🔴 **Written because expiry had been added with nobody to act on it.** The resolver forgets
    /// an answer after six hours — right for a window left open for days — but the only thing that
    /// ever warmed it ran after a scan. So on a long-open window the answers aged out, the rows
    /// went on showing what they had been drawn with, and the first act that redrew a row (clicking
    /// its game) replaced "loader update available" with silence, drawn from the catalogue's pinned
    /// version. The tool un-said something true and gave no way to get it back.
    ///
    /// ⚠ **Only when something has actually expired.** WarmLoaderBuildsAsync ends with
    /// RepublishAsync, which rebuilds the open card — doing that every five minutes for nothing
    /// would throw away a dropdown somebody had open, which is the fault the running-games clock is
    /// already careful about.
    ///
    /// ⚠ Nothing here is for the plugin release: PluginReleases holds its answer for the life of
    /// the process on purpose, so it has nothing to expire and cannot un-say anything.
    /// </summary>
    private async Task RefreshStaleLookupsAsync()
    {
        if (_refreshingLookups) return;
        if (!_settings.Current.OnlineMode || !_settings.Current.CheckContentUpdates) return;
        if (!LoaderBuildResolver.AnythingStale(_catalog, _settings.Current.BepInEx6Channel)) return;

        _refreshingLookups = true;
        try
        {
            await WarmLoaderBuildsAsync();
        }
        finally
        {
            _refreshingLookups = false;
        }
    }

    private async Task LookForRunningGamesAsync(bool launchChanged = false)
    {
        if (_games.Count == 0) return;

        // ⚠ Minimised, not unfocused — and the difference was got wrong first. Focus seemed like
        // the right cursor and is not: a window loses it the moment somebody types anywhere else,
        // while still being read. On two screens, or side by side, the badge would have sat there
        // stale on a window in plain view.
        //
        // Minimised is the state where there is genuinely nothing to read, and it is the state a
        // full-screen game puts this window into. The rest of the time it costs a third of a per
        // cent of one core, measured — which is not a price worth being wrong for.
        if (WindowState == WindowState.Minimized) return;

        var games = _games.ToList();
        var sweep = await Task.Run(() => RunningGames.Sweep(games));

        // Launches that have ended — the game appeared, its direct process closed first, or the
        // store's silence outlasted LaunchWatch.Patience — then the ones still starting count as
        // running.
        var settled = _launches.Settle(sweep.IsRunning, DateTime.UtcNow);
        foreach (var end in settled)
        {
            var name = _games.FirstOrDefault(g => string.Equals(g.Path, end.GamePath, StringComparison.OrdinalIgnoreCase))?.Name
                       ?? Path.GetFileName(end.GamePath);
            if (end.How == LaunchEnd.Appeared) Status("Ready.");
            else if (end.How == LaunchEnd.ClosedFirst) Status($"{name} closed before it started.");
            else if (end.How == LaunchEnd.GaveUp) Status($"{name} did not start. UGT Manager stopped waiting.");
        }
        launchChanged |= settled.Count > 0;
        sweep = sweep.With(_launches.Paths);

        if (!sweep.Differs(_running) && !launchChanged) return;

        var was = _running;
        _running = sweep;

        // ⚠ A sweep changes what we KNOW about a game, never whether it belongs in the list — there
        // is no "Running" filter any more — so rows are updated in place rather than rebuilt.
        //
        // ⚠ The shared comparison, not a hand-written one. This loop used to ask only whether this
        // game had started or stopped — the right question, asked in a second place — and it wrote
        // the new content back WITHOUT the facts that went with it, leaving each row and the record
        // of what it was saying out of step. RefreshRowContents answers the same question against
        // everything a row draws from, and keeps the two together (the running tint included).
        RefreshRowContents();

        // The card carries buttons whose enabled state is exactly this question, so it is redrawn
        // when the game it is about has started or stopped — and left alone otherwise, since
        // rebuilding it would throw away a loader picked in a dropdown.
        // ⚠ Also when a launch ended: "starting" and "running" both count as running, so the
        // difference alone would leave the card saying "starting" with Stop waiting after the game
        // had appeared.
        if (_selected is not null && (sweep.IsRunning(_selected) != was.IsRunning(_selected) || launchChanged))
            await ShowSelectedAsync();
        // 🔴 The Smart page answers to EVERY game that runs, not only the one it shows (a pass does not start while any game plays: it takes the machine's memory and its graphics card). Its
        // Start is greyed with the name of the game that runs: when that game closes the page is drawn again, in place, or Start stays greyed for a reason that is gone.
        else if (_shownReport is { } smartShown && _gameTab == GameTab.Smart)
            RedrawSmart(smartShown);

        // A window open over the card greys its own write verbs the same way (see BackupsWindow).
        if (_openBackups is { } open) open.Window.SetRunning(sweep.IsRunning(open.Game));

        // A game that has just been closed gets one last look, whatever its file's date says: the
        // mod writes on the way out, and this is the moment somebody turns back to this window
        // expecting to see what their session produced. Then it is left alone — see the two
        // paragraphs on FollowGamesBeingPlayedAsync for why "left alone" is the whole design.
        foreach (var game in _games)
        {
            if (!was.IsRunning(game) || sweep.IsRunning(game)) continue;

            await RereadAsync(game);

            // Off the watch list: at rest, nothing writes to that file, so there is nothing to
            // notice. Forgetting the date as well means the next session starts by recording where
            // the file stands rather than by reacting to a change that happened while nobody
            // was watching.
            _watchedStamps.Remove(game.Path);
        }
    }

    /// <summary>
    /// Keeps up with a game while it is being played, and stops the moment it is not.
    ///
    /// Three states, and the point of the design is that only one of them costs anything:
    ///
    /// · **being played** — the mod is writing to the translation file as lines are captured, so
    ///   what this window says about that game is going stale while somebody watches it;
    /// · **just closed** — one last read, dealt with by the caller, because the mod saves on the
    ///   way out and that is the moment somebody comes back to look;
    /// · **at rest** — nothing at all. Nothing is writing to those files, so re-reading them would
    ///   be work whose answer is known in advance.
    ///
    /// ⚠ What makes ten seconds free is that the question asked is NOT "what does the file say" but
    /// "has the file changed". Measured on a real translation of 1679 KB: reading the modification
    /// date costs 0.13 ms, reading and parsing the file costs 19.3 ms — a hundred and fifty times
    /// more. So the date is what gets polled, and the file is opened only when the date has moved,
    /// which the mod does at most once every thirty seconds (its own save is debounced).
    ///
    /// 🔸 On the worry about wearing disks out: these are reads, and it is writes that wear flash.
    /// The operating system also holds a file this size in its cache, so repeated reads mostly never
    /// reach the disk at all. The date-first design makes the question moot either way, which is
    /// better than having to be right about it.
    /// </summary>
    private async Task FollowGamesBeingPlayedAsync()
    {
        if (_running.Paths.Count == 0) return;

        foreach (var game in _games.Where(_running.IsRunning).ToList())
        {
            var stamp = await Task.Run(() => TranslationFileStamp(game));

            if (_watchedStamps.TryGetValue(game.Path, out var seen) && seen == stamp) continue;

            _watchedStamps[game.Path] = stamp;

            // The first sighting only records where the file stood; there is nothing new to show.
            if (seen == default) continue;

            await RereadAsync(game);
        }
    }

    /// <summary>
    /// Re-reads one game and puts what changed on screen — its row, and its card when it is the
    /// one open.
    ///
    /// The disk work happens off the interface thread: nineteen milliseconds is not much and it is
    /// not nothing, and a list that hitches while somebody plays would be a poor trade for a line
    /// count that could have waited a moment.
    /// </summary>
    /// <param name="redraw">
    /// Rebuild the card even when the GAME says the same thing as before.
    ///
    /// 🔴 **Because two different things can change.** This method answers "did the game change?"
    /// and skips the redraw when it did not — right for a file saved with nothing new in it. But a
    /// browser session ending changes nothing about the game and everything about this WINDOW: the
    /// button that said "Stop browser session" has no session to stop. The card then kept the old
    /// label until somebody selected another game and came back, which is exactly what was
    /// reported.
    /// </param>
    private async Task RereadAsync(GameInstall game, bool redraw = false)
    {
        // ⚠ Held before the re-read, because the guard below has to compare them and the lines that
        // follow overwrite what they are read from.
        var before = FactsFor(game);
        var mineBefore = _mine.Contains(game.Path);

        // 🔴 The moment "Set it up in the game" is most often completed: the game has just closed
        // on a Setup that was answered in it. Settled before the re-read, so the row and the card
        // are drawn from the new way — and a card whose tab shows the way is redrawn even when the
        // row says nothing new.
        if (SettleSetupWay(game)) redraw = true;

        var (now, mine, account, play, confirmed, syncedWith) = await Task.Run(() => ReadSituation(game));
        AskAgainIfSynced(game, syncedWith);

        _situations[game.Path] = now;
        _playStates[game.Path] = play;
        if (mine) _mine.Add(game.Path); else _mine.Remove(game.Path);

        // Signing in happens INSIDE the game, so this is one of the few things that can change
        // while somebody plays — which is exactly when this re-read runs.
        if (account.User is not null) _accounts[game.Path] = account;
        else _accounts.Remove(game.Path);
        if (confirmed is not null) _confirmedNames[game.Path] = confirmed;
        else _confirmedNames.Remove(game.Path);
        _watchedStamps[game.Path] = TranslationFileStamp(game);

        var facts = FactsFor(game);

        // Nothing said differently means nothing to redraw. A game can save its file without any of
        // it reaching this window — a setting changed in the mod, say.
        //
        // ⚠ Unless the caller knows something the game does not say. See the parameter.
        //
        // 🔴 **The shared comparison, so this cannot fall behind what a row draws from again.** This
        // guard used to list the fields it cared about by hand — headline, detail, pending, account,
        // lineage — which is a list that has to be kept in step with a drawing method four hundred
        // lines away. It had already been wrong once: the account was read three lines up, written
        // into the dictionary the row draws from, and left out of the comparison, so signing out
        // inside a game changed everything this window knew and redrew none of it.
        //
        // ⚠ The lineage stays a separate term, and it is not an oversight: it decides MEMBERSHIP of
        // the "Mine" filter, not what the row says — so it belongs beside this question rather than
        // inside RowFacts.
        if (!redraw && facts == before && mineBefore == mine) return;

        if (_rows.TryGetValue(game.Path, out var row) && row.Item.Tag is GameInstall shown)
        {
            row.Item.Content = BuildRowContent(shown, facts);
            MarkRunning(row.Item, facts);
            _rows[game.Path] = (facts, row.Item);
        }

        if (_selected is not null && _selected.Path == game.Path) await ShowSelectedAsync();
    }

    /// <summary>The (game, synced hash) pairs already asked about — each is asked once.</summary>
    private readonly HashSet<string> _askedAfterSync = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// A game's file says it synced with a published version this window does not hold: the
    /// account's lineages and that game's published entry are read again, and the screen with them.
    ///
    /// 🔴 **Why** (user, 2026-10-22): the lineages are read once for the life of the window, so an
    /// upload made from the game while it was open left the card comparing the file with the version
    /// before it — and, the file having moved too, saying "Conflict" over a plain "Unpublished
    /// changes". Publishing from here already reads them again (PublishAsync); a sync from the game
    /// is the same event seen from the other side.
    ///
    /// ⚠ Once per synced hash and game, never on a clock: a published version that really is ahead
    /// (Update available) is asked about once and then believed.
    /// </summary>
    private void AskAgainIfSynced(GameInstall game, string? syncedWith)
    {
        if (syncedWith is null || !_settings.Current.OnlineMode) return;
        if (!_askedAfterSync.Add(game.Path + "|" + syncedWith)) return;
        _ = AskAgainAfterSyncAsync(game);
    }

    private async Task AskAgainAfterSyncAsync(GameInstall game)
    {
        _online.Forget(game);
        _lineages.Forget();
        await _lineages.EnsureAsync(ApiTokenForLookups);
        // Asks only what is missing or old, which is now this game's entry; ends in its own redraw.
        StartOnlineSweep();
        await RepublishAsync();
    }

    /// <summary>
    /// When this game's translation file was last written, or default when there is none.
    ///
    /// Cheap on purpose: this is the question asked every ten seconds, and it must stay a look at a
    /// directory entry rather than a read of a file.
    /// </summary>
    private DateTime TranslationFileStamp(GameInstall game)
    {
        try
        {
            var detected = LoaderProbe.Detect(game.Path, _catalog);
            var descriptor = _catalog.Loaders.FirstOrDefault(l => l.Id == detected?.Id);
            if (descriptor is null) return default;

            var folder = UserDataInventory.DataFolder(game.Path, descriptor);
            if (folder is null) return default;

            var path = System.IO.Path.Combine(folder, LocalTranslationProbe.TranslationFileName);

            return File.Exists(path) ? File.GetLastWriteTimeUtc(path) : default;
        }
        catch (Exception ex) when (Reading.Failed(ex))
        {
            // No date: this game sorts as untouched — noted.
            Journal.Note("MainWindow translation date", $"{Sanitize.Path(game.Path)}: not read ({ex.GetType().Name})");
            return default;
        }
    }

    /// <summary>
    /// Everything a row is drawn from — and therefore everything a change to it must be noticed in.
    ///
    /// 🔴 **This exists because the two halves used to be written separately, and drifted.** A row
    /// was drawn from five sources and compared on ONE of them: the signature was the situation's
    /// text, so signing in, signing out, a game opening, or a game's own account changing left the
    /// row exactly as it was — no error, no log, a screen quietly telling somebody something that
    /// had stopped being true. That is the "I signed in and the list did not notice" defect, and it
    /// was also why the corner kept naming a previous account.
    ///
    /// ⚠ **A record, so the comparison is the compiler's and not a string somebody maintains.**
    /// Every member here has structural equality already — GameSituationInfo is a record, the
    /// account is a tuple, the rest are values — so `==` answers "would this row look different"
    /// exactly. Adding a source to a row means adding it HERE, and then nothing can forget it: the
    /// drawing method takes this and only this.
    /// </summary>
    private sealed record RowFacts(
        GameSituationInfo? Situation,
        bool Running,
        (string? User, string? Server) Account,
        ServerStandingKind Standing,
        PlayState? Play = null,
        string? Confirmed = null);

    /// <summary>
    /// The game each installation's player confirmed, by path — its name is the game's name
    /// everywhere it is shown (user, 2026-10-05: "si ça ne change pas le nom… on sait comment qu'on
    /// a changé ?"), the detected one beside it on the card when they differ.
    /// </summary>
    private readonly Dictionary<string, string> _confirmedNames = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The name a game is shown under: the one confirmed for it, else the one detected.</summary>
    private string ShownName(GameInstall game) =>
        _confirmedNames.TryGetValue(game.Path, out var confirmed) ? confirmed : game.Name;

    /// <summary>
    /// What pressing Play promises for a game, and in which language — what its play mark draws.
    /// Read with the situation (ReadSituation), so a row redraws when it changes.
    /// </summary>
    private sealed record PlayState(PlayPromise Promise, string? Language);

    /// <summary>The play state of each game, by path — see <see cref="PlayState"/>.</summary>
    private readonly Dictionary<string, PlayState> _playStates = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The play state from a report: its promise, and the language it translates into — the target
    /// the translation file states, else the game's configured one.
    ///
    /// ⚠ The FILE first: it is what the game will show, and the mod makes its setting follow the
    /// file at load (LocalTranslation.TargetLanguage). Read the other way round, a restored French
    /// backup over a game taken to English went on showing the English flag.
    /// </summary>
    private PlayState PlayStateOf(GameReport report)
    {
        var descriptor = InstalledDescriptor(report);
        var config = GameConfigWriter.Read(report.Game.Path, descriptor);

        var language = Languages.IsSettled(report.LocalTranslation?.TargetLanguage)
            ? report.LocalTranslation!.TargetLanguage
            : config.Values.TargetLanguage;

        return new PlayState(PlayPromises.For(report, config), language);
    }

    /// <summary>
    /// The mark every Play button wears — the list's, the card's and the action bar's, so the same
    /// game reads the same in all three (user, 2026-09-25).
    ///
    /// 🔴 **A mark, never a colour.** Play is green everywhere because it is one act, and grey means
    /// "cannot be pressed" in this interface — a differently coloured Play would read as disabled.
    /// So: the triangle alone for the original text (nothing set up, or translations switched off);
    /// the triangle and the target language's flag for "shows the translation it holds"; and the
    /// same with a spark on the flag's corner for "also translates new lines as they appear".
    /// </summary>
    private static Control PlayMark(PlayState? state)
    {
        var triangle = Glyphs.Play("StatusSuccess");

        if (state is not { Promise: PlayPromise.Translated or PlayPromise.Translating }
            || LanguageMark.For(state.Language) is not { } flag)
        {
            return triangle;
        }

        Control mark = flag;

        if (state.Promise == PlayPromise.Translating)
        {
            var spark = Glyphs.Sized(Glyphs.Spark("QualityAi"), 9);
            spark.HorizontalAlignment = HorizontalAlignment.Right;
            spark.VerticalAlignment = VerticalAlignment.Top;
            spark.Margin = new Avalonia.Thickness(0, -5, -6, 0);

            mark = new Panel { Children = { flag, spark }, VerticalAlignment = VerticalAlignment.Center };
        }

        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 3,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { triangle, mark },
        };
    }

    /// <summary>
    /// What this game's row would say right now.
    ///
    /// ⚠ The standing is asked of <see cref="ServerIdentity"/> here rather than recomputed while
    /// drawing: it is the authority every tab of the card already obeys, and the row comparing
    /// names by itself is what let the list say "(you)" in green about somebody else's account.
    /// </summary>
    private RowFacts FactsFor(GameInstall game)
    {
        _accounts.TryGetValue(game.Path, out var account);

        return new RowFacts(
            _situations.TryGetValue(game.Path, out var situation) ? situation : null,
            _running.IsRunning(game),
            account,
            ServerIdentity.For(_settings.Current, account, BuildInfo.ApiBaseUrl).Kind,
            _playStates.TryGetValue(game.Path, out var play) ? play : null,
            _confirmedNames.TryGetValue(game.Path, out var confirmed) ? confirmed : null);
    }

    /// <summary>
    /// Updates what the rows say, without touching the list that holds them.
    ///
    /// The community sweep answers one game at a time. Rebuilding the whole list on each answer
    /// threw every row away dozens of times in a few seconds, and a control replaced under the
    /// pointer loses its hover — that was the blinking cursor. Handing the same rows back instead
    /// was worse: an item belongs to the list that holds it, and reusing one across a new source
    /// left it with a stale parent, which brought the window down silently.
    ///
    /// So the rows stay exactly where they are and only their contents change. Membership cannot
    /// move here: a sweep changes what we know about a game, never whether it exists.
    /// </summary>
    private void RefreshRowContents()
    {
        using var stall = UiStalls.Doing("RefreshRowContents");
        foreach (var (path, entry) in _rows.ToList())
        {
            if (entry.Item.Tag is not GameInstall game) continue;

            // Structural equality on RowFacts: "nothing this row draws from has moved". It used to
            // be a string holding the situation alone, which is why four of the five sources could
            // change without the row noticing.
            var facts = FactsFor(game);
            if (facts == entry.Facts) continue;

            entry.Item.Content = BuildRowContent(game, facts);
            MarkRunning(entry.Item, facts);
            _rows[path] = (facts, entry.Item);
        }
    }

    /// <summary>
    /// Filters ask about FACTS, not about the situation label.
    ///
    /// Tying them to the situation was wrong and hid most of the answer: "playable in my
    /// language" only matched games that were not installed yet, so a game already set up with a
    /// French translation disappeared from the very filter meant to find it. What the reader
    /// means is "a translation exists in my language", whatever else is going on.
    /// </summary>
    private bool MatchesFilter(GameInstall game)
    {
        if (_lens == Lens.All) return true;

        var language = _settings.ResolveTargetLanguage();
        var online = _online.Peek(game);
        var published = online?.Any(t => Languages.Matches(t.TargetLanguage, language)) == true;

        // 🔴 **What pressing Play gives, not what the site holds** (2026-09-25). These three used
        // to be "In my language" and "Untranslated", both asking only whether a translation was
        // PUBLISHED: a game translated here and never published sat under "Untranslated" with its
        // flag on the row. The play mark is the fact the row itself draws — a translation in the
        // game, or a backend translating as it plays, and in which language — so the lens and the
        // row cannot disagree. A translation switched off is still here: one click brings it back.
        var playsTranslated = _playStates.TryGetValue(game.Path, out var play)
                              && play.Promise != PlayPromise.Plain
                              && Languages.Matches(play.Language, language);

        return _lens switch
        {
            // The three words the rows use, for the three things a person does next: play, get the
            // community's translation, or be the first to translate. Every moddable game whose
            // community lookup has answered is in exactly one of them.
            Lens.ReadyToPlay => game.IsModdable && playsTranslated,
            Lens.TranslationAvailable => game.IsModdable && !playsTranslated && published,
            Lens.NoTranslationYet => game.IsModdable && !playsTranslated && online is not null && !published,
            Lens.Ready => game.IsModdable && IsSetUp(game),

            // Where this account leads a translation or contributes to one. A fact about the
            // person, which is why it needed a lens of its own rather than a game state.
            Lens.Mine => _mine.Contains(game.Path),

            _ => true,
        };
    }

    private bool IsSetUp(GameInstall game) =>
        _situations.TryGetValue(game.Path, out var situation)
        && situation.Situation is Situation.Ready
            or Situation.UpdateAvailable
            or Situation.UnpublishedWork

            // A game in conflict is emphatically set up — it has a translation on both sides. It
            // would have dropped out of the "Set up" lens the day that state was split out.
            or Situation.Conflict;

    /// <summary>
    /// A row states a situation and offers a verb, in the player's terms.
    ///
    /// The technical facts (runtime, Unity version, architecture) are not here on purpose: they
    /// answer "what is this" while someone scanning this list is asking "what can I do". They
    /// live in the card on the right, where they serve diagnosis.
    ///
    /// 🔸 One exception, a mark and not a word: off Windows, whether a game is native or goes
    /// through Proton/Wine changes what setting it up involves (user, 2026-09-28).
    /// </summary>
    private ListBoxItem BuildListItem(GameInstall game, RowFacts facts)
    {
        var item = new ListBoxItem { Tag = game, Content = BuildRowContent(game, facts) };
        MarkRunning(item, facts);
        return item;
    }

    /// <summary>
    /// A running game's row wears a tint of its own, selected or not (user's choice, 2026-09-25) —
    /// the styles are App.axaml's "running" class. Set wherever a row's contents are drawn, so it
    /// comes and goes with the game.
    /// </summary>
    private static void MarkRunning(ListBoxItem item, RowFacts facts) =>
        item.Classes.Set("running", facts.Running);

    /// <summary>
    /// What a row shows, separate from the row itself.
    ///
    /// Split apart so the sweep can replace what a row SAYS without replacing the row: a
    /// ListBoxItem belongs to the list that holds it, and handing the same instance back through a
    /// new ItemsSource leaves it with a stale visual parent — the virtualising panel then fails to
    /// anchor it and the window goes down without a word. Measured, not deduced: that was this
    /// morning's crash.
    ///
    /// 🔴 **Everything that can change is in <paramref name="facts"/>, and nothing here reads the
    /// window's own state.** That is the guard, and it is the one the previous version lacked: a row
    /// that helps itself to a field the comparison does not cover is a row that stops updating,
    /// silently. What is read from <paramref name="game"/> — its name, its icon, how it launches —
    /// cannot change without a rescan, which rebuilds every row anyway.
    /// </summary>
    private Control BuildRowContent(GameInstall game, RowFacts facts)
    {
        var title = new TextBlock
        {
            // The game confirmed for it, when there is one: what the person chose is its name.
            // ⚠ No Detected/Confirmed chip here — on the card only (user, 2026-10-05: "ne le met
            // pas dans la liste des jeux, ça fait trop chargé").
            Text = facts.Confirmed ?? game.Name,
            FontWeight = FontWeight.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = Brush("TextPrimary"),
        };

        // Off Windows, a mark before the name says how the game runs (user, 2026-09-28): Linux
        // for a native build, Windows for one that goes through Proton or Wine — which decides
        // what setting it up involves. The card names which of the two. A Grid, not a horizontal
        // StackPanel: the name must still trim (see the icon row below for why).
        Control heading = title;
        if (GameLaunch.RunsWith(game) is { } runsWith)
        {
            // 14, not 12: at 12 on a selected row the penguin read as a padlock (seen 2026-09-28).
            var mark = Glyphs.Sized(game.IsWindowsBuild ? Glyphs.Windows() : Glyphs.Linux(), 14);
            mark.Margin = new Avalonia.Thickness(0, 0, 6, 0);
            ToolTip.SetTip(mark, game.RunsUnderProton ? "Windows build, runs with Proton"
                               : game.IsWindowsBuild ? "Windows build, runs with Wine"
                               : runsWith);

            var line = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
            Grid.SetColumn(mark, 0);
            Grid.SetColumn(title, 1);
            line.Children.Add(mark);
            line.Children.Add(title);
            heading = line;
        }

        var body = new StackPanel { Spacing = 3, Children = { heading } };

        // Said first, because it changes what every other line on this row is worth: a game that is
        // open cannot be set up or removed until it is closed, whatever its situation says.
        if (facts.Running)
        {
            body.Children.Add(new TextBlock
            {
                Text = "Running now",
                FontSize = 11,
                FontWeight = FontWeight.SemiBold,
                Foreground = Brush("StatusWarning"),
            });
        }

        if (facts.Situation is { } situation)
        {
            var headline = new TextBlock
            {
                Text = situation.Headline,
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Foreground = situation.StatusKey is { } key ? Brush(key) : Brush("TextSecondary"),
            };
            body.Children.Add(headline);

            if (situation.Detail is { Length: > 0 } detail)
            {
                body.Children.Add(new TextBlock
                {
                    Text = detail,
                    FontSize = 10,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = Brush("TextMuted"),
                });
            }

            // ⚠ ONE line for every secondary signal, joined by the Core — "2 contributions
            // waiting · mod update available". A game whose translation needs attention still
            // deserves to say that contributors are waiting on it; the row used to rank the two
            // and drop the loser. But giving each its own line would put four under some names,
            // and each would be read less carefully than the one above it.
            //
            // Coloured as something available rather than something wrong: nothing here is at
            // risk, and a notice that shouts trains people to ignore the ones that matter.
            if (situation.Pending is { Length: > 0 } behind)
            {
                body.Children.Add(new TextBlock
                {
                    Text = behind,
                    FontSize = 10,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = Brush("StatusInfo"),
                });
            }
        }

        // The game's own icon, when it has one. Purely to make a library look like a library:
        // a column of names reads as a system tool, and these people are looking for THEIR games.
        //
        // The row keeps its exact shape when there is no icon — nothing is reserved, nothing is
        // stood in for. A placeholder repeated down the list would be noise pretending to be
        // information, and a game that ships no icon at all shows none.
        if (GameIcons.For(game.ExecutablePath) is { } icon)
        {
            // 🔴 **A Grid, not a horizontal StackPanel — and this was the bug.** A horizontal
            // StackPanel measures its children with UNBOUNDED width, so every TextBlock in here
            // reported the width of its longest unbroken line and TextWrapping never fired. The
            // text then ran the full length of that line, straight under the Play button and the
            // account mark sitting in the column beside it.
            //
            // The comment that used to sit here claimed the text column "takes what is left". It
            // does now.
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };

            var image = new Image
            {
                Source = icon,
                Width = 28,
                Height = 28,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
                Margin = new Avalonia.Thickness(0, 2, 10, 0),
            };

            Grid.SetColumn(image, 0);
            row.Children.Add(image);

            body.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
            Grid.SetColumn(body, 1);
            row.Children.Add(body);

            return WithAccountMark(game, row, facts);
        }

        return WithAccountMark(game, body, facts);
    }

    /// <summary>
    /// Puts the account this game is signed in with in its top-right corner, when there is one.
    ///
    /// ⚠ Shown only when there IS one, and that is the rule the rest of this window follows: badges
    /// work by being rare. Most games are signed in with nothing, so marking every one of them
    /// "not linked" would put a label on the ordinary case and make the meaningful one invisible.
    /// The absence is stated on the game's card instead, where a reader is asking about one game
    /// and silence would be an unanswered question.
    ///
    /// Its own column rather than a line in the text: it belongs to the game, not to the situation,
    /// and it must not push the name or the headline around as it comes and goes.
    /// </summary>
    private Control WithAccountMark(GameInstall game, Control content, RowFacts facts)
    {
        var account = facts.Account;

        // A running game shows its pulse where Play stands — see RunningMark.
        Control? play = facts.Running
            ? new RunningMark()
            : PlayButton(game, small: true, running: false, state: facts.Play);
        if (account.User is null && play is null) return content;

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };

        Grid.SetColumn(content, 0);
        grid.Children.Add(content);

        // Stacked in the corner: the account says what this game IS, the button is what to do with
        // it. Right-aligned so neither pushes the name around as they come and go.
        var corner = new StackPanel
        {
            Spacing = 4,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
            Margin = new Avalonia.Thickness(8, 1, 0, 0),
        };

        if (account.User is not null)
        {
            // 🔴 **Green said "you" on somebody else's account.** This mark was StatusSuccess
            // whoever the account was, and green is what the rest of this window uses for "good,
            // ready, go ahead" — so a game signed in as @somebody-else read exactly like one
            // signed in as the person at the keyboard. On that game the manager is READ-ONLY
            // (ServerIdentity): it will not publish, will not edit in the browser, will not merge.
            // The loudest, most encouraging colour sat on the one state where every act is
            // refused.
            //
            // ⚠ Not red either: nothing is wrong. Somebody else's game on a shared computer is
            // ordinary. Amber, because it changes what the buttons will do.
            // 🔴 **Asked of the authority, never recomputed here.** This line read
            // `People.IsYou(account, _settings.Current.ApiUser)` — a comparison of NAMES — while
            // every tab of the same card asks ServerIdentity, which compares the SERVER first. A
            // game linked on one instance under "@name", with this tool pointed at another where
            // the account is also called "@name", therefore read "(you)" in green here and was
            // refused every act three clicks away. One fact, two calculations, opposite answers,
            // in one screen.
            //
            // ⚠ The refusal was right and nothing could be written — the guard is on the act. What
            // broke was the only thing an indicator is for: an indicator that contradicts itself is
            // not believed when it finally tells the truth.
            // ⚠ Taken from the facts this row was compared on, not asked again here. Asking twice
            // is how the two halves drift: the answer that decides whether the row is REDRAWN and
            // the answer it draws WITH must be the same one.
            var yours = facts.Standing is ServerStandingKind.Mine;

            // ⚠ Named, never a possessive: a name from another site is factually another person,
            // whatever it spells. See the naming rule — replace it with a proper noun, and if you
            // cannot say which one to write, do not write one.
            var elsewhere = facts.Standing is ServerStandingKind.OtherServer;

            // 🔴 **A bare name does not say what role it plays.** This corner showed "@somebody"
            // and the card's own line shows "by @somebody-else" — the account the GAME is signed
            // in as, and whoever PUBLISHED the translation it runs. Two names, two meanings, one
            // card, and nothing but a tooltip between them: the project's own author read one as
            // the other. Its own tiny line rather than "signed in as @x" on one row, because a
            // long account name would then trim the NAME instead of the label.
            // Their own stack, spacing 0: a label and its value are one thing, and the corner's
            // 4px gap between siblings would read as two.
            var named = new StackPanel
            {
                Spacing = 0,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            };

            named.Children.Add(new TextBlock
            {
                Text = "signed in as",
                FontSize = 9,
                Foreground = Brush("TextMuted"),
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            });

            var mark = new TextBlock
            {
                // ⚠ The word "(you)", not the colour, carries the answer — see People.Mention.
                // On another site the name is followed by where it lives, because the name alone
                // would be read as the person at the keyboard.
                Text = elsewhere
                    ? People.Mention(account.User) + " (other site)"
                    : People.Mention(account.User, yours),
                FontSize = 10,
                Foreground = Brush(yours ? "StatusSuccess" : "StatusWarning"),
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                MaxWidth = 130,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };

            // ⚠ Three states, three sentences, and the middle one is the one that used to be
            // missing: a name that matches on another site is NOT the person at the keyboard, and
            // saying "not as the account this tool is using" about an identical spelling would
            // read as a bug rather than as a fact.
            ToolTip.SetTip(mark, elsewhere
                ? $"This game is signed in to another site as {People.Mention(account.User)}. It is "
                  + "a different account, even with the same name. UGT Manager will not change "
                  + "this game."
                : yours
                ? $"This game is signed in to UGT Website as {People.Mention(account.User, true)}, "
                  + "the account UGT Manager uses. It can publish and contribute from the game."
                : $"This game is signed in to UGT Website as {People.Mention(account.User)}, not with "
                  + "UGT Manager's account. UGT Manager will not change this game. To change that, "
                  + "sign in from inside the game.");

            named.Children.Add(mark);
            corner.Children.Add(named);
        }

        if (play is not null)
        {
            play.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right;
            corner.Children.Add(play);
        }

        Grid.SetColumn(corner, 1);
        grid.Children.Add(corner);

        return grid;
    }

    /// <summary>
    /// The button that starts the game, or null when there is nothing to start it with.
    ///
    /// ⚠ Absent while the game is already running rather than disabled. The row and the card both
    /// say "Running now" a line away; a second control repeating it in grey is noise, and the one
    /// thing a second press could do — start a second copy — is not something to offer.
    ///
    /// ⚠ The route is Core's decision, not this button's: a Steam title goes through Steam so its
    /// launch options apply, which is where the Proton override this very tool tells people to set
    /// actually lives. See GameLaunch, and the trap it documents about app ids.
    ///
    /// ⚠ Green in BOTH sizes, and that is not decoration. It is one act, so it wears one colour
    /// wherever it appears — and grey is what the rest of this interface means by "cannot be
    /// pressed". A grey play mark on the card, next to green ones in the list, reads as disabled.
    /// </summary>
    /// <param name="running">
    /// Whether this game is open. Handed in rather than read here, because a ROW must draw from the
    /// same facts it was compared on — a button deciding for itself is a button that can disagree
    /// with the row it sits in. The card passes what it just read; there is nothing to compare
    /// there, it is rebuilt whole.
    /// </param>
    /// <param name="state">
    /// What the list's row read about this game (RowFacts.Play) — the card and the bar read it from
    /// their report instead. Either way the same PlayState, so the mark is the same in all three.
    /// </param>
    private Button? PlayButton(GameInstall game, bool small, bool running, GameReport? report = null,
                               PlayState? state = null)
    {
        // Starting: the card offers the way to stop waiting, the list shows the running mark.
        if (_launches.IsStarting(game.Path)) return small ? null : StopWaitingButton(game);
        if (running) return null;
        if (GameLaunch.RouteFor(game) is not { } route) return null;

        state = report is null ? state : PlayStateOf(report);
        var promise = state?.Promise ?? PlayPromise.Plain;

        // The mark says, in every size, what the words say on the full-size one — see PlayMark.
        var button = small
            ? new Button
            {
                Content = PlayMark(state),
                Padding = new Avalonia.Thickness(6, 2),
                Background = Avalonia.Media.Brushes.Transparent,
                BorderThickness = new Avalonia.Thickness(0),
                Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
            }
            : Glyphs.Button(PlayMark(state), PlayPromises.Label(promise));

        // Tonal green, and only on the full-size one: the small mark in the list has no fill at
        // all, so there is nothing there to tint. See the Button.play block in App.axaml for why
        // this is the single control in the application allowed a colour of its own.
        // The list's mark has its own hover (App.axaml, Button.play-mark): the ordinary one is the
        // colour of the row it sits in.
        button.Classes.Add(small ? "play-mark" : "play");

        // The promise in words on every size now that the list's mark carries it too: a mark that
        // says something needs its sentence one hover away.
        ToolTip.SetTip(button, state is null
            ? $"Start {game.Name}. {route.Why}"
            : $"Start {game.Name}. {PlayPromises.Explain(promise)} {route.Why}");

        button.Click += async (_, _) =>
        {
            // Said before it happens: a store that has to wake up first can take several seconds,
            // and a button that appears to do nothing gets pressed again.
            Status($"Starting {game.Name}...");

            if (GameLaunch.Start(route, out var started) is { } failure)
            {
                Status("Ready.");
                await MessageAsync($"{game.Name} did not start", failure);
                return;
            }

            // 🔴 Starting from the click, not from the process: the store may take seconds to
            // wake, the sweep passes every four, and until then this card offered Play again and
            // every button that writes into a game that is loading. A direct launch ends the wait
            // itself if its process closes before the game is seen.
            Func<bool>? ended = null;
            if (started is not null)
            {
                started.EnableRaisingEvents = true;
                started.Exited += (_, _) => Dispatcher.UIThread.Post(async () => await LookForRunningGamesAsync());
                ended = () => started.HasExited;
            }

            _launches.Begin(game.Path, DateTime.UtcNow, ended);
            _running = _running.With(new[] { game.Path });
            RefreshRowContents();
            if (_selected is not null && SamePath(_selected, game)) await ShowSelectedAsync();

            await LookForRunningGamesAsync();
        };

        return button;
    }

    private static bool SamePath(GameInstall a, GameInstall b) =>
        string.Equals(a.Path, b.Path, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// In place of Play while a game is starting: gives the hand back at once, for a store that
    /// will never start it (an update required, a dialogue cancelled). Past LaunchWatch.Patience
    /// it comes back by itself.
    /// </summary>
    private Button StopWaitingButton(GameInstall game)
    {
        var button = new Button { Content = "Stop waiting" };
        ToolTip.SetTip(button, $"{game.Name} is starting. If it does not open, stop waiting to use "
                               + "this card again.");
        button.Click += async (_, _) =>
        {
            if (!_launches.Stop(game.Path)) return;
            Status("Ready.");
            await LookForRunningGamesAsync(launchChanged: true);
        };
        return button;
    }

    private void SelectByPath(string path)
    {
        if (GameList.ItemsSource is not IEnumerable<ListBoxItem> items) return;

        foreach (var item in items)
        {
            if (item.Tag is GameInstall game
                && string.Equals(game.Path, path, StringComparison.OrdinalIgnoreCase))
            {
                GameList.SelectedItem = item;
                return;
            }
        }
    }

    // ---------------------------------------------------------------- detail

    /// <summary>
    /// The gear on the right-hand panel while it is the panel — the scan's, or a card's while it is
    /// being read — and null the rest of the time.
    ///
    /// Held so the status bar can feed its middle line — see <see cref="Status"/>. Null is what
    /// keeps that mirroring from reaching any other screen, which is why it is dropped by
    /// <see cref="ClearDetail"/> rather than by whoever happens to replace the panel.
    /// </summary>
    private SpinningGear? _scanGear;

    /// <summary>
    /// Empties the right-hand panel, and forgets what was live inside it.
    ///
    /// 🔴 **Every replacement of that panel goes through here.** Four places replace it, and a live
    /// control held by a field outlives three of them — the reference would still be there, still
    /// being written to, attached to nothing. One door means the next place added cannot forget.
    /// </summary>
    private void ClearDetail()
    {
        DetailPanel.Children.Clear();

        // ⚠ The frame goes with it, and its row collapses. Left behind, the overview and the
        // scanning gear would draw under a previous game's name and tabs.
        CardHead.Children.Clear();
        CardHead.IsVisible = false;

        // ⚠ And the report it was drawn from: a tab click reads it, and one held past the card
        // would redraw a page about a game nobody is looking at.
        _shownReport = null;

        _scanGear = null;
    }

    /// <summary>
    /// The turning gear, alone in the middle, while the drives are being read.
    ///
    /// 🔴 **It replaced an instruction — "Select a game on the left." — and that line was wrong
    /// twice.** It asked for something nobody could do yet, since the list it points at is still
    /// being built; and a static sentence on an empty panel makes a tool that is working look like
    /// a tool that is waiting. The gear says the one thing that is true at that moment.
    ///
    /// ⚠ Its caption says what is being looked FOR, where the status bar says what is being read —
    /// the catalog, then the drives. Two sentences that do not repeat each other: one names the
    /// point of the wait, the other reports the step. The first is what somebody wants at the
    /// middle of an empty panel.
    ///
    /// ⚠ Only when nothing is selected. A rescan started from a game's card must not blank the card
    /// somebody is reading — the list refreshes underneath, and the card stays.
    /// </summary>
    private void ShowScanning()
    {
        if (_selected is not null) return;

        ClearDetail();

        // Centred like the overview that follows it, so the panel does not jump when one replaces
        // the other. See ShowOverview: the panel IS the scroll viewer's content, so aligning it is
        // enough — nothing needs wrapping.
        DetailPanel.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center;
        DetailPanel.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        DetailPanel.MaxWidth = SummaryWidth;

        // The band belongs to a game, and there is none yet.
        ActionBar.IsVisible = false;
        ActionBar.Content = null;
        OverviewTop.IsVisible = false;

        // Large and stacked: this is the only thing on the panel, so it is the panel's subject
        // rather than a note in a corner of it.
        _scanGear = new SpinningGear("Searching for games...", size: 72, stacked: true)
        {
            // What the status bar says right now, so the middle of the panel does not lag behind
            // the bottom of the window between two phases.
            Detail = StatusText.Text ?? "",
        };

        DetailPanel.Children.Add(_scanGear);
    }

    /// <summary>
    /// What fills the right-hand side before anything is chosen.
    ///
    /// It used to hold "Select a game on the left." on an otherwise empty panel, which says
    /// nothing about a scan that has just read a whole machine — and reads as though the tool were
    /// waiting rather than finished. Selecting a game automatically was the other option and it is
    /// worse: picking one for somebody implies it is the one that matters, and we have no idea
    /// which of their games they came for.
    ///
    /// So it answers the questions the scan can actually answer, and says what to do next.
    /// </summary>
    private void ShowOverview()
    {
        using var stall = UiStalls.Doing("ShowOverview");
        if (_selected is not null) return;

        ClearDetail();

        // Centred, and only here. The panel is the scroll viewer's own content, so aligning it is
        // enough — nothing needs to be wrapped. A dozen short lines pinned to the top left of a
        // wide empty panel look like a page that failed to load; the same lines in the middle look
        // like an answer. A game's report goes straight back to filling the panel from the top,
        // where a long document belongs.
        DetailPanel.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center;
        DetailPanel.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        DetailPanel.MaxWidth = SummaryWidth;

        // The band belongs to a game, and there is none here. Its row collapses with it, so the
        // summary gets the height back rather than sitting above an empty strip.
        ActionBar.IsVisible = false;
        ActionBar.Content = null;

        BuildOverviewTop();

        var language = Languages.NameOf(_settings.ResolveTargetLanguage());
        var moddable = _games.Count(g => g.IsModdable);
        var setUp = _games.Count(g => g.IsModdable && IsSetUp(g));

        var playable = _games.Count(g => g.IsModdable
            && _online.Peek(g)?.Any(t => Languages.Matches(t.TargetLanguage,
                                                           _settings.ResolveTargetLanguage())) == true);

        DetailPanel.Children.Add(new TextBlock
        {
            Text = $"{_games.Count} Unity games on this computer",
            FontSize = 20,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brush("TextPrimary"),
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
        });

        var facts = new List<string>
        {
            $"{moddable} can use UGT Mod.",
            setUp > 0
                ? $"{setUp} already have it."
                : "None of them has it yet.",
            playable > 0
                ? $"{playable} have a translation in {language} on UGT Website."
                : $"None has a translation in {language} yet.",
        };

        if (_mine.Count > 0)
            facts.Add($"{_mine.Count} have a translation you publish or contribute to.");

        foreach (var fact in facts)
        {
            DetailPanel.Children.Add(new TextBlock
            {
                Text = fact,
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                Foreground = Brush("TextSecondary"),
                Margin = new Avalonia.Thickness(0, 2, 0, 0),
            });
        }

        DetailPanel.Children.Add(new TextBlock
        {
            Text = "Select a game in the list to see its translations and set it up. The filters "
                 + "above the list narrow it down.",
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            Opacity = 0.75,
            Foreground = Brush("TextMuted"),
            Margin = new Avalonia.Thickness(0, 14, 0, 0),
        });
    }

    /// <summary>
    /// The summary's width. A dozen short lines centred read as an answer; the same lines
    /// stretched across a wide panel read as a page that failed to lay itself out.
    ///
    /// It applies to the summary alone. What sits in the row above takes the panel's full width,
    /// which is why it lives outside this panel rather than inside it.
    /// </summary>
    private const double SummaryWidth = 460;

    /// <summary>
    /// The strip pinned above the overview: the offer to stay, and where this program keeps its
    /// own files.
    ///
    /// Both belong at the top and neither belongs in the summary. The summary answers "what is on
    /// this machine"; these two answer "what about this program", which is a different question and
    /// a quieter one. Pinned in their own row they span the panel and align with the content below,
    /// where centred with the summary they would drift into the middle and read as the main event.
    ///
    /// Cleared and rebuilt on every overview rather than toggled: the offer disappears the moment
    /// the tool is installed, and a strip that remembers a state that has changed is worse than one
    /// that is redrawn.
    /// </summary>
    private void BuildOverviewTop()
    {
        OverviewTop.Children.Clear();

        // Ordered by how much each one is asking of the person, and the last is not asking at all:
        // where the tool lives, then what goes into the games, then an invitation, then a plain
        // fact about a folder. ⚠ The middle two never appear together — see WhatGoesIntoGames.
        // First of all, what this program lost track of: until it is read, the rest may be showing
        // defaults in place of what somebody had set.
        if (UnreadableFilesBanner() is { } unreadable) OverviewTop.Children.Add(unreadable);
        if (PortableBanner() is { } portable) OverviewTop.Children.Add(portable);
        if (WhatGoesIntoGames() is { } defaults) OverviewTop.Children.Add(defaults);

        OverviewTop.Children.Add(DataFolderRow());

        OverviewTop.IsVisible = true;
    }

    /// <summary>
    /// This program's own files that could not be read during this run (Reading.Unreadable), each
    /// with what became of it — or null when there are none.
    ///
    /// 🔴 Written 2026-10-07: they were only in the journal, so somebody whose settings came back
    /// empty saw them gone with nothing said. The file names are written out because they are what
    /// that person will look for in the folder the button opens.
    /// </summary>
    private Control? UnreadableFilesBanner()
    {
        var troubles = Reading.OwnFileTroubles;
        if (troubles.Count == 0) return null;

        var lines = troubles.Select(t => t.SetAsideAs is { } aside
            ? $"{t.Name}: damaged. Moved to {aside}, and UGT Manager started without it."
            : $"{t.Name}: could not be opened. Left as it is, and not changed until UGT Manager is restarted.");

        return Banner(
            troubles.Count == 1 ? "A UGT Manager file could not be read" : "Some UGT Manager files could not be read",
            string.Join(Environment.NewLine, lines),
            "Open folder",
            () => { Shell.OpenFolder(_platform.UserDataDirectory); return Task.CompletedTask; },
            // Amber: settings may show defaults in place of what was chosen, and nothing is lost yet.
            tone: Tone.Warning);
    }

    /// <summary>
    /// The one thing to say about what will be written into the games — never two.
    ///
    /// Two states, and they are the same person at two moments, so only one is ever shown:
    ///
    /// · nobody has been through the defaults yet, so every game would be set up with whatever the
    ///   program guessed. That is worth saying once, and it goes away for good the moment somebody
    ///   applies anything;
    /// · they have been through it and chose community translations only. That is a perfectly good
    ///   answer, and it stays — which is why the second one is an invitation and not a warning.
    ///
    /// ⚠ The invitation says what becomes possible, not what somebody ought to do. Whether anyone
    /// can translate at all depends on having a machine that can run a model, or the patience to
    /// find a free API key, and neither is a thing to lean on people about: someone who plays with
    /// what the community has published is using this exactly as intended.
    ///
    /// 🔴 **It states a SETTING, never the reader's activity.** The second banner described what
    /// somebody was doing — "you are playing with…" — to a person who had just launched a tool and
    /// was not playing. A banner on the first screen has no idea what anybody is doing; what it can
    /// say is what Mod defaults holds and what follows from it.
    /// </summary>
    private Control? WhatGoesIntoGames()
    {
        var settings = _settings.Current;

        if (!settings.Reviewed)
        {
            return Banner(
                "Mod defaults has not been filled in yet",
                "Mod defaults sets the language, the translation method and the in-game hotkey. "
                + "Until you review it, games are set up with default values.",
                "Open Mod defaults",
                async () => await OpenSettingsAsync(),
                // Amber: nothing is broken and every game can still be set up — but each one is
                // being set up from a guess, and the one-click path stays off until this is
                // answered. A decision is waiting, which is exactly what this colour means here.
                tone: Tone.Warning);
        }

        if (settings.TranslationBackend != "none") return null;

        // 🔴 **A SETTING and what follows from it — not a description of the reader.** This opened
        // with "You are playing with what the community has published", said to somebody who has
        // just launched a tool and is not playing anything. Nothing named where the fact came from
        // (Mod defaults), "which is the whole point of it" pointed at nothing, and the consequence
        // — a game with no community translation stays in its own language — was never stated. So
        // the one thing worth knowing was learnt later, on a game, by pressing a button.
        //
        // ⚠ Still an invitation, not a warning: playing with what people publish is a complete way
        // to use this. What changed is that it now says what it means, names its source, and leads
        // where the answer is given.
        // 🔴 **The setting, in the words it is written in on its own screen.** A title that
        // paraphrases makes the reader work out which control it is talking about. Quoting it
        // — the screen's name, then the value it holds — costs two pairs of quotation marks and
        // removes the guess, which matters most for the people who read this in their fourth
        // language.
        return Banner(
            "\"Mod defaults\" is set to \"Community translations only\"",
            // ⚠ **Named in the order they cost.** An AI on your own machine is free if the machine
            // can run one, and it is what this product is for; writing the lines yourself costs
            // nothing at all. Google, DeepL and the online models come last and are said to be paid
            // for by the reader — supported, and not the point. Putting "Captures only" first, as
            // this did, offered the longest road before the short one.
            "So a game gets a translation only if someone published one in your language. Other "
            + "games stay untranslated. To change this, open Mod defaults: a local AI is free if "
            + "your computer can run one, and \"Captures only\" lets you write the translations "
            + "yourself in UGT Mod. Google, DeepL and online AI also work, with your own key.",
            "Open Mod defaults",
            async () => await OpenSettingsAsync(),
            ("Browse UGT Website",
             () => { OpenUrl(BuildInfo.WebsiteBaseUrl); return Task.CompletedTask; }),
            // Blue, and deliberately not amber: this is a setting doing what it was set to do.
            // What it changes is which games come out translated, so it belongs beside the list it
            // explains — but nothing here is wrong, and painting a valid choice as a problem is how
            // a colour scheme stops being read.
            tone: Tone.Info);
    }

    /// <summary>
    /// The row's "be the first" said again, on the card of the game it was said about.
    ///
    /// The list can only afford a few words, and a few words are easy to read past. Opening the
    /// game is the moment somebody is actually considering it, so that is where the sentence has
    /// room to say what taking it up would mean — and it is the same invitation, not a second one.
    ///
    /// ⚠ Only when the game can take the mod. Telling somebody to be the first to translate a game
    /// this tool has just refused to touch would be an invitation to nothing, and the card already
    /// says why it was refused.
    ///
    /// 🔸 Both routes are named, and by hand comes first. "Be the first" with no idea of what that
    /// involves is a slogan; naming the two ways in is what makes it a proposition somebody can
    /// weigh. By hand first because it needs nothing at all — the mod edits captured lines in the
    /// game itself — where the AI route needs a machine that can run a model. Someone whose machine
    /// cannot should not read the harder path as the only path.
    ///
    /// Still no button. The way to take it up is the one this card already offers further down, and
    /// the AI is set up in a screen of its own, which the sentence names so it can be found.
    /// </summary>
    private Control? BeTheFirstBanner(GameReport report)
    {
        if (!report.Game.IsModdable) return null;

        // ⚠ Only once somebody has actually looked. An empty list is evidence that nobody has
        // published anything ONLY when a search ran and came back — offline, or with community
        // features switched off, this would tell a player their game is untranslated and send them
        // off to redo work that already exists.
        if (!report.OnlineChecked) return null;

        // ⚠ THE GAME'S language, not the reader's default, and they are routinely different: the
        // target is set per game, and somebody translating one game into a language they do not
        // otherwise play in would be told about the wrong one. Falls back to the default only when
        // the game names none — which, for a game holding a translation, is itself a gap the
        // differences list offers to close.
        var loaderId = report.InstalledLoader?.Id ?? report.RecommendedLoader?.Id;
        var descriptor = _catalog.Loaders.FirstOrDefault(l => l.Id == loaderId);

        var inGame = descriptor is null
            ? null
            : LocalTranslationProbe.ReadTargetLanguage(report.Game.Path, descriptor);

        var name = inGame ?? Languages.NameOf(_settings.ResolveTargetLanguage());

        if (report.OnlineTranslations.Any(t => Languages.Matches(t.TargetLanguage, name)))
            return null;

        var text = new StackPanel { Spacing = 2 };

        // 🔴 **Silent when there is nothing published AT ALL and nothing started here.** This
        // banner exists for a gap in ONE language — "translations exist, none in yours" — and the
        // card below already says "no translation has been published for this game yet" when the
        // gap is total. Both fired together on an untouched game, so the same fact arrived twice
        // in two registers, one of them narrower than the truth. The invitation to publish, which
        // is the other half of this banner, is not affected: it needs lines here to be worth
        // reading, and that is exactly what `started` tests.
        // ⚠ Captured lines are not lines in that language: a file of captures only is the game's
        // own text, and "1286 French lines not published" described a translation nobody had made
        // (2026-09-28). Such a file has not STARTED a translation, so it falls under this rule too.
        var started = report.LocalTranslation is { EntryCount: > 0, Counts.IsCaptureOnly: not true };

        if (report.OnlineTranslations.Count == 0 && !started) return null;

        // Two propositions, and they are not the same one worded twice. Nothing here yet is an
        // invitation to start; work here that has never left the machine is an invitation to
        // publish — and that second case had no banner at all, because the guard that stopped the
        // first from nagging a translator also silenced the one message they had earned.

        // Published translations of this file would appear as the matching entry. Its absence,
        // once a search has run, is what "never shared" means.
        if (started && report.MatchingOnline is not null) return null;

        text.Children.Add(new TextBlock
        {
            Text = started
                ? $"This game has {report.LocalTranslation!.EntryCount} {name} lines not published "
                  + "yet. You can be the first to share them."
                : $"No {name} translation is published for this game yet. You can be the first.",
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brush(started ? "StatusSuccess" : "TextPrimary"),
            TextWrapping = TextWrapping.Wrap,
        });

        text.Children.Add(new TextBlock
        {
            Text = started
                // ⚠ Named from the GAME's account, not this tool's. Publishing happens inside the
                // game, with the game's own sign-in — and the two are allowed to differ, which on
                // a shared machine is the ordinary case rather than a mistake.
                ? (report.SiteAccount.User is { Length: > 0 } who
                    ? $"This game is signed in as {who}, so it can publish: start the game, open "
                      + "UGT Mod with its hotkey and use Upload."
                    : "Publishing needs an account. Sign in from UGT Mod's panel, inside the game.")
                  + " Nothing is sent until you choose."
                : "Set up UGT Mod and play: it collects the game's text as it appears. Then "
                  + "translate it yourself in the game, or set up a local AI in Mod defaults and "
                  + "correct its work. Nothing is shared until you decide.",
            FontSize = 11,
            Foreground = Brush("TextSecondary"),
            TextWrapping = TextWrapping.Wrap,
        });

        // The card's own shape rather than the strip's: it is a block on this game's page, among
        // the others, and a box with different padding sitting between two cards reads as something
        // that arrived from somewhere else. No button either — the way to take it up is the one the
        // card already offers further down, and a second path to the same act invites the question
        // of how the two differ.
        return Card(text);
    }

    /// <summary>One shape for every notice in the strip, so none of them drifts from the others.</summary>
    /// <param name="second">
    /// A second way out, when the answer genuinely has two — offered beside the first, quieter.
    ///
    /// ⚠ Two doors and no more. A banner that grows a row of buttons has stopped being a notice;
    /// anything further belongs on the screen it leads to.
    /// </param>
    private Control Banner(string title, string body, string action, Func<Task> onClick,
                           (string Label, Func<Task> Click)? second = null,
                           Tone tone = Tone.Neutral)
    {
        var text = new StackPanel { Spacing = 2 };

        text.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brush("TextPrimary"),
            TextWrapping = TextWrapping.Wrap,
        });

        text.Children.Add(new TextBlock
        {
            Text = body,
            FontSize = 11,
            Foreground = Brush("TextSecondary"),
            TextWrapping = TextWrapping.Wrap,
        });

        var button = new Button
        {
            Content = action,
            FontSize = 12,
            Classes = { "primary" },
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Margin = new Avalonia.Thickness(14, 0, 0, 0),
        };

        button.Click += async (_, _) => await onClick();

        // ⚠ The second is outlined, never filled: one filled button per notice, so the eye is told
        // which way is the answer and which is the detour. Same rule as the game cards.
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
        };

        if (second is { } other)
        {
            var alternate = new Button
            {
                Content = other.Label,
                FontSize = 12,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            };

            alternate.Click += async (_, _) => await other.Click();
            buttons.Children.Add(alternate);
        }

        button.Margin = default;
        buttons.Children.Add(button);
        buttons.Margin = new Avalonia.Thickness(14, 0, 0, 0);

        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Grid.SetColumn(text, 0);
        Grid.SetColumn(buttons, 1);
        row.Children.Add(text);
        row.Children.Add(buttons);

        return OverviewBox(row, tone);
    }

    /// <summary>
    /// Where this program keeps what it remembers, and a way straight there.
    ///
    /// Practical and, more to the point, plain: a program that writes to a folder of its own should
    /// say which one without being asked. It is in the settings as well, which is where someone
    /// goes looking on purpose — this is for everyone else, who never opens settings and would
    /// otherwise have no idea there is a folder at all.
    ///
    /// ⚠ Boxed like the offer above it, and that was a correction. Left bare it was the lighter of
    /// the two by design — a standing note should not carry the weight of a question waiting for an
    /// answer — but two blocks stacked in the same strip, one framed and one not, read as one
    /// finished thing and one that was not got round to. The difference in weight is carried by the
    /// text instead: muted, smaller, no heading.
    /// </summary>
    private Control DataFolderRow()
    {
        var folder = _platform.UserDataDirectory;

        var text = new StackPanel
        {
            Spacing = 1,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
        };

        // Same words as the Data folder card in UGT Manager settings, shorter: one folder, one fact.
        text.Children.Add(Ui.Note(
            "UGT Manager keeps its data in this folder: settings, added folders and choices made for each game."));

        text.Children.Add(new TextBlock
        {
            Text = folder,
            FontSize = 11,
            Foreground = Brush("TextMuted"),
            Opacity = 0.75,
            TextWrapping = TextWrapping.Wrap,
        });

        var open = new Button
        {
            Content = "Open folder",
            FontSize = 11,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Margin = new Avalonia.Thickness(14, 0, 0, 0),
        };

        open.Click += (_, _) => Shell.OpenFolder(folder);

        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Grid.SetColumn(text, 0);
        Grid.SetColumn(open, 1);
        row.Children.Add(text);
        row.Children.Add(open);

        return OverviewBox(row);
    }

    /// <summary>
    /// The frame both blocks of the top strip share.
    ///
    /// One helper rather than the same six properties written twice: they sit one above the other,
    /// so any drift between them is visible at a glance — which is exactly the kind of difference
    /// nobody notices while writing it and everybody notices on screen.
    ///
    /// 🔴 **The tone is what makes this a notice rather than a card.** Every block in this strip was
    /// painted `SurfaceCard` over `BorderSubtle` — the dress of an ordinary card — so a question
    /// waiting for an answer looked exactly like a section of the page it interrupts. The default
    /// stays neutral, because some of these really are plain rows of information.
    ///
    /// ⚠ The colour goes all the way round here, where a callout carries a rule down its left side.
    /// That is not drift: a banner is a band across the top of the page and a callout is a note in
    /// the margin between cards, and an outlined rectangle sitting inside another outlined
    /// rectangle reads as a dialog — which is the reason the callouts have no outline to begin with.
    /// </summary>
    private Control OverviewBox(Control child, Tone tone = Tone.Neutral) => new Border
    {
        Background = Brush(Tones.BannerBackground(tone)),
        BorderBrush = Brush(Tones.Edge(tone)),
        BorderThickness = new Avalonia.Thickness(1),
        CornerRadius = new Avalonia.CornerRadius(8),
        Padding = new Avalonia.Thickness(14, 12),
        Child = child,
    };

    /// <summary>
    /// The offer to stay, at the top of the overview, whenever this copy is not installed.
    ///
    /// Standing rather than one-off, and here rather than anywhere else. A banner that appears once
    /// and never again is a banner most people meet at the worst possible moment — the first
    /// launch, before they know whether they are keeping the tool at all. Sitting above the summary
    /// it is seen every time the overview is, costs one line, and waits.
    ///
    /// It is not a dialog and it does not block: the answer to "not now" is to go on reading the
    /// page it sits on. Which is also why the way back to the overview had to exist first — an
    /// invitation you can only see before your first click is not an invitation.
    /// </summary>
    private Control? PortableBanner()
    {
        var installer = new SelfInstaller(_platform);

        // Running the installed copy: there is nothing to say, and saying it anyway is how a notice
        // becomes wallpaper.
        if (installer.RunningTheInstalledCopy()) return null;

        // Installed, but this is not that copy. Silence here was the gap: someone who keeps a
        // downloaded file around opens it out of habit, changes settings in it, updates it — and
        // every one of those lands on the copy they are about to close rather than on the one in
        // their menu. The only place that was ever said was inside the settings window.
        if (installer.Installed() is { } installed) return OtherCopyBanner(installer, installed);

        var plan = installer.Plan();
        if (plan.Refusal is not null) return null;

        var text = new StackPanel { Spacing = 2 };

        // ⚠ The product is named here rather than called "this tool". The banner sits among a list
        // of games, above figures about games, in a window whose heading is "Your Unity games" —
        // read cold, "this tool" could as easily mean the mod that goes into them.
        //
        // 🔸 The title carries the offer and the body carries the situation, rather than the other
        // way round. That is not only a matter of register: the title has to survive on one line at
        // the NARROWEST the window is allowed to be, where the banner has about 480 pixels beside
        // its button — and the sentence describing the situation does not fit in that, while the
        // offer does with room to spare. A title that wraps to three lines turns a standing notice
        // into a paragraph of what looks like bad news.
        text.Children.Add(new TextBlock
        {
            Text = "Install UnityGameTranslator Manager on this computer?",
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brush("TextPrimary"),
            TextWrapping = TextWrapping.Wrap,
        });

        text.Children.Add(new TextBlock
        {
            Text = "You are running the downloaded file. Installing adds UGT Manager to your menu, "
                 + "with an uninstaller. Your games are not changed.",
            FontSize = 11,
            Foreground = Brush("TextSecondary"),
            TextWrapping = TextWrapping.Wrap,
        });

        // ⚠ "Keep it here" read both ways — as "install it" and as "leave it where it is, portable"
        // — and the second reading is the one somebody had, on a banner whose whole purpose is the
        // first. A word everybody already knows beats a gentler one that can mean its own opposite;
        // what "install" involves here is listed in full before anything is written.
        var keep = new Button
        {
            Content = "Install",
            FontSize = 12,
            Classes = { "primary" },
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Margin = new Avalonia.Thickness(14, 0, 0, 0),
        };

        keep.Click += async (_, _) => await OfferSelfInstallAsync(installer, plan);

        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Grid.SetColumn(text, 0);
        Grid.SetColumn(keep, 1);
        row.Children.Add(text);
        row.Children.Add(keep);

        // Blue: an offer, and one that costs nothing to decline — the body says so itself. Amber
        // would claim something is wrong with running the downloaded file, which is a perfectly
        // good way to use this program.
        return OverviewBox(row, Tone.Info);
    }

    /// <summary>
    /// What to say when this is a loose copy and another one is installed.
    ///
    /// Which of the two is newer decides the verb, and nothing else does:
    ///
    /// · the installed copy is as new or newer — there is no reason to be in this one at all, so
    ///   the offer is to go across to it;
    /// · this copy is newer — someone has downloaded a new version and is running it out of the
    ///   folder. Sending them to the older installed copy would be sending them backwards, so the
    ///   offer is to put this build over it, keeping the shortcut they already have.
    ///
    /// Both versions are named either way. "You are running another copy" without the two numbers
    /// leaves the only useful question — which one is the good one — unanswered.
    /// </summary>
    private Control OtherCopyBanner(SelfInstaller installer, ToolInstallation installed)
    {
        // ⚠ Before anything about versions: is that installation still whole? Files copied back into
        // the folder by hand look installed to a receipt and are not — no shortcut, no entry in the
        // system's list. Offering to switch to it would send somebody into a copy nothing can find
        // or remove again.
        var state = installer.Inspect();
        if (state.NeedsRepair) return RepairBanner(installer, installed, state);

        var running = SelfUpdater.CurrentVersion;

        // A build that cannot install itself cannot update one either; going across still can.
        var canUpdate = InstalledCopy.CanUpdateFromHere(installer, installed);

        var text = new StackPanel { Spacing = 2 };

        text.Children.Add(new TextBlock
        {
            // ⚠ Short, and about the thing rather than about the reader. "You are running a loose
            // copy, not the installed one" asks somebody to hold two ideas and a negation before
            // the first comma; "loose" is also a word few non-native readers meet. The sentence
            // underneath names both copies and both folders, which is where the detail belongs.
            Text = canUpdate
                ? $"This copy of UGT Manager is newer than the installed one ({running} vs {installed.Version})"
                : "This copy of UGT Manager is not the installed one",
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brush("TextPrimary"),
            TextWrapping = TextWrapping.Wrap,
        });

        text.Children.Add(new TextBlock
        {
            Text = canUpdate
                ? $"Version {installed.Version} is installed in {installed.Directory}. Updating it "
                  + "keeps your shortcut. Both copies share the same settings."
                : $"Version {installed.Version} is installed in {installed.Directory}. This window "
                  + $"is version {running}, running from another folder. Both copies share the same settings.",
            FontSize = 11,
            Foreground = Brush("TextSecondary"),
            TextWrapping = TextWrapping.Wrap,
        });

        var action = new Button
        {
            Content = InstalledCopy.Verb(canUpdate),
            FontSize = 12,
            Classes = { "primary" },
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Margin = new Avalonia.Thickness(14, 0, 0, 0),
        };

        // The same two acts as the Installation card in Settings (InstalledCopy).
        action.Click += async (_, _) =>
        {
            if (!canUpdate) { SwitchTo(installed); return; }

            action.IsEnabled = false;

            if (await InstalledCopy.UpdateFromHereAsync(this, installer) is { } failure)
            {
                Status(failure);
                action.IsEnabled = true;
                return;
            }

            ShowOverview();
        };

        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Grid.SetColumn(text, 0);
        Grid.SetColumn(action, 1);
        row.Children.Add(text);
        row.Children.Add(action);

        // Amber: everything works, and that is the trap. This window is not the one the menu, the
        // shortcut and the .ugtpack association open — "it works, but not the way it looks".
        //
        // ⚠ The same fact about the MOD — installed twice, and the loader picks one — is amber in
        // DuplicatePluginNotice. One fact, one colour, whichever product is saying it.
        return OverviewBox(row, Tone.Warning);
    }

    /// <summary>
    /// An installation with pieces missing, and the one word that fits: repair.
    ///
    /// What is missing is listed rather than summarised. "Something is wrong with your
    /// installation" is the kind of sentence that leaves somebody unable to tell whether it matters
    /// — three files or one shortcut are very different situations, and only they can judge which
    /// of the two they are in.
    ///
    /// Repairing opens the same window as installing, which lists everything that will be written
    /// and lets the shortcuts be ticked again. Nothing else would be honest: putting the missing
    /// pieces back silently is still writing to somebody's machine.
    /// </summary>
    private Control RepairBanner(SelfInstaller installer, ToolInstallation installed,
                                 SelfInstallationState state)
    {
        var text = new StackPanel { Spacing = 2 };

        text.Children.Add(new TextBlock
        {
            Text = "The installed UGT Manager is incomplete",
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brush("TextPrimary"),
            TextWrapping = TextWrapping.Wrap,
        });

        text.Children.Add(new TextBlock
        {
            Text = $"{installed.Directory}: missing {string.Join(", ", state.Missing)}. Until it is "
                 + "repaired, it may not start or uninstall correctly.",
            FontSize = 11,
            Foreground = Brush("TextSecondary"),
            TextWrapping = TextWrapping.Wrap,
        });

        var repair = new Button
        {
            Content = "Repair",
            FontSize = 12,
            Classes = { "primary" },
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Margin = new Avalonia.Thickness(14, 0, 0, 0),
        };

        repair.Click += async (_, _) => await OfferSelfInstallAsync(installer, installer.Plan());

        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Grid.SetColumn(text, 0);
        Grid.SetColumn(repair, 1);
        row.Children.Add(text);
        row.Children.Add(repair);

        // Amber and not red: the program runs, the games are untouched, and one button puts the
        // missing pieces back. Red is for what nothing on the screen can fix.
        return OverviewBox(row, Tone.Warning);
    }

    /// <summary>
    /// Starts the installed copy and stands down.
    ///
    /// Ours closes rather than lingering: two windows would both be holding the same settings file,
    /// and the one instance lock means the new one would meet ours and close again — which reads as
    /// a tool that refuses to open.
    /// </summary>
    private void SwitchTo(ToolInstallation installed)
    {
        // It could not be started: the window in front of them still works, so this is a line in
        // the status bar rather than a dialog.
        if (InstalledCopy.Open(installed) is { } failure) Status(failure);
    }

    /// <summary>
    /// Opens the removal window as soon as there is a window to open it over — the path taken when
    /// the system's own uninstall button started us.
    ///
    /// Queued on Loaded rather than called straight away: a dialog needs a shown owner, and asking
    /// for one during construction is how a tool ends up with a modal nobody can reach.
    /// </summary>
    public void OpenRemovalWhenReady() => Loaded += async (_, _) =>
    {
        var window = new SelfRemoveWindow(_platform, new SelfInstaller(_platform));
        await window.ShowDialog(this);

        // Removed means the files are gone, including quite possibly the one we are running from.
        // Staying open would be a window belonging to a program that no longer exists.
        if (window.Removed) Close();
    };

    private async Task OfferSelfInstallAsync(SelfInstaller installer, SelfInstallPlan plan)
    {
        var window = new SelfInstallWindow(_platform, installer, plan);
        await window.ShowDialog(this);

        if (window.Installed is not { } installed) return;

        // The copy in front of them is still the downloaded one, and an update applied here would
        // land on the file they are about to stop using. So the offer to move across is made now,
        // while the reason is obvious, rather than left as a difference nobody notices.
        var switchOver = await ConfirmationWindow.AskAsync(this,
            "Open the installed copy?",
            $"It is now in {installed.Directory}, where your shortcut points. This window is still "
            + "the downloaded file: you can delete it afterwards.",
            "Open");

        if (!switchOver)
        {
            ShowOverview();
            return;
        }

        SwitchTo(installed);
    }

    /// <summary>
    /// The way back out of a game's card.
    ///
    /// There was none: picking a game replaced the overview, and nothing put it back — the summary
    /// of the whole machine could be read exactly once, before the first click of the session.
    /// Clearing the selection is the honest gesture rather than a second "Overview" button
    /// somewhere: the card is on screen BECAUSE a game is selected on the left, so leaving it means
    /// no game is selected, and the list shows that.
    /// </summary>
    private Control BackToOverview(GameReport report)
    {
        // A house rather than a close cross, and on the left rather than the right. The card is
        // not a dialog laid over the window — it IS the window's right-hand side — so "close" would
        // name the wrong gesture: what happens is a return to the summary of the whole machine,
        // which is a place, and a place is what a house means. On the left because that is where
        // the way back lives everywhere else people use.
        var back = Glyphs.Button(Glyphs.Home(), "Home");
        back.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;

        ToolTip.SetTip(back, "Back to the summary of all games (Esc)");
        back.Click += (_, _) => CloseCard();

        // Facing it across the same line: where this game stands with the site.
        //
        // ⚠ Said in BOTH directions here, unlike the list. A reader on one game's card is asking
        // about that game, and silence would leave the question open — where in a list of fifty,
        // marking every unlinked one would bury the few that are.
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            Margin = new Avalonia.Thickness(0, 0, 0, 2),
        };

        grid.Children.Add(back);

        var (user, server) = report.SiteAccount;

        var linked = user is { Length: > 0 };

        var mark = new TextBlock
        {
            Text = linked ? $"Signed in to UGT Website as {user}" : "Not signed in to UGT Website",
            FontSize = 11,
            Foreground = Brush(linked ? "StatusSuccess" : "TextMuted"),
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Avalonia.Thickness(12, 0, 0, 0),
        };

        // ⚠ Named when it is not our own server. Somebody running their own instance would
        // otherwise read "signed in" and assume it is the same place this tool talks to.
        var elsewhere = linked && server is { Length: > 0 }
                        && !server.TrimEnd('/').StartsWith(BuildInfo.ApiBaseUrl.TrimEnd('/'),
                                                           StringComparison.OrdinalIgnoreCase);

        ToolTip.SetTip(mark, linked
            ? (elsewhere ? $"Signed in on {server}, not on the site UGT Manager uses." : null)
              ?? "Signed in from inside the game. Each game keeps its own sign-in. It lets this "
                 + "game publish or contribute."
            : "Not signed in. Sign in from UGT Mod's panel, inside the game. Community "
              + "translations still work; publishing and contributing need an account.");

        // On another site the line says so itself, not only its colour.
        if (elsewhere)
        {
            mark.Text = $"Signed in as {user} (other site)";
            mark.Foreground = Brush("StatusWarning");
        }

        Grid.SetColumn(mark, 1);
        grid.Children.Add(mark);

        return grid;
    }

    private void CloseCard()
    {
        if (_selected is null) return;

        _selected = null;

        // Guarded like every other selection we set ourselves: unguarded it would raise
        // SelectionChanged and rebuild a card for a game nobody chose.
        _restoringSelection = true;
        GameList.SelectedItem = null;
        _restoringSelection = false;

        ShowOverview();
    }

    private async Task ShowSelectedAsync()
    {
        // 🔴 **The card follows the game being looked at, not the list's selection.** An act can
        // take a game out of the filtered list — "Let me try anyway" under the Not moddable filter
        // does exactly that — and the redraw then found no selection and stopped, leaving the card
        // as it was before the click until somebody navigated away (2026-09-21). The list's
        // selection still wins when there is one: that is a click on another game.
        var game = GameList.SelectedItem is ListBoxItem { Tag: GameInstall listed } ? listed : _selected;
        if (game is null) return;

        // 🔴 **Where somebody scrolled to is a place they put themselves in.** This method is the
        // one redraw of the card and everything calls it, so every act — applying a setting,
        // changing the language, a version resolving in the background — threw the reader back to
        // the top. Reading the differences half way down the Set up tab and changing the language
        // meant scrolling down again to see the very line that had just changed.
        //
        // ⚠ Only on a redraw of the SAME card. A different game is a different page, and landing
        // on it half way down would be the tool remembering something nobody asked it to.
        var sameCard = _selected?.Path == game.Path && _shownReport is not null;
        var offset = sameCard ? DetailScroll.Offset : default;

        _selected = game;

        // 🔴 **A redraw of the card on screen swaps it in place** (user, 2026-09-21: « changer un
        // radio bouton rafraîchit tout l'onglet… ça casse complètement l'UX »). Every act on a card
        // comes back here — a radio, a checkbox, an install — and each one blanked the card, showed
        // the reading placeholder and replayed the page's arrival: a jump for a one-line change. The
        // card on screen now stays until the new one is built, then is replaced in one pass, with
        // no motion and the scroll kept. Blanking and the gear are for opening ANOTHER game.
        if (!sameCard)
        {
            ClearDetail();
            DetailPanel.Children.Add(new TextBlock { Text = ShownName(game), FontSize = 20, FontWeight = FontWeight.SemiBold });

            // 🔴 **The turning gear, not a grey word** (user, 2026-09-21: « on se demande pourquoi il
            // ne se passe rien »). The scan's gear, under the game's name, with what is being read as
            // its second line — the status mirrors into it (Status). Not the darkened veil: that one
            // holds the window during a write, and here the list must stay clickable.
            _scanGear = new SpinningGear($"Reading {game.Name}...", size: 48, stacked: true)
            {
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                Margin = new Avalonia.Thickness(0, 48, 0, 0),
            };
            DetailPanel.Children.Add(_scanGear);
        }

        Busy(true, $"Reading {game.Name}...");

        // 🔴 **Both at once.** One call for the whole library, and only the first selection pays
        // for it — but it used to be awaited BEFORE the report, and the report makes a call of its
        // own. Two waits end to end, on the one card somebody opens first, for two answers that
        // have nothing to say to each other.
        //
        // A failure is recorded rather than raised: not knowing one's role costs a line on a card,
        // and must never stand between someone and installing the mod.
        var lineages = _lineages.EnsureAsync(ApiTokenForLookups);
        // Each step said under the gear — only while this game is still the one being opened, so a
        // slow card left behind by a click elsewhere does not speak over the next one.
        var step = new Progress<string>(what => { if (ReferenceEquals(_selected, game)) Status(what); });
        var building = _inventory.BuildReportAsync(game, step: step);

        await Task.WhenAll(lineages, building);

        var report = await building;
        Busy(false, "Ready.");

        // The user may have clicked elsewhere while we were reading.
        if (!ReferenceEquals(_selected, game)) return;

        // Before anything on the card reads the preference — see SettleSetupWay and SettleHotkey.
        SettleSetupWay(game);
        SettleHotkey(report);

        // 🔴 **The row is re-read from the SAME report, here, for every caller.**
        //
        // Twenty-three places redraw the card after doing something — installing a loader,
        // removing a translation, adopting a loader — and eight of them also refreshed the row.
        // The other fifteen left it saying what was true before the click: update a loader from
        // the card and the list went on offering the update. Fixing them one by one would have
        // left the sixteenth to be found by somebody else.
        //
        // ⚠ It costs nothing: the report was just built, and SituationReader reads it rather than
        // the disk. RereadAsync still exists for the other direction — a game that changed while
        // nobody was looking, where there is no report to reuse.
        RefreshRowFrom(report);

        RenderReport(report, inPlace: sameCard);

        // ⚠ Posted, and at Loaded: the content has only just been added, so it has no height yet
        // and an offset set now would be clamped straight back to zero.
        if (offset != default)
        {
            Dispatcher.UIThread.Post(() => DetailScroll.Offset = offset,
                                     DispatcherPriority.Loaded);
        }
    }

    /// <summary>Puts what a freshly built report says onto this game's row in the list.</summary>
    private void RefreshRowFrom(GameReport report)
    {
        var game = report.Game;

        var waiting = _lineages.Known
            ? report.MyPosition?.BranchesWithWork ?? report.MyPosition?.BranchesCount
            : null;

        _situations[game.Path] = SituationReader.Read(
            report, _settings.ResolveTargetLanguage(),
            onlineChecked: report.OnlineChecked || !_settings.Current.OnlineMode,
            branchesWaiting: waiting,
            signedInAs: _settings.Current.ApiUser);

        // 🔴 **The account and the lineage too, and they were simply missing here.** This report was
        // built from the disk and from the site moments ago and carries both — while the two
        // collections the ROW draws from were left on an older reading. That is the third place the
        // same omission was made, and the reason a corner went on naming a previous account beside
        // a card already showing the current one.
        if (report.SiteAccount.User is not null) _accounts[game.Path] = report.SiteAccount;
        else _accounts.Remove(game.Path);
        if (report.ConfirmedGame is { } confirmedGame) _confirmedNames[game.Path] = confirmedGame.Title;
        else _confirmedNames.Remove(game.Path);

        if (report.MyPosition is not null) _mine.Add(game.Path); else _mine.Remove(game.Path);

        // ⚠ And the Play mark, the fourth collection the row reads — missed the same way: taking a
        // translation in another language changed the flag in the bar at the bottom (drawn from
        // this report) and left the row's flag on the previous language.
        _playStates[game.Path] = PlayStateOf(report);

        if (_rows.TryGetValue(game.Path, out var row) && row.Item.Tag is GameInstall shown)
        {
            var facts = FactsFor(game);
            row.Item.Content = BuildRowContent(shown, facts);
            MarkRunning(row.Item, facts);
            _rows[game.Path] = (facts, row.Item);
        }
    }

    /// <summary>
    /// The card last drawn, so switching tabs can redraw a page without building a report again.
    ///
    /// ⚠ Cleared with the card — see <see cref="ClearDetail"/>. Held beyond it, a tab click on the
    /// overview, or after a game was forgotten, would redraw a page about a game nobody is looking
    /// at.
    /// </summary>
    private GameReport? _shownReport;

    /// <param name="inPlace">
    /// The same card drawn again after an act on it: replaced without the page's arrival, and
    /// without moving the scroll — see ShowSelectedAsync.
    /// </param>
    private void RenderReport(GameReport report, bool inPlace = false)
    {
        using var stall = UiStalls.Doing("RenderReport");
        var game = report.Game;
        ClearDetail();

        _shownReport = report;

        // Back to filling the panel from the top: a report is a document, and a centred document
        // that grows past the viewport starts scrolled to its middle.
        DetailPanel.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
        DetailPanel.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top;
        DetailPanel.MaxWidth = double.PositiveInfinity;

        // The strip above belongs to the overview: it answers questions about this program, and a
        // game's card is not the place to be asked them. Its row collapses, so the card gets the
        // height back rather than keeping an empty band.
        OverviewTop.IsVisible = false;

        // 🔴 **Everything from here to the rail is the FRAME, and it does not scroll.** It is what
        // both tabs share and neither owns: the way back, the game's name, a notice true of the
        // whole card, and the tabs themselves. Kept in the scroller it went out of view three
        // screens into "Set up" — leaving nothing on screen to say which tab one was in, or to
        // offer the other — and it was thrown away and rebuilt on every tab click.
        CardHead.IsVisible = true;

        CardHead.Children.Add(BackToOverview(report));
        CardHead.Children.Add(Header(report));

        // 🔴 **Above the tabs, and the same banner the overview shows.** Nothing can be set up in
        // any game until this is answered, and the only place saying so was the band at the very
        // bottom of the card. Somebody who walked past it on the overview then met a greyed
        // OneClick with the reason a screen-height below the eye — no way forward, and the honest
        // conclusion is that the program does not work.
        //
        // ⚠ Not a second wording. It is the notice from the overview, repeated verbatim: seeing the
        // same sentence again is recognising it, seeing a new one is being told a new thing.
        //
        // ⚠ Above the tabs rather than inside one, because it is true of both halves and of every
        // game — reading goes top to bottom, and this is the first thing there is to say.
        //
        // ⚠ And only while it blocks THIS game. Unticking the box answers the question for this
        // game, so the banner would be telling somebody to go and decide something they have just
        // decided — above a OneClick that is lit and ready. On the overview it stays unconditional:
        // there it is a fact about the tool, not a refusal about one game.
        if (!_settings.Current.Reviewed && NeedsModDefaults(report))
            CardHead.Children.Add(WhatGoesIntoGames()!);

        if (BeTheFirstBanner(report) is { } invitation) CardHead.Children.Add(invitation);

        // A blocker belongs to both halves: "this game cannot be modded" IS the answer somebody
        // came for, and hiding it behind a tab would let Home offer a translation for a game that
        // can never run one.
        foreach (var blocker in report.Blockers)
            CardHead.Children.Add(Callout(blocker, Tone.Error));

        // ⚠ **Last in the frame, and that is the whole point of a rail.** It is the line the pages
        // hang from, so nothing of the frame may come between it and the page it introduces.
        // Placed after the technical card once, the tabs sat below a screenful of paths and engine
        // versions — somebody had to scroll to discover the card even had two halves.
        CardHead.Children.Add(TabStrip(report));

        // ⚠ Settled BEFORE the tabs split, and it used to live in the Setup branch alone. The bar
        // reads it, and the bar now exists on Home too: left where it was, a game opened on Home
        // would have been offered the answer computed for whichever game was looked at last.
        //
        // ⚠ **TranslationWaiting, not PickTranslation** — the one place that answers "what would go
        // into this game and is not there". It is silent once the game runs that very translation,
        // even with the server ahead: bringing a newer copy of the file already here is the
        // workbench's act, weighed against what was never uploaded, and an install option that did
        // it too was a second way to the same write.
        var offer = TranslationOffers.For(report, TranslationWaiting(report));

        // ⚠ **Naming one IS asking for it**, so a pending choice ticks the box whatever the stored
        // answer says. The translations window used to obtain this by writing InstallTranslation to
        // disk as it selected — which then stayed true for every later launch, on a game where
        // nobody had asked for anything.
        _takeTranslation = TranslationOffers.StartsTicked(offer,
            named: ChosenTranslation(report.Game.Path) is not null,
            storedYes: _preferences.Read(report.Game.Path).InstallTranslation);

        ShowTabBody(report, inPlace);

        // ⚠ The bar belongs to EVERY tab, where it used to be written into each branch — and was
        // for a while missing from Home, on the argument that Home offers one way forward at a
        // time. What settles it is Play: wanting to start the game has nothing to do with which tab
        // is open. A bar that appears and disappears between tabs also changes the height of the
        // content on every switch.
        //
        // The competition that argument feared is real, and it is answered in GameHome: while this
        // bar has something to do, the buttons in the body drop to the outlined register.
        ShowActionBar(report);
    }

    /// <summary>
    /// Puts one page into the scroller, and nothing else.
    ///
    /// 🔴 **This is what a tab click costs now, and it used to cost a rebuilt card.** Switching
    /// tabs called ShowSelectedAsync, which asks the site for a fresh report and then draws the
    /// whole thing again — so a change concerning only what sits under the rail threw away the
    /// name, the banner and the rail itself, after a network round trip. The frame is untouched
    /// here: it belongs to the game, not to the page.
    ///
    /// ⚠ Back to the top, deliberately. Another page is another document, and landing half way down
    /// it because that is where the previous one was left is the tool remembering something nobody
    /// asked it to. The offset is only ever restored for a redraw of the SAME page — see
    /// ShowSelectedAsync.
    ///
    /// ⚠ _takeTranslation is NOT recomputed here: it is the answer somebody may have ticked, and
    /// working out the safe default again on a tab click would untick it under their hand. It is
    /// settled in RenderReport and nowhere else, which is what its own note says.
    /// </summary>
    private void ShowTabBody(GameReport report, bool inPlace = false)
    {
        DetailPanel.Children.Clear();

        foreach (var control in PageFor(_gameTab, report).Body(report))
            DetailPanel.Children.Add(control);

        // The same page after an act on it: where the reader is stays, and nothing arrives.
        if (inPlace) return;

        DetailScroll.Offset = default;

        // The page arrives rather than appearing — the same motion the game list plays when its
        // filter changes, because it says the same thing: what you were looking at has been
        // replaced. See Motion.Arrive, which holds the durations and the reasoning.
        Motion.Arrive(DetailPanel);
    }

    /// <summary>
    /// The Set up half: what this game is made of, and the three things that can be installed in it.
    /// </summary>
    private IEnumerable<Control> GameSetup(GameReport report)
    {
        // ⚠ Paths, engine version, architecture: the technical answer, and it opens the SET UP
        // half rather than the card. It was the first thing on every game — before knowing whether
        // a translation even existed — which is the wrong first question for almost everybody.
        yield return Card(Facts(report));

        foreach (var warning in report.Warnings)
            yield return Callout(warning, Tone.Warning);

        // ⚠ Only on a game that lacks .NET libraries, or where ours still sit — anywhere else it
        // would be a card saying nothing. First of the three because it comes first: without it,
        // neither the mod nor (on the most stripped games) the loader can start.
        if (report.RuntimeLibraries.Relevant) yield return Card(CompatibilitySection(report));

        // Three cards for three subjects, where there used to be one called "Actions".
        //
        // The loader and the mod are published by different people on different days and are
        // installed by separate steps; folding them into one block meant their versions could not
        // both be shown, and the single button had to pretend they moved together. Each card now
        // carries its own version, its own verb, and nothing that belongs to the other.
        yield return Card(LoaderSection(report));
        yield return Card(ModSection(report));
        yield return Card(Translations(report));
    }

    /// <summary>
    /// The answer somebody came for, before any machinery: what this game has, what exists for it,
    /// and the one thing to do next.
    /// </summary>
    private IEnumerable<Control> GameHome(GameReport report)
    {
        var target = _settings.ResolveTargetLanguage();

        // 🔴 **Who published what this game runs — named, never "yours".** This read
        // MyTranslationHere, which answers a deliberately different question: does the account THIS
        // GAME is signed in as own the translation. True on a game somebody else set up, so the
        // card said "your own translation" to a reader who has nothing to do with it — a possessive
        // whose referent is a different person, on a machine that legitimately carries several
        // people's games. The test the naming rule gives: replace it with a proper noun; if you
        // cannot say which one to write, the possessive is false. Here we can.
        var installedBy = report.MatchingOnline?.Author;
        var mine = People.IsYou(installedBy, _settings.Current.ApiUser);

        // ⚠ ONE filled button on screen at a time, and the bar has first claim on it: it is the
        // fixed place, in the same spot on both tabs, and what it runs is the whole job rather
        // than a step of it. These open a list to choose from — a refinement of what one click
        // would take by itself — so they step down to the outlined register while there is
        // anything for that click to do.
        //
        // Not a constant: on a game with nothing left to install, choosing a translation IS the
        // act of this screen, and it takes the fill back. Same reading either way — the loudest
        // thing on the card is the thing to do next.
        var barActs = OneClickSteps(report, EffectivePreference(report)).Any();
        var bodyLead = barActs ? "" : "primary";

        var inMyLanguage = report.OnlineTranslations
            .Where(t => Languages.Matches(t.TargetLanguage, target))
            .ToList();

        var elsewhere = report.OnlineTranslations.Count - inMyLanguage.Count;

        // ── What this game carries right now ──────────────────────────────────────────────────
        if (report.LocalTranslation is { } local)
        {
            var body = new StackPanel { Spacing = 4 };

            // The translation switch sits top-right — a quick action here, written on the click.
            body.Children.Add(WithTranslationSwitch(new TextBlock
            {
                // ⚠ Three answers, not two. Naming the author is what a reader needs before doing
                // anything here, and it is the one the card never gave: "already has a translation
                // installed" said nothing about whose it was, so somebody had to open the game to
                // find out. The last case stays for a translation nobody published — there is
                // genuinely no name to write.
                Text = mine
                    ? "This game is running your own translation."
                    : installedBy is { Length: > 0 }
                        ? $"This game is running {People.Mention(installedBy)}'s translation."
                        : "This game already has a translation installed.",
                FontSize = 13,
                FontWeight = FontWeight.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("TextPrimary"),
            }, report, quick: true));

            // ⚠ The measured figure when there is one, and the mod's counter only otherwise. That
            // counter describes what the MOD did — a file edited from a browser or by hand carries
            // a number that stopped describing it. Silent when neither can be trusted: a count
            // nobody can vouch for is worse than none.
            var unpublished = Unpublished(report);

            var detail = local.EntryCount < 0
                ? "The file could not be read."
                : $"{local.EntryCount} lines"
                  + (unpublished > 0 ? $", {unpublished} not published" : "");

            // 🔴 **The languages, on the line the eye lands on after the opening sentence.** This
            // card named the author, the size and the standing of the file and never said what it
            // translates into — the pair was drawn further down and only for a translation somebody
            // had published. A file this game is building is exactly the one whose target somebody
            // needs to check.
            //
            // ⚠ On the size line rather than on one of its own: they are two halves of "what is
            // this file", and the community entries below read the same way — pair, then size.
            //
            // An unreadable file gets the sentence alone: its languages are a claim about a file we
            // could not open, and the pair would read as a fact measured in it.
            body.Children.Add(local.EntryCount < 0
                ? new TextBlock
                {
                    Text = detail,
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = Brush("TextSecondary"),
                }
                : WithSiteLink(TranslationLanguages(report, after: "· " + detail), report));

            // What it is made of, whose it is, and what can be done with it — the three questions
            // this tab exists for, and none of them was answered here.
            foreach (var control in TranslationMakeup(report, local)) body.Children.Add(control);
            foreach (var control in LineageNotes(report)) body.Children.Add(control);
            foreach (var control in TranslationWorkbench(report, heading: false)) body.Children.Add(control);

            // Translations switched off in the game: the card dims (user, 2026-09-25) — everything
            // but its first line, which carries the switch that turns them back on. Dimmed, not
            // disabled: what is below still works, it is simply not what the game will show.
            if (!GameConfig(report).ShowsTranslation)
            {
                foreach (var child in body.Children.Skip(1)) child.Opacity = 0.45;
            }

            yield return Card(body);
        }
        else
        {
            // 🔴 **The way back, on the tab people actually open.** Everything above lives inside
            // "this game holds a translation", so removing one took the whole card away — and with
            // it the only door to the copies that removal had just taken. Set up still showed it,
            // but nobody goes to Set up to undo something they did here.
            //
            // ⚠ Only when there IS something to put back: a door to an empty room is worse than no
            // door, and with no translation there is nothing to back up either.
            var loaderId = report.InstalledLoader?.Id ?? report.RecommendedLoader?.Id;
            var descriptor = _catalog.Loaders.FirstOrDefault(l => l.Id == loaderId);

            if (descriptor is not null)
            {
                var kept = TranslationBackupStore.List(report.Game.Path, descriptor);

                if (kept.Count > 0)
                {
                    var standing = ServerIdentity.For(_settings.Current, report.SiteAccount,
                                                      BuildInfo.ApiBaseUrl);

                    var body = new StackPanel { Spacing = 4 };

                    body.Children.Add(new TextBlock
                    {
                        Text = "This game has no translation.",
                        FontSize = 13,
                        FontWeight = FontWeight.SemiBold,
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = Brush("TextPrimary"),
                    });

                    body.Children.Add(new TextBlock
                    {
                        // ⚠ "backup", the word the window, the folder and the button next to this
                        // line already use. "copy" was a second word for one thing, and the reader
                        // had to work out on their own that the two meant the same.
                        Text = kept.Count == 1
                            ? "1 backup available. You can restore it."
                            : $"{kept.Count} backups available. You can restore one.",
                        FontSize = 12,
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = Brush("TextSecondary"),
                    });

                    var row = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 8,
                        Margin = new Avalonia.Thickness(0, 6, 0, 0),
                    };

                    row.Children.Add(BackupsButton(report, descriptor, standing, kept));
                    body.Children.Add(row);

                    yield return Card(body);
                }
            }
        }

        // ── What exists for this game ─────────────────────────────────────────────────────────
        //
        // ⚠ Built on WHAT EXISTS, never on what is missing from one language. The first version
        // announced "no translation exists in <your language>" — which, next to a card saying the
        // game was running one, read as a plain lie. It was worse than wrong: the language it
        // judged against is resolved from the system when set to "auto", so a locale we fail to
        // read turns into a denial about a translation sitting right there.
        //
        // Only one fact here cannot be misread: whether anything is published at all. Everything
        // else is stated as a list of what there IS, per language.
        var question = new StackPanel { Spacing = 4 };

        if (report.OnlineTranslations.Count == 0)
        {
            // ⚠ Said by NothingPublishedYet below, and nowhere else. A heading here read "Nothing
            // has been published for this game yet" and that method then added "No translation has
            // been published for this game yet" — one fact, twice, three lines apart, in two
            // wordings. The card above says it a third time in its own register.
        }
        else
        {
            // ⚠ The same block as Set up, with the flags — see CommunityPublished. It was written
            // out here in plain names, and worded differently over there for the same fact.
            foreach (var line in CommunityPublished(report, target)) question.Children.Add(line);
        }

        if (report.OnlineTranslations.Count > 0)
        {
            // Two buttons rather than a language picker: the app already has one at the top, and a
            // second would be two places to set the same thing. These open the SAME list, filtered
            // differently — the everyday case first, the wider net beside it.
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Margin = new Avalonia.Thickness(0, 6, 0, 0),
            };

            // 🔴 **The language this game RUNS is a second answer, not a replacement for yours.**
            // The window opens on the installed translation's language unless told otherwise, so a
            // game running an English translation opened on English under a button reading "Choose
            // one in French". Choosing another language for one game is a deliberate act — those
            // are the ones somebody wants to see again — and it does not cancel the default.
            //
            // ⚠ Two buttons only when the two differ, and the game's own comes first: this card is
            // about this game. When they are the same there is one answer and one button.
            var loaderHere = report.InstalledLoader?.Id ?? report.RecommendedLoader?.Id;
            var here = _catalog.Loaders.FirstOrDefault(l => l.Id == loaderHere);

            var gameLanguage = report.MatchingOnline?.TargetLanguage
                               ?? (here is null
                                   ? null
                                   : LocalTranslationProbe.ReadTargetLanguage(report.Game.Path, here));

            var myLanguage = Languages.NameOf(target);

            var elsewhereInGameLanguage = gameLanguage is { Length: > 0 }
                                          && !Languages.Matches(gameLanguage, target)
                                          && report.OnlineTranslations.Any(
                                              t => Languages.Matches(t.TargetLanguage, gameLanguage));

            if (elsewhereInGameLanguage)
            {
                var itsOwn = new Button
                {
                    Content = $"Choose one in {gameLanguage}",
                    FontSize = 12,
                    Classes = { bodyLead },
                };

                itsOwn.Click += async (_, _) =>
                    await OpenTranslationsAsync(report, openWith: gameLanguage);

                buttons.Children.Add(itsOwn);
            }

            if (inMyLanguage.Count > 0)
            {
                var mineFirst = new Button
                {
                    Content = $"Choose one in {myLanguage}",
                    FontSize = 12,

                    // Second when this game already runs another language: that one is the state
                    // in front of the reader, and one filled button per row.
                    Classes = { elsewhereInGameLanguage ? "" : bodyLead },
                };

                // ⚠ Named, never left to the window: saying a language on a button and letting the
                // window pick a different one is the defect this whole block answers.
                mineFirst.Click += async (_, _) => await OpenTranslationsAsync(report, openWith: myLanguage);
                buttons.Children.Add(mineFirst);
            }

            if (elsewhere > 0)
            {
                var anyLanguage = new Button
                {
                    Content = inMyLanguage.Count > 0 ? "All languages" : "See all translations",
                    FontSize = 12,

                    // Second of the two, so it never leads: the wider net is the fallback, and
                    // it only carries the lead when it is the only button here.
                    Classes = { inMyLanguage.Count > 0 ? "" : bodyLead },
                };

                anyLanguage.Click += async (_, _) => await OpenTranslationsAsync(report, anyLanguage: true);
                buttons.Children.Add(anyLanguage);
            }

            // 🔴 **Applying sits in the SAME box as choosing, pushed to the right.**
            //
            // A choice made here that could only be carried out on the other tab left people
            // unable to say what was applied and what was merely picked: the card went on
            // describing the old translation, and the only control that mentioned the new one was
            // a tick-box in the one-click, under Set up. Choose and apply are two halves of one
            // gesture, so they share a line — the choice on the left where it is made, the
            // consequence on the right where a reader looks for the verb.
            // ⚠ **Above the buttons, not under them.** What is waiting has to be readable BEFORE
            // the verb that acts on it: a reader whose eye lands on "Apply (1)" and has to look
            // below to learn what it applies has already been asked to press something unnamed.
            if (PendingTranslationNote(report) is { } waitingNote) question.Children.Add(waitingNote);

            var choiceRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };

            Grid.SetColumn(buttons, 0);
            choiceRow.Children.Add(buttons);

            if (PendingTranslationActions(report) is { } waiting)
            {
                Grid.SetColumn(waiting, 2);
                choiceRow.Children.Add(waiting);
            }

            question.Children.Add(choiceRow);

        }
        else
        {
            // ⚠ The same words as the other tab, from one place. They were written twice, in two
            // registers, for a fact that does not change with the tab it is read on.
            foreach (var control in NothingPublishedYet(report)) question.Children.Add(control);
        }

        // ⚠ No card when there is nothing to put in one. On a refused game with nothing published,
        // everything above declines to speak — and a Card() around an empty panel is not nothing,
        // it is a bordered box with a blank inside, which reads as a defect rather than as silence.
        if (question.Children.Count > 0) yield return Card(question);

        // ── What setting this game up would actually produce ──────────────────────────────────
        //
        // 🔴 **The one-click was offered with nothing behind it, and said nothing about that.** On
        // a game with no published translation, with Mod defaults set to take community work and
        // no translator configured, "OneClick Set Up this Game" installs the loader, the mod and
        // the defaults — real work, correctly offered — and then the game runs with nothing to
        // read. The card described what the mod CAN do and never joined the two facts.
        //
        // ⚠ **A warning, not an error.** Nothing is wrong and nothing is refused: playing with
        // what the community publishes is the ordinary way to use this, and the capture and the
        // in-game editor still work. What changes is what pressing the button will get you, which
        // is exactly what the warning tone is for elsewhere in this window.
        //
        // ⚠ And it carries the way out. Saying "there is nothing to translate with" without the
        // door to set one up is the dead end this project refuses everywhere else.
        // ⚠ **Only where setting the game up is possible at all.** On a game that cannot take the
        // mod — a stripped runtime, an anti-cheat, a refusal already stated in red at the top of
        // this card — Mod defaults changes nothing, and offering it is a second voice saying
        // something about a game whose answer is already no. This warning is for a game that WOULD
        // work and has nothing to work with.
        // ⚠ What THIS game is translated with — its own settings, what it holds, Mod defaults last
        // (SettingsFor) — never Mod defaults alone: a game set to "Captures only" on Set up was told
        // Mod defaults had nothing to translate it with (2026-09-28).
        var effective = EffectivePreference(report);
        if (report.Game.IsModdable
            && report.Blockers.Count == 0
            && report.OnlineTranslations.Count == 0
            && TranslationBackendLabel(SettingsFor(report, effective)) is null)
        {
            // Named after where the answer lives: Mod defaults, or this game's own settings.
            var followsDefaults = effective.UsesModDefaults(GameConfig(report));

            var empty = new StackPanel { Spacing = 4 };

            empty.Children.Add(new TextBlock
            {
                Text = "There is nothing to translate this game with yet.",
                FontSize = 13,
                FontWeight = FontWeight.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("TextPrimary"),
            });

            empty.Children.Add(new TextBlock
            {
                // ⚠ Same order as the banner and the picker: what costs nothing first. An AI on
                // the machine is the short road when the machine allows it; writing the lines
                // yourself always works.
                Text = followsDefaults
                    ? "Mod defaults is set to \"Community translations only\", and this game has "
                      + "none. Choose a local AI (free if your computer can run one), or \"Captures "
                      + "only\" to write the translations yourself in UGT Mod."
                    : "This game is set to \"Community translations only\", and has none. On Set up, "
                      + "choose a local AI (free if your computer can run one), or \"Captures only\" "
                      + "to write the translations yourself in UGT Mod.",
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("TextSecondary"),
            });

            var open = new Button
            {
                Content = "Open Mod defaults",
                FontSize = 12,
                Margin = new Avalonia.Thickness(0, 6, 0, 0),
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
            };

            ToolTip.SetTip(open, "Choose how games are translated: local AI, or Google or DeepL "
                                 + "with your key. Applies to every game that uses Mod defaults.");

            open.Click += async (_, _) => await OpenSettingsAsync();

            // Mod defaults' door only where Mod defaults decides; otherwise the answer is on the
            // Set up tab, named in the sentence and right above this card.
            if (followsDefaults) empty.Children.Add(open);

            yield return Callout(empty, Tone.Warning);
        }

        // ── Mine, published, and not the one running here ─────────────────────────────────────
        //
        // The case that had nowhere to appear: a translation of yours sits on the site for this
        // game while the file installed belongs to somebody else's lineage. Both are legitimate —
        // testing another one is ordinary — but nothing said the first still existed, so it looked
        // lost. AccountLineages knows every lineage the account holds; nobody was asking it.
        foreach (var control in MyOtherTranslations(report)) yield return control;

        // ── Chosen, not yet in the game ───────────────────────────────────────────────────────
        //
        // 🔴 **A choice that leaves no trace is a choice nobody can trust.** Picking a translation
        // in the list wrote a preference and said "the game's card is where you install it" — a
        // sentence that names no card, no button and no next step. Coming back here, the card went
        // on describing the OLD translation, with nothing pending, nothing to apply and nothing to
        // undo. The only control that mentioned it was a tick-box in the one-click, and only on
        // the other tab.
        //
        // ⚠ It reads Apply (1) because that is what every pending change in this program reads,
        // and being told twice in two different shapes is how somebody ends up unsure which one
        // counts. Undo sits beside it: a choice one cannot take back is not a choice, it is a
        // commitment made by accident.
        //
        // Both live in the box above, beside the buttons that make the choice — see the grid in
        // PendingTranslationActions.

        // ── The one thing to do next ──────────────────────────────────────────────────────────
        //
        // ⚠ **Nothing is next on a game that cannot take the mod.** The refusal is already stated
        // in red at the top of this card; following it with "Needs the mod loader and the mod." and
        // a lit "Set this game up" is a task list for work this program has just said it will not
        // do — the same fault as the warning above, and it reads as a program contradicting itself.
        //
        // ⚠ Nobody is stranded by its absence: the tab strip is above, and Set up is where a
        // verdict that can be overridden is argued (see ModdabilityProbe.CanBeOverridden).
        if (!report.Game.IsModdable || report.Blockers.Count > 0) yield break;

        var next = new StackPanel { Spacing = 6 };
        var installed = report.InstalledPluginVersion is not null;

        // What Set up would have to do, said here rather than found there. "Up to date" is worth
        // as much as a pending update: it is the answer to "do I need to go and look".
        var pending = new List<string>();
        // ⚠ Same two words as the rest of this card: "Needs the loader and the mod" left the
        // reader to work out that the two are different things.
        if (report.InstalledLoader is null) pending.Add("the mod loader");
        else if (report.LoaderUpdateOffered) pending.Add("a newer loader");

        // ⚠ A newer loader we may NOT touch is still worth knowing about, and this tab said
        // nothing at all: the row now announces it, and somebody arriving here found a card
        // claiming everything was up to date. Said as a fact with the way out, not as a task —
        // the permission is a per-game answer, and Set up is where it is given.
        var loaderTheirs = !report.LoaderUpdateOffered
                           && report.InstalledLoader is { InstalledByUs: false }
                           && report.LoaderStanding is { UpdateAvailable: true };

        if (!installed) pending.Add("UGT Mod");
        else if (report.PluginStanding is { UpdateAvailable: true }) pending.Add("a newer UGT Mod");

        next.Children.Add(new TextBlock
        {
            // ⚠ "mod loader", the same two words the line below uses and the same the game list
            // uses. "The loader" alone assumed the reader knows which loader is meant, and the two
            // lines of this card were then naming one thing two ways.
            Text = pending.Count == 0
                ? (loaderTheirs
                    ? "UGT Mod is installed and up to date."
                    : "The mod loader and UGT Mod are installed and up to date.")
                : $"Needs {string.Join(" and ", pending)}.",
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush(pending.Count == 0 && !loaderTheirs ? "StatusSuccess" : "TextSecondary"),
        });

        if (loaderTheirs && report.LoaderStanding is { } theirs)
        {
            // 🔴 **Say WHAT this is about, right after a line that said the mod is fine.**
            //
            // It opened on the loader's own name — "BepInEx 6 (IL2CPP) 6.0.0-be.755 → …" — under
            // "The mod is installed and up to date." Anyone who does not already know that BepInEx
            // is the thing loading mods reads two sentences contradicting each other about the
            // same object. Naming the category costs two words and removes the whole ambiguity.
            //
            // ⚠ "from here" is gone too: a deictic pointing at nothing (this window? this
            // machine?). The thing that did or did not install it has a name, and it is the same
            // name the game list uses — see SituationReader, "not managed by UGT".
            next.Children.Add(new TextBlock
            {
                Text = $"Mod loader update: {report.InstalledLoader!.Display} {theirs.Installed} → "
                     + $"{theirs.Available}. It was not installed by UGT Manager, so allow the "
                     + "update first, in the Set up tab.",
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("StatusInfo"),
            });
        }

        var go = new Button
        {
            Content = installed ? "Manage this game" : "Set this game up",
            FontSize = 12,
            Classes = { "primary" },
            HorizontalAlignment = HorizontalAlignment.Left,
        };

        go.Click += async (_, _) =>
        {
            _gameTab = GameTab.Setup;
            await ShowSelectedAsync();
        };

        next.Children.Add(go);
        yield return Card(next);
    }

    /// <summary>
    /// Translations this account published for THIS game that are not the one installed.
    ///
    /// ⚠ Reads the account's lineages, never infers them. And it is deliberately silent when the
    /// answer is unknown — signed out, offline, or a site too old to report roles — because
    /// "you have none" and "we could not ask" must not look alike on a screen about someone's own
    /// work.
    /// </summary>
    private IEnumerable<Control> MyOtherTranslations(GameReport report)
    {
        var installedUuid = report.LocalTranslation?.Uuid;

        // The account THIS GAME uses, as everywhere else on this card: one machine can carry
        // several, and judging with the tool's own would claim a stranger's work.
        var descriptor = InstalledDescriptor(report);
        var account = GameConfigWriter.InGameValue(
            report.Game.Path, descriptor, GameConfigWriter.ApiUserKey);

        if (string.IsNullOrWhiteSpace(account)) yield break;

        var mine = report.OnlineTranslations
            .Where(t => string.Equals(t.Author, account, StringComparison.OrdinalIgnoreCase))
            .Where(t => !string.Equals(t.Uuid, installedUuid, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (mine.Count == 0) yield break;

        var body = new StackPanel { Spacing = 4 };

        body.Children.Add(new TextBlock
        {
            Text = mine.Count == 1
                ? "You have published a translation for this game."
                : $"You have published {mine.Count} translations for this game.",
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush("TextPrimary"),
        });

        foreach (var owned in mine)
        {
            // The flags lead, then the same sentence in words. ⚠ Both, not one or the other: a
            // flag is faster to scan and cannot always name the language on its own — ten Indian
            // languages share one — so the words stay and the pictures are added in front.
            var pair = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                VerticalAlignment = VerticalAlignment.Center,
            };

            pair.Children.Add(LanguageMark.Named(owned.SourceLanguage));
            pair.Children.Add(new TextBlock
            {
                Text = "→",
                FontSize = 12,
                Foreground = Brush("TextMuted"),
                VerticalAlignment = VerticalAlignment.Center,
            });
            pair.Children.Add(LanguageMark.Named(owned.TargetLanguage));

            pair.Children.Add(new TextBlock
            {
                Text = $"· {owned.LineCount} lines",
                FontSize = 12,
                Foreground = Brush("TextSecondary"),
                VerticalAlignment = VerticalAlignment.Center,
            });

            body.Children.Add(pair);
        }

        body.Children.Add(new TextBlock
        {
            Text = installedUuid is null
                ? "This game has no translation file yet."
                : "This game uses a different translation. Yours is still on UGT Website.",
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush("TextMuted"),
        });

        // 🔴 **A THIRD door to TakeSelectedTranslationAsync, and it had neither the mark nor the
        // guard.** That method carries no account check of its own — every caller's BUTTON holds
        // it, which is what the workbench's Apply says in as many words two hundred lines below:
        // "Taking a translation OVERWRITES this game's file, so it obeys the account rule."
        //
        // This one replaces the very same file with only "the game is not running" in front of it,
        // so on a game set up under somebody else's account it stayed live while Apply, Edit,
        // Merge, Publish and Remove were all greyed. Same family as the two doors of 2026-07-26:
        // sharing the function is not sharing the act, and the conditions live with the control.
        //
        // ⚠ The guard applies to the SINGLE case only. With several, this button opens the list and
        // writes nothing — greying it would block looking, which nothing here has any reason to do.
        var standing = ServerIdentity.For(_settings.Current, report.SiteAccount, BuildInfo.ApiBaseUrl);
        var mayTake = !_running.IsRunning(report.Game) && standing.CanWriteLocally;

        // ⚠ Marked, like every other action that puts a file into a game. Local: this restores the
        // published translation onto this machine, and the site keeps whatever it held.
        var take = mine.Count == 1
            ? ScopeMark.Marked(EditSide.Local, "Restore my published translation", mayTake)
            : new Button
            {
                Content = "Choose which one to install",
                FontSize = 12,
                IsEnabled = !_running.IsRunning(report.Game),
            };

        take.HorizontalAlignment = HorizontalAlignment.Left;
        take.Margin = new Avalonia.Thickness(0, 4, 0, 0);

        // No greyed control without words — the rule this program holds everywhere.
        if (mine.Count == 1 && !mayTake)
        {
            ToolTip.SetTip(take, _running.IsRunning(report.Game)
                ? GameWrites.RunningRefusal
                : standing.Reason);
        }

        take.Click += async (_, _) =>
        {
            // More than one: the choice needs what separates them, which is the list's job.
            if (mine.Count > 1)
            {
                await OpenTranslationsAsync(report);
                return;
            }

            // ⚠ Held for the session like any other answer given before an act — see
            // _pendingTranslation. Written to disk it would go on asking to be restored long after
            // it had been, on every launch.
            _pendingTranslation[report.Game.Path] = mine[0].Id;

            // Selected, then acted on through the same path as any other translation — including
            // the warnings, because putting mine back still replaces what is there.
            if (report.InstalledPluginVersion is null)
            {
                _gameTab = GameTab.Setup;
                await ShowSelectedAsync();
                return;
            }

            var replacing = TranslationOffers.For(report, mine[0])
                is TranslationOffer.ReplacesWork or TranslationOffer.ReplacesChoice;

            await TakeSelectedTranslationAsync(report, mine[0], replacing);
        };

        body.Children.Add(take);
        yield return Callout(body, Tone.Info);
    }

    /// <summary>
    /// The translation this game would receive and has not got — chosen from the list, or proposed
    /// by ranking — and null when there is nothing to put there.
    ///
    /// 🔴 **Proposals count too, and that is a change.** It used to answer for deliberate choices
    /// only, which meant the OTHER tab needed a second button for the proposed one — a second door
    /// to <see cref="TakeSelectedTranslationAsync"/>, with its own label and its own guards, and it
    /// was the door that had no account check. One act, one entry point: the difference between a
    /// choice and a proposal belongs in the WORDS, not in a separate control.
    ///
    /// 🔴 **Silent when this game already runs that very translation**, whether or not the server
    /// has moved since. Bringing down a newer version of the file already here is the workbench's
    /// act — "Download the update…" (DownloadUpdateLabel), which weighs the merge and carries its
    /// own scope mark.
    /// Offering it here as well put two buttons three inches apart doing one thing.
    /// </summary>
    /// ⚠ The rule itself lives in <see cref="TranslationChoice"/>, where it can be checked. What
    /// belongs here is only where its three answers come FROM — and getting that wrong is what the
    /// separation is for: the intention is held for the session, the installed id is read off disk,
    /// and the two used to be the same field.
    private OnlineTranslation? TranslationWaiting(GameReport report) =>
        TranslationChoice.Waiting(
            report,
            _settings.ResolveTargetLanguage(),
            chosen: ChosenTranslation(report.Game.Path),
            installed: _preferences.Read(report.Game.Path).InstalledTranslationId,
            ownBranch: OwnBranch(report));

    /// <summary>
    /// The signed-in account's own branch of this game's lineage, as a translation the game can
    /// receive — the one "Select your contribution" names in the translations window. Null when the
    /// account leads the lineage, holds none of it, or its lineages are not known yet.
    ///
    /// ⚠ The game's own lineage first (its local file), then any lineage the game's list shows: a
    /// game with no file yet can still be given somebody's contribution to a published Main.
    /// </summary>
    private OnlineTranslation? OwnBranch(GameReport report)
    {
        var account = _settings.Current.ApiUser;

        if (_lineages.For(report.LocalTranslation?.Uuid)?.AsOwnBranch(account) is { } held) return held;

        foreach (var listed in report.OnlineTranslations)
            if (_lineages.For(listed.Uuid)?.AsOwnBranch(account) is { } branch) return branch;

        return null;
    }

    /// <summary>Whether the waiting translation was named by somebody, rather than ranked for them.</summary>
    private bool WasChosenDeliberately(GameReport report, OnlineTranslation picked) =>
        ChosenTranslation(report.Game.Path) == picked.Id;

    /// <summary>
    /// Apply and Undo, for the right-hand side of the line where translations are chosen.
    ///
    /// ⚠ It reads Apply (1) because that is what every pending change in this program reads. Two
    /// shapes for the same idea is how somebody ends up unsure which one counts. And Undo sits
    /// beside it: a choice one cannot take back is not a choice, it is a commitment by accident.
    /// </summary>
    private Control? PendingTranslationActions(GameReport report)
    {
        if (TranslationWaiting(report) is not { } picked) return null;

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Avalonia.Thickness(0, 6, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };

        var offer = TranslationOffers.For(report, picked);
        var deliberate = WasChosenDeliberately(report, picked);

        // ⚠ **"Apply (N)" only for something somebody chose.** It is the norm for a PENDING change,
        // and a proposal nobody made is not pending — so the act is named instead. The three labels
        // came from the second entry point this replaces, where they were already right.
        var label = (offer, deliberate) switch
        {
            (_, true) => "Apply (1)",
            (TranslationOffer.ReplacesWork or TranslationOffer.ReplacesChoice, _)
                => "Replace it with this one...",
            (_, _) when report.LocalTranslation is not null => "Update the translation",
            _ => "Download this translation",
        };

        // 🔴 **Taking a translation OVERWRITES this game's file, so it obeys the account rule.**
        //
        // The guards here were "the mod is installed" and "the game is not running". On a game set
        // up under somebody else's account every control of the workbench is greyed — Edit, Publish,
        // Merge, Remove — and this one, which replaces the very same file, stayed live.
        var standing = ServerIdentity.For(_settings.Current, report.SiteAccount, BuildInfo.ApiBaseUrl);
        var ready = report.InstalledPluginVersion is not null
                    && !_running.IsRunning(report.Game)
                    && standing.CanWriteLocally;

        // ⚠ Marked like every other action that writes. Apply is not a lesser verb because it
        // carries a count: it puts a file into a game, and where a write lands is the first thing
        // this interface promises to say. Local — the site holds whatever it held before.
        var apply = ScopeMark.Marked(EditSide.Local, label, ready);
        apply.Classes.Add("primary");

        // No greyed control without words — the rule this program holds everywhere.
        ToolTip.SetTip(apply, report.InstalledPluginVersion is null
            ? "Install UGT Mod in this game first."
            : _running.IsRunning(report.Game)
                ? GameWrites.RunningRefusal
                : standing.Reason
                  ?? $"Installs {picked.SourceLanguage} → {picked.TargetLanguage} by "
                     + $"{People.MentionOf(picked.Author, _settings.Current.ApiUser)} in this game.");

        var replacing = offer is TranslationOffer.ReplacesWork or TranslationOffer.ReplacesChoice;

        apply.Click += async (_, _) => await TakeSelectedTranslationAsync(report, picked, replacing);
        row.Children.Add(apply);

        // 🔴 **There is no Undo here, and there should not be.** One stood beside Apply and forgot
        // the stored choice. It read as "put the translation back" and did nothing of the sort —
        // nothing had been written yet — and its real effect was invisible: with the chosen
        // translation also the best-ranked, which is the ordinary case, the row redrew identically
        // and the only thing that changed was the button disappearing.
        //
        // ⚠ What it protected is covered without it. Changing one's mind is picking another from
        // the list, one click away; and with no choice stored the one-click proposing the
        // best-ranked is what happens anyway, so "forget my choice" was a state nobody needs to
        // reach by name. Putting a translation BACK is Backups, which acts on files.
        return row;
    }

    /// <summary>
    /// What is waiting, and what applying it costs — two short lines, never one long one.
    ///
    /// 🔴 **Concrete, and counted.** The first version read "Applying there is work here that has
    /// never been uploaded": a clause written to sit inside another sentence, pasted after a verb,
    /// producing something that is neither grammatical nor an answer. What somebody needs before
    /// pressing Apply is a number and a fate — how many of their lines are involved, and what
    /// happens to them.
    ///
    /// ⚠ Two TextBlocks rather than one: the identity of the translation and the cost of taking it
    /// are two facts, and a reader scanning for the second should not have to find it at the end
    /// of the first. It also stops the whole thing running as one unreadable line.
    /// </summary>
    private Control? PendingTranslationNote(GameReport report)
    {
        if (TranslationWaiting(report) is not { } picked) return null;

        var lines = new StackPanel { Spacing = 2, Margin = new Avalonia.Thickness(0, 6, 0, 0) };

        // What identifies a translation to somebody about to install it: the pair of languages,
        // who made it, and how big it is — the three the list they chose from showed.
        var size = picked.LineCount > 0 ? $", {picked.LineCount} lines" : "";
        var author = People.MentionOf(picked.Author, _settings.Current.ApiUser);

        // 🔴 **A choice and a proposal are not announced the same way.** Presenting a pick made by
        // ranking as "Chosen" is how somebody ends up with a translation they never agreed to — and
        // the rule behind the proposal is worth naming, because it is a defensible rule rather than
        // a coin toss. The way to overrule it is named too: the list is one button away.
        var deliberate = WasChosenDeliberately(report, picked);

        lines.Children.Add(new TextBlock
        {
            Text = deliberate
                ? $"Chosen: {picked.SourceLanguage} → {picked.TargetLanguage} by {author}{size}. "
                  + "Not in the game yet."
                : $"Suggested: the best-ranked translation in {picked.TargetLanguage ?? "your language"}, "
                  + $"by {author}{size}. Open the list to pick another.",
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush(deliberate ? "StatusInfo" : "TextMuted"),
        });

        if (Cost(report) is { } cost)
        {
            lines.Children.Add(new TextBlock
            {
                Text = cost,
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("StatusWarning"),
            });
        }

        return lines;

        // ⚠ The same figure the card shows two blocks above — measured against the ancestor, or
        // the mod's own counter when there is nothing to measure against. Two numbers for one
        // thing on one screen is how somebody stops believing either.
        string? Cost(GameReport r)
        {
            if (r.LocalTranslation is not { } local || local.EntryCount <= 0) return null;

            var unpublished = Unpublished(r);

            // 🔴 **Says LOCAL first, because the sentence is frightening without it.** Somebody who
            // leads a Main reads "applying removes 3231 lines" and has every reason to think their
            // published translation is at stake. It is not: this writes one file in one game, and
            // the site is untouched — which is exactly what makes switching safe once published.
            var count = unpublished > 0
                ? $"{local.EntryCount} lines, {unpublished} not published"
                : $"{local.EntryCount} lines";

            var published = _lineages.For(local.Uuid) is not null
                ? " Your published translation is not changed."
                : "";

            return $"Replaces this game's file only ({count}). The current file is backed up.{published}";
        }
    }

    /// <summary>
    /// How many lines this game holds that were never published, or null when there are none or
    /// nobody can say — <see cref="GameReport.UnpublishedLines"/>, the one figure every line of this
    /// window prints.
    /// </summary>
    private static int? Unpublished(GameReport report) =>
        report.UnpublishedLines is > 0 and var count ? count : null;

    /// <summary>
    /// Asks each publisher what it currently offers, in the background, and redraws what changed.
    ///
    /// ⚠ Silent ON SCREEN on failure: not knowing a version is the state every screen already
    /// handles, and a notice about a background lookup nobody asked for would be noise on the one
    /// screen somebody opened to look at their games. The journal hears it.
    ///
    /// ⚠ Skipped entirely when online mode is off — that setting is a promise that no call is
    /// made, not a preference about speed.
    /// </summary>
    private async Task WarmLoaderBuildsAsync()
    {
        // Two promises, and both are kept here: online mode means no call at all, and this
        // setting means no call made before anybody asked.
        if (!_settings.Current.OnlineMode || !_settings.Current.CheckContentUpdates) return;

        try
        {
            await new LoaderBuildResolver()
                .WarmAsync(_catalog, _settings.Current.BepInEx6Channel)
                .ConfigureAwait(true);
        }
        // The boundary of a background lookup nobody awaits: whatever it raised would otherwise
        // vanish with the task.
        catch (Exception ex)
        {
            Faults.Say("MainWindow.WarmLoaderBuildsAsync", ex);
            return;
        }

        // 🔴 **The list too, and that is the whole point of the tag being there.** This said "only
        // the card: the list rows carry no build version" — true when it was written, false since
        // ReadSituation learnt to compute LoaderStanding for the rows. What it produced was a tag
        // that appeared only once its game had been SELECTED, because selecting is what drew the
        // card that warmed this cache: an at-a-glance badge you had to click to glance at.
        //
        // ⚠ Recompute before refresh: the rows are drawn from _situations, so refreshing without
        // re-reading redraws the same stale answer.
        await RepublishAsync();
    }

    /// <summary>
    /// Asks GitHub which mod release is newest, once, and redraws when it answers.
    ///
    /// 🔴 **The twin of <see cref="WarmLoaderBuildsAsync"/>, and its absence produced the very
    /// defect written up there: "an at-a-glance badge you had to click to glance at".** ReadSituation
    /// fills PluginStanding from PluginReleases.Known, which answers nothing until somebody has
    /// asked — and the only caller that ever asked was BuildReportAsync, i.e. selecting a game. So
    /// the list said nothing about any game until each one had been clicked, one by one, and even
    /// then the other rows stayed quiet because nothing recomputed them afterwards.
    ///
    /// ⚠ ScanAsync calls Forget() so that a rescan asks again. Forgetting without re-asking is what
    /// left Known() empty for the whole session: the question has to be posed here.
    ///
    /// ⚠ Behind the same two settings the rows read, or the list would announce something the card
    /// refuses to.
    /// </summary>
    private async Task WarmPluginReleaseAsync()
    {
        if (!_settings.Current.OnlineMode || !_settings.Current.CheckContentUpdates) return;

        try
        {
            await _releases.LatestAsync(
                string.Equals(_settings.Current.Channel, "beta", StringComparison.OrdinalIgnoreCase)
                    ? ReleaseChannel.Beta
                    : ReleaseChannel.Stable).ConfigureAwait(true);
        }
        // Same boundary as WarmLoaderBuildsAsync.
        catch (Exception ex)
        {
            // A blocked request leaves Known() null, which every reader already treats as "not
            // known yet" rather than "up to date" — the distinction PluginReleases exists to keep.
            Faults.Say("MainWindow.WarmPluginReleaseAsync", ex);
            return;
        }

        await RepublishAsync();
    }

    /// <summary>Which page of a game's card is showing. Home first, always — see TabStrip.</summary>
    private enum GameTab { Home, Setup, Assets, Smart }

    private GameTab _gameTab = GameTab.Home;

    /// <summary>
    /// One page of a game's card: what the tab is called, and what it puts on the panel.
    /// </summary>
    /// <param name="Body">
    /// Yields the controls, and adds none itself — so a page cannot quietly touch the panel around
    /// it, and the frame (header, tabs, blockers, the action bar) stays the same on every one.
    /// </param>
    /// <param name="Offered">
    /// Whether this game has the page at all — null for always. The Assets page exists once UGT Mod
    /// is in the game: before that there is no folder its fonts and images would belong to.
    /// </param>
    private sealed record GameTabPage(GameTab Tab, string Label,
                                      Func<GameReport, IEnumerable<Control>> Body,
                                      Func<GameReport, bool>? Offered = null);

    /// <summary>
    /// The pages, in the order they are offered. **Adding one is adding a line here.**
    ///
    /// 🔴 Written as a list because more are coming, and because the two that exist were spelled out
    /// in four places: the enum, the array the strip walked, a ternary picking the label, and an
    /// `if` in RenderReport choosing the body. Four places is four chances for a third page to be
    /// half-added — offered by the strip and drawing nothing, or drawing something no tab reaches.
    ///
    /// ⚠ Order is reading order, and Home stays first: it answers "where does this game stand",
    /// which is what somebody clicking a game came to find out. Set up is what they do next.
    /// </summary>
    private IReadOnlyList<GameTabPage> GameTabs => new[]
    {
        new GameTabPage(GameTab.Home, "This game", GameHome),
        new GameTabPage(GameTab.Setup, "Set up", GameSetup),
        new GameTabPage(GameTab.Assets, "Assets", GameAssetsPage, AssetsOffered),
        new GameTabPage(GameTab.Smart, "Smart", GameSmartPage),
    };

    /// <summary>The pages this game has — the list above, less those it is not offered.</summary>
    private IEnumerable<GameTabPage> TabsOf(GameReport report) =>
        GameTabs.Where(page => page.Offered?.Invoke(report) ?? true);

    /// <summary>
    /// The page for a tab — the first one when the tab is not among them, which is what makes an
    /// enum value with no page a wrong-looking screen rather than an empty one.
    /// </summary>
    /// <remarks>⚠ A tab this game is no longer offered — the mod was just uninstalled while Assets
    /// was open — falls back to the first page too, rather than drawing a page with nothing under it.</remarks>
    private GameTabPage PageFor(GameTab tab, GameReport report) =>
        TabsOf(report).FirstOrDefault(page => page.Tab == tab) ?? GameTabs[0];

    /// <summary>
    /// Which folded blocks of the current card are open.
    ///
    /// 🔴 **A card is redrawn constantly, and every redraw used to fold everything shut.** Apply a
    /// setting, change the language, let a version resolve in the background — the block being
    /// worked in closed under the person working in it, and they had to find it and reopen it. A
    /// fold is a place somebody put themselves in, not a property of the freshly built controls.
    ///
    /// ⚠ Cleared with the tab, and for the same reason: it is a place in ONE card. Carried across a
    /// click in the list it would open somebody else's machinery on a game nobody has looked at.
    /// </summary>
    private readonly HashSet<string> _openBlocks = new(StringComparer.Ordinal);

    /// <summary>Opens it where it was left, and remembers where it is left.</summary>
    private Expander Remembering(Expander expander, string key)
    {
        expander.IsExpanded = _openBlocks.Contains(key);

        expander.PropertyChanged += (_, e) =>
        {
            if (e.Property != Expander.IsExpandedProperty) return;

            if (expander.IsExpanded) _openBlocks.Add(key);
            else _openBlocks.Remove(key);
        };

        return expander;
    }

    /// <summary>
    /// The tabs, and the only place that switches between them.
    ///
    /// ⚠ Reset to Home on every game, deliberately: the tab is a place in ONE game's card, not a
    /// preference about the tool. Carrying "Set up" across a click in the list would drop somebody
    /// into the machinery of a game they have not yet looked at.
    ///
    /// ⚠ Walks <see cref="GameTabs"/> and names nothing itself. A strip that spelled its own tabs
    /// out could offer one that draws nothing, or leave out one that draws.
    /// </summary>
    private Control TabStrip(GameReport report)
    {
        // ⚠ Tabs sit side by side, where buttons are spaced apart. The gap is half the argument:
        // things that touch read as one set of places, things kept apart read as separate acts.
        var strip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };

        // The open tab, as drawn: one this game no longer has reads as the first.
        var open = PageFor(_gameTab, report).Tab;

        foreach (var page in TabsOf(report))
        {
            var button = new Button
            {
                Content = page.Label,

                // ⚠ **"tab", never "primary".** Wearing the primary class made the open tab
                // pixel-identical to the one-click a few inches below — one saying "you are here",
                // the other "this writes into your game". See Button.tab in App.axaml.
                Classes = { "tab" },
            };

            button.Classes.Set("selected", page.Tab == open);

            var chosen = page.Tab;
            button.Click += (_, _) =>
            {
                if (_gameTab == chosen) return;
                _gameTab = chosen;

                // The mark moves on the buttons already on screen, exactly as the filter chips do.
                // Rebuilding the strip would replace the control under the pointer that just
                // pressed it, which loses its hover.
                foreach (var other in strip.Children.OfType<Button>())
                    other.Classes.Set("selected", ReferenceEquals(other, button));

                // 🔴 **Only the page, and no report is built.** This awaited ShowSelectedAsync,
                // which asks the site for a fresh report before drawing the whole card again — a
                // network round trip and a full rebuild to change what sits under the rail. What is
                // on screen was drawn from a report we still hold.
                if (_shownReport is { } shown) ShowTabBody(shown);
            };

            strip.Children.Add(button);
        }

        // The rail the open tab's mark sits on. It is what turns two underlined words into a set of
        // places: without it the mark reads as decoration on one item rather than as a position
        // among several.
        // ⚠ No bottom margin: the page below brings its own top margin, and adding one here would
        // push the rail away from the page it introduces — which is the one thing it must touch.
        return new Border
        {
            BorderBrush = Brush("BorderSubtle"),
            BorderThickness = new Avalonia.Thickness(0, 0, 0, 1),
            Child = strip,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
        };
    }

    /// <summary>
    /// The game's name, where it lives, and its own icon.
    ///
    /// The icon is sized to the two lines beside it rather than to a round number: a picture that
    /// matches the height of the text it belongs to reads as one block, while any other size reads
    /// as two things that happen to be adjacent. Pushed to the right so the eye still starts on
    /// the name, which is what the panel is about.
    ///
    /// Folders get a button each, and only the ones that exist: a game always has one, the mod has
    /// its own once installed, and MelonLoader keeps its data somewhere else again — Mods against
    /// UserData/UnityGameTranslator, where BepInEx uses a single folder for both. Showing an
    /// identical path twice would suggest a distinction that is not there.
    /// </summary>
    /// <summary>
    /// Whether this game's translation is on the site — the file carries the server's hash once
    /// published or downloaded (`_source.hash`, cleared by a fork), or the site lists its lineage.
    /// From then on the site fixes the game, and its title wears no Detected/Confirmed chip.
    /// </summary>
    private static bool OnTheSite(GameReport report) =>
        report.LocalTranslation?.SourceHash is not null || report.MatchingOnline is not null;

    private Control Header(GameReport report)
    {
        var game = report.Game;

        var text = new StackPanel { Spacing = 2, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };

        // The name and, when it applies, the one word that changes what the rest of this card can
        // do. In the title line rather than under it, and in the colour the row and the note below
        // the buttons already use — three places saying the same thing in the same colour is one
        // fact, where three different treatments would read as three.
        //
        // Inline so it wraps with the name: a long title on a narrow window would otherwise push
        // the word out of view, which is the case where it is most needed.
        var title = new TextBlock
        {
            FontSize = 20,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brush("TextPrimary"),
            TextWrapping = TextWrapping.Wrap,
        };

        // The game confirmed for it, when there is one — the name the person chose.
        title.Inlines?.Add(new Avalonia.Controls.Documents.Run(report.ConfirmedGame?.Title ?? game.Name));

        // Raised beside the name until a translation of it is on the site: Detected (yellow) or
        // Confirmed (green) — the socle's chip, the mod's title wears the same.
        if (TranslationBadges.GameIdentity(hasName: true, confirmed: report.ConfirmedGame is not null,
                                           onTheSite: OnTheSite(report)) is { } identity)
        {
            title.Inlines?.Add(identity);
        }

        if (_running.IsRunning(game))
        {
            title.Inlines?.Add(new Avalonia.Controls.Documents.Run(_launches.IsStarting(game.Path) ? "  (starting)" : "  (running)")
            {
                Foreground = Brush("StatusWarning"),
            });
        }

        // The name, and beside it the one act that says which game this is (GameIdentityAct): the
        // eye checks the name before anything else on the card, so that is where it is corrected.
        var titleLine = new DockPanel();
        if (GameIdentityAct(report) is { } identityAct)
        {
            DockPanel.SetDock(identityAct, Dock.Right);
            titleLine.Children.Add(identityAct);
        }
        titleLine.Children.Add(title);
        text.Children.Add(titleLine);

        // What this machine detected, when the game confirmed is named otherwise: the folder or the
        // store manifest a person may know it by. Small and grey — a note, never a second title.
        if (report.ConfirmedGame is { } confirmedHere
            && !string.Equals(confirmedHere.Name, game.Name, StringComparison.OrdinalIgnoreCase))
        {
            text.Children.Add(new TextBlock
            {
                Text = $"Detected as: {game.Name}",
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("TextMuted"),
            });
        }

        // Right under the name, when the site files this game's translation under another game.
        if (GameDiffersBanner(report) is { } differs) text.Children.Add(differs);

        // A detected name several games carry: confirm which one (Change is on the title line).
        if (GameChoices.Namesakes(report.ConfirmedGame, game.Name, report.NameAmbiguous) is { } namesakes)
            text.Children.Add(WarningBanner(namesakes, act: null));

        text.Children.Add(FolderRow(game.Path, "the game"));

        // The mod's folders, once there is a mod. Resolved from the catalog because a detected
        // loader knows where its plugins go, not where the mod keeps its own files.
        var loaderId = report.InstalledLoader?.Id;
        var descriptor = loaderId is null
            ? null
            : _catalog.Loaders.FirstOrDefault(l => l.Id == loaderId);

        if (descriptor is not null)
        {
            // Normalised like DataFolder is, so the two compare as paths and not as spellings.
            var pluginDir = System.IO.Path.GetFullPath(System.IO.Path.Combine(game.Path,
                descriptor.PluginDir.Replace('/', System.IO.Path.DirectorySeparatorChar)));

            var dataDir = UserDataInventory.DataFolder(game.Path, descriptor);

            if (System.IO.Directory.Exists(pluginDir)) text.Children.Add(FolderRow(pluginDir, "UGT Mod"));

            // Only when it is genuinely another place.
            if (dataDir is not null
                && !string.Equals(pluginDir, dataDir, StringComparison.OrdinalIgnoreCase)
                && System.IO.Directory.Exists(dataDir))
            {
                text.Children.Add(FolderRow(dataDir, "UGT Mod's settings and translation"));
            }
        }

        // ⚠ The icon's column is a FIXED width, not Auto, and that is what makes the rest safe.
        //
        // Sizing the icon to the text is circular by nature: a wider icon leaves the text less
        // room, the text wraps, the block grows taller, the icon grows again. Reserving the
        // largest width up front means the text always has the same space to lay itself out in,
        // whatever the icon ends up being — so it never wraps because of the picture.
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions($"*,{IconColumnWidth}"),
            Margin = new Avalonia.Thickness(0, 0, 0, 4),
        };

        Grid.SetColumn(text, 0);
        grid.Children.Add(text);

        if (GameIcons.For(game.ExecutablePath) is { } icon)
        {
            var image = new Image
            {
                Source = icon,
                Width = MinIconSize,
                Height = MinIconSize,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                Margin = new Avalonia.Thickness(12, 2, 0, 0),
            };

            // Followed rather than computed: the height of the text is only known once it has been
            // laid out, and it changes with the window's width and with how many folders this game
            // turns out to have.
            text.PropertyChanged += (_, e) =>
            {
                if (e.Property != Visual.BoundsProperty) return;

                var height = Math.Clamp(text.Bounds.Height, MinIconSize, MaxIconSize);
                image.Width = height;
                image.Height = height;
            };

            Grid.SetColumn(image, 1);
            grid.Children.Add(image);
        }

        return grid;
    }

    /// <summary>
    /// Beside the game's name: the act that says which game this is (user, 2026-10-05) — or null.
    ///
    /// · no translation of the site installed → <b>Change</b>: the publication's own game block
    ///   (<see cref="ChooseGameWindow"/>); what it confirms is kept in the game (`game_choice`),
    ///   sent by the first publication and searched with by Community;
    /// · a translation of the site installed → the site decides its game: a link to its page for
    ///   the owner of the Main, nothing for anybody else (a branch follows its Main, a download is
    ///   not ours to file);
    /// · offline, or no mod in this game (nowhere to keep it) → nothing.
    ///
    /// ⚠ Greyed with the reason on a game signed in as another account, or while it runs: the
    /// Manager writes nothing into those (CLAUDE.md, "never writes into a game signed in as
    /// somebody else").
    /// </summary>
    private Control? GameIdentityAct(GameReport report)
    {
        if (!_settings.Current.OnlineMode) return null;

        if (report.MatchingOnline is { } published)
        {
            if (report.MyPosition is not { IsMain: true }) return null;

            var site = new Button
            {
                Content = "Change on website",
                FontSize = 11,
                Padding = new Avalonia.Thickness(8, 2),
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Margin = new Avalonia.Thickness(12, 0, 0, 0),
            };
            ToolTip.SetTip(site, "The website moves the translation and its contributions to another game.");
            site.Click += (_, _) => OpenUrl($"{BuildInfo.WebsiteBaseUrl}/translations/{published.Id}/edit");
            return site;
        }

        // ⚠ UGT Mod itself, not only a loader (2026-10-06): a game modded by other means carries
        // BepInEx or MelonLoader without UGT, and Change wrote UGT's config.json into it — a choice
        // kept for a mod that is not there.
        if (report.InstalledPluginVersion is null || InstalledDescriptor(report) is not { } descriptor) return null;

        var standing = ServerIdentity.For(_settings.Current, report.SiteAccount, BuildInfo.ApiBaseUrl);
        var running = _running.IsRunning(report.Game);

        // With or without an account (2026-10-05): without one the site's game search lists its own
        // games — the ones that have translations — so a game detected wrong can still be pointed at
        // the translations others published for it. The stores are for an account, and the list
        // says so (GameCandidates.CatalogueOnly).
        var lookups = ApiTokenForLookups;

        var change = new Button
        {
            Content = "Change",
            FontSize = 11,
            Padding = new Avalonia.Thickness(8, 2),
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Margin = new Avalonia.Thickness(12, 0, 0, 0),
            IsEnabled = standing.CanWriteLocally && !running,
        };

        // No greyed control without words.
        ToolTip.SetTip(change, running ? GameWrites.RunningRefusal
            : !standing.CanWriteLocally ? standing.Reason
            : report.ConfirmedGame is { } chosen ? $"Confirmed: {chosen.Name}" : "Confirm which game this is");

        change.Click += async (_, _) =>
        {
            var api = new CatalogApiClient();
            var adultApi = new CatalogApiClient();
            // The name the card shows, not the Unity product name: the product name is often a
            // short internal one ("wtl" for a title the card shows in full) and searched the
            // stores for nothing (2026-10-05). Here it is only a query and the window's line —
            // nothing is sent with it; what Apply keeps is an answer of the list.
            var chosen = await ChooseGameWindow.AskAsync(this, new GameToConfirm(
                report.Game.Name, report.Game.SteamAppId,
                (query, steamId) => api.SearchGamesAsync(query, steamId, lookups),
                () => api.LastError,
                // Not asked by Change (askAdult: false); null — "could not be asked" — without an account.
                (steamId, name, pick) => lookups is { } token
                    ? adultApi.GameAdultAsync(steamId, name, pick, token)
                    : Task.FromResult<CatalogApiClient.GameAdult?>(null),
                report.ConfirmedGame,
                () => api.LastSearchAskedStores));

            if (chosen is null) return;

            var written = new GameConfigWriter(_platform).WriteGameChoice(report.Game.Path, descriptor, chosen);
            if (!written.Written)
            {
                await ConfirmationWindow.TellAsync(this, "The game could not be saved", written.Failure ?? "");
                return;
            }

            Status($"Game set: {chosen.Name}");

            // An act on the card shown: redrawn in place (manager-ui.md §3).
            await ShowSelectedAsync();
        };

        return change;
    }

    /// <summary>
    /// The line under the game's name when the site files its translation under another game than
    /// the one confirmed here — one sentence, one act (user, 2026-10-05).
    ///
    /// 🔴 **A move made on the site is never followed in silence**: the line stays until Switch
    /// game is confirmed, and nothing else changes meanwhile. Small and quiet on purpose — a remark
    /// under the title, never a second title: smaller text than the name, the button on the same
    /// row, the warning tone of this program's banners (OtherCopyBanner) at a smaller size.
    /// </summary>
    private Control? GameDiffersBanner(GameReport report)
    {
        if (report.GameDiffersOnTheSite is not { } said || report.MatchingOnline?.LineageGame is not { } siteGame)
            return null;

        var descriptor = InstalledDescriptor(report);
        var standing = ServerIdentity.For(_settings.Current, report.SiteAccount, BuildInfo.ApiBaseUrl);
        var running = _running.IsRunning(report.Game);

        var switchGame = new Button
        {
            Content = GameChoices.SwitchVerb,
            FontSize = 11,
            Padding = new Avalonia.Thickness(8, 2),
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Margin = new Avalonia.Thickness(10, 0, 0, 0),
            IsEnabled = descriptor is not null && standing.CanWriteLocally && !running,
        };

        if (!switchGame.IsEnabled)
            ToolTip.SetTip(switchGame, running ? GameWrites.RunningRefusal : standing.Reason);

        switchGame.Click += async (_, _) =>
        {
            if (descriptor is null) return;

            if (!await ConfirmationWindow.AskAsync(this, GameChoices.ConfirmTitle,
                    GameChoices.ConfirmBody(siteGame.Title), GameChoices.ConfirmVerb))
                return;

            var written = new GameConfigWriter(_platform).WriteGameChoice(report.Game.Path, descriptor, GameChoices.Of(siteGame));
            if (!written.Written)
            {
                await ConfirmationWindow.TellAsync(this, "The game could not be saved", written.Failure ?? "");
                return;
            }

            Status($"Game set: {siteGame.Name}");

            await ShowSelectedAsync();
        };

        return WarningBanner(said, switchGame);
    }

    /// <summary>
    /// The small warning band under a game's title — one line, and its act on the same row when it
    /// has one. Shared by the game-identity notices so they read alike.
    /// </summary>
    private Control WarningBanner(string said, Control? act)
    {
        var line = new TextBlock
        {
            Text = said,
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Foreground = Brush("TextPrimary"),
        };

        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Grid.SetColumn(line, 0);
        row.Children.Add(line);
        if (act is not null)
        {
            Grid.SetColumn(act, 1);
            row.Children.Add(act);
        }

        return new Border
        {
            Background = Brush(Tones.BannerBackground(Tone.Warning)),
            BorderBrush = Brush(Tones.Edge(Tone.Warning)),
            BorderThickness = new Avalonia.Thickness(1),
            CornerRadius = new Avalonia.CornerRadius(6),
            Padding = new Avalonia.Thickness(10, 5),
            Margin = new Avalonia.Thickness(0, 4, 0, 2),
            Child = row,
        };
    }

    /// <summary>
    /// Never smaller than the title line — an icon shorter than the name it belongs to reads as an
    /// afterthought — and never taller than four lines, which is the most folders a game can show.
    /// Beyond that it would be a picture with a caption rather than a game with an icon.
    /// </summary>
    private const double MinIconSize = 30;
    private const double MaxIconSize = 78;

    /// <summary>Reserved for the icon whatever its size, so the text's width never moves.</summary>
    private const double IconColumnWidth = MaxIconSize + 12;

    /// <summary>A path, with a way to go there. The button is the only thing added.</summary>
    private static Control FolderRow(string path, string what)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };

        var open = new Button
        {
            Content = Glyphs.Folder(),
            Padding = new Avalonia.Thickness(4, 1),
            Background = Avalonia.Media.Brushes.Transparent,
            BorderThickness = new Avalonia.Thickness(0),
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
        };

        ToolTip.SetTip(open, $"Open the folder of {what}");
        open.Click += (_, _) => OpenFolder(path);

        row.Children.Add(open);
        row.Children.Add(new TextBlock
        {
            Text = path,
            FontSize = 11,
            Foreground = Brush("TextMuted"),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
        });

        return row;
    }

    /// <summary>
    /// Opens a folder in whatever the system uses for that.
    ///
    /// UseShellExecute on the path itself: Windows opens Explorer, Linux hands it to the desktop's
    /// own handler, macOS to Finder. Spawning explorer.exe by name would work on one system only.
    /// </summary>
    private static void OpenFolder(string path) => Shell.OpenFolder(path);

    /// <summary>
    /// One line saying what is installed and, when it is behind, what is published.
    ///
    /// ⚠ Silent when the lookup failed. "0.11.0" with nothing after it means "we did not find out",
    /// and that is the honest rendering — appending "up to date" to a request that never arrived
    /// is the one sentence this screen must never produce.
    /// </summary>
    private static string Published(string installed, VersionStanding? standing) =>
        standing is { UpdateAvailable: true }
            ? $"{installed}  ·  {standing.Available} available"
            : standing is { IsInstalled: false, Available: { } offered }
                ? $"{installed}  ·  {offered} would be installed"
                : installed;

    private static Control Facts(GameReport report)
    {
        var game = report.Game;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("150,*"), Margin = new Avalonia.Thickness(0, 6, 0, 0) };

        var rows = new List<(string Label, string Value)>
        {
            ("Runtime", game.Runtime switch
            {
                UnityRuntime.Mono => "Mono",
                UnityRuntime.Il2Cpp => "IL2CPP",
                _ => "unknown",
            }),
            ("Unity", game.UnityVersion ?? "unknown"),
        };

        // Beside the engine, off Windows only: native, Proton or Wine decides what setting up the
        // mod asks of the person (GameLaunch.RunsWith, the command line says the same).
        if (GameLaunch.RunsWith(game) is { } runsWith)
        {
            rows.Add(("Runs with", game.RunsUnderProton ? runsWith + " (needs a Steam launch option)"
                                 : game.IsWindowsBuild ? runsWith + " (needs a setting in its launcher)"
                                 : runsWith));
        }

        rows.AddRange(new (string Label, string Value)[]
        {
            // ⚠ What is here AND what is published, on one line each. This block is the answer to
            // "where does this game stand", and it gave half of it: the installed version alone
            // says nothing without the one it should be compared to. Said for a loader we did not
            // install too — that it is not ours to update does not make its version a secret.
            ("Mod loader", Published(report.InstalledLoader is null
                ? "none installed"
                : $"{report.InstalledLoader.Display} {report.InstalledLoader.Version ?? ""}".Trim(),
                report.LoaderStanding)),
            ("UGT Mod", Published(report.InstalledPluginVersion ?? "not installed",
                                  report.PluginStanding)),
        });

        // Two rows, never one: what the game SHOWED is UGT Mod's record, what its files CONTAIN is
        // read from them — a shipped library is whole, so the second says what could appear and
        // never that it does (Common.TextSystems). Input fields only in the first, for that reason.
        rows.Add(("Text shown", report.TextsSeen is not { } seen
            ? "not recorded yet (run the game once with UGT Mod)"
            : seen.Line.Length == 0 ? "none yet" : seen.Line));
        if (report.TextsContained is { } contained)
            rows.Add(("Text in files", contained.Count == 0 ? "none found" : TextSystems.Describe(contained)));

        if (report.RecommendationReason is not null)
            rows.Add(("Recommended", report.RecommendationReason));

        for (var i = 0; i < rows.Count; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

            var label = new TextBlock { Text = rows[i].Label, Foreground = Brush("TextMuted"), FontSize = 12, Margin = new Avalonia.Thickness(0, 3, 12, 3) };
            Grid.SetRow(label, i);
            Grid.SetColumn(label, 0);

            var value = new TextBlock { Text = rows[i].Value, TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = Brush("TextSecondary"), Margin = new Avalonia.Thickness(0, 3, 0, 3) };
            Grid.SetRow(value, i);
            Grid.SetColumn(value, 1);

            grid.Children.Add(label);
            grid.Children.Add(value);
        }

        return grid;
    }

    /// <summary>
    /// Where the signed-in account stands in the lineage of the file installed here.
    ///
    /// Two positions and no more: whoever publishes leads it — a Main — and whoever contributes
    /// privately writes a branch that the Main reviews. It matters to a manager because the two
    /// have opposite next moves: a Main has contributions waiting on them, a branch is waiting on
    /// somebody else. The mod says the same thing in game, from the same server answer, and the
    /// colours match it — green for the Main, amber for a branch — so the two never seem to
    /// disagree about the same file.
    ///
    /// Silent for a translation this account has no part in, which is the ordinary case: a player
    /// who downloaded somebody's work owes no explanation for it. Silent, too, while the answer is
    /// unread or the account signed out — the alternative would be a guess printed as a fact.
    /// </summary>
    /// <summary>
    /// What the contributions are holding: the group, then a chip per quality.
    ///
    /// 🔴 **The same four letters the website draws as coloured squares**, which arrived here as
    /// grey prose inside a sentence. They are what says whether an evening is worth it — nine
    /// lines written by hand is not the proposition nine machine lines are.
    ///
    /// ⚠ Order, labels and which zeros are left out all come from the socle
    /// (<see cref="Common.Contributions.KindsOfWork"/>), which composes the printed sentence from
    /// the very same pieces. This only decides how a piece looks.
    /// </summary>
    private IEnumerable<Control> ContributionChips(LineagePosition position)
    {
        var kinds = position.Kinds;
        if (kinds.Length == 0) yield break;

        var row = new WrapPanel { Margin = new Avalonia.Thickness(0, 2, 0, 0) };

        row.Children.Add(new TextBlock
        {
            Text = position.ToReview + ":",
            FontSize = 12,
            // ⚠ White, not the muted grey: the line above is the one asking for something and keeps
            // the amber, while this one ANSWERS "what is in it". A fact read beside a call to action
            // must not compete with it — nor look like a footnote. Same choice in the mod's status
            // card, because it is the same sentence.
            Foreground = Brush("TextPrimary"),
            Margin = new Avalonia.Thickness(0, 0, 6, 0),
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
        });

        for (int k = 0; k < kinds.Length; k++)
        {
            row.Children.Add(new TextBlock
            {
                // The separator the sentence uses between groups, so the two read alike.
                Text = (k > 0 ? "· " : "") + kinds[k].Total + " " + kinds[k].Label,
                FontSize = 12,
                Foreground = Brush("TextPrimary"),
                Margin = new Avalonia.Thickness(k > 0 ? 6 : 0, 0, 4, 0),
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            });

            foreach (var piece in kinds[k].Tally.Counted())
            {
                row.Children.Add(new Border
                {
                    Background = Brush("Chip" + piece.Letter),
                    // ⚠ Qualified: `Theme` alone resolves to Avalonia's ControlTheme here.
                    CornerRadius = new Avalonia.CornerRadius(Common.Theme.ChipRadius),
                    Padding = new Avalonia.Thickness(5, 1, 5, 1),
                    Margin = new Avalonia.Thickness(0, 0, 3, 0),
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = piece.Letter,
                        FontSize = 11,
                        FontWeight = Avalonia.Media.FontWeight.Bold,
                        Foreground = Brush("ChipLetter"),
                    },
                });

                row.Children.Add(new TextBlock
                {
                    Text = piece.Count.ToString(),
                    FontSize = 12,
                    Foreground = Brush("TextPrimary"),
                    Margin = new Avalonia.Thickness(0, 0, 6, 0),
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                });
            }
        }

        yield return row;
    }

    /// <summary>
    /// Where this account stands in the lineage of the file this game holds — and, when the two
    /// are not the same person's, whose is whose.
    ///
    /// 🔴 **The card mixes two subjects and used to name only one.** Everything else in this panel
    /// is about the copy in the game folder; <see cref="GameReport.MyPosition"/> is about the
    /// signed-in account on the site this window talks to, matched on uuid alone
    /// (GameInventory.BuildReport). On an ordinary game they are the same thing and saying so would
    /// be noise. On a game belonging to somebody else they are not, and the card said:
    ///
    ///   · every local control greyed, with the refusal at the top of the workbench;
    ///   · "This translation is yours, and there is work waiting", in amber, with a live button.
    ///
    /// Both true. Read together, a bug — and "This translation" points at the file in front of the
    /// reader, which is precisely the one thing that is not theirs.
    ///
    /// ⚠ **Not a dev-only case, which is how it was first read.** Two ordinary routes reach it:
    /// somebody who downloaded a Main this account leads, on a shared computer (OtherAccount — the
    /// case ServerIdentity exists for); and a game pointed at a self-hosted instance
    /// (OtherServer, via the mod's api_base_url override). It is at its most confusing when both
    /// accounts carry the SAME NAME and differ only by server: every label the card already has
    /// then says the same word on both sides.
    ///
    /// ⚠ **Nothing is hidden and nothing is greyed here.** The count is a true fact about this
    /// account, and reviewing writes to the site this window is signed into — never to the game.
    /// What was missing was the subject, so the subject is what gets added.
    /// </summary>
    private IEnumerable<Control> LineageNotes(GameReport report)
    {
        if (report.MyPosition is not { } position)
        {
            // 🔴 **The third case, which used to be silence.** Leading a lineage was green,
            // contributing to one was amber, and running somebody else's work said nothing at all
            // — so it was told apart from the other two by an ABSENCE, and from "not loaded yet"
            // by nothing whatever. The name on the card looked identical in all three.
            //
            // ⚠ Only when we actually KNOW there is no part to hold: the listing read, an account
            // signed in, and a published author who is not that account. Any of those missing and
            // this stays silent, because the alternative is a guess printed as a fact.
            if (_lineages.Known
                && !string.IsNullOrWhiteSpace(_settings.Current.ApiUser)
                && report.MatchingOnline is { Author: { Length: > 0 } author } theirs
                && !People.IsYou(author, _settings.Current.ApiUser))
            {
                // The way on depends on what that person decided — the same flag their card shows
                // as "Accepts contributions" or "Solo work". Naming only the wall would leave
                // somebody to discover the door by trying it.
                // ⚠ "Solo work" is the site's own chip for a Main that takes no contributions.
                var onward = theirs.AcceptsBranches == true
                    ? " It accepts contributions: you can send your changes for review."
                    : theirs.AcceptsBranches == false
                        ? " Solo work: to go further, publish your own version."
                        : "";

                yield return new TextBlock
                {
                    // Muted, not green and not amber: those two carry a POWER over the file —
                    // reviewing contributions, having yours reviewed. Using somebody's work
                    // carries none, and colouring it like the others would say it does.
                    Text = $"Translation by {People.Mention(author)}. You are not part of it."
                         + onward,
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = Brush("TextMuted"),
                    Margin = new Avalonia.Thickness(0, 2, 0, 0),
                };
            }

            yield break;
        }

        // ⚠ The same reading every other control on this card makes, from the same call. A second
        // way of working out whose game this is would be a second answer waiting to disagree.
        var standing = ServerIdentity.For(_settings.Current, report.SiteAccount, BuildInfo.ApiBaseUrl);

        // The subject, said once, and only when the two subjects differ — the ordinary game says
        // nothing, exactly as ServerStanding.Reason stays null when there is nothing to explain.
        //
        // ⚠ A heading rather than the inline "On this machine: …" three lines up, because what
        // follows is a GROUP — a sentence that wraps, the contribution chips, and a button — where
        // that one labels a single short value. Same grammar, the shape a group takes.
        if (!standing.CanWriteLocally)
        {
            yield return new TextBlock
            {
                Text = "On your account",
                FontSize = 11,
                FontWeight = FontWeight.SemiBold,
                Foreground = Brush("TextMuted"),
                Margin = new Avalonia.Thickness(0, 6, 0, 0),
            };
        }

        if (position.IsMain)
        {
            // What is waiting, not how many contribute — same rule as Describe() reads.
            var waiting = position.BranchesWithWork ?? position.BranchesCount ?? 0;

            // 🔴 **The colour follows the sentence.** Describe() says one of two things — "this is
            // yours" or "this is yours, and there is work waiting" — and both came out green.
            // Green reads as "nothing to do", which is the opposite of the second one: an owner
            // with contributions to go through was being reassured by the very line telling them
            // otherwise. The mod had the mirror-image fault, muting the same sentence to grey.
            // ⚠ withKinds: false — the qualities are DRAWN just below, as the chips the website
            // uses, instead of being spelt out in the sentence. Everything else it says is
            // unchanged, and a caller that can only print still gets the whole thing.
            yield return new TextBlock
            {
                Text = position.Describe(withKinds: false),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush(waiting > 0 ? "StatusWarning" : "StatusSuccess"),
                Margin = new Avalonia.Thickness(0, 2, 0, 0),
            };

            foreach (var row in ContributionChips(position)) yield return row;

            // Reviewing happens on the site — merging a contribution means reading both files side
            // by side, which is a screen, not a line on a card. Offered only when there is
            // something to review: a button that leads to an empty page is worse than no button.
            if (waiting > 0)
            {
                // 🔴 **Marked, like every other action that writes — and this was the one that was
                // not.** Of the five buttons on this window built without a scope mark, four open a
                // folder, launch the game or go Home: they write nothing, so there is nothing to
                // mark. This one leads to a merge, and where a write lands is the first thing this
                // interface promises to say.
                //
                // ⚠ Server, and the socle names this very action as its example: "work done with no
                // game and no manager on the other end — merging a contribution from the website".
                // The published translation carries the result; the file in this game does not
                // move, which is also the answer to why this button stays live on a game nothing
                // else here may touch.
                var review = ScopeMark.Marked(EditSide.Server, "Review on UGT Website");
                review.Margin = new Avalonia.Thickness(0, 6, 0, 0);
                review.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
                review.Click += (_, _) =>
                    OpenUrl($"{BuildInfo.WebsiteBaseUrl}/translations/{position.Uuid}/merge");

                yield return review;
            }

            yield break;
        }

        // A branch. The Main's name is not in the account's own listing — but the published entry
        // of this very lineage IS the Main, and the community search already carries who published
        // it. Read from there rather than asked for again. The sentence carries the three walls
        // itself (Describe): a Main gone, its owner's account gone, contributions closed.
        yield return new TextBlock
        {
            Text = position.Describe(report.MatchingOnline?.Author),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush("StatusWarning"),
            Margin = new Avalonia.Thickness(0, 2, 0, 0),
        };

        // The one judgement among the notices, in the socle's words — the mod's card says the
        // same sentence with a Dismiss. Dismissed there, silent here: the game records it, and
        // this tool reads the game's config rather than keeping a second opinion. Not on a
        // walled branch: a road that is closed is the whole story.
        // The Main published since this branch last merged from it: the mod's notification
        // ("The Main was updated by @x") and its live Merge with Main, said here where the act
        // itself stays the game's. Not over a wall — a Main nobody can be merged from is not news.
        if (report.MainMovedSinceMerge
            && position is { MainMissing: not true, MainAbandoned: not true, BranchFrozen: not true })
        {
            yield return new TextBlock
            {
                Text = "The Main was updated by " + People.Mention(report.MatchingOnline!.Author!)
                     + " since this branch last merged from it. Merge with Main is done in UGT Mod.",
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("StatusWarning"),
                Margin = new Avalonia.Thickness(0, 2, 0, 0),
            };
        }

        if (position is { MainIgnoring: true, MainMissing: not true, MainAbandoned: not true, BranchFrozen: not true }
            && !report.MainIgnoringDismissed)
        {
            yield return new TextBlock
            {
                Text = StatusCards.MainIgnoringText,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("StatusWarning"),
                Opacity = 0.9,
                Margin = new Avalonia.Thickness(0, 2, 0, 0),
            };
        }
    }

    /// <summary>The mod's own words for its switch (options.json, EnableTranslationsToggle) — one fact, one wording.</summary>
    private const string TranslationSwitchLabel = "Enable translations";

    private const string TranslationSwitchTip =
        "Turn UGT Mod's translations on or off in this game. When off, the game shows its original text.";

    /// <summary>
    /// The game's translation switch — the mod's `enable_translations` — in the top-right corner of
    /// a translation card, or null when there is no configuration to switch yet.
    ///
    /// 🔴 **One control, two verbs, decided by the tab** (user's decision, 2026-09-25): on This game
    /// it is a quick action and writes the moment it is clicked; on Set up it waits for its own
    /// Apply (1), like every other setting there. Same control, same wording, same guards — the
    /// difference is only when the file is written.
    ///
    /// ⚠ Read from the game, never remembered: the mod's own hotkey flips it while playing, so the
    /// box starts from what the file says now.
    /// </summary>
    private Control? TranslationSwitch(GameReport report, bool quick)
    {
        var descriptor = InstalledDescriptor(report);
        var snapshot = GameConfig(report);

        // Nothing to switch before the mod has written its configuration — and the mod's default is on.
        if (descriptor is null || !snapshot.Exists) return null;

        var inGame = snapshot.ShowsTranslation;

        // On Set up, an answer held and not applied yet shows through a redraw — see _pendingChoices.
        var held = !quick && _pendingChoices.TryGetValue(report.Game.Path, out var answered) && answered.Shown is { } kept
            ? kept
            : inGame;

        var box = new CheckBox
        {
            Content = TranslationSwitchLabel,
            IsChecked = held,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
        };

        ToolTip.SetTip(box, TranslationSwitchTip);
        ToolTip.SetShowOnDisabled(box, true);

        // ⚠ The mod rewrites config.json from memory while the game runs, so a write now would be
        // undone at the next save — refused, and said, like every other write into a game.
        var running = _running.IsRunning(report.Game);
        box.IsEnabled = !running && MaySetUp(report, box);
        if (running) ToolTip.SetTip(box, GameWrites.RunningRefusal);

        async Task WriteAsync(bool wanted)
        {
            var result = new GameConfigWriter(_platform).ApplyOne(
                report.Game.Path, descriptor, GameConfigWriter.TranslationsShownKey, wanted, "translations");

            if (!result.Written)
            {
                await MessageAsync("Nothing was changed",
                    $"The translation switch could not be written ({result.Failure}).");
            }
            else
            {
                Settled(report, GameConfigWriter.TranslationsShownKey);
            }

            // The row AND the card, in place: every Play mark — the list's, the card's, the bar's —
            // follows the game's switch, and the list's is drawn from the row.
            await RepublishAsync();
        }

        if (quick)
        {
            box.IsCheckedChanged += async (_, _) =>
            {
                var wanted = box.IsChecked == true;
                if (wanted != inGame) await WriteAsync(wanted);
            };

            return box;
        }

        // Its own verb, shown only when the box differs from the game — the language brick's shape.
        var apply = ScopeMark.Marked(EditSide.Local, "Apply (1)", enabled: false);
        apply.FontSize = 12;
        apply.IsVisible = false;
        apply.VerticalAlignment = VerticalAlignment.Center;

        void Show()
        {
            var differs = (box.IsChecked == true) != inGame;
            apply.IsVisible = differs;
            apply.IsEnabled = differs && box.IsEnabled;
        }

        box.IsCheckedChanged += (_, _) =>
        {
            // Held for the session, and gone when it lands back on what the game holds — the bar
            // and the one-click read it (PendingChoices), so they follow the box at once.
            Held(report.Game.Path).Shown = (box.IsChecked == true) != inGame ? box.IsChecked == true : null;
            Tidy(report.Game.Path);

            Show();
            ShowActionBar(report);
        };

        Show();

        apply.Click += async (_, _) => await WriteAsync(box.IsChecked == true);

        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { box, apply },
        };
    }

    /// <summary>A card's first line with the translation switch in its top-right corner, when there is one.</summary>
    private Control WithTranslationSwitch(Control heading, GameReport report, bool quick)
    {
        if (TranslationSwitch(report, quick) is not { } control) return heading;

        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Grid.SetColumn(heading, 0);
        Grid.SetColumn(control, 1);
        control.Margin = new Avalonia.Thickness(12, 0, 0, 0);
        control.VerticalAlignment = VerticalAlignment.Top;
        row.Children.Add(heading);
        row.Children.Add(control);
        return row;
    }

    private Control Translations(GameReport report)
    {
        var panel = new StackPanel { Spacing = 6, Margin = new Avalonia.Thickness(0, 10, 0, 0) };
        panel.Children.Add(WithTranslationSwitch(
            new TextBlock { Text = "Translations", FontWeight = FontWeight.SemiBold, Foreground = Brush("TextPrimary") },
            report, quick: false));

        if (report.LocalTranslation is { } local)
        {
            var count = local.EntryCount < 0 ? "unreadable file" : $"{local.EntryCount} lines";
            // The same figure as the card on This game (Unpublished), never the mod's raw counter.
            var unsynced = Unpublished(report) is { } notSent ? $", {notSent} not published" : "";

            // The pair comes first, as it does on every community entry below. Without it the two
            // lines invite a comparison they do not support: a local file and a published one can
            // share a target and differ on the source, and the reader had no way to see it.
            //
            // ⚠ Read from what this game IS set to, and shown as "no target set" only where that is
            // genuinely the answer — which, for a file that exists, it should never be. The pair
            // used to come straight out of config.json, so a game left on the mod's default
            // announced "French → auto" over a translation that plainly had a target: the display
            // was faithful and the configuration was wrong. Both are fixed; this line is what
            // makes the second one visible when it happens again.
            //
            // ⚠ **Flags, and the same row the other tab draws** — see TranslationLanguages. It was
            // grey prose here and nothing at all on Home, for one fact about one file.
            panel.Children.Add(local.EntryCount < 0
                ? new TextBlock
                {
                    Text = $"On this computer: {count}{unsynced}",
                    FontSize = 12,
                    Foreground = Brush("TextSecondary"),
                }
                : WithSiteLink(TranslationLanguages(report, before: "On this computer:",
                                                            after: $"· {count}{unsynced}"), report));

            // What the file is actually made of, drawn by the same bar as every community entry.
            //
            // ⚠ Counted from the file on disk, never taken from the published figures of the same
            // lineage: the moment somebody plays, their copy stops being the published one, and
            // borrowing its numbers would describe a stranger's file under the words "on this
            // machine". It is also the only thing that answers "is what I am using any good" —
            // which used to be unanswerable here, on the one screen devoted to it.
            foreach (var control in TranslationMakeup(report, local)) panel.Children.Add(control);
        }
        else
        {
            panel.Children.Add(new TextBlock { Text = "On this computer: none", FontSize = 12, Foreground = Brush("TextSecondary") });
        }

        if (report.MatchingOnline is { } mine)
        {
            panel.Children.Add(new TextBlock
            {
                Text = $"Published on UGT Website: {mine}",
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("StatusSuccess"),
            });
        }

        foreach (var line in LineageNotes(report)) panel.Children.Add(line);

        // ── What THIS game holds, and what can be done with it ───────────────────────────────
        foreach (var control in TranslationWorkbench(report)) panel.Children.Add(control);

        // ── What the community has, which is a different subject ─────────────────────────────
        //
        // 🔴 **After the actions on this game's own translation, never between them.** Moving the
        // community block up to give the button a subject put it BETWEEN the state of the file
        // installed here and the things one can do with it — so the card offered to replace a
        // translation before saying what could be done with the one already there. The other tab
        // has always read in this order, in two separate cards; this one now matches it.
        //
        // ⚠ The rule dropped for a moment: what belongs to one subject stays together. A block
        // that answers "what else exists" is not a step of "what do I do with mine".
        var community = new StackPanel { Spacing = 4 };

        // 🔴 **Choosing and applying share a line — the same shape as the other tab, and it was not.**
        //
        // This card used to read: a sentence naming what would be taken, a button to open the list,
        // the workbench's six buttons, and THEN the verb that applies the choice. Two halves of one
        // gesture with a third thing wedged between them — and the verb was a second door into
        // TakeSelectedTranslationAsync, the one door with no account check on it.
        //
        // ⚠ The note goes ABOVE the row: what is waiting has to be readable before the verb that
        // acts on it. Somebody whose eye lands on the button and has to look elsewhere to learn
        // what it applies has already been asked to press something unnamed.
        var offered = report.OnlineTranslations.Count;

        if (offered == 0)
        {
            foreach (var control in NothingPublishedYet(report)) community.Children.Add(control);
        }
        else
        {
            // 🔴 **What the button is about, BEFORE the button.** This said nothing here: the
            // sentence naming what the community has sat at the very bottom of the card, three
            // blocks below — after the workbench and the planning — in wording of its own ("From
            // the community: 2 in French"). So the button appeared with no subject, and the only
            // way to learn what it opened was to press it. Same block as the other tab now.
            foreach (var line in CommunityPublished(report, _settings.ResolveTargetLanguage()))
                community.Children.Add(line);

            if (PendingTranslationNote(report) is { } waitingNote) community.Children.Add(waitingNote);

            // One button rather than a list of names: choosing between translations needs what they
            // are made of, who reviewed them and which language they came FROM — none of which fits
            // on a line here, and all of which decides the choice.
            var browse = new Button
            {
                // ⚠ "all" when the sentence above counted the OTHERS: it says the list holds more
                // than the number just read, and that what it holds in addition is this game's own
                // — which is what makes taking the published version back from there thinkable.
                Content = offered == 1
                    ? "See the translation"
                    : report.MatchingOnline is null
                        ? $"See the {offered} translations"
                        : $"See all {offered} translations",
                FontSize = 12,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
            };

            browse.Click += async (_, _) => await OpenTranslationsAsync(report);

            var choiceRow = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
                Margin = new Avalonia.Thickness(0, 6, 0, 0),
            };

            Grid.SetColumn(browse, 0);
            choiceRow.Children.Add(browse);

            if (PendingTranslationActions(report) is { } waiting)
            {
                Grid.SetColumn(waiting, 2);
                choiceRow.Children.Add(waiting);
            }

            community.Children.Add(choiceRow);
        }

        // ⚠ The rule and the separator go together: a rule above nothing reads as a defect, and
        // NothingPublishedYet stays silent on a game the mod can never run on.
        if (community.Children.Count > 0)
        {
            panel.Children.Add(new Border
            {
                Height = 1,
                Background = Brush("BorderSubtle"),
                Margin = new Avalonia.Thickness(0, 12, 0, 8),
            });

            panel.Children.Add(community);
        }

        foreach (var control in TranslationPlanning(report)) panel.Children.Add(control);

        // ⚠ **The language tally has moved UP, above the button that opens them** — see
        // CommunityPublished. It stood here, at the very bottom of the card: after the workbench,
        // after the planning, three blocks below the button whose subject it was. Counted over
        // everything published, not over the alternatives — excluding the one already installed
        // made the card announce "none in French" to the very person who wrote the only French one.
        if (report.OnlineTranslations.Count == 0 && report.OnlineSearchError is not null)
        {
            // Red, not faded: the search failed, and a failure read as small print is the one that
            // gets taken for "nothing exists". (It still named the product by its pre-rename name.)
            var unreachable = Ui.Note(
                $"Could not reach UGT Website ({report.OnlineSearchError}). A firewall, antivirus or "
                + "proxy may be blocking UGT Manager.", Tone.Error);
            unreachable.FontSize = 12;
            panel.Children.Add(unreachable);

            // A dead end with no way out is the thing this tool must never be: someone who lets
            // the firewall prompt through, or fills in their proxy, has to be able to carry on
            // from here rather than start the whole thing again.
            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Margin = new Avalonia.Thickness(0, 6, 0, 0),
            };

            var retry = new Button { Content = "Try again", FontSize = 12 };
            retry.Click += async (_, _) =>
            {
                retry.IsEnabled = false;
                retry.Content = "Trying...";
                await RetryOnlineAsync();
            };

            // ⚠ UGT Manager settings, where the Network card is. It opened Mod defaults, which holds
            // nothing about the network.
            var network = new Button { Content = "Network settings", FontSize = 12 };
            network.Click += async (_, _) => await OpenToolSettingsAsync();

            actions.Children.Add(retry);
            actions.Children.Add(network);
            panel.Children.Add(actions);
        }
        else if (report.OnlineTranslations.Count == 0 && report.Game.SteamAppId is null)
        {
            // The same sentence as the translations window, for the same fact.
            panel.Children.Add(Ui.Note(
                "No translation published for this game yet. UGT Mod builds one as you play, and "
                + "you can be the first to share it."));
        }

        return panel;
    }

    /// <summary>
    /// What a translation file is MADE OF: the stage it has reached, and the bar that shows the
    /// five buckets.
    ///
    /// ⚠ Written once and shown on both tabs. It used to live inside the Set up card alone, which
    /// meant the one screen answering "where does this game stand" — Home — could not say whether
    /// the translation it announced was any good.
    ///
    /// ⚠ Counted from the file on disk, never taken from the published figures of the same lineage:
    /// the moment somebody plays, their copy stops being the published one, and borrowing its
    /// numbers would describe a stranger's file under the words "on this machine".
    /// </summary>
    private IEnumerable<Control> TranslationMakeup(GameReport report, LocalTranslation local)
    {
        if (local.Counts is not { } counts || !QualityBar.HasSomethingToShow(counts)) yield break;

        // ⚠ **What this translation IS, before what it is made of.** Two earlier attempts sat here
        // and both answered the wrong question: the edit-scope switch, which aims an action rather
        // than describing a file, then a tag about where the figures were measured, which nobody
        // needs. What was missing is what the website has always shown on its cards — published or
        // not, Main or branch, up to date or not, reviewed or not, and what players made of it.
        yield return TranslationBadges.ForLocal(report, counts);

        // ⚠ **Whose work this is, said out loud and not only in a tooltip.** The strip above can
        // say "Not yours", and a chip is two words: the name of the person who leads the lineage is
        // what turns that into something actionable. The mod has shown this line for months; this
        // screen showed nothing, so a player looking at a game carrying somebody else's translation
        // had no way to know whose it was without opening the game.
        //
        // Only when it IS somebody else's: on your own work there is nobody to credit.
        if (report.MyPosition is null && report.MatchingOnline?.Author is { Length: > 0 } author)
        {
            yield return new TextBlock
            {
                Text = "Based on the translation by "
                     + People.MentionOf(author, _settings.Current.ApiUser),
                FontSize = 12,
                Foreground = Palette.Of("TextMuted"),
                Margin = new Avalonia.Thickness(0, 2, 0, 0),
                TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            };
        }

        if (QualityBar.StageOf(counts) is { } stage)
        {
            // The verdict first, the make-up under it: somebody wants to know where this stands
            // before they want to know what it is made of.
            yield return new TextBlock
            {
                Text = counts.Completeness is { } done
                    ? $"{stage} · {done * 100:F0}% of the lines found so far are translated"
                    : stage,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("TextSecondary"),
                Margin = new Avalonia.Thickness(0, 4, 0, 0),
            };
        }
        else if (counts.IsCaptureOnly)
        {
            // Not "a translation at zero": nothing has been attempted. The difference decides
            // whether somebody is looking at work in progress or at the game's own text handed
            // back to them.
            yield return new TextBlock
            {
                Text = "Nothing translated yet. UGT Mod has found "
                     + $"{Composition.Amount(counts.Captured, "line", "lines")} to translate.",
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("TextSecondary"),
                Margin = new Avalonia.Thickness(0, 4, 0, 0),
            };
        }

        yield return new QualityBar(counts) { Margin = new Avalonia.Thickness(0, 6, 0, 2) };
        if (QualityBar.Legend(counts) is { } legend) yield return legend;
    }

    /// <summary>
    /// The edit session being followed for the selected game, and the token that stops it.
    ///
    /// ⚠ One at a time, deliberately. Two editors open on two games is a thing somebody would try
    /// once and never be able to reason about afterwards — which browser tab writes into which
    /// game — and the file being written is not a mistake worth risking for that.
    /// </summary>
    private EditSessionRunner? _editSession;
    private CancellationTokenSource? _editSessionStop;

    /// <summary>
    /// Open the browser editor on this game's translation and follow it until it closes.
    ///
    /// ⚠ The file is written as each save arrives, not once at the end: "saved" is the word the
    /// browser uses, and it has to mean the same thing here.
    /// </summary>
    private async Task OpenLocalEditorAsync(GameReport report, LoaderDescriptor descriptor, Button button)
    {
        if (_editSession is not null)
        {
            // ⚠ **Say something IMMEDIATELY.** Everything visible after this click happens in the
            // background follower's cleanup, and until it gets there the screen was identical to
            // before — click, nothing, click again, still nothing. A control that does not
            // acknowledge a press is indistinguishable from a broken one.
            button.IsEnabled = false;
            ScopeMark.SetLabel(button, "Stopping…");

            await StopLocalEditorAsync();

            // ⚠ And the state is put right HERE rather than trusted to the follower. That cleanup
            // is a fire-and-forget task: if it has already died — an error path, a session the
            // site dropped — nothing ever resets _editSession, the button keeps offering to stop
            // a session that is gone, and every further click cancels an already-cancelled token,
            // which is precisely "clicking does nothing".
            await StrandedEditorGuard(button);
            return;
        }

        // ⚠ Through SetLabel, never `button.Content = …`. These buttons carry the three scope marks
        // beside their label; assigning a string to Content would throw the marks away and leave the
        // one thing that says where the action writes missing for the rest of the session.
        button.IsEnabled = false;
        ScopeMark.SetLabel(button, "Checking…");

        var runner = new EditSessionRunner(_platform);
        var languages = LocalTranslationProbe.ReadLanguages(report.Game.Path, descriptor);

        // 🔴 **Before anything is uploaded.** Two browser editors on one translation erase each
        // other's saves — each holds the whole file and writes it back entire — and the site cannot
        // notice, because sessions are anonymous. Asking after the upload would mean the second
        // session already exists, which is the state this prevents.
        var blocking = await runner.FindBlockingAsync(report.Game, descriptor);
        var resuming = false;

        if (blocking is not null)
        {
            var agreed = await ConfirmationWindow.AskAsync(this,
                blocking.Ours ? "A browser session is still open" : "Already being edited",
                blocking.Question,
                // Verbs, not sentences: "mine" named nobody on a computer several people use.
                blocking.Ours ? "Resume"
                              : blocking.ModKey is not null ? "Take over"
                              : "Open anyway");

            if (!agreed)
            {
                button.IsEnabled = true;
                ScopeMark.SetLabel(button, "Edit in browser");
                return;
            }

            if (blocking.Ours)
            {
                resuming = runner.Resume(report.Game, descriptor, blocking.ModKey!);

                // There is nothing here to resume INTO — the translation file is gone since. End
                // that session rather than leaving it alive beside a new one nobody can reconcile.
                if (!resuming)
                    await runner.TakeOverAsync(report.Game, descriptor, blocking.ModKey!);
            }
            else if (blocking.ModKey is not null)
            {
                ScopeMark.SetLabel(button, "Closing the other session…");
                await runner.TakeOverAsync(report.Game, descriptor, blocking.ModKey);
            }
        }

        EditSession? session = runner.Current;

        if (!resuming)
        {
            ScopeMark.SetLabel(button, "Opening…");
            session = await runner.OpenAsync(report.Game, descriptor,
                                             languages.Source, languages.Target);
        }

        if (session is null)
        {
            button.IsEnabled = true;
            ScopeMark.SetLabel(button, "Edit in browser");
            await ConfirmationWindow.TellAsync(this, "The editor could not be opened",
                runner.LastError ?? SiteSilent);
            return;
        }

        _editSession = runner;
        _editSessionStop = new CancellationTokenSource();

        button.IsEnabled = true;
        ScopeMark.SetLabel(button, "Stop browser session");

        // ⚠ Not on a resume: the tab that is still open is already attached, and the URL that would
        // open a new one carried a one-time token that died when that page first loaded.
        if (!resuming) Shell.OpenUrl(session.Url);

        // ⚠ A session that opened WITH a complaint. The only one possible here is "the game folder
        // could not be marked", which costs the guarantee that the mod will not open a second
        // editor — silent success would be a lie about the one thing that protects the file.
        if (runner.LastError is { } warning)
            await ConfirmationWindow.TellAsync(this, "The editor is open, with a warning",
                                               warning);

        var progress = new Progress<EditSessionProgress>(state =>
        {
            // Reported on the UI thread by Progress<T>; only the button's wording changes here, so
            // an arriving save never rebuilds the card under the user's pointer.
            ScopeMark.SetLabel(button, state.Stage switch
            {
                EditSessionStage.Applied => $"Stop browser session ({state.AppliedCount} applied)",
                EditSessionStage.Failed => "Stop browser session (a save failed)",
                _ => "Stop browser session",
            });
        });

        // Followed in the background: the window stays usable while somebody edits in a browser.
        _ = Task.Run(async () =>
        {
            try
            {
                await runner.FollowAsync(progress, _editSessionStop.Token);
            }
            finally
            {
                await runner.CloseAsync();
                await Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    if (ReferenceEquals(_editSession, runner))
                    {
                        _editSession = null;
                        _editSessionStop?.Dispose();
                        _editSessionStop = null;

                        // ⚠ redraw: the file on disk may have changed under everything this card
                        // says — and the card also has to lose its "Stop browser session" button,
                        // which no reading of the game would ever ask for.
                        await RereadAsync(report.Game, redraw: true);
                    }
                });
            }
        });
    }

    /// <summary>
    /// Close the browser session before letting the window go.
    ///
    /// 🔴 **The wait is not politeness, it is the drain.** CloseAsync fetches what the browser
    /// saved and writes it into the game BEFORE deleting the session — saves made since the last
    /// tick exist in the session and nowhere else. Letting the window close immediately would
    /// destroy work the site told somebody was saved, which is the exact defect that drain was
    /// written to fix.
    ///
    /// ⚠ Bounded, and it closes either way. A follower that died without tidying up must not be
    /// able to hold a window open; the session then expires on the site on its own, which is the
    /// same outcome a crash already has.
    ///
    /// ⚠ Not a substitute for <see cref="EditSessionRunner.Resume"/>: a kill or a power cut never
    /// reaches this handler, and picking the session back up at the next start is what covers
    /// those.
    /// </summary>
    private async void OnClosingWithEditorOpen(object? sender, WindowClosingEventArgs e)
    {
        if (_editSession is null || _closingForReal) return;

        e.Cancel = true;

        await StopLocalEditorAsync();

        for (var waited = 0; waited < 30 && _editSession is not null; waited++)
            await Task.Delay(100);

        _closingForReal = true;
        Close();
    }

    /// <summary>Set once the editor has been given its chance to drain, so Close() goes through.</summary>
    private bool _closingForReal;

    /// <summary>
    /// Stop following, and close the session on the site.
    ///
    /// ⚠ Closing matters: sessions are a bounded resource there, and one abandoned per window
    /// closed adds up to a queue nobody can get into.
    /// </summary>
    private async Task StopLocalEditorAsync()
    {
        var stop = _editSessionStop;
        if (stop is null) return;

        try { await stop.CancelAsync(); }
        catch (ObjectDisposedException)
        {
            // The follower finished first and cleaned up: the stop asked for has already happened.
            Journal.Note("MainWindow.StopLocalEditorAsync", "the follower had already ended");
        }
    }

    /// <summary>
    /// Waits briefly for the follower to tidy up, and tidies up itself if it does not.
    ///
    /// 🔴 **The follower's cleanup runs in a fire-and-forget task, so nothing guarantees it runs.**
    /// It resets the state in a `finally`, which covers the ordinary paths — but a task nobody
    /// awaits has no owner: if it has already ended for a reason the window never learned about,
    /// `_editSession` stays set forever. The button then keeps offering to stop a session that is
    /// gone, and every click cancels a token that is already cancelled — a control that does
    /// nothing, which is exactly what was reported.
    ///
    /// ⚠ This is NOT a try/catch hiding a fault. The window OWNS what it displays; making that
    /// display depend on an unowned task was the fault, and this is where the ownership goes back.
    /// The wait is short and bounded because the follower normally wins the race — it is only the
    /// fallback that matters.
    /// </summary>
    private async Task StrandedEditorGuard(Button button)
    {
        for (var waited = 0; waited < 20 && _editSession is not null; waited++)
            await Task.Delay(100);

        if (_editSession is null)
        {
            // ⚠ **Put the button back HERE, whatever the follower did.** It was left to the card
            // being rebuilt, which does happen — except when it does not, and then "Stopping…" is
            // what the window says for the rest of the session. A control that has finished its
            // work says so itself rather than hoping somebody else redraws it.
            button.IsEnabled = true;
            ScopeMark.SetLabel(button, "Edit in browser");
            return;
        }

        // The follower did not come back. Say so rather than leaving a dead button: whatever
        // happened to it, the session on the site is no longer being followed from here.
        _editSession = null;
        _editSessionStop?.Dispose();
        _editSessionStop = null;

        button.IsEnabled = true;
        ScopeMark.SetLabel(button, "Edit in browser");

        await ConfirmationWindow.TellAsync(this, "The browser session was lost",
            "UGT Manager no longer follows it, so saves made in the browser will not reach the "
            + "game. If the page is still open, close it.");
    }

    /// <summary>
    /// Merge the local translation with the published one.
    ///
    /// ⚠ **Applies what nobody has to arbitrate, and refuses to arbitrate the rest.** A merge with
    /// no conflict is arithmetic — every line is settled by the shared rule, with a verdict this
    /// tool did not invent. A conflict is a judgement about two people's wording, and resolving it
    /// silently, by taking a side or the newest, would be deciding that on somebody's behalf.
    ///
    /// ⚠ The published file is downloaded HERE rather than during the scan: the comparison needs
    /// all three sides, and fetching a translation for every game in a library to answer a question
    /// nobody asked would be minutes of network for a badge.
    /// </summary>
    private async Task MergeWithPublishedAsync(GameReport report, LoaderDescriptor descriptor, Button button)
    {
        if (report.MatchingOnline is not { } published) return;

        button.IsEnabled = false;
        ScopeMark.SetLabel(button, "Comparing…");

        try
        {
            var api = new CatalogApiClient();
            // The copy this game already holds, read to compare: not a download.
            var remote = await api.DownloadAsync(published.Id, report.ModReadsFormat, _settings.Current.ApiToken, update: true);

            if (remote is null)
            {
                await ConfirmationWindow.TellAsync(this, "Could not get the published version",
                    api.LastError ?? SiteSilent);
                return;
            }

            var folder = UserDataInventory.DataFolder(report.Game.Path, descriptor);
            if (folder is null)
            {
                await ConfirmationWindow.TellAsync(this, "Could not read this game's translation",
                    UserDataInventory.OutsideGameRefusal);
                return;
            }

            var localPath = Path.Combine(folder, LocalTranslationProbe.TranslationFileName);
            var ancestorPath = Path.Combine(folder, LocalTranslationProbe.AncestorFileName);

            var local = await File.ReadAllTextAsync(localPath);
            var ancestor = File.Exists(ancestorPath) ? await File.ReadAllTextAsync(ancestorPath) : null;

            // ⚠ No snapshot on disk does not always mean "we cannot tell". When the version this
            // file last synced with IS the one still published, the file just downloaded is the
            // ancestor — exactly, not approximately: both sides last agreed on it, which is the
            // definition. Every difference is then provably ours, and nothing has to be put to the
            // user as a conflict.
            //
            // This is the ordinary case for a translation somebody took and then played with, and
            // it used to be reported as a pile of conflicts.
            if (ancestor is null
                && report.LocalTranslation?.SourceHash is { Length: > 0 } lastSynced
                && string.Equals(lastSynced, published.FileHash, StringComparison.OrdinalIgnoreCase))
            {
                ancestor = remote;
            }

            var merge = TranslationMerge.Build(local, remote, ancestor);
            if (merge is null)
            {
                await ConfirmationWindow.TellAsync(this, "The files could not be compared",
                    "One of them is not a valid translation file. Nothing was changed.");
                return;
            }

            if (merge.Summary.Empty)
            {
                await ConfirmationWindow.TellAsync(this, "Nothing to merge",
                    "This translation and the published one are identical.");
                return;
            }

            // ⚠ Said before anything is written, in figures rather than in a verdict: "12 lines
            // taken, 3 of yours kept" is something somebody can judge; "merge?" is not.
            var summary = Describe(merge.Summary, ancestor is null);

            if (merge.Summary.HasConflicts)
            {
                var standing = ServerIdentity.For(_settings.Current, report.SiteAccount, BuildInfo.ApiBaseUrl);

                // ⚠ The site's merge screen needs an account: it holds the comparison under one,
                // and hands the result back to the same one. Without it there is still an answer —
                // the mod's own screens — rather than a dead end.
                if (!standing.CanAct || string.IsNullOrWhiteSpace(_settings.Current.ApiToken))
                {
                    await ConfirmationWindow.TellAsync(this, "Conflicts need your decision",
                        summary + "\n\nA conflict is a line written differently on each side. "
                        + "Only you can choose which to keep. "
                        + (standing.Reason ?? "")
                        + "\n\nResolve them in UGT Mod, while the game runs.");
                    return;
                }

                if (!await ConfirmationWindow.AskAsync(this, "Resolve the conflicts in the browser?",
                        summary + "\n\nA conflict is a line written differently on each side. "
                        + "UGT Website shows both side by side, you choose, and the result is written "
                        + "into this game. Nothing is published.",
                        "Compare in browser"))
                {
                    return;
                }

                await ArbitrateInBrowserAsync(report, descriptor, merge, local, remote, published);
                return;
            }

            // 🔴 **Not a merge when there is nothing of yours to settle.** With nothing kept and
            // nothing in conflict, this is taking the published version — and calling it a merge
            // asked somebody to arbitrate a disagreement that does not exist. A plain player who
            // downloaded a community translation and never touched it is the ordinary case, and
            // the word made an ordinary update read as something that could cost them work.
            //
            // ⚠ The scope mark says where it writes, and it says the thing the reader asked out
            // loud: nothing reaches the site. It is on the button that opened this window and was
            // missing from the window that commits the act.
            var takingTheirs = merge.Summary.NothingOfYoursAtStake;

            if (!await ConfirmationWindow.AskAsync(this,
                    takingTheirs ? "Update from the published version?" : "Merge with the published version?",
                    summary + "\n\nThe current file is backed up first.",
                    takingTheirs ? "Update" : "Merge",
                    EditScope.SideAfter(onThisMachine: true, yourPublishedCopy: false)))
            {
                return;
            }

            var merged = merge.BuildMergedJson();
            if (merged is null) return;

            ScopeMark.SetLabel(button, "Writing…");

            var result = new TranslationInstaller(_platform).WriteMerged(
                report.Game, descriptor, merged, remote, published.FileHash,
                merge.CountAheadOfServer(merged));

            if (!result.Written)
            {
                await ConfirmationWindow.TellAsync(this, "Nothing was written",
                    result.Failure ?? "The file could not be written.");
                return;
            }

            await ConfirmationWindow.TellAsync(this, "Merged",
                summary
                // ⚠ Names the place somebody can act from, not a folder on disk: Backups is a
                // button they have already seen, and it now holds the only copy taken.
                + (result.KeptPrevious ? "\n\nThe previous file is in Backups." : ""));

            await RereadAsync(report.Game);
        }
        finally
        {
            button.IsEnabled = true;
            ScopeMark.SetLabel(button, report.Sync == SyncDirection.Merge
                ? MergeLabel
                : DownloadUpdateLabel);
        }
    }

    /// <summary>
    /// Send the two versions to the site's side-by-side screen, and wait for the answer.
    ///
    /// ⚠ **The waiting is the point.** Opening the browser is the easy half; somebody then reads
    /// every contested line and chooses. Without coming back for the result those choices would sit
    /// on the site and the file here would never change — the work would evaporate without a word,
    /// which is the failure this whole area keeps producing.
    ///
    /// ⚠ Bounded, and cancellable. The site answers "not yet" and "this comparison is gone" with
    /// the same 404, so waiting for ever is not a safe default — and somebody who closed the page
    /// must not leave this window watching a decision nobody is making.
    /// </summary>
    private async Task ArbitrateInBrowserAsync(GameReport report, LoaderDescriptor descriptor,
                                               TranslationMerge merge, string local, string remote,
                                               OnlineTranslation published)
    {
        var token = _settings.Current.ApiToken!;
        var client = new MergePreviewClient();

        var preview = await client.OpenAsync(published.Id, local, token);
        if (preview is null)
        {
            await ConfirmationWindow.TellAsync(this, "The comparison could not be opened",
                client.LastError ?? SiteSilent);
            return;
        }

        Shell.OpenUrl(preview.Url);

        // Half an hour: settling a long file line by line is not a thirty-second job, and the only
        // cost of waiting is a request every few seconds.
        var deadline = DateTimeOffset.UtcNow.AddMinutes(30);
        string? settled = null;

        Status("Waiting for your choices in the browser…");

        while (DateTimeOffset.UtcNow < deadline)
        {
            await Task.Delay(TimeSpan.FromSeconds(4));

            settled = await client.ResultAsync(preview.Token, token);
            if (settled is not null) break;
        }

        if (settled is null)
        {
            await ConfirmationWindow.TellAsync(this, "No result",
                "The comparison was not finished, or the page was closed. This game was not "
                + "changed. You can start again at any time.");
            return;
        }

        var result = new TranslationInstaller(_platform).WriteMerged(
            report.Game, descriptor, settled, remote, published.FileHash,
            merge.CountAheadOfServer(settled));

        if (!result.Written)
        {
            await ConfirmationWindow.TellAsync(this, "Nothing was written",
                result.Failure ?? "The file could not be written.");
            return;
        }

        await ConfirmationWindow.TellAsync(this, "Merged",
            "What you chose in the browser is now the translation in this game."
            + (result.KeptPrevious ? "\n\nThe previous file is in Backups." : ""));

        await RereadAsync(report.Game);
    }

    /// <summary>What every dialog says when the site gave no reason of its own — one wording.</summary>
    private const string SiteSilent = "UGT Website did not answer.";

    /// <summary>
    /// The settle button's two labels, written once: the button is labelled where it is built and
    /// labelled again when its act finishes, and the two used to be separate literals.
    /// </summary>
    private const string MergeLabel = "Merge with the published version…";
    private const string DownloadUpdateLabel = "Download the update…";

    /// <summary>Lines, counted so no language has to decode a stray s.</summary>
    private static string Lines(int count) =>
        count == 1 ? "1 line" : $"{Composition.Amount(count)} lines";

    /// <summary>
    /// What this would do to the file in the game, in figures somebody can judge before agreeing.
    ///
    /// 🔴 **Every line here is about THIS file, and nothing else belongs.** It used to end with
    /// "N removed on both sides" — a phrase describing keys that no longer exist anywhere, printed
    /// for a count that also included real deletions from the file in front of the reader. On the
    /// case that prompted this, thirteen of somebody's lines were deleted under a sentence saying
    /// they were already gone from both sides.
    ///
    /// ⚠ Removals lead when there are any. Taking a line and losing one are not the same news, and
    /// the one that loses work is the one somebody must not have to hunt for in a list.
    ///
    /// 🔴 **Four words each, and no subordinate clause.** The replacement first read "13 line(s)
    /// removed from this file — the published version dropped them and nothing here had changed
    /// them", which is a paragraph in somebody's fourth language for a fact they can act on in
    /// three words. Why the publisher dropped them changes nothing about the decision: the decision
    /// is whether losing thirteen lines is acceptable.
    /// </summary>
    private static string Describe(MergeSummary summary, bool blind)
    {
        var parts = new List<string>();

        // ⚠ "from this game", not "here": the window is about one game, and a deictic is the thing
        // that stops meaning anything the moment somebody reads it out of order.
        if (summary.RemovedHere > 0)
            parts.Add($"{Lines(summary.RemovedHere)} deleted from this game");

        if (summary.TakenFromServer > 0)
            parts.Add($"{Lines(summary.TakenFromServer)} taken from the published version");
        if (summary.KeptHere > 0) parts.Add($"{Lines(summary.KeptHere)} of yours kept");
        if (summary.Conflicts > 0) parts.Add($"{Lines(summary.Conflicts)} in conflict");

        var text = string.Join(", ", parts) + ".";

        // ⚠ Without an ancestor every disagreement is a conflict, and saying so matters: otherwise
        // a file that was never synced looks like one somebody fought over.
        if (blind && summary.Conflicts > 0)
        {
            text += "\n\nThis translation has no record of its last sync, so every difference counts "
                  + "as a conflict.";
        }

        return text;
    }

    /// <summary>
    /// Publish this game's translation under the account signed into this window.
    ///
    /// ⚠ Two gates, in this order and neither skippable:
    ///
    /// 1. <see cref="ServerIdentity"/> — may this account act for this game at all. A machine holds
    ///    games belonging to different people, and the folder they sit in is shared.
    /// 2. check-uuid — what the upload would BECOME, asked of the server and shown before sending.
    ///    Uploading into a lineage somebody else leads files the work as a contribution to their
    ///    translation; that is a fine thing to choose and a bad thing to discover.
    /// </summary>
    private async Task PublishTranslationAsync(GameReport report, LoaderDescriptor descriptor, Button button)
    {
        var standing = ServerIdentity.For(_settings.Current, report.SiteAccount, BuildInfo.ApiBaseUrl);
        if (!standing.CanAct)
        {
            await ConfirmationWindow.TellAsync(this, "Not under this account",
                standing.Reason ?? "This game is linked to another account.");
            return;
        }

        var token = _settings.Current.ApiToken;
        if (string.IsNullOrWhiteSpace(token)) return;

        var folder = UserDataInventory.DataFolder(report.Game.Path, descriptor);
        if (folder is null)
        {
            await ConfirmationWindow.TellAsync(this, "The file could not be read",
                UserDataInventory.OutsideGameRefusal);
            return;
        }

        var path = Path.Combine(folder, LocalTranslationProbe.TranslationFileName);

        string content;
        try
        {
            content = await File.ReadAllTextAsync(path);
        }
        catch (Exception ex)
        {
            await ConfirmationWindow.TellAsync(this, "The file could not be read", ex.Message);
            return;
        }

        // ⚠ The verb the card chose, put back as it was — or as the server's fresh answer says it
        // should be. A literal here turned "Upload…" into "Publish…" on the first cancelled click.
        var verb = ScopeMark.LabelOf(button) ?? Uploads.Verb(UploadAct.Upload) + "…";

        button.IsEnabled = false;
        ScopeMark.SetLabel(button, "Checking…");

        var publisher = new TranslationPublisher();
        var lineage = await publisher.CheckAsync(report.LocalTranslation?.Uuid ?? "", token);

        if (lineage is not null) verb = Uploads.Verb(lineage.Act) + "…";

        button.IsEnabled = true;
        ScopeMark.SetLabel(button, verb);

        if (lineage is null)
        {
            await ConfirmationWindow.TellAsync(this, "Could not check this translation",
                publisher.LastError ?? SiteSilent);
            return;
        }

        // 🔴 **Which languages, and which of them to ask — decided by the shared rule, not here.**
        // This used to read both from config.json and refuse on "auto", which is the ordinary
        // state of a source nobody has published yet: the mod detects it and only asks at the first
        // publication. The rule says what the mod's own setup panel does — target fixed by the file,
        // source asked once — and on an update or a contribution takes the lineage's pair from the
        // server, which is the only one that will be kept.
        var inFile = report.LocalTranslation is { } local
            ? new PublishLanguages.Pair(local.SourceLanguage, local.TargetLanguage)
            : new PublishLanguages.Pair(null, null);

        var inConfig = LocalTranslationProbe.ReadLanguages(report.Game.Path, descriptor);

        var ask = PublishLanguages.Decide(lineage.Outcome,
                                          new PublishLanguages.Pair(lineage.SourceLanguage, lineage.TargetLanguage),
                                          inFile,
                                          new PublishLanguages.Pair(inConfig.Source, inConfig.Target));

        if (!ask.CanProceed)
        {
            await ConfirmationWindow.TellAsync(this, "Languages are not set", ask.Refusal!);
            return;
        }

        // 🔴 **What this send would BECOME, weighed by the shared rule on the server's answer —
        // and the two acts this tool does not take.** Contributing to somebody else's lineage and
        // forking away from it are decided in the game, on purpose: they are one person's
        // decision about one translation, made with the game in front of them, not something a
        // tool listing twenty games files in a minute. This tool creates a translation and
        // updates this account's own row, Main or branch, and stops there.
        //
        // ⚠ Refused before the work is sent, with the wall named when there is one — its author
        // works alone, the Main is gone, the account behind it erased, the branch closed since —
        // and the way on. Each of those used to be its own dialogue here, and the one that
        // mattered most never fired: the server did not send the Main's refusal to the person
        // about to contribute, so "Send as a contribution" opened on a translation that takes none.
        var act = lineage.Act;

        if (Uploads.DecidedInTheGame(act))
        {
            var wall = lineage.Wall;
            await ConfirmationWindow.TellAsync(this,
                wall is null ? "Decided in the game" : "This translation cannot take a contribution",
                wall is null ? Uploads.OnlyInTheGame : wall + "\n\n" + Uploads.OnlyInTheGame);
            return;
        }

        // 🔴 **A branch follows its Main's game** (user, 2026-10-05): when the lineage is filed
        // under another game than the one confirmed in this game, the update waits for Switch game
        // — the site would refuse it (`game_changed`). The socle's wall, said before the work is
        // sent; the line under the game's name on the card offers the switch.
        var confirmedGame = GameConfigWriter.ReadGameChoice(report.Game.Path, descriptor);
        if (lineage.GameWall(confirmedGame) is { } gameWall)
        {
            await ConfirmationWindow.TellAsync(this, "Switch game first", gameWall);
            return;
        }

        // 🔴 **Whether it is finished is the author's own word**, and it is asked here because it
        // belongs to the same act. The site has offered it from the start and the mod now does;
        // this window was the only one of the three that could not say it.
        //
        // ⚠ A contribution inherits its Main's, exactly as the server decides and as the other two
        // products say — so nothing is offered for one, rather than a control that does nothing.
        // Updating one's own branch IS this tool's to do: the first act was taken in the game.
        var branchWork = lineage.OnABranch;

        // ⚠ Starts on what the SERVER holds for our own row — not on MatchingOnline, which is the
        // lineage's public translation and belongs to somebody else whenever we are a branch.
        var alreadyComplete = string.Equals(lineage.Status, "complete",
                                            StringComparison.OrdinalIgnoreCase);

        var body = lineage.Describe() + $"\n\nAs {People.Mention(standing.SignedInAs, true)}.";

        // The mod's verb, and nothing else on the button: Upload creates, Update replaces.
        var confirm = Uploads.Verb(act);

        // ⚠ Same source as "finished" right above, and the same reason: this account's own row.
        // Null — an older site, or nothing published yet — starts closed, which is the default
        // anybody publishing for the first time gets.
        var alreadyOpen = lineage.AcceptsBranches == true;

        // 🔴 **One window, the whole act** — the languages it travels under, the description, the
        // link, the two declarations. It used to be two boxes and a sentence, and a first
        // publication reached the site with nothing said about it; "Edit details" then promised
        // that publishing had asked. The mod asks all of it in one act, and so does this now.
        //
        // ⚠ Opened on what the SERVER holds for our own row, never on anything remembered here:
        // everything in it is sent back as the new truth, so a stale description would be quietly
        // restored. Nothing published yet means nothing to restore.
        var heading = branchWork
            ? "Update your contribution?"
            : $"{confirm} this translation?";

        // 🔴 **On a first publication the GAME is confirmed with the site before anything is filed
        // under it**, as the mod has always done: by Steam id, else by name with the person picking
        // from the site's answers. The server creates a game around whatever name arrives, and
        // one created from a repack's folder is a translation nobody else finds. Nothing is asked
        // on an update: the lineage already names its game and the server ignores any other.
        // ⚠ With this account's token: the game search reaches the stores on the site's quota and
        // only answers a named caller. Sent without one it was refused, and the refusal read as
        // "the site could not be reached".
        var api = new CatalogApiClient();
        // ⚠ Its own client: the two questions can be in flight together, and LastError is the
        // search's sentence under its field — the adult question must not overwrite it.
        var adultApi = new CatalogApiClient();
        // The name the card shows, as Change does: the Unity product name can be a short internal
        // one ("wtl") that no store knows. It still travels, apart, as what was read on disk
        // (`game_read.product_name`) — the key other machines resolve with.
        var game = ask.SourceIsAsked
            ? new GameToConfirm(report.Game.Name, report.Game.SteamAppId,
                                (query, steamId) => api.SearchGamesAsync(query, steamId, token),
                                () => api.LastError,
                                (steamId, name, pick) => adultApi.GameAdultAsync(steamId, name, pick, token),
                                // The game confirmed with Change before publishing: shown as it is.
                                confirmedGame)
            : null;

        var edited = await TranslationDetailsWindow.PublishAsync(
            this, heading, body, ask, _platform,
            lineage.Notes, lineage.ResourcesUrl, alreadyComplete, branchWork, alreadyOpen, confirm,
            game);

        if (!edited.Saved) return;

        // The source of a first publication is what was just declared; every other case is the
        // fixed pair the rule handed back. The window cannot close on an empty one — see
        // TranslationDetailsWindow.Acceptable — so a null here is a caller mistake, not a user's.
        var source = ask.SourceIsAsked ? edited.SourceLanguage : ask.Source;
        var target = ask.Target;

        if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(target))
        {
            await ConfirmationWindow.TellAsync(this, "Nothing was published",
                "Choose the source and target languages first.");
            return;
        }

        button.IsEnabled = false;
        ScopeMark.SetLabel(button, "Publishing…");

        // ⚠ Null on any branch work: the server makes a branch inherit its Main's, and sending a
        // value would be this window deciding something it has no say in.
        var status = branchWork ? null : (edited.Finished ? "complete" : "in_progress");

        // 🔴 **Sent as the window holds them, never omitted.** The endpoint writes these two from
        // the request on every update, so leaving them out stores null — and this window erased,
        // on each publish, the description and the link their author had written in the game or
        // on the site. The window opened on the server's values and hands back what is now wanted,
        // the empty string included: that is how a link gets cleared on purpose.
        // ⚠ The name Unity wrote, not the one on screen: it is what the site records as
        // `unity_name`, and what every other machine will search this game with. The display name
        // can be a store manifest or a repack's folder, which nobody else can reproduce.
        // The game as confirmed with the site on a first publication — its name and id, which are
        // what the server resolves on — and this machine's reading everywhere else.
        var published = await publisher.PublishAsync(content, token,
                                              edited.GameSteamId ?? report.Game.SteamAppId,
                                              edited.GameName ?? report.Game.ProductName ?? report.Game.Name,
                                              source, target,
                                              notes: edited.Notes, status: status,
                                              resourcesUrl: edited.ResourcesUrl,
                                              // ⚠ Null on branch work, exactly like status: a
                                              // contribution does not decide this for the Main.
                                              acceptsBranches: branchWork ? null : edited.AcceptsContributions,
                                              company: report.Game.CompanyName,
                                              adultDeclared: edited.AdultDeclared,
                                              // 🔴 The site's answer taken, as it was given — the
                                              // site files the translation under THAT game. On an
                                              // update, the game confirmed in this game: the site
                                              // holds a branch to its Main's game with it.
                                              pick: edited.GamePick ?? confirmedGame?.AsPick(),
                                              // What this machine read in the game's files: the
                                              // key other machines resolve the game by comes from
                                              // here, never from the title picked.
                                              read: new GameRead(report.Game.ProductName, report.Game.CompanyName,
                                                                 report.Game.SteamAppId, report.Game.SteamAppIdFrom));

        button.IsEnabled = true;
        ScopeMark.SetLabel(button, verb);

        if (published is null)
        {
            await ConfirmationWindow.TellAsync(this, "Nothing was published",
                publisher.LastError ?? SiteSilent);
            return;
        }

        // 🔴 **The file now says it is in step with what was sent** — the hash the site answered,
        // the ancestor, nothing left to publish — as the mod writes it after its own upload. Left
        // out, the card went on saying "Unpublished changes" with Update lit (2026-09-25).
        var noted = new TranslationInstaller(_platform).NotePublished(
            report.Game, descriptor, content, published.FileHash,
            published.Id > 0 ? published.Id : null, (source, target));

        // 🔴 **The source just declared goes into the game, exactly as taking a published
        // translation writes it.** It is the same fact from the same authority — the author
        // stated it and the server now keeps it — and the mod does the same after its own upload
        // (UploadPanel: "Source language recorded from upload"). Left unwritten, the mod would go
        // on prompting without a source for every line it translates in this game, and strict
        // source language would have nothing to enforce, until a launch signed in fetched it back.
        if (ask.SourceIsAsked) WriteSourceLanguage(report, descriptor, source);

        // 🔴 **The game is fixed by the publication** (user, 2026-10-05: "la publication, ça répond
        // normalement à toutes tes questions"): the game picked on a first one becomes this game's
        // confirmed game; on an update with nothing confirmed yet, the lineage's game is taken as it
        // stands (GameChoices.Adopt). A choice already confirmed is never replaced here.
        var fixedGame = edited.GamePick is { } picked && !string.IsNullOrWhiteSpace(edited.GameName)
            ? new GameChoice(picked.Source, picked.Id, edited.GameName!)
            : GameChoices.Adopt(confirmedGame, lineage.Game);
        // The same game with the names the site now gives it — display only (GameChoices.WithNamesOf).
        fixedGame = GameChoices.WithNamesOf(fixedGame, lineage.Game) ?? fixedGame;
        if (fixedGame is not null && fixedGame != confirmedGame)
            new GameConfigWriter(_platform).WriteGameChoice(report.Game.Path, descriptor, fixedGame);

        var sent = branchWork
            ? "Your contribution is updated. It is waiting for the Main's owner to review it."
            : "Your translation is published.";

        // ⚠ Said when the file could not be marked: the work IS published, and only this game's
        // reading of it lags — UGT Mod settles it at its next launch signed in.
        if (!noted.Written)
            sent += $"\n\nThis game's file could not be marked as published ({noted.Failure}). "
                  + "UGT Mod will update it at the next game start.";

        await ConfirmationWindow.TellAsync(this, "Sent", sent);

        // 🔴 **The account's lineages are read again**: the sync verdict compares this file with
        // the account's own published row, and that row's hash is the one that just changed. Kept
        // from before, the card compared the new file with the old version and said "Update
        // available" — or, with the file unmarked, "Unpublished changes".
        _lineages.Forget();
        await _lineages.EnsureAsync(ApiTokenForLookups);

        // ⚠ The whole screen: the row and the card, from the fresh lineages.
        await RepublishAsync();
    }

    /// <summary>
    /// Change what is SAID about a published translation: its description, the link to what it
    /// needs, and — on a translation of one's own — whether its author calls it finished.
    ///
    /// 🔴 **Not a publication.** It goes to its own endpoint and sends no file, so a description
    /// fixed months later does not drag along whatever the local translation has gained since. The
    /// two acts were one for as long as the only way to change a word was to upload.
    ///
    /// ⚠ **Open to a contributor too**, minus the one thing that is not theirs to say. Proposing a
    /// clearer description, or the link to the fonts the contribution needs, IS contributing.
    ///
    /// ⚠ The lineage is asked BEFORE the window opens, so what it shows is what the server holds
    /// rather than what this machine last saw — everything in it is sent back as the new truth,
    /// and a stale description would be quietly restored.
    /// </summary>
    private async Task EditTranslationDetailsAsync(GameReport report, Button button)
    {
        var standing = ServerIdentity.For(_settings.Current, report.SiteAccount, BuildInfo.ApiBaseUrl);
        if (!standing.CanAct)
        {
            await ConfirmationWindow.TellAsync(this, "Not under this account",
                standing.Reason ?? "This game is linked to another account.");
            return;
        }

        var token = _settings.Current.ApiToken;
        if (string.IsNullOrWhiteSpace(token)) return;

        button.IsEnabled = false;
        ScopeMark.SetLabel(button, "Checking…");

        var publisher = new TranslationPublisher();
        var lineage = await publisher.CheckAsync(report.LocalTranslation?.Uuid ?? "", token);

        button.IsEnabled = true;
        ScopeMark.SetLabel(button, "Edit details…");

        if (lineage is null)
        {
            await ConfirmationWindow.TellAsync(this, "Could not check this translation",
                publisher.LastError ?? SiteSilent);
            return;
        }

        // ⚠ Nothing published means nothing to describe. Said rather than greyed: the button is
        // drawn before this answer is known, so its refusal has to arrive as a sentence.
        // ⚠ And the sentence is TRUE now — the publish window asks the description and the link.
        // It said so for two weeks while publishing asked neither (2026-09-05).
        if (!lineage.HasARowOfItsOwn || lineage.RowId is not { } rowId)
        {
            await ConfirmationWindow.TellAsync(this, "Nothing is published yet",
                "Publish this translation first. The description and link are asked when you publish.");
            return;
        }

        // A frozen contribution can no longer be described either — the server refuses the write,
        // so offering the form would only produce an error once it is filled in. The wall is the
        // socle's, the same words the mod's card and button use; forking is the game's act.
        if (lineage.BranchFrozen)
        {
            await ConfirmationWindow.TellAsync(this, "This contribution is frozen",
                (lineage.Wall ?? "This contribution can no longer be sent or described.")
                + "\n\n" + Uploads.OnlyInTheGame);
            return;
        }

        var heading = lineage.OnABranch ? "Contribution details" : "Translation details";

        var edited = await TranslationDetailsWindow.EditAsync(
            this, heading, lineage.Notes, lineage.ResourcesUrl,
            string.Equals(lineage.Status, "complete", StringComparison.OrdinalIgnoreCase),
            lineage.OnABranch,
            lineage.AcceptsBranches == true);

        if (!edited.Saved) return;

        button.IsEnabled = false;
        ScopeMark.SetLabel(button, "Saving…");

        // ⚠ Null on a branch, and refused by the server if it were not: a contribution inherits
        // whether it is finished. MayDeclareFinished is the shared answer, not a second reading.
        var status = lineage.MayDeclareFinished
            ? (edited.Finished ? "complete" : "in_progress")
            : null;

        // ⚠ Null on a branch, exactly like the status above: the decision belongs to the Main of
        // the lineage, and a contributor sending it would answer for somebody else's translation.
        var contributions = lineage.MayDecideContributions ? edited.AcceptsContributions : (bool?) null;

        var saved = await publisher.UpdateDetailsAsync(rowId, token, edited.Notes,
                                                       edited.ResourcesUrl, status, contributions);

        button.IsEnabled = true;
        ScopeMark.SetLabel(button, "Edit details…");

        if (!saved)
        {
            await ConfirmationWindow.TellAsync(this, "Nothing was changed",
                publisher.LastError ?? SiteSilent);
            return;
        }

        // ⚠ redraw: this changed the SITE. The file on this machine is untouched, so the reading
        // would find the game exactly as it was and skip drawing the badge that just moved.
        await RereadAsync(report.Game, redraw: true);
    }

    /// <summary>
    /// What can be DONE with the translation on this machine: edit it, publish it, settle it
    /// against the published one.
    ///
    /// ⚠ **This is the part that used to be missing.** Everything above informs — how complete the
    /// file is, where it stands against the server — and the only action offered was to replace it
    /// with somebody else's. Publishing meant launching the game and finding the mod's upload
    /// panel, which this very card told people to go and do.
    ///
    /// ⚠ **Nothing here decides on the user's behalf.** The verdict is read from
    /// <see cref="GameReport.Sync"/> — the shared rule, the same one the mod reaches — and each
    /// button says what it will do before it does it.
    /// </summary>
    /// <param name="heading">
    /// False inside a card that is already about this translation. On the Set up tab the block sits
    /// under a section listing what the community has, and needs saying which one it is about;
    /// on Home it follows two lines describing the very same file, where a title would only
    /// announce what has just been said.
    /// </param>
    /// <summary>
    /// Which two languages the translation in this game goes between, flags first — the same shape
    /// the community list and every other pair in this product use.
    ///
    /// 🔴 **Written because the pair was only ever drawn for a PUBLISHED translation.** It lived
    /// inside <see cref="PublishedBy"/>, so on a file nobody has put on the site — the ordinary
    /// state of a translation being built — the card said how many lines it held, what it was made
    /// of and where it stood, and never what it translates INTO. Nothing was gained by hiding it:
    /// the answer is in the game's own config.json whether or not a server has ever heard of it.
    ///
    /// ⚠ **Which answer wins is <see cref="GameLanguages.PairFor"/>'s**, not this screen's, and it
    /// is the same order of authority the install path already obeys: what was published is what
    /// the file IS, the game's own configuration answers when nothing is published.
    ///
    /// ⚠ An unstated language is written out ("auto-detected", "no target set") rather than left
    /// blank — a game whose target nobody has settled is something to fix, and a gap says nothing.
    /// </summary>
    /// <param name="before">What the pair is, when the card needs saying — "On this machine:".</param>
    /// <param name="after">The size of the file, in the words the card around it already uses.</param>
    /// <summary>
    /// A translation's line with "View on website" at its right end (2026-10-05) — the mod's card
    /// carries the same button on the same line. Only for a file the site knows: the account's own
    /// row in the lineage, else the published one this file matches.
    ///
    /// ⚠ The site picks the page by who is signed in in the BROWSER — My translations on its row for
    /// its author, its page for anybody else (website TranslationController::open): the account
    /// here may not be the browser's, so the page is not chosen here.
    /// </summary>
    private Control WithSiteLink(Control line, GameReport report)
    {
        int? siteId = report.MyPosition is { SiteId: > 0 } mine ? mine.SiteId : report.MatchingOnline?.Id;
        if (siteId is not > 0) return line;

        var site = new Button
        {
            Content = "View on website",
            FontSize = 11,
            Padding = new Avalonia.Thickness(8, 2),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Avalonia.Thickness(12, 0, 0, 0),
        };
        ToolTip.SetTip(site, "Opens this translation on the website: in My translations when it is yours, otherwise its page.");
        site.Click += (_, _) => OpenUrl($"{BuildInfo.WebsiteBaseUrl}/translations/{siteId}");

        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Grid.SetColumn(line, 0);
        Grid.SetColumn(site, 1);
        row.Children.Add(line);
        row.Children.Add(site);
        return row;
    }

    private Control TranslationLanguages(GameReport report, string? before = null,
                                         string? after = null)
    {
        var loaderId = report.InstalledLoader?.Id ?? report.RecommendedLoader?.Id;
        var descriptor = _catalog.Loaders.FirstOrDefault(l => l.Id == loaderId);

        var inGame = descriptor is null
            ? (null, null)
            : LocalTranslationProbe.ReadLanguages(report.Game.Path, descriptor);

        var pair = GameLanguages.PairFor(report.MatchingOnline, inGame);

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
        };

        Control Muted(string text) => new TextBlock
        {
            Text = text,
            FontSize = 12,
            Foreground = Brush("TextMuted"),
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
        };

        if (!string.IsNullOrEmpty(before)) row.Children.Add(Muted(before));

        row.Children.Add(LanguageMark.Named(pair.Source, pair.SourceLabel));
        row.Children.Add(Muted("→"));
        row.Children.Add(LanguageMark.Named(pair.Target, pair.TargetLabel));

        if (!string.IsNullOrEmpty(after))
        {
            row.Children.Add(new TextBlock
            {
                Text = after,
                FontSize = 12,
                Foreground = Brush("TextSecondary"),
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            });
        }

        return row;
    }

    /// <summary>
    /// Whose translation this is, and the one thing a player can give back for it.
    ///
    /// ⚠ **Written because using somebody's work said nothing about them.** Running a downloaded
    /// translation, the tool named no author anywhere — the person whose hours you are playing on
    /// was a hash in a lineage. The name comes first for that reason, before the arrows.
    ///
    /// ⚠ **Who may rate is <see cref="Voting"/>'s answer, restated from the server's own rules** so
    /// an arrow is never drawn for a request that would come back 403. The refusal is always
    /// written out: a dead arrow with no reason is how somebody decides the tool is broken.
    ///
    /// 🔴 **One rule is weaker here than in the mod, and it is stated rather than hidden.** The mod
    /// only offers the arrows after it has actually put translated lines on screen this session —
    /// a rating from somebody who never ran the translation measures nothing. That counter is a
    /// runtime fact the manager cannot see. The nearest honest substitute is used: the local file
    /// has met text in game at some point, which proves the game HAS been played with it, without
    /// proving it was played recently.
    /// </summary>
    private IEnumerable<Control> PublishedBy(GameReport report)
    {
        if (report.MatchingOnline is not { } published) yield break;
        if (string.IsNullOrWhiteSpace(published.Author)) yield break;

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Avalonia.Thickness(0, 8, 0, 0),
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
        };

        // ⚠ **The pair used to open this row, and it has moved to the head of the card** — see
        // TranslationLanguages. It was drawn from the published entry, so a translation nobody had
        // put on the site showed no languages at all: the one property deciding whether the file is
        // any use was shown only for the files somebody else had already vouched for. What is left
        // here is what genuinely belongs to a PUBLISHED translation — who published it, and the
        // rating it carries.
        row.Children.Add(new TextBlock
        {
            Text = "Published by",
            FontSize = 12,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Foreground = Brush("TextMuted"),
        });

        // The name itself louder than the label around it: it is the part worth reading.
        row.Children.Add(new TextBlock
        {
            // One form everywhere, and the "(you)" is a word rather than a colour — see
            // People.Mention. Reading your own name in a list of other people's was, until this,
            // something you had to already know.
            Text = People.MentionOf(published.Author, _settings.Current.ApiUser),
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Foreground = Brush("TextPrimary"),
        });

        // ⚠ Counts from the local file, not from the published entry: the question is whether THIS
        // machine has run the translation, and the published figures describe somebody else's copy.
        var metText = report.LocalTranslation?.Counts is { } counts
                      && (counts.Captured > 0 || counts.Human > 0 || counts.Ai > 0
                          || counts.Validated > 0);

        var block = Voting.Rating(
            signedIn: !string.IsNullOrWhiteSpace(_settings.Current.ApiToken),
            published: true,

            // ⚠ Only the Main's owner is refused. Holding a BRANCH of this lineage does not make
            // the Main yours — it is public and it belongs to somebody else, so the server allows
            // it, and refusing here would silence the people who have worked with it most.
            isYourOwn: report.MyPosition is { IsMain: true },
            hasUsedIt: metText);

        // ── The same picture as the site and the game: ▲ +47 ▼ ────────────────
        //
        // ⚠ Two arrows around a signed count, and the arrow YOU cast is the one that is filled.
        // That filled arrow is the entire "you have already voted" signal, and it has to be the
        // same picture in the three products — not a tick, not a word. An earlier version here
        // said "Good"/"Poor" with a tick, which was a fourth vocabulary for a control that exists
        // twice already.
        var votable = block == RateBlock.None;

        row.Children.Add(votable
            ? RateArrow(report.Game, published, +1)
            : DeadArrow(Voting.Up, Voting.Explain(block)));

        row.Children.Add(new TextBlock
        {
            Text = Voting.CountLabel(published.VoteCount),
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            MinWidth = 34,
            TextAlignment = TextAlignment.Center,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Foreground = Brush(TranslationBadges.ToneKey(Voting.CountTone(published.VoteCount))),
        });

        row.Children.Add(votable
            ? RateArrow(report.Game, published, -1)
            : DeadArrow(Voting.Down, Voting.Explain(block)));

        yield return row;

        if (Voting.Explain(block) is { Length: > 0 } why)
        {
            yield return new TextBlock
            {
                Text = why,
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Avalonia.Thickness(0, 2, 0, 0),
                Foreground = Brush("TextMuted"),
            };
        }
    }

    /// <summary>
    /// An arrow you cannot press, with the reason on it.
    ///
    /// ⚠ Drawn rather than dropped, exactly as the website does for an author looking at their own
    /// translation: the control keeps its shape so the row does not change size between two people
    /// looking at the same game, and hovering says why it is inert.
    /// </summary>
    private Control DeadArrow(string mark, string why)
    {
        var arrow = new TextBlock
        {
            Text = mark,
            FontSize = 13,
            Padding = new Avalonia.Thickness(6, 2),
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Foreground = Brush("TextMuted"),
            Opacity = 0.45,
        };

        if (why.Length > 0) ToolTip.SetTip(arrow, why);
        return arrow;
    }

    /// <summary>
    /// One arrow, filled when it is the one this account cast.
    ///
    /// 🔴 **The filled arrow IS the "you have already voted" signal**, and it is the same picture
    /// on the website and in the game. Not a tick, not a word: somebody who learned it in a browser
    /// has to recognise it here without being told. Two arrows are never filled at once, because
    /// nobody can vote twice — the server keeps one vote per person and replaces it.
    /// </summary>
    private Button RateArrow(GameInstall game, OnlineTranslation published, int value)
    {
        var button = new Button
        {
            Content = value > 0 ? Voting.Up : Voting.Down,
            FontSize = 13,
            Padding = new Avalonia.Thickness(6, 1),
            Foreground = Brush(TranslationBadges.ToneKey(Voting.ArrowTone(value, published.UserVote))),
        };

        ToolTip.SetTip(button, Voting.ArrowTip(value, published.UserVote));

        button.Click += async (_, _) =>
        {
            button.IsEnabled = false;

            // ⚠ One instance, kept: LastError lives on it. Building a second client to read the
            // error would read a fresh object that never made a call.
            var client = new VoteClient();
            var outcome = await client.CastAsync(published.Id, value,
                                                 _settings.Current.ApiToken ?? "");

            if (outcome is null)
            {
                button.IsEnabled = true;
                await ConfirmationWindow.TellAsync(this, "The rating was not recorded",
                    client.LastError ?? SiteSilent);
                return;
            }

            // Written back onto the entry the card was drawn from, then redrawn: the count and the
            // tick both come from the server's answer rather than from what we assumed it would be.
            published.VoteCount = outcome.Count;
            published.UserVote = outcome.Mine;

            // ⚠ redraw: a vote changes the SITE, not this game — so the reading below would find
            // the situation word for word identical and skip the redraw the line above just
            // prepared. Same trap as the button that would not come back after a session ended.
            await RereadAsync(game, redraw: true);
        };

        return button;
    }

    /// <summary>
    /// The door to this translation's own history — one button, built once.
    ///
    /// ⚠ Two callers on purpose: the workbench, and the state where there is no translation at all.
    /// The second is where somebody needs it most, and it is the one that used to be missing.
    /// </summary>
    private Button BackupsButton(GameReport report, LoaderDescriptor descriptor,
                                 ServerStanding standing,
                                 IReadOnlyList<BackupEntry>? known = null)
    {
        var kept = known ?? TranslationBackupStore.List(report.Game.Path, descriptor);

        var back = ScopeMark.Marked(EditSide.Local, "Backups…", standing.CanWriteLocally);

        ToolTip.SetTip(back, kept.Count == 0
            ? "Back up this translation before trying something, so you can restore it."
            : $"{Backups.SavedCount(kept)} saved by you, "
              + $"{kept.Count - Backups.SavedCount(kept)} automatic.");

        back.Click += async (_, _) => await ShowBackupsAsync(report, descriptor);
        return back;
    }

    private IEnumerable<Control> TranslationWorkbench(GameReport report, bool heading = true)
    {
        var loaderId = report.InstalledLoader?.Id ?? report.RecommendedLoader?.Id;
        var descriptor = _catalog.Loaders.FirstOrDefault(l => l.Id == loaderId);
        if (descriptor is null) yield break;

        var standing = ServerIdentity.For(_settings.Current, report.SiteAccount, BuildInfo.ApiBaseUrl);

        // 🔴 **The way back survives having nothing to work on.** Everything below acts on a
        // translation, so with none there is nothing to show — except the copies, which is exactly
        // the state in which somebody needs them: removing the translation is what took the last
        // one. The whole block used to end here, so the backups taken by that very act became
        // unreachable, and the only route left was a file manager.
        //
        // ⚠ Mirror of the reason written over the Backups button below: the way IN must be visible
        // before the risk, and the way BACK after it.
        if (report.LocalTranslation is null)
        {
            var left = TranslationBackupStore.List(report.Game.Path, descriptor);
            if (left.Count == 0) yield break;

            yield return new TextBlock
            {
                // ⚠ Same word as the window, the folder and the button under this line — see the
                // twin of this block on the workbench card.
                Text = "This game has no translation. "
                       + (left.Count == 1 ? "1 backup available." : $"{left.Count} backups available."),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Avalonia.Thickness(0, 12, 0, 0),
                Foreground = Brush("TextSecondary"),
            };

            yield return BackupsButton(report, descriptor, standing, left);
            yield break;
        }

        if (heading)
        {
            yield return new TextBlock
            {
                Text = "This translation",
                FontSize = 12,
                FontWeight = FontWeight.SemiBold,
                Margin = new Avalonia.Thickness(0, 12, 0, 0),
                Foreground = Brush("TextPrimary"),
            };
        }

        // 🔴 **Why nothing here can be used — FIRST, before anything else on this card.**
        //
        // It used to sit under the buttons, and the eye never reached it: the card opened on
        // "Update available", then a sentence about the published version having moved, then a row
        // of greyed buttons. Reported by somebody who stopped there, having understood neither the
        // message nor the greying, and never scrolled to the line that explained both.
        //
        // ⚠ The refusal governs everything below it, so it is read before them. Same reasoning as
        // the two lines it replaced in order: a reason printed after its consequences is a reason
        // nobody reads.
        if (!standing.CanWriteLocally)
        {
            // ⚠ Said FIRST and louder, because it is the wider refusal: nothing on this card can be
            // used at all. Leaving only the publishing reason would explain the greyed Publish and
            // leave somebody wondering why Edit is greyed too.
            yield return new TextBlock
            {
                Text = Standings.ExplainRefusal(standing.Standing, toServer: false),
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Avalonia.Thickness(0, 4, 0, 0),
                Foreground = Brush("StatusWarning"),
            };
        }
        else if (standing.Reason is { } reason)
        {
            yield return new TextBlock
            {
                Text = reason,
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Avalonia.Thickness(0, 4, 0, 0),
                Foreground = Brush(standing.Kind == ServerStandingKind.SignedOut ? "TextMuted" : "StatusWarning"),
            };
        }

        // Where it stands, in the words the mod uses for the same verdict.
        //
        // ⚠ Null is NOT "everything is fine": no translation published for this game, or a file we
        // could not read. Saying "in sync" there would be a claim nothing supports.
        if (report.Sync is { } sync)
        {
            yield return new TextBlock
            {
                // ⚠ **With the number, where there is one.** "This game holds changes the published
                // version does not" and "both have moved" are verdicts without a size: somebody
                // deciding whether to settle a conflict now or later needs to know if it is four
                // lines or four hundred, and the card measured it two blocks above.
                //
                // Only OUR side is counted, and the wording says so. How far the published version
                // has moved cannot be known without fetching it, and inventing a figure for it
                // would be worse than leaving the question open.
                // ⚠ The ecosystem's four words (Up to date / Update available / Unpublished changes /
                // Conflict) lead where they apply, so the mod and this card name a state alike.
                Text = sync switch
                {
                    SyncDirection.InSync => "Up to date with the published version.",
                    SyncDirection.Download => "Update available. This game has no unpublished "
                                            + "changes, so nothing is lost by updating.",
                    // The settings named as the mod names them (« Translation settings changed »):
                    // a game whose only change is a font has no line to count.
                    SyncDirection.Upload => (Unpublished(report), report.LocalTranslation?.SettingsChanged == true) switch
                    {
                        ({ } up, true) => $"Unpublished changes: {Composition.Amount(up, "line", "lines")} and translation settings in this game.",
                        ({ } up, false) => $"Unpublished changes: {Composition.Amount(up, "line", "lines")} in this game.",
                        (null, true) => "Unpublished changes: translation settings in this game.",
                        _ => "Unpublished changes in this game.",
                    },
                    _ => Unpublished(report) is { } mine
                        ? $"Conflict: this game has {Composition.Amount(mine, "unpublished line", "unpublished lines")}, "
                          + "and the published version changed too. Merge them line by line."
                        : "Conflict: this game and the published version both changed. Merge them "
                          + "line by line.",
                },
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Avalonia.Thickness(0, 2, 0, 0),
                Foreground = Brush(sync == SyncDirection.Merge ? "StatusWarning" : "TextSecondary"),
            };
        }

        foreach (var control in PublishedBy(report)) yield return control;

        // ⚠ A WrapPanel, not a StackPanel. Each button now carries the three scope marks before its
        // label, which is some forty pixels more per button — a horizontal stack would have run off
        // the edge of a narrow window with no way to reach the last action.
        var actions = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            ItemSpacing = 8,
            LineSpacing = 8,
            Margin = new Avalonia.Thickness(0, 8, 0, 0),
        };

        // ── Edit, in a browser ────────────────────────────────────────────────
        //
        // Available whoever the file belongs to: editing changes the copy on this machine and
        // nothing else. Ownership only decides what may be PUBLISHED.
        //
        // ⚠ The marks live INSIDE the button, before the label. A label names the verb and never
        // the destination — Edit and Publish do not aim at the same place, and nothing but this
        // says so.
        // ⚠ Guarded on CanWriteLocally, not on CanAct. Editing writes the game's own translation
        // file and touches no server — which is why it was open to everybody, and why it must not
        // be: breaking the setup another user of this computer put in place needs no server at all.
        // 🔴 **A file with no line in it has nothing to publish AND nothing to edit.**
        // A game set up a minute ago holds none: the mod captures them while it is played. Offered
        // there, Publish hands the server a translation that says nothing, and Edit opens a browser
        // session on an empty page — two costs nobody ever collects. Which is why this refusal
        // governs both buttons, and is stated in the words that say what to do instead.
        //
        // ⚠ An unreadable file falls under the same hand, for a different reason: we do not send
        // what we could not read. EntryCount is negative there, never zero.
        var lines = report.LocalTranslation?.EntryCount ?? 0;
        var nothingYet = lines switch
        {
            < 0 => "This game's translation file cannot be read, so it cannot be edited or published.",
            0 => "No lines yet. Play the game so UGT Mod collects its text, then edit or publish.",
            _ => null,
        };

        // 🔴 **And nothing to DESCRIBE when this account holds nothing in this lineage.**
        //
        // Edit details writes a description of a translation PUBLISHED UNDER THIS ACCOUNT. The
        // comment further down says the card cannot know whether one exists, because a
        // contributor's own row never appears in MatchingOnline. That was true when it was
        // written and is not any more: AccountLineages reads /me/translations once and answers
        // exactly this — Main, branch or fork, anything the account holds in that lineage.
        //
        // ⚠ Only once an answer has been READ. Before that, an account whose lineages are still
        // being fetched looks identical to one that owns nothing, and greying on that basis states
        // a guess as a fact — the very reason AccountLineages exposes Known separately.
        //
        // ⚠ This is what the earlier version got too narrowly. Guarding on an empty file caught a
        // game set up a minute ago and missed the ordinary case: hundreds of lines translated for
        // one's own use, in somebody else's lineage, never published. Nothing to edit there either.
        var noDetailsYet = _lineages.Known && _lineages.For(report.LocalTranslation?.Uuid) is null
            ? "Nothing is published under this account for this game. Publish first to add a "
              + "description."
            : null;

        var edit = ScopeMark.Marked(EditSide.Local, "Edit in browser",
                                    MayWriteNow(report, standing) && nothingYet is null);
        ExplainIfRunning(report, edit);
        edit.Click += async (_, _) => await OpenLocalEditorAsync(report, descriptor, edit);
        actions.Children.Add(edit);

        // ── Publish ───────────────────────────────────────────────────────────
        //
        // The one action that leaves this machine.
        //
        // ⚠ **Two refusals, not one.** The account may not be allowed to act (standing.CanAct),
        // and separately there may be nothing to send. Offering a live Publish on a file already
        // in step invites somebody to re-send what is already there; the merge button beside it
        // has always followed that rule and this one did not.
        //
        // ⚠ Greyed rather than hidden, and that is a choice: Publish is the product's main act,
        // and one that vanishes reads as "I have lost the right to publish" rather than "there is
        // nothing to publish". A greyed control with its reason under it says which.
        var nothingToSend = report.Sync switch
        {
            SyncDirection.InSync => "Up to date with the published version. Nothing to send.",

            // Behind means the site moved and this file did not. Publishing would push older
            // content over newer, which is not an update, it is a rollback nobody asked for.
            SyncDirection.Download => "A newer version is published. Download it first.",

            // Both moved. Publishing now would drop whatever the other side gained.
            SyncDirection.Merge => "Both sides changed. Merge first, or the published changes would "
                                 + "be lost.",

            _ => null,
        };

        // ⚠ **Before Publish, and that is the reading order.** When both sides have moved, Publish
        // is refused with "settle the difference first" — so the button that settles it cannot
        // come after the refusal, two controls further along. The remedy goes in front of the
        // thing it unblocks.

        // ── Settle the difference ─────────────────────────────────────────────
        //
        // ⚠ Only offered when there IS something to settle. A merge button on a file in step with
        // the server invites somebody to fix what is not broken.
        if (report.Sync is SyncDirection.Merge or SyncDirection.Download
            && report.MatchingOnline is not null)
        {
            // 🔴 **One button, two acts, and they do NOT leave things on the same side.**
            //
            // Merging ends with a reconciled file that exists HERE and nowhere else, so Local.
            // Taking what changed online ends with this machine carrying the published version —
            // which is Both ONLY if that published version is ours. On somebody else's, nothing
            // published under our name moved, and the answer is Local again.
            //
            // ⚠ It was Both for both, on the reasoning "reads the published version, writes here,
            // the pair is what makes it Both". Two mistakes in one: the strip answers what is true
            // AFTER rather than which files were touched, and the side that counts is OURS. A Main
            // owner taking a stranger's translation would have been told they were in step at the
            // moment their own published copy stopped matching what they run.
            var merging = report.Sync == SyncDirection.Merge;
            var oursOnline = !merging
                             && standing.SignedInAs is { Length: > 0 } me
                             && string.Equals(report.MatchingOnline.Author, me,
                                              StringComparison.OrdinalIgnoreCase);

            var merge = ScopeMark.Marked(
                EditScope.SideAfter(onThisMachine: true, yourPublishedCopy: oursOnline),
                merging ? MergeLabel : DownloadUpdateLabel,
                MayWriteNow(report, standing));
            ExplainIfRunning(report, merge);
            merge.Click += async (_, _) => await MergeWithPublishedAsync(report, descriptor, merge);
            actions.Children.Add(merge);
        }

        // ── Give up on the local changes ──────────────────────────────────────
        //
        // 🔴 **Merging is not the only answer to "the two differ".** Sometimes the local changes
        // are not worth keeping — a test, a line typed by mistake, an afternoon of AI output
        // somebody would rather drop — and the wanted outcome is simply the published version as
        // it stands. Without this the only route was: remove the translation, find it again in the
        // list, select it, apply. Four steps to say "forget mine".
        //
        // ⚠ Offered whichever way the two have drifted, including when only THIS side moved: that
        // is precisely the case where somebody wants their changes gone and nothing else to
        // happen. Merge, above, keeps both sides; this one does not pretend to.
        if (report.MatchingOnline is { } onServer
            && report.Sync is SyncDirection.Upload or SyncDirection.Merge
            && report.LocalTranslation is not null)
        {
            // Ours online? Then afterwards both carry the same thing. Somebody else's, and only
            // this machine changed — nothing published under our name moved. Same reading as the
            // merge button right above, and for the same reason.
            var oursPublished = standing.SignedInAs is { Length: > 0 } who
                                && string.Equals(onServer.Author, who, StringComparison.OrdinalIgnoreCase);

            var takeTheirs = ScopeMark.Marked(
                EditScope.SideAfter(onThisMachine: true, yourPublishedCopy: oursPublished),
                "Take the published version…",
                MayWriteNow(report, standing));

            ToolTip.SetTip(takeTheirs, Unpublished(report) is { } dropped
                ? $"Replaces this game's file with the published version. The "
                  + $"{Composition.Amount(dropped, "unpublished line is", "unpublished lines are")} "
                  + "backed up, not merged."
                : "Replaces this game's file with the published version.");

            ExplainIfRunning(report, takeTheirs);
            takeTheirs.Click += async (_, _) =>
                await TakeSelectedTranslationAsync(report, onServer, replacing: true);

            actions.Children.Add(takeTheirs);
        }

        // 🔴 **The button says what the send would BECOME, in the mod's word, and stays shut on the
        // two acts this tool does not take.** It said "Publish…" whatever the lineage — over a
        // Main that works alone, over a branch whose Main is gone — and the role was only
        // discovered on the click, by the server. The card knows the role before the click: the
        // lineage listing says whether this account holds a row, the community entry says who
        // leads it and whether they take contributions.
        //
        // ⚠ The verb is a reading of what is known NOW. Before the lineage listing has answered,
        // `yours` is null and the socle keeps its older reading; the redraw that follows the
        // answer corrects the word, and the click path decides on the server's fresh answer
        // either way.
        var myRow = report.MyPosition;
        var theirEntry = report.MatchingOnline;
        var publication = Publications.Of(hereOnDisk: true,
                                          onTheSite: theirEntry is not null,
                                          yours: _lineages.Known ? myRow is not null : null);
        var onABranch = myRow is { IsMain: false };
        var act = Uploads.ActOf(publication, onABranch,
                                myRow?.AcceptsBranches ?? theirEntry?.AcceptsBranches,
                                myRow?.MainMissing, myRow?.MainAbandoned, myRow?.BranchFrozen)
                  ?? UploadAct.Upload;

        // Contributing and forking are the game's acts — see Uploads. Said under the button, with
        // the wall when there is one, so a grey verb is never a verb without a reason.
        //
        // ⚠ The wall's WAY OUT, not the whole: this card already states the fact — the "Solo
        // work" chip for a Main working alone, the sentence under the name for a branch whose
        // Main is gone, ownerless or closed. Whole, the same fact stood twice ten centimetres
        // apart, which is the one event told once per screen rule (2026-09-18). The dialog that
        // refuses a click keeps the whole: it is a window with no card.
        var inTheGame = Uploads.DecidedInTheGame(act)
            ? Uploads.WallOf(publication, onABranch, theirEntry?.Author,
                             myRow?.AcceptsBranches ?? theirEntry?.AcceptsBranches,
                             myRow?.MainMissing, myRow?.MainAbandoned, myRow?.BranchFrozen)?.WayOut is { } wayOut
                ? wayOut + " " + Uploads.OnlyInTheGame
                : Uploads.OnlyInTheGame
            : null;

        // ⚠ Both, not Server. What is sent is the file from this game, so afterwards the published
        // translation and this machine carry the same thing. Server would mean "the published
        // version has the result and this machine does not", which cannot happen from a tool that
        // is sending the machine's own file.
        // ⚠ Shut while the game runs: publishing now writes the game's file afterwards (NotePublished),
        // and the mod rewrites that file whole from memory — it would also be sending whatever the
        // mod had last saved, not what it holds.
        var publishRunning = _running.IsRunning(report.Game);
        var publish = ScopeMark.Marked(EditScope.SideAfter(onThisMachine: true, yourPublishedCopy: true),
                                       Uploads.Verb(act) + "…",
                                       standing.CanAct && nothingYet is null && nothingToSend is null
                                       && inTheGame is null && !publishRunning);
        if (publishRunning) ToolTip.SetTip(publish, GameWrites.RunningRefusal);
        publish.Click += async (_, _) => await PublishTranslationAsync(report, descriptor, publish);
        actions.Children.Add(publish);

        // ── What is said about it ─────────────────────────────────────────────
        //
        // ⚠ Deliberately NOT guarded on nothingToSend. This is the one action that exists
        // precisely for when there is nothing left to publish: a description written after the
        // fact, a link that moved, a translation its author now calls finished.
        //
        // ⚠ Server, not Both: it changes what the site holds and writes nothing on this machine.
        //
        // ⚠ MatchingOnline cannot answer whether this is published — it is the lineage's PUBLIC
        // translation, and a contributor's own row is not in it. **AccountLineages can**, and does:
        // see noDetailsYet above. Offering to edit a description that does not exist sends the
        // reader to find that out for themselves.
        //
        // ⚠ The cloud mark is right and stays: what this writes lands on the site and nothing of
        // it on this machine. It looked wrong only because the button was offered where there was
        // nothing published to write about — the mark was reporting the fault, not causing it.
        var details = ScopeMark.Marked(EditScope.SideAfter(onThisMachine: false, yourPublishedCopy: true),
                                       "Edit details…", standing.CanAct && noDetailsYet is null);
        details.Click += async (_, _) => await EditTranslationDetailsAsync(report, details);
        actions.Children.Add(details);

        // ── Clear the way for another one ─────────────────────────────────────
        //
        // 🔴 **Here, not in the uninstall dialogue.** Removing a translation to start a different
        // one is not taking the mod out of a game; it was only reachable by opening a screen
        // titled "Uninstall" and ticking one box out of three. The act belongs beside the
        // translation it acts on, on the tab about this game rather than the one about its
        // machinery.
        //
        // ⚠ Local: the published translation is untouched, which is precisely what makes this
        // safe to offer. Somebody who published can take theirs back afterwards, with their role.
        // That is the whole reason the philosophy is "publish, then switch freely".
        if ((report.LocalTranslation?.EntryCount ?? 0) != 0 || report.LocalTranslation is not null)
        {
            // ⚠ "Local" is said in words as well as by the mark. The mark tells a reader who has
            // learnt this interface; the word tells everyone else, and on the one button that
            // takes a translation out of a game, being clear twice costs nothing.
            var clear = ScopeMark.Marked(EditSide.Local, "Remove local translation…",
                                         MayWriteNow(report, standing));
            ExplainIfRunning(report, clear);
            clear.Click += async (_, _) => await RemoveTranslationAsync(report, descriptor);
            actions.Children.Add(clear);
        }

        // This translation's own history: copies taken by an action, and copies somebody asked for.
        //
        // 🔴 **Always offered, even at zero.** It used to appear only once something had been
        // replaced — so the one way to take a copy BEFORE doing something risky was invisible
        // until after the risk had been taken. The panel is where somebody learns the mechanism
        // exists, and the only useful moment to learn it is beforehand.
        //
        // ⚠ The words, the two families and their limits come from Backups, so this window and
        // the mod's own panel describe the same folder identically.
        if (descriptor is not null) actions.Children.Add(BackupsButton(report, descriptor, standing));

        yield return actions;

        // ⚠ **The account refusals moved to the TOP of this card** — they govern every control
        // below, and printed here they were read after their own consequences. What stays is the
        // one explanation that belongs beside the buttons: nothing to send, or nothing yet to send
        // it from.
        //
        // ⚠ **The guard is spelled out because the `else` that carried it is gone.** This used to
        // be the third arm of an if/else chain, so it could only run when neither account refusal
        // did. Dropping the condition would stack two reasons on one card and leave somebody
        // fixing the second while the first still stands.
        // ⚠ The game's acts come last in the ladder: an empty file or nothing to send governs
        // more than one button, and there is no point naming a wall in front of a send that has
        // nothing to send.
        if (standing.CanWriteLocally
            && standing.Reason is null
            && (nothingYet ?? nothingToSend ?? inTheGame) is { } why)
        {
            // ⚠ The empty file comes FIRST: it governs two buttons where the sync reason governs
            // one, and a game with no line cannot be in any sync state worth explaining.
            yield return new TextBlock
            {
                Text = why,
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Avalonia.Thickness(0, 4, 0, 0),
                Foreground = Brush("TextMuted"),
            };
        }
    }

    /// <summary>
    /// The mod loader: which one, which version, and the one thing to do about it.
    ///
    /// Its own card because it is somebody else's software on somebody else's release schedule.
    /// It used to share a block — and a button — with the plugin, which meant the only way to
    /// bring a loader up to date was to reinstall the mod at the same time, and neither version
    /// could be shown next to the other.
    /// </summary>
    // ─────────────────────────────────────────────────────────────────────────────────────────
    // THE GAME CARD'S CONVENTIONS — decided once, here, because they were being decided per
    // section. The loader hid a button the mod greyed out for the same reason, and a reader had
    // to learn each section separately to know whether an absent control meant "never" or "not
    // now". Every section below obeys these three rules.
    //
    //  · GREYED — the act belongs here and will become possible again. The reason is said next
    //    to it, and the way out is within reach: close the game, set up a translator. A greyed
    //    button is a promise for later.
    //
    //  · ABSENT — the act has nothing to work on in this situation: no receipt to remove, no
    //    loader that is ours, no eligible loader at all. It is replaced by a sentence whenever
    //    its absence could be read as something having gone wrong.
    //
    //  · ONE "primary" PER SECTION — the section's own verb, and only it. The one-click is not
    //    dressed as a fourth: it stands apart by living in the fixed bar at the bottom.
    //
    // ⚠ A running game GREYS anything that writes into it — install, remove, apply — because the
    // files come back the moment it closes. It does NOT grey "Play": there the running game is
    // not an obstacle, it is the act already done, and the only thing a second press could do is
    // start a second copy. Same fact, two readings, and the rule above is what tells them apart.
    //
    //  · WORDING — name the subject, then the consequence. "It was here before you started using
    //    this tool" said nothing about WHICH loader, WHICH version, or who "this tool" was: three
    //    blanks the reader had to fill in to make sense of one sentence. Write the loader and its
    //    version, the game's name, the file — and say "UnityGameTranslator Manager", never "this
    //    tool" and never a bare "it". Two short sentences beat one long one, and a sentence that
    //    only sets a mood beats nothing at all.
    //
    //  · COLOUR SAYS WHAT KIND OF SENTENCE IT IS, and it is not decoration:
    //      StatusError   — broken or impossible. Nothing to try here.
    //      StatusWarning — a LIMIT or a risk: what we will not do, what could be lost. "This
    //                      loader is not ours, so it is never updated from here" is this one.
    //      StatusInfo    — something is available, an act is offered.
    //      StatusSuccess — the state somebody wanted is reached.
    //      muted/opacity — context. Nothing to decide, nothing at stake.
    //    ⚠ A warning faded to 0.65 with no colour reads as a footnote, which is exactly how the
    //    "not installed by us" line ended up looking less important than the version above it.
    // ─────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// "Use another build" — the five most recent builds the publisher currently offers.
    ///
    /// ⚠ **Folded away, and that is the design.** Taking an older build is a repair, done when a
    /// game refuses the current one; showing five versions beside three loaders would put fifteen
    /// lines on a card that answers "what do I install here" for everybody else.
    ///
    /// ⚠ **Nothing is fetched until it is opened.** Resolution costs two publishers a request, and
    /// unauthenticated GitHub allows sixty an hour per address.
    ///
    /// ⚠ A source that does not answer falls back to the pinned entry AND SAYS SO. Quietly
    /// installing a two-year-old build because a page timed out is precisely the failure this
    /// whole change exists to end.
    /// </summary>
    /// <param name="loader">
    /// The loader this card would install. Fixed for the life of the rendering: picking another
    /// loader redraws the card (LoaderSection), so this list is never about a loader the reader has
    /// already moved away from.
    /// </param>
    /// <param name="changed">Called when the build held for this game changes — the words that
    /// name the version (the loader picker, the one-click's steps) follow it.</param>
    private Control BuildChooser(GameReport report, LoaderDescriptor loader, Action changed)
    {
        var path = report.Game.Path;

        // ⚠ The builds themselves are the entries — no wrapper, because a build already knows how
        // to describe itself and the caller wants the build back, not a tag standing for one.
        var builds = new SearchPicker
        {
            Width = 300,
            IsEnabled = false,
            TextOf = item => (item as LoaderBuild)?.Describe() ?? "",
        };
        var note = Ui.Note("");
        note.Margin = new Avalonia.Thickness(0, 4, 0, 0);

        var body = new StackPanel { Spacing = 4 };
        body.Children.Add(builds);
        body.Children.Add(note);

        var expander = new Expander
        {
            Header = "Use another build",
            FontSize = 12,
            Content = body,
            Margin = new Avalonia.Thickness(0, 2, 0, 0),

            // ⚠ Open when a build is held for this game: the card is redrawn after every act, and
            // a folded expander over a held build would hide the one choice that changes the install.
            IsExpanded = LoaderPicks.BuildFor(path, loader.Id) is not null,
        };

        var loaded = false;

        // 🔴 **One request at a time — so we ask ONCE per gesture.** Two triggers can fire for a
        // single opening, and each one is a request to a publisher. GitHub allows sixty an hour per
        // address, unauthenticated: sending two where one answers spends somebody's quota to draw
        // the same lines twice — and both runs filled the list, every build shown twice.
        //
        // ⚠ The list is cleared AFTER the await, not before: emptying first blanked the list for the
        // length of a network call for nothing.
        var asking = false;

        async Task LoadAsync()
        {
            if (asking) return;
            asking = true;

            builds.IsEnabled = false;
            Ui.Say(note, $"Checking {loader.Display} versions...");

            var channel = ChannelOf(loader);

            IReadOnlyList<LoaderBuild> found;
            try
            {
                found = await new LoaderBuildResolver()
                    .ResolveAsync(loader, channel, count: 5).ConfigureAwait(true);
            }
            finally
            {
                // 🔴 **In a finally, or a throw locks this loader out for good.** The flag is what
                // stops a second request; released only on the way through, an exception would
                // leave it set and every later attempt would short-circuit on a load that is not
                // running. The expander would then never fill again, with nothing on screen saying
                // why. ResolveAsync catches its own failures today — this must not depend on that.
                asking = false;
            }

            builds.Items.Clear();

            foreach (var build in found)
            {
                builds.Items.Add(build);
            }

            // The build held for this game when there is one, by version — the list was fetched
            // again, so the objects are new — and the newest otherwise.
            var held = LoaderPicks.BuildFor(path, loader.Id);
            builds.Reselect(found.FirstOrDefault(b => b.Version == held?.Version)
                            ?? (found.Count > 0 ? found[0] : null));
            builds.IsEnabled = found.Count > 1;

            // ⚠ **`loaded` only when the answer came from the publisher.** A pinned fallback means
            // the source could not be reached; marking that as loaded would freeze the catalogue's
            // entry in place for the life of the card, and reopening the expander would keep
            // showing it long after the network came back.
            // Amber when only the pinned build is left: it can be far behind, and that is a risk.
            if (found[0].IsPinnedFallback)
                Ui.Say(note, $"Could not reach {loader.Display}'s download site. Only the version in "
                             + "the loader list is available, and it may be old.", Tone.Warning);
            else
                Ui.Say(note, $"From {found[0].SourceLabel}. The newest is used unless you pick another.");

            loaded = !found[0].IsPinnedFallback;
        }

        expander.Expanding += async (_, _) =>
        {
            if (!loaded) await LoadAsync();
        };

        // Only what is CHOSEN here counts, and only while it differs from the newest — the build
        // used when nobody picks one (see LoaderPicks: an answer equal to the default is not held).
        //
        // 🔴 Nothing held never means "use the pinned archive": that is how the tool once installed
        // something other than what it announced — the card named the resolved build
        // (6.0.0-be.785), this expander is folded by default, and every ordinary install fell back
        // to the pinned 6.0.0-pre.2. BuildPlan keeps the plan's own resolved build when nothing is
        // held.
        builds.SelectionChanged += (_, _) =>
        {
            if (builds.SelectedItem is not LoaderBuild picked) return;

            if (builds.Items.OfType<LoaderBuild>().FirstOrDefault() is { } newest && picked.Version != newest.Version)
                LoaderPicks.PickBuild(path, loader.Id, picked);
            else
                LoaderPicks.ForgetBuild(path);

            changed();
        };

        // ⚠ Folding it is going back to the newest, as it always was — what is out of sight is not
        // what gets installed.
        expander.PropertyChanged += (_, e) =>
        {
            if (e.Property != Expander.IsExpandedProperty || expander.IsExpanded) return;
            if (LoaderPicks.BuildFor(path, loader.Id) is null) return;

            LoaderPicks.ForgetBuild(path);
            builds.Reselect(builds.Items.OfType<LoaderBuild>().FirstOrDefault());
            changed();
        };

        // Drawn open over a held build: its list is fetched now, since no opening gesture will come.
        if (expander.IsExpanded) Dispatcher.UIThread.Post(async () => await LoadAsync());

        return expander;
    }

    /// <summary>
    /// A loader as the card names it: with the version that would be installed.
    ///
    /// ⚠ **No version where the version depends on a channel we have not resolved.**
    /// loader.Version is what the catalog PINS — 6.0.0-pre.2 for BepInEx 6 — and printing it beside a
    /// game set to Bleeding Edge stated the opposite of what installing would do. So: the build held
    /// for this game, then the resolved version when the background pass has brought it in, the
    /// pinned one when the loader has no channel to be wrong about, and the bare name in between.
    ///
    /// ⚠ The same order BuildPlan follows to choose the build (held, then resolved, then pinned) —
    /// it is what lets the picker and the one-click's steps name what the click installs.
    /// </summary>
    private string LoaderNamed(LoaderDescriptor loader, string gamePath)
    {
        var channel = ChannelOf(loader);

        var version = LoaderPicks.BuildFor(gamePath, loader.Id)?.Version
                      ?? LoaderBuildResolver.Known(loader, channel)?.Version
                      ?? (loader.Sources.Count > 1 ? null : loader.Version);

        return version is null ? loader.Display : $"{loader.Display} {version}";
    }

    /// <summary>
    /// Asks the loader's publisher which build an install would fetch, when nothing has answered yet
    /// — called by every act that may install a loader, before anything that names it is shown.
    ///
    /// 🔴 **With nothing resolved, the install took the catalogue's pin** (2026-10-09): the plan
    /// carried no build, the engine fell back to the pinned archive — 6.0.0-pre.2 for BepInEx 6, on a
    /// game set to Bleeding Edge — while the card named no version and the confirmation named the
    /// pin. Asked here, the card's words (LoaderNamed), the confirmation and the plan read the same
    /// cached answer (LoaderBuildResolver.Known). A publisher that cannot be reached answers with the
    /// pin, flagged, and the confirmation says so (LoaderBuild.UnreachableNotice).
    /// </summary>
    private async Task ResolveLoaderBuildAsync(LoaderDescriptor loader, string gamePath)
    {
        var channel = ChannelOf(loader);

        if (loader.Sources.Count == 0
            || LoaderPicks.BuildFor(gamePath, loader.Id) is not null
            || LoaderBuildResolver.Known(loader, channel) is not null)
        {
            return;
        }

        Busy(true, $"Checking {loader.Display} versions...");
        try
        {
            await new LoaderBuildResolver().ResolveAsync(loader, channel, count: 5).ConfigureAwait(true);
        }
        finally
        {
            Busy(false, "Ready.");
        }
    }

    /// <summary>
    /// Which publishing channel a loader is read from: the BepInEx 6 setting for BepInEx 6, the
    /// loader's only source otherwise — one answer for the card, the act and the build list.
    /// </summary>
    private string? ChannelOf(LoaderDescriptor loader) =>
        loader.Id.StartsWith("bepinex6", StringComparison.OrdinalIgnoreCase)
            ? _settings.Current.BepInEx6Channel
            : null;

    private Control LoaderSection(GameReport report)
    {
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(SectionTitle("Mod loader"));

        var running = _running.IsRunning(report.Game);
        var standing = report.LoaderStanding;

        if (report.InstalledLoader is { } installed)
        {
            panel.Children.Add(new TextBlock
            {
                Text = $"{installed.Display} {installed.Version}".Trim(),
                FontSize = 13,
                Foreground = Brush("TextPrimary"),
            });

            // ⚠ Names what it is talking about. "It was here before you started using this tool"
            // described a situation without ever saying WHICH loader, WHICH version, or who "this
            // tool" was — three things the reader has to supply themselves to make sense of it.
            panel.Children.Add(StandingLine(standing, installed.InstalledByUs
                ? null
                : $"{installed.Display} {installed.Version} was not installed by UGT Manager. "
                + "Other mods may need this exact version, so UGT Manager does not update or "
                + "remove it."));

            // 🔴 **The way to take it over, asked once and never assumed.**
            //
            // Refusing to touch somebody else's loader is right as a default and wrong as a wall:
            // a version months behind was reported and then left, with no way to say "this one is
            // mine to manage". This is that way — per game, unticked every time until somebody
            // ticks it, and stored as a preference rather than read as a modifier on a button.
            //
            // ⚠ It changes WHO MAY ACT, never what is done. Updating writes the loader's own files
            // over themselves; other mods' assemblies, configs and data are not ours and are not
            // touched, exactly as on a loader we installed.
            //
            // ⚠ And it is what makes the update visible at all: LoaderUpdateOffered reads it, so
            // until it is ticked the row and the card stay quiet about a newer version being out.
            if (!installed.InstalledByUs)
            {
                var path = report.Game.Path;

                // 🔴 **Held, not written, until an act uses it** (2026-10-09, manager-ui.md §1). It
                // wrote the preference as it was clicked. The answer now lives in LoaderPicks, which
                // the inventory reads into report.LoaderAdopted, so the update it permits is offered
                // at once — and it reaches the disk through its Apply (1) below, or through the
                // install that updates the loader under it.
                var adopt = new CheckBox
                {
                    Content = $"Let UGT Manager update {installed.Display} in this game",
                    IsChecked = report.LoaderAdopted,
                    FontSize = 12,
                    Margin = new Avalonia.Thickness(0, 4, 0, 0),
                };

                ToolTip.SetTip(adopt,
                    "UGT Manager can then install and update this loader, in this game only. Other "
                    + "mods keep their files: only the loader's own files are replaced.");

                adopt.IsCheckedChanged += async (_, _) =>
                {
                    if ((adopt.IsChecked == true) == report.LoaderAdopted) return;

                    LoaderPicks.HoldAdopt(path, adopt.IsChecked == true, _preferences.Read(path).AdoptLoader);

                    // Redrawn rather than left: ticking it changes the verb on the button beside
                    // it and what the row says about this game, and a card that keeps showing the
                    // refusal it has just lifted is a card contradicting itself.
                    await ShowSelectedAsync();
                };

                panel.Children.Add(adopt);

                if (report.LoaderAdopted && report.LoaderStanding is { UpdateAvailable: true } newer)
                {
                    panel.Children.Add(new TextBlock
                    {
                        Text = $"{newer.Installed} → {newer.Available} available.",
                        FontSize = 11,
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Avalonia.Thickness(24, 0, 0, 0),
                        Foreground = Brush("StatusInfo"),
                    });
                }

                // "Apply (N)" like every other block, present only while an answer waits: it writes
                // the answer for this game in UGT Manager — nothing in the game, so no scope marks
                // and no "game is running" refusal. Placed like the hotkey's, flush left under the
                // box and its consequence.
                if (LoaderPicks.AdoptFor(path) is { } held)
                {
                    var apply = new Button
                    {
                        Content = "Apply (1)",
                        FontSize = 12,
                        HorizontalAlignment = HorizontalAlignment.Left,
                        Margin = new Avalonia.Thickness(0, 6, 0, 0),
                    };

                    ToolTip.SetTip(apply, held
                        ? $"Saves this setting for this game. Updating {installed.Display} saves it too."
                        : "Saves this setting for this game.");

                    apply.Click += async (_, _) =>
                    {
                        SettleAdoption(report);
                        await ShowSelectedAsync();
                    };

                    panel.Children.Add(apply);
                }
            }
        }
        else if (report.EligibleLoaders.Count > 0)
        {
            // 🔴 No "(recommended)", and no word in its place. We recommend nothing: the order
            // comes from an integer in the catalog whose only documentation is "higher wins", and
            // calling that a recommendation claims a judgement nobody made.
            //
            // ⚠ "(default)" was considered and is worse, for a reason that does not show: the word
            // promises a SETTING, so the reader goes looking for where it is configured — and being
            // honest would then mean building one per case, Mono against IL2CPP, x86 against x64,
            // on top of the BepInEx 6 channel. The line above the control already says "we would
            // use"; the suffix was redundant and opened that door.
            //
            // ⚠ The loaders themselves are the entries: the caller wants a loader back, not a tag
            // standing for one, and the words are LoaderNamed's.
            var loaderPicker = new SearchPicker
            {
                Width = 260,
                TextOf = item => item is LoaderDescriptor l ? LoaderNamed(l, report.Game.Path) : "",
            };

            foreach (var loader in report.EligibleLoaders) loaderPicker.Items.Add(loader);

            // The report's loader IS the pick when there is one (LoaderPicks, read by the inventory),
            // so a redraw shows what was picked rather than falling back to the first entry.
            var used = report.RecommendedLoader ?? report.EligibleLoaders[0];
            loaderPicker.Reselect(used);

            // 🔴 **Held for the session and laid over the report, then the card redrawn in place**
            // (2026-10-08). The pick lived in this control and only the install read it back: the
            // one-click announced the first loader while installing the picked one, and every
            // redraw put the picker back on the first entry. Through the report, the steps, the
            // confirmation, the mod's card and the plan all name the same loader.
            //
            // ⚠ Choosing the first entry again is not an answer to keep: it is what is used when
            // nothing is picked (EligibleLoaders keeps that order), and holding it would light Undo
            // over nothing.
            loaderPicker.SelectionChanged += async (_, _) =>
            {
                if (loaderPicker.SelectedItem is not LoaderDescriptor picked || picked == used) return;

                if (picked == report.EligibleLoaders[0]) LoaderPicks.ForgetLoader(report.Game.Path);
                else LoaderPicks.PickLoader(report.Game.Path, picked.Id);

                await ShowSelectedAsync();
            };

            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            row.Children.Add(new TextBlock
            {
                Text = "Not installed. Will install:",
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 12,
                Foreground = Brush("TextMuted"),
            });
            row.Children.Add(loaderPicker);
            panel.Children.Add(row);
            // A build changes only the version named — the picker's face and the one-click's steps,
            // both through LoaderNamed — so those two are refreshed rather than the whole card.
            panel.Children.Add(BuildChooser(report, used, () =>
            {
                loaderPicker.Reselect(used);
                ShowActionBar(report);
            }));
        }
        else
        {
            // Amber, not faded: no loader means the mod cannot run here, which is a limit to read.
            var none = Ui.Note(report.RecommendationReason ?? "No mod loader fits this game.", Tone.Warning);
            none.FontSize = 12;
            panel.Children.Add(none);
        }

        // ⚠ Its own verb, exactly as the section below has one. The decision was "each section
        // carries its own version and its own verb, and the one-click orchestrates both" — only
        // the mod's half was ever built. Everything else was already in place: the engine does the
        // two halves separately (InstallPlan.InstallPlugin), the one-click already names this step,
        // and LoaderStanding already knows whether there is an update. Without a button here, a
        // game with no loader could only be set up through the one-click, or through the mod's
        // button, which drags the plugin along with it.
        var loaderButtons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Avalonia.Thickness(0, 2, 0, 0),
        };

        if (LoaderVerb(report) is { } verb)
        {
            var act = new Button
            {
                Content = verb,
                IsEnabled = !running,
                Classes = { "primary" },
            };

            act.Click += async (_, _) => await RunLoaderInstallAsync(report);
            loaderButtons.Children.Add(act);
        }

        // ⚠ The mod's own dialogue, on purpose — not a loader-only removal. Taking a loader away
        // while the plugin stays would leave a mod loading into nothing, which is the very order
        // this card exists to protect. That dialogue is where the three levels are chosen
        // together, and it already refuses a loader that is not ours.
        if (report.InstalledLoader is { InstalledByUs: true }
            && ReceiptStore.Read(report.Game.Path) is not null)
        {
            // ⚠ Removing is refused on somebody else's game, and the loader is where that bites
            // hardest: the receipt naming what we installed sits in the GAME folder, shared by the
            // whole computer, so this button was perfectly willing to take away what another
            // account had put there.
            var remove = new Button { Content = "Uninstall..." };
            remove.IsEnabled = !running && MaySetUp(report, remove);

            remove.Click += async (_, _) => await RunUninstallAsync(report, fromLoaderSection: true);
            loaderButtons.Children.Add(remove);
        }

        if (loaderButtons.Children.Count > 0) panel.Children.Add(loaderButtons);


        // Not ours: no verb, because nothing here may touch it. But a refusal with nowhere to go
        // is a dead end — the uninstaller already declines this loader, and somebody who wants it
        // gone has to be told where to look. So the way to act becomes a way to act BY HAND.
        if (report.InstalledLoader is { InstalledByUs: false } theirs)
        {
            var open = Glyphs.Button(Glyphs.Folder(), "Open game folder");
            open.FontSize = 12;
            open.HorizontalAlignment = HorizontalAlignment.Left;
            open.Click += (_, _) => Shell.OpenFolder(report.Game.Path);
            panel.Children.Add(open);

            panel.Children.Add(Remembering(new Expander
            {
                Header = new TextBlock
                {
                    Text = "How to let UGT Manager manage this loader",
                    FontSize = 12,
                    Foreground = Brush("TextSecondary"),
                },
                Content = new TextBlock
                {
                    Text = ForeignLoaderAdvice(report, theirs),
                    FontSize = 11,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = Brush("TextMuted"),
                },
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Margin = new Avalonia.Thickness(0, 4, 0, 0),
            }, "foreign-loader"));
        }

        // A refusal we are willing to let the user overrule gets a way forward. A dead button and
        // a red paragraph, with nothing to click, is the same dead end as refusing forever.
        if (!report.Game.IsModdable && ModdabilityProbe.CanBeOverridden(report.Game.Verdict))
        {
            var tryAnyway = new Button { Content = "Let me try anyway...", FontSize = 12 };
            tryAnyway.Click += async (_, _) => await OverrideVerdictAsync(report);
            panel.Children.Add(tryAnyway);
            return panel;
        }

        // A decision one can make but not unmake is a trap. Overruling a refusal is reversible
        // by design, so the way back has to be as reachable as the way in.
        if (report.Game.VerdictOverridden)
        {
            var reconsider = new Button { Content = "Mark as not moddable again", FontSize = 12 };
            reconsider.Click += async (_, _) => await ClearOverrideAsync(report);
            panel.Children.Add(reconsider);
        }

        return panel;
    }

    /// <summary>
    /// The .NET libraries this game lacks for the mod — what is missing, where it stands, and the
    /// verbs that add or remove them (issue #28).
    ///
    /// ⚠ Built like the loader's and the mod's cards beside it: a fact, a standing line in the
    /// colour of what it means, then its own verbs. The one-click adds them too, and so do the
    /// loader's and the mod's buttons — putting either on a game that lacks them without them would
    /// give a game that cannot run. This card is where it is SEEN, and where it is undone.
    /// </summary>
    private Control CompatibilitySection(GameReport report)
    {
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(SectionTitle("Compatibility"));

        var state = report.RuntimeLibraries;
        var need = state.Need;
        var installed = state.Installed;
        var running = _running.IsRunning(report.Game);

        panel.Children.Add(new TextBlock
        {
            Text = need is not null
                ? "This game is missing libraries UGT Mod needs."
                : "This game no longer needs extra libraries.",
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush("TextPrimary"),
        });

        // ⚠ One line per batch, each NAMING where its files come from — the user's requirement
        // (2026-09-21): a download is announced with its host before it happens, and a copy from
        // another game says which game. Two batches, two sources, two lines.
        if (need is { Missing.Count: > 0 })
        {
            // ⚠ No Unity version here: what the libraries must match is the game's Mono runtime, and
            // another release of the same generation serves (ClassLibrarySources.Find). The source
            // below names its own version when it is not the game's.
            panel.Children.Add(Muted($".NET libraries: {string.Join(", ", need.Missing)}."));
            if (need.CannotSupply is null) panel.Children.Add(ClassLibrarySourceChoice(report, running));
        }

        if (need?.Modules is { } modules)
        {
            panel.Children.Add(Muted($"Unity modules removed from this game's build: {string.Join(", ", modules.Stripped)}. "
                                     + $"All {modules.Set.Count} are replaced together."));

            if (modules.CannotSupply is null) panel.Children.Add(ModuleSourceChoice(report, running));
        }

        // ⚠ What it MEANS, in the colour of what it means — the same register as "Up to date." and
        // the loader's warning line on the card below.
        var (standing, tone) = state.Status switch
        {
            RuntimeLibrariesStatus.Missing when need is { CanSupply: false } =>
                ($"They cannot be added: {need.WhyNot}.", "StatusWarning"),

            // Offline, the sentence is the way out itself: go online, Unity's server has them.
            RuntimeLibrariesStatus.Missing when state.NoSource is { } none =>
                (state.Online ? $"They cannot be added: {none}." : none, "StatusWarning"),

            RuntimeLibrariesStatus.Missing when report.InstalledLoader is null =>
                ("They are added together with the mod loader.", null),

            RuntimeLibrariesStatus.Missing when installed is not null =>
                ($"Not all in place ({state.Detail}). UGT Mod will not start.", "StatusWarning"),

            RuntimeLibrariesStatus.Missing =>
                ("Not added yet. UGT Mod will not start.", "StatusWarning"),

            RuntimeLibrariesStatus.WrongVersion =>
                ($"The added libraries no longer match ({state.Detail}). UGT Mod will not start.", "StatusWarning"),

            // A new source picked above: said, since nothing changes in the game until reinstalled.
            RuntimeLibrariesStatus.InPlace when state.SourceChanged =>
                ($"Added: {state.InstalledSummary}. Reinstall to take them from "
                 + string.Join(" and ", new[] { state.ClassLibrarySource?.Source.Label, state.ModuleSource?.Source.Label }
                                        .Where(l => l is not null).Distinct()) + ".", "StatusWarning"),

            RuntimeLibrariesStatus.InPlace =>
                ($"Added: {state.InstalledSummary}. In {LoaderSearchPath.Folder}/.", null),

            RuntimeLibrariesStatus.NoLongerNeeded =>
                ($"No longer needed, still in {LoaderSearchPath.Folder}/: {state.InstalledSummary}.", null),

            _ => ("", null),
        };

        if (standing.Length > 0)
        {
            // Neutral lines in the muted grey every note uses, rather than faded default text.
            panel.Children.Add(new TextBlock
            {
                Text = standing,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush(tone ?? "TextMuted"),
            });
        }

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Avalonia.Thickness(0, 2, 0, 0),
        };

        // ⚠ Only with a loader to tell. Without one, the loader's own button and the one-click add
        // them in the same act — said on the line above, so the absence of a button is explained.
        if (state.WriteOffered && report.InstalledLoader is not null)
        {
            var add = new Button
            {
                Content = state.Status == RuntimeLibrariesStatus.WrongVersion ? "Update libraries"
                        : installed is not null ? "Reinstall libraries"
                        : "Install libraries",
                IsEnabled = !running,
                Classes = { "primary" },
            };

            ToolTip.SetTip(add,
                $"Copies the missing files to {LoaderSearchPath.Folder}/ from the source chosen above, "
                + $"after checking them against this game. {report.InstalledLoader.Display} loads them "
                + "first. No game file is replaced.");

            add.Click += async (_, _) => await RunRuntimeLibrariesInstallAsync(report);
            buttons.Children.Add(add);
        }

        if (state.RemoveOffered)
        {
            var remove = new Button { Content = "Remove..." };
            remove.IsEnabled = !running && MaySetUp(report, remove);

            remove.Click += async (_, _) => await RemoveRuntimeLibrariesAsync(report);
            buttons.Children.Add(remove);
        }

        if (buttons.Children.Count > 0) panel.Children.Add(buttons);

        return panel;
    }

    /// <summary>A secondary line of a card, in the size and colour the cards beside it use for theirs.</summary>
    private TextBlock Muted(string text) => new()
    {
        Text = text,
        FontSize = 12,
        TextWrapping = TextWrapping.Wrap,
        Foreground = Brush("TextSecondary"),
    };

    /// <summary>The three kinds of place a batch can come from — what the person chooses first.</summary>
    private enum SourceKind { Editor, Game, UnityServer }

    /// <param name="cached">
    /// Unity's download already made and kept here: it must not read as hundreds of megabytes to be
    /// fetched again (user, 2026-09-22).
    /// </param>
    private static string KindLabel(SourceKind kind, bool cached = false) => kind switch
    {
        SourceKind.Editor => "Unity editor on this computer",
        SourceKind.Game => "Another game on this computer",
        _ when cached => "From Unity's server (already downloaded)",
        _ => "Download from Unity's server",
    };

    /// <summary>One place a batch could come from, as the card and the one-click show it.</summary>
    /// <param name="Problem">Why it cannot be used, or null when it can.</param>
    /// <param name="Cached">Unity's download, already made and kept on this computer — nothing is fetched again.</param>
    private sealed record SourceOption(string Id, SourceKind Kind, string Label, string Says, string? Problem, bool Cached = false);

    /// <summary>
    /// Where a batch comes from, and the way to choose another source — the same control for the
    /// .NET libraries and the engine modules, on the card and in the one-click's confirmation.
    ///
    /// 🔴 **Two levels: first the KIND of source, then WHICH one** (user's decision, 2026-09-21:
    /// « le radio c'est entre éditeur/jeux locaux/server unity, tu peux pas mettre toutes les
    /// versions et tous les éditeurs ou jeux en radio »). A radio per copy grew with every editor
    /// and game installed; the kind is the decision that changes what is trusted, so it gets the
    /// radios (a drop-down in the confirmation), and the editor or game is picked in a drop-down
    /// under it when there is more than one.
    ///
    /// 🔴 **Every source says what it is** (2026-09-21): a copy from another game carries the
    /// disclaimer, in a warning callout, and a download says so with Unity's terms, before anything
    /// is fetched. Only usable sources are shown at all.
    ///
    /// ⚠ The choice is a preference, read by the acts and the one-click; it writes nothing into
    /// the game.
    /// </summary>
    /// <param name="radios">Radios for the kind (the card); a drop-down otherwise (the confirmation).</param>
    /// <param name="noticeRead">For a confirmation: whether this kind's warning was already read on this machine.</param>
    private Control SourceSelector(string group, IReadOnlyList<SourceOption> options, string? current,
                                   bool radios, bool enabled, Action<string> picked,
                                   Func<SourceKind, bool>? noticeRead = null)
    {
        var box = new StackPanel { Spacing = 4 };

        var usable = options.Where(o => o.Problem is null).ToList();
        var kinds = usable.Select(o => o.Kind).Distinct().OrderBy(k => k).ToList();

        var chosen = usable.FirstOrDefault(o => o.Id == current) ?? usable.FirstOrDefault();

        bool CachedKind(SourceKind kind) => usable.Any(o => o.Kind == kind && o.Cached);

        if (chosen is not null)
        {
            // What was last picked in each kind, so going back to a kind finds it again.
            var lastOfKind = new Dictionary<SourceKind, SourceOption> { [chosen.Kind] = chosen };
            var which = new StackPanel { Spacing = 3, Margin = new Avalonia.Thickness(radios ? 28 : 0, 0, 0, 0) };

            void Pick(SourceOption option)
            {
                lastOfKind[option.Kind] = option;
                picked(option.Id);
            }

            void ShowKind(SourceKind kind)
            {
                which.Children.Clear();
                var ofKind = usable.Where(o => o.Kind == kind).ToList();
                var selected = lastOfKind.TryGetValue(kind, out var last) ? last : ofKind[0];

                // 🔴 A copy from another game carries a WARNING, and is drawn as one — the tinted
                // callout the rest of the window uses (it was muted grey, read as white and unseen).
                var says = new TextBlock
                {
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = Brush(kind == SourceKind.Game ? "TextPrimary" : "TextMuted"),
                };

                if (ofKind.Count > 1)
                {
                    // 🔴 The program's own dropdown, never Avalonia's ComboBox: that one ignores the
                    // mouse wheel, and every other list here scrolls (user, 2026-09-21).
                    var choice = SourcePickerOf(ofKind, selected, enabled);

                    choice.SelectionChanged += (_, _) =>
                    {
                        if (choice.SelectedItem is not SourceOption option) return;
                        says.Text = option.Says;
                        Pick(option);
                    };

                    which.Children.Add(choice);
                }
                else
                {
                    which.Children.Add(new TextBlock
                    {
                        Text = selected.Label,
                        FontSize = 12,
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = Brush("TextPrimary"),
                    });
                }

                // ⚠ In a confirmation, a warning already read once on this machine is not said again:
                // the kind and the source above still name where the files come from
                // (LocalCopies.WithNoticesRead). The card always says it — it is where one chooses.
                if (kind != SourceKind.Editor && noticeRead?.Invoke(kind) == true) return;

                says.Text = selected.Says;
                which.Children.Add(kind == SourceKind.Game ? Callout(says, Tone.Warning) : says);

                if (kind == SourceKind.UnityServer)
                {
                    var terms = new Button { Content = "Unity's terms", FontSize = 11 };
                    ToolTip.SetTip(terms, RuntimeLibraryOrigins.UnityTermsUrl);
                    terms.Click += (_, _) => OpenUrl(RuntimeLibraryOrigins.UnityTermsUrl);
                    which.Children.Add(terms);
                }
            }

            void ChooseKind(SourceKind kind)
            {
                if (lastOfKind.TryGetValue(kind, out var last)) Pick(last);
                else Pick(usable.First(o => o.Kind == kind));
                ShowKind(kind);
            }

            if (kinds.Count == 1)
            {
                box.Children.Add(Muted($"Source: {KindLabel(chosen.Kind, CachedKind(chosen.Kind))}"));
            }
            else if (radios)
            {
                box.Children.Add(Muted("Source:"));

                foreach (var kind in kinds)
                {
                    var radio = new RadioButton
                    {
                        Content = KindLabel(kind, CachedKind(kind)),
                        GroupName = group,
                        IsChecked = kind == chosen.Kind,
                        IsEnabled = enabled,
                        FontSize = 12,
                    };

                    radio.IsCheckedChanged += (_, _) =>
                    {
                        if (radio.IsChecked != true) return;
                        ChooseKind(kind);

                        // The editor or game list goes under the kind that is now selected.
                        box.Children.Remove(which);
                        box.Children.Insert(box.Children.IndexOf(radio) + 1, which);
                    };

                    box.Children.Add(radio);
                    if (kind == chosen.Kind) box.Children.Add(which);
                }
            }
            else
            {
                var kindChoice = new SearchPicker
                {
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    IsEnabled = enabled,
                    FontSize = 12,
                };

                foreach (var kind in kinds) kindChoice.Items.Add(new Choice(kind.ToString(), KindLabel(kind, CachedKind(kind))));
                kindChoice.Reselect(kindChoice.Items.OfType<Choice>().First(c => c.Tag == chosen.Kind.ToString()));

                kindChoice.SelectionChanged += (_, _) =>
                {
                    if (kindChoice.SelectedItem is Choice picked && Enum.TryParse<SourceKind>(picked.Tag, out var kind))
                        ChooseKind(kind);
                };

                box.Children.Add(kindChoice);
            }

            if (!box.Children.Contains(which)) box.Children.Add(which);
            ShowKind(chosen.Kind);
        }

        // ⚠ The copies that cannot serve are NOT listed (user, 2026-09-21: « pas la peine de parler
        // des jeux qu'on ne peut pas utiliser »). What somebody chooses between is what can be used;
        // why another game on the disk cannot is the CLI's business (`install` prints it), not this card's.
        return box;
    }

    /// <summary>The editors or games of one kind, in the program's own dropdown, the source in force shown.</summary>
    private static SearchPicker SourcePickerOf(IReadOnlyList<SourceOption> options, SourceOption selected, bool enabled)
    {
        var picker = new SearchPicker
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            IsEnabled = enabled,
            FontSize = 12,
            TextOf = item => item is SourceOption option ? option.Label : "",
        };

        foreach (var option in options) picker.Items.Add(option);
        picker.Reselect(selected);
        return picker;
    }

    /// <summary>
    /// The card's source block: a pick is held for this session and the card redrawn — written into
    /// the game's preferences only by the install that uses it (SourcePicks, SettleSourcePicks).
    /// </summary>
    private Control SourceChoice(GameReport report, bool running, string group, IReadOnlyList<SourceOption> options,
                                 string? current, Action<string> pick) =>
        SourceSelector(group + "-" + report.Game.Path, options, current, radios: true, enabled: !running, picked: async id =>
        {
            if (id == current) return;

            pick(id);
            await ShowSelectedAsync();
        });

    /// <summary>
    /// Writes the "Let UGT Manager update this loader" answer held on the card into this game's
    /// preferences — by its Apply (1), or by the install that updated the loader it allowed.
    /// </summary>
    private void SettleAdoption(GameReport report)
    {
        if (LoaderPicks.AdoptFor(report.Game.Path) is not { } held) return;

        var preference = _preferences.Read(report.Game.Path);
        preference.AdoptLoader = held;
        _preferences.Set(report.Game.Path, preference);
        LoaderPicks.AdoptSettled(report.Game.Path);
    }

    /// <summary>
    /// Once an install has been agreed to, the sources it uses become this game's preferences, and
    /// the session's picks are done with — the one place a source choice is kept across sessions.
    /// </summary>
    private void SettleSourcePicks(InstallPlan plan)
    {
        var path = plan.Game.Path;

        if (plan.SupplyRuntimeLibraries && (plan.ClassLibrarySource is not null || plan.ModuleSource is not null))
        {
            var preference = _preferences.Read(path);
            if (plan.ClassLibrarySource is { } libraries) preference.ClassLibrarySource = libraries.Id;
            if (plan.ModuleSource is { } modules) preference.ModuleSource = modules.Id;
            _preferences.Set(path, preference);
        }

        SourcePicks.Settled(path);
    }

    /// <summary>
    /// One batch's source in the one-click's confirmation — the card's control with drop-downs:
    /// the kind, then the editor or game when there are several.
    /// </summary>
    private Control SourcePicker(string title, IReadOnlyList<SourceOption> options, string? current, Action<string> picked)
    {
        var box = new StackPanel { Spacing = 3, Margin = new Avalonia.Thickness(12, 0, 0, 0) };
        if (!options.Any(o => o.Problem is null)) return box;

        box.Children.Add(new TextBlock { Text = title, FontSize = 12 });
        var settings = _settings.Current;
        box.Children.Add(SourceSelector(title, options, current, radios: false, enabled: true, picked,
            noticeRead: kind => kind == SourceKind.UnityServer ? settings.UnityDownloadNoticeRead : settings.LocalCopyNoticeRead));
        return box;
    }

    /// <summary>Where the missing .NET libraries come from — an editor, another game, or Unity's editor package.</summary>
    private Control ClassLibrarySourceChoice(GameReport report, bool running)
    {
        var state = report.RuntimeLibraries;

        // ⚠ Against the source used with nothing picked — the stored one, or the first that serves.
        var decided = ClassLibrarySources.Choose(state.ClassLibrarySources,
                                                 _preferences.Read(report.Game.Path).ClassLibrarySource)?.Source.Id;

        return SourceChoice(report, running, "libraries", ClassLibraryOptions(state), state.ClassLibrarySource?.Source.Id,
                            id => SourcePicks.PickLibraries(report.Game.Path, id, decided));
    }

    /// <summary>
    /// A .NET source as the window names it.
    ///
    /// ⚠ What decides for these is the game's .NET runtime, not the Unity version (user's question,
    /// 2026-09-21: « c'est la version dotnet ou unity qui compte ? »). The version names WHICH editor;
    /// for a game its name does, and what the label adds is the fact that matters: same Unity version,
    /// or another version with the same .NET runtime. Engine modules keep their version — for them
    /// it is the version that counts.
    /// </summary>
    private static string NetLabel(ClassLibrarySource source) =>
        source.Kind switch
        {
            ClassLibrarySourceKind.Editor => $"Unity {source.Version} editor",
            ClassLibrarySourceKind.Game => source.Name ?? "Another game",
            _ when source.Cached => "Unity's server, already downloaded",
            _ => "Unity's server",
        }
        + (source.SameRelease ? " — same Unity version" : " — same .NET runtime");

    /// <summary>
    /// What a download from Unity says — the batch named, and whether anything is actually fetched.
    /// ⚠ Already kept on this computer, it says so: nobody must think they are about to spend
    /// hundreds of megabytes again (user, 2026-09-22). The terms still apply to the files.
    /// </summary>
    private static string FromUnitySays(bool cached, string whatIsDownloaded) =>
        (cached
            ? "Already downloaded from Unity's server. Nothing is downloaded again. "
            : whatIsDownloaded + " ")
        + "Unity's terms apply. " + LocalCopies.NotAffiliated;

    /// <summary>The .NET libraries' sources as the card and the one-click show them — one wording for both.</summary>
    private static IReadOnlyList<SourceOption> ClassLibraryOptions(RuntimeLibrariesState state) =>
        state.ClassLibrarySources.Select(candidate => new SourceOption(
            candidate.Source.Id,
            candidate.Source.Kind switch
            {
                ClassLibrarySourceKind.Editor => SourceKind.Editor,
                ClassLibrarySourceKind.Game => SourceKind.Game,
                _ => SourceKind.UnityServer,
            },
            NetLabel(candidate.Source),
            candidate.Source.Kind switch
            {
                ClassLibrarySourceKind.UnityDownload => FromUnitySays(candidate.Source.Cached,
                    "Downloads only the needed part of Unity's editor package: a few hundred MB, once per Unity version."),
                ClassLibrarySourceKind.Game => LocalCopies.Disclaimer(signed: false),
                _ when !candidate.Source.SameRelease =>
                    $"Unity {candidate.Source.Version} ships the same .NET runtime as this game, so its libraries fit.",
                _ => "Same Unity version as the game.",
            },
            candidate.Usable ? null : candidate.Problems[0],
            candidate.Source.Cached)).ToList();

    /// <summary>Where the missing engine modules come from — an editor, another game, or Unity's package.</summary>
    private Control ModuleSourceChoice(GameReport report, bool running)
    {
        var state = report.RuntimeLibraries;

        var decided = EngineModuleSources.Choose(state.ModuleSources,
                                                 _preferences.Read(report.Game.Path).ModuleSource)?.Source.Id;

        return SourceChoice(report, running, "modules", ModuleOptions(state), state.ModuleSource?.Source.Id,
                            id => SourcePicks.PickModules(report.Game.Path, id, decided));
    }

    /// <summary>The engine modules' sources as the card and the one-click show them — one wording for both.</summary>
    private static IReadOnlyList<SourceOption> ModuleOptions(RuntimeLibrariesState state) =>
        state.ModuleSources.Select(candidate => new SourceOption(
            candidate.Source.Id,
            candidate.Source.Kind switch
            {
                EngineModuleSourceKind.Editor => SourceKind.Editor,
                EngineModuleSourceKind.Game => SourceKind.Game,
                _ => SourceKind.UnityServer,
            },
            candidate.Source.Label,
            candidate.Source.Kind switch
            {
                EngineModuleSourceKind.UnityDownload => FromUnitySays(candidate.Source.Cached,
                    "Downloads only the needed part of Unity's package: a few MB."),
                EngineModuleSourceKind.Game when !candidate.Source.SameRelease =>
                    $"An older release of the same branch ({state.Need?.Modules?.Build} is the game's). " + LocalCopies.Disclaimer(signed: true),
                EngineModuleSourceKind.Game => LocalCopies.Disclaimer(signed: true),
                _ when !candidate.Source.SameRelease =>
                    $"An older release of the same branch. Checked, but not the game's own version ({state.Need?.Modules?.Build}).",
                _ => "Same Unity release as the game. Checked: signed by Unity, complete, and fits this game's engine.",
            },
            candidate.Usable ? null : candidate.Problems[0],
            candidate.Source.Cached)).ToList();

    /// <summary>Adds the libraries alone: the loader and the mod stay exactly as they are.</summary>
    private async Task RunRuntimeLibrariesInstallAsync(GameReport report)
    {
        var plan = BuildPlan(report, _preferences.Read(report.Game.Path),
                             loader: false, plugin: false, settings: false);

        await RunInstallAsync(report, new InstallEngine(_platform, _catalog), plan);
    }

    /// <summary>
    /// Takes our libraries back out, and our entry out of the loader's configuration.
    ///
    /// ⚠ Offered even while the game lacks them — it is the way back if the game behaves differently
    /// with them — and the confirmation says plainly what that costs.
    /// </summary>
    private async Task RemoveRuntimeLibrariesAsync(GameReport report)
    {
        var installed = report.RuntimeLibraries.Installed;
        if (installed is null) return;

        var loader = report.InstalledLoader?.Display ?? "The mod loader";
        var count = RuntimeLibrariesInstaller.AllFiles(installed).Count;

        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(new TextBlock
        {
            Text = $"Deletes {Composition.Amount(count, "file", "files")} from {LoaderSearchPath.Folder}/ "
                 + $"({report.RuntimeLibraries.InstalledSummary}), and {loader} stops loading them. "
                 + "The game's own files are not changed.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush("TextSecondary"),
        });

        if (report.RuntimeLibraries.Need is not null)
        {
            body.Children.Add(new TextBlock
            {
                Text = report.RuntimeLibraries.Need.LoaderCannotStart
                    ? $"This game needs them: {loader} will not start until they are installed again."
                    : "This game needs them: UGT Mod will not start until they are installed again.",
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("StatusWarning"),
            });
        }

        if (!await ConfirmAsync($"Remove the .NET libraries from {report.Game.Name}?", body, "Remove")) return;

        Working($"Removing the .NET libraries from {report.Game.Name}...");

        try
        {
            var outcome = await Task.Run(() => new UninstallEngine(_platform, _catalog).RemoveRuntimeLibraries(report.Game));

            Work.Finish(outcome.Success, outcome.Success ? "Done" : "Nothing was changed");
            await MessageAsync(outcome.Success ? "Removed" : "Nothing was changed", outcome.Message);
        }
        finally
        {
            WorkEnded();
        }

        await ShowSelectedAsync();
    }

    /// <summary>
    /// 🔴 **May this window change how this game is SET UP — its configuration, its in-game key,
    /// what is installed in it?**
    ///
    /// The account rule, asked about the other half of the game folder. It already guarded the
    /// translation; everything else was open, and the ground is the same: a game's config.json, its
    /// loader and its plugin are ONE set of files for the whole computer, and the receipt of what
    /// was installed lives in the game folder rather than here — so the person who set it up is not
    /// necessarily the person in front of this window. Each Windows account keeps its own Manager
    /// choices in its own folder; none of them owns the game.
    ///
    /// ⚠ **Installing and updating are deliberately NOT refused by this.** Putting our own software
    /// in place, or a newer build of it, takes nothing away from anybody — and leaving a shared
    /// machine unable to update the mod because the wrong person is signed in would be a refusal
    /// nobody benefits from. What such an install must not do is WRITE SETTINGS, which is a
    /// different switch: <see cref="BuildPlan"/>'s <c>settings</c> parameter, already used by the
    /// loader button for exactly this reason.
    ///
    /// ⚠ It also carries the refusal to the control, because a greyed button with no words is the
    /// thing this program refuses everywhere else.
    /// </summary>
    private bool MaySetUp(GameReport report, Control? explain = null)
    {
        if (SetupRefusal(report) is not { } why) return true;

        if (explain is not null) ToolTip.SetTip(explain, why);
        return false;
    }

    /// <summary>
    /// The same answer as <see cref="MaySetUp"/>, for the one caller that cannot be handed a
    /// control: the settings form owns its own Apply and is told why rather than shown a button.
    /// </summary>
    private string? SetupRefusal(GameReport report) =>
        ServerIdentity.For(_settings.Current, report.SiteAccount, BuildInfo.ApiBaseUrl) is
            { CanWriteLocally: false } standing
            ? standing.SetupRefusal
            : null;

    /// <summary>
    /// Why nothing may be WRITTEN into this game now: the account's refusal, or the game running.
    ///
    /// ⚠ **Not <see cref="MaySetUp"/>, and the difference is the point** (2026-09-27). That one says
    /// whether this account may set the game up, and the one-click reads it to DESCRIBE what it
    /// would do — its steps, the translation it offers. Folding the running game into it changed
    /// that description for as long as the game ran: the bar swapped "fully set up" for a greyed
    /// one-click with nothing to do. A running game stops the acts, never what they are.
    /// </summary>
    private string? WriteRefusal(GameReport report) =>
        _running.IsRunning(report.Game) ? GameWrites.RunningRefusal : SetupRefusal(report);

    /// <summary>
    /// Whether this tool may write into this game now: the account allows it (<see cref="ServerIdentity"/>)
    /// AND the game is not running (<see cref="GameWrites"/> — the mod would overwrite the change).
    ///
    /// 🔴 **One answer for every local write on the translation card.** Four of its buttons asked
    /// the account alone and stayed live while the game ran: pressed, they refused after the
    /// confirmation (the writer checks) — or, for the settings form, did nothing at all.
    /// </summary>
    private bool MayWriteNow(GameReport report, ServerStanding standing) =>
        standing.CanWriteLocally && !_running.IsRunning(report.Game);

    /// <summary>Puts the running game's reason on a button it greys (the account's reason is said on the card).</summary>
    private void ExplainIfRunning(GameReport report, Control button)
    {
        if (_running.IsRunning(report.Game)) ToolTip.SetTip(button, GameWrites.RunningRefusal);
    }

    /// <summary>
    /// The mod itself: its version, what to do about it, and the settings this game carries.
    ///
    /// The settings live here rather than on the defaults screen because they are answers about
    /// ONE game — whether to start translating in it, and what it is about. The defaults screen
    /// holds what is true of the person; this holds what is true of the game in front of them.
    /// </summary>
    private Control ModSection(GameReport report)
    {
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(SectionTitle("UGT Mod"));

        var running = _running.IsRunning(report.Game);
        var standing = report.PluginStanding;
        var installed = report.InstalledPluginVersion is not null;

        panel.Children.Add(new TextBlock
        {
            Text = installed ? $"Version {report.InstalledPluginVersion}" : "Not installed",
            FontSize = 13,
            Foreground = Brush("TextPrimary"),
        });

        panel.Children.Add(StandingLine(standing, null));

        // ⚠ The MOD's problems, on the MOD's card. Both were under the loader, where they read
        // as facts about BepInEx or MelonLoader — but a second copy of our assembly and our own
        // config left in the wrong folder are ours, and the buttons that settle them are here.
        foreach (var control in DuplicatePluginNotice(report)) panel.Children.Add(control);
        foreach (var control in DataBesideThePlugin(report)) panel.Children.Add(control);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Avalonia.Thickness(0, 2, 0, 0),
        };

        // Present once there is anywhere to put it. Installing the mod alone is a real request —
        // somebody with the loader already in place wants the plugin and nothing else — and it is
        // also how a version behind gets fixed without touching the loader underneath it.
        if (report.RecommendedLoader is not null || report.InstalledLoader is not null)
        {
            var primary = new Button
            {
                Content = installed
                    ? standing is { UpdateAvailable: true } ? $"Update to {standing.Available}" : "Reinstall"
                    : "Install UGT Mod",
                IsEnabled = !running,
                Classes = { "primary" },
            };

            primary.Click += async (_, _) => await RunModInstallAsync(report);
            buttons.Children.Add(primary);
        }

        // ⚠ Offered whenever something of ours can be removed — which is NOT the same as "we have
        // a receipt". A mod dropped in by hand, or by a build script, or installed before receipts
        // existed, showed no button at all: the only screen able to remove it pretended there was
        // nothing there. UninstallEngine answers for both cases; asking it is what keeps this
        // button and that engine from disagreeing.
        if (new UninstallEngine(_platform, _catalog).Available(report.Game) is
            { RemovePlugin: true } or { RemoveLoader: true })
        {
            var uninstall = new Button { Content = "Uninstall..." };
            uninstall.IsEnabled = !running && MaySetUp(report, uninstall);
            uninstall.Click += async (_, _) => await RunUninstallAsync(report);
            buttons.Children.Add(uninstall);
        }

        // 🔴 **Beside the uninstall, never inside it.** This game had files of its own where ours
        // went, and they are still held aside. Putting them back is the opposite motion to
        // removing ours, and folding the two into one button produced the worst possible result:
        // somebody asked for a clean game, got its previous loader written back in the same
        // breath, saw a loader still detected and concluded the uninstall had failed.
        //
        // 🔴 **Only when it would DO something, and counting what it would do.** Offered on the
        // stored count, this appeared on every installed game — where every one of those paths is
        // still occupied, so restoring writes nothing — under a label reading "(98)". Ninety-eight
        // announced changes, zero real ones, next to a verb vague enough to read as a threat. It
        // now appears only where the files are actually missing, which in practice means after an
        // uninstall, and the number is what would be written.
        if (UninstallEngine.RestorableFiles(report.Game) is { Count: > 0 } missing)
        {
            // ⚠ Two words. It was "Put back what was here before", then "Restore this game's own
            // files" — a sentence either way. "Restore" is the verb every program has used for
            // thirty years; "files" is what tells it apart from the translation's own Restore (in
            // Backups…). The count and the reason belong in the tooltip, which is where somebody
            // looks once the label has told them which button this is.
            var putBack = ScopeMark.Marked(EditSide.Local, $"Restore files ({missing.Count})",
                                           enabled: false);

            ToolTip.SetTip(putBack,
                $"{Composition.Amount(missing.Count, "file", "files")} this game had before UGT Manager "
                + "replaced them are missing (usually its previous mod loader). This puts them back. "
                + "Nothing is deleted.");

            // ⚠ Set AFTER the tooltip above, so a refusal replaces the explanation rather than
            // being replaced by it. Writing another account's mod loader back into their game is
            // changing their setup as surely as removing ours would.
            putBack.IsEnabled = !running && MaySetUp(report, putBack);

            putBack.Click += async (_, _) => await RunPutBackAsync(report);
            buttons.Children.Add(putBack);
        }

        // ⚠ Settings first, acts last — and it was the other way round. The buttons sat between
        // the version and a block of preferences, so "In this game" read as an afterthought
        // hanging off them rather than as what the next install would carry. The order now says
        // what it does: here is the state, here is what you want, here is the button that goes
        // and does it. Same shape as the card as a whole, whose one-click sits at the bottom.
        foreach (var control in ModSettings(report)) panel.Children.Add(control);

        panel.Children.Add(buttons);

        if (running)
        {
            // ⚠ Writing into a folder the game is holding open fails, and it fails halfway: some
            // files replaced, some refused. The engines check this again at the moment they run,
            // which is the check that must exist — but a button that cannot work should not look
            // like one that can. Kept next to the buttons it explains.
            panel.Children.Add(new TextBlock
            {
                Text = $"{report.Game.Name} is running, so its files are locked. Close it to "
                     + "install, update or remove anything.",
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("StatusWarning"),
            });
        }

        return panel;
    }

    /// <summary>
    /// What this game does with the mod, remembered for this game alone.
    ///
    /// ⚠ The boxes save the moment they are ticked, and that is not the "apply immediately" this
    /// project refuses elsewhere: nothing here reaches the game. They record an intention, and
    /// writing it into config.json is a separate, named button. Ticking a box and closing the
    /// window with an unsaved decision would be the worse trade — it is the kind of setting one
    /// ticks on the way past.
    /// </summary>
    private IEnumerable<Control> ModSettings(GameReport report)
    {
        // ⚠ With the pending choice laid over it, and on a copy — see PreferenceWithPending. The
        // handlers below mutate this object and hand the result to _pendingWay; nothing here
        // reaches the file.
        var preference = PreferenceWithPending(report.Game.Path);

        yield return new Border
        {
            Height = 1,
            Background = Brush("BorderSubtle"),
            Margin = new Avalonia.Thickness(0, 10, 0, 4),
        };

        // 🔴 **It names what it is.** The heading read "In this game" — which names nothing: the
        // whole card is about this game. Somebody meeting this screen for the first time had to
        // work out from the controls what the section was even for, and the one thing they came to
        // do is set the mod up.
        yield return new TextBlock
        {
            Text = "Mod settings",
            FontSize = 12,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brush("TextSecondary"),
        };

        yield return new TextBlock
        {
            Text = "What UGT Mod uses in this game.",
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Avalonia.Thickness(0, 0, 0, 4),
            Foreground = Brush("TextMuted"),
        };

        // 🔴 **The whole section is read-only on a game set up under another account**, and it says
        // so once, here, above everything it governs — the three ways, the differences with Mod
        // defaults, the key, and the form. Each control below is greyed as well: a section whose
        // radios still move and whose boxes still tick, above an Apply that refuses, is the dead
        // end this program refuses everywhere.
        //
        // ⚠ Said in this card rather than borrowed from the translation card above. They are two
        // cards answering two questions, and a reader looking at the settings should not have to
        // have read the other one.
        var mayChange = MaySetUp(report);

        if (!mayChange && SetupRefusal(report) is { } refusal)
        {
            yield return new TextBlock
            {
                Text = refusal,
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Avalonia.Thickness(0, 0, 0, 4),
                Foreground = Brush("StatusWarning"),
            };
        }

        // ⚠ Only the parts that depend on these controls are rebuilt, never the whole card.
        //
        // Redrawing the section from inside one of its own checkboxes destroys that checkbox while
        // its event is still running, and takes the keyboard focus with it — the box is left
        // looking pressed and the next Space goes nowhere. Three things react to a change here: the
        // list of differences, the form of this game's own settings, and the band at the bottom
        // that says what one click would do.
        // 🔴 **Indented under the way they belong to.** With one tickbox, a block underneath was
        // unmistakably its consequence. With three radios, the same block sitting under the group
        // belongs to none of them in particular — and the question "what is this attached to?" has
        // no answer on the screen. Each goes under its own line, set in.
        // ⚠ **One per way, and only the chosen one is filled** (2026-09-05). There was a single
        // host, placed under the first radio — so choosing either of the other two showed what THAT
        // way would write above the line that had been picked, under a radio it had nothing to do
        // with. The intent below was already written here; only one host had been made.
        StackPanel DriftHost() => new()
        {
            Spacing = 4,
            Margin = new Avalonia.Thickness(24, 2, 0, 6),
        };

        var driftDefaults = DriftHost();
        var driftWizard = DriftHost();
        var driftCustom = DriftHost();

        var ownHost = new StackPanel
        {
            Spacing = 4,
            Margin = new Avalonia.Thickness(24, 2, 0, 0),
        };
        var languageHost = new StackPanel { Spacing = 4 };
        var hotkeyHost = new StackPanel { Spacing = 4 };

        void Refresh()
        {
            // ⚠ Present ONLY under "Settings of its own", because that is the only way in which it
            // means anything. Under Mod defaults every field is answered by that screen; under
            // "Let the mod ask" they are answered in the game. A form full of values nobody may
            // change here would be an invitation with no door behind it.
            //
            // ⚠ Keyed on the chosen way and no longer on "the box is unticked": unticked now covers
            // TWO ways, and only one of them owns this form.
            var snapshotHere = GameConfig(report);
            var wayHere = SetupWayOf(preference, snapshotHere, _settings.Current.Reviewed);

            // The comparison describes what the CHOSEN way would write, so it belongs under that
            // way's own line and nowhere else. Emptied everywhere first: a host left filled would
            // leave a stale answer sitting under a radio nobody picked.
            driftDefaults.Children.Clear();
            driftWizard.Children.Clear();
            driftCustom.Children.Clear();

            var drift = wayHere switch
            {
                SetupWay.Wizard => driftWizard,
                SetupWay.Custom => driftCustom,
                _ => driftDefaults,
            };

            foreach (var control in ConfigDrift(report, preference))
                drift.Children.Add(control);

            ownHost.Children.Clear();
            ownHost.IsVisible = wayHere == SetupWay.Custom;

            if (ownHost.IsVisible)
            {
                foreach (var control in OwnModSettings(report, preference, Refresh))
                    ownHost.Children.Add(control);
            }

            languageHost.Children.Clear();
            foreach (var control in LanguageDecision(report, preference, Refresh))
                languageHost.Children.Add(control);

            // Under the target, as its pair: the language the game is written in, declared here.
            foreach (var control in SourceDecision(report, preference))
                languageHost.Children.Add(control);

            hotkeyHost.Children.Clear();
            foreach (var control in HotkeyDecision(report, preference, Refresh))
                hotkeyHost.Children.Add(control);

            ShowActionBar(report);
        }

        // 🔴 **Three ways to set a game up, and they are exclusive — so they are radios.**
        //
        // They were two independent boxes ("Use Mod defaults in this game", plus a wizard tick), a
        // shape that can express states meaning nothing while hiding the one question somebody
        // actually has on a fresh install: where do this game's settings come from. Three answers,
        // one of which is always true:
        //
        // · **Mod defaults** — the values from that screen. Unavailable until it has been filled
        //   in, and greyed rather than absent: it is the ordinary answer, so its absence needs a
        //   reason and the reason is one hover away;
        // · **Let the mod ask** — nothing is decided here and the mod runs its own setup in the
        //   game. The honest default on a machine nobody has configured, and the reason a first
        //   launch is never a dead end;
        // · **Settings of its own** — the form below.
        //
        // ⚠ Stored in the two fields that already existed rather than a third: ApplyModDefaults
        // says whether the defaults are taken, LetWizardAsk whether the latch stays open. A third
        // field would be a second truth about one decision.
        var snapshotNow = GameConfig(report);
        var reviewedNow = _settings.Current.Reviewed;
        var firstTime = !snapshotNow.FirstRunCompleted;

        var source = new StackPanel { Spacing = 2 };

        // 🔴 **Three words on the label, the consequence underneath, and neither is a hover.**
        // "Settings of its own" is not English anybody reads at speed, and a reason parked in a
        // tooltip is a reason nobody meets — least of all somebody deciding whether this program is
        // worth another thirty seconds. Every line here is what the mod DOES, said the way the
        // three products say things: plain, short, and in the fourth language of most readers.
        RadioButton Way(string label, string says, bool chosen, bool enabled, Action pick)
        {
            // Where this game's settings come from is a decision about this game's config.json, so
            // it is refused on somebody else's game like everything else in this section — and the
            // label greys with the control rather than staying lit above a dead radio.
            enabled = enabled && mayChange;

            var text = new StackPanel { Spacing = 1 };

            text.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 12,
                Foreground = Brush(enabled ? "TextPrimary" : "TextMuted"),
            });

            text.Children.Add(new TextBlock
            {
                Text = says,
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("TextMuted"),
            });

            var button = new RadioButton
            {
                Content = text,
                GroupName = "setup-" + report.Game.Path,
                IsChecked = chosen,
                IsEnabled = enabled,
                FontSize = 12,
            };

            if (!mayChange) MaySetUp(report, button);

            // ⚠ Held for the session, never written here: choosing a way decides nothing until
            // something acts on it. It is applied to the preference in memory too, so everything
            // the card asks next — the differences, the form, the bar — answers from the choice
            // just made rather than from the one on disk.
            button.IsCheckedChanged += (_, _) =>
            {
                if (button.IsChecked != true) return;

                pick();

                // Held only while it differs from what is decided: going back to the way already
                // decided is not a change, and left an Undo with nothing to undo.
                var decided = DecidedPreference(report.Game.Path);
                if (decided.ApplyModDefaults == preference.ApplyModDefaults
                    && decided.LetWizardAsk == preference.LetWizardAsk)
                {
                    _pendingWay.Remove(report.Game.Path);
                }
                else
                {
                    _pendingWay[report.Game.Path] = (preference.ApplyModDefaults, preference.LetWizardAsk);
                }

                Refresh();
            };

            return button;
        }

        var chosenWay = SetupWayOf(preference, snapshotNow, reviewedNow);

        source.Children.Add(Way(
            "Use Mod defaults",
            reviewedNow
                ? "The same settings as your other games."
                : "Mod defaults has not been filled in yet.",
            chosenWay == SetupWay.ModDefaults,
            reviewedNow,
            () => { preference.ApplyModDefaults = true; preference.LetWizardAsk = false; }));

        source.Children.Add(driftDefaults);

        // 🔴 **Always offered, and it used to vanish once the mod had been set up here** (2026-09-05).
        // The latch could only be closed, so after the first setup this way disappeared from the
        // list and came back as a button in the action bar that acted the moment it was pressed —
        // one idea in two shapes, and the second one out of the group that explains it.
        //
        // The latch opens now (GameConfigWriter.Intended), so this is a way like the other two:
        // choosing it decides nothing, Apply carries it out, and the difference it makes is listed
        // above with the rest.
        source.Children.Add(Way(
            "Set it up in the game",
            firstTime
                ? "UGT Mod shows its setup screen when the game starts."
                : "UGT Mod shows its setup screen again the next time the game starts.",
            chosenWay == SetupWay.Wizard,
            enabled: true,
            () => { preference.ApplyModDefaults = false; preference.LetWizardAsk = true; }));

        source.Children.Add(driftWizard);

        source.Children.Add(Way(
            "Set it up here",
            "Choose this game's own settings.",
            chosenWay == SetupWay.Custom,
            enabled: true,
            () => { preference.ApplyModDefaults = false; preference.LetWizardAsk = false; }));

        source.Children.Add(ownHost);

        yield return source;

        // 🔴 **The language comes first of the two bricks, and before the hotkey deliberately.** It
        // is the setting that decides whether this game is playable at all in somebody's language;
        // a shortcut is a convenience. Same shape as its neighbour below — control, the sentence
        // that qualifies it, the comparison, the verb — so the pair reads as one grammar rather
        // than two layouts.
        yield return languageHost;

        // 🔴 **The hotkey question sits HERE — governed by the box above, beside the differences,
        // and outside both.** It belongs to "Use Mod defaults in this game" exactly as the list of
        // differences does; it is not one of this game's own settings, so it is not in that form.
        //
        // ⚠ And it is NOT inside the differences callout. That callout holds MODIFICATIONS — what
        // applying would change. This is an OPTION: it decides whether one of those modifications
        // happens at all. Wrapping a control in the banner that reports consequences makes the
        // control read as one of them. The difference itself does appear in that callout, in the
        // same shape as every other line — which was the whole point of moving its rendering.
        yield return hotkeyHost;

        // 🔴 **After the whole chain, on ONE row, because they are ACTS and not settings.**
        //
        // These two sat between the radios and the blocks the radios govern — the differences with
        // Mod defaults, and this game's own form — cutting a chain that reads as one thing: the way
        // chosen, then what that way changes. It is the second time in a day; the rule is written
        // in .claude/rules/name-things-in-ui.md and the fix is to read the neighbour before adding.
        //
        // ⚠ And side by side, not one per line. Two buttons stacked take two lines to say what a
        // row says in one, and the vertical stack made them read as two more options in the list
        // above rather than as two things one can do.
        // ⚠ **To the right, away from Install and Uninstall.** Those sit left-aligned a little
        // above, and a third pair on the same edge reads as more of the same row — one of them
        // being "Uninstall...", which is not a neighbour to be mistaken for. Right is also where
        // this product already puts the act that closes a block, every Apply included.
        var acts = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Avalonia.Thickness(0, 8, 0, 0),
        };

        // 🔴 **"Show Setup in the game" was here, and it is gone** (2026-09-05). It existed because
        // the latch could only be closed: once a game had been set up, the way "let the mod ask"
        // left the list of ways and came back as a button, acting the instant it was pressed.
        //
        // That is a duplicate of the radio above, and the worse half of it — an act where its twin
        // is a choice, in a bar where nothing explains what Setup is. The way is offered
        // permanently now and Apply carries it out, so there is nothing left for a button to do.
        // See GameConfigWriter.Intended, where the latch learnt to open.

        // 🔴 **The other half of the circle: a game already set up can SEED Mod defaults.** Without
        // it, somebody who configured a game inside the mod and never filled the defaults in had to
        // type the same answers a second time to get anywhere on their other games — with the
        // values sitting right there on the screen.
        if (!reviewedNow && snapshotNow.IsConfigured)
        {
            var seed = new Button
            {
                Content = "Use as Mod defaults",
                FontSize = 12,
                Classes = { "primary" },
            };

            ToolTip.SetTip(seed,
                $"Copies {report.Game.Name}'s settings to Mod defaults, for your other games. This "
                + "game is not changed.");

            seed.Click += async (_, _) =>
            {
                var seeded = ModSettingsResolver.Resolve(
                    _settings.Current, new GamePreference(), snapshotNow);

                seeded.Reviewed = true;
                _settings.Save(seeded);

                await MessageAsync("Mod defaults filled in",
                    $"Mod defaults now has {report.Game.Name}'s settings. Open it to check them. "
                    + "This game was not changed.");

                SyncLanguageBox();
                await RepublishAsync();
            };

            acts.Children.Add(seed);
        }


        if (acts.Children.Count > 0) yield return acts;

        // The first fill, which also settles whether the form above starts out on screen.
        Refresh();
    }

    /// <summary>Where one game's settings come from. Exactly one is true at a time.</summary>
    private enum SetupWay
    {
        /// <summary>The values from the Mod defaults screen.</summary>
        ModDefaults,

        /// <summary>Nothing decided here; the mod runs its own setup inside the game.</summary>
        Wizard,

        /// <summary>The answers in this game's own form.</summary>
        Custom,
    }

    /// <summary>
    /// Which of the three is in force, resolved the way the rest of the card resolves things.
    ///
    /// ⚠ **Undecided is not a fourth state, it is a reading of the game.** A game already carrying a
    /// configuration keeps its own — the rule UsesModDefaults has always held, and the reason the
    /// first one-click cannot quietly overwrite a set-up somebody made inside the mod. A game with
    /// nothing yet follows the defaults when there are any, and asks in the game when there are not.
    ///
    /// ⚠ Wizard is on offer whatever the latch says (2026-09-05). It used to be read as Custom once
    /// the mod had finished its own setup, because nothing here could reopen the latch — a true
    /// statement then, and the reason that way vanished from the list and came back as a button.
    /// Applying now removes `first_run_completed`, so the way means something at any moment and is
    /// taken at its word.
    /// </summary>
    /// <remarks>
    /// ⚠ It no longer takes `firstTime`: nothing here reads the latch since Wizard stopped
    /// depending on it. A parameter still being passed would say this answer depends on something
    /// it does not, which is the kind of leftover nobody questions afterwards.
    /// </remarks>
    private static SetupWay SetupWayOf(GamePreference preference, GameConfigSnapshot snapshot,
                                       bool reviewed)
    {
        if (preference.ApplyModDefaults == true && reviewed) return SetupWay.ModDefaults;

        // 🔴 **`false` is a decision and is taken at its word.** It is never a default — nobody
        // reaches it without choosing it, which is exactly why the schema-2 migration undoes a
        // stored `true` and leaves `false` alone.
        //
        // ⚠ I second-guessed it here for one commit, on the theory that an old `false` should not
        // greet somebody with an empty form. The theory cost the form: choosing "Set it up here"
        // writes false/false, this read it back as stale, and the selection sprang back to the
        // wizard — so the one way to open the settings of a game could never be taken. A stored
        // answer that the reader can change with one click needs no rescuing.
        // ⚠ **No `&& firstTime` any more** (2026-09-05). It read a stored "let the mod ask" as
        // Custom once the latch was closed, because nothing could reopen it — so choosing that way
        // on a configured game moved the selection to "Set it up here" and left its form on screen
        // under a radio nobody had picked. The latch opens now (GameConfigWriter.Intended), so the
        // answer is taken at its word whenever it was given.
        if (preference.ApplyModDefaults == false)
            return preference.LetWizardAsk ? SetupWay.Wizard : SetupWay.Custom;

        // Nobody has decided for this game.
        if (snapshot.IsConfigured) return SetupWay.Custom;

        return reviewed ? SetupWay.ModDefaults : SetupWay.Wizard;
    }

    /// <summary>
    /// This game's own mod settings, folded away until somebody wants them.
    ///
    /// ⚠ **Folded, and that is not timidity.** This tab already carries the loader, the mod and the
    /// translations; twenty-five fields unrolled underneath them would bury all three, and most
    /// visits to this card are not about changing a setting. The header says how many answers this
    /// game holds, so the fold never hides a fact — only a form.
    ///
    /// ⚠ Present only while the box above is unticked. Ticked, every field here is answered by the
    /// defaults, and a form nobody may change would be an invitation with no door behind it.
    /// </summary>
    private IEnumerable<Control> OwnModSettings(GameReport report, GamePreference preference,
                                                Action refresh)
    {
        var snapshot = GameConfig(report);

        // ⚠ What is pending wins over what is stored: it is the newer answer, and it is why the
        // form survives this card being redrawn under somebody who is still filling it in.
        var stored = _pendingMod.TryGetValue(report.Game.Path, out var held) ? held : preference.Mod;

        // ⚠ No language pin handed over any more: the language is decided in its own brick above
        // the hotkey's, so this form neither shows it nor needs to know what settles it.
        var form = new GameModSettingsForm(_platform, _settings.Current, snapshot, stored,
                                           installed: snapshot.IsConfigured,
                                           refusal: WriteRefusal(report),
                                           modUi: ModUiViewOf(report, preference));

        form.ReplaceModUi += async () =>
        {
            await ReplaceModUiAsync(report, preference);
            refresh();
        };

        // 🔴 **Stored as they are typed, and only where nothing else would store them.** Before the
        // mod is installed there is no Apply — see the note on the form's `installed` — so this is
        // what keeps the answers. Without it they lived in a form object that the next redraw of
        // this card threw away without a word, which is how somebody sets a language, presses the
        // one-click, and gets a game in a language they never chose.
        //
        // ⚠ No refresh() here. The person is still in the form; rebuilding the card would destroy
        // the control under their cursor mid-edit.
        //
        // ⚠ **Held, not saved.** Nothing here has been validated: writing it to disk would have the
        // program come back tomorrow with answers somebody typed and walked away from.
        form.Recorded += () =>
        {
            var draft = form.Draft.Copy();

            // ⚠ The bricks beside this form hold answers in the same entry — the key for this game,
            // the source language — and the form never edits them. Its draft was seeded before they
            // changed, so copying it over whole would silently drop what they hold.
            if (_pendingMod.TryGetValue(report.Game.Path, out var bricks))
            {
                draft.SettingsHotkey = bricks.SettingsHotkey;
                draft.SourceLanguage = bricks.SourceLanguage;
                draft.StrictSourceLanguage = bricks.StrictSourceLanguage;
            }

            HoldMod(report.Game.Path, draft);

            // ⚠ The BAR only, never refresh(). The bar lives in its own container and its steps are
            // computed from what is pending, so it can be redrawn while somebody is still typing;
            // rebuilding the card would destroy the control under their cursor mid-edit. Without
            // this the answer was held and nothing on screen said so until the next redraw.
            ShowActionBar(report);
        };

        form.Applied += async () =>
        {
            // ⚠ Emptied rather than stored empty. A game that answers nothing of its own must come
            // back as "nothing decided here", not as an object full of nulls — the two read the
            // same on screen and only the first lets a later default reach this game.
            //
            // ⚠ Kept as well as written, and both are needed. Written, because a brick whose verb
            // does not reach the game is not a brick — that was the hole. Kept, because these can
            // be answered before there is anywhere to write them (no loader yet), and because a
            // game reinstalled from scratch should get them back rather than silently lose them.
            preference.Mod = form.Draft.IsEmpty ? null : form.Draft.Copy();
            SaveAnswer(report.Game.Path, p => p.Mod = preference.Mod?.Copy());

            await ApplyOwnSettingsAsync(report, preference);

            // The differences block and the band below both describe what would be written, which
            // is exactly what has just changed.
            refresh();
        };

        form.OpenDefaults += async () => await OpenSettingsAsync();

        var answered = preference.Mod?.Count ?? 0;

        yield return Remembering(new Expander
        {
            Header = new TextBlock
            {
                Text = answered switch
                {
                    0 => "This game's own settings",
                    1 => "This game's own settings — 1 set for this game",
                    _ => $"This game's own settings — {answered} set for this game",
                },
                FontSize = 12,
                Foreground = Brush("TextSecondary"),
            },
            Content = form.Build(),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Avalonia.Thickness(0, 8, 0, 0),
        }, "own-settings");
    }

    /// <summary>
    /// The UGT Mod interface file of this game and of Mod defaults, as Set up shows it — or null
    /// before there is a data folder to read.
    /// </summary>
    private ModUiView? ModUiViewOf(GameReport report, GamePreference preference)
    {
        if (InstalledDescriptor(report) is not { } descriptor) return null;
        if (UserDataInventory.DataFolder(report.Game.Path, descriptor) is not { } folder) return null;

        return new ModUiLibrary(_platform).ViewOf(folder,
            TargetFor(report, descriptor, SettingsFor(report, preference), preference));
    }

    /// <summary>
    /// Replaces this game's own interface file with the one kept in Mod defaults — the one act that
    /// does, on a game set up here (user's decision, 2026-09-25). Confirmed first: the game's file
    /// may hold corrections made in the game, and it is not kept.
    /// </summary>
    private async Task ReplaceModUiAsync(GameReport report, GamePreference preference)
    {
        if (InstalledDescriptor(report) is not { } descriptor) return;
        if (UserDataInventory.DataFolder(report.Game.Path, descriptor) is not { } folder) return;

        var library = new ModUiLibrary(_platform);
        var view = library.ViewOf(folder, TargetFor(report, descriptor, SettingsFor(report, preference), preference));
        if (!view.Replaceable || view.InGame is not { } own || view.Kept is not { } kept) return;

        if (_running.IsRunning(report.Game))
        {
            await MessageAsync("Nothing was changed", "The game is running. Close it and try again.");
            return;
        }

        var body = new TextBlock
        {
            Text = $"This game's file ({Composition.Amount(own.Lines, "line", "lines")}) is replaced by the one "
                   + $"in Mod defaults ({kept.Language}, {Composition.Amount(kept.Lines, "line", "lines")}). "
                   + "Corrections made in this game are lost unless its file was imported in Mod defaults first.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush("TextSecondary"),
        };

        if (!await ConfirmAsync($"Replace the UGT Mod interface file in {report.Game.Name}?", body, "Replace"))
            return;

        try
        {
            library.PlaceInto(folder, view.TargetLanguage, replace: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await MessageAsync("Nothing was changed", $"The file could not be replaced ({ex.Message}).");
        }
    }

    /// <summary>
    /// Writes THIS GAME's own settings into its config.json — the verb of that brick.
    ///
    /// 🔴 It exists because a brick whose verb never reaches the game is not a brick. The form used
    /// to store its answers and stop there, which left them waiting on some other button to notice
    /// them; with the one-click reading the box (and so writing Mod defaults or nothing at all),
    /// they would simply never have arrived.
    ///
    /// ⚠ Silent on a game with no loader: there is nowhere to write yet. The answers are kept, and
    /// the next install lays them down — which is the whole reason they are stored as well as
    /// written.
    /// </summary>
    private async Task ApplyOwnSettingsAsync(GameReport report, GamePreference preference)
    {
        if (InstalledDescriptor(report) is not { } descriptor) return;
        if (_running.IsRunning(report.Game))
        {
            await MessageAsync("Nothing was changed", GameWrites.RunningRefusal);
            return;
        }

        Busy(true, "Applying this game's settings...");

        // The values the form shows, resolved by the Core — this game's answers first, what it
        // already holds next, Mod defaults last.
        var settings = SettingsFor(report, preference);

        var result = new GameConfigWriter(_platform, new ModUiLibrary(_platform)).Apply(
            report.Game.Path, descriptor, settings,
            TargetFor(report, descriptor, settings, preference),
            skipWizard: !LetsWizardAsk(report, preference), perGame: preference,
            modUi: ModUiWriteFor(report, preference));

        Busy(false, "Ready.");

        if (!result.Written)
        {
            await MessageAsync("Nothing was changed",
                $"This game's settings could not be written ({result.Failure}).");
            return;
        }

        // They are in the file now, so the file answers for them from here on.
        ForgetWrittenAnswers(report);
        RecordHotkeyWritten(report.Game.Path, descriptor);

        // 🔴 **The whole card and its row, not only the block that asked.** These settings decide
        // the Play mark (AI on or off, translations shown), the action bar's OneClick steps and
        // the row in the list; the callers' own refresh redrew the form alone, and the rest kept
        // saying what the game held before the click.
        await ShowSelectedAsync();
    }

    /// <summary>
    /// What this game's config.json holds today, in the terms this tool reasons in.
    ///
    /// Re-read rather than remembered, like everything else on this card: a value cached at the
    /// last scan is a claim about a file the player may have changed by playing since — which is
    /// the recurring root cause this project has paid for more than once (reconcile from the real
    /// state, never from the transition that was supposed to have produced it).
    /// </summary>
    private GameConfigSnapshot GameConfig(GameReport report) =>
        GameConfigWriter.Read(report.Game.Path, InstalledDescriptor(report));

    /// <summary>
    /// The settings this game would actually be written with: its own where it has any, what it
    /// already holds next, the defaults last.
    ///
    /// 🔴 Never resolved on a screen. This is one call into the Core so that the window, the action
    /// bar, the confirmation and the CLI cannot answer "what will this game be configured with"
    /// four times and disagree once.
    /// </summary>
    private InstallerSettings SettingsFor(GameReport report, GamePreference preference) =>
        ModSettingsResolver.Resolve(_settings.Current, preference, GameConfig(report));

    /// <summary>
    /// How writing <see cref="SettingsFor"/> treats the UGT Mod interface file: a game that follows
    /// Mod defaults is written with them, and Mod defaults replace its file; one set up here only
    /// gets a file where it has none (<see cref="ModUiWrite"/>).
    /// </summary>
    private ModUiWrite ModUiWriteFor(GameReport report, GamePreference preference) =>
        preference.UsesModDefaults(GameConfig(report)) ? ModUiWrite.Replace : ModUiWrite.Fill;

    /// <summary>
    /// The language THIS game is to be set to, from the settings it is actually written with.
    ///
    /// ⚠ Not <see cref="SettingsStore.ResolveTargetLanguage"/>, which answers for the person. That
    /// one still rules everywhere the question is "which of my games are playable" — a fact about
    /// them, across every game. Here the question is what goes into one config.json, and a game
    /// given a language of its own must not be written with somebody's global answer.
    /// </summary>
    private string TargetFor(GameReport report, LoaderDescriptor descriptor,
                             InstallerSettings settings, GamePreference? preference) =>
        GameLanguages.TargetFor(report, descriptor, preference,
            GameLanguages.Resolve(settings.TargetLanguage, _platform.SystemLanguage()));

    /// <summary>
    /// The language this game will keep whatever anybody picks, or null when the picker decides.
    ///
    /// 🔴 A game already holding a translation keeps that translation's language — see
    /// GameLanguages, which explains at length why: the target of a file is not a preference, it is
    /// what the file IS. The rule is right; what was missing was anybody SAYING so. Without this,
    /// the language row of a game's own settings can be changed, stored, applied, and produce
    /// nothing at all — the exact shape of "a setting silently without effect" this program refuses
    /// to leave behind anywhere else.
    /// </summary>
    private (string? Language, bool Published) LanguagePinnedTo(GameReport report,
                                                                GamePreference preference)
    {
        if (InstalledDescriptor(report) is not { } descriptor) return (null, false);

        // 🔴 **Pinned by the FACT, not by a disagreement.** This asked whether the imposed language
        // happened to differ from the person's own preference, and unlocked the picker when the
        // two matched — so on a game whose published translation was French, somebody whose
        // default is also French got an editable language field on a translation that can never
        // change language. Worse on somebody else's translation, where nothing about it is theirs
        // to move.
        //
        // What made it invisible: ApplyOwnSettingsAsync writes TargetFor() regardless, so the
        // pick was silently discarded. A control that changes nothing is worse than no control —
        // it is a promise the product does not keep.
        //
        // The rule is the mod's, so the two agree: TranslatorCore.AreLanguagesLocked is
        // "something of this lineage is published", full stop.
        if (report.MatchingOnline is { TargetLanguage: { Length: > 0 } published })
            return (published, true);

        // Not published, but a file is being built here. TargetFor keeps its target for a reason —
        // retargeting mid-work orphans every line already captured — so the picker must not claim
        // otherwise. Said differently from the case above: this one IS changeable, in the game.
        if (report.LocalTranslation is not null)
        {
            var (_, target) = LocalTranslationProbe.ReadLanguages(report.Game.Path, descriptor);
            if (target is { Length: > 0 }) return (target, false);
        }

        return (null, false);
    }

    /// <summary>
    /// The catalog entry for the loader this game actually has, or null when it has none we know.
    ///
    /// Everything that reads or writes a game's config.json needs it — the file lives under a
    /// folder the descriptor names — so it is resolved once rather than by each caller in its own
    /// slightly different way.
    /// </summary>
    private LoaderDescriptor? InstalledDescriptor(GameReport report)
    {
        var loaderId = report.InstalledLoader?.Id;

        return loaderId is null
            ? null
            : _catalog.Loaders.FirstOrDefault(l => l.Id == loaderId);
    }

    /// <summary>
    /// Where this game's configuration disagrees with the defaults, and an offer to settle it.
    ///
    /// ⚠ Worded as a difference, never as a fault, and never acted on by itself. Somebody may
    /// have set this game to another language on purpose, or turned its translation off for the
    /// evening — a tool that quietly corrected that would be taking a decision back from the
    /// person who made it. Shown once the mod has a configuration to disagree with; a game that
    /// has never been launched has nothing to say.
    /// </summary>
    private IEnumerable<Control> ConfigDrift(GameReport report, GamePreference preference)
    {
        // ⚠ Shown whether or not the box above is ticked, and it used to be hidden when it was not.
        // That was backwards: what this game holds against what would be written is precisely the
        // information somebody needs in order to decide whether to tick it. Hiding it left the
        // choice to be made blind, and an unticked box looking like a game with nothing to settle.
        // ⚠ Said rather than left blank. With no Mod defaults there is nothing to compare against,
        // and an empty space reads as a game with nothing to settle — which is the opposite of what
        // it means. One line, and it names what is missing.
        if (!_settings.Current.Reviewed)
        {
            yield return new TextBlock
            {
                Text = "Nothing to compare with yet: Mod defaults has not been filled in.",
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("TextMuted"),
            };

            yield break;
        }

        var descriptor = InstalledDescriptor(report);
        if (descriptor is null) yield break;

        var snapshot = GameConfig(report);
        var ticked = preference.UsesModDefaults(snapshot);

        // ⚠ Said rather than left blank, and it was left blank. A game the mod has never run in
        // has no config.json, so there is nothing to compare and the whole block vanished — on the
        // one game where the most is about to be written. Silence there is indistinguishable from
        // "nothing will happen".
        if (!snapshot.Exists)
        {
            yield return Callout(
                "This game has no configuration yet. One will be created, from "
                + (ticked ? "Mod defaults." : "this game's own settings."),
                Tone.Info);
            yield break;
        }

        // 🔴 **The hotkey is NOT in this list, and that is the whole point of the two blocks.**
        // This callout says what the box directly above it writes. The hotkey is governed by a box
        // of its own, further down, and it has a comparison callout of its own beneath that box.
        // Showing it here would put a line under a control that does not command it — which is
        // exactly what somebody would then click, and nothing would happen.
        //
        // ⚠ It is still counted by SettingsWouldChangeAnything and by the one-click's figure: it IS
        // a modification, and the split is about WHERE it is shown, not about whether it happens.
        // ⚠ The language is not filtered here: it no longer reaches this list at all. It is marked
        // AnsweredOnTheCard in GameConfigWriter, so Compare skips it — which is what also takes it
        // out of the one-click's count, where filtering the display alone had left it announcing a
        // change no screen would name.
        var differences = Differences(report, preference)
            .Where(d => d.Key != GameConfigWriter.HotkeyKey)
            .ToList();

        // Nothing to settle. Said in one quiet line rather than in nothing at all: an empty space
        // where a warning sometimes appears reads as a block that failed to draw, and it is the
        // answer somebody unticking the box is hoping for.
        if (differences.Count == 0)
        {
            yield return new TextBlock
            {
                Text = ticked
                    ? "This game already matches Mod defaults."
                    : "This game already matches its own settings.",
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Avalonia.Thickness(0, 4, 0, 0),
                Foreground = Brush("TextMuted"),
            };
            yield break;
        }

        var writes = differences.Count(d => d.Writes);

        var body = new StackPanel { Spacing = 4 };

        body.Children.Add(new TextBlock
        {
            // ⚠ The sentence NAMES what it will be written with, because that is now a real
            // question: Mod defaults and this game's own settings are two different sources, and
            // the reader cannot tell which is in force from the values alone.
            Text = (writes == 1 ? "1 setting in this game differs from "
                                : $"{writes} settings in this game differ from ")
                 + (ticked ? "Mod defaults:" : "this game's own settings:"),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush("TextSecondary"),
        });

        foreach (var difference in differences)
        {
            // ⚠ Two sentences, not one with a flag. A line that WILL be written is an announcement
            // — the arrow says something is about to move. A line that will not is a comparison
            // offered so a decision can be taken, and dressing it with the same arrow would promise
            // a change that is not coming.
            body.Children.Add(new TextBlock
            {
                // ⚠ The kept line names Mod defaults rather than saying "yours". Only the hotkey
                // produces a non-writing difference, and its replacement can only ever come from
                // Mod defaults — there is deliberately no per-game hotkey. See GameModOverrides.
                Text = difference.Writes
                    ? $"• {difference.Label}: {difference.InGame} → {difference.Ours}"
                    : $"• {difference.Label}: {difference.InGame} — kept. "
                      + $"Mod defaults uses {difference.Ours}.",
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("TextMuted"),
            });

            // Indented under its own line rather than appended to it: this is a caveat about ONE
            // setting, and folded into the row it would read as part of the value.
            //
            // ⚠ Only where it applies. The hotkey's caveat is about replacing the key you chose in
            // the game — printing it beside a line that is deliberately keeping that key would say
            // the opposite of what is happening.
            if (difference.Note is { } note && difference.Writes)
            {
                body.Children.Add(new TextBlock
                {
                    Text = note,
                    FontSize = 11,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Avalonia.Thickness(12, 0, 0, 2),
                    Foreground = Brush("StatusWarning"),
                });
            }
        }

        // ⚠ Offered whether or not the box above is ticked. Unticking never meant "I may no longer
        // apply anything here": keeping the control IS the reason somebody unticks, and taking the
        // button away takes that control with it.
        //
        // Its words follow the source, because they are two different acts: writing what everybody
        // gets, or writing what this game alone was given.
        // 🔴 **ONE button, ONE function, whatever the box says: put Mod defaults onto this game's
        // configuration.** It was relabelled by the box for a while, which made it two buttons
        // wearing one name — and left nobody able to say what a click would write. The box decides
        // whether an install does this on its own; it does not change what this button is.
        if (writes > 0)
        {
            // ⚠ **"Apply (N)", like every other verb on this card** (2026-09-05). It read "Apply Mod
            // defaults to this game" — a sentence on a button, which this interface never does, and
            // one that became untrue the day the ways stopped being only two: under "Set it up in
            // the game" it is not Mod defaults that gets applied. The sentence above already names
            // the source, and it follows the way chosen; the button carries the verb and the count.
            var apply = new Button
            {
                Content = $"Apply ({writes})",
                FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Avalonia.Thickness(0, 6, 0, 0),
            };

            // ⚠ Mod defaults are this Windows account's answers; the game's configuration is shared
            // by the whole computer. Writing one into the other on somebody else's game is the
            // plainest form of the thing this rule exists to stop.
            apply.IsEnabled = !_running.IsRunning(report.Game) && MaySetUp(report, apply);

            apply.Click += async (_, _) => await ApplyDefaultsAsync(report, descriptor, preference);
            body.Children.Add(apply);
        }

        // 🔴 **Unticked is the CAUTIOUS case, and the colours said the opposite.** Ticked means
        // "set this game up from Mod defaults" — applying them is the thing that was asked for, so
        // it is ordinary. Unticked means "do not use Mod defaults here": pushing them in anyway is
        // the act to think twice about, and it is the one that was painted as routine.
        var tone = ticked
            ? Tone.Info        // asked for: Mod defaults belong here
            : Tone.Warning;    // refused: applying goes against the box

        var notice = Callout(body, tone);
        ((Border)notice).Margin = new Avalonia.Thickness(0, 8, 0, 0);
        yield return notice;
    }

    /// <summary>
    /// The language this game translates into: a brick of its own, immediately before the hotkey.
    ///
    /// 🔴 **It left the list of differences for the reason the hotkey did.** That list says what
    /// "Use Mod defaults in this game" writes. A game holding a translation takes its language from
    /// THAT FILE — GameLanguages.TargetFor, where the published pair wins over anybody's preference
    /// — so the line sat under a control that does not command it. Somebody reading "language:
    /// French → Swedish" beneath the Mod defaults box could only conclude their defaults said
    /// Swedish, which is the opposite of the truth.
    ///
    /// 🔴 **One picker, here, and it is the only one.** The same control used to live in this
    /// game's own settings form as well, and the two would have been live at the same time on a
    /// game with no translation yet — two doors onto one act, which is what
    /// .claude/rules/implement-with-existing.md forbids. The form's row is gone; this is where a
    /// language is chosen for a game, whichever of the three ways the game is set up.
    ///
    /// ⚠ Greyed, never hidden, when a translation settles it: the answer is then a fact about the
    /// file, and the sentence beside it says which file and what would change it. Hiding the
    /// control would leave somebody wondering where the language went.
    /// </summary>
    private IEnumerable<Control> LanguageDecision(GameReport report, GamePreference preference,
                                                  Action refresh)
    {
        var descriptor = InstalledDescriptor(report);
        var settings = SettingsFor(report, preference);
        var snapshot = GameConfig(report);

        // What no picker may overrule — see LanguagePinnedTo: a published translation fixes it for
        // good, a local one until somebody retargets it inside the game.
        var (pinnedTo, pinnedPublished) = LanguagePinnedTo(report, preference);

        // 🔴 **The game's own file wins over anything remembered about it.** A language kept in this
        // game's preferences is a second copy of a fact the config.json already holds, and the
        // resolver reads the copy first — so it went stale the moment the language changed anywhere
        // else, and then counted itself as "1 set for this game". The preference is only consulted
        // where there is no file yet, which is the one case it exists for.
        //
        // ⚠ Through Canonical on both sides. The game stores a NAME ("French"), this picker works
        // in codes ("fr"), and comparing them as text answers "different" for a language against
        // itself.
        var configured = snapshot.Exists;

        // A language chosen here and not applied yet shows through a redraw (see _pendingChoices) —
        // unless a translation now settles it, and then it is not a choice any more.
        _pendingChoices.TryGetValue(report.Game.Path, out var heldChoices);
        if (pinnedTo is not null && heldChoices?.Language is not null)
        {
            heldChoices.Language = null;
            Tidy(report.Game.Path);
        }

        var shown = Languages.Canonical(
            pinnedTo
            ?? (configured
                ? heldChoices?.Language ?? snapshot.Values.TargetLanguage
                : preference.Mod?.TargetLanguage)
            ?? settings.TargetLanguage);

        var picker = ModSettingControls.LanguagePicker(_platform, 220);
        ModSettingControls.Select(picker, shown);

        // Ui.Row: the same label column as "Key for this game" and the settings form, so the two
        // bricks and the form line up.
        var row = (StackPanel)Ui.Row("Language for this game", picker);
        row.Margin = new Avalonia.Thickness(0, 12, 0, 0);

        // ⚠ The same rule as the hotkey editor: greyed and explained, never greyed alone.
        ToolTip.SetTip(picker, pinnedTo is not null
            ? "This game's language comes from the translation it holds."
            : "The language this game will be set to translate into.");

        picker.IsEnabled = pinnedTo is null && MaySetUp(report, picker);

        // 🔴 **Held, not stored, and compared against the GAME.** This block used to file the choice
        // into this game's preferences and let the settings machinery notice it — which it cannot:
        // ModSettingsResolver returns the defaults untouched while "Use Mod defaults" is chosen, so
        // the answer was written where nothing read it. No difference was computed, no verb
        // appeared, and pressing Play then ran the game in its previous language with a picker on
        // screen showing another. A setting that cannot be applied is worse than no setting.
        //
        // So this brick answers on its own, exactly as the hotkey's does: what the game holds
        // against what is chosen here, and its own verb to close the gap.
        var inGame = Languages.Canonical(snapshot.Values.TargetLanguage);
        var draft = shown;

        Button? write = null;
        Control? pending = null;
        TextBlock? pendingLine = null;

        // ⚠ Both directions. Going back to the language Mod defaults name is a change like any
        // other — the asymmetry where only one way offered a verb is the defect this replaces.
        bool Differs() => draft is not null
                          && !string.Equals(draft, inGame, StringComparison.OrdinalIgnoreCase);

        // 🔴 **Both go away entirely when there is nothing to apply, banner included.** Hiding the
        // panel INSIDE the callout left its border on screen: an empty yellow box under the picker,
        // saying nothing and looking like a control that failed to draw. And a verb that cannot act
        // is not shown greyed here — this program's rule everywhere else, and the one I broke.
        void RefreshApply()
        {
            var differs = Differs();

            if (pending is not null) pending.IsVisible = differs;

            if (write is not null)
            {
                write.IsVisible = differs;
                write.IsEnabled = differs && !_running.IsRunning(report.Game)
                                  && MaySetUp(report, write);
            }

            // ⚠ "none set" rather than a blank: a game the mod has never written has no language at
            // all, and an empty left-hand side would read as a value we failed to display.
            if (pendingLine is not null && draft is not null)
                pendingLine.Text = $"• language: {Languages.NameOf(inGame) ?? "none set"} → "
                                   + $"{Languages.NameOf(draft)}";
        }

        picker.SelectionChanged += (_, _) =>
        {
            var chosen = ModSettingControls.Tag(picker);

            // "Follow the system" is this picker's way of saying "whatever this machine is set to".
            // ⚠ Resolved HERE and never written as "auto" — see GameLanguages: the mod would settle
            // it at launch from the machine's locale, so the same game would mean different things
            // on different computers.
            draft = string.Equals(chosen, "auto", StringComparison.OrdinalIgnoreCase)
                ? GameLanguages.Resolve(null, _platform.SystemLanguage())
                : Languages.Canonical(chosen);

            // ⚠ **Only where there is no file to write into.** Before the mod is installed this is
            // the sole place the answer can live until an install carries it — the same reason the
            // settings form stores as it is typed while `installed` is false. With a config.json
            // present it would be a rival copy of what that file already says.
            if (!configured && draft is not null)
            {
                SaveAnswer(report.Game.Path, p =>
                {
                    p.Mod ??= new GameModOverrides();
                    p.Mod.TargetLanguage = Languages.NameOf(draft);
                });
            }

            // With a file, held for the session so the one-click can carry it too (_pendingChoices).
            if (configured)
            {
                Held(report.Game.Path).Language = Differs() ? Languages.NameOf(draft) : null;
                Tidy(report.Game.Path);
                ShowActionBar(report);
            }

            RefreshApply();
        };

        yield return row;

        if (pinnedTo is not null)
        {
            yield return new TextBlock
            {
                // Two reasons, two sentences — the wording this program already uses for it, moved
                // here with the control rather than reinvented beside it.
                Text = pinnedPublished
                    ? $"Stays on {pinnedTo}: this game holds a published {pinnedTo} translation. "
                      + "Take one in another language to change it."
                    : $"Stays on {pinnedTo}: this game has a {pinnedTo} translation in progress. "
                      + "Change it in UGT Mod, or the lines already collected would no longer match.",
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Avalonia.Thickness(0, 4, 0, 0),
                Foreground = Brush("StatusWarning"),
            };
        }

        // What pressing the verb would change, in the shape every other difference is written in.
        //
        // 🔴 **Composed from the choice, not from the settings comparison.** That comparison speaks
        // for "Use Mod defaults", and this brick is not governed by it — reading it there is what
        // made the block silent under the very mode it appears in most.
        //
        // ⚠ Hidden rather than absent, so choosing a language makes it appear without rebuilding
        // the card under the person choosing.
        // ⚠ Nothing to compare and nothing to press before there is a file — the answer above is
        // held instead, and the line below says where it goes. Same shape as the hotkey's.
        if (descriptor is not null && pinnedTo is null && !configured)
        {
            // The same sentence as the settings form, for the same fact.
            var later = Ui.Note("Written into the game when UGT Mod is installed.");
            later.Margin = new Avalonia.Thickness(0, 6, 0, 0);
            yield return later;
        }

        if (descriptor is not null && pinnedTo is null && configured)
        {
            var state = new StackPanel { Spacing = 4 };

            pendingLine = new TextBlock
            {
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("TextMuted"),
            };

            state.Children.Add(pendingLine);

            // ⚠ The BORDER is what gets hidden, not the panel inside it.
            pending = Callout(state, Tone.Warning);
            pending.Margin = new Avalonia.Thickness(0, 6, 0, 0);
            pending.IsVisible = false;

            // Its own verb, like every other brick — and "Apply (N)" without exception, because the
            // count is the convention a reader learns once.
            // ⚠ Flush left, like the callout above it. The hotkey's verb is indented to 120 so it
            // lines up under its capture field; copied here it landed in the middle of nothing,
            // after a full-width banner — an indent that pointed at no column.
            write = ScopeMark.Marked(EditSide.Local, "Apply (1)", enabled: false);
            write.FontSize = 12;
            write.HorizontalAlignment = HorizontalAlignment.Left;
            write.Margin = new Avalonia.Thickness(0, 6, 0, 0);

            write.Click += async (_, _) =>
            {
                if (draft is not { } chosen) return;

                Busy(true, "Applying the language...");

                var result = new GameConfigWriter(_platform).ApplyOne(
                    report.Game.Path, descriptor, GameConfigWriter.TargetLanguageKey,
                    Languages.NameOf(chosen), "language");

                Busy(false, "Ready.");

                if (!result.Written)
                {
                    await MessageAsync("Nothing was changed",
                        $"The language could not be written ({result.Failure}).");
                    return;
                }

                // 🔴 **Cleared, not stored — the config.json IS the storage.** Writing it into this
                // game's preferences as well made a second copy of one fact, and the resolver reads
                // that copy FIRST: it went stale the moment anything else changed the language, and
                // then counted itself as "1 set for this game" and offered an Apply for a value the
                // game already had. The rule is written twice over in this file, about the hotkey
                // and about the pending answers; this line is what it looks like when followed.
                Settled(report, GameConfigWriter.TargetLanguageKey);

                await ShowSelectedAsync();
            };

            // Called once the controls exist, so the first draw already says where things stand —
            // a game whose configuration disagrees with what is shown says so before anybody
            // touches the picker.
            RefreshApply();

            yield return pending;
            yield return write;
        }
    }

    /// <summary>
    /// The language this game's own text is in, and whether lines in any other are skipped — a brick
    /// of its own, under "Language for this game", with the same shape and its own verb.
    ///
    /// 🔴 **Declared for THIS game, never taken from Mod defaults** (user's decision, 2026-09-25).
    /// Nothing can read what language a game's text is in, and this is an instruction to the model:
    /// with strict source on, a wrong answer retires lines for good. So it is asked here, of somebody
    /// looking at this one game — and before the first launch, which is the whole point: a game set
    /// up by the one-click used to translate lines in another language (Korean text in an English
    /// game) before strict source could be switched on inside it.
    ///
    /// ⚠ **Not in the game's own settings form**, which only shows while "Use Mod defaults in this
    /// game" is off — the very situation of a game set up by the one-click.
    ///
    /// ⚠ Pinned by a published translation, like the target: its pair is stated by its author and
    /// kept by the server (AlignGameLanguage writes it when it is taken). The strict switch stays
    /// free — it says what to do with the source, not what the source is.
    /// </summary>
    private IEnumerable<Control> SourceDecision(GameReport report, GamePreference preference)
    {
        var descriptor = InstalledDescriptor(report);
        var snapshot = GameConfig(report);
        var configured = descriptor is not null && snapshot.Exists;
        var path = report.Game.Path;

        // 🔴 Settled by the socle's rule, the mod's Options asking the same (user, 2026-10-04):
        // published, or named while the game's file holds lines. A source still on "auto" stays
        // free with lines — naming it is how strict detection is turned on before publishing.
        var (publishedSource, localLines, sourceInForce) = SourceStanding(report);
        var pinned = LanguageRules.SourceLocked(publishedSource is not null, localLines, sourceInForce)
            ? sourceInForce
            : null;

        // What the game holds now — "auto" already read as no answer (GameConfigWriter.Read).
        var inGameSource = Languages.Canonical(snapshot.Values.SourceLanguage);
        var inGameStrict = snapshot.Values.StrictSourceLanguage ?? false;

        // ⚠ Before there is a file, the answer is HELD for the session (like the key for this game)
        // and the install lays it down; with a file, the file answers and this is compared to it.
        _pendingMod.TryGetValue(path, out var held);

        // With a file, what was chosen here and not applied yet shows through a redraw
        // (_pendingChoices) — a published translation settling the source takes it back.
        _pendingChoices.TryGetValue(path, out var chosen);
        if (pinned is not null && chosen?.Source is not null)
        {
            chosen.Source = null;
            Tidy(path);
        }

        var chosenSource = chosen?.Source is { } picked
            ? string.Equals(picked, "auto", StringComparison.OrdinalIgnoreCase) ? null : picked
            : snapshot.Values.SourceLanguage;

        var draftSource = Languages.Canonical(pinned
            ?? (configured ? chosenSource : held?.SourceLanguage ?? preference.Mod?.SourceLanguage));
        var draftStrict = configured
            ? chosen?.Strict ?? inGameStrict
            : held?.StrictSourceLanguage ?? preference.Mod?.StrictSourceLanguage ?? false;

        var picker = ModSettingControls.SourceLanguagePicker(220);
        ModSettingControls.Select(picker, draftSource ?? "auto");

        var row = (StackPanel)Ui.Row("Source language", picker);
        row.Margin = new Avalonia.Thickness(0, 8, 0, 0);

        if (pinned is not null)
            ToolTip.SetTip(picker, publishedSource is not null
                ? "Set by the published translation this game holds."
                : "Set by the translation this game holds: it already has lines.");

        picker.IsEnabled = pinned is null && MaySetUp(report, picker);

        // 🔴 **On the screen, not in a tooltip** (user, 2026-09-25): a warning that needs a hover is
        // one nobody reads before choosing. Amber, because a wrong source is an instruction to the
        // model, not a label. Two short sentences, the words any program uses.
        var sourceCaution = Ui.Note("Choose the language the game is set to. It cannot be detected.",
                                    Tone.Warning);
        // Flush left, as the neighbouring bricks place their notes (the hotkey's, the language's):
        // an indent of its own made this one brick read as laid out by somebody else.
        sourceCaution.Margin = new Avalonia.Thickness(0, 4, 0, 0);
        sourceCaution.IsVisible = pinned is null;

        // Said while choosing, under the list, when the choice would settle the source for good
        // (TranslationLanguages.SettlesSource) — and asked again at Apply. The mod's words.
        var settlesNote = Ui.Note(LanguageRules.SettlesSourceNotice, Tone.Warning);
        settlesNote.Margin = new Avalonia.Thickness(0, 4, 0, 0);
        bool Settles() => configured
            && LanguageRules.SettlesSource(publishedSource is not null, localLines, sourceInForce, draftSource);

        // The mod's own words and help (options.json, StrictSourceToggle).
        var strict = new CheckBox
        {
            Content = "Strict source language detection",
            IsChecked = draftStrict,
            FontSize = 12,
            Margin = new Avalonia.Thickness(0, 6, 0, 0),
        };

        // The mod's own help for the switch (options.json, StrictSourceToggle): what it does.
        ToolTip.SetTip(strict,
            "Skip texts that are not in the source language, so foreign or already-translated text is "
            + "left alone. Text in another writing system is skipped with every method. The AI model "
            + "also checks the rest.");

        strict.IsEnabled = MaySetUp(report, strict);

        // What it costs, on the screen: it works only as well as the model tells languages apart,
        // and the model can be checked for exactly that ("Test this model" runs a strict-source
        // case, ModelTestSuite). Amber, because a skipped line stays skipped.
        var caution = Ui.Note(
            "Experimental: it depends on the AI model. Check it with \"Model test\".",
            Tone.Warning);
        caution.Margin = new Avalonia.Thickness(0, 2, 0, 0);

        var skipped = Ui.Note("Lines in other languages are skipped for good.", Tone.Warning);
        skipped.Margin = new Avalonia.Thickness(0, 2, 0, 0);

        TextBlock? pendingLine = null;
        Control? pending = null;
        Button? write = null;

        bool SourceDiffers() =>
            !string.Equals(draftSource ?? "", inGameSource ?? "", StringComparison.OrdinalIgnoreCase);

        // ⚠ Strict only counts while a source is named: with none, the mod has nothing to compare
        // a line against, and the switch is hidden rather than shown ticked and greyed.
        bool StrictDiffers() => draftSource is not null && draftStrict != inGameStrict;

        void RefreshState()
        {
            // A switch whose verb cannot act does not appear — the rule this program keeps everywhere.
            strict.IsVisible = draftSource is not null;

            // Read before ticking, so shown with the switch; the permanent cost once it is ticked.
            caution.IsVisible = strict.IsVisible;
            skipped.IsVisible = strict.IsVisible && draftStrict;

            var count = (SourceDiffers() ? 1 : 0) + (StrictDiffers() ? 1 : 0);

            settlesNote.IsVisible = Settles();
            if (pending is not null) pending.IsVisible = count > 0;

            if (pendingLine is not null)
            {
                var lines = new List<string>();
                if (SourceDiffers())
                    lines.Add($"• source language: {Languages.NameOf(inGameSource) ?? ModSettingControls.SourceAuto} → "
                              + $"{Languages.NameOf(draftSource) ?? ModSettingControls.SourceAuto}");
                if (StrictDiffers())
                    lines.Add($"• strict source language: {(inGameStrict ? "on" : "off")} → {(draftStrict ? "on" : "off")}");
                pendingLine.Text = string.Join(Environment.NewLine, lines);
            }

            if (write is not null)
            {
                write.IsVisible = count > 0;
                ScopeMark.SetLabel(write, $"Apply ({count})");

                var running = _running.IsRunning(report.Game);
                write.IsEnabled = count > 0 && !running && MaySetUp(report, write);
                if (running) ToolTip.SetTip(write, GameWrites.RunningRefusal);
            }
        }

        // Held for the session on a game with nothing to write into yet — see _pendingMod.
        void Hold()
        {
            if (configured)
            {
                // Held so the one-click can carry it too (_pendingChoices) — only what differs.
                var choices = Held(path);
                choices.Source = SourceDiffers()
                    ? draftSource is null ? "auto" : Languages.NameOf(draftSource) ?? draftSource
                    : null;
                choices.Strict = StrictDiffers() ? draftStrict : null;
                Tidy(path);
                ShowActionBar(report);
                return;
            }

            var entry = _pendingMod.TryGetValue(path, out var kept) ? kept.Copy() : DecidedMod(path);
            entry.SourceLanguage = draftSource is null ? null : Languages.NameOf(draftSource);
            entry.StrictSourceLanguage = draftSource is null ? null : draftStrict;
            HoldMod(path, entry);

            // The one-click reads what is held, so its bar has to follow.
            ShowActionBar(report);
        }

        picker.SelectionChanged += (_, _) =>
        {
            var chosen = ModSettingControls.Tag(picker);
            draftSource = string.Equals(chosen, "auto", StringComparison.OrdinalIgnoreCase)
                ? null
                : Languages.Canonical(chosen);

            if (draftSource is null) draftStrict = false;

            Hold();
            RefreshState();
        };

        strict.IsCheckedChanged += (_, _) =>
        {
            draftStrict = strict.IsChecked == true;
            Hold();
            RefreshState();
        };

        yield return row;
        yield return sourceCaution;
        yield return settlesNote;

        if (pinned is not null)
        {
            var why = Ui.Note($"Stays on {Languages.NameOf(Languages.Canonical(pinned)) ?? pinned}: "
                              + (publishedSource is not null
                                  ? "the published translation this game holds is made from it."
                                  : "the translation this game holds already has lines."));
            why.Margin = new Avalonia.Thickness(0, 4, 0, 0);
            yield return why;
        }

        yield return strict;
        yield return caution;
        yield return skipped;

        if (!configured)
        {
            // The same sentence as the neighbouring bricks, for the same fact.
            var later = Ui.Note("Written into the game when UGT Mod is installed.");
            later.Margin = new Avalonia.Thickness(0, 6, 0, 0);
            RefreshState();
            yield return later;
            yield break;
        }

        var state = new StackPanel { Spacing = 4 };
        pendingLine = new TextBlock { FontSize = 11, TextWrapping = TextWrapping.Wrap, Foreground = Brush("TextMuted") };
        state.Children.Add(pendingLine);

        pending = Callout(state, Tone.Warning);
        pending.Margin = new Avalonia.Thickness(0, 6, 0, 0);

        write = ScopeMark.Marked(EditSide.Local, "Apply (1)", enabled: false);
        write.FontSize = 12;
        write.HorizontalAlignment = HorizontalAlignment.Left;
        write.Margin = new Avalonia.Thickness(0, 6, 0, 0);

        write.Click += async (_, _) =>
        {
            if (SourceDiffers() && Settles()
                && !await ConfirmAsync($"Set the source language of {report.Game.Name}?",
                                       LanguageRules.SettlesSourceNotice, "Apply"))
                return;

            Busy(true, "Applying the source language...");

            var writer = new GameConfigWriter(_platform);
            ConfigWriteResult? failed = null;

            if (SourceDiffers())
            {
                // "auto" is how the mod spells "not set" — written back, never a guessed language.
                var result = writer.ApplyOne(path, descriptor!, GameConfigWriter.SourceLanguageKey,
                    draftSource is null ? "auto" : Languages.NameOf(draftSource) ?? draftSource, "source language");
                if (!result.Written) failed = result;
            }

            if (failed is null && StrictDiffers())
            {
                var result = writer.ApplyOne(path, descriptor!, GameConfigWriter.StrictSourceKey,
                    draftStrict, "strict source language");
                if (!result.Written) failed = result;
            }

            Busy(false, "Ready.");

            if (failed is not null)
            {
                await MessageAsync("Nothing was changed",
                    $"The source language could not be written ({failed.Failure}).");
                return;
            }

            // The config.json IS the storage from here — see LanguageDecision.
            Settled(report, GameConfigWriter.SourceLanguageKey);
            Settled(report, GameConfigWriter.StrictSourceKey);

            await ShowSelectedAsync();
        };

        RefreshState();

        yield return pending;
        yield return write;
    }

    /// <summary>
    /// What decides whether this game's source may still change (TranslationLanguages.SourceLocked):
    /// the published source, the lines its file holds, and the source in force — the published
    /// one, else the file's, else the game's config.json. Asked by the source brick and by the
    /// one-click's confirmation, which both write the source.
    /// </summary>
    private (string? Published, int Lines, string? InForce) SourceStanding(GameReport report)
    {
        var published = report.MatchingOnline?.SourceLanguage is { Length: > 0 } stated ? stated : null;
        var lines = report.LocalTranslation?.EntryCount ?? 0;
        var inForce = LanguageRules.Resolve(published, report.LocalTranslation?.SourceLanguage,
                                                   GameConfig(report).Values.SourceLanguage);
        return (published, lines, inForce);
    }

    /// <summary>Whether writing this source into the game settles it for good (TranslationLanguages.SettlesSource).</summary>
    private bool SettlesSource(GameReport report, string? chosen)
    {
        var (published, lines, inForce) = SourceStanding(report);
        return LanguageRules.SettlesSource(published is not null, lines, inForce, chosen);
    }

    /// <summary>
    /// The in-game hotkey: a brick of its own, with its state, its question, its capture and its
    /// verb.
    ///
    /// 🔴 **Same shape and same ORDER as the block above: the box, the callout of what it writes,
    /// then the setting of one's own.** The box above governs the settings and carries their list;
    /// this one governs the key and carries its own. Folded into the list above, this line sat
    /// under a control that does not command it — so ticking that box would leave it stubbornly
    /// unchanged, with nothing on screen to explain why. And laid out in a different order from its
    /// twin, it made the reader relearn the layout halfway down a section they had just understood.
    ///
    /// ⚠ Asked about this game, and nowhere else. Inside it, the mod captured the key against the
    /// real keyboard, which is the only measurement that exists — so the question is never "do I
    /// replace hotkeys" but "do I replace THIS one", unanswerable without both keys in front of
    /// you. That is why it left the defaults screen, and it is not going back.
    ///
    /// 🔴 **Never suppressed by anything in the settings form.** It was, for a day: a hotkey row
    /// there hid this box, on the argument that naming a key was already the answer. That got it
    /// backwards — it let a form decide, out of sight of the key being replaced, exactly what this
    /// box exists to keep in sight. The key is settable again, but HERE, beside the question.
    /// </summary>
    private IEnumerable<Control> HotkeyDecision(GameReport report, GamePreference preference,
                                                Action refresh)
    {
        // 🔴 **No guard on Mod defaults here, and there was one.** This block does two things: it
        // offers to take the key from Mod defaults, and it lets somebody set a key for THIS game.
        // Only the first needs Mod defaults — a replacement needs a second key to offer. Setting one
        // needs nothing at all, and the `yield break` at the top of this method took both away: on a
        // machine whose Mod defaults had never been filled in there was NO WAY ANYWHERE to choose a
        // hotkey, on the first run, which is exactly when somebody wants to.
        //
        // The two halves are guarded separately below.
        var reviewed = _settings.Current.Reviewed;

        // 🔴 **Offered with nothing installed too, and this guard was the last thing hiding it.**
        // "Nothing installed to write into" is true and it is not a reason to take the question
        // away: choosing a shortcut is precisely what somebody does while setting a game up, and
        // the answer has somewhere to go — the same session-held answers the settings form uses
        // before there is a file, laid down by the install.
        var descriptor = InstalledDescriptor(report);
        var installed = descriptor is not null;

        var inGame = installed ? GameConfig(report).InGameHotkey : null;

        // ⚠ Read from the same comparison that feeds the block above — one source, so the two can
        // never disagree about this key. Null means there is nothing to REPORT: the game already
        // agrees, or the key that would be written is one that cannot travel between games. The
        // capture below is offered either way; being settled is not a reason to take the control
        // away.
        // ⚠ Null without Mod defaults, rather than a comparison against a key nobody chose: the
        // second term would be the program's own guess, and reporting "kept — Mod defaults uses X"
        // about a guess states a decision that was never taken.
        var difference = reviewed
            ? Differences(report, preference)
                .FirstOrDefault(d => d.Key == GameConfigWriter.HotkeyKey)
            : null;

        // ⚠ The box only where there is something to DECIDE. A game with no key of its own has
        // nothing to protect: the key is written outright, and a box asking permission to replace
        // a key that does not exist would be a question about nothing.
        if (inGame is not null && reviewed)
        {
            // ⚠ "with mine" named nobody. The key that would replace it comes from Mod defaults,
            // which is a screen with a title — and on a machine whose games may belong to different
            // people, a first person is not merely vague, it claims something.
            var replace = new CheckBox
            {
                Content = "Replace this game's key with the one in Mod defaults",
                IsChecked = preference.ReplaceHotkey,
                FontSize = 12,
                Margin = new Avalonia.Thickness(0, 12, 0, 0),
            };

            // What it decides is written into this game's config.json by the next install, so it is
            // refused on somebody else's game like the rest of this section.
            replace.IsEnabled = MaySetUp(report, replace);

            replace.IsCheckedChanged += (_, _) =>
            {
                preference.ReplaceHotkey = replace.IsChecked == true;
                SaveAnswer(report.Game.Path, p => p.ReplaceHotkey = preference.ReplaceHotkey);

                // ⚠ Posted, unlike the box governing the whole section. That one is a sibling of
                // the blocks a redraw empties and survives it; this one lives inside such a block,
                // so calling the redraw from its own event destroys the box mid-handler and takes
                // the keyboard focus with it — it is left looking pressed and the next Space goes
                // nowhere.
                Avalonia.Threading.Dispatcher.UIThread.Post(refresh);
            };

            yield return replace;
        }

        // 🔴 **Same order as the block above: control, then the callout of what it writes, then the
        // setting of one's own.** This block had the last two the other way round for no reason at
        // all, which is the kind of inconsistency that makes a screen feel arbitrary — the reader
        // has to relearn the layout halfway down a section they had just understood.
        if (difference is not null)
        {
            var state = new StackPanel { Spacing = 4 };

            state.Children.Add(new TextBlock
            {
                // The same sentence shape as every other difference, which is what "the same
                // feeling" asked for: it IS one key of one config.json, and it should read like one.
                Text = difference.Writes
                    ? $"• {difference.Label}: {difference.InGame} → {difference.Ours}"
                    : $"• {difference.Label}: {difference.InGame} — kept. "
                      + $"Mod defaults uses {difference.Ours}.",
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("TextMuted"),
            });

            // Same rule as the block above: orange only when something somebody chose is about to
            // be replaced.
            var reported = difference.Writes
                ? Callout(state, Tone.Warning)
                : Callout(state, Tone.Info);

            ((Border)reported).Margin = new Avalonia.Thickness(0, 6, 0, 0);
            yield return reported;
        }

        // 🔴 **The same capture as Mod defaults, for THIS game.** The brick would be incomplete
        // without it: one could see both keys and take the other one, but not choose a third — and
        // a key is precisely the setting most likely to need to differ from one game to the next.
        // The control is the shared HotkeyEditor, so the refusals it enforces (a key Unity cannot
        // name, a key that means something else in another game) are the same ones Mod defaults
        // enforces, in the same words.
        // ⚠ **And `reviewed`, which is not padding.** This locks the editor below and its tooltip
        // says "untick the box above" — with Mod defaults unfilled there IS no box above, so a
        // ReplaceHotkey left true from an earlier setup would leave the capture disabled pointing at
        // a control that is not on the screen. A condition split in one place has to be followed
        // into everything that read it.
        var takesDefault = reviewed && preference.ReplaceHotkey && inGame is not null;

        // 🔴 **It shows what THIS GAME uses — the field says so, and every other field on this card
        // is filled the same way.** It was seeded from Mod defaults for a while, so a field titled
        // "Key for this game" displayed a key the game does not use, on the one screen whose whole
        // promise is to show what the game holds.
        //
        // ⚠ warnOnArrival: false is what made that honest. A game's key is very often a character
        // key — captured in the game, against the keyboard as that game reads it — and the editor
        // used to greet the reader by declaring their own working choice unusable. It is only
        // unusable FROM HERE, which matters when choosing a new one and not before.
        // 🔴 **Held, not stored.** Every keystroke used to land in preference.Mod.SettingsHotkey and
        // be written to the preferences file straight away — so a key merely tried out was
        // remembered, counted in "N set for this game", and carried into the next install by
        // somebody who never confirmed it.
        //
        // ⚠ Seeded from the session-held answers first, so a key captured before the mod is
        // installed survives this card being redrawn under the person capturing it.
        // ⚠ And on an installed game, from what was captured here and not applied yet
        // (_pendingChoices) — unless the box above now takes Mod defaults' key instead.
        _pendingChoices.TryGetValue(report.Game.Path, out var heldChoices);
        if (takesDefault && heldChoices?.Hotkey is not null)
        {
            heldChoices.Hotkey = null;
            Tidy(report.Game.Path);
        }

        var draftKey = (installed ? heldChoices?.Hotkey : null)
                       ?? (_pendingMod.TryGetValue(report.Game.Path, out var pendingKeys)
                            ? pendingKeys.SettingsHotkey : null)
                       ?? preference.Mod?.SettingsHotkey;

        var editor = new HotkeyEditor(
            draftKey ?? inGame ?? _settings.Current.SettingsHotkey,
            Brush("TextMuted"), Brush("StatusWarning"), warnOnArrival: false);

        // 🔴 **Held, not stored.** Every keystroke used to land in preference.Mod.SettingsHotkey
        // and be written to the preferences file straight away — so a key merely tried out was
        // remembered, counted in "N set for this game", and carried into the next install by
        // somebody who never confirmed it. The block already had a verb; what it lacked was
        // anything to press it FOR.
        //
        // The button below is that verb, and it now does both halves: remember the key, and write
        // it into the game. Nothing before it.

        Button? write = null;

        editor.Changed += () =>
        {
            draftKey = editor.Value;

            // Held so the one-click can carry it too (_pendingChoices) — only a key that differs.
            if (installed && !takesDefault)
            {
                Held(report.Game.Path).Hotkey =
                    draftKey is { } key && !string.Equals(key, inGame, StringComparison.Ordinal) ? key : null;
                Tidy(report.Game.Path);
                ShowActionBar(report);
            }

            RefreshHotkeyApply();
        };

        // Ui.Row, the label column every settings form uses, so this key lines up with the
        // settings form on the same page.
        var row = (StackPanel)Ui.Row("Key for this game", editor.Row);
        row.Margin = new Avalonia.Thickness(0, 8, 0, 0);

        // ⚠ Greyed rather than hidden, and never without words. Ticking the box above means "take
        // the key from Mod defaults", which is an answer to this very question — leaving the
        // capture live would offer a third key that would then not be written.
        ToolTip.SetTip(editor.Row, takesDefault
            ? "Untick \"Replace this game's key…\" to choose a key here instead."
            : "Only keys detected the same way in every game can be set in UGT Manager.");

        // Last, so the account refusal has the final word on both — capturing a key one may not
        // write is the same dead end as ticking a box one may not apply.
        editor.Row.IsEnabled = !takesDefault && MaySetUp(report, editor.Row);

        yield return row;
        yield return editor.Problem;

        // Its own verb, like every other brick: one key, written on its own. Going through the
        // settings apply would write the language, the backend and the update preferences in the
        // same breath, which is not what a button that changes a shortcut may do.
        //
        // ⚠ "Apply (N)", the same as every other block. It was "Apply this key to the game" — a
        // sentence on a button, which is the one thing a label must never be here: this interface
        // ships in no language but English, so every extra word is read in somebody's fourth.
        //
        // ⚠ And the count is NOT dropped because this block holds one setting. The count is the
        // convention: a reader learns "Apply (N)" once and recognises it everywhere. An exception
        // made for being obvious is an exception somebody has to notice.
        // ⚠ **Flush left, like every other line of this brick** (2026-09-05). The 120 indent lined
        // it up under the capture field, which reads as an alignment only while looking at that one
        // row: under a full-width callout and above a full-width sentence, it simply floated in the
        // middle. Its twin above does the same, so the two blocks read as one grammar.
        write = ScopeMark.Marked(EditSide.Local, "Apply", enabled: false);
        write.FontSize = 12;
        write.HorizontalAlignment = HorizontalAlignment.Left;
        write.Margin = new Avalonia.Thickness(0, 6, 0, 0);

        write.Click += async (_, _) =>
        {
            if (draftKey is not { } chosen) return;

            Busy(true, "Applying the key...");

            var result = new GameConfigWriter(_platform).ApplyOne(
                report.Game.Path, descriptor!, GameConfigWriter.HotkeyKey, chosen, "in-game hotkey");

            Busy(false, "Ready.");

            if (!result.Written)
            {
                await MessageAsync("Nothing was changed",
                    $"The key could not be written ({result.Failure}).");
                return;
            }

            // ⚠ Remembered only now, and only because it reached the game. A key stored without
            // having been written is a key the next install would carry on somebody's behalf.
            preference.Mod ??= new GameModOverrides();
            preference.Mod.SettingsHotkey = chosen;

            Settled(report, GameConfigWriter.HotkeyKey, chosen);

            await ShowSelectedAsync();
        };

        RefreshHotkeyApply();

        // 🔴 **No Apply where there is nothing to apply to** — the rule the settings form follows
        // three inches above. With no config.json the verb has no object, so the key is recorded as
        // it is captured and the install lays it down, and the line below says so instead.
        if (installed)
        {
            yield return write;
        }
        else
        {
            editor.Changed += () =>
            {
                if (editor.Value is not { } key) return;

                // ⚠ From what is decided, never from an empty entry: a held entry REPLACES the
                // game's answers when it is applied (PreferenceWithPending), so starting from
                // nothing dropped every other answer this game had the moment a key was captured.
                var held = _pendingMod.TryGetValue(report.Game.Path, out var kept)
                    ? kept.Copy()
                    : DecidedMod(report.Game.Path);

                held.SettingsHotkey = key;
                HoldMod(report.Game.Path, held);
            };

            var later = Ui.Note("Written into the game when UGT Mod is installed.");
            later.Margin = new Avalonia.Thickness(0, 6, 0, 0);
            yield return later;
        }

        void RefreshHotkeyApply()
        {
            if (write is null) return;

            var pending = draftKey is { } key && !string.Equals(key, inGame, StringComparison.Ordinal);

            // ⚠ SetLabel, never Content: the button holds its scope marks beside the text.
            ScopeMark.SetLabel(write, pending ? "Apply (1)" : "Apply");

            ToolTip.SetTip(write, !pending
                ? "This game already uses that key."
                : takesDefault
                    ? "Untick \"Replace this game's key…\" to choose a key here instead."
                    : _running.IsRunning(report.Game)
                        ? $"{report.Game.Name} is running, so its files are locked."
                        : "Writes this key into the game, and keeps it for later installs.");

            // Last, so it has the final word on the tooltip as well as on the state: this writes
            // into a config.json shared by every account on this computer.
            var mine = MaySetUp(report, write);
            write.IsEnabled = pending && !_running.IsRunning(report.Game) && !takesDefault && mine;
        }

        // 🔴 **THE REASON — one line, and it has to be TRUE.** It was a paragraph, then it was
        // "a key can mean something different in each game", which is not a thing a key does: a key
        // has no intent. Two facts make the replacement worth asking about, and both are ordinary:
        // the same physical key is not detected identically by every game, and the game may already
        // have bound that key to something of its own.
        // ⚠ Worded like Mod defaults' own hotkey note (ModSettingControls.HotkeyAdvice): one fact.
        var why = Ui.Note("Letters and symbols are read differently by some games, and this game may "
                          + "already use the key for something else.");
        why.Margin = new Avalonia.Thickness(0, 4, 0, 0);
        yield return why;

    }

    /// <summary>
    /// Where this game's configuration stands against what would be written into it.
    ///
    /// One composition, read by the card, by the band under it and by the confirmation — three
    /// places that were each free to ask the question their own way, which is how two of them end
    /// up answering it differently.
    /// </summary>
    private IReadOnlyList<ConfigDifference> Differences(GameReport report, GamePreference preference)
    {
        var descriptor = InstalledDescriptor(report);
        if (descriptor is null) return Array.Empty<ConfigDifference>();

        // 🔴 **Against Mod defaults, always.** This list answers one question — what would applying
        // Mod defaults change here — and the button under it does exactly that. Comparing against
        // the per-game resolution instead made the list mean something different depending on a
        // checkbox, which is how a button ends up unable to say what it writes.
        //
        // This game's OWN settings are a different brick: the form shows them, and its own verb
        // writes them.
        var settings = _settings.Current;

        return new GameConfigWriter(_platform, new ModUiLibrary(_platform)).Compare(
            report.Game.Path, descriptor, settings,
            TargetFor(report, descriptor, settings, preference), preference, ModUiWrite.Replace);
    }

    /// <summary>
    /// Whether anything answered on this card is still waiting to be written.
    ///
    /// ⚠ The three held drafts, and nothing else: what has been APPLIED is in the game's file and
    /// is not "waiting" — undoing it would mean writing something else, which is a different act
    /// with a different button.
    /// </summary>
    private bool PendingAnswers(GameReport report) =>
        _pendingMod.ContainsKey(report.Game.Path)
        || _pendingPlan.ContainsKey(report.Game.Path)
        || _pendingWay.ContainsKey(report.Game.Path)
        || _pendingTranslation.ContainsKey(report.Game.Path)
        || _pendingChoices.ContainsKey(report.Game.Path)
        || _pendingAssets.ContainsKey(report.Game.Path)
        || LoaderPicks.AnyFor(report.Game.Path)
        || SourcePicks.AnyFor(report.Game.Path);

    /// <summary>A copy of this game's answers as they are decided — stored, nothing held laid over.</summary>
    private GameModOverrides DecidedMod(string gamePath) =>
        _preferences.Read(gamePath).Mod?.Copy() ?? new GameModOverrides();

    /// <summary>
    /// Holds a draft of this game's answers — only while it differs from what is decided.
    ///
    /// 🔴 **Against the STORED answers, never the card's copy** (2026-09-27). The card reasons on
    /// PreferenceWithPending, which already carries what is held: compared with that, a control
    /// that refills after a redraw matched the held draft and threw it away — a change somebody
    /// made, gone without a word. Compared with what is stored, an unchanged draft is dropped
    /// (no Undo with nothing to undo) and a real one is kept.
    /// </summary>
    private void HoldMod(string gamePath, GameModOverrides draft)
    {
        if (draft.SameAs(_preferences.Read(gamePath).Mod)) _pendingMod.Remove(gamePath);
        else _pendingMod[gamePath] = draft;
    }

    /// <summary>
    /// Drops them all, in one gesture.
    ///
    /// ⚠ Held drafts only. The stored preference is left exactly as it is: it holds what was
    /// decided earlier and applied, and a button called Undo must not reach further back than the
    /// answers it is showing.
    /// </summary>
    private void ForgetPendingAnswers(GameReport report)
    {
        _pendingMod.Remove(report.Game.Path);
        _pendingPlan.Remove(report.Game.Path);
        _pendingWay.Remove(report.Game.Path);
        _pendingTranslation.Remove(report.Game.Path);
        _pendingChoices.Remove(report.Game.Path);
        _pendingAssets.Remove(report.Game.Path);
        LoaderPicks.ForgetAll(report.Game.Path);
        SourcePicks.Settled(report.Game.Path);
    }

    /// <summary>
    /// Whether writing this game's configuration is part of the job.
    ///
    /// 🔴 **ONE answer, for the list that promises the step and the plan that performs it.** The
    /// rule lived twice, and the copies drifted: BuildPlan wrote a game's own answers (`hasOwn`),
    /// while the step list only ever considered Mod defaults. Somebody changed a field under "set
    /// it up here", the block's Apply lit up, and the one-click said the game was fully set up —
    /// then would have written those very answers had anything else made it appear.
    /// </summary>
    private bool WouldWriteSettings(GameReport report, GamePreference preference)
    {
        var config = GameConfig(report);

        // Answers of its own are written whatever the box says — the Reviewed guard is about not
        // deciding FOR somebody, and a game they answered themselves is not that.
        //
        // 🔴 **Asked of the preference, never listed here.** This line was a hand-written list of
        // fields and it was short four times, each a field added to the class and forgotten here:
        // the one-click stayed grey over a change the card was showing. The list now lives beside
        // the fields (GamePreference.ForTheConfig), and PreferenceFieldsChecks fails on a field
        // nobody placed.
        //
        // ⚠ Saying "there is material" is not saying "there is work": SettingsWouldChangeAnything
        // is what compares the answers with the file, so an answer already in place produces no step.
        if (preference.HasAnswersForTheConfig) return true;

        return _settings.Current.Reviewed
               && (!config.IsConfigured || preference.UsesModDefaults(config));
    }

    /// <summary>
    /// What would change in this game if the settings were written NOW — measured against the
    /// values that would actually go in.
    ///
    /// ⚠ Deliberately not <see cref="Differences"/>, and the two must not be merged. That one
    /// answers "what would applying Mod defaults change here", always, because the block under it
    /// says exactly that and a list whose meaning moves with a checkbox cannot be read. This one
    /// answers "is there work for the button", which is a different question the moment a game
    /// stops following the defaults.
    ///
    /// ⚠ The same resolution the writer uses (<see cref="SettingsFor"/>), so what is counted here
    /// is what ApplyOwnSettingsAsync and the plan would put in the file — not an estimate of it.
    /// On a game that follows Mod defaults the resolver returns them, so the two calls agree.
    /// </summary>
    private IReadOnlyList<ConfigDifference> WrittenDifferences(GameReport report,
                                                              GamePreference preference)
    {
        var descriptor = InstalledDescriptor(report);
        if (descriptor is null) return Array.Empty<ConfigDifference>();

        var settings = SettingsFor(report, preference);

        return new GameConfigWriter(_platform, new ModUiLibrary(_platform)).Compare(
            report.Game.Path, descriptor, settings,
            TargetFor(report, descriptor, settings, preference), preference, ModUiWriteFor(report, preference));
    }

    /// <summary>
    /// What happens about Mod defaults, and the two ways out — in the bar, which both tabs show.
    ///
    /// 🔴 **The bar is the only part of a card that Home and Set up have in common**, so anything
    /// about how this game will be configured has to be sayable from it. It was not: the message
    /// and its button existed only while the one-click was BLOCKED, so choosing "let the mod ask"
    /// or "set it up here" cleared the block and took the explanation with it. Somebody on Home
    /// then saw a lit button and nothing about what it would set the game up with.
    ///
    /// ⚠ Nothing at all once Mod defaults has been filled in. This is the cold start and no more.
    ///
    /// ⚠ Two ways out because there are two, and one of them is not this window: filling the
    /// defaults in serves every game, answering on Set up serves this one. Neither is the right
    /// answer for everybody, so neither is the only button.
    /// </summary>
    /// <param name="blocking">
    /// Whether the one-click is refusing. It changes the sentence and nothing else: refused, it
    /// says what is missing; allowed, it says what will happen instead.
    /// </param>
    private IEnumerable<Control> ModDefaultsWayOut(GameReport report, bool blocking)
    {
        if (_settings.Current.Reviewed) yield break;

        var preference = _preferences.Read(report.Game.Path);
        var snapshot = GameConfig(report);

        var way = SetupWayOf(preference, snapshot, reviewed: false);

        if (!blocking)
        {
            yield return new TextBlock
            {
                Text = way == SetupWay.Wizard
                    ? "Mod defaults is empty, so UGT Mod asks in the game."
                    : "Mod defaults is empty. This game uses its own settings.",
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("TextMuted"),
            };
        }

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Avalonia.Thickness(0, 4, 0, 0),
        };

        // 🔴 Primary, like every other button that is the way forward. It sat flat and transparent
        // beside a greyed OneClick — the one control on the screen that could be pressed, dressed
        // as the least important thing on it.
        var open = new Button
        {
            Content = "Open Mod defaults",
            FontSize = 12,
            Classes = { "primary" },
        };

        ToolTip.SetTip(open, "Answer once, and every game can be set up from it.");
        open.Click += async (_, _) => await OpenSettingsAsync();
        buttons.Children.Add(open);

        // ⚠ Only from Home. On Set up it would scroll somebody to a block they are looking at.
        if (_gameTab == GameTab.Home)
        {
            var here = new Button { Content = "Set up this game", FontSize = 12 };

            ToolTip.SetTip(here, "Answer for this game alone, on the Set up tab.");

            here.Click += async (_, _) =>
            {
                _gameTab = GameTab.Setup;
                await ShowSelectedAsync();
            };

            buttons.Children.Add(here);
        }

        yield return buttons;
    }

    /// <summary>
    /// One version against another, in a single line, or silence when there is nothing to say.
    /// </summary>
    private Control StandingLine(VersionStanding? standing, string? instead)
    {
        // ⚠ A warning, and it was dressed as a footnote — faded to 0.65 with no colour, so the one
        // line saying "this is not ours, we will never update or remove it" read as less important
        // than the version above it. It is the opposite: it is the sentence that explains why no
        // update will ever be offered here.
        if (instead is not null)
        {
            var note = new TextBlock
            {
                Text = instead,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("StatusWarning"),
            };

            // ⚠ The newer version is stated even here, and it did not used to be: this branch
            // REPLACED the standing line, so a loader somebody else installed showed its version
            // and nothing about the catalog knowing a newer one. Fact first, then the reason we
            // leave it alone — in that order, because the reason only makes sense once you know
            // what is being left alone.
            if (standing is { UpdateAvailable: true })
            {
                var available = new TextBlock
                {
                    Text = $"{standing.Available} is available.",
                    FontSize = 12,
                    Foreground = Brush("StatusInfo"),
                };

                return new StackPanel { Spacing = 2, Children = { available, note } };
            }

            return note;
        }

        // ⚠ Three states. Saying "up to date" when the lookup failed is the one sentence this
        // must never produce: somebody behind a firewall would be told they are current on the
        // strength of a request that never arrived.
        if (standing is null) return new TextBlock { IsVisible = false };

        if (standing.CheckFailed is { } failure)
        {
            // 🔴 **A way to ask again, beside the sentence saying it failed.** There was none: the
            // answer is cached, so the only ways out were re-selecting the game or restarting the
            // program — neither of which anybody guesses, and a reader who does not guess is left
            // with a refusal and nothing to do about it. Forget() exists precisely for this.
            var said = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                VerticalAlignment = VerticalAlignment.Center,
            };

            said.Children.Add(new TextBlock
            {
                Text = $"Could not check for a newer version ({failure}).",
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Brush("StatusWarning"),
            });

            var retry = new Button { Content = "Try again", FontSize = 11 };

            ToolTip.SetTip(retry, "Asks the publisher again. Nothing is installed or changed.");

            retry.Click += async (_, _) =>
            {
                // ⚠ The failure is remembered like the answer would be, so it has to be dropped
                // before asking — otherwise this button re-reads the same refusal.
                _releases.Forget();
                await ShowSelectedAsync();
            };

            said.Children.Add(retry);

            return said;
        }

        if (standing.UpdateAvailable)
        {
            return new TextBlock
            {
                Text = $"{standing.Available} is available.",
                FontSize = 12,
                Foreground = Brush("StatusInfo"),
            };
        }

        if (standing.UpToDate)
        {
            // Green: the state somebody wanted is reached (the card's own colour rules, above).
            return new TextBlock { Text = "Up to date.", FontSize = 12, Foreground = Brush("StatusSuccess") };
        }

        // Both numbers known, neither rankable — two publication lines of the same version. Said
        // plainly instead of "Up to date", which is what it used to fall through to: reassurance
        // is the worst thing to offer when the honest answer is that nobody can tell.
        if (standing.NotComparable)
        {
            return new TextBlock
            {
                Text = $"{standing.Available} is published on your chosen channel. It is a "
                     + $"different branch from {standing.Installed}, so neither is newer.",
                FontSize = 12,
                TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                Foreground = Brush("TextMuted"),
            };
        }

        if (!standing.IsInstalled && standing.Available is { } offered)
        {
            return new TextBlock
            {
                Text = $"{offered} would be installed.",
                FontSize = 12,
                Foreground = Brush("TextMuted"),
            };
        }

        return new TextBlock { IsVisible = false };
    }

    private static Control SectionTitle(string text) => new TextBlock
    {
        Text = text,
        FontWeight = FontWeight.SemiBold,
        Foreground = Brush("TextPrimary"),
    };

    // ---------------------------------------------------------------- the one button

    /// <summary>
    /// Why the one-click cannot run yet, in one sentence, or null when it can.
    ///
    /// ⚠ Never a bare disabled button. A greyed control with no reason is the single most
    /// frustrating thing an installer can show: the person can see the thing they want and has no
    /// way to learn what stands between them and it. Every branch here produces words, and the
    /// ones a person can act on produce a button too.
    /// </summary>
    /// <summary>
    /// Whether setting THIS game up would draw on Mod defaults at all.
    ///
    /// ⚠ The box, resolved the way the box resolves — untouched on an unconfigured game means yes,
    /// which is why a fresh library is still told to fill the defaults in. Unticked means no, and
    /// no is an answer: it is not a game waiting for something, it is a game that said it does not
    /// want it.
    /// </summary>
    private bool NeedsModDefaults(GameReport report) =>
        PreferenceWithPending(report.Game.Path).UsesModDefaults(GameConfig(report));

    /// <summary>
    /// Whether the mod still asks its own questions in this game after we write to it.
    ///
    /// ⚠ Two ways to reach it, and the second is not a preference: somebody may ask for it on this
    /// game, and a machine whose Mod defaults have never been filled in gets it regardless — what
    /// would be written then is the program's own guesses, and the wizard is the only thing that
    /// will ever correct them. Same rule as InstallEngine.Plan, which cannot call this.
    /// </summary>
    private bool LetsWizardAsk(GameReport report, GamePreference preference) =>
        preference.LetWizardAsk || !_settings.Current.Reviewed;

    private string? WhyNotReady(GameReport report)
    {
        if (!report.Game.IsModdable)
            return ModdabilityProbe.Explain(report.Game);

        if (report.Blockers.Count > 0)
            return report.Blockers[0];

        if (_running.IsRunning(report.Game))
            return "The game is running. Close it first.";

        if (report.RecommendedLoader is null && report.InstalledLoader is null)
            return report.RecommendationReason ?? "No mod loader fits this game.";

        // The prerequisite that is about the person rather than the game. Without it we do not
        // know their language, so "install everything and be ready to play" is a promise we
        // cannot keep — the mod would open its own wizard on first launch and ask them there.
        // ⚠ Short, and short is the point. This read "Mod defaults has not been filled in yet, so
        // there is nothing to configure this game with." — a subordinate clause explaining a
        // consequence, in the fourth language of most of the people reading it, sitting above the
        // button that fixes it. The eye takes in what is short; what is long it skips, and skipping
        // this one leaves somebody in front of a greyed button with no way forward.
        //
        // The reason lives in the banner at the top of the card, which has the room for it.
        //
        // 🔴 **Only where the defaults would actually be used.** This refused unconditionally, so
        // unticking "Use Mod defaults in this game" — saying in as many words that this game does
        // not want them — left the OneClick greyed for a prerequisite the game had just opted out
        // of. Nothing was missing at that point: the loader and the mod go in, no setting is
        // written, and the mod's own first-run wizard asks inside the game, which is the fallback
        // this whole guard exists to protect.
        if (!_settings.Current.Reviewed && NeedsModDefaults(report))
            return "Fill in Mod defaults first.";

        // 🔴 **Nothing to translate with, so nothing to set up for.** Community translations are
        // the chosen source, this game has none, and no translator is named: the one click would
        // install the loader, the mod and the settings, every step would succeed, and the game
        // would run in its own language. Four green ticks and a promise nobody kept.
        //
        // ⚠ **This became a refusal the day translating by hand got a NAME.** Greying it before
        // would have closed the one path this product says needs no AI and no account — somebody
        // starting a translation themselves needs exactly this install. "Captures only" is that
        // answer, said out loud, and it reads as a translator here: choose it and the button comes
        // back.
        //
        // ⚠ Only where the defaults are actually used, like the guard above: a game keeping its
        // own configuration may name a translator this does not read.
        if (report.OnlineTranslations.Count == 0
            && NeedsModDefaults(report)
            && TranslationBackendLabel(_settings.Current) is null)
        {
            return "Nothing to translate this game with yet.";
        }

        return null;
    }

    /// <summary>
    /// The one button, pinned under the card, and everything it needs to be honest about.
    ///
    /// Hidden entirely on the overview and on a game that is already finished — a button that
    /// would do nothing is worse than no button, because it invites a click to find out.
    /// </summary>
    private void ShowActionBar(GameReport report)
    {
        // A game nothing can be installed into gets no band at all. The card already says why, in
        // red, at the top; a disabled button repeating it underneath would be a second voice
        // saying the same no — and it would suggest there is a way to press through it.
        if (!report.Game.IsModdable)
        {
            ActionBar.IsVisible = false;
            ActionBar.Content = null;
            return;
        }

        // 🔴 **Two objects, and conflating them cost somebody their answers.** This method both
        // DESCRIBES what the one-click would do and WRITES one field further down
        // (`InstallTranslation`, saved on the spot). Reading a copy for the description and then
        // saving that copy put a snapshot taken before the person's last change back over the
        // stored preference: ticking "set it up here" was undone by the next redraw, silently.
        //
        // So: the live object to write, a copy to describe. They are not interchangeable, and the
        // one that goes to Set must be the one Read handed back.
        var preference = _preferences.Read(report.Game.Path);

        // ⚠ Pending answers included: the bar describes what the one-click would do, and running it
        // reads the pending ones too. Describing an act and performing it must read the same thing.
        var described = EffectivePreference(report);
        var blocked = WhyNotReady(report);

        var body = new StackPanel { Spacing = 8 };

        // What it is about to do, listed before it does it. The same courtesy the install
        // confirmation already extends — here it is permanent, so the button never has to be
        // pressed to find out what it means.
        var steps = OneClickSteps(report, described).ToList();

        // ⚠ An unticked box makes the step list empty, so "nothing left to do" cannot be decided
        // on that list alone: on a game already up to date, holding a translation with unpublished
        // work, every step is absent precisely BECAUSE there is an offer standing — and taking the
        // shortcut here left the box that offers it unreachable.
        //
        // ⚠ Read exactly as the box itself is, or the two disagree and the bar says "there is
        // still something on offer" under a row where no box is drawn — leaving a game that IS
        // fully set up unable to say so.
        var offered = MaySetUp(report)
                      && TranslationOffers.For(report, TranslationWaiting(report))
                         is not (TranslationOffer.None or TranslationOffer.AlreadyInPlace);

        // ⚠ Whatever blocks the button: with nothing to do, what blocks it does not matter, and the
        // running game in particular used to turn "fully set up" into a greyed one-click that had
        // nothing to offer.
        if (steps.Count == 0 && !offered)
        {
            // Everything this button could do is already done. Said rather than left blank:
            // an empty bar where a button used to be reads as something having gone wrong.
            //
            // ⚠ And it still carries the way to play. This is the card somebody opens precisely
            // because there is nothing left to arrange; sending them back to the list to find the
            // button they just walked past would be the one wrong turn left on this screen.
            var done = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };

            // Green, not faded: this is the state somebody wanted, and faded text reads as disabled.
            var settled = new TextBlock
            {
                Text = "This game is fully set up.",
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Brush("StatusSuccess"),
            };

            Grid.SetColumn(settled, 0);
            done.Children.Add(settled);

            if (PlayButton(report.Game, small: false, _running.IsRunning(report.Game), report) is { } start)
            {
                start.Margin = new Avalonia.Thickness(16, 0, 0, 0);
                start.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(start, 1);
                done.Children.Add(start);
            }

            body.Children.Add(done);

            ActionBar.Content = ActionBarShell(body);
            ActionBar.IsVisible = true;
            return;
        }

        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };

        var explanation = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };

        if (blocked is not null)
        {
            explanation.Children.Add(new TextBlock
            {
                Text = blocked,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("StatusWarning"),
            });

            foreach (var control in ModDefaultsWayOut(report, blocking: true))
                explanation.Children.Add(control);
        }
        else
        {
            // An empty list with an offer standing is the one case where the button has nothing to
            // do and the bar still has something to say: everything is installed, and the only
            // thing left is a decision nobody has taken.
            explanation.Children.Add(new TextBlock
            {
                Text = steps.Count > 0
                    ? string.Join("  ·  ", steps.Select(step => step.Text))
                    : "This game is installed and up to date.",
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("TextSecondary"),
            });

            // ⚠ **After the steps, because it qualifies them.** Unblocked means a way was chosen —
            // the mod asks in the game, or this game answers for itself — and this is the case that
            // was silent: the message and its button lived only while the one-click was refusing,
            // so choosing a way cleared the block and took the explanation with it.
            //
            // ⚠ And the bar is the one part of a card that BOTH tabs show. Somebody arriving on
            // Home saw a lit button and nothing about what it would configure the game with, the
            // answer being on a tab they had not opened.
            foreach (var control in ModDefaultsWayOut(report, blocking: false))
                explanation.Children.Add(control);
        }

        Grid.SetColumn(explanation, 0);
        row.Children.Add(explanation);

        var right = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Avalonia.Thickness(16, 0, 0, 0),
        };

        // 🔴 **Under the sentence, not beside the buttons.** It changes what the button does, so it
        // was put next to it — and that cost the sentence its width: the buttons take what they
        // need, the box took its own text width on top, and the explanation was left with a strip
        // narrow enough to wrap "swap the translation here for another one, and set this game to
        // English (it will ask first)" over ten lines. A bar that is one line tall became a third
        // of the window.
        //
        // ⚠ It still reads as belonging to the act: it sits directly under the step it qualifies,
        // which is the sentence that names that act. Column 0 grows with the window; the button
        // column never does.
        //
        // ⚠ Absent when there is nothing for it to do — nothing published to take, the file here
        // already IS the one that would be taken, or this game is set up under another account. A
        // ticked box that re-downloads the same bytes reads as an action, an unticked one reads as
        // something being withheld, and either of them on somebody else's game offers a write that
        // every other control on the card refuses.
        //
        // 🔴 **Not conditioned on the box's own value**, which would be a trap: unticked, the step
        // disappears, and a box that hid itself could never be ticked again. It is conditioned on
        // what exists regardless of the answer.
        var offer = TranslationOffers.For(report, TranslationWaiting(report));

        if (MaySetUp(report) && offer is not (TranslationOffer.None or TranslationOffer.AlreadyInPlace))
        {
            var replaces = offer is TranslationOffer.ReplacesWork or TranslationOffer.ReplacesChoice;

            var withTranslation = new CheckBox
            {
                // The verb tells them which of the two acts this is, before they read anything
                // else. "with a translation" on a game holding their own month of work was the
                // same four words as on an empty one.
                // ⚠ "here" named nothing — the box, the card, the game? The rule is to name the
                // thing: what gets replaced is the translation this game currently runs.
                Content = replaces
                    ? "and replace the one this game runs"
                    : "with a translation",
                IsChecked = _takeTranslation,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Brush(replaces ? "StatusWarning" : "TextSecondary"),
            };

            ToolTip.SetTip(withTranslation, replaces
                // ⚠ No "not ticked on purpose": a translation chosen in the list ticks it over a
                // different published one (TranslationOffers.StartsTicked).
                ? TranslationOffers.Caution(offer)
                  + " When ticked, you are asked to confirm, and the current file is backed up."
                // ⚠ Says what unticking DOES — skip the download — not what it feels like. The
                // previous wording, "untick to start from a blank sheet", promised a reset this
                // box has never performed: it decides whether a translation comes down with the
                // install, and on a game that already holds one, unticking leaves it exactly
                // where it is.
                : "Takes the best-ranked translation published in your language. Untick to install "
                  + "without one and build your own as you play.");

            withTranslation.IsCheckedChanged += (_, _) =>
            {
                _takeTranslation = withTranslation.IsChecked == true;

                // Remembered as their answer. It is only ever honoured again where nothing is at
                // stake, so storing a yes here cannot come back to bite them on a game that has
                // acquired unpublished work since.
                preference.InstallTranslation = _takeTranslation;
                _preferences.Set(report.Game.Path, preference);

                // The list of steps depends on it, so the sentence beside the button has to follow.
                ShowActionBar(report);
            };

            withTranslation.Margin = new Avalonia.Thickness(0, 4, 0, 0);
            withTranslation.HorizontalAlignment = HorizontalAlignment.Left;
            explanation.Children.Add(withTranslation);
        }

        var go = new Button
        {
            Content = OneClickVerb(steps),
            Classes = { "primary" },

            // Nothing in the list means nothing would happen. Enabled, it would spend a click and
            // a confirmation to do nothing — which reads as a failure rather than as "there was
            // nothing to do", and sends people looking for what went wrong.
            IsEnabled = blocked is null && steps.Count > 0,
            MinWidth = 150,
        };

        go.Click += async (_, _) => await RunOneClickAsync(report);

        // 🔴 **The way back, beside the way forward.** Every block on this card offers Undo next to
        // its own Apply; the bar, which gathers what all of them are waiting to write, offered only
        // the going. Somebody who changed three things across three blocks and thought better of it
        // had to find each block and undo it there — and the blocks are folded away by default.
        //
        // ⚠ Present only while something is waiting, like the counters it mirrors: a control that
        // can undo nothing is not reassurance, it is furniture.
        //
        // ⚠ "Undo", the word this program already uses beside a pending change — never "Cancel",
        // which in a window means "close without doing anything" and would be read as leaving.
        if (PendingAnswers(report))
        {
            var undo = new Button { Content = "Undo", MinWidth = 90 };

            ToolTip.SetTip(undo, "Clears the choices on this page that are not applied yet. Nothing "
                                 + "in the game is changed.");

            undo.Click += async (_, _) =>
            {
                ForgetPendingAnswers(report);

                // The whole card: these answers are shown by the blocks that hold them, not only
                // by this bar. Safe here — unlike inside a form, nobody is typing in the bar.
                await ShowSelectedAsync();
            };

            right.Children.Add(undo);
        }

        right.Children.Add(go);

        // After the set-up button, not before it: the order on this bar is the order of the two
        // acts. Present even when there is nothing left to set up — a card whose every job is done
        // is exactly the one somebody opened in order to go and play.
        if (PlayButton(report.Game, small: false, _running.IsRunning(report.Game), report) is { } play)
            right.Children.Add(play);

        Grid.SetColumn(right, 1);
        row.Children.Add(right);

        body.Children.Add(row);

        ActionBar.Content = ActionBarShell(body);
        ActionBar.IsVisible = true;
    }

    /// <summary>The band itself: same surface as the status bar, so it reads as part of the frame.</summary>
    private Control ActionBarShell(Control content) => new Border
    {
        Background = Brush("SurfaceBar"),
        BorderBrush = Brush("BorderSubtle"),
        BorderThickness = new Avalonia.Thickness(0, 1, 0, 0),
        Padding = new Avalonia.Thickness(20, 12, 24, 12),
        Child = content,
    };

    /// <summary>
    /// The kind of act a one-click step is, apart from the sentence describing it.
    ///
    /// ⚠ Exists so the BUTTON can be named from the very list it is about to run. It was labelled
    /// "OneClick Set Up this Game" always — on a game already set up whose only pending act was an
    /// update, and on one where nothing was pending at all. Deriving the label from the same list
    /// the sentence beside it comes from is what makes the two incapable of disagreeing.
    /// </summary>
    private enum OneClickAct
    {
        InstallLoader, UpdateLoader, InstallMod, UpdateMod, AddRuntimeLibraries,
        ApplySettings, ApplyChoices, AddAssets, TakeTranslation, UpdateTranslation, ReplaceTranslation,
    }

    /// <summary>One act, and the sentence shown for it.</summary>
    private sealed record OneClickStep(OneClickAct Act, string Text);

    /// <summary>
    /// What one click would actually do here, in order, and nothing it would not.
    ///
    /// Recomputed rather than remembered, so the sentence cannot describe a state the game left
    /// behind two rescans ago.
    /// </summary>
    private IEnumerable<OneClickStep> OneClickSteps(GameReport report, GamePreference preference)
    {
        // 🔴 **Asked once, for the two steps that write into somebody else's game.** Installing is
        // not among them — see MaySetUp, which says why the line is drawn there.
        var mayChangeThisGame = MaySetUp(report);

        // ⚠ RecommendedLoader carries the loader picked on the card (LoaderPicks), and BuildPlan
        // installs that same one — the step reads what the click does, version included.
        if (report.InstalledLoader is null && report.RecommendedLoader is { } loader)
            yield return new(OneClickAct.InstallLoader, $"install {LoaderNamed(loader, report.Game.Path)}");
        else if (report.LoaderUpdateOffered)
            yield return new(OneClickAct.UpdateLoader,
                             $"update the loader to {report.LoaderStanding!.Available}");

        // ⚠ One question — report.PluginWriteOffered — asked here and by BuildPlan. The two
        // branches below only choose the WORDS; whether there is a step at all is decided once.
        if (report.PluginWriteOffered)
        {
            yield return report.InstalledPluginVersion is null
                ? new(OneClickAct.InstallMod, "install UGT Mod")
                : new(OneClickAct.UpdateMod, $"update UGT Mod to {report.PluginStanding!.Available}");
        }

        // ⚠ The same condition the plan reads (RuntimeLibrariesState.WriteOffered), so the list
        // promises exactly what the click does. Named, because "a DLL is missing" is precisely the
        // thing somebody wants to see being dealt with.
        if (report.RuntimeLibraries is { WriteOffered: true, Need: { } need })
        {
            // ⚠ The sources are part of the promise, and the confirmation names them in pickers
            // right under this line (SourcePicker) — not here, where a sentence would go on naming
            // the first source after somebody picked another.
            yield return new(OneClickAct.AddRuntimeLibraries, $"add missing libraries ({need.Lacking})");
        }

        // ⚠ Only when it would actually change something. This step used to be listed whenever the
        // box was ticked — which it is by default — so the list was NEVER empty, "nothing left for
        // one click to do" was unreachable on any game, and the button stayed lit offering to
        // rewrite a config.json with the values already in it.
        //
        // ⚠ Conditional on the box, because the one-click applies the preference and decides
        // nothing of its own. Unticked, an already-configured game is left alone — its own settings
        // are written by their own button, which is what every other brick on this card does too.
        //
        // ⚠ **Except on a game with no configuration at all**, where the box protects a file that
        // does not exist and its own settings have no button either: theirs is silent with nowhere
        // to write. Left as it was, the one path a first-time player takes wrote nothing anywhere.
        // Same condition as BuildPlan, and it has to stay the same one — this list is the promise
        // and that method is the act.
        //
        // 🔴 **And never on a game set up under another account, whatever the box says.** The box
        // answers "should this game follow Mod defaults" — a preference held per Windows account,
        // about a config.json shared by the whole computer. Ticked by default, it was enough on its
        // own to rewrite somebody else's language, model and key from this account's answers.
        // 🔴 **Restored after being removed, and the removal is worth recording.** The condition
        // was dropped so that a game answering for itself would also get its settings written by
        // the one-click. That is a real gap — but this step is not the way to fill it, and the
        // proof is one comment above `Differences`: that list compares against **Mod defaults,
        // always**, deliberately, so that the button under it can say what it writes. Widening the
        // step made a list that only ever speaks of Mod defaults drive a step on a game that had
        // explicitly refused them: "apply Mod defaults (1 change)" appeared under "set it up here",
        // offering to write a value nobody had asked for.
        //
        // ⚠ The gap was real and is closed by a step of its own, just below, not by this one: what
        // the bricks of Set up (language, source, key, translation switch) were given on a
        // configured game is held in `_pendingChoices` and written by `OneClickAct.ApplyChoices`,
        // compared against the GAME rather than against Mod defaults (2026-09-26).
        if (mayChangeThisGame
            && WouldWriteSettings(report, preference)
            && SettingsWouldChangeAnything(report, preference))
        {
            yield return new(OneClickAct.ApplySettings, SettingsStepText(report, preference));
        }

        // What the bricks of Set up were given on this configured game and have not written yet —
        // carried out by the one-click as well as by their own Apply (see _pendingChoices), and
        // named one by one so the confirmation says what changes. Only where this account may write.
        if (mayChangeThisGame && PendingChoices(report) is { Count: > 0 } choices)
        {
            yield return new(OneClickAct.ApplyChoices,
                "set this game's " + string.Join(", ", choices.Select(c => c.Said)));
        }

        // What was dropped on the Assets tab and accepted there — its own Apply (N), carried out by
        // the one-click as well, like the bricks above. Only where this account may write.
        if (mayChangeThisGame && PendingAssetCount(report.Game.Path) is > 0 and var assets)
        {
            yield return new(OneClickAct.AddAssets,
                "add " + Composition.Amount(assets, "font or image", "fonts and images"));
        }

        // 🔴 **The one-click writes the translation file too, so it obeys the account rule.**
        //
        // Every control that replaces this file is greyed on a game set up under another account —
        // the workbench's six, and the swap button beside the picked translation. This list was the
        // way round all of them: one click, and somebody else's translation is overwritten from the
        // bar at the bottom of the window. Same defect as the swap button, one screen further out.
        //
        // ⚠ Only the translation step is dropped. Installing the loader or the mod puts OUR software
        // in place and takes nothing away from anybody; what must not happen is writing over the
        // work or the settings another user of this computer put there.
        if (!mayChangeThisGame || !_takeTranslation
            || TranslationWaiting(report) is not { } chosen) yield break;

        // ⚠ **The language the game is about to be pointed at, when it moves.** Taking a
        // translation also writes `target_language`, and only the fourth wording below ever named a
        // language — so a swap or an update changed what the game translates INTO without a word.
        // Said only when it actually changes: AlignGameLanguage writes nothing otherwise.
        var switching = LanguageSwitchOnTaking(report, chosen);
        var andLanguage = switching is { } move ? $", and set this game to {move.To}" : "";

        // Worded by what it would DO, not by what exists. The three are different acts and the
        // person is about to authorise one of them with a single click.
        yield return TranslationOffers.For(report, chosen) switch
        {
            TranslationOffer.ReplacesWork => new(OneClickAct.ReplaceTranslation,
                $"replace this game's translation, losing unpublished lines{andLanguage} (asks first)"),
            TranslationOffer.ReplacesChoice => new(OneClickAct.ReplaceTranslation,
                $"replace this game's translation with another one{andLanguage} (asks first)"),
            TranslationOffer.FreeToTake when report.LocalTranslation is not null =>
                new(OneClickAct.UpdateTranslation, $"update the translation{andLanguage}"),
            _ => new(OneClickAct.TakeTranslation,
                $"take the {chosen.TargetLanguage ?? Languages.NameOf(_settings.ResolveTargetLanguage())} "
                + $"translation by {People.MentionOf(chosen.Author, _settings.Current.ApiUser)}"),
        };
    }

    /// <summary>
    /// The words for the settings step: WHERE the values come from, and how many move.
    ///
    /// ⚠ "apply your settings" said neither, and both matter now. A reader cannot tell Mod defaults
    /// from this game's own answers by looking at the result, so the sentence has to NAME which is
    /// in force — and a figure turns a promise into something checkable before the click rather
    /// than after it.
    ///
    /// No figure on a game with no configuration yet: nothing is CHANGING there, everything is
    /// being created, and "12 changes" would count a file into existence.
    /// </summary>
    private string SettingsStepText(GameReport report, GamePreference preference)
    {
        var changes = WrittenDifferences(report, preference).Count(d => d.Writes);
        var counted = changes > 0 ? $" ({Composition.Amount(changes, "change", "changes")})" : "";

        // ⚠ **The act, when the way chosen is "Set it up in the game".** Its write is the mod's
        // Setup coming back, not settings going in — "apply the settings this game keeps" would
        // name the one thing it does not do. Same words as the radio that chose it.
        if (preference.LetWizardAsk && !preference.UsesModDefaults(GameConfig(report)))
            return GameConfig(report).FirstRunCompleted
                ? "show UGT Mod's setup screen again at the next game start"
                : "let UGT Mod show its setup screen when the game starts";

        // ⚠ **Two sources when there are two, because "apply Mod defaults" was only half true.** A
        // game that answered for itself is set up from the defaults EXCEPT where it answered, and
        // announcing the defaults alone told somebody their two answers were about to be ignored —
        // which, before they were laid down at install, they had been.
        //
        // ⚠ This used to be reachable only with the box ticked, hence the single source. It is now
        // reached on a game with no configuration whatever the box says.
        var own = preference.Mod?.Count ?? 0;

        // ⚠ **What is actually going in, named.** A game that does not follow Mod defaults is
        // written from its own answers and from what it already holds — announcing "Mod defaults"
        // there offered to write the one thing its owner had refused.
        var source = !preference.UsesModDefaults(GameConfig(report))
            ? (own == 0 ? "the settings this game keeps"
                        : $"the {own} set for this game")
            : own == 0
            ? "Mod defaults"
            : $"Mod defaults, with {own} set for this game";

        return $"apply {source}{counted}";
    }

    /// <summary>
    /// Whether writing the defaults into this game would change anything at all.
    ///
    /// Three answers, and the first two are yes for the same reason: there is no configuration
    /// here yet, so applying the defaults creates one. Only a game that HAS a config can be found
    /// to already agree with them — which is exactly what <see cref="GameConfigWriter.Compare"/>
    /// answers, and what the list of differences on this card already shows.
    /// </summary>
    private bool SettingsWouldChangeAnything(GameReport report, GamePreference preference)
    {
        var descriptor = InstalledDescriptor(report);

        // No loader yet: nothing has been written anywhere, and the install will write it.
        if (descriptor is null) return true;

        if (!LocalTranslationProbe.HasConfig(report.Game.Path, descriptor)) return true;

        // ⚠ Only the lines that WRITE. A difference shown so a decision can be taken — the hotkey
        // this game is deliberately keeping — is not work for the button: counting it would light
        // a one-click whose settings step then changed nothing, which reads as a failure rather
        // than as "there was nothing to do". See ConfigDifference.Writes.
        //
        // ⚠ Against what would ACTUALLY be written, which is not always Mod defaults — see
        // WrittenDifferences. On a game following the defaults the two are the same call.
        return WrittenDifferences(report, preference).Any(d => d.Writes);
    }

    /// <summary>
    /// The button's own words, taken from the acts it is about to perform.
    ///
    /// ⚠ Named after the DOMINANT act, in the order somebody would describe the job themselves:
    /// putting something in place outranks updating it, updating the tool outranks fetching a
    /// translation, and settings come last because they are the one act nobody would call a
    /// set-up. An empty list says so instead of pretending — the button is disabled beneath it.
    /// </summary>
    private static string OneClickVerb(IReadOnlyList<OneClickStep> steps)
    {
        if (steps.Count == 0) return "Nothing to OneClick";

        if (steps.Any(s => s.Act is OneClickAct.InstallLoader or OneClickAct.InstallMod or OneClickAct.AddRuntimeLibraries))
            return "OneClick Set Up this Game";

        if (steps.Any(s => s.Act is OneClickAct.UpdateLoader or OneClickAct.UpdateMod))
            return "OneClick Update this Game";

        if (steps.Any(s => s.Act is OneClickAct.UpdateTranslation))
            return "OneClick Update the Translation";

        if (steps.Any(s => s.Act is OneClickAct.TakeTranslation or OneClickAct.ReplaceTranslation))
            return "OneClick Get the Translation";

        return "OneClick Apply your Settings";
    }

    /// <summary>
    /// Which translation one click would take, or null when it would take none.
    ///
    /// ⚠ The rule is <see cref="TranslationChoice.Pick"/>; this only says where its answers come
    /// from. The choice is the PENDING one — the stored id says which translation this game was set
    /// up WITH, and reading that as a request re-offered it for ever.
    /// </summary>
    private OnlineTranslation? PickTranslation(GameReport report) =>
        TranslationChoice.Pick(report, _settings.ResolveTargetLanguage(),
                               ChosenTranslation(report.Game.Path), OwnBranch(report));

    /// <summary>
    /// Does everything this game still needs, in one go, asking only where something is at stake.
    ///
    /// ⚠ The questions are asked BEFORE anything is written, not between steps. Somebody who
    /// pressed one button should not be interrupted three times while files are half in place —
    /// and a refusal at question two would otherwise leave a game in a state nobody chose.
    /// </summary>
    private async Task RunOneClickAsync(GameReport report)
    {
        if (WhyNotReady(report) is not null) return;

        // Before the steps: the loader step names the build, and the plan installs that same one.
        if (report.RecommendedLoader is { } loaderHere
            && (report.InstalledLoader is null || report.LoaderUpdateOffered))
        {
            await ResolveLoaderBuildAsync(loaderHere, report.Game.Path);
        }

        var preference = _preferences.Read(report.Game.Path);

        // ⚠ The same reading as the list of steps and the box beside the button. It was
        // PickTranslation here and TranslationWaiting there, which is how a bar promising three
        // acts performs four — and the fourth writes a file.
        var translation = _takeTranslation && MaySetUp(report) ? TranslationWaiting(report) : null;

        // 🔴 **A copy for the question, the real thing only once it is answered.** The list below
        // has to name what is pending — a step reading "apply Mod defaults" while two answers wait
        // beside it is the confirmation lying about the act it is confirming. But promoting them
        // here would write unvalidated answers to disk for somebody who then presses Cancel.
        var shown = preference.Copy();
        ValidateInto(report, shown, save: false);

        // Everything at stake, gathered and asked once.
        var body = new StackPanel { Spacing = 10 };

        var steps = OneClickSteps(report, shown).ToList();

        // The sources picked in the pickers below — null keeps what the card shows.
        string? pickedLibraries = null;
        string? pickedModules = null;

        // 🔴 **The box to tick follows the pickers** (user's decision, 2026-09-22): shown while the
        // source picked for a batch is Unity's server or another game AND that notice was never
        // accepted on this machine — the pickers below show the notice itself in that case.
        var (unityBox, localBox) = AcceptanceBoxes();
        var runtime0 = report.RuntimeLibraries;
        var libraryOptions = runtime0.Need is { Missing.Count: > 0 } ? ClassLibraryOptions(runtime0) : Array.Empty<SourceOption>();
        var moduleOptions = runtime0.Need?.Modules is not null ? ModuleOptions(runtime0) : Array.Empty<SourceOption>();
        var libraryKind = libraryOptions.FirstOrDefault(o => o.Id == runtime0.ClassLibrarySource?.Source.Id)?.Kind;
        var moduleKind = moduleOptions.FirstOrDefault(o => o.Id == runtime0.ModuleSource?.Source.Id)?.Kind;
        var suppliesLibraries = steps.Any(s => s.Act is OneClickAct.AddRuntimeLibraries);

        void ShowAcceptances()
        {
            var read = _settings.Current;
            bool Uses(SourceKind kind) => suppliesLibraries && (libraryKind == kind || moduleKind == kind);
            unityBox.IsVisible = Uses(SourceKind.UnityServer) && !read.UnityDownloadNoticeRead;
            localBox.IsVisible = Uses(SourceKind.Game) && !read.LocalCopyNoticeRead;
        }

        ShowAcceptances();

        // ⚠ One block per step rather than one paragraph, so the settings step can carry its own
        // detail. It used to be a single joined string, and "apply your settings" was therefore a
        // sentence with nothing behind it: the one act about to rewrite a file the player has been
        // living in was the only one whose consequences could not be read before agreeing to them.
        foreach (var step in steps)
        {
            body.Children.Add(new TextBlock
            {
                Text = "• " + step.Text,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("TextSecondary"),
            });

            if (step.Act is OneClickAct.ApplySettings)
                foreach (var detail in SettingsDetail(report, preference)) body.Children.Add(detail);

            // The build named above is the catalogue's pin because the publisher did not answer —
            // the same notice the separate install confirmation carries (InstallPlan.Describe).
            if (step.Act is OneClickAct.InstallLoader or OneClickAct.UpdateLoader
                && report.RecommendedLoader is { } named
                && LoaderPicks.BuildFor(report.Game.Path, named.Id) is null
                && LoaderBuildResolver.Known(named, ChannelOf(named)) is { IsPinnedFallback: true })
            {
                body.Children.Add(Ui.Note(LoaderBuild.UnreachableNotice(named.Display), Tone.Warning));
            }

            // The held source written by this step can settle it for good — the source brick's
            // own Apply asks the same (SourceDecision): one fact, said at both doors.
            if (step.Act is OneClickAct.ApplyChoices
                && _pendingChoices.TryGetValue(report.Game.Path, out var heldChoices)
                && heldChoices.Source is { } heldSource
                && SettlesSource(report, heldSource))
            {
                body.Children.Add(Ui.Note(LanguageRules.SettlesSourceNotice, Tone.Warning));
            }

            // 🔴 **Where each batch comes from, changeable HERE** (user's decision, 2026-09-21): the
            // confirmation is the last moment somebody reads before files are copied from another
            // game or fetched from Unity, so the choice and its warning are put where the eye is.
            if (step.Act is OneClickAct.AddRuntimeLibraries)
            {
                var state = report.RuntimeLibraries;

                if (state.Need is { Missing.Count: > 0 })
                    body.Children.Add(SourcePicker(".NET libraries from", libraryOptions,
                                                   state.ClassLibrarySource?.Source.Id, id =>
                                                   {
                                                       pickedLibraries = id;
                                                       libraryKind = libraryOptions.FirstOrDefault(o => o.Id == id)?.Kind;
                                                       ShowAcceptances();
                                                   }));

                if (state.Need?.Modules is not null)
                    body.Children.Add(SourcePicker("Engine modules from", moduleOptions,
                                                   state.ModuleSource?.Source.Id, id =>
                                                   {
                                                       pickedModules = id;
                                                       moduleKind = moduleOptions.FirstOrDefault(o => o.Id == id)?.Kind;
                                                       ShowAcceptances();
                                                   }));
            }
        }

        // ⚠ Said, not omitted. With settings of its own that already match, this game produces no
        // settings step at all — and an absence reads as an oversight rather than as a decision.
        // It is exactly the reassurance somebody who unticked the box is looking for before they
        // press a button called "Set it up".
        if (!steps.Any(s => s.Act is OneClickAct.ApplySettings)
            && !preference.UsesModDefaults(GameConfig(report)))
        {
            body.Children.Add(new TextBlock
            {
                Text = "This game keeps its own settings. Its configuration is not changed.",
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("TextMuted"),
            });
        }

        if (translation is not null && report.LocalTranslation is { } local)
        {
            foreach (var warning in ReplacementWarnings(report, local, translation))
                body.Children.Add(warning);
        }

        if (!await ConfirmAsync($"Set up {report.Game.Name}?", body, "Set up",
                                acceptances: new[] { unityBox, localBox })) return;

        // ⚠ Read BEFORE anything is written: applying the settings makes this game "configured",
        // and what we need to know afterwards is what it was beforehand.
        var configBefore = GameConfig(report);

        // ⚠ Laid over the preference so the plan is built from what was just confirmed — but on a
        // copy, and not written: an install that fails has validated nothing. The disk is written
        // where the outcome is known, below.
        preference = preference.Copy();
        ValidateInto(report, preference, save: false);

        // 🔴 **The steps just confirmed, followed as they run.** The same list the confirmation
        // showed, in the same words, each ticked off as the engine reaches the next — so somebody
        // who pressed one button for four acts can see which of the four the program is in, and,
        // if one fails, which.
        int StepOf(params OneClickAct[] acts) => steps.FindIndex(s => acts.Contains(s.Act));

        void OnStage(InstallStage stage) => Dispatcher.UIThread.Post(() => Work.Begin(stage switch
        {
            InstallStage.Loader => StepOf(OneClickAct.InstallLoader, OneClickAct.UpdateLoader),
            InstallStage.Plugin => StepOf(OneClickAct.InstallMod, OneClickAct.UpdateMod),
            InstallStage.RuntimeLibraries => StepOf(OneClickAct.AddRuntimeLibraries),
            InstallStage.Settings => StepOf(OneClickAct.ApplySettings),
            _ => -1,
        }));

        Working(OneClickCaption(steps, report.Game.Name), steps.Select(s => AsLine(s.Text)));

        var engine = new InstallEngine(_platform, _catalog);
        engine.Status += OnEngineStatus;
        engine.Stage += OnStage;

        try
        {
            // Same switch as the mod's own button, and for the same reason: on a game set up by
            // another account the loader and the plugin go in, its configuration does not.
            var plan = BuildPlan(report, preference, loader: true, plugin: true,
                                 settings: MaySetUp(report));

            if (plan is null)
            {
                Work.Finish(false, "Nothing was changed");
                await MessageAsync("Nothing was changed",
                    report.RecommendationReason ?? "No plan could be made for this game.");
                return;
            }

            // The sources picked in the confirmation, laid over the plan and remembered for this game —
            // what the card will show next time. Only once agreed to: Cancel leaves nothing behind.
            var runtime = report.RuntimeLibraries;
            if (pickedLibraries is not null && runtime.ClassLibrarySources.FirstOrDefault(c => c.Source.Id == pickedLibraries) is { Usable: true } library)
                plan = plan with { ClassLibrarySource = library.Source };
            if (pickedModules is not null && runtime.ModuleSources.FirstOrDefault(c => c.Source.Id == pickedModules) is { Usable: true } module)
                plan = plan with { ModuleSource = module.Source };

            // Agreed to by the confirmation above, whose pickers named Unity's server and its terms.
            plan = plan with { UnityDownloadAccepted = plan.DownloadsFromUnity };
            RecordNoticesRead(plan);

            // The sources this install uses — picked in the confirmation or on the card — now
            // become this game's preferences.
            SettleSourcePicks(plan);

            // ⚠ Task.Run, and not only because it is tidier: an archive already in the cache is
            // extracted and copied without a single await that yields, so the whole install ran on
            // this thread and the window froze for its length.
            var outcome = await Task.Run(() => engine.ApplyAsync(plan));

            // ⚠ Detached before anything else touches the veil: a Stage posted late would restart
            // a step after Finish has settled them.
            engine.Stage -= OnStage;

            if (!outcome.Success)
            {
                Work.Finish(false, "Nothing was changed");
                await MessageAsync("Nothing was changed", outcome.Message);
                return;
            }

            // The answers are settled, so they stop being pending — when this act weighed them. On a
            // game set up by another account it did not (MaySetUp), and they stay as they were.
            // Same rule as RunInstallAsync; see InstallPlan.SettingsWeighed.
            // ⚠ The plan block's answers are taken BEFORE validating, which moves them onto the
            // preference: read afterwards, "Translate while I play" was no longer pending, and it
            // was never written when the settings themselves had nothing to change. The choices are
            // still compared AFTER the settings went in, so a brick's answer wins over them.
            var planChoices = PendingChoices(report)
                .Where(c => c.Key is GameConfigWriter.AutoTranslateKey or GameConfigWriter.GameContextKey)
                .ToList();
            if (plan.SettingsWeighed) ValidatePending(report, _preferences.Read(report.Game.Path));
            RememberDefaultsWereWritten(report, plan, configBefore);

            // Same as RunInstallAsync: the picked loader is in place, and the installed one wins.
            if (plan.InstallLoader)
            {
                LoaderPicks.Settled(report.Game.Path);
                SettleAdoption(report);
            }

            var message = outcome.Message;
            var complete = true;

            // After the settings, so what the bricks were given here is not overwritten by them —
            // each written the way its own Apply writes it, then settled like it.
            if (steps.Any(s => s.Act is OneClickAct.ApplyChoices))
            {
                Work.Begin(StepOf(OneClickAct.ApplyChoices));

                var writer = new GameConfigWriter(_platform);
                // Once each: validating may not have run (another account's game), and then the
                // plan block's answers are still in `_pendingPlan` and in the list read now.
                var all = PendingChoices(report);
                all.AddRange(planChoices.Where(p => all.All(c => c.Key != p.Key)));

                foreach (var choice in all)
                {
                    var written = writer.ApplyOne(report.Game.Path, plan.Loader, choice.Key, choice.Value, choice.Label);

                    if (written.Written)
                    {
                        Settled(report, choice.Key, choice.Value);
                        continue;
                    }

                    complete = false;
                    message += Environment.NewLine + Environment.NewLine
                               + $"The {choice.Label} could not be written ({written.Failure}).";
                }
            }

            // After the settings and before the translation: the pictures and their settings are
            // merged into the file the translation step may then replace — so it goes first, and a
            // replacement taken afterwards is the person's own choice, backed up like any other.
            if (steps.Any(s => s.Act is OneClickAct.AddAssets)
                && _pendingAssets.TryGetValue(report.Game.Path, out var heldAssets))
            {
                Work.Begin(StepOf(OneClickAct.AddAssets));

                var accepted = heldAssets.Accepted;
                var sources = heldAssets.Paths.ToList();
                var added = await Task.Run(() => GameAssets.Apply(_platform, report.Game, plan.Loader, sources, accepted));

                if (added.Done)
                {
                    _pendingAssets.Remove(report.Game.Path);
                }
                else
                {
                    complete = false;
                    message += Environment.NewLine + Environment.NewLine
                               + $"The fonts and images could not be added ({added.Failure}).";
                }
            }

            if (translation is not null)
            {
                Work.Begin(StepOf(OneClickAct.TakeTranslation, OneClickAct.ReplaceTranslation,
                                  OneClickAct.UpdateTranslation));

                var (written, said) = await TakeTranslationAsync(report, plan.Loader, translation);
                message += Environment.NewLine + Environment.NewLine + said;
                complete = written;

                // 🔴 **The language follows the translation HERE too, and it did not.** Taking a
                // translation from the list aligned the game's `target_language`; setting a game up
                // with one did not — the same act, by the other door, leaving a game holding a
                // Swedish file and configured for French. The mod then writes every line it meets
                // and the file does not hold in French, so the game fills up in two languages.
                //
                // ⚠ After the download, never before: the configuration written by the install is
                // what this compares against, and the translation must have arrived for taking it
                // to mean anything — which is why a failed download aligns nothing.
                if (written) AlignGameLanguage(report, plan.Loader, translation);
            }

            // Everything the engine did is behind it now, including a last step it raised no
            // Stage for — settings already matching are not a step, but the running one is done.
            Work.Finish(complete, complete ? "Done" : "Partly done");
            await MessageAsync("Ready to play", message);
        }
        finally
        {
            engine.Status -= OnEngineStatus;
            engine.Stage -= OnStage;
            WorkEnded();
        }

        await ShowSelectedAsync();
    }

    /// <summary>
    /// What the veil says while the one-click runs, from the same reading as its button.
    ///
    /// ⚠ Follows <see cref="OneClickVerb"/> case for case: the button said "Update this Game", so
    /// the wait says "Updating", never a word the button did not promise.
    /// </summary>
    private static string OneClickCaption(IReadOnlyList<OneClickStep> steps, string game)
    {
        if (steps.Any(s => s.Act is OneClickAct.InstallLoader or OneClickAct.InstallMod))
            return $"Setting up {game}...";

        if (steps.Any(s => s.Act is OneClickAct.UpdateLoader or OneClickAct.UpdateMod))
            return $"Updating {game}...";

        if (steps.Any(s => s.Act is OneClickAct.UpdateTranslation))
            return $"Updating the translation of {game}...";

        if (steps.Any(s => s.Act is OneClickAct.TakeTranslation or OneClickAct.ReplaceTranslation))
            return $"Getting the translation for {game}...";

        return $"Applying settings to {game}...";
    }

    /// <summary>
    /// Records, once the settings have actually been written, that this game follows Mod defaults.
    ///
    /// 🔴 **Without this, a game set up from here stops following the defaults the instant it is
    /// set up.** <see cref="GamePreference.UsesModDefaults"/> answers "nobody decided" by asking
    /// the game — and a game we have just configured answers "I am configured", so both boxes on
    /// the Set-up tab fall back to unticked with the defaults still sitting in the file. The guard
    /// they implement protects a configuration made INSIDE the mod, against a first click that
    /// would overwrite it. It was never meant to protect the values this tool has just written.
    ///
    /// ⚠ Only where all three hold, and each one is a real case:
    /// the config was written at all (a loader-only install writes nothing and decides nothing);
    /// nobody has answered the question yet (an explicit "no" must survive an install);
    /// and it was the defaults that went in (a game keeping its own settings keeps its answer too).
    ///
    /// ⚠ The hotkey follows the same reasoning, and only when the game had none: the key now in
    /// that file comes from Mod defaults, so the honest answer to "replace this game's key" is yes
    /// — there was no key of its own to protect. Where a game did carry one, we left it alone and
    /// the answer stays no.
    /// </summary>
    /// <summary>
    /// Drops this game's remembered answers once they are in its config.json.
    ///
    /// 🔴 **The config.json IS the storage, and a second copy of it goes stale.** These answers
    /// exist for one reason: to be carried until there is a file to write them into. Kept after
    /// that, they became a rival source of truth — and the resolver reads them FIRST, so the stale
    /// one won. Change the language inside the mod and the card went on showing the language the
    /// Manager remembered, marked "set for this game", with Apply lit and offering to write it back
    /// over what the player had just chosen.
    ///
    /// ⚠ Nothing is lost by dropping them. With no answer of its own, the resolver falls through to
    /// what the game holds — which is where they were just written. What changes is that the game
    /// is asked every time instead of being remembered once, so a change made in the mod is picked
    /// up by construction rather than by somebody thinking to reconcile it.
    ///
    /// ⚠ Only once the file exists: a write that failed must not take the answers with it.
    ///
    /// ⚠ The rest of the preference stays. It holds what the mod knows nothing about — the box, the
    /// chosen translation, whether this loader is ours to manage. That is the line: anything the
    /// config.json carries belongs to the config.json.
    /// </summary>
    private void ForgetWrittenAnswers(GameReport report)
    {
        var preference = _preferences.Read(report.Game.Path);
        if (preference.Mod is null) return;
        if (!GameConfig(report).IsConfigured) return;

        preference.Mod = null;
        _preferences.Set(report.Game.Path, preference);

        // ⚠ The held draft goes with them. It is the same answers one step earlier in the journey,
        // and leaving it behind would have the one-click go on offering to write what is already
        // in the file — the stale rival source this method exists to remove, by another door.
        _pendingMod.Remove(report.Game.Path);
    }

    /// <summary>
    /// Moves a game whose in-game Setup has been answered to "Set it up here" — see
    /// <see cref="GamePreference.SettleAfterSetup"/>, where the rule and its reasons live.
    ///
    /// ⚠ Called wherever a game is read again — the list's pass over every game, a game that has
    /// just closed, the card — because any of them can be the first to see the latch closed: the
    /// Setup may have been answered while this program was not running at all.
    ///
    /// ⚠ Never over a way picked on the card and not applied: that is somebody's live choice, and
    /// a game that already asked its questions is exactly where "ask them again" gets picked.
    /// </summary>
    /// <returns>True when the game was moved, so a caller can redraw what showed the old way.</returns>
    private bool SettleSetupWay(GameInstall game)
    {
        // The cheap question first: this runs for every game on every pass over the list, and
        // only a game still asking for its Setup has anything to settle.
        var stored = _preferences.Read(game.Path);
        if (!stored.LetWizardAsk) return false;
        if (_pendingWay.ContainsKey(game.Path)) return false;

        var report = _inventory.BuildReport(game);
        if (InstalledDescriptor(report) is null) return false;

        if (!stored.SettleAfterSetup(GameConfig(report))) return false;

        _preferences.Set(game.Path, stored);

        // The held drafts of the same answers go too, for the reason ForgetWrittenAnswers gives:
        // left behind, they would offer to write back over what the Setup just answered.
        _pendingMod.Remove(game.Path);
        _pendingPlan.Remove(game.Path);
        return true;
    }

    /// <summary>
    /// Gives this game's key decisions back to the game when its key was changed inside it — see
    /// <see cref="GamePreference.SettleHotkey"/>, where the rule and its reasons live.
    ///
    /// ⚠ Called by the card before it reads the preference, which covers both moments a change
    /// shows up: the card being opened, and the card being redrawn when its game stops.
    /// </summary>
    /// <returns>True when the preference changed.</returns>
    private bool SettleHotkey(GameReport report)
    {
        var stored = _preferences.Read(report.Game.Path);
        if (stored.HotkeyAtLastWrite is null) return false;

        if (!stored.SettleHotkey(GameConfig(report).InGameHotkey, _settings.Current.SettingsHotkey))
            return false;

        // ⚠ Stored answers only. A key captured on the card and not applied yet is somebody's live
        // choice in this session, made after whatever happened in the game — it stays.
        _preferences.Set(report.Game.Path, stored);
        return true;
    }

    /// <summary>
    /// Records the key this game holds right after UGT Manager wrote its config.json — the fact
    /// <see cref="GamePreference.SettleHotkey"/> reads to tell a key changed in the game from one
    /// that Mod defaults moved.
    ///
    /// ⚠ Read back from the file rather than taken from the write: whether a write touches the key
    /// is decided in GameConfigWriter.Intended (universal keys only, kept unless asked), and the
    /// file is the one place that cannot disagree with it.
    /// </summary>
    private void RecordHotkeyWritten(string gamePath, LoaderDescriptor descriptor) =>
        SaveAnswer(gamePath, p => p.HotkeyAtLastWrite = GameConfigWriter.Read(gamePath, descriptor).InGameHotkey);

    private void RememberDefaultsWereWritten(GameReport report, InstallPlan plan,
                                             GameConfigSnapshot before)
    {
        // ⚠ First, not after the forgetting: an install that wrote no config has put none of this
        // game's answers in its file, and "they are in the config.json now" would be untrue.
        if (!plan.WritesSettings) return;

        // Both install paths come through here, so it is where the answers stop being remembered.
        ForgetWrittenAnswers(report);

        // ⚠ The plan's loader, not the report's: the report was read before this install, and on a
        // first one it has no loader to find the file with.
        RecordHotkeyWritten(report.Game.Path, plan.Loader);

        var preference = _preferences.Read(report.Game.Path);
        if (preference.ApplyModDefaults is not null) return;
        if (!preference.UsesModDefaults(before)) return;

        preference.ApplyModDefaults = true;
        if (before.InGameHotkey is null) preference.ReplaceHotkey = true;
        _preferences.Set(report.Game.Path, preference);
    }

    /// <summary>
    /// The settings step, line by line, folded away until somebody asks.
    ///
    /// ⚠ Folded on purpose. The confirmation sizes itself to its content, at a fixed 560 wide and
    /// not resizable, so a game diverging on a dozen settings would push the buttons off the
    /// bottom of the screen — a dialog nobody can answer. Reachable in one click, never in the way.
    ///
    /// Empty when there is nothing to list: on a game with no config.json yet, everything is being
    /// created rather than changed, and the step's own words already say so.
    /// </summary>
    private IEnumerable<Control> SettingsDetail(GameReport report, GamePreference preference)
    {
        var writing = Differences(report, preference).Where(d => d.Writes).ToList();
        if (writing.Count == 0) yield break;

        var lines = new StackPanel { Spacing = 2 };

        foreach (var difference in writing)
        {
            lines.Children.Add(new TextBlock
            {
                Text = $"{difference.Label}: {difference.InGame} → {difference.Ours}",
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("TextMuted"),
            });
        }

        yield return Remembering(new Expander
        {
            Header = new TextBlock
            {
                Text = "What changes",
                FontSize = 11,
                Foreground = Brush("TextMuted"),
            },
            Content = lines,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Avalonia.Thickness(14, 0, 0, 0),
        }, "what-changes");
    }

    /// <summary>
    /// What the person stands to lose by taking this translation, in their own terms.
    ///
    /// ⚠ Role-aware, because the same replacement means three different things. Somebody who only
    /// plays loses a file they can take again; somebody who leads this translation, or contributes
    /// a branch to it, loses work nobody else has a copy of. The mod says the same three things,
    /// from the same server answer.
    /// </summary>
    private IEnumerable<Control> ReplacementWarnings(GameReport report, LocalTranslation local,
                                                     OnlineTranslation taking)
    {
        // Already the one being taken, untouched: nothing is at stake beyond a re-download.
        if (TranslationInstaller.LooksRecoverableOnline(local, taking)) yield break;

        if (report.LinesAtStake is > 0 and var atStake)
        {
            yield return new TextBlock
            {
                Text = $"This game has {Composition.Amount(atStake, "unpublished line", "unpublished lines")}. "
                     + "They are backed up, but this game will stop using them.",
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("StatusWarning"),
            };

            // The way to keep both, named rather than left to be discovered. This tool does not
            // merge, and pretending otherwise here would be the moment it lost somebody's work.
            yield return new TextBlock
            {
                // UGT Mod holds the ancestor and the merge screens; this tool does not merge here.
                Text = "To keep your work and take this translation too, merge them in UGT Mod.",
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("TextMuted"),
                FontSize = 12,
            };
        }
        else if (local.EntryCount > 0)
        {
            yield return new TextBlock
            {
                Text = $"The {Composition.Amount(local.EntryCount, "line", "lines")} in this game will be replaced. "
                     + "The current file is backed up.",
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("TextSecondary"),
            };
        }

        // 🔴 **The language switch, said HERE and not asked afterwards.** Taking a translation in
        // another language IS deciding to play this game in that language — there is no sensible
        // way to want the file in one language and the lines the mod adds in another. So it is
        // stated among the consequences of this confirmation, where somebody who chose the wrong
        // row can still cancel, and it happens with the write.
        //
        // ⚠ It replaced a question asked after the file was already written, whose stated reason
        // was false: it claimed the mod would not use the installed file, and the mod reads the
        // file whatever the language setting says.
        if (LanguageSwitchOnTaking(report, taking) is { } switching)
        {
            yield return new TextBlock
            {
                Text = $"This game is set to {switching.From}, and this translation is in "
                     + $"{switching.To}. The game will be switched to {switching.To}. Mod defaults "
                     + "does not change.",
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("TextSecondary"),
                FontSize = 12,
            };
        }

        if (report.MyPosition is not { } position) yield break;

        yield return new TextBlock
        {
            Text = position.IsMain
                ? "You own the Main of this translation. Your published version is not changed, but "
                + "unpublished lines leave this game."
                : "You have a branch of this translation. It stays on UGT Website, but this game "
                + "stops using your version.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush("StatusWarning"),
            FontSize = 12,
        };
    }

    /// <summary>
    /// Fetches and installs one translation, and reports it in a sentence. Never throws into the
    /// caller: a mod that installed correctly must not be reported as a failure because the
    /// download that followed it did not arrive.
    /// </summary>
    private async Task<(bool Written, string Message)> TakeTranslationAsync(
        GameReport report, LoaderDescriptor loader, OnlineTranslation translation)
    {
        Status("Downloading the translation...");

        var api = new CatalogApiClient();
        // A take, unless this game already holds the lineage and is only refreshing its copy.
        bool refreshing = report.LocalTranslation?.Uuid is { } held && held == translation.Uuid;
        var json = await api.DownloadAsync(translation.Id, report.ModReadsFormat, _settings.Current.ApiToken, update: refreshing);

        if (json is null)
            return (false, $"The translation could not be downloaded ({api.LastError ?? "no reason given"}). Everything else is in place.");

        Status("Writing the translation...");

        var mention = People.MentionOf(translation.Author, _settings.Current.ApiUser);

        // Off the interface thread: the previous file is backed up and a large one rewritten, which
        // froze the window for as long as the disk took.
        var result = await Task.Run(() => new TranslationInstaller(_platform)
            .Install(report.Game, loader, json, translation.FileHash,
                     // Whose work is being put in place — it is what the backup row will read.
                     mention,

                     // ⚠ And WHICH translation it is. Without it a mod with nobody signed in has
                     // no id to ask about, so it can learn nothing about the file this just wrote.
                     translation.Id,

                     // The pair it is published under, so the file states what it IS.
                     (translation.SourceLanguage, translation.TargetLanguage)));

        if (!result.Written)
            return (false, $"The translation could not be written ({result.Failure}). Everything else is in place.");

        // Remembered so the card can say which one this game runs, and so a later one-click does
        // not silently pick a different translation than the one already in place.
        //
        // ⚠ Written HERE and nowhere else: this is the only moment the file is actually in the
        // game, which is what the field states. Choosing one is a separate, pending answer — see
        // _pendingTranslation.
        SaveAnswer(report.Game.Path, stored => stored.InstalledTranslationId = translation.Id);

        // 🔴 **Taking a translation from the site fixes the game when nothing did yet** (user,
        // 2026-10-05: "si un jeu est téléchargé, il a été publié"): it is filed under a game, and
        // choosing it for this one says that is the game. A game already confirmed here is never
        // replaced — a difference is asked about on the card (GameChoices.Adopt).
        var confirmed = GameConfigWriter.ReadGameChoice(report.Game.Path, loader);
        if (confirmed is null && GameChoices.Adopt(null, translation.LineageGame) is { } taken)
            new GameConfigWriter(_platform).WriteGameChoice(report.Game.Path, loader, taken);
        // The same game, with the names the site now gives it — display only, never a move.
        else if (GameChoices.WithNamesOf(confirmed, translation.LineageGame) is { } renamed)
            new GameConfigWriter(_platform).WriteGameChoice(report.Game.Path, loader, renamed);

        // The intention has been carried out, so it stops being pending. Cleared on success only:
        // a failed install leaves the choice standing, which is what somebody would expect.
        _pendingTranslation.Remove(report.Game.Path);

        // ⚠ Names the place somebody can act from, not a folder on disk. "It is in
        // .ugt/removed/translations-20260817.json" is an instruction to open a file manager;
        // "Backups" is a button they have already seen on this card.
        var message = "The translation is in place.";
        if (result.KeptPrevious)
            message += " The previous file is in Backups.";

        return (true, message);
    }

    /// <summary>
    /// Answers given on a game with nothing installed, waiting for the act that validates them.
    ///
    /// 🔴 **In memory, and nowhere else.** Before the mod is installed there is no Apply — the verb
    /// has no object — so these answers have to survive a card being redrawn, a tab being changed
    /// and a rescan, or they vanish under the person still filling the form in. What they must NOT
    /// survive is closing the program: nothing was validated, and finding half-typed answers
    /// waiting on the next launch is the tool deciding something nobody decided.
    ///
    /// ⚠ Not parked on the GamePreference either, even unsaved: Read hands back the live stored
    /// object, so any unrelated Set — picking a translation, ticking a box — would write them to
    /// disk as a side effect of something else entirely.
    ///
    /// Promoted by <see cref="ValidatePending"/>, called by the three acts that write them.
    /// </summary>
    private readonly Dictionary<string, GameModOverrides> _pendingMod =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The same, for the two answers the plan block holds.</summary>
    private readonly Dictionary<string, (bool Start, string? Context)> _pendingPlan =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The community translation named for a game and not yet applied, by game path.
    ///
    /// 🔴 **It was written to disk on the click, and that is the defect this replaces.** Choosing a
    /// card in the translations window saved the id into game-preferences.json immediately — no
    /// Apply, nothing on screen saying a choice was waiting, and it survived the program closing.
    /// So a translation looked at one evening went on being offered weeks later, over work done in
    /// the game since; and because the stored field also meant "the one installed here", a game
    /// whose local file had diverged was told to install the translation it already had.
    ///
    /// ⚠ Same rule as every other answer given before an act: held for the session, promoted by
    /// whatever carries it out — <see cref="TakeTranslationAsync"/>, which writes
    /// <see cref="GamePreference.InstalledTranslationId"/> only once the file is actually in place.
    /// A failed install therefore keeps the choice, which is what somebody would expect.
    /// </summary>
    private readonly Dictionary<string, int> _pendingTranslation =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The translation somebody named for this game and has not applied — never what is installed.
    ///
    /// ⚠ The two are different questions and used to share one field. What is IN the game is read
    /// from the game (`report.MatchingOnline`, the local file's lineage) or, once installed by us,
    /// from <see cref="GamePreference.InstalledTranslationId"/>.
    /// </summary>
    private int? ChosenTranslation(string gamePath) =>
        _pendingTranslation.TryGetValue(gamePath, out var id) ? id : null;

    /// <summary>
    /// What the bricks of Set up — language, source language and its strict switch, the key for this
    /// game, "Enable translations" — were given on a game that already has a configuration, and have
    /// not written yet. Null where a brick was not changed.
    /// </summary>
    private sealed class HeldChoices
    {
        public string? Language;      // a catalogue name
        public string? Source;        // a catalogue name, or "auto" for none
        public bool? Strict;
        public string? Hotkey;
        public bool? Shown;

        public bool IsEmpty => Language is null && Source is null && Strict is null && Hotkey is null && Shown is null;
    }

    /// <summary>
    /// The bricks' answers on a configured game, held for the session, by game path.
    ///
    /// 🔴 **The one-click used to ignore them** (user, 2026-09-26: "il faut corriger"). Each brick
    /// wrote with its own Apply and nothing else: the answer lived in its control, the bar never
    /// mentioned it, the one-click passed it by, and a redraw of the card lost it. Now each brick
    /// holds what it was given here, shows it again through a redraw, and either act carries it
    /// out — its own Apply, or the one-click, which lists it as one step naming each choice.
    ///
    /// ⚠ Never kept once written: the game's config.json is where these live, and a remembered
    /// copy would go stale (the mod changes the language, the key, the switch from inside the game).
    /// Before there is a configuration the bricks keep using `_pendingMod`, which the install reads.
    /// </summary>
    private readonly Dictionary<string, HeldChoices> _pendingChoices = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>This game's held choices, created on first use.</summary>
    private HeldChoices Held(string gamePath) =>
        _pendingChoices.TryGetValue(gamePath, out var held) ? held : _pendingChoices[gamePath] = new HeldChoices();

    /// <summary>Forgets an entry left with nothing in it, so "something is pending" stays true only when it is.</summary>
    private void Tidy(string gamePath)
    {
        if (_pendingChoices.TryGetValue(gamePath, out var held) && held.IsEmpty) _pendingChoices.Remove(gamePath);
    }

    /// <summary>
    /// One held choice that would change the game: its config.json key, the value, and how the
    /// one-click names it.
    /// </summary>
    private sealed record ChoiceWrite(string Key, object Value, string Label, string Said);

    /// <summary>
    /// The held choices that differ from what the game holds now — what the one-click writes, and
    /// names, in its step. Empty on a game with no configuration: the install lays those down.
    /// </summary>
    private List<ChoiceWrite> PendingChoices(GameReport report)
    {
        var writes = new List<ChoiceWrite>();
        var hasHeld = _pendingChoices.TryGetValue(report.Game.Path, out var held);
        var hasPlan = _pendingPlan.TryGetValue(report.Game.Path, out var plan);
        if (!hasHeld && !hasPlan) return writes;

        var snapshot = GameConfig(report);
        if (!snapshot.Exists) return writes;

        // 🔴 **The plan block's two answers are choices like the bricks' — and were left out.**
        // "Translate while I play" and "What is this game about" are AnsweredOnTheCard in the
        // writer, so the settings comparison never counts them (on purpose: they are not Mod
        // defaults). With nothing else counting them either, a configured game with only these
        // changed offered "Nothing to OneClick" while their own Apply lit up — the defect the
        // bricks were fixed for on 2026-09-26, left standing in the block beside them.
        // ⚠ The description is written when it is there and differs, never cleared: the writer
        // never clears it by omission either (a sentence typed inside the mod must survive).
        // ⚠ Listed after the bricks, in the order the card shows them.
        var planWrites = new List<ChoiceWrite>();
        if (hasPlan)
        {
            // ⚠ Against what the block SHOWED, the draft's own starting point (PlanDetail), not
            // against the file alone: the box shows Mod defaults' answer where the game has none,
            // and comparing with the file would have offered to switch translation on in a game
            // whose box nobody touched — typing a description was enough to trigger it.
            var stored = _preferences.Read(report.Game.Path);
            var shownStart = stored.StartTranslation ?? snapshot.AutoTranslate
                             ?? SettingsFor(report, stored).EnableAi;
            var shownContext = stored.GameContext ?? InGameContext(report, InstalledDescriptor(report));

            if (plan.Start != shownStart)
                planWrites.Add(new(GameConfigWriter.AutoTranslateKey, plan.Start, "translate while playing",
                                   plan.Start ? "translate while playing on" : "translate while playing off"));

            if (plan.Context is { } context && !string.Equals(context, shownContext, StringComparison.Ordinal))
                planWrites.Add(new(GameConfigWriter.GameContextKey, context, "game description", "game description"));
        }

        if (!hasHeld || held is null) return planWrites;

        var values = snapshot.Values;

        if (held.Language is { } language
            && !string.Equals(Languages.Canonical(language), Languages.Canonical(values.TargetLanguage), StringComparison.OrdinalIgnoreCase))
            writes.Add(new(GameConfigWriter.TargetLanguageKey, language, "language", $"language {language}"));

        var source = held.Source ?? values.SourceLanguage ?? "auto";
        var sourceNamed = !string.Equals(source, "auto", StringComparison.OrdinalIgnoreCase);

        if (held.Source is { } heldSource
            && !string.Equals(Languages.Canonical(heldSource) ?? heldSource, Languages.Canonical(values.SourceLanguage) ?? "auto",
                              StringComparison.OrdinalIgnoreCase))
            writes.Add(new(GameConfigWriter.SourceLanguageKey, heldSource, "source language",
                           sourceNamed ? $"source language {heldSource}" : "no source language"));

        // ⚠ Strict only counts while a source is named — the brick's own rule (SourceDecision).
        if (held.Strict is { } strict && sourceNamed && strict != (values.StrictSourceLanguage ?? false))
            writes.Add(new(GameConfigWriter.StrictSourceKey, strict, "strict source language",
                           strict ? "strict source language on" : "strict source language off"));

        if (held.Hotkey is { } key && !string.Equals(key, snapshot.InGameHotkey, StringComparison.Ordinal))
            writes.Add(new(GameConfigWriter.HotkeyKey, key, "in-game hotkey", $"key {key}"));

        if (held.Shown is { } shown && shown != snapshot.ShowsTranslation)
            writes.Add(new(GameConfigWriter.TranslationsShownKey, shown, "translations",
                           shown ? "translations on" : "translations off"));

        writes.AddRange(planWrites);
        return writes;
    }

    /// <summary>
    /// After a held choice reached the game: forgets it, and does what that brick's own Apply does
    /// with a written answer — the key is remembered for later installs, the languages are cleared
    /// from the preference (the config.json is their storage).
    /// </summary>
    /// <param name="value">The value written — the key is remembered as written, whoever wrote it.</param>
    private void Settled(GameReport report, string key, object? value = null)
    {
        var path = report.Game.Path;
        _pendingChoices.TryGetValue(path, out var held);

        switch (key)
        {
            case GameConfigWriter.TargetLanguageKey:
                if (held is not null) held.Language = null;
                SaveAnswer(path, p => { if (p.Mod is not null) p.Mod.TargetLanguage = null; });
                break;

            case GameConfigWriter.SourceLanguageKey:
            case GameConfigWriter.StrictSourceKey:
                if (held is not null)
                {
                    if (key == GameConfigWriter.SourceLanguageKey) held.Source = null;
                    else held.Strict = null;
                }

                SaveAnswer(path, p =>
                {
                    if (p.Mod is null) return;
                    p.Mod.SourceLanguage = null;
                    p.Mod.StrictSourceLanguage = null;
                });
                break;

            case GameConfigWriter.HotkeyKey:
                if (held is not null) held.Hotkey = null;
                if (value is string written)
                {
                    SaveAnswer(path, p =>
                    {
                        p.Mod ??= new GameModOverrides();
                        p.Mod.SettingsHotkey = written;

                        // What the game holds now — see GamePreference.SettleHotkey.
                        p.HotkeyAtLastWrite = written;
                    });
                }
                break;

            case GameConfigWriter.TranslationsShownKey:
                if (held is not null) held.Shown = null;
                break;

            // The plan block's answers: stored as its own Apply stores them, both at once — they are
            // one block and one decision, and the preference is what the next install reads.
            case GameConfigWriter.AutoTranslateKey:
            case GameConfigWriter.GameContextKey:
                if (_pendingPlan.Remove(path, out var plan))
                {
                    SaveAnswer(path, p =>
                    {
                        p.StartTranslation = plan.Start;
                        p.GameContext = plan.Context;
                    });
                }
                break;
        }

        Tidy(path);
    }

    /// <summary>
    /// The way chosen for a game — Mod defaults, the mod's Setup, or its own settings — before
    /// anything has acted on it.
    ///
    /// 🔴 **Clicking a radio decided nothing yet, and it was written to disk on the click.** So a
    /// choice tried out on a Tuesday was still in force on a Wednesday, on a game nobody had
    /// installed, deciding what the one-click would configure it with — and the only sign of it was
    /// a radio somebody had to think to look at. What made it dangerous is that the answer had
    /// since become wrong: Mod defaults was filled in between the two, and the game still said
    /// "Set it up in the game".
    ///
    /// ⚠ Same rule as every other answer given before an act: held for the session, promoted by
    /// whatever validates it. See <see cref="ValidateInto"/>.
    /// </summary>
    private readonly Dictionary<string, (bool? Defaults, bool Wizard)> _pendingWay =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Writes ONE answer to disk, on the stored preference rather than on a copy.
    ///
    /// 🔴 **The card reasons on a copy carrying unvalidated choices** — see PreferenceWithPending —
    /// so a handler inside it that saved its own object would file those choices away as a side
    /// effect of confirming something else entirely. Applying a hotkey is not a decision about
    /// where this game's settings come from.
    /// </summary>
    private void SaveAnswer(string gamePath, Action<GamePreference> change)
    {
        var stored = _preferences.Read(gamePath);
        change(stored);
        _preferences.Set(gamePath, stored);
    }

    /// <summary>
    /// A copy of what this game answers, with anything still pending laid over it.
    ///
    /// ⚠ A COPY, always. GamePreferences.Read hands back the stored object, so overlaying onto it
    /// would put unvalidated answers into the next unrelated Set — which is the whole thing being
    /// avoided here.
    /// </summary>
    private GamePreference PreferenceWithPending(string gamePath)
    {
        var preference = DecidedPreference(gamePath);

        if (_pendingWay.TryGetValue(gamePath, out var way))
        {
            preference.ApplyModDefaults = way.Defaults;
            preference.LetWizardAsk = way.Wizard;
        }

        if (_pendingMod.TryGetValue(gamePath, out var mod))
            preference.Mod = mod.IsEmpty ? null : mod.Copy();

        if (_pendingPlan.TryGetValue(gamePath, out var plan))
        {
            preference.StartTranslation = plan.Start;
            preference.GameContext = plan.Context;
        }

        return preference;
    }

    /// <summary>
    /// A copy of what this game answers as DECIDED — nothing held laid over it. What a held answer
    /// is measured against: held only while it differs from this.
    /// </summary>
    private GamePreference DecidedPreference(string gamePath)
    {
        var preference = _preferences.Read(gamePath).Copy();

        // 🔴 **A way stored by a session that never acted does not survive it.** Holding the choice
        // in memory stops NEW ones being written; it does nothing about the ones already on disk,
        // and those are the dangerous kind — a way tried out weeks ago, still deciding what an
        // install will do, on an answer that may since have become wrong.
        //
        // ⚠ "Never acted" is read from the game, not from the file: no configuration and no
        // answers of its own means nothing was ever written here by anybody, so nothing validated
        // the choice. A game that HAS been set up keeps what it says, because there the choice was
        // carried out.
        // ⚠ The receipt is the proof: it is written by an install and by nothing else. A game
        // configured from inside the mod without one still lands on Custom, because a null answer
        // on a configured game reads that way already — so nothing is lost by not asking twice.
        if (ReceiptStore.Read(gamePath) is null && preference.Mod is null)
        {
            preference.ApplyModDefaults = null;
            preference.LetWizardAsk = false;
        }

        return preference;
    }

    /// <summary>
    /// Moves whatever is pending for this game onto the preference and saves it, because the act
    /// about to run IS the validation.
    ///
    /// ⚠ Called BEFORE the plan is built, never after: the plan reads the preference, so promoting
    /// afterwards would install with the old values and store the new ones — the same fault this
    /// whole area was carrying, one step further along.
    /// </summary>
    private void ValidatePending(GameReport report, GamePreference preference) =>
        ValidateInto(report, preference, save: true);

    /// <summary>
    /// The preference as it stands RIGHT NOW: what is stored, plus every answer given on this card
    /// and not yet applied.
    ///
    /// 🔴 **Describing the one-click and running it must read the same thing, and they did not.**
    /// The bar and its list of steps read the STORED preference while RunOneClickAsync read the
    /// pending answers too. Somebody who changed this game's own settings therefore saw a bar that
    /// had not noticed, and had to scroll to find the block's own Apply — the one control that had
    /// registered the change.
    ///
    /// ⚠ A copy, and never saved. What is pending has been ANSWERED, not validated: storing it here
    /// would keep answers somebody typed and walked away from. It is promoted for real by
    /// <see cref="ValidatePending"/>, once, when the act is actually run.
    /// </summary>
    private GamePreference EffectivePreference(GameReport report)
    {
        var preference = _preferences.Read(report.Game.Path).Copy();
        ValidateInto(report, preference, save: false);
        return preference;
    }

    /// <param name="save">
    /// False to merely SHOW what is pending — a confirmation has to name it, and somebody who then
    /// presses Cancel must not find it stored. The caller passes a copy in that case, so the
    /// pending stays pending and the real preference is untouched.
    /// </param>
    private void ValidateInto(GameReport report, GamePreference preference, bool save)
    {
        var path = report.Game.Path;
        var moved = false;

        if (_pendingMod.TryGetValue(path, out var mod))
        {
            preference.Mod = mod.IsEmpty ? null : mod.Copy();
            if (save) _pendingMod.Remove(path);
            moved = true;
        }

        if (_pendingPlan.TryGetValue(path, out var plan))
        {
            preference.StartTranslation = plan.Start;
            preference.GameContext = plan.Context;
            if (save) _pendingPlan.Remove(path);
            moved = true;
        }

        if (_pendingWay.TryGetValue(path, out var way))
        {
            preference.ApplyModDefaults = way.Defaults;
            preference.LetWizardAsk = way.Wizard;
            if (save) _pendingWay.Remove(path);
            moved = true;
        }

        if (moved && save) _preferences.Set(path, preference);
    }

    /// <summary>
    /// The plan for one game, with the two halves asked for separately.
    ///
    /// ⚠ Settings are passed only when this game asked for them AND a human has been through the
    /// defaults screen. Before that we know nothing about their language, and writing our own
    /// into their game would be deciding for them — the mod's first-run wizard asks instead,
    /// which is correct.
    /// </summary>
    /// <param name="settings">
    /// False for the acts that are not about the mod's configuration at all — putting a loader in
    /// place, first of all.
    ///
    /// ⚠ It was not a parameter, and that cost a real install: pressing "install the loader" wrote
    /// the language and the backend into a config.json, in a plugin folder the plugin had not been
    /// installed into. The orphan folder was then counted as somebody else's mod, and the loader we
    /// had just installed could no longer be removed — "other mods use it". A button writes what it
    /// names, and nothing else.
    /// </param>
    private InstallPlan? BuildPlan(GameReport report, GamePreference preference, bool loader, bool plugin,
                                   bool settings = true, bool force = false)
    {
        // 🔴 **The box, on a game that HAS a configuration — and nothing at all on a game that has
        // none.** An install and the one-click apply the PREFERENCE and invent nothing; ticked, this
        // game is set up from Mod defaults; unticked, its own configuration is left exactly as it is.
        //
        // ⚠ What that line got wrong is the third case. The box's own rule is "a game that is
        // already configured keeps its own configuration" — it exists to protect a FILE. On a first
        // install there is no file, so unticking protected nothing and merely meant "write nothing":
        // the game came up with no config.json at all, the mod fell back to the system language, and
        // the answers typed into this game's own settings were never laid down by anybody. The
        // comment on ApplyOwnSettingsAsync promised the next install would lay them down; the next
        // install skipped settings entirely, and the two comments had been contradicting each other
        // in two files.
        //
        // ⚠ And writing then contradicts nothing: the resolver reads own answers, THEN what the game
        // holds, THEN the defaults — so the form already shows a complete set of values on an
        // unconfigured game, and writing less than the screen shows is the lie, not the reverse.
        // ⚠ Still needed below to choose WHICH values go in; whether they go in at all is
        // WouldWriteSettings' answer.
        var usesDefaults = preference.UsesModDefaults(GameConfig(report));

        // 🔴 **One rule, asked once.** Answers of its own are written even with Mod defaults
        // untouched — the Reviewed guard is about not deciding FOR somebody, and a game they
        // answered themselves is not that. That reasoning now lives in WouldWriteSettings, which
        // the step list asks too: they were two copies and they drifted, so the act wrote a game's
        // own answers while the promise never mentioned them.
        //
        // ⚠ The wizard stays open in that case, decided in the plan: the unanswered fields are
        // still guesses, and the wizard is the only thing that will ever correct them.
        // ⚠ **Both halves, because the step list asks both.** WouldWriteSettings answers "may we
        // write here"; SettingsWouldChangeAnything answers "is there anything to write". The list
        // required the pair and the plan only the first, so a game whose configuration already
        // matched had it rewritten while the confirmation dialog said nothing about settings.
        // Harmless in content — identical values — and exactly the drift that let InstallPlugin
        // rewrite a current mod. It returns true on a game with no loader and no config, so a
        // first install still writes everything.
        var writeSettings = settings && WouldWriteSettings(report, preference)
                            && SettingsWouldChangeAnything(report, preference);

        // ⚠ Per game, because that is where the risk is taken: putting a pre-release plugin in one
        // game to test a fix is a different decision from putting it in all of them. Read from the
        // game's own configuration whether or not the settings are being written — which build gets
        // installed is not the same question as which values get written.
        var resolved = SettingsFor(report, preference);

        var plan = new InstallEngine(_platform, _catalog)
        {
            // The stream this window announces in the picker, so the plan installs what was shown.
            BepInEx6Channel = _settings.Current.BepInEx6Channel,
        }.Plan(
            report,
            resolved.Channel == "beta" ? ReleaseChannel.Beta : ReleaseChannel.Stable,
            // 🔴 No override: the loader picked on the card is already the report's
            // RecommendedLoader (LoaderPicks), the one the one-click's steps name. A second channel
            // for the same answer is how the steps said BepInEx while this installed MelonLoader.
            null,
            // 🔴 **Which set of values, and it is not always the defaults.** `Intended` reads
            // `settings.TranslationBackend`, `settings.AiModel` and the rest straight off whatever
            // it is handed — only the hotkey, the context and "start translating" ever consult the
            // per-game answers. So handing it Mod defaults on a game that answered for itself wrote
            // Mod defaults, silently, no matter what the form showed.
            //
            // Ticked, the defaults ARE the answer and the resolver must not be used: it would fall
            // back to what the game already holds, and ticking the box means overwriting that.
            // Unticked — reachable here only on a game with no configuration at all — the resolver
            // gives own answers over defaults, which is exactly what the form displays.
            writeSettings ? (usesDefaults ? _settings.Current : resolved) : null,
            writeSettings ? preference : null);

        if (plan is null) return null;

        // InstallLoader is decided by Plan from what is on disk; forcing it true is how a loader
        // of ours gets replaced by a newer one, and it is only ever asked for where the card has
        // already established that the loader is ours to replace.
        return plan with
        {
            // ⚠ force exists for one case: a reinstall asked for by name. Plan() only turns this
            // on when there is no loader, and the standing test adds the one that is behind — so
            // without it, a "reinstall" button would confirm, run, report success and replace
            // nothing. The one-click must NOT force: it passes loader: true meaning "put one there
            // if needed", and forcing would replace a perfectly current loader on every click.
            InstallLoader = loader && (force
                                       || plan.InstallLoader
                                       // ⚠ Offered, not merely available: a newer loader we did
                                       // not install is reported and never written.
                                       || report.LoaderUpdateOffered),
            // ⚠ Conditioned exactly as InstallLoader above, and for the same reason: `plugin: true`
            // means "put one there if needed", not "write one whatever is there". Without this the
            // one-click rewrote a current mod on every click while its own confirmation dialog —
            // built from PluginWriteOffered — said nothing about the mod at all.
            InstallPlugin = plugin && (force || report.PluginWriteOffered),

            // Mod defaults written onto this game replace its interface file too, as the
            // differences the one-click confirms say; its own settings only fill.
            ModUi = writeSettings && usesDefaults ? ModUiWrite.Replace : ModUiWrite.Fill,

            // Weighed: asked, and answered by WouldWriteSettings/SettingsWouldChangeAnything —
            // whichever way. See InstallPlan.SettingsWeighed.
            SettingsWeighed = settings,

            // Which BUILD of that loader: the one held for this game and THIS loader (LoaderPicks),
            // and otherwise the one Plan() resolved for the chosen channel — the very order
            // LoaderNamed follows, so the card and the steps name the build this installs.
            //
            // ⚠ The `?? plan.Build` is the whole point. Without it, nothing held — the state every
            // ordinary install is in — erased the resolved build and fell back to the catalogue's
            // pinned archive. The card announced one version and the installer wrote another.
            //
            // Still null when nothing was resolved at all (offline, publisher silent), and the
            // engine then uses the pinned archives — which is also what the card announces then,
            // so the two still agree.
            Build = LoaderPicks.BuildFor(report.Game.Path, plan.Loader.Id) ?? plan.Build,
        };
    }

    /// <summary>
    /// The mod sitting where the loader does not look first — and what settles it.
    ///
    /// ⚠ TWO faults share that description, and the right answer is opposite. Telling them apart
    /// is the whole of this method:
    ///
    ///   · a copy in the documented place TOO — a DUPLICATE. Both loaders read the shared folder
    ///     before its subfolders, so the OLDER assembly runs: updates land correctly and change
    ///     nothing anybody can see. Removing the stray settles it.
    ///
    ///   · nothing in the documented place — a MISPLACED install, where there is nothing to
    ///     remove. Deleting the only assembly in the game would uninstall the mod while claiming
    ///     to repair it. This offered exactly that until the two cases were separated.
    ///
    /// ⚠ And repairing is not just moving a DLL. Under BepInEx the mod keeps its files beside its
    /// own assembly (userdata_dir == plugin_dir), so a copy that ran from plugins/ wrote the
    /// translation there. The move takes them along, or the mod restarts on an empty folder with
    /// the work still on disk, two levels up, invisible.
    /// </summary>
    private IEnumerable<Control> DuplicatePluginNotice(GameReport report)
    {
        var descriptor = InstalledDescriptor(report);
        if (descriptor is null) yield break;

        var strays = report.StrayPluginDirectories;
        if (strays.Count == 0) yield break;

        var home = Path.Combine(report.Game.Path,
            descriptor.PluginDir.Replace('/', Path.DirectorySeparatorChar));

        // Read from the report, which the CLI reads too — the disk is consulted once, in the
        // inventory, and every screen tells the same story about it.
        var duplicate = report.PluginInPlace;

        var body = new StackPanel { Spacing = 4 };

        body.Children.Add(new TextBlock
        {
            Text = duplicate
                ? strays.Count == 1
                    ? $"UGT Mod is installed twice: in {descriptor.PluginDir}/ and in {strays[0]}/."
                    : $"UGT Mod is installed more than once: in {descriptor.PluginDir}/ and in "
                      + $"{string.Join(", ", strays)}."
                : $"UGT Mod is installed in {strays[0]}/ instead of {descriptor.PluginDir}/.",
            FontSize = 12,
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush("StatusWarning"),
        });

        body.Children.Add(new TextBlock
        {
            // ⚠ Says which copy is MANAGED, never which one runs. That second claim was written
            // here as fact, deduced from scan order and measured nowhere: loaders arbitrate two
            // assemblies carrying the same plugin id by their own rules, which differ between
            // loaders and between versions of one.
            Text = duplicate
                ? $"UGT Manager only updates the one in {descriptor.PluginDir}/. The mod loader "
                  + "decides which copy runs, so an update may seem to change nothing."
                : $"UGT Manager did not put it there. Outside {descriptor.PluginDir}/ it may load "
                  + $"late or not at all, and updates and removals look in {descriptor.PluginDir}/.",
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush("TextMuted"),
        });

        var fix = new Button
        {
            Content = duplicate
                ? strays.Count == 1 ? "Remove the other copy" : "Remove the other copies"
                : "Move to the right folder",
            FontSize = 12,
            Classes = { "primary" },
            HorizontalAlignment = HorizontalAlignment.Left,
            IsEnabled = !_running.IsRunning(report.Game),
            Margin = new Avalonia.Thickness(0, 4, 0, 0),
        };

        fix.Click += async (_, _) =>
        {
            if (duplicate) await RemoveStrayCopiesAsync(report, descriptor, strays);
            else await RepairMisplacedInstallAsync(report, descriptor, strays[0], home);
        };

        body.Children.Add(fix);
        yield return Callout(body, Tone.Warning);
    }

    /// <summary>
    /// Deletes the copies that are not where they belong, the good one staying put.
    ///
    /// ⚠ Asks first. It deletes a file inside somebody's game, and it did it on a single click —
    /// the one act on this card with no way back sat behind less ceremony than picking a language.
    /// </summary>
    private async Task RemoveStrayCopiesAsync(GameReport report, LoaderDescriptor descriptor,
                                              IReadOnlyList<string> strays)
    {
        var listed = string.Join(Environment.NewLine,
            strays.Select(s => $"- {s}/{LocalTranslationProbe.PluginAssemblyName}"));

        var confirmed = await ConfirmAsync(
            strays.Count == 1 ? "Remove the other copy?" : "Remove the other copies?",
            "This deletes:" + Environment.NewLine + listed + Environment.NewLine + Environment.NewLine
            + $"UGT Mod stays installed in {descriptor.PluginDir}/, and this game will run that "
            + "version. Nothing else in those folders is changed.",
            "Remove");

        if (!confirmed) return;

        // Our assembly by name, nothing else in those folders — the same rule the installer
        // follows. A folder that empties goes with it; anything else there is somebody's.
        var removed = new List<string>();
        var failed = new List<string>();

        foreach (var stray in strays)
        {
            var directory = Path.Combine(report.Game.Path,
                stray.Replace('/', Path.DirectorySeparatorChar));

            var copy = Path.Combine(directory, LocalTranslationProbe.PluginAssemblyName);

            try
            {
                if (File.Exists(copy)) File.Delete(copy);
                FileOperations.TryRemoveEmptyDirectory(directory);
                removed.Add(stray);
            }
            catch (Exception ex)
            {
                failed.Add($"{stray} ({ex.Message})");
            }
        }

        await MessageAsync(failed.Count == 0 ? "Removed" : "Partly removed",
            failed.Count == 0
                ? $"The extra copy in {string.Join(", ", removed)} was removed. This game now runs "
                  + $"the version in {descriptor.PluginDir}/."
                : "Some copies could not be removed:" + Environment.NewLine
                  + string.Join(Environment.NewLine, failed.Select(f => "- " + f)));

        await ShowSelectedAsync();
    }

    /// <summary>
    /// Reinstalls the mod where the loader reads it, taking the files it wrote along.
    ///
    /// ⚠ Files FIRST, install second, and the order is the point: landing them before the
    /// installer runs means it meets a folder that already holds this person's settings and
    /// translation, so it behaves exactly as it does on any update — keeping what it must keep.
    /// Moving them afterwards would overwrite what it had just written.
    /// </summary>
    private async Task RepairMisplacedInstallAsync(GameReport report, LoaderDescriptor descriptor,
                                                   string stray, string home)
    {
        var from = Path.Combine(report.Game.Path, stray.Replace('/', Path.DirectorySeparatorChar));

        // Only under BepInEx does anything travel: MelonLoader keeps its data in UserData/, which
        // the assembly's location never affected.
        var carry = string.Equals(descriptor.UserDataDir, descriptor.PluginDir, StringComparison.OrdinalIgnoreCase)
            ? UserDataInventory.RecognisedDataIn(from)
            : Array.Empty<string>();

        var body = $"UGT Mod moves from {stray}/ to {descriptor.PluginDir}/, where the mod loader reads it.";

        if (carry.Count > 0)
        {
            // Under BepInEx the mod keeps its files beside its own assembly.
            body += Environment.NewLine + Environment.NewLine
                  + "Its files move with it:"
                  + Environment.NewLine
                  + string.Join(Environment.NewLine, carry.Select(c => "- " + c))
                  + Environment.NewLine + Environment.NewLine
                  + "Otherwise UGT Mod would start with an empty folder.";
        }

        if (!await ConfirmAsync("Move UGT Mod to the right folder?", body, "Move")) return;

        Directory.CreateDirectory(home);

        var stuck = new List<string>();

        foreach (var name in carry)
        {
            var source = Path.Combine(from, name);
            var target = Path.Combine(home, name);

            try
            {
                // Never over something already there: that file is the mod's current state, and
                // this one is from an installation that was not being read.
                if (File.Exists(target) || Directory.Exists(target))
                {
                    stuck.Add($"{name} (already present)");
                    continue;
                }

                if (Directory.Exists(source)) Directory.Move(source, target);
                else File.Move(source, target);
            }
            catch (Exception ex)
            {
                stuck.Add($"{name} ({ex.Message})");
            }
        }

        if (stuck.Count > 0)
        {
            await MessageAsync("Some files stayed behind",
                "These stayed in " + stray + "/, where UGT Mod does not read them:"
                + Environment.NewLine
                + string.Join(Environment.NewLine, stuck.Select(f => "- " + f))
                + Environment.NewLine + Environment.NewLine
                + "Move them by hand if you need them. Nothing was deleted.");
        }

        // The installer writes the documented folder and clears the stray copy on its way.
        await RunModInstallAsync(report);
    }

    /// <summary>
    /// Our own data files sitting one level above where the mod reads them — reported, never
    /// touched.
    ///
    /// ⚠ BepInEx only, and it follows from where the mod keeps things. Its documented home is
    /// plugins/UnityGameTranslator/, so a config, a translation or a font dropped straight into
    /// plugins/ is invisible to the mod: it will read none of them and quietly start from
    /// defaults, which somebody experiences as "my translation disappeared".
    ///
    /// ⚠ We do NOT move or delete them, and that is deliberate rather than lazy. A translation
    /// there may be work nobody else has, the mod's own file may already exist in the right place,
    /// and merging two is a decision with a loser. So the folder is opened and the choice is left
    /// to the person who made those files.
    /// </summary>
    private IEnumerable<Control> DataBesideThePlugin(GameReport report)
    {
        var descriptor = InstalledDescriptor(report);
        if (descriptor is null) yield break;

        var pluginDir = Path.Combine(report.Game.Path,
            descriptor.PluginDir.Replace('/', Path.DirectorySeparatorChar));

        // Only where our folder IS the documented location — under MelonLoader the parent is the
        // game's root and everything in it belongs to the game.
        if (!string.Equals(Path.GetFileName(pluginDir), LocalTranslationProbe.PluginFolderName,
                           StringComparison.OrdinalIgnoreCase))
        {
            yield break;
        }

        if (Path.GetDirectoryName(pluginDir) is not { } parent || !Directory.Exists(parent)) yield break;

        var strays = new List<string>();

        foreach (var name in new[] { LocalTranslationProbe.ConfigFileName, "translations.json" })
        {
            if (File.Exists(Path.Combine(parent, name))) strays.Add(name);
        }

        foreach (var folder in new[] { "fonts", "images" })
        {
            if (Directory.Exists(Path.Combine(parent, folder))) strays.Add(folder + "/");
        }

        if (strays.Count == 0) yield break;

        var body = new StackPanel { Spacing = 4 };

        body.Children.Add(new TextBlock
        {
            Text = $"{string.Join(", ", strays)}: in the folder above {descriptor.PluginDir}/, where "
                 + "UGT Mod does not read them.",
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush("StatusWarning"),
        });

        body.Children.Add(new TextBlock
        {
            Text = "UGT Manager does not move or delete them: they may hold work that exists nowhere "
                 + $"else. Compare them with the files in {descriptor.PluginDir}/ and keep the ones "
                 + "you want.",
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush("TextMuted"),
        });

        var open = Glyphs.Button(Glyphs.Folder(), "Open folder");
        open.FontSize = 12;
        open.HorizontalAlignment = HorizontalAlignment.Left;
        open.Click += (_, _) => Shell.OpenFolder(parent);
        body.Children.Add(open);

        yield return Callout(body, Tone.Warning);
    }

    /// <summary>
    /// What somebody may safely delete themselves under a loader that is not ours, and what they
    /// must not.
    ///
    /// ⚠ Only ever names paths WE own. Listing the loader's own files would be this tool giving
    /// removal instructions for someone else's software, from a catalogue entry that describes how
    /// to detect it rather than how to take it apart — and being wrong there costs somebody every
    /// other mod they had.
    /// </summary>
    private string ForeignLoaderAdvice(GameReport report, DetectedLoader theirs)
    {
        var descriptor = _catalog.Loaders.FirstOrDefault(l => l.Id == theirs.Id);

        var lines = new List<string>
        {
            $"{theirs.Display} was not installed by UGT Manager, so UGT Manager does not change or "
            + "remove it.",
        };

        // The count is already measured for the uninstaller's refusal; saying it here turns that
        // refusal into something checkable rather than something to take on trust.
        if (theirs.ForeignPluginCount > 0)
        {
            lines.Add($"{Composition.Amount(theirs.ForeignPluginCount, "other mod", "other mods")} "
                    + $"{(theirs.ForeignPluginCount == 1 ? "is" : "are")} installed next to UGT Mod in "
                    + $"{theirs.PluginDir}/. Removing the loader removes those too.");
        }

        // ⚠ This note answers ONE question: how to let this Manager look after the loader. It used
        // to name "the UnityGameTranslator folder" as safe to delete by hand, which was wrong three
        // times over — it holds translations that may exist nowhere else, under MelonLoader the mod
        // is a DLL in Mods/ rather than a folder at all, and under BepInEx the named directory is
        // the one holding everything. Removing OUR files is what the Uninstall button is for, and
        // it asks about your data first.
        lines.Add($"To let UGT Manager manage the loader, remove {theirs.Display} by hand (see its "
                + "documentation), then install it again from this page.");

        lines.Add("⚠ Do not delete UGT Mod's folder or files for this: they hold your settings and "
                + "translation, which may exist nowhere else. Use \"Uninstall...\" instead: it asks "
                + "whether to keep them and backs them up first.");

        return string.Join(Environment.NewLine + Environment.NewLine, lines);
    }

    /// <summary>
    /// Puts the loader in place — or brings it up to date — and touches nothing else.
    ///
    /// ⚠ No plugin and NO settings. A loader is the thing that lets mods load; the mod's own
    /// configuration is not its business, and writing it here created a plugin folder with no
    /// plugin in it, which the uninstaller then read as another mod's.
    /// </summary>
    private async Task RunLoaderInstallAsync(GameReport report)
    {
        var preference = _preferences.Read(report.Game.Path);

        // The confirmation names the build, and the plan installs that same one.
        if (report.RecommendedLoader is { } loader) await ResolveLoaderBuildAsync(loader, report.Game.Path);

        // force: this button was pressed by name. Without it a reinstall would do nothing.
        var plan = BuildPlan(report, preference,
            loader: true, plugin: false, settings: false, force: true);

        await RunInstallAsync(report, new InstallEngine(_platform, _catalog), plan);
    }

    /// <summary>Installs or replaces the plugin, and leaves the loader alone.</summary>
    private async Task RunModInstallAsync(GameReport report)
    {
        // 🔴 **The plan sees the pending answers; the disk only sees them if it worked.** They were
        // promoted before the plan, on the reasoning that the plan reads the preference — true, and
        // it made a FAILED install keep them anyway. An install that put nothing in a game has
        // validated nothing, and coming back to find the answers filed away is the same fault this
        // whole mechanism exists to prevent, one step further along.
        //
        // ⚠ On a copy, so nothing unrelated can persist them: Read hands back the stored object.
        var preference = _preferences.Read(report.Game.Path).Copy();
        ValidateInto(report, preference, save: false);

        // A loader comes along when there is none — and the confirmation names its build.
        if (report.InstalledLoader is null && report.RecommendedLoader is { } loader)
            await ResolveLoaderBuildAsync(loader, report.Game.Path);

        // The loader still comes along when there is none — a plugin without one loads in no game,
        // and refusing here would mean the mod's own button could not work on a fresh game.
        //
        // 🔴 **On somebody else's game the files go in and the settings do not.** Updating the mod
        // is a service to whoever plays it; rewriting their language, their model and their key
        // while doing so is not, and it happened silently — an update wrote the whole configuration
        // from THIS account's answers. `settings: false` is the switch the loader button has used
        // since the day an "install the loader" wrote a config.json it had no business writing.
        // force: this button was pressed by name, exactly as the loader's is. Without it a
        // reinstall on an up-to-date game would confirm, run, report success and replace nothing.
        var plan = BuildPlan(report, preference,
            loader: report.InstalledLoader is null, plugin: true,
            settings: MaySetUp(report), force: true);

        await RunInstallAsync(report, new InstallEngine(_platform, _catalog), plan);
    }

    /// <summary>
    /// What this game's translation is meant to become, and the two settings that follow from it.
    ///
    /// ⚠ These lived under the mod's card, and neither belongs there. "Start translating" decides
    /// whether a translation is MADE while playing; "what is this game about" is the context sent
    /// to the translator and has no effect at all without one. Both describe the translation, not
    /// the plugin — and they sat above the very section that is about translations, so somebody
    /// who only wanted a community file had to walk through them first.
    ///
    /// ⚠ The posture DECIDES NOTHING. It proposes those two settings, which stay editable beside
    /// it, so changing it never touches a game: the buttons act, with the warnings they carry.
    /// That is what makes it safe to switch after an install rather than a way to lose a file.
    /// </summary>
    /// <summary>
    /// What this game is set up to do, READ from its state rather than from a stored answer.
    ///
    /// ⚠ This is the whole reason the posture stopped being a picker. A value kept in preferences
    /// is a claim about a game somebody may have changed since — and for every game that existed
    /// before the field did, it is a claim nobody ever made. Reading it from the file, the
    /// selection and the translate-while-playing switch cannot go stale: a game already carrying
    /// somebody's own translation reports itself as such at first sight, on a refresh, and on a
    /// machine that has never seen it. That was the original complaint — a jeu already has a
    /// profile, so do not overwrite it with a default.
    /// </summary>
    private Posture DeducedPosture(GameReport report, GamePreference preference)
    {
        // 🔴 **The comment above promised the file and the code read the preference.** Everything
        // it says — a stored answer is a claim about a game somebody may have changed since — was
        // true of this very line: a game translating on disk was reported as merely "using" a
        // translation, because nobody had ticked the box in THIS window. Same defect as the
        // translate-while-playing box below, which that same comment names.
        var translating = preference.StartTranslation
                          ?? GameConfig(report).AutoTranslate
                          ?? _settings.Current.EnableAi;

        // Nothing to read and nothing chosen: whatever happens here starts from nothing.
        var hasTranslation = report.LocalTranslation is not null
                             || (preference.InstallTranslation && PickTranslation(report) is not null);

        if (!hasTranslation) return Posture.Start;

        return translating ? Posture.Complete : Posture.Use;
    }

    private IEnumerable<Control> TranslationPlanning(GameReport report)
    {
        var preference = _preferences.Read(report.Game.Path);
        var descriptor = InstalledDescriptor(report);

        // ⚠ No posture picker here, and it was here for a day. Asking "use it / complete it /
        // start from nothing" as three radio buttons put the same question twice: the Home tab
        // already answers it by what somebody does — select a translation, or choose to make one
        // — and a form repeating a decision the journey has taken is how two answers end up
        // disagreeing. The posture stays as a stored value that the journey writes; it is no
        // longer something to fill in.
        yield return new Border
        {
            Height = 1,
            Background = Brush("BorderSubtle"),
            Margin = new Avalonia.Thickness(0, 10, 0, 6),
        };

        var planHost = new StackPanel { Spacing = 4 };

        void RefreshPlan()
        {
            planHost.Children.Clear();
            foreach (var control in PlanDetail(report, preference, descriptor, RefreshPlan))
                planHost.Children.Add(control);
        }

        RefreshPlan();
        yield return planHost;
    }

    /// <summary>
    /// What this game is about, in the words handed to the translator — the mod's game_context.
    ///
    /// The one wizard question whose answer cannot be shared between two games, which is why it is
    /// per game. It belongs to the GAME rather than to the defaults, so it is never greyed with
    /// them and it has its own button: saving a sentence must not carry the language and the
    /// backend in with it.
    /// </summary>
    /// <summary>What this game already says about itself, or null when it says nothing.</summary>
    private string? InGameContext(GameReport report, LoaderDescriptor? descriptor) =>
        GameConfigWriter.InGameValue(report.Game.Path, descriptor, GameConfigWriter.GameContextKey);

    private IEnumerable<Control> GameContextField(GameReport report, GamePreference preference,
                                                  PlanDraft draft, PlanApply applyBar)
    {
        // ⚠ Pre-filled from the game when it already carries one — somebody may well have written
        // it from inside the mod's options while playing. An empty box over an answer that exists
        // invites retyping it, and cannot be told apart from "nothing was ever asked".
        var inGameContext = draft.Context;

        yield return new TextBlock
        {
            Text = "What is this game about? (optional)",
            FontSize = 12,
            Margin = new Avalonia.Thickness(0, 10, 0, 0),
            Foreground = Brush("TextSecondary"),
        };

        yield return new TextBlock
        {
            Text = "Sent to the translator with each line, so it picks the right words for this game.",
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush("TextMuted"),
        };

        var context = new TextBox
        {
            Text = inGameContext ?? "",
            Watermark = "Genre, tone, setting - a sentence is enough",
            FontSize = 12,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MaxHeight = 84,
            Margin = new Avalonia.Thickness(0, 4, 0, 0),
        };

        // Same rule as the box above it: this sentence is written into the game's configuration,
        // so it is read on somebody else's game and not typed into.
        context.IsEnabled = MaySetUp(report, context);

        // ⚠ Read on every keystroke into the DRAFT, and written by nothing here. It used to save
        // itself on LostFocus — no Apply, on a setting that lands in the game's config.json — and
        // then offered a "Save this into the game" button of its own beside it, so the same answer
        // had two ways of reaching the file and neither was the one the rest of the card uses.
        // ⚠ Recorded on every keystroke, like the tick above it records on every click. It was
        // recorded when focus left the box, on the belief that Record writes a file — it holds the
        // answer in memory and redraws the bar, nothing more. Waiting for focus to leave kept the
        // one-click disabled while somebody typed, and a disabled button takes no focus: the
        // description could not reach the one-click at all.
        context.TextChanged += (_, _) =>
        {
            draft.Context = string.IsNullOrWhiteSpace(context.Text) ? null : context.Text.Trim();
            applyBar.Refresh();
            applyBar.Record();
        };

        yield return context;

        yield return new TextBlock
        {
            Text = InGameContext(report, InstalledDescriptor(report)) is { } written
                ? $"Currently in the game: {written}"
                : "Nothing set in the game yet.",
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Avalonia.Thickness(0, 2, 0, 0),
            Foreground = Brush("TextMuted"),
        };
    }

    /// <summary>
    /// The consequence of the posture, and the two settings that carry it out.
    /// </summary>
    private IEnumerable<Control> PlanDetail(GameReport report, GamePreference preference,
                                            LoaderDescriptor? descriptor, Action refresh)
    {
        // 🔴 **This game's settings, not Mod defaults** (2026-09-24). A game set to "Community
        // translations only" in its own settings showed Mod defaults' AI here, with "Translate
        // while I play" offered — a translator the game does not have. SettingsFor is the chain
        // the writer uses: this game's answers, then its config.json, then Mod defaults.
        var settings = SettingsFor(report, preference);
        var posture = DeducedPosture(report, preference);
        var backend = TranslationBackendLabel(settings);

        yield return new TextBlock
        {
            Text = SituationReader.Consequence(posture),
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Avalonia.Thickness(24, 0, 0, 6),
            Foreground = Brush("TextMuted"),
        };

        // 🔴 **What this game actually does, not what the tool would do to it.**
        //
        // It read `preference.StartTranslation ?? settings.EnableAi` — this window's own choice,
        // then this window's default — and never once looked at the game's config.json. Measured on
        // 2026-08-20: a game holding `enable_ai: true` showed the box UNTICKED, because nobody had
        // ever ticked it HERE. Somebody reading that concludes the game translates nothing, and
        // applying would have switched off what was working.
        //
        // ⚠ The middle source is the one that was missing, and the code next to it says so:
        // GameConfigWriter.Read carries `enable_ai` into the snapshot precisely because "it is
        // written from the preference and never read back — fine for writing and wrong for
        // describing". This is a describing screen.
        //
        // ⚠ NOT through ModSettingsResolver: enable_ai is deliberately absent from that chain
        // (GameModOverrides carries "no enable_ai and no game_context", both being per-game
        // measurements rather than values this tool may be told to write). Resolving it there
        // would make it a writable setting, which is a different decision from showing it.
        var inGameTranslates = GameConfig(report).AutoTranslate;
        var translatesNow = preference.StartTranslation ?? inGameTranslates ?? settings.EnableAi;

        // 🔴 **Held, not written.** This wrote straight to disk on every click — the only pair of
        // mod settings in the tool that did, and a plain breach of the rule the rest of it keeps:
        // nothing reaches a game until Apply is pressed. It also made the switch below it
        // meaningless, since there was never a moment where an answer was pending.
        // ⚠ Measured against what is DECIDED (the stored preference, then the game), shown with
        // what is HELD laid over it — see PlanDraft. Both used to be the decided values, so after
        // any redraw of the card the block showed the old answer while Undo and the one-click
        // still counted the held one (2026-09-27).
        var draft = new PlanDraft(
            decidedStart: translatesNow,
            decidedContext: preference.GameContext ?? InGameContext(report, descriptor),
            held: _pendingPlan.TryGetValue(report.Game.Path, out var held) ? held : null);

        var start = new CheckBox
        {
            Content = "Translate while I play",
            IsChecked = backend is not null && draft.Start,
            FontSize = 12,
        };

        // 🔴 **The CONTROL, not only the Apply below it.** Both of these land in this game's
        // config.json, which the whole computer shares, so on somebody else's game they are read
        // and not written. Greying the button alone would let somebody tick, type, and then meet a
        // refusal — the dead end this program refuses everywhere else. Ticked or filled in, they go
        // on showing what the game holds, which is what somebody came here to find out.
        var mayChange = MaySetUp(report, start);
        start.IsEnabled = backend is not null && mayChange;

        var applyBar = PlanApplyBar(report, preference, draft, refresh);

        start.IsCheckedChanged += (_, _) =>
        {
            draft.StartTranslation = start.IsChecked == true;
            applyBar.Refresh();
            applyBar.Record();
        };

        yield return start;

        if (backend is not null)
        {
            // What it would translate WITH. Which service it is decides whether it costs money,
            // so it cannot stay implicit behind a switch.
            yield return new TextBlock
            {
                Text = backend,
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Avalonia.Thickness(24, 0, 0, 0),
                Foreground = Brush("TextMuted"),
            };
        }
        else
        {
            yield return new TextBlock
            {
                Text = "No translator is set up, so new text is not translated while you play. A "
                     + "published translation still works.",
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Avalonia.Thickness(24, 0, 0, 0),
                Foreground = Brush("TextMuted"),
            };

            var configure = new Button
            {
                Content = "Set up a translator...",
                FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Avalonia.Thickness(24, 2, 0, 0),
            };

            configure.Click += async (_, _) => await OpenSettingsAsync();
            yield return configure;
        }

        // Only where it can do something: it is the context handed to a translator, and without
        // one it is a box that changes nothing. Kept under the switch that gives it its purpose.
        if (backend is null)
        {
            // ⚠ The bar goes out even here: the switch above it is still answerable, and an answer
            // with nowhere to be confirmed is the fault this whole change is about.
            yield return applyBar.View;
            yield break;
        }

        foreach (var control in GameContextField(report, preference, draft, applyBar))
            yield return control;

        // ⚠ Last, and once. It settles both settings of this block — the switch and the
        // description — exactly as the form below settles the settings IT holds. One block, one
        // Apply, in the same place and with the same words: a reader who has learnt the pattern
        // once should not have to learn it again three inches lower.
        yield return applyBar.View;
    }

    /// <summary>
    /// The Apply of the plan block: same control, same words and same place as the one under
    /// "This game's own settings", because it does the same kind of thing to the same file.
    ///
    /// ⚠ A block that holds settings owns exactly one Apply. Two bricks with two buttons is a
    /// grammar somebody learns once; a bespoke "Save this into the game" beside one field and
    /// silent writes beside another is three behaviours for one idea.
    /// </summary>
    private sealed class PlanApply
    {
        public required Control View { get; init; }

        /// <summary>Keeps the counter honest. Called on every answer, including every keystroke.</summary>
        public required Action Refresh { get; init; }

        /// <summary>
        /// Holds the answers for the session (`_pendingPlan`), where the install and the one-click
        /// read them, and redraws the bar that names them. Writes nothing to disk.
        /// </summary>
        public required Action Record { get; init; }
    }

    private PlanApply PlanApplyBar(GameReport report, GamePreference preference,
                                   PlanDraft draft, Action refresh)
    {
        // Local: this writes into THIS game's config.json and sends nothing anywhere — the same
        // mark the settings form carries, for the same reason.
        // 🔴 **No Apply before the mod is installed, and the answers are kept as they are given.**
        // Same reasoning as the settings form beside it: Apply means "write this into the game",
        // and there is no file yet. Pressing it did nothing visible while quietly being the only
        // thing that stored these two answers, so somebody who set them and pressed the one-click
        // instead lost them — and the one-click then installed without them.
        if (!GameConfig(report).IsConfigured)
        {
            // ⚠ Held, not saved — see _pendingPlan. Nothing here has been validated yet.
            void Keep() => HoldPlan(report, draft);

            return new PlanApply
            {
                View = new TextBlock
                {
                    Text = "Written into the game when UGT Mod is installed.",
                    FontSize = 11,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Avalonia.Thickness(0, 6, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Foreground = Brush("TextMuted"),
                },

                // Nothing to redraw: there is no counter and no button to light.
                Refresh = () => { },
                Record = Keep,
            };
        }

        var apply = ScopeMark.Marked(EditSide.Local, "Apply", enabled: false);
        apply.Classes.Add("primary");
        apply.FontSize = 12;

        void Redraw()
        {
            var count = draft.Pending;

            // ⚠ SetLabel, never Content: the button holds its scope marks beside the text.
            ScopeMark.SetLabel(apply, count > 0 ? $"Apply ({count})" : "Apply");

            ToolTip.SetTip(apply, count > 0
                ? $"Writes {(count == 1 ? "this" : "these")} {Composition.Amount(count, "setting", "settings")} into the game."
                : "No change to apply.");

            // Last, so the refusal replaces the tooltip above rather than the reverse.
            var mine = MaySetUp(report, apply);
            apply.IsEnabled = count > 0 && !_running.IsRunning(report.Game) && mine;
        }

        apply.Click += async (_, _) =>
        {
            preference.StartTranslation = draft.Start;
            preference.GameContext = draft.Context;
            _preferences.Set(report.Game.Path, preference);

            // In the file now, so the held copy has nothing left to say.
            _pendingPlan.Remove(report.Game.Path);

            await ApplyOwnSettingsAsync(report, preference);
            refresh();
        };

        Redraw();

        return new PlanApply
        {
            View = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Avalonia.Thickness(0, 6, 0, 0),
                Children = { apply },
            },
            Refresh = Redraw,

            // 🔴 **Held here too, and it was not.** The reasoning was that Apply stores these
            // together with the write, as one decision — true of STORING, and this does not store:
            // it hands them to the window, which keeps them in memory and writes nothing. The
            // silence meant "translate while I play" and "what is this game about" reached no other
            // control: their own Apply lit up while the one-click said the game was fully set up.
            // Exactly the defect the settings form had, in the block beside it.
            Record = () =>
            {
                HoldPlan(report, draft);

                // The bar only — it has its own container, so it can be redrawn while somebody is
                // still typing in the description box beside it.
                ShowActionBar(report);
            },
        };
    }

    /// <summary>
    /// Holds the plan block's answers — only while they differ from what the block started from.
    ///
    /// 🔴 **Nothing held means nothing pending** (2026-09-27). Its controls fire as they fill, not
    /// only when somebody touches them, and every event used to hold the draft as it stood: opening
    /// Set up on a configured game put an "Undo" on the bar with nothing to undo, and pressing it
    /// only brought it back at the next redraw. Same defect, same answer as the settings form
    /// beside it (<see cref="GameModOverrides.SameAs"/>).
    /// </summary>
    private void HoldPlan(GameReport report, PlanDraft draft)
    {
        if (draft.Pending == 0) _pendingPlan.Remove(report.Game.Path);
        else _pendingPlan[report.Game.Path] = (draft.Start, draft.Context);
    }

    /// <summary>
    /// The two answers this block holds while they wait for Apply: what is decided, and what is
    /// shown — the held answer when there is one, so it survives a redraw of the card.
    /// </summary>
    private sealed class PlanDraft
    {
        public PlanDraft(bool decidedStart, string? decidedContext, (bool Start, string? Context)? held)
        {
            _start = decidedStart;
            _context = decidedContext;
            Start = held?.Start ?? decidedStart;
            Context = held is { } h ? h.Context : decidedContext;
        }

        private readonly bool _start;
        private readonly string? _context;

        public bool Start { get; set; }
        public string? Context { get; set; }

        public bool StartTranslation { set => Start = value; }

        /// <summary>How many of the two differ from what the game holds. Never a count of fields.</summary>
        public int Pending =>
            (Start != _start ? 1 : 0)
            + (!string.Equals(Context ?? "", _context ?? "", StringComparison.Ordinal) ? 1 : 0);
    }

    /// <summary>
    /// The one thing a card about translations has to say when there are none: that this is exactly
    /// how the mod is meant to be used, and that a translation gets made by playing.
    ///
    /// ⚠ **Shared by both tabs**, which had written the same fact twice in two registers. It also
    /// used to sit at the head of the block that carried the second Apply button — see
    /// <see cref="TranslationWaiting"/> for why that button is gone: information about what exists
    /// and the verb that acts on it are two different things, and only one of them may be doubled.
    /// </summary>
    private IEnumerable<Control> NothingPublishedYet(GameReport report)
    {
        // 🔴 **Nothing at all when no translation for this game can ever exist — heading included.**
        //
        // "No translation has been published for this game yet" carries a *yet*: it describes a
        // waiting room. Against a stripped runtime, encrypted store binaries or a game that is not
        // Unity, there is none — nobody will ever run the mod there, so nobody will ever capture
        // the text, and the absence is already explained in full by the red card above.
        //
        // 🔴 **The test is ModCouldRun, NOT IsModdable, and the difference is the whole point.**
        // An anti-cheat is a warning, not a wall: the mod works, we simply refuse to be the one
        // that installs it, because the banned account would be the player's. Somebody may install
        // it by hand and publish a translation, and this card must be able to show it. Same for a
        // runtime or architecture we failed to read. Cutting on `IsModdable` silenced all six
        // refusals alike and made three of them read as impossible.
        if (!report.Game.ModCouldRun) yield break;

        yield return new TextBlock
        {
            Text = "No translation has been published for this game yet.",
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Avalonia.Thickness(0, 6, 0, 0),
            Foreground = Brush("TextPrimary"),
        };

        // ⚠ On a game we refuse but the mod could still run on, the reservation comes BEFORE the
        // invitation, never after. Both sentences below start "play with the mod on" — true once
        // it is installed, and the button beside this card will not install it. Promising first
        // and withdrawing afterwards is the contradiction this whole card was fixed for.
        if (!report.Game.IsModdable)
        {
            yield return new TextBlock
            {
                Text = "UGT Manager will not set up this game (the reason is at the top of this "
                     + "page). If you install UGT Mod yourself, its translation can be managed here "
                     + "like any other.",
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Avalonia.Thickness(0, 2, 0, 0),
                Foreground = Brush("StatusWarning"),
            };
        }

        // ⚠ Conditional on purpose. Somebody with a translator set up needs one sentence;
        // somebody without one needs to know the mod is still usable, or they will conclude
        // it is not for them and stop here.
        yield return new TextBlock
        {
            Text = TranslationBackendLabel(_settings.Current) is not null
                ? "Yours could be the first: play with UGT Mod and it translates the text as it "
                  + "appears. Then you can publish it."
                : "You can make one without a translator: UGT Mod collects the game's text as you "
                  + "play, and its editor lets you write each line yourself.",
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Avalonia.Thickness(0, 2, 0, 0),
            Foreground = Brush("TextSecondary"),
        };
    }


    /// <summary>
    /// Downloads the selected translation into the game, asking first when something is at stake.
    ///
    /// ⚠ The warnings are the ones the one-click already shows, from the same place: a replacement
    /// decided here and a replacement decided there must weigh the same, or the safer-looking
    /// route becomes the one that loses work.
    /// </summary>
    private async Task TakeSelectedTranslationAsync(GameReport report, OnlineTranslation picked,
                                                    bool replacing)
    {
        var descriptor = InstalledDescriptor(report);
        if (descriptor is null) return;

        if (replacing && report.LocalTranslation is { } local)
        {
            var body = new StackPanel { Spacing = 6 };
            foreach (var warning in ReplacementWarnings(report, local, picked)) body.Children.Add(warning);

            if (!await ConfirmAsync($"Replace the translation in {report.Game.Name}?", body, "Replace"))
                return;
        }

        Working($"Getting the translation for {report.Game.Name}...");

        try
        {
            var (written, message) = await TakeTranslationAsync(report, descriptor, picked);
            Work.Finish(written, written ? "Done" : "Nothing was changed");

            // ⚠ Done, not asked. Choosing a translation in another language is choosing to play
            // this game in it; the confirmation that led here said so among its consequences,
            // which is where somebody who picked the wrong row could still stop.
            //
            // ⚠ Before the message now, not after it: the file is in place, and the language is
            // part of taking it — the result window is where the act ends, not where half of it
            // waits for a click.
            if (written) AlignGameLanguage(report, descriptor, picked);

            await MessageAsync("Translation", message);
        }
        finally
        {
            WorkEnded();
        }

        await ShowSelectedAsync();
    }

    /// <summary>
    /// The language change taking this translation would make, or null when it makes none.
    ///
    /// 🔴 **A consequence to state, never a question to ask.** This was a dialog put up after the
    /// file was already written, and its stated reason was false: it claimed the mod would not use
    /// what had just been installed, when `target_language` is read in four places in the mod — a
    /// log line, the AI prompt, the Google language code, the DeepL one — and in none of them to
    /// load or serve the file. The file is used whatever the setting says.
    ///
    /// What is true is that lines the mod meets and the file does not hold are written in the
    /// configured language, so an English file in a game set to French fills up with French. Nobody
    /// wants one file in two languages, so there is one sensible answer — and a question with one
    /// sensible answer is a confirmation of something already decided. Choosing a translation in
    /// another language IS choosing to play this game in it.
    /// </summary>
    /// <param name="loader">
    /// The loader to read the configuration through, for callers that have one the REPORT does not
    /// yet carry.
    ///
    /// 🔴 **Without it this answered null during an install, silently.** A one-click builds its
    /// plan from a game with no loader on disk, so `report.InstalledLoader` is null all the way
    /// through — and reaching for it here made the whole language alignment a no-op on the one
    /// path where a translation and a fresh configuration land together.
    /// </param>
    private (string From, string To)? LanguageSwitchOnTaking(GameReport report,
                                                             OnlineTranslation translation,
                                                             LoaderDescriptor? loader = null)
    {
        var taken = translation.TargetLanguage;
        if (string.IsNullOrWhiteSpace(taken)) return null;

        if ((loader ?? InstalledDescriptor(report)) is not { } descriptor) return null;

        // What the GAME is set to, not what this tool defaults to: they are allowed to differ, and
        // this one is what the mod acts on.
        var configured = LocalTranslationProbe.ReadTargetLanguage(report.Game.Path, descriptor);

        if (string.IsNullOrWhiteSpace(configured)) return null;
        if (string.Equals(configured, taken, StringComparison.OrdinalIgnoreCase)) return null;

        return (configured, taken);
    }

    /// <summary>
    /// Points the game at the language of the translation just taken.
    ///
    /// ⚠ Writes that ONE key. It used to go through Apply, which carried the backend and the
    /// update preferences along with it — a language question answered by rewriting the whole
    /// configuration.
    ///
    /// 🔴 **The SOURCE goes with it, and only from here** (2026-09-05). A published translation is
    /// fixed in BOTH languages — the server keeps the pair it was uploaded under and ignores what
    /// an update sends — so taking one adopts its pair, not half of it. The mod's prompt carries
    /// the source on every single line ("Translating video game (…) from English to Swedish"
    /// against "… to Swedish"), so leaving it unset spends that accuracy on every request.
    ///
    /// ⚠ **From a translation somebody published, never from settings.** That is the whole
    /// distinction, and the reason the old rule said "never": nothing can READ what language a
    /// game's own text is in, so a source composed from preferences is a guess — and a guess put
    /// in `source_language` is an instruction, not a label. GameConfigWriter.Intended still
    /// refuses it for exactly that reason, and must go on refusing it.
    ///
    /// ⚠ What that arms, said plainly: `strict_source_language` is a no-op while the source is
    /// "auto", and it starts working once one is named. It is off by default and this tool never
    /// writes it — turning it on stays the player's decision, in the mod, and it is only then that
    /// a line judged to be in another language is skipped.
    /// </summary>
    private void AlignGameLanguage(GameReport report, LoaderDescriptor descriptor,
                                   OnlineTranslation translation)
    {
        var writer = new GameConfigWriter(_platform);

        if (LanguageSwitchOnTaking(report, translation, descriptor) is { } switching)
        {
            writer.ApplyOne(report.Game.Path, descriptor,
                GameConfigWriter.TargetLanguageKey, switching.To, "language");
        }

        // ⚠ Its own condition rather than the target's: a translation may state a source while
        // matching the game's target, and the pair would then land half written.
        var source = translation.SourceLanguage;
        if (string.IsNullOrWhiteSpace(source)) return;

        WriteSourceLanguage(report, descriptor, source);
    }

    /// <summary>
    /// Writes the source language into the game's config.json when it does not already name it.
    ///
    /// 🔴 **Its two callers write a pair the author stated and the server keeps** — taking a
    /// published translation, and publishing one for the first time. The only other writer of this
    /// key is a person DECLARING it for one game (SourceDecision, and GameConfigWriter.Intended from
    /// that declaration). Nothing composed from settings or preferences may reach it: the key is an
    /// instruction to the model, not a label, and a guess retires lines for good (GameLanguages).
    /// </summary>
    private void WriteSourceLanguage(GameReport report, LoaderDescriptor descriptor, string source)
    {
        var configured = LocalTranslationProbe.ReadLanguages(report.Game.Path, descriptor).Source;
        if (string.Equals(configured, source, StringComparison.OrdinalIgnoreCase)) return;

        new GameConfigWriter(_platform).ApplyOne(report.Game.Path, descriptor,
            GameConfigWriter.SourceLanguageKey, source, "source language");
    }

    /// <summary>
    /// The translator these defaults would run, in one line, or null when there is none.
    ///
    /// ⚠ Names the service AND what it needs to work. "AI translation" over an empty server
    /// address is a promise the game cannot keep, and the failure would surface in-game with
    /// nothing to explain it — the same reason AnswersTheWizard refuses to skip the mod's wizard
    /// on a half-configured backend.
    /// </summary>
    private static string? TranslationBackendLabel(InstallerSettings settings) =>
        settings.TranslationBackend switch
        {
            "llm" when !string.IsNullOrWhiteSpace(settings.AiUrl) =>
                string.IsNullOrWhiteSpace(settings.AiModel)
                    ? $"Using the AI at {settings.AiUrl} (no model chosen yet)"
                    : $"Using {settings.AiModel} at {settings.AiUrl}",

            "google" when !string.IsNullOrWhiteSpace(settings.GoogleApiKey) =>
                "Using Google Translate with your key",

            "deepl" when !string.IsNullOrWhiteSpace(settings.DeeplApiKey) =>
                $"Using DeepL ({(settings.DeeplUseFree ? "free" : "paid")}) with your key",

            // ⚠ Nothing to check: this answer needs no server and no key. It is a complete setup —
            // the mod captures the text and somebody writes the lines — and saying so is what
            // stops the rest of this program treating it as "no translator configured".
            "capture" => "Collecting the game's text for you to translate by hand",

            // Everything else — "none", or a backend chosen but left without what it needs — is
            // reported as nothing set up. A key that is missing translates exactly as little as a
            // backend that was never picked.
            _ => null,
        };

    /// <summary>
    /// What the loader section offers to do, or null when it offers nothing.
    ///
    /// ⚠ A loader we did not install gets no verb at all, and that is a decision rather than a
    /// gap: it was here before us, other mods may depend on that exact version, and replacing it
    /// is not ours to offer. The line above it already says so.
    /// </summary>
    private string? LoaderVerb(GameReport report)
    {
        if (report.InstalledLoader is { } installed)
        {
            // ⚠ Adopted counts as ours here — that IS the permission, and refusing to act on it
            // afterwards would make the tick a decoration. See GamePreference.AdoptLoader.
            if (!installed.InstalledByUs && !report.LoaderAdopted) return null;

            // Same three verbs as the mod's section, in the same order, for the same reasons.
            // "Reinstall" is what puts back a loader whose files were damaged — reachable only by
            // removing everything first, until now.
            // The same words as the UGT Mod card below ("Update to X", "Reinstall"): the section
            // title already says which program they act on.
            return report.LoaderUpdateOffered
                ? $"Update to {report.LoaderStanding!.Available}"
                : "Reinstall";
        }

        // Nothing installed: offered as soon as something could be. The picker beside it says
        // which one, so the button does not repeat the name and cannot drift from the choice.
        return report.EligibleLoaders.Count > 0 ? "Install loader" : null;
    }

    /// <summary>
    /// Writes the defaults into a game that already has the mod, without reinstalling anything.
    ///
    /// The case it serves: somebody changed a default and wants this game to follow. Reinstalling
    /// the plugin to move one setting would be a download and a receipt rewrite for nothing.
    /// </summary>
    private async Task ApplyDefaultsAsync(GameReport report, LoaderDescriptor descriptor,
                                          GamePreference preference)
    {
        Busy(true, "Applying Mod defaults...");

        // 🔴 **Mod defaults, and nothing else — this button has ONE function.** It writes the
        // defaults onto this game's configuration, whatever the box says; the box decides whether
        // an install does it unasked, not what this does when pressed. Passing the per-game
        // resolution here made it write something different depending on a checkbox, under a label
        // that promised the defaults — which is why nobody could say what a click would do.
        //
        // This game's OWN settings are a different brick with a different verb: the form applies
        // those (ApplyOwnSettingsAsync).
        var settings = _settings.Current;
        var target = TargetFor(report, descriptor, settings, preference);

        var result = new GameConfigWriter(_platform, new ModUiLibrary(_platform))
            .Apply(report.Game.Path, descriptor, settings, target,
                   skipWizard: !LetsWizardAsk(report, preference), perGame: preference,
                   modUi: ModUiWrite.Replace);

        Busy(false, "Ready.");

        // ⚠ Here too: writing Mod defaults puts values into the file over whatever this game
        // answered, so a remembered answer left behind would contradict the file it was just
        // overwritten in — and would win, being read first.
        if (result.Written)
        {
            ForgetWrittenAnswers(report);
            RecordHotkeyWritten(report.Game.Path, descriptor);
        }

        await MessageAsync(
            result.Written ? "Applied" : "Nothing was changed",
            result.Written
                ? $"Applied to {report.Game.Name}: {string.Join(", ", result.Applied)}."
                : $"Mod defaults could not be written ({result.Failure}).");

        await ShowSelectedAsync();
    }

    // ---------------------------------------------------------------- actions

    /// <summary>
    /// Lets the user overrule a refusal, after showing exactly what they are overruling.
    ///
    /// Offered only for refusals Core considers reversible: everything installed is recorded and
    /// can be removed, so a loader that turns out not to work costs time. An anti-cheat never
    /// reaches here — that cost is a banned account, and no uninstall undoes it.
    /// </summary>
    /// <summary>
    /// Puts a game back to refused. Warns first when something is still installed: the override
    /// is what allowed that install, and taking it away while the files are still there would
    /// leave a game the tool then declines to manage.
    /// </summary>
    private async Task ClearOverrideAsync(GameReport report)
    {
        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(new TextBlock
        {
            Text = "This game will be marked as not moddable again, and UGT Manager will stop " +
                   "offering to install into it.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush("TextSecondary"),
        });

        var stillInstalled = ReceiptStore.Read(report.Game.Path) is not null;
        if (stillInstalled)
        {
            body.Children.Add(new TextBlock
            {
                Text = "Files installed by UGT Manager are still in this game. Uninstall them " +
                       "first, or UGT Manager will no longer offer to remove them.",
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("StatusWarning"),
            });
        }

        if (!await ConfirmAsync($"Mark {report.Game.Name} as not moddable?", body, "Confirm"))
            return;

        _inventory.Overrides.Clear(report.Game.Path);

        // Re-read the game from the files, so the verdict comes back from detection rather than
        // from a stale in-memory object that still believes it was overruled.
        ModdabilityProbe.Evaluate(report.Game);
        report.Game.VerdictOverridden = false;
        report.Game.OverriddenVerdict = null;

        await RepublishAsync();
    }

    private async Task OverrideVerdictAsync(GameReport report)
    {
        var verdict = report.Game.Verdict;

        var body = new StackPanel { Spacing = 12 };
        body.Children.Add(new TextBlock
        {
            Text = ModdabilityProbe.Explain(report.Game),
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush("TextSecondary"),
        });
        body.Children.Add(new TextBlock
        {
            Text = ModdabilityProbe.OverrideCaveat(verdict),
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush("StatusWarning"),
        });

        // How long the choice lasts — GameOverrides.Apply.
        body.Children.Add(new TextBlock
        {
            Text = "This lasts until UGT Manager is closed, then as long as something it installed "
                 + "stays in this game.",
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Foreground = Brush("TextMuted"),
        });

        if (!await ConfirmAsync($"Proceed with {report.Game.Name} anyway?", body, "Let me try"))
            return;

        // ⚠ Added to what was already said about this game, never in place of it: a runtime or an
        // architecture the person told us earlier is a fact, and a fresh entry used to erase it.
        var overrule = _inventory.Overrides.For(report.Game.Path) ?? new GameOverride();
        overrule.IgnoreVerdict = true;
        _inventory.Overrides.Set(report.Game.Path, overrule);
        _inventory.Overrides.Apply(report.Game);

        await RepublishAsync();
    }

    /// <summary>
    /// Remembers, once a confirmation was accepted, the source warnings it showed in full — the
    /// install's or the one-click's, whichever came first (LocalCopies.WithNoticesRead).
    /// </summary>
    private void RecordNoticesRead(InstallPlan plan)
    {
        var settings = _settings.Current;
        if (LocalCopies.RecordNoticesRead(settings, plan)) _settings.Save(settings);
    }

    private async Task RunInstallAsync(GameReport report, InstallEngine engine, InstallPlan? plan)
    {
        if (plan is null) return;

        // The warnings about where libraries come from, in full only until read once here.
        plan = plan.WithNoticesRead(_settings.Current);

        // Nothing is written before this is shown and accepted. The notes are recomputed for the
        // loader actually chosen, which may not be the recommended one shown in the report.
        var lines = plan.Describe().Select(line => "• " + line).ToList();

        var notes = _inventory.WarningsFor(plan.Loader, report.Game, plan.InstallLoader).ToList();
        if (notes.Count > 0)
        {
            lines.Add("");
            lines.AddRange(notes.Select(note => "! " + note));
        }

        var body = string.Join(Environment.NewLine, lines);

        // The boxes, only while the full notice is shown — the first time for each kind of source.
        var (unityBox, localBox) = AcceptanceBoxes();
        unityBox.IsVisible = plan.DownloadsFromUnity && !plan.UnityNoticeRead;
        localBox.IsVisible = plan.CopiesFromAnotherGame && !plan.LocalCopyNoticeRead;

        if (!await ConfirmAsync($"Install into {report.Game.Name}?", body, "Install",
                                acceptances: new[] { unityBox, localBox })) return;

        // 🔴 **Agreed to by the confirmation just accepted, and by nothing else.** Its lines name
        // Unity's server and Unity's terms whenever the engine modules come from there (Describe).
        plan = plan with { UnityDownloadAccepted = plan.DownloadsFromUnity };
        RecordNoticesRead(plan);
        SettleSourcePicks(plan);

        // Same reading as the one-click, for the same reason: the answer to "does this game follow
        // Mod defaults" is about to become unreadable from the game itself.
        var configBefore = GameConfig(report);

        // The parts this plan is made of, in the order the engine runs them — the same three the
        // engine raises a Stage for, so each line is ticked by the fact and not by a sentence.
        var stages = new List<(InstallStage Stage, string Line)>();
        if (plan.InstallLoader) stages.Add((InstallStage.Loader, $"Install {plan.Loader.Display}"));
        if (plan.InstallPlugin) stages.Add((InstallStage.Plugin, "Install UGT Mod"));
        if (plan.SupplyRuntimeLibraries) stages.Add((InstallStage.RuntimeLibraries, "Add missing libraries"));
        if (plan.WritesSettings) stages.Add((InstallStage.Settings, "Apply settings"));

        void OnStage(InstallStage stage) =>
            Dispatcher.UIThread.Post(() => Work.Begin(stages.FindIndex(s => s.Stage == stage)));

        // One part is not a list: a single line under the caption would only repeat it.
        Working($"Installing into {report.Game.Name}...",
                stages.Count > 1 ? stages.Select(s => s.Line) : null);

        engine.Status += OnEngineStatus;
        engine.Stage += OnStage;

        try
        {
            // Off this thread for the reason given in RunOneClickAsync: a cached archive is
            // installed without one await that yields.
            var outcome = await Task.Run(() => engine.ApplyAsync(plan));

            engine.Stage -= OnStage;
            Work.Finish(outcome.Success, outcome.Success ? "Done" : "Nothing was changed");

            // 🔴 **Only by an act that weighed the settings — which a success alone does not say.**
            // The loader's own button leaves them out (settings: false), and promoting on its
            // success filed "Set it up in the game" away with the Setup never reopened; the next
            // pass then read the closed latch as a Setup already answered and dropped the choice.
            // An act that left the answers out leaves them pending. See InstallPlan.SettingsWeighed.
            if (outcome.Success && plan.SettingsWeighed)
                ValidatePending(report, _preferences.Read(report.Game.Path));

            if (outcome.Success) RememberDefaultsWereWritten(report, plan, configBefore);

            // The loader picked on the card is now the one installed, which wins over any pick.
            // Only once in place: a failed install keeps the pick for the next try. An update of a
            // loader somebody else installed is the act its "Let UGT Manager update" answer allowed,
            // so that answer is written with it.
            if (outcome.Success && plan.InstallLoader)
            {
                LoaderPicks.Settled(report.Game.Path);
                SettleAdoption(report);
            }

            await MessageAsync(outcome.Success ? "Installed" : "Nothing was changed", outcome.Message);
        }
        finally
        {
            engine.Status -= OnEngineStatus;
            engine.Stage -= OnStage;
            WorkEnded();
        }

        await ShowSelectedAsync();
    }

    /// <param name="fromLoaderSection">
    /// Which button was pressed. The dialogue answers the gesture rather than describing the same
    /// removal twice.
    ///
    /// 🔴 Pressing Uninstall under MOD LOADER and being asked "also remove the mod loader?" reads
    /// as the tool not having noticed. What is implicit is what was clicked; what has to be asked
    /// is everything else. So the two entry points swap which half is settled and which is offered.
    ///
    /// ⚠ From the loader, removing the mod is **not optional**: a plugin whose loader is gone is a
    /// file no program will ever read again, and leaving it behind would report success over a
    /// game left half undone. The box is shown ticked and disabled, so the fact is stated rather
    /// than silently applied.
    /// </param>
    /// <summary>
    /// Takes this game's translation out of the way so another can be started.
    ///
    /// ⚠ **Set aside, never deleted.** The folder it goes to is the one every replaced translation
    /// already uses, and the button beside this one brings it back. A removal nobody can undo would
    /// be a strange thing to offer for "I want to try something else".
    ///
    /// ⚠ What is at stake is stated as a FACT, not as "are you sure": lines that were never
    /// published exist nowhere else, and the person deciding needs the number.
    /// </summary>
    private async Task RemoveTranslationAsync(GameReport report, LoaderDescriptor? descriptor)
    {
        if (descriptor is null) return;

        var lines = report.LocalTranslation?.EntryCount ?? 0;
        var mine = _lineages.For(report.LocalTranslation?.Uuid);

        // Three situations, and the difference is what somebody stands to lose. Published work
        // comes back with its role; unpublished work comes back only from the copy set aside.
        var stake = mine is not null
            ? $"It is published under your account ({(mine.IsMain ? "Main" : "branch")}), so you "
              + "can download it again at any time."
            : report.MatchingOnline is not null
                ? "It is published on UGT Website and can be downloaded again."
                : "It has never been published: the backup made now will be the only copy.";

        var unpublished = Unpublished(report);
        var changed = unpublished is int differing
            ? $" {Composition.Amount(differing, "line", "lines")} changed since the last sync."
            : "";

        // ⚠ The way back is named by the button that holds it, "Backups…" on this card ("Restore
        // local" was its name before the Backups window replaced it).
        if (!await ConfirmAsync($"Remove the local translation from {report.Game.Name}?",
                $"{Composition.Amount(lines, "line", "lines")} will be removed from the game.{changed} {stake}"
                + Environment.NewLine + Environment.NewLine
                + $"It is backed up first (the last {TranslationInstaller.BackupsKept} automatic "
                + "backups are kept). Use Backups to restore it.",
                "Remove")) return;

        Working($"Removing the translation from {report.Game.Name}...");

        try
        {
            // Off this thread: the file is backed up before it moves, and a large one took the
            // window with it.
            var done = await Task.Run(() => new TranslationInstaller(_platform).Remove(report.Game, descriptor));

            if (!done.Written)
            {
                Work.Finish(false, "Nothing was removed");
                await MessageAsync("Nothing was removed", done.Failure ?? "The file could not be moved.");
                return;
            }
        }
        finally
        {
            WorkEnded();
        }

        await ShowSelectedAsync();
    }

    /// <summary>Puts a set-aside translation back, choosing between them when there are several.</summary>
    /// <summary>
    /// This translation as it stood at earlier moments, in one window.
    ///
    /// 🔴 **The same two lists the mod shows, in the same words.** They do not live equally long —
    /// an automatic copy ages out on its own, a saved one stays until somebody removes it — and
    /// two rows that look alike but do not survive alike is how people lose what they thought was
    /// kept. Everything said here comes from Backups; only the drawing belongs to this window.
    ///
    /// ⚠ Every act refuses while the game is running, like every write on this card: the mod
    /// rewrites the file from memory on its own timer, so a copy put back now simply disappears.
    /// </summary>
    /// <summary>
    /// Opens this game's translation history.
    ///
    /// ⚠ The window is its own class, built like Settings and Mod defaults — see BackupsWindow.
    /// It lived here as a hand-made dialog for a while and read as a different program: same
    /// product, another designer.
    /// </summary>
    /// <summary>The Backups window while it is open, told when its game starts or stops (the sweep).</summary>
    private (GameInstall Game, BackupsWindow Window)? _openBackups;

    private async Task ShowBackupsAsync(GameReport report, LoaderDescriptor descriptor)
    {
        var window = new BackupsWindow(report.Game, descriptor, _platform, _running.IsRunning(report.Game));
        _openBackups = (report.Game, window);
        try { await window.ShowDialog(this); }
        finally { _openBackups = null; }

        // Only when something was written. The card behind shows the line count and the sync
        // verdict, and a restore moves both — but redrawing it for a window somebody merely
        // looked at is work nobody asked for.
        if (window.Touched) await RereadAsync(report.Game, redraw: true);

        await ShowSelectedAsync();
    }

    private async Task RunUninstallAsync(GameReport report, bool fromLoaderSection = false)
    {
        var engine = new UninstallEngine(_platform, _catalog);
        var available = engine.Available(report.Game);
        var foreign = engine.ForeignMods(report.Game);

        var loaderName = report.InstalledLoader?.Display ?? "the mod loader";

        var loaderBox = new CheckBox
        {
            Content = fromLoaderSection
                ? $"Remove {loaderName}"
                : $"Also remove {loaderName}",
            IsEnabled = available.RemoveLoader && !fromLoaderSection,
            IsChecked = fromLoaderSection && available.RemoveLoader,
        };

        var modBox = new CheckBox
        {
            Content = "Also remove UGT Mod",
            IsEnabled = false,
            IsChecked = true,
            IsVisible = fromLoaderSection,
        };
        ToolTip.SetTip(modBox, $"Required: without {loaderName}, UGT Mod cannot run.");

        // Off by default, and deliberately worded so nobody deletes months of work by reflex.
        var dataBox = new CheckBox
        {
            Content = "Also remove settings and translations (backed up first)",
            IsChecked = false,
        };

        var content = new StackPanel { Spacing = 10 };

        // ⚠ Says what goes, not what the tool is about to do to a "plugin". The previous wording —
        // "The plugin will be removed. Files you changed since installing are left alone." —
        // promised something the box below contradicts the moment it is ticked.
        content.Children.Add(new TextBlock
        {
            Text = fromLoaderSection
                ? $"{loaderName} and UGT Mod will be removed. Nothing else in this game is "
                  + "changed, and files you edited since installing are kept."
                : "UGT Mod will be removed. Nothing else in this game is changed, and files you "
                  + "edited since installing are kept.",
            TextWrapping = TextWrapping.Wrap,
        });

        // Order follows the gesture: what is settled first, what is offered after. Reversing it
        // between the two entry points is what made the same screen read as two different ones.
        if (fromLoaderSection)
        {
            content.Children.Add(loaderBox);
            content.Children.Add(modBox);
        }
        else
        {
            content.Children.Add(loaderBox);
        }

        // ⑤ Ticking a box shows what it takes, the same way the data box opens its list. A count
        // and a couple of names is enough here: these are the loader's own files, all written by
        // us, and nobody is going to keep three of twenty-two.
        var loaderFiles = ReceiptStore.Read(report.Game.Path)?.Loader?.Files ?? new();
        if (loaderFiles.Count > 0)
        {
            var names = loaderFiles.Take(3).Select(f => f.Path.Replace('\\', '/'));
            var loaderSummary = new TextBlock
            {
                Text = $"{Composition.Amount(loaderFiles.Count, "file", "files")}: {string.Join(", ", names)}"
                     + (loaderFiles.Count > 3 ? $", and {loaderFiles.Count - 3} more" : ""),
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("TextMuted"),
                Margin = new Avalonia.Thickness(24, -4, 0, 0),
                IsVisible = loaderBox.IsChecked == true,
            };

            loaderBox.IsCheckedChanged += (_, _) => loaderSummary.IsVisible = loaderBox.IsChecked == true;
            content.Children.Add(loaderSummary);
        }

        // ⚠ Named, right under the box they refuse. A greyed control with the reason in a tooltip
        // is a reason nobody reads — and "other mods still use it" without saying WHICH reads as
        // an excuse. This is also the answer to "what did it find?", asked by the person who is
        // certain there is nothing else in that game.
        if (foreign.Count > 0)
        {
            content.Children.Add(new TextBlock
            {
                Text = $"{loaderName} stays: {Composition.Amount(foreign.Count, "other mod", "other mods")} {(foreign.Count == 1 ? "needs" : "need")} it ("
                     + string.Join(", ", foreign.Take(6))
                     + (foreign.Count > 6 ? $", and {foreign.Count - 6} more" : "")
                     + "). They are not changed.",
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("StatusWarning"),
                Margin = new Avalonia.Thickness(24, -4, 0, 0),
            });
        }
        else if (!available.RemoveLoader)
        {
            content.Children.Add(new TextBlock
            {
                Text = $"{loaderName} stays: it was in this game before UGT Manager, so UGT Manager "
                     + "does not remove it.",
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("TextMuted"),
                Margin = new Avalonia.Thickness(24, -4, 0, 0),
            });
        }

        content.Children.Add(dataBox);

        // The list appears once somebody asks for it, and everything in it starts ticked. Ticking
        // the box above IS the decision to remove the data; the list exists to take part of it
        // back - a font pack, an old backup - not to make somebody assemble a deletion from
        // nothing. Hidden until then, because most uninstalls never open it.
        var picker = UserDataPicker(report);
        if (picker is not null)
        {
            content.Children.Add(picker.View);
            picker.View.IsVisible = false;
            dataBox.IsCheckedChanged += (_, _) => picker.View.IsVisible = dataBox.IsChecked == true;
        }

        // ② The title NAMES what goes. "Uninstall from All Will Fall?" left the reader to supply
        // the object of the sentence, on the one screen where being wrong about it costs files.
        var title = fromLoaderSection
            ? $"Uninstall the mod loader from {report.Game.Name}"
            : $"Uninstall UGT Mod from {report.Game.Name}";

        if (!await ConfirmAsync(title, content, "Uninstall")) return;

        var chosenData = dataBox.IsChecked == true ? picker?.Chosen() : null;

        // Asked again, and only here: everything above was a form. This is the last moment before
        // files leave the disk, and the sentence NAMES what goes rather than asking "are you
        // sure" - somebody told "12 files, including your translation" can decide; somebody asked
        // "are you sure" can only guess.
        if (dataBox.IsChecked == true && chosenData is { Count: > 0 })
        {
            // 🔴 **Two different acts behind one tick, and the sentence has to say which one.**
            // Leaving the backups alone means the translation is backed up one last time and the
            // history stays with the game; ticking them too means nothing survives at all. Told
            // "a copy is kept aside first" in both cases — which is what this said — somebody
            // erasing everything read a reassurance that was false for them.
            var history = chosenData.Count(UserDataInventory.IsBackup);

            var summary = history == 0
                ? $"{Composition.Amount(chosenData.Count, "file", "files")} will be deleted from {report.Game.Name}, "
                  + "including lines captured in the game and never uploaded.\n\nThe translation is "
                  + $"backed up one last time first. This game's {Backups.ScreenTitle.ToLowerInvariant()} "
                  + "are kept."
                : $"{Composition.Amount(chosenData.Count, "file", "files")} will be deleted from {report.Game.Name}, "
                  + $"including {Composition.Amount(history, "backup file", "backup files")} and lines captured in the "
                  + "game and never uploaded.\n\nNo backup is kept. This cannot be undone.";

            if (!await ConfirmAsync("Delete this game's data?", summary, "Delete")) return;
        }

        // Read off the boxes HERE, on this thread: the work below runs elsewhere and must not reach
        // back into controls.
        var choice = new UninstallChoice(
            RemovePlugin: true,
            RemoveLoader: loaderBox.IsChecked == true,
            RemoveUserData: dataBox.IsChecked == true,
            UserDataFiles: chosenData);

        Working(choice.RemoveLoader
            ? $"Removing the mod loader and UGT Mod from {report.Game.Name}..."
            : $"Removing UGT Mod from {report.Game.Name}...");

        engine.Status += OnEngineStatus;

        try
        {
            // Off this thread: an uninstall deletes a loader's whole tree and may back a
            // translation up first — long enough to freeze the window when it ran here.
            var outcome = await Task.Run(() => engine.Apply(report.Game, choice));
            Work.Finish(true, "Done");

            var message = outcome.Message;
            if (outcome.Kept.Count > 0)
                message += Environment.NewLine + Environment.NewLine + "Left in place:" +
                           Environment.NewLine + string.Join(Environment.NewLine, outcome.Kept.Select(k => "• " + k));
            // ⚠ Names the place somebody can act from, not a folder on disk. A path is an
            // instruction to open a file manager; "Backups" is a button they have already seen on
            // this card.
            if (outcome.LastBackupTaken)
                message += Environment.NewLine + Environment.NewLine +
                           "The translation was backed up one last time, with its fonts and images. "
                           + "Find it in Backups.";

            await MessageAsync("Uninstalled", message);
        }
        finally
        {
            engine.Status -= OnEngineStatus;
            WorkEnded();
        }

        await ShowSelectedAsync();
    }

    /// <summary>
    /// Writes back the files this game had before we replaced them.
    ///
    /// ⚠ Named in the confirmation, not counted. "Put back 23 files?" answers nothing — what the
    /// reader needs is what comes back and what it means, which is almost always a mod loader
    /// reappearing where they may have just removed one.
    /// </summary>
    private async Task RunPutBackAsync(GameReport report)
    {
        // ⚠ The same list the button counted: what is MISSING, never what is stored.
        var aside = UninstallEngine.RestorableFiles(report.Game);
        if (aside.Count == 0)
        {
            await MessageAsync("Nothing to restore",
                "Every file this game had before is already in place.");
            return;
        }

        var shown = string.Join(Environment.NewLine, aside.Take(12).Select(f => "• " + f));
        if (aside.Count > 12) shown += Environment.NewLine + $"• …and {aside.Count - 12} more";

        // ⚠ "Nothing is deleted" first, in its own sentence. A confirmation naming two hundred
        // files invites exactly one question — what am I about to lose — and the answer is
        // nothing: this only fills the gaps its own uninstall left.
        //
        // The dialog says "Restore" because the button that opens it says "Restore files (N)":
        // it used to say "Put back", a second verb for the same act one click later.
        var body = "Nothing is deleted. UGT Manager replaced these files, and they are missing from "
                 + $"{report.Game.Name} now. Restoring them brings back the mod loader they belong to, "
                 + "and it will be detected again."
                 + Environment.NewLine + Environment.NewLine + shown
                 + Environment.NewLine + Environment.NewLine
                 + "Files already in place are not changed.";

        if (!await ConfirmAsync($"Restore the files {report.Game.Name} had before?", body, "Restore"))
            return;

        Working($"Restoring the files {report.Game.Name} had before...");

        try
        {
            // Off this thread: a mod loader's worth of files, written back one by one.
            var outcome = await Task.Run(() =>
                new UninstallEngine(_platform, _catalog).PutBackWhatWasHere(report.Game));
            Work.Finish(true, "Done");

            var message = outcome.Message;
            if (outcome.PutBack.Count > 0)
                message += Environment.NewLine + Environment.NewLine +
                           string.Join(Environment.NewLine, outcome.PutBack.Select(f => "• " + f));

            await MessageAsync("Files restored", message);
        }
        finally
        {
            WorkEnded();
        }

        await ShowSelectedAsync();
    }

    /// <summary>The list, and a way to read back what stayed ticked.</summary>
    private sealed record DataPicker(Control View, Func<IReadOnlyList<string>> Chosen);

    /// <summary>
    /// Every file the mod wrote into this game, grouped, each with its own tick.
    ///
    /// Groups rather than a flat list, because "my data" is several things with nothing in common:
    /// a translation may be work nobody else has, fonts rebuild themselves in seconds, a config is
    /// two minutes of settings. One tick for all three made somebody choose between keeping a
    /// stale config and losing months of captured lines.
    ///
    /// A group tick reflects its files rather than only driving them: untick one file and the
    /// group shows a partial state, which is what says at a glance that a collapsed section is no
    /// longer "everything".
    /// </summary>
    private DataPicker? UserDataPicker(GameReport report)
    {
        var descriptor = InstalledDescriptor(report);
        if (descriptor is null) return null;

        var groups = UserDataInventory.Scan(report.Game.Path, descriptor);
        if (groups.Count == 0) return null;

        var boxes = new List<CheckBox>();
        var panel = new StackPanel { Spacing = 6 };

        foreach (var group in groups)
        {
            var files = new StackPanel { Spacing = 2, Margin = new Avalonia.Thickness(22, 4, 0, 0) };
            var groupBoxes = new List<CheckBox>();

            foreach (var item in group.Items)
            {
                // 🔴 **Everything starts ticked EXCEPT the translation's history.** The box that
                // opens this list reads "(a copy is kept aside)", and that sentence is only true
                // while the backups stay: ticked, RemoveUserData sees the history in the list, takes
                // no last backup, and deletes it — so the promise was undone by the default sitting
                // underneath it, inside a section that opens collapsed.
                //
                // ⚠ Asked of UserDataInventory rather than judged from the group label: the same
                // question is asked in three places, and two spellings of it would disagree in the
                // direction that deletes.
                var box = new CheckBox
                {
                    IsChecked = !UserDataInventory.IsBackup(item.RelativePath),
                    Tag = item.RelativePath,
                    Content = new TextBlock
                    {
                        // Red says "this leaves the disk", which a list of paths does not.
                        Text = $"{item.RelativePath}   {UserDataInventory.Describe(item.Bytes)}",
                        FontSize = 11,
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = Brush("StatusError"),
                    },
                };

                groupBoxes.Add(box);
                boxes.Add(box);
                files.Children.Add(box);
            }

            // Read from the files, never assumed: a group whose files start unticked must not show
            // a ticked header, or the section reads as "everything goes" while collapsed.
            var startingTicks = groupBoxes.Count(b => b.IsChecked == true);

            var header = new CheckBox
            {
                IsChecked = startingTicks == groupBoxes.Count ? true
                          : startingTicks == 0 ? false
                          : null,
                IsThreeState = true,
                Content = new TextBlock
                {
                    Text = $"{group.Label} - {Composition.Amount(group.Items.Count, "file", "files")}, "
                         + UserDataInventory.Describe(group.Bytes),
                    FontSize = 12,
                    FontWeight = FontWeight.SemiBold,
                },
            };

            var settling = false;

            header.IsCheckedChanged += (_, _) =>
            {
                // Null is how a mixed state is DISPLAYED, never a command: driving the files from
                // it would wipe the very selection that produced it.
                if (settling || header.IsChecked is null) return;

                foreach (var box in groupBoxes) box.IsChecked = header.IsChecked;
            };

            foreach (var box in groupBoxes)
            {
                box.IsCheckedChanged += (_, _) =>
                {
                    settling = true;

                    var ticked = groupBoxes.Count(b => b.IsChecked == true);
                    header.IsChecked = ticked == groupBoxes.Count ? true
                                     : ticked == 0 ? false
                                     : null;

                    settling = false;
                };
            }

            var body = new StackPanel { Spacing = 0 };
            body.Children.Add(new TextBlock
            {
                Text = group.Consequence,
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Avalonia.Thickness(22, 0, 0, 0),
                Foreground = Brush("TextMuted"),
            });
            body.Children.Add(files);

            panel.Children.Add(new Expander
            {
                Header = header,
                Content = body,

                // Open on what cannot be got back, closed on what rebuilds itself: the one thing
                // somebody must actually look at should not need a click to be seen.
                IsExpanded = group.Label is "Translation" or "Replacement images",
                HorizontalAlignment = HorizontalAlignment.Stretch,
            });
        }

        // The card surface, not a bare outline: inside a themed dialog an unfilled rectangle
        // reads as a control that failed to render.
        var view = new Border
        {
            Background = Brush("SurfaceCard"),
            BorderBrush = Brush("BorderSubtle"),
            BorderThickness = new Avalonia.Thickness(1),
            CornerRadius = new Avalonia.CornerRadius(8),
            Padding = new Avalonia.Thickness(14, 12),
            Child = new ScrollViewer { MaxHeight = 260, Content = panel },
        };

        return new DataPicker(view,
            () => boxes.Where(b => b.IsChecked == true)
                       .Select(b => (string)b.Tag!)
                       .ToList());
    }

    private void OnEngineStatus(string message) =>
        Dispatcher.UIThread.Post(() => Status(message));

    // ---------------------------------------------------------------- chrome

    /// <summary>
    /// ⚠ IsIndeterminate is turned off as well as hidden, and that is not tidiness.
    ///
    /// An indeterminate progress bar is an animation, and an animation whose control is merely
    /// invisible goes on running: its clock keeps ticking, the layout keeps being invalidated, and
    /// the window keeps redrawing for something nobody can see. Measured on a window sitting idle
    /// with nothing happening — eighteen per cent of a core, for a four-pixel stripe that was not
    /// on screen. This is a program somebody is invited to leave open.
    /// </summary>
    private void Busy(bool busy, string message)
    {
        BusyBar.IsVisible = busy;
        BusyBar.IsIndeterminate = busy;
        Status(message);
    }

    /// <summary>
    /// Darkens the window over an act that writes into a game, the gear turning under
    /// <paramref name="caption"/> — and <paramref name="steps"/> listed when the act has several.
    ///
    /// 🔴 **Only for acts whose work runs OFF this thread.** The veil is drawn by the thread the
    /// work would otherwise hold, so a write left on it would put the veil up and freeze the
    /// window before it is ever painted — the very defect this replaces. Every caller wraps its
    /// file work in Task.Run; the engines' own awaits are not enough, since an archive already in
    /// the cache completes without ever yielding.
    ///
    /// Always paired with <see cref="WorkEnded"/>, in a finally.
    /// </summary>
    private void Working(string caption, IEnumerable<string>? steps = null)
    {
        // Status first: under a veil already up it would become the gear's second line and repeat
        // the caption right above it.
        Status(caption);
        Work.Show(caption, steps);
    }

    /// <summary>Takes the veil down and gives the window back.</summary>
    private void WorkEnded()
    {
        Work.Hide();
        Status("Ready.");
    }

    /// <summary>A step's words as a line of its own — the one-click writes them to follow a colon.</summary>
    private static string AsLine(string step) =>
        step.Length == 0 ? step : char.ToUpperInvariant(step[0]) + step[1..];

    private void Status(string message)
    {
        StatusText.Text = message;

        // The line under the veil's gear, while it is up: somebody watching the middle of a
        // darkened window has no reason to look at the status bar under it.
        if (Work.IsShown) Work.Report(message);

        // ⚠ Mirrored into the scanning panel while it is up, rather than each phase of the scan
        // setting the two separately. The status bar is at the far bottom of a wide window and the
        // gear is in the middle of it: somebody watching the mark has no reason to be looking
        // anywhere else, and a step reported only down there is a step they do not see.
        //
        // Wired here so a phase added later is carried without anybody remembering to. The field is
        // null the rest of the time, which is what keeps this from reaching any other screen.
        if (_scanGear is not null) _scanGear.Detail = message;
    }

    private Task<bool> ConfirmAsync(string title, string body, string confirmLabel,
                                    string? declineLabel = null, IReadOnlyList<CheckBox>? acceptances = null) =>
        ConfirmAsync(title, new TextBlock { Text = body, TextWrapping = TextWrapping.Wrap },
                     confirmLabel, declineLabel, acceptances);

    /// <summary>
    /// The two boxes a confirmation asks to be ticked the first time files come from outside this
    /// tool — Unity's server, another game — hidden until shown by the caller. Once accepted, the
    /// notice is read (LocalCopies.RecordNoticesRead) and neither box is asked again; Settings can
    /// bring them back.
    /// </summary>
    private static (CheckBox Unity, CheckBox LocalCopy) AcceptanceBoxes() =>
    (
        Acceptance("I understand these files are downloaded from Unity's server, under Unity's terms."),
        Acceptance("I understand these files are copied from another game, and UnityGameTranslator is not responsible for them.")
    );

    private static CheckBox Acceptance(string text) => new()
    {
        Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
        FontSize = 12,
        IsVisible = false,
    };

    /// <summary>
    /// A modal confirmation. Written by hand rather than pulled from a dialog package: one
    /// window type is not worth a dependency that would also have to be kept current.
    /// </summary>
    /// <param name="declineLabel">
    /// What saying no DOES, when it does something. Null keeps "Cancel", which is right whenever
    /// declining leaves the world as it was.
    ///
    /// 🔴 **It is not always a cancellation.** Asked after a translation is already installed —
    /// "point the game at English?" — declining does not undo anything: it keeps the game on the
    /// language it had, and leaves the file that was just written unused. "Cancel" told somebody
    /// they were calling something off, and the one question they asked out loud was what it would
    /// actually do.
    /// </param>
    /// <param name="acceptances">
    /// Boxes to tick before the confirm button lights — the first time files come from Unity's server
    /// or from another game (AcceptanceBoxes). Only the VISIBLE ones count: the one-click shows or
    /// hides them as its source pickers change.
    /// </param>
    private async Task<bool> ConfirmAsync(string title, Control body, string confirmLabel,
                                          string? declineLabel = null, IReadOnlyList<CheckBox>? acceptances = null)
    {
        var result = false;

        // ⚠ Dressed like ConfirmationWindow, because it IS the same act asked in a richer form —
        // and it was not. This one built a bare Window: no surface from the theme, no title inside
        // the content, no primary button. So the plainest questions in this app arrived themed and
        // the most consequential one — "uninstall from this game", with a list of files about to
        // be deleted — arrived looking like a debug dialog.
        var confirm = new Button { Content = confirmLabel, Classes = { "primary" } };

        // IsCancel AND IsDefault on Cancel, exactly as ConfirmationWindow argues: Escape closes
        // it, Enter closes it, and the destructive answer is only ever reached by aiming at it.
        // This dialog had Enter on the confirm button, so the two paths to the same decision
        // disagreed on what a reflex keypress means.
        var cancel = new Button { Content = declineLabel ?? "Cancel", IsCancel = true, IsDefault = true };

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            Children = { cancel, confirm },
        };

        var layout = new StackPanel { Spacing = 14, Margin = new Avalonia.Thickness(24) };

        layout.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 15,
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush("TextPrimary"),
        });

        layout.Children.Add(body);

        // 🔴 **Ticked before the button lights, and the button says why it is grey** (user's
        // decision, 2026-09-22). Greyed without a reason is a dead end; the tooltip names it.
        if (acceptances is { Count: > 0 })
        {
            foreach (var box in acceptances) layout.Children.Add(box);

            void Refresh() => confirm.IsEnabled = acceptances.Where(b => b.IsVisible).All(b => b.IsChecked == true);

            foreach (var box in acceptances)
            {
                box.IsCheckedChanged += (_, _) => Refresh();
                box.PropertyChanged += (_, e) => { if (e.Property == Visual.IsVisibleProperty) Refresh(); };
            }

            ToolTip.SetShowOnDisabled(confirm, true);
            ToolTip.SetTip(confirm, "Tick the box to agree first.");
            Refresh();
        }

        layout.Children.Add(buttons);

        var dialog = new Window
        {
            Title = title,
            Width = 560,
            SizeToContent = SizeToContent.Height,
            MinHeight = 200,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Brush("SurfaceBase"),
            Content = new ScrollViewer { Content = layout },
        };

        confirm.Click += (_, _) => { result = true; dialog.Close(); };
        cancel.Click += (_, _) => dialog.Close();

        await dialog.ShowDialog(this);
        return result;
    }

    private async Task MessageAsync(string title, string body)
    {
        var ok = new Button
        {
            Content = "Close",
            IsDefault = true,
            IsCancel = true,
            Classes = { "primary" },
            HorizontalAlignment = HorizontalAlignment.Right,
        };

        var layout = new StackPanel { Spacing = 14, Margin = new Avalonia.Thickness(24) };

        layout.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 15,
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush("TextPrimary"),
        });

        layout.Children.Add(new TextBlock
        {
            Text = body,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush("TextSecondary"),
        });

        layout.Children.Add(ok);

        var dialog = new Window
        {
            Title = title,
            Width = 560,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Brush("SurfaceBase"),
            Content = new ScrollViewer { Content = layout },
        };

        ok.Click += (_, _) => dialog.Close();
        await dialog.ShowDialog(this);
    }
}
