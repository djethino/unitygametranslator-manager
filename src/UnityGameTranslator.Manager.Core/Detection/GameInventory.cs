using UnityGameTranslator.Manager.Core.Api;
using UnityGameTranslator.Manager.Core.Catalog;
using UnityGameTranslator.Manager.Core.Install;
using UnityGameTranslator.Manager.Core.Model;
using UnityGameTranslator.Manager.Core.Platform;
using UnityGameTranslator.Manager.Core.Update;

namespace UnityGameTranslator.Manager.Core.Detection;

/// <summary>
/// The one entry point that turns "a machine" into "here are your games and what I would do
/// with each of them".
///
/// Everything above this — CLI today, GUI tomorrow — only renders what this produces. Keeping
/// the decisions here rather than in the front-end is what lets the CLI be a real test harness
/// for the GUI instead of a separate, slightly different implementation.
/// </summary>
public sealed class GameInventory
{
    private readonly IPlatform _platform;
    private readonly LoaderCatalogDocument _catalog;
    private readonly CatalogApiClient? _api;

    /// <summary>
    /// The account this tool is signed in as, when it is — sent with the community search ONLY so
    /// the answer can carry this account's own vote on each translation.
    ///
    /// ⚠ Not permission: the listing is public and identical without it. Without it the arrows on
    /// the game card cannot show what somebody already chose, so a second click withdraws the vote
    /// they meant to confirm.
    /// </summary>
    private readonly string? _apiToken;

    public GameInventory(IPlatform platform, LoaderCatalogDocument catalog, CatalogApiClient? api = null,
                         string? apiToken = null)
    {
        _platform = platform;
        _catalog = catalog;
        _api = api;
        _apiToken = apiToken;
        Folders = new CustomFolders(platform);
        Overrides = new GameOverrides(platform);
        _settings = new Settings.SettingsStore(platform).Current;

        // What each game lacks, remembered between launches (RuntimeNeedsMemory) — one per
        // machine, so the first inventory built sets it and the others share it.
        RuntimeLibraries.Memory ??= new RuntimeNeedsMemory(platform.UserDataDirectory);
    }

    /// <summary>
    /// This machine's settings, read once when the inventory is built.
    ///
    /// 🔴 **It used to be read inside <see cref="ResolveDescriptor"/>, on every call.** Constructing
    /// a SettingsStore deserialises a file and stamps the device id — negligible while only a game's
    /// card built reports, and quadratic once the game LIST started building one per game every time
    /// a community lookup came back. Forty games and forty answers is sixteen hundred reports, each
    /// reading that file, on the interface thread.
    ///
    /// ⚠ Read once per inventory, and the inventory is rebuilt whenever the settings change — that
    /// is what BuildInventory is for, and it is already how Channel and BepInEx6Channel behave.
    /// </summary>
    private readonly InstallerSettings _settings;

    /// <summary>What the user told us about games we could not read on our own.</summary>
    public GameOverrides Overrides { get; } = null!;

    /// <summary>The folders the user added by hand. Exposed so they can be shown and removed.</summary>
    public CustomFolders Folders { get; } = null!;

    /// <summary>
    /// Where the signed-in account stands in the lineages it takes part in.
    ///
    /// Set by whoever owns the session — the window — and left null everywhere else: the CLI and
    /// the install engine have no account, and a report simply says nothing about roles rather
    /// than carrying a second, quieter way of being signed in.
    /// </summary>
    public AccountLineages? Lineages { get; set; }

    /// <summary>
    /// Where the newest published plugin build is looked up. Null leaves every report silent
    /// about plugin versions rather than guessing — the CLI's offline paths and the install
    /// engine's own throwaway inventory have no business reaching the network.
    ///
    /// Shared on purpose: one lookup answers for every game on the machine.
    /// </summary>
    public PluginReleases? Releases { get; set; }

    /// <summary>
    /// What the community lookup has already answered, for reports built without asking again.
    ///
    /// 🔴 **This is what let the second report builder go.** The game list used to build its own
    /// GameReport — nine fields out of twenty-three — because the real one had no way to answer
    /// about the community without making a request per game, and a list of forty games cannot make
    /// forty requests every time a row is redrawn. So the list grew a parallel builder that read
    /// this cache directly, and every field added to the real one afterwards had to be copied into
    /// it by hand. Three defects were that copy being forgotten: a loader tag, the sync verdict, and
    /// the mod update, each visible on a game's card and on no row.
    ///
    /// ⚠ Set by whoever owns the session — the window — and left null everywhere else. That is the
    /// point rather than an omission: the CLI must keep answering exactly as it does today, so
    /// `--offline` there still means a report that says nothing about the community rather than one
    /// quietly served from a file on disk.
    ///
    /// ⚠ Peeked, never refreshed from here. Filling it is the sweep's business; this only reads
    /// what already arrived.
    /// </summary>
    public OnlineCatalogCache? Online { get; set; }

    /// <summary>
    /// Which channel the version comparison is made against. It is a setting about the person,
    /// held by whoever owns the session — asking for betas and then being told a stable build is
    /// the newest one would contradict the choice on the settings screen.
    /// </summary>
    public ReleaseChannel Channel { get; set; } = ReleaseChannel.Stable;

    /// <summary>
    /// Which BepInEx 6 stream the person asked for — "be" or "github".
    ///
    /// 🔴 Needed to answer "is there a newer loader?" at all. The catalogue's own `version` is a
    /// PINNED fallback, months old by design; what the tool would actually install is whatever
    /// <see cref="LoaderBuildResolver"/> resolved for this channel. Comparing against the pin told
    /// somebody they were up to date while the picker beside it offered a newer build.
    /// </summary>
    public string? BepInEx6Channel { get; set; }

    /// <summary>
    /// Every Unity game we can find: Steam first because it is the richest source, then the
    /// launcher defaults, then the folders the user added themselves.
    /// </summary>
    /// <summary>
    /// Where the sweep has got to, so a screen can say so. Null when nobody is listening.
    ///
    /// ⚠ Raised on the scanning thread, so a listener that touches controls has to post. The one
    /// listener there is does exactly that.
    /// </summary>
    public Action<string>? Report { get; set; }

    public List<GameInstall> ScanAll()
    {
        var games = new List<GameInstall>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(GameInstall game)
        {
            // The same folder reached through a link is the same game (RealPath).
            if (seen.Add(RealPath.Of(game.Path))) games.Add(game);
        }

        // 🔴 **The two libraries are swept at once.** They are independent walks of different
        // folders and they ran one after the other, so the wait was the sum of them — ten seconds
        // of an empty window on a machine with a large Steam library and a large Epic one.
        //
        // ⚠ Collected into lists first and merged here, on this thread. Add() writes a list and a
        // set that are not thread-safe, and "the scan is faster now" is not worth a collection
        // corrupting once a fortnight.
        var steam = Task.Run(() => new SteamScanner(_platform).Scan().ToList());
        var stores = Task.Run(() => new StoreScanner(_platform).Scan().ToList());

        Task.WaitAll(steam, stores);

        Report?.Invoke("Steam");
        foreach (var game in steam.Result) Add(game);

        Report?.Invoke("other stores");
        foreach (var game in stores.Result) Add(game);

        if (Folders.All.Count > 0) Report?.Invoke("your own folders");

        foreach (var folder in Folders.All)
        {
            if (Folders.IsMissing(folder)) continue; // reported elsewhere, not silently dropped
            foreach (var game in StoreScanner.ScanFolder(folder, GameStore.Manual))
                Add(game);
        }

        // 🔴 **Every game judged at once, in parallel, once all are found** (2026-09-21). Judging
        // reads what a game lacks out of its DLLs — a metadata parse per game, some six seconds for
        // forty Mono games one after the other, against 0.6 s for the whole scan before. The games
        // are independent and every memory behind the reading is thread-safe.
        Report?.Invoke("what each game needs");
        Parallel.ForEach(games, game => ModdabilityProbe.Evaluate(game));

        // 🔴 **Looked at again once every game is known** (the user's remark, 2026-09-21). A game
        // refused because nothing on this computer seemed able to lend the .NET libraries is read
        // again with the full list — its build unreadable, so Unity's download was never an option.
        foreach (var game in games.Where(g => g.RuntimeLibraries is { CannotSupply: not null, Changeset: null }).ToList())
            ModdabilityProbe.Evaluate(game, games);

        // Applied after detection, never instead of it: we always read the files first, so a
        // stale answer about a game that has since been updated gets replaced by the truth.
        foreach (var game in games) Overrides.Apply(game);

        // What was read of each game, kept for the next launch — once, now that the parallel
        // reading is over (RuntimeNeedsMemory).
        RuntimeLibraries.Memory?.Save();

        _known = games;
        return games;
    }

    private List<GameInstall>? _known;

    /// <summary>
    /// Works out, ahead of any click, where each game lacking libraries would take them from.
    ///
    /// 🔴 **Measured 2026-09-21: 3 to 4 seconds on the first card of such a game** — reading the
    /// editors, other games' libraries and players, and checking signatures — against a few
    /// milliseconds for everything else on the card. The answers are memorised by the sources
    /// themselves, so doing it once after the scan makes every card open at once. Disk only:
    /// nothing here asks the network. Call it off the interface thread.
    /// </summary>
    public void WarmRuntimeLibrarySources()
    {
        var games = KnownGames();
        var online = !Offline && Install.LocalCopies.NetworkAvailable();

        // Half the cores: this runs while the window is being used, and must never be what makes it
        // stutter — measured 6 s for the whole machine, against clicks that no longer wait at all.
        var gentle = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) };

        Parallel.ForEach(games.Where(g => g.RuntimeLibraries is not null), gentle, game =>
            Install.RuntimeLibrariesInstaller.StateOf(game, null, games, null, null, online).WarmSources());
    }

    /// <summary>
    /// This run was told to stay offline (`--offline`) — Unity's server is then not offered as a
    /// source, whatever the network says.
    /// </summary>
    public bool Offline { get; set; }

    /// <summary>
    /// The games of the last full scan — what a game lacking engine modules may take them from.
    ///
    /// ⚠ A report built without a scan first (the CLI naming one folder) scans once here, and only
    /// when a game actually needs this: every other report never asks.
    /// </summary>
    public IReadOnlyList<GameInstall> KnownGames() => _known ?? ScanAll();

    /// <summary>A list read only when walked — so that asking for it costs nothing until then.</summary>
    private static IEnumerable<GameInstall> Deferred(Func<IReadOnlyList<GameInstall>> list)
    {
        foreach (var game in list()) yield return game;
    }

    /// <summary>
    /// Probes one folder the user pointed at directly.
    ///
    /// ⚠ Looks below it as every other path does. Pointing at a folder whose game sits one level
    /// down used to answer "no Unity game found" about a folder the person was looking straight
    /// at — and this is the command people paste into an issue.
    ///
    /// ⚠ The first when a folder holds several: the person named this folder, and `scan` is what
    /// lists everything. It is still better than the nothing it answered before.
    /// </summary>
    public GameInstall? ScanFolder(string folder)
    {
        var game = UnityGameProbe.ProbeDeclaredFolder(folder, null, GameStore.Manual).FirstOrDefault();
        if (game is null) return null;

        ModdabilityProbe.Evaluate(game);
        Overrides.Apply(game);
        return game;
    }

    /// <summary>
    /// Everything known about one game WITHOUT asking anybody: the loader on disk, the local
    /// translation, what we would install and why, what stands in the way — and whatever the
    /// community lookup has already answered, when a cache was handed to <see cref="Online"/>.
    ///
    /// 🔴 **There is ONE report builder, and this is it.** The game list used to have its own,
    /// filling nine of this report's twenty-three fields, because a row cannot make a request per
    /// game and the real builder had no other way to answer about the community. Everything added
    /// here afterwards had to be copied into that one by hand — and three defects were that copy
    /// being forgotten, each one a fact the card showed and no row could:
    ///   · a newer loader, visible only on the selected game;
    ///   · the sync verdict, missing from every row;
    ///   · a mod update nobody heard about until they had clicked every game in their library.
    ///
    /// A fourth was worse than a copy forgotten: <see cref="GameReport.MyPosition"/> was never
    /// filled at all, so "contribution frozen", "the Main was removed" and "the Main's account is
    /// gone" had no path to a row — <see cref="SituationReader"/> reads them and the list could
    /// never produce them.
    ///
    /// ⚠ **Synchronous on purpose.** Not a convenience: it is what makes "the list may ask exactly
    /// what the card asks" true without a second code path. Everything here is a file read or a
    /// dictionary lookup, and the one expensive part — the content hash — is remembered against the
    /// file's stamp (see LocalTranslationProbe.ContentHashOf).
    /// </summary>
    public GameReport BuildReport(GameInstall game)
    {
        var report = new GameReport { Game = game };

        var t = ReportTimings.Mark();
        report.InstalledLoader = LoaderProbe.Detect(game.Path, _catalog);
        t = ReportTimings.Add(0, t);

        // ⚠ Read HERE rather than by each caller. Four places build a report, and a per-game
        // permission that one of them forgot to attach would be a game where the loader silently
        // goes back to being untouchable — the kind of gap nobody notices because the safe answer
        // is the one that stays.
        var preference = Preferences().Read(game.Path);
        // The answer held on the card first (LoaderPicks), so the update it permits is offered at once.
        report.LoaderAdopted = Install.LoaderPicks.AdoptFor(game.Path) ?? preference.AdoptLoader;
        t = ReportTimings.Add(1, t);

        // ⚠ The probe looks at files; only the receipt knows who put them there. Nothing was
        // filling this in, so DetectedLoader.InstalledByUs was false for EVERY game — including
        // the ones this tool had just set up. Two consequences, both reported as bugs: the card
        // said "it was here before you started using this tool" about a loader we had installed
        // ourselves minutes earlier, and ReadLoaderStanding refused to compare its version, so no
        // loader update was ever offered to anybody.
        //
        // The id is compared too: a receipt describing BepInEx says nothing about a MelonLoader
        // found on disk today.
        if (report.InstalledLoader is { } detected)
        {
            var receipt = ReceiptStore.Read(game.Path);

            detected.InstalledByUs = receipt?.Loader is { InstalledByUs: true } ours
                                     && string.Equals(ours.Id, detected.Id, StringComparison.OrdinalIgnoreCase);

            // Reconciled from the files: a game update (or Steam's "Verify files") puts the real
            // executable back over the start file, and the game then runs without the mod.
            if (receipt?.StartFile is { } start && NativeLaunch.IsBroken(game.Path, start))
            {
                report.Warnings.Add("The game was updated and now starts without its mod loader. "
                                    + "Update the game here to set it up again.");
            }
        }
        t = ReportTimings.Add(2, t);

        // ⚠ Reconciled from the files every time — see RuntimeLibrariesState for the three ways an
        // install of them is undone without a word.
        // The other games are asked for only when this one lacks something, and only when its
        // sources are worked out (lazily) — see KnownGames and RuntimeLibrariesState.Sources.
        report.RuntimeLibraries = Install.RuntimeLibrariesInstaller.StateOf(
            game, report.InstalledLoader,
            game.RuntimeLibraries is null ? Array.Empty<GameInstall>() : Deferred(KnownGames),
            // A pick made on the card this session, not yet acted on, before what an act settled.
            Install.SourcePicks.ModulesFor(game.Path) ?? preference.ModuleSource,
            Install.SourcePicks.LibrariesFor(game.Path) ?? preference.ClassLibrarySource,
            online: !Offline && Install.LocalCopies.NetworkAvailable(),
            cache: Install.ArchiveCache.For(_platform.UserDataDirectory));
        t = ReportTimings.Add(3, t);

        var descriptor = ResolveDescriptor(report, game);
        if (descriptor is not null)
        {
            report.LocalTranslation = LocalTranslationProbe.Read(game.Path, descriptor);
            t = ReportTimings.Add(4, t);
            report.InstalledPluginVersion = LocalTranslationProbe.ReadInstalledPluginVersion(game.Path, descriptor);
            report.PluginDirectory = descriptor.PluginDir;
            report.PluginInPlace = LocalTranslationProbe.IsPluginInPlace(game.Path, descriptor);
            report.StrayPluginDirectories = LocalTranslationProbe.FindStrayPlugins(game.Path, descriptor);
            report.PluginBuildId = ResolvePluginBuild(descriptor, game.Runtime);
            t = ReportTimings.Add(5, t);
            CollectRequirements(report, descriptor, game);
            t = ReportTimings.Add(6, t);

            report.TextsSeen = TextSystemsProbe.ReadSeen(game.Path, descriptor);
            report.SiteAccount = LocalTranslationProbe.ReadSiteAccount(game.Path, descriptor);
            report.ModReadsFormat = LocalTranslationProbe.ReadModFormat(game.Path, descriptor);
            report.ConfirmedGame = Install.GameConfigWriter.ReadGameChoice(game.Path, descriptor);
            report.DismissedNotices = LocalTranslationProbe.ReadDismissedNotices(game.Path, descriptor);
            report.LoaderStanding = ReadLoaderStanding(report);
            report.PluginStanding = HeldPluginStanding(report);
            t = ReportTimings.Add(7, t);
        }

        if (!game.IsModdable)
        {
            report.Blockers.Add(ModdabilityProbe.Explain(game));
        }

        // An override is a standing decision, not a one-off click. It keeps saying so on every
        // report: once forced, the game would otherwise read as perfectly ordinary, and nobody
        // would connect "the mod does nothing" back to the refusal they overruled weeks ago.
        if (game is { VerdictOverridden: true, OverriddenVerdict: { } overruled })
        {
            report.Warnings.Add(
                $"This game was refused, and the refusal was overridden. {ModdabilityProbe.OverrideCaveat(overruled)}");
        }

        if (game.RuntimeIsAssumed)
            report.Warnings.Add($"The runtime ({Describe(game.Runtime)}) was set by hand, not read from the game.");

        if (game.ArchitectureIsAssumed)
            report.Warnings.Add($"The architecture ({game.Architecture}) was set by hand, not read from the game.");

        // What the sweep already brought back for this game, when somebody handed us the cache.
        //
        // ⚠ Peek, never a request: this method promises to ask nobody, and a list of forty games
        // redraws far too often for anything else. An absent cache leaves the three properties
        // saying "not asked", which is a third answer and not "nothing published" — see
        // GameReport.OnlineChecked.
        if (Online?.Peek(game) is { } already)
        {
            report.OnlineTranslations = already;
            report.OnlineChecked = true;
            report.MatchingOnline = MatchingLineage(report);
        }

        // Deliberately outside the community lookup: whether this account leads or contributes to
        // the lineage of the local file is a fact about the account, and it holds even when the
        // catalog search failed or the game is not published anywhere.
        // ⚠ And BEFORE the sync verdict: on a branch, the verdict is read against this row.
        report.MyPosition = Lineages?.For(report.LocalTranslation?.Uuid);
        t = ReportTimings.Add(8, t);

        ApplySync(report, game, descriptor);
        ReportTimings.Add(9, t);

        return report;
    }

    /// <summary>
    /// The same report, plus what only the network can answer: today's published plugin build, and
    /// a community search made now rather than taken from the cache.
    ///
    /// ⚠ Everything a screen shows comes from <see cref="BuildReport"/>; this adds two answers and
    /// changes no rule. Anything worked out here that a row would also want belongs down there
    /// instead — that split is what stops the list and the card disagreeing.
    /// </summary>
    /// <param name="step">
    /// Told what is being read, as it is read — so a card that takes seconds says why, rather than
    /// sitting still (2026-09-21). A <see cref="Progress{T}"/> brings each step back to the caller's
    /// thread.
    /// </param>
    /// <summary>
    /// A game's translations on the site by name: the name Unity wrote first — the one the mod asks
    /// with and the site keeps as `unity_name` — then the name the list shows when that one finds
    /// nothing. The product name can be a short internal one ("wtl") the site never recorded; the
    /// shown name is the title a card is created under (user, 2026-10-05: "pourquoi utiliser ça
    /// alors qu'on a le bon ?").
    /// </summary>
    private async Task<IReadOnlyList<OnlineTranslation>> SearchByNamesAsync(GameReport report, GameInstall game, CancellationToken ct)
    {
        var first = game.ProductName ?? game.Name;
        var found = await _api!.SearchByNameAsync(first, apiToken: _apiToken, ct: ct).ConfigureAwait(false);
        report.NameAmbiguous = _api.LastNameAmbiguous;

        if (found.Count == 0 && !report.NameAmbiguous && _api.LastError is null
            && !string.IsNullOrWhiteSpace(game.Name)
            && !string.Equals(game.Name, first, StringComparison.OrdinalIgnoreCase))
        {
            found = await _api.SearchByNameAsync(game.Name, apiToken: _apiToken, ct: ct).ConfigureAwait(false);
            report.NameAmbiguous = _api.LastNameAmbiguous;
        }

        return found;
    }

    public async Task<GameReport> BuildReportAsync(GameInstall game, bool offline = false,
                                                   CancellationToken ct = default, IProgress<string>? step = null)
    {
        var report = BuildReport(game);

        // The card shows where the missing libraries would come from, and finding that out reads
        // other games and editors — seconds, on the first look. Done here, off the caller's thread,
        // so the window never waits on it (RuntimeLibrariesState.Sources). Usually already done:
        // see WarmRuntimeLibrarySources.
        if (report.RuntimeLibraries.Relevant)
        {
            step?.Report("Looking for the libraries this game lacks...");
            await Task.Run(report.RuntimeLibraries.WarmSources, ct).ConfigureAwait(false);
        }

        // What the game's files contain, off the caller's thread: tens of megabytes on an IL2CPP
        // game, the first time — remembered afterwards (TextSystemsProbe.ReadContained).
        step?.Report("Reading which text systems this game contains...");
        report.TextsContained = await Task.Run(() => TextSystemsProbe.ReadContained(game), ct).ConfigureAwait(false);

        var descriptor = ResolveDescriptor(report, game);

        // Kept exactly as it was for the CLI: offline there means a report that says it did not
        // look, rather than one comparing against whatever a previous run happened to fetch.
        if (descriptor is not null)
            report.PluginStanding = await ReadPluginStandingAsync(report, offline, ct).ConfigureAwait(false);

        if (offline) return report;

        // Steam id when we have one, the game's name otherwise — the same order the mod uses, and
        // for the same reason: a game bought outside Steam, or installed by hand, has a published
        // translation just as often. Looking up only Steam games reported "none found" for games
        // whose translation was sitting on the site.
        if (_api is not null && (game.SteamAppId is not null || !string.IsNullOrWhiteSpace(game.Name)))
        {
            step?.Report("Asking UGT Website...");

            // ⚠ By the name Unity wrote, as the online cache asks (OnlineCatalogCache.KeyFor): the
            // display name can be a store manifest's or a repack's folder, which no other machine
            // reads — and the mod asks with this one.
            // 🔴 **The game its player confirmed comes first** (2026-10-05): a card chosen with
            // Change, or fixed by a publication, is THE game — the Steam id or the name read on
            // disk can be another game's, which is why it was confirmed.
            report.OnlineTranslations =
                report.ConfirmedGame is { Source: Common.GameCandidates.CatalogueSource } chosen && long.TryParse(chosen.Id, out var card)
                    ? await _api.SearchByCardAsync(card, apiToken: _apiToken, ct: ct).ConfigureAwait(false)
                : report.ConfirmedGame is { Source: "steam" } steamChosen
                    ? await _api.SearchBySteamIdAsync(steamChosen.Id, apiToken: _apiToken, ct: ct).ConfigureAwait(false)
                : game.SteamAppId is not null
                    ? await _api.SearchBySteamIdAsync(game.SteamAppId, apiToken: _apiToken, ct: ct).ConfigureAwait(false)
                    : await SearchByNamesAsync(report, game, ct).ConfigureAwait(false);

            // 🔴 **A Steam id that finds nothing falls back on the name** (T7, user 2026-10-05:
            // aligned on the site, "on cherche avant tout à trouver le bon"), as the mod does and as
            // the library sweep's batch does on the site. Never for a game confirmed here: it is
            // known, and a name search would offer another game's translations under its name.
            if (report.ConfirmedGame is null && game.SteamAppId is not null && _api.LastError is null
                && report.OnlineTranslations.Count == 0)
            {
                report.OnlineTranslations = await SearchByNamesAsync(report, game, ct).ConfigureAwait(false);
            }

            // "No translation exists" and "the search failed" look identical to a user, and
            // only one of them is our problem. Keep them apart.
            report.OnlineSearchError = _api.LastError;

            // And "we never asked" is a third thing again. Only a search that ran and came back is
            // evidence that nobody has published anything.
            report.OnlineChecked = _api.LastError is null;

            // Same lineage as the local file? Then it is not something to offer, it is the
            // thing the user already runs — and the only question is whether it moved online.
            report.MatchingOnline = MatchingLineage(report);

            // Asked again because the search may have just produced the other side of the
            // comparison — there was nothing to decide against a moment ago.
            ApplySync(report, game, descriptor);
        }

        return report;
    }

    /// <summary>
    /// The published entry of the local file's own lineage, when it is among the ones we hold.
    ///
    /// Not something to offer: it is the thing the player already runs, and the only question left
    /// is whether it moved online.
    /// </summary>
    private OnlineTranslation? MatchingLineage(GameReport report)
    {
        if (report.LocalTranslation?.Uuid is not { Length: > 0 } uuid) return null;

        var listed = report.OnlineTranslations.FirstOrDefault(
            t => string.Equals(t.Uuid, uuid, StringComparison.OrdinalIgnoreCase));

        if (listed is not null) return listed;

        // 🔴 **Out of the catalogue is not out of existence.** A Main that holds no translated line
        // leaves every listing once its grace period is over — `scopePubliclyListed` says so, and
        // says in the same breath "never where it resolves one". So the search cannot bring it back,
        // and this game would lose the author, the sync verdict and the votes of the very file it is
        // running. The batch endpoint resolves it from the uuid we send; this is where it lands.
        //
        // ⚠ The uuid is compared again rather than trusted: the cache is keyed by game, and a
        // translation replaced since the last sweep would otherwise be described as the one here.
        var resolved = Online?.PeekMatching(report.Game);

        return resolved is not null
               && string.Equals(resolved.Uuid, uuid, StringComparison.OrdinalIgnoreCase)
            ? resolved
            : null;
    }

    /// <summary>
    /// Where this game's translation stands against the published one — the shared verdict, the
    /// same four words the mod and the site use.
    ///
    /// ⚠ Only once we hold the published entry of THIS file, which is what makes the hash worth
    /// computing: without something to compare it to, walking a 6000-line file would answer a
    /// question nobody asked. With it, the manager reaches the same verdict a running game would,
    /// and reaches it before anybody launches anything.
    ///
    /// ⚠ ContentHashOf, never ComputeContentHash. This runs for every game on every lookup that
    /// comes back; remembered against the file's stamp it is paid once per file and per change to
    /// it, where computing it afresh would parse every translation on the machine once per answer
    /// received.
    /// </summary>
    /// <param name="loader">
    /// The loader already resolved for this report. Handed in rather than looked up again:
    /// ResolveDescriptor reads the catalogue and the settings, and calling it a second time for the
    /// same report was pure repetition.
    /// </param>
    /// <summary>
    /// The per-game preferences as the file holds them — one store, read again only when the file
    /// moved.
    ///
    /// 🔴 **A new store per report was a full read of the file AND a decryption of every secret in
    /// it, per game, per redraw** (2026-10-22, measured: 300-600 ms summed over threads per pass on
    /// 69 games). Whatever the window sets is written to the file at once (PerGameStore.Set), which
    /// moves its stamp, so the next report reads it; what is held for the session only lives
    /// elsewhere (the pending answers, SourcePicks, LoaderPicks) and is read there.
    /// ⚠ Loaded under the lock, by one thread: the reports are built in parallel.
    /// </summary>
    private Settings.GamePreferences Preferences()
    {
        lock (_preferencesGate)
        {
            var file = new FileInfo(_preferences?.FilePath ?? new Settings.GamePreferences(_platform).FilePath);
            var stamp = file.Exists ? (file.LastWriteTimeUtc, file.Length) : (DateTime.MinValue, -1L);
            if (_preferences is null || stamp != _preferencesStamp)
            {
                var store = new Settings.GamePreferences(_platform);
                store.LoadNow();
                _preferences = store;
                _preferencesStamp = stamp;
            }
            return _preferences;
        }
    }

    private readonly object _preferencesGate = new();
    private Settings.GamePreferences? _preferences;
    private (DateTime, long) _preferencesStamp;

    private static void ApplySync(GameReport report, GameInstall game, LoaderDescriptor? loader)
    {
        // 🔴 The published copy a file is in step with is the account's OWN row when it holds
        // one — a branch is compared with its own published branch, as the mod compares it — and
        // the lineage's Main otherwise. Read against the Main alone, a branch in step with itself
        // was told "Update available" here while the game said "Up to date" (2026-09-18).
        var publishedHash = report.MyPosition is { FileHash.Length: > 0 } mine
            ? mine.FileHash
            : report.MatchingOnline?.FileHash;

        if (string.IsNullOrEmpty(publishedHash)
            || report.LocalTranslation is not { } local
            || loader is null)
        {
            return;
        }
        report.PublishedHash = publishedHash;

        // ⚠ Measured against the ancestor when there is one, and only otherwise taken from the
        // counter the mod keeps. That counter describes what the MOD did: a file edited from the
        // browser editor, or by hand, carries a number that stopped describing it — and reading it
        // as "nothing changed here" is what turns a merge into an offer to download over somebody's
        // work.
        //
        // Null — no ancestor AND no counter to trust — is read as "there is work here": the safe
        // direction is the one that refuses to overwrite.
        // 🔴 The file's verdict as the mod reaches it: its lines, then its settings, which no content
        // hash covers (Sync.DecideFile). Decide on the lines alone said « Up to date » beside a game
        // whose corner notice read « settings changed — not uploaded yet » (2026-10-22).
        report.Sync = Common.Sync.DecideFile(
            LocalTranslationProbe.ContentHashOf(game.Path, loader),
            publishedHash,
            local.SourceHash,
            local.HasLocalWork ?? true,
            local.SettingsChanged);
    }

    /// <summary>
    /// The plugin here against the newest published build we ALREADY hold — asking nobody.
    ///
    /// 🔴 **Only when the answer is actually held, and null otherwise.** Nothing from
    /// <see cref="PluginReleases.Known"/> means the lookup has not come back yet, and a standing
    /// built on that reads as "no newer version" — the one thing it must never say on the strength
    /// of a question nobody asked. The row that says "not checked" is honest; the row that says
    /// "up to date" because nobody answered is not.
    /// </summary>
    private VersionStanding? HeldPluginStanding(GameReport report) =>
        Releases?.Known(Channel) is { Version.Length: > 0 } newest
            ? new VersionStanding(report.InstalledPluginVersion, newest.Version)
            : null;

    /// <summary>
    /// The installed loader against the catalog's entry for it — WHOEVER installed it.
    ///
    /// ⚠ This used to answer null for a loader that was already there, so that no update could be
    /// offered on somebody else's files. It withheld the FACT along with the offer: a card could
    /// show "BepInEx 6.0.0" beside a catalog that had known about 6.0.2 for months and say
    /// nothing, on a screen whose whole purpose is to tell you where you stand.
    ///
    /// ⚠ Knowing is not acting, and the second half of that rule still holds without reservation:
    /// a loader we did not install is never updated or replaced from here — other mods may need
    /// that exact version. The refusal now lives where the ACTION is decided
    /// (<see cref="GameReport.LoaderUpdateOffered"/>, LoaderVerb, the install plan), which is
    /// where it belonged, and the screen says both things at once: what exists, and why we leave
    /// it alone.
    /// </summary>
    private VersionStanding? ReadLoaderStanding(GameReport report)
    {
        if (report.InstalledLoader is not { } installed) return null;

        var known = _catalog.Loaders.FirstOrDefault(l => l.Id == installed.Id);
        if (known is null) return null;

        return new VersionStanding(installed.Version, AvailableVersion(known));
    }

    /// <summary>
    /// The version this loader would actually be installed at: the build resolved for the chosen
    /// channel, and the catalogue's pin only when nothing has been resolved.
    ///
    /// ⚠ Cache-only (<see cref="LoaderBuildResolver.Known"/>): this runs while a list is drawn,
    /// and a network call per game would make the window unusable. Null from the cache is not a
    /// failure — it means nobody has warmed it yet, and the pin is then the honest answer.
    /// </summary>
    private string? AvailableVersion(LoaderDescriptor loader)
        => LoaderBuildResolver.Known(loader, BepInEx6Channel)?.Version ?? loader.Version;

    /// <summary>
    /// The plugin here against the newest published build.
    ///
    /// Answers with the available version even when nothing is installed: "0.12.0 available" is
    /// what makes an install offer concrete, and the same row then serves the update.
    /// </summary>
    private async Task<VersionStanding?> ReadPluginStandingAsync(GameReport report, bool offline,
                                                                 CancellationToken ct)
    {
        var installed = report.InstalledPluginVersion;

        // Offline is a promise, so no call is made — and the screen is told it does not know,
        // rather than being left to imply that whatever is installed is the newest there is.
        if (offline || Releases is null)
            return new VersionStanding(installed, null, offline ? "not checked while offline" : null);

        var release = await Releases.LatestAsync(Channel, ct).ConfigureAwait(false);

        return new VersionStanding(installed, release?.Version, Releases.LastError);
    }

    /// <summary>
    /// Which loader we work with: the one already installed, or the recommendation.
    /// An installed loader always wins — it is not ours to replace, and swapping it would break
    /// every other mod the player has.
    /// </summary>
    private LoaderDescriptor? ResolveDescriptor(GameReport report, GameInstall game)
    {
        // A game we have refused gets no recommendation. Naming a loader next to "no loader can
        // start here" invites the reader to try it anyway, and reads as if the tool disagrees
        // with itself.
        if (!game.IsModdable)
        {
            report.RecommendationReason = null;
            return null;
        }

        // ⚠ The person's answer first, the catalog's order after. Filtering comes before both:
        // a preference reorders what fits, it never makes something fit.
        var preferred = _settings.PreferredLoaderFor(game.Runtime);

        var candidates = _catalog.Loaders
            .Where(l => l.SupportsRuntime(game.Runtime))
            .Where(l => FindAsset(l, game) is not null)
            .OrderByDescending(l => string.Equals(l.Id, preferred, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(l => l.Preference)
            .ToList();


        report.EligibleLoaders = candidates;

        if (report.InstalledLoader is not null)
        {
            var installed = _catalog.Loaders.FirstOrDefault(l => l.Id == report.InstalledLoader.Id);
            if (installed is not null)
            {
                report.RecommendedLoader = installed;
                report.RecommendationReason =
                    $"{installed.Display} is already installed. UGT Mod is added to it.";
                return installed;
            }
        }

        if (candidates.Count == 0)
        {
            report.RecommendationReason = game.Runtime == UnityRuntime.Unknown
                ? "No loader chosen: this game's runtime (Mono or IL2CPP) could not be read."
                : $"No loader in the catalog supports {Describe(game.Runtime)} on this system.";
            return null;
        }

        // ⚠ A loader picked on the card this session comes first — laid over the recommendation and
        // not over EligibleLoaders, which keeps the order nobody chose: the card reads its first
        // entry as "what is used when nothing is picked" (see LoaderPicks).
        var best = candidates[0];
        var used = Install.LoaderPicks.Resolve(candidates, Install.LoaderPicks.LoaderFor(game.Path))!;
        report.RecommendedLoader = used;

        if (used != best)
        {
            report.RecommendationReason =
                $"This game is {Describe(game.Runtime)}. {used.Display} is used, chosen instead of {best.Display}.";
            return used;
        }

        var alternatives = candidates.Skip(1).Select(l => l.Display).ToList();
        report.RecommendationReason = alternatives.Count > 0
            // 🔴 Not "recommended". The order comes from an integer in the catalog whose only
            // documentation is "higher wins" — calling that a recommendation claims a judgement
            // nobody has made. What is true is that this one is used if nothing is changed.
            ? $"This game is {Describe(game.Runtime)}. {best.Display} is used unless you choose another: {string.Join(" and ", alternatives)} also {(alternatives.Count == 1 ? "fits" : "fit")}."
            : $"This game is {Describe(game.Runtime)}. {best.Display} is the only option.";

        return best;
    }

    /// <summary>
    /// The archive matching this OS and architecture. Under Proton we deliberately pick the
    /// Windows build: the game is a Windows binary, so the loader must be one too.
    /// </summary>
    ///
    /// 🔴 The archives of the build that would be INSTALLED (the channel's, once resolved), the catalogue's pinned ones only
    /// when nothing has been resolved yet. Read from the pinned list alone, BepInEx 6 was left out on macOS IL2CPP — its
    /// pre.2 release has no such archive, its Bleeding Edge builds do — and MelonLoader, which cannot finish there, was
    /// the only offer (2026-12-08). The install already took the resolved build (InstallLoaderAsync): choosing and
    /// installing now read the same list.
    public LoaderAsset? FindAsset(LoaderDescriptor descriptor, GameInstall game) =>
        FindAsset(LoaderBuildResolver.Known(descriptor, BepInEx6Channel)?.Assets ?? descriptor.Assets, game,
                  Install.NativeLaunch.CanStartAsX64(descriptor));

    /// <summary>
    /// The same rule, applied to any list of archives.
    ///
    /// ⚠ Split out so a build resolved from the publisher and the one pinned in the catalog are
    /// picked identically. Two copies of "which file fits this machine" would be two chances to
    /// disagree, and the disagreement would be an x86 game handed an x64 loader — the exact
    /// failure the refusal below was written to stop.
    /// </summary>
    /// <param name="canStartAsX64">
    /// Whether this loader's start path can make macOS run the game's x86_64 slice (NativeLaunch.CanStartAsX64).
    /// </param>
    public LoaderAsset? FindAsset(IReadOnlyList<LoaderAsset> assets, GameInstall game, bool canStartAsX64)
    {
        // 🔴 By the BUILD, not by where it was found (2026-09-28): a Windows build from Heroic,
        // Lutris or Bottles runs through Wine exactly like a Proton one, and was handed the Linux
        // loader, which never loads inside it.
        var os = game.IsWindowsBuild ? "windows" : _platform.OsId;

        // No fallback to the host architecture. It used to default to x64 on a 64-bit machine,
        // which quietly installed the wrong loader into a 32-bit game; an unread architecture is
        // now a refusal the user can answer (see ModdabilityProbe.CanBeOverridden).
        var wanted = game.Architecture switch
        {
            GameArchitecture.X86 => "x86",
            GameArchitecture.X64 => "x64",
            GameArchitecture.Arm64 => "arm64",
            _ => null,
        };

        if (wanted is null)
        {
            return assets.FirstOrDefault(a => a.Os == os && a.Arch == "universal");
        }

        return assets.FirstOrDefault(a =>
                   a.Os == os && (a.Arch == wanted || a.Arch == "universal"))
               ?? assets.FirstOrDefault(a => a.Os == os && a.Arch == "universal")
               ?? (canStartAsX64 && NativeLaunch.RunsUnderRosetta(game, "x64")
                   ? assets.FirstOrDefault(a => a.Os == os && a.Arch == "x64")
                   : null);
    }

    private string? ResolvePluginBuild(LoaderDescriptor descriptor, UnityRuntime runtime)
    {
        var key = $"{descriptor.Id}:{(runtime == UnityRuntime.Il2Cpp ? "il2cpp" : "mono")}";
        return _catalog.PluginBuilds.TryGetValue(key, out var asset) ? asset : null;
    }

    /// <summary>
    /// The notes that are actually true for this loader in this situation.
    ///
    /// Public because the loader can be overridden after the report was built: showing the
    /// recommended loader's notes next to a different chosen loader would be worse than showing
    /// none, since the reader has no way to tell they no longer apply.
    /// </summary>
    /// <param name="freshInstall">
    /// False when the loader is already installed: it has already been through its first launch
    /// and will not be replaced, so notes about installing it are not true here.
    /// </param>
    public IEnumerable<string> WarningsFor(LoaderDescriptor loader, GameInstall game, bool freshInstall)
    {
        foreach (var warning in loader.Warnings)
        {
            if (warning.AppliesTo(_platform.OsId, game.Runtime, freshInstall))
                yield return warning.Text;
        }
    }

    private void CollectRequirements(GameReport report, LoaderDescriptor descriptor, GameInstall game)
    {
        foreach (var warning in WarningsFor(descriptor, game, report.InstalledLoader is null))
            report.Warnings.Add(warning);

        // A required desktop runtime we can prove is missing is a blocker, not a warning: the
        // game would fail at launch and the user would blame the mod.
        // ⚠ Not for a native macOS game: MelonLoader fetches a portable .NET of its own there
        // ("Downloading the Portable .NET Runtime", measured 2026-10-26), and the Desktop Runtime is
        // a Windows product — the warning would be false.
        if (!string.IsNullOrEmpty(descriptor.Requires.DotnetDesktop)
            && game.Runtime == UnityRuntime.Il2Cpp
            && !(_platform.OsId == "macos" && !game.IsWindowsBuild))
        {
            var present = _platform.HasDotnetDesktopRuntime(descriptor.Requires.DotnetDesktop);
            if (present == false)
            {
                report.Blockers.Add(
                    $"{descriptor.Display} needs the .NET {descriptor.Requires.DotnetDesktop} " +
                    "Desktop Runtime, which is not installed. The game would fail to start.");
            }
            else if (present is null)
            {
                report.Warnings.Add(
                    $"{descriptor.Display} needs the .NET {descriptor.Requires.DotnetDesktop} " +
                    "Desktop Runtime. UGT Manager could not check whether it is installed.");
            }
        }

        // Said only when the install cannot do it itself: with a prefix, the override is written
        // there (WinePrefixOverride); without one — never launched, or another launcher's — the
        // setting is the person's to make.
        if (_platform.NeedsDllOverride(game) && descriptor.ProtonDllOverride is not null
            && WinePrefixOverride.UserRegistry(game) is null)
        {
            var (where, setting) = GameLaunch.DllOverrideAdvice(game, descriptor.ProtonDllOverride);
            report.Warnings.Add($"Runs through {(game.RunsUnderProton ? "Proton" : "Wine")}, and the loader "
                                + $"does not start without a setting. {where} {setting}"
                                + (game.RunsUnderProton
                                    ? " Or start the game once first: UGT Manager then sets it for you."
                                    : ""));
        }
        // Only when the install cannot put its start file in place (the executable is unknown).
        else if (NativeLaunch.Applies(game, _platform.OsId) && game.ExecutablePath is null
                 && NativeLaunch.Advice(game, descriptor) is { } native)
        {
            report.Warnings.Add($"On {(_platform.OsId == "macos" ? "macOS" : "Linux")} the loader does not start without a setting. {native.Where} {native.Setting}");
        }

        // A missing download for this OS/architecture IS blocking: there is nothing to install.
        // The checksum is not checked here — it is resolved from the publisher's release at
        // download time, and its absence degrades to a warning rather than blocking the install.
        if (report.InstalledLoader is null && FindAsset(descriptor, game) is null)
        {
            report.Blockers.Add(
                $"{descriptor.Display} has no build for {_platform.OsId}/{game.Architecture}.");
        }
    }

    private static string Describe(UnityRuntime runtime) => runtime switch
    {
        UnityRuntime.Mono => "Mono",
        UnityRuntime.Il2Cpp => "IL2CPP",
        _ => "of an unknown type",
    };
}
