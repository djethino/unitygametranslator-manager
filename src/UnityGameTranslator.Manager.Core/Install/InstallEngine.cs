using UnityGameTranslator.Manager.Core.Detection;
using UnityGameTranslator.Manager.Core.Model;
using UnityGameTranslator.Manager.Core.Platform;
using UnityGameTranslator.Manager.Core.Settings;

namespace UnityGameTranslator.Manager.Core.Install;

/// <summary>The parts of an install, in the order <see cref="InstallEngine.ApplyAsync"/> runs them.</summary>
public enum InstallStage
{
    Loader,
    Plugin,

    /// <summary>
    /// The .NET libraries the game lacks. After the loader, whose configuration it edits, and after
    /// the plugin, whose real needs it reads.
    /// </summary>
    RuntimeLibraries,

    Settings,
}

public sealed record InstallPlan(
    GameInstall Game,
    LoaderDescriptor Loader,
    bool InstallLoader,
    string PluginAssetPattern,
    ReleaseChannel Channel)
{
    /// <summary>
    /// Whether the plugin itself is (re)installed.
    ///
    /// ⚠ False is a real plan, not a no-op. The loader and the mod are published by different
    /// people on different days, and one button doing both meant a loader two versions behind
    /// could only be brought up to date by replacing a perfectly current plugin at the same time —
    /// a download, a health check and a receipt rewrite, all to move a file nobody asked about.
    /// The two are now asked for separately, and the one-click asks for both.
    /// </summary>
    public bool InstallPlugin { get; init; } = true;

    /// <summary>
    /// Whether the .NET libraries this game lacks are added (or put back) by this plan.
    ///
    /// ⚠ Offered by default wherever the report says they are lacking and can be added — see
    /// <see cref="RuntimeLibrariesState.WriteOffered"/>. The precedent is the mod's own button,
    /// which brings a loader along when there is none: putting a loader or a plugin on a game that
    /// lacks them would give a game that cannot run, which is not what anybody asked for.
    /// </summary>
    public bool SupplyRuntimeLibraries { get; init; }

    /// <summary>
    /// Where the engine modules this game lacks come from — the source the report settled on
    /// (<see cref="RuntimeLibrariesState.ModuleSource"/>), named in <see cref="Describe"/> so what is
    /// shown before the install is what the install uses. Null when no module is lacking.
    /// </summary>
    public EngineModuleSource? ModuleSource { get; init; }

    /// <summary>
    /// Where the .NET libraries this game lacks come from — the report's
    /// <see cref="RuntimeLibrariesState.ClassLibrarySource"/>, named in <see cref="Describe"/>.
    /// </summary>
    public ClassLibrarySource? ClassLibrarySource { get; init; }

    /// <summary>
    /// The person was told the engine modules come from Unity's server, under Unity's terms, and
    /// went on. False by default: only a screen that said so may set it, and an install needing it
    /// without it refuses before downloading anything.
    /// </summary>
    public bool UnityDownloadAccepted { get; init; }

    /// <summary>Whether this plan downloads anything from Unity — what a screen must say, and have agreed to, first.</summary>
    public bool DownloadsFromUnity => SupplyRuntimeLibraries && Game.RuntimeLibraries is { } need
                                      && ((need.Missing.Count > 0 && ClassLibrarySource?.Kind == ClassLibrarySourceKind.UnityDownload)
                                          || (need.Modules is not null && ModuleSource?.Kind == EngineModuleSourceKind.UnityDownload));

    /// <summary>Whether this plan copies anything from another game on this computer — what must be warned about first.</summary>
    public bool CopiesFromAnotherGame => SupplyRuntimeLibraries && Game.RuntimeLibraries is { } need
                                         && ((need.Missing.Count > 0 && ClassLibrarySource?.Kind == ClassLibrarySourceKind.Game)
                                             || (need.Modules is not null && ModuleSource?.Kind == EngineModuleSourceKind.Game));

    /// <summary>The notice about Unity's server was already read on this machine: <see cref="Describe"/> only names the source.</summary>
    public bool UnityNoticeRead { get; init; }

    /// <summary>The warning about copies from another game was already read on this machine.</summary>
    public bool LocalCopyNoticeRead { get; init; }

    /// <summary>
    /// Whether the mod still runs its first-run wizard after this install.
    ///
    /// 🔴 **first_run_completed is a latch, and only this tool ever closed it.** A complete set
    /// of settings also claimed the wizard was answered, so the mod never asked — right when the
    /// settings really do answer it, wrong the moment somebody wants to finish the job inside the
    /// game, and wrong on a machine whose Mod defaults have never been filled in.
    ///
    /// ⚠ It does not stop the values being written. They become what the wizard opens on.
    /// </summary>
    public bool LetWizardAsk { get; init; }

    /// <summary>
    /// Which build of the loader to install, when it was resolved from the publisher rather than
    /// read from the catalog's pinned entry.
    ///
    /// Null means "use what the catalog pins" — an offline install, a source that did not answer,
    /// or a loader that declares no source at all. It is never a silent condition: the caller
    /// resolving it knows through <see cref="Catalog.LoaderBuild.IsPinnedFallback"/> and says so.
    /// </summary>
    public Catalog.LoaderBuild? Build { get; init; }

    /// <summary>
    /// A plugin copy sitting outside the documented location, relative to the game. Reported so
    /// the user can remove it: we never delete files we did not install, and two copies of the
    /// assembly in one game leave the loader free to pick either.
    /// </summary>
    public IReadOnlyList<string> StrayPluginDirectories { get; init; } = Array.Empty<string>();

    /// <summary>
    /// The settings to write into this game's config.json, or null to leave it alone entirely.
    ///
    /// Null is a real case, not a degenerate one: reinstalling over a game someone has already
    /// tuned by hand should not quietly reset their language or switch their AI back on.
    /// </summary>
    public InstallerSettings? Settings { get; init; }

    /// <summary>
    /// What was decided for this game in particular. Carried beside the defaults rather than
    /// folded into them, so nothing has to build a doctored copy of somebody's settings to
    /// express "in this game, do not start translating".
    /// </summary>
    public GamePreference? Preference { get; init; }

    /// <summary>
    /// Whether the settings written are Mod defaults applied to this game (the one-click on a game
    /// that follows them) — then the UGT Mod interface file replaces the game's own, as the
    /// confirmation listed — or this game's own settings, which only fill a game that has none.
    /// </summary>
    public ModUiWrite ModUi { get; init; } = ModUiWrite.Fill;

    /// <summary>
    /// The language this game is to be set to. Decided when the plan is made, from what is
    /// published for this game, so the confirmation shown to the user and the file written
    /// afterwards cannot say two different things.
    /// </summary>
    public string? TargetLanguage { get; init; }

    /// <summary>
    /// Whether this plan writes the game's config.json at all.
    ///
    /// ⚠ ONE answer, named. The engine asked it as a pair of null tests, and the screens that must
    /// know whether an install CARRIED the answers given for this game asked it again by hand —
    /// three copies of a condition whose third reader was missing: the loader's own button
    /// promoted "Set it up in the game" to disk after an install that wrote no config, so the
    /// Setup was never reopened and the choice was then read as done and dropped.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.MemberNotNullWhen(true, nameof(Settings), nameof(TargetLanguage))]
    public bool WritesSettings => Settings is not null && TargetLanguage is not null;

    /// <summary>
    /// Whether the act behind this plan weighed this game's settings at all — as opposed to
    /// leaving them out by construction, like the loader's own button.
    ///
    /// 🔴 **What decides whether the answers given for this game are settled by the act.** Weighed,
    /// they are: either they were written, or there was nothing to write because the game already
    /// says what they say. Left out, they were never looked at, and filing them away as done is
    /// how "Set it up in the game" was stored after a loader install and then dropped unseen.
    /// </summary>
    public bool SettingsWeighed { get; init; }

    /// <summary>Human-readable summary shown before anything is written.</summary>
    public IEnumerable<string> Describe()
    {
        // 🔴 The build that will actually be downloaded, not the catalogue's pin. This line is the
        // last thing shown before anything is written, so it is the promise the install has to
        // keep — and it printed Loader.Version, which is a months-old fallback. Somebody
        // confirming "Install BepInEx 6 (Mono) 6.0.0-pre.2" got 6.0.0-be.785, or the reverse.
        yield return InstallLoader
            ? $"Install {Loader.Display} {Build?.Version ?? Loader.Version} into {Game.Name}"
            : $"Use the {Loader.Display} already installed in {Game.Name}";

        if (InstallLoader && Build is { IsPinnedFallback: true })
            yield return Catalog.LoaderBuild.UnreachableNotice(Loader.Display);

        // Said either way. "The mod is left as it is" is the sentence that stops somebody
        // wondering, after a loader update, whether their plugin was quietly replaced too.
        yield return InstallPlugin
            ? $"Install UGT Mod into {Loader.PluginDir}/"
            : "UGT Mod already there is not changed";

        if (SupplyRuntimeLibraries && Game.RuntimeLibraries is { } need)
        {
            // ⚠ Each source, named — a copy from another game on this computer is only as trustworthy
            // as that game, and a download from Unity is under Unity's terms. Both are said before.
            if (need.Missing.Count > 0 && ClassLibrarySource is { } libraries)
            {
                yield return $"Add the .NET libraries this game lacks ({string.Join(", ", need.Missing)}), from {libraries.Label}"
                           + (libraries.Kind == ClassLibrarySourceKind.UnityDownload
                               ? libraries.Cached
                                   ? " (already downloaded)"
                                   : " (only the part needed is downloaded, once per Unity version)"
                               : libraries.SameRelease ? "" : $" (another release of the same generation: {libraries.Version})");
            }

            // ⚠ The warnings in full only until read once on this machine (LocalCopies.WithNoticesRead);
            // the source stays named on the lines above either way.
            if (!LocalCopyNoticeRead && need.Missing.Count > 0 && ClassLibrarySource is { Kind: ClassLibrarySourceKind.Game })
                yield return "! " + LocalCopies.Disclaimer(signed: false);

            if (need.Modules is { } modules && ModuleSource is { } source)
            {
                yield return $"Add Unity's {modules.Set.Count} engine modules for this game's version, from {source.Label}"
                           + (source.SameRelease ? "" : $" (an older release than the game's: {source.Version})");

                if (!LocalCopyNoticeRead && source.Kind == EngineModuleSourceKind.Game)
                    yield return "! " + LocalCopies.Disclaimer(signed: true);
            }

            if (DownloadsFromUnity && !UnityNoticeRead)
            {
                yield return $"Unity's terms apply to what is downloaded from Unity: {Catalog.RuntimeLibraryOrigins.UnityTermsUrl}";
                yield return LocalCopies.NotAffiliated;
            }

            yield return $"They go into {LoaderSearchPath.Folder}/, and {Loader.Display} is told to read them first. "
                       + "UGT Manager can remove them at any time";
        }

        if (!string.Equals(Loader.UserDataDir, Loader.PluginDir, StringComparison.OrdinalIgnoreCase))
            yield return $"Settings and translations live in {Loader.UserDataDir}/";

        // Named before it happens, because it is the one setting that decides whether the game
        // reads the file it is about to be given. A pair that comes from a translation already in
        // place is called out as such: it is not a choice being made, it is one being respected.
        if (TargetLanguage is { Length: > 0 } target)
            yield return $"Set this game to translate into {target}";

        yield return "Existing settings and translations are not changed";

        foreach (var stray in StrayPluginDirectories)
        {
            yield return $"! Remove the other copy of UGT Mod in {stray}/. With two copies, the "
                       + "loader reads the older one and updates seem to do nothing";
        }
    }
}

public sealed record InstallOutcome(bool Success, string Message, Receipt? Receipt);

/// <summary>
/// Installs and updates. Nothing is written before the plan is accepted, everything written is
/// recorded, and a failure halfway puts the folder back the way it was.
/// </summary>
public sealed class InstallEngine
{
    private readonly IPlatform _platform;
    private readonly LoaderCatalogDocument _catalog;
    private readonly GitHubReleaseClient _releases;
    private readonly GitHubAssets _assets;

    public InstallEngine(IPlatform platform, LoaderCatalogDocument catalog,
                         GitHubReleaseClient? releases = null, GitHubAssets? assets = null)
    {
        _platform = platform;
        _catalog = catalog;

        // The MOD's releases: this engine puts a plugin into a game. The tool's own updates go
        // through SelfUpdater, which reads the other repository.
        _releases = releases ?? GitHubReleaseClient.ForMod();
        _assets = assets ?? new GitHubAssets();
    }

    public event Action<string>? Status;

    /// <summary>
    /// Which part of the plan is being carried out now — raised as each one starts.
    ///
    /// ⚠ A fact beside <see cref="Status"/>, never parsed out of it. Status is a sentence for a
    /// reader and changes wording at will; a screen following the steps of an install needs to
    /// know WHICH step it is in, and reading that out of prose would break the day a sentence is
    /// reworded. A part the plan does not include is never raised.
    /// </summary>
    public event Action<InstallStage>? Stage;

    /// <summary>
    /// Which BepInEx 6 stream to install from — "be" or "github".
    ///
    /// 🔴 **Without it, the plan installs whatever the catalogue pins, whatever the screen said.**
    /// Every piece downstream already honoured a resolved build — the download, the receipt, the
    /// progress line — and nothing ever filled it in, so a picker announcing 6.0.0-be.785 quietly
    /// installed the pinned 6.0.0-pre.2 and wrote pre.2 in the receipt. Announcing one thing and
    /// doing another is the one fault an installer must not have.
    /// </summary>
    public string? BepInEx6Channel { get; set; }

    /// <summary>
    /// Turns a report into a plan, or explains why there is none. Never partially applies:
    /// planning and doing are separate so the user can see the whole thing first.
    /// </summary>
    /// <param name="loaderOverride">
    /// A loader the user picked instead of the recommendation — the command line's choice. Ignored
    /// when a loader is already installed: replacing someone's loader would break every other mod
    /// they have.
    ///
    /// ⚠ The window passes none: its pick is laid over <see cref="GameReport.RecommendedLoader"/> by
    /// the inventory (<see cref="LoaderPicks"/>), so the screens that describe the install read the
    /// same loader this method plans.
    /// </param>
    /// <param name="settings">
    /// What to write into the game's config.json once installed, or null to leave it untouched.
    /// Passed through the plan rather than read from disk here, so the caller stays in charge of
    /// whether someone's existing configuration gets changed at all.
    /// </param>
    public InstallPlan? Plan(GameReport report, ReleaseChannel channel = ReleaseChannel.Stable,
                             LoaderDescriptor? loaderOverride = null,
                             InstallerSettings? settings = null,
                             GamePreference? preference = null)
    {
        if (report.Blockers.Count > 0) return null;

        var loader = report.InstalledLoader is not null
            ? report.RecommendedLoader
            : loaderOverride ?? report.RecommendedLoader;

        if (loader is null) return null;

        var runtime = report.Game.Runtime == UnityRuntime.Il2Cpp ? "il2cpp" : "mono";
        if (!_catalog.PluginBuilds.TryGetValue($"{loader.Id}:{runtime}", out var pattern)) return null;

        // Every copy that is not where it belongs, whether or not a good one exists beside it.
        // Reading this from FindInstalledPlugin missed the case that matters: it stops at the
        // first hit, canonical first, so a game holding both reported no stray at all.
        var stray = LocalTranslationProbe.FindStrayPlugins(report.Game.Path, loader);

        return new InstallPlan(
            Game: report.Game,
            Loader: loader,
            InstallLoader: report.InstalledLoader is null,
            PluginAssetPattern: pattern,
            Channel: channel)
        {
            StrayPluginDirectories = stray,
            Settings = settings,
            Preference = preference,
            SupplyRuntimeLibraries = report.RuntimeLibraries.WriteOffered,
            ModuleSource = report.RuntimeLibraries.ModuleSource?.Source,
            ClassLibrarySource = report.RuntimeLibraries.ClassLibrarySource?.Source,

            // 🔴 The build the screens announced, read from the SAME place they read it — the
            // resolver's cache. Filled here rather than by each caller so that no path can be
            // added later that quietly reverts to the pinned archive.
            //
            // Null when nothing was resolved (offline, publisher silent, cache never warmed), and
            // the pinned archive is then what BOTH the announcement and the download fall back to.
            // What matters is not which of the two is used, it is that they agree.
            Build = Catalog.LoaderBuildResolver.Known(loader, BepInEx6Channel),

            // ⚠ Two ways to reach it, and the second is not a preference. Somebody may ask for the
            // wizard on this game; and a machine whose Mod defaults have never been filled in must
            // get it whatever anybody ticked, because the values being written are then the
            // program's own guesses and the wizard is the only thing that will ever correct them.
            LetWizardAsk = (preference?.LetWizardAsk ?? false)
                           || (settings is not null && !settings.Reviewed),

            // Decided here because here is where the report is: what is published for this game
            // is what fixes its languages, and nothing further down the chain can see it.
            TargetLanguage = settings is null
                ? null
                : GameLanguages.TargetFor(report, loader, preference,
                    GameLanguages.Resolve(settings.TargetLanguage, _platform.SystemLanguage())),
        };
    }

    public async Task<InstallOutcome> ApplyAsync(InstallPlan plan, CancellationToken ct = default)
    {
        if (_platform.IsGameRunning(plan.Game))
        {
            return new InstallOutcome(false,
                "The game is running. Its files are locked — close it and try again.", null);
        }

        var staging = Path.Combine(_platform.UserDataDirectory, "staging",
                                   Guid.NewGuid().ToString("N")[..8]);
        var files = new FileOperations(plan.Game.Path);

        // An install that fails must leave nothing behind, including a receipt claiming success.
        var existing = ReceiptStore.Read(plan.Game.Path);

        try
        {
            var receipt = new Receipt
            {
                ToolVersion = BuildInfo.Version,
                InstalledAt = existing?.InstalledAt ?? DateTimeOffset.UtcNow,
                UpdatedAt = existing is null ? null : DateTimeOffset.UtcNow,
                Game = new ReceiptGame
                {
                    Path = plan.Game.Path,
                    SteamId = plan.Game.SteamAppId,
                    Runtime = plan.Game.Runtime.ToString(),
                    Unity = plan.Game.UnityVersion,
                },
            };

            if (plan.InstallLoader)
            {
                Stage?.Invoke(InstallStage.Loader);
                Status?.Invoke(
                    $"Downloading {plan.Loader.Display} {plan.Build?.Version ?? plan.Loader.Version}...");
                await InstallLoaderAsync(plan, files, receipt, staging, existing, ct).ConfigureAwait(false);
            }
            else
            {
                // Record that the loader is not ours, so uninstall never touches it.
                receipt.Loader = existing?.Loader ?? new ReceiptLoader
                {
                    Id = plan.Loader.Id,
                    Version = "",
                    InstalledByUs = false,
                };
            }

            if (plan.InstallPlugin)
            {
                Stage?.Invoke(InstallStage.Plugin);
                Status?.Invoke("Downloading UGT Mod...");
                await InstallPluginAsync(plan, files, receipt, staging, ct).ConfigureAwait(false);
            }
            else
            {
                // Carried over from the receipt we are replacing. Dropping it would leave an
                // installed plugin that nothing claims to have put there — and uninstall reads the
                // receipt, so it would then refuse to remove our own files.
                receipt.Plugin = existing?.Plugin;
            }

            // 🔴 **A loader written anew drops our entry from its configuration**, and the plan cannot
            // see that coming: it was made while the libraries were in place. So a plan that puts the
            // loader back on a game where we had added them puts them back too — it restores what we
            // did, it does not decide anything new.
            var restoresLibraries = plan.InstallLoader
                                    && existing?.RuntimeLibraries is not null
                                    && plan.Game.RuntimeLibraries is not null;

            if (plan.SupplyRuntimeLibraries || restoresLibraries)
            {
                Stage?.Invoke(InstallStage.RuntimeLibraries);

                // The version of the loader that will read the setting: the one just installed, or
                // the one already there.
                var loaderVersion = plan.InstallLoader
                    ? plan.Build?.Version ?? plan.Loader.Version
                    : LoaderProbe.Detect(plan.Game.Path, _catalog)?.Version;

                var agreement = new RuntimeLibrariesInstaller.Agreement(
                    plan.ClassLibrarySource, plan.ModuleSource, plan.UnityDownloadAccepted, RestoreOnly: !plan.SupplyRuntimeLibraries);

                receipt.RuntimeLibraries = await RuntimeLibrariesInstaller.ApplyAsync(
                    plan.Game, plan.Loader, loaderVersion, files, existing?.RuntimeLibraries, staging,
                    ArchivesCache(), agreement, Status, ct).ConfigureAwait(false);
            }
            else
            {
                // Same reason as the plugin's: dropped from the receipt, our libraries would be files
                // nothing claims, and the loader's configuration would keep pointing at them.
                receipt.RuntimeLibraries = existing?.RuntimeLibraries;
            }

            var health = VerifyHealth(plan);
            if (health is not null)
            {
                files.Rollback();
                return new InstallOutcome(false, $"Install check failed: {health}. Nothing was kept.", null);
            }

            // Proton / Wine: the loader's DLL override goes into the game's own prefix, so nothing
            // has to be typed into a launcher (WinePrefixOverride). Only when the prefix exists —
            // the summary falls back to the launch option otherwise — and never recorded as ours
            // when somebody had already set it.
            receipt.WineOverride = existing?.WineOverride;
            if (receipt.WineOverride is null
                && _platform.NeedsDllOverride(plan.Game) && plan.Loader.ProtonDllOverride is { } dll
                && WinePrefixOverride.UserRegistry(plan.Game) is { } userReg
                && !WinePrefixOverride.IsSet(userReg, dll, WinePrefixOverride.AppOf(plan.Game)))
            {
                try
                {
                    receipt.WineOverride = WinePrefixOverride.Set(userReg, dll, WinePrefixOverride.AppOf(plan.Game));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // Not fatal: the summary still gives the launch option, which does the same.
                    Status?.Invoke($"Could not write the Wine setting into the game's prefix: {e.Message}");
                }
            }

            // Native Linux or macOS: the start file in place of the game's executable, so any launcher
            // starts it through our loader (NativeLaunch). Also on a plugin-only update: that is
            // how a game update that put the real executable back gets repaired.
            receipt.StartFile = existing?.StartFile;
            if (NativeLaunch.Applies(plan.Game, _platform.OsId) && receipt.Loader is { InstalledByUs: true })
            {
                try
                {
                    receipt.StartFile = NativeLaunch.Install(plan.Game, plan.Loader, receipt.StartFile)
                                        ?? receipt.StartFile;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // Not fatal: the summary then gives the launch option, which does the same.
                    Status?.Invoke($"Could not put the start file in place: {e.Message}");
                }
            }

            // Native macOS IL2CPP under BepInEx 6: the links and the setting its archive does not bring
            // (MacIl2CppLayout). Also on a plugin-only update, like the start file.
            receipt.MacLayout = existing?.MacLayout;
            if (MacIl2CppLayout.Applies(plan.Game, plan.Loader, _platform.OsId) && receipt.Loader is { InstalledByUs: true })
            {
                try
                {
                    receipt.MacLayout = MacIl2CppLayout.Apply(plan.Game, receipt.MacLayout);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    Status?.Invoke($"Could not prepare the game folder for BepInEx: {e.Message}");
                }
            }

            ReceiptStore.Write(plan.Game.Path, receipt);

            // ⚠ Beside the receipt, never instead of it: this one survives the uninstall, so the
            // tool can still answer "what did we do here, and when" once the folder cannot.
            // It never fails an install — see InstallLedger.
            new InstallLedger(_platform).Remember(receipt);

            // Written after the health check, and deliberately outside the rollback: config.json
            // belongs to the mod and may predate us. Rolling it back would mean restoring a file
            // we did not create, and a failure to write settings is not a reason to undo a
            // perfectly good install — it is a reason to say so and let the mod's own wizard ask.
            ConfigWriteResult? configured = null;
            if (plan.WritesSettings)
            {
                Stage?.Invoke(InstallStage.Settings);
                Status?.Invoke("Applying settings...");
                configured = new GameConfigWriter(_platform, new ModUiLibrary(_platform))
                    .Apply(plan.Game.Path, plan.Loader, plan.Settings, plan.TargetLanguage,
                           skipWizard: !plan.LetWizardAsk, perGame: plan.Preference, modUi: plan.ModUi);
            }

            // Where fonts, pictures and packs go, made now — the same folders the mod makes when it
            // starts (AssetPacks.PreparedFolders), so they are there before the game ever runs.
            // ⚠ Never a reason to undo a good install: a folder that cannot be made is said and left.
            if (UserDataInventory.DataFolder(plan.Game.Path, plan.Loader) is { } dataFolder)
            {
                foreach (var prepared in UnityGameTranslator.Common.AssetPacks.PreparedFolders)
                {
                    try { Directory.CreateDirectory(Path.Combine(dataFolder, prepared)); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        Status?.Invoke($"Could not create the {prepared} folder: {e.Message}");
                    }
                }
            }

            // 🔴 **The copies were for the rollback, and the rollback is over.** They existed so a
            // half-failed install could put back every file it had overwritten — which is
            // indisputable, and needs them only until this line. Kept afterwards they were a
            // permanent duplicate of a mod loader inside every game: 33 to 72 MB apiece on the
            // test machine, in a hidden folder nobody swept, for files their publisher hands out
            // for free and this very tool knows how to reinstall.
            //
            // ⚠ Nobody in this trade keeps a redownloadable dependency. Mod Organizer never writes
            // to the game at all; Vortex backs up what it overwrites and gives it back on Purge —
            // and its most reported complaint is precisely the orphaned copies left behind. What
            // is worth keeping is somebody's TRANSLATION, and that has its own history now.
            FileOperations.DropBackups(plan.Game.Path);

            Status?.Invoke("Done.");

            return new InstallOutcome(true, BuildSuccessMessage(plan, configured), receipt);
        }
        catch (Exception ex)
        {
            files.Rollback();
            return new InstallOutcome(false, $"{ex.Message} Nothing was kept.", null);
        }
        finally
        {
            TryDeleteDirectory(staging);
        }
    }

    /// <param name="existing">
    /// The receipt being replaced, when there is one. Its file list is kept alongside the new one:
    /// a newer version of a loader may ship fewer files than the one it replaces, and anything
    /// dropped from the receipt is a file we put there that uninstall would then walk past
    /// forever. Recording more than we need costs nothing — every removal checks the file is
    /// still ours before touching it.
    /// </param>
    private async Task InstallLoaderAsync(InstallPlan plan, FileOperations files, Receipt receipt,
                                          string staging, Receipt? existing, CancellationToken ct)
    {
        var inventory = new GameInventory(_platform, _catalog);

        // The resolved build when there is one, the catalog's pinned archives otherwise — picked
        // by the same rule either way, so a 32-bit game cannot be handed a 64-bit loader through
        // whichever path happens to be taken.
        var archives = plan.Build?.Assets ?? plan.Loader.Assets;
        var asset = inventory.FindAsset(archives, plan.Game, NativeLaunch.CanStartAsX64(plan.Loader))
            ?? throw new InvalidOperationException(
                $"No {plan.Loader.Display} build for this system and architecture.");

        var download = await ResolveAsync(plan.Loader, asset, plan.Build, ct).ConfigureAwait(false);
        Status?.Invoke($"Verifying: {download.Describe()}");

        // ⚠ The version being installed, not the one the catalog pins — those differ as soon as a
        // build was resolved, and a cache keyed on the wrong one would serve the wrong archive.
        var version = plan.Build?.Version ?? plan.Loader.Version;

        var fetcher = new ArchiveFetcher(staging, cache: ArchivesCache());
        var archive = await fetcher
            .FetchAsync(download.Url, download.Sha256, plan.Loader.Id,
                        // Per OS and architecture: a machine that installs the 64-bit build has no
                        // use for the 32-bit one, and keeping both would be keeping one too many.
                        new ArchiveCacheKey($"{plan.Loader.Id}-{asset.Os}-{asset.Arch}", version),
                        download.Bytes, ct)
            .ConfigureAwait(false);

        Status?.Invoke($"Installing {plan.Loader.Display}...");

        var before = files.WrittenFiles.Count;
        var dirsBefore = files.CreatedDirectories.Count;

        // A native Linux game starts its loader through a preload (NativeLaunch): readied in the
        // staging copy, so the receipt records the file as it lands.
        var native = NativeLaunch.Applies(plan.Game, _platform.OsId);
        if (native) NativeLaunch.PrepareExtracted(archive.ExtractedPath, plan.Loader, plan.Game, asset.Arch);

        CopyTree(archive.ExtractedPath, "", files);

        if (native) NativeLaunch.MakeExecutables(plan.Game.Path, plan.Loader);

        var wasOurs = existing?.Loader is { InstalledByUs: true } ? existing.Loader : null;

        var written = files.WrittenFiles.Skip(before).ToList();

        // The new entries win where they overlap: theirs is the hash that matches what is on disk
        // now, and uninstall compares against it to know whether the user has since edited a file.
        var carried = wasOurs is null
            ? Enumerable.Empty<ReceiptFile>()
            : wasOurs.Files.Where(old => !written.Any(
                  fresh => string.Equals(fresh.Path, old.Path, StringComparison.OrdinalIgnoreCase)));

        receipt.Loader = new ReceiptLoader
        {
            Id = plan.Loader.Id,
            // What was actually installed, not what the catalog pins. A receipt naming the wrong
            // version is worse than one naming none: uninstall and update both read it back.
            Version = plan.Build?.Version ?? plan.Loader.Version,
            InstalledByUs = true,
            Files = written.Concat(carried).ToList(),
            DirsCreated = files.CreatedDirectories.Skip(dirsBefore)
                        .Union(wasOurs?.DirsCreated ?? Enumerable.Empty<string>(),
                               StringComparer.OrdinalIgnoreCase)
                        .ToList(),
        };
    }

    private async Task InstallPluginAsync(InstallPlan plan, FileOperations files, Receipt receipt,
                                          string staging, CancellationToken ct)
    {
        var release = await _releases.GetLatestAsync(plan.Channel, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException("No UGT Mod release found.");

        var resolved = await _releases.ResolveAssetAsync(release, plan.PluginAssetPattern, ct)
                                      .ConfigureAwait(false)
            ?? throw new InvalidOperationException(
                $"Release {release.TagName} has no build for {plan.Loader.Display}.");

        // One entry per loader build: the plugin ships a different assembly for each, and this is
        // the archive fetched most often — the same release, into every game on the machine.
        var fetcher = new ArchiveFetcher(staging, cache: ArchivesCache());
        var archive = await fetcher
            .FetchAsync(resolved.Url, resolved.Sha256, "plugin",
                        new ArchiveCacheKey($"plugin-{plan.Loader.Id}", release.Version),
                        SizeOf(release, resolved.Url), ct)
            .ConfigureAwait(false);

        Status?.Invoke($"Installing UGT Mod {release.Version}...");

        var before = files.WrittenFiles.Count;
        var dirsBefore = files.CreatedDirectories.Count;

        // Always the documented location, never wherever a copy happens to be.
        //
        // A previous revision followed an existing install. That was wrong, and MelonLoader's
        // changelog says exactly why a subfolder cannot be trusted: recursive scanning only
        // arrived in 0.6.6, up to 0.7.0 it required a manifest.json in the folder, and since
        // 0.7.2 a config option can turn it off. Three separate ways for the same layout to
        // silently load nothing, all of them outside our control. The root of Mods/ works on
        // every version and cannot be switched off.
        CopyTree(archive.ExtractedPath, plan.Loader.PluginDir, files);

        // ⚠ Removed, not merely announced — and the distinction matters because this is OUR
        // assembly, by name, not somebody else's file. "We never delete what we did not install"
        // exists to protect other people's work; applied to a stray copy of UnityGameTranslator it
        // protected nothing and left two of our own assemblies in one game, with the loader free
        // to load either. Telling somebody to go and delete it themselves is asking them to finish
        // an install we chose to leave broken.
        //
        // ⚠ The FILE by name, and the directory only if it empties. Anything else in there belongs
        // to whoever put it there — and under BepInEx that same folder is where settings and
        // translations live, which no install may touch.
        foreach (var stray in plan.StrayPluginDirectories)
        {
            // Through the guard like every path the catalogue names: a stray is another loader's
            // plugin_dir, and this is the one delete an install performs.
            if (!files.TryResolveInsideGame(stray, out var directory))
            {
                Status?.Invoke($"Ignored a UGT Mod location outside the game: {stray}.");
                continue;
            }

            var copy = Path.Combine(directory, LocalTranslationProbe.PluginAssemblyName);

            try
            {
                if (File.Exists(copy))
                {
                    File.Delete(copy);
                    Status?.Invoke($"Removed the other copy of UGT Mod in {stray}.");
                }

                FileOperations.TryRemoveEmptyDirectory(directory);
            }
            catch (Exception ex)
            {
                // Said, never silent: a copy still there is the one thing that makes this install
                // behave unpredictably, and the reason it survived is worth reading.
                Status?.Invoke($"Could not remove the other copy of UGT Mod in {stray} ({ex.Message}). "
                             + "Delete it by hand: with two copies, the loader may load either one.");
            }
        }

        receipt.Plugin = new ReceiptPlugin
        {
            Version = release.Version,
            Build = plan.Loader.Id,
            Files = files.WrittenFiles.Skip(before).ToList(),
            DirsCreated = files.CreatedDirectories.Skip(dirsBefore).ToList(),
        };
    }

    /// <summary>
    /// The size GitHub states for the asset behind a URL of this release, or null when it is not
    /// one of them. The download is held to it — see <see cref="Net.Download.ToFileAsync"/>.
    /// </summary>
    private static long? SizeOf(PublishedRelease release, string url)
    {
        foreach (var (name, assetUrl) in release.Assets)
        {
            if (string.Equals(assetUrl, url, StringComparison.OrdinalIgnoreCase)
                && release.AssetSizes.TryGetValue(name, out var bytes) && bytes > 0)
            {
                return bytes;
            }
        }

        return null;
    }

    /// <summary>
    /// Works out where an archive lives and what checksum we can hold it to.
    ///
    /// Order matters: a hash pinned in our catalog wins, then the digest GitHub publishes for
    /// the asset, then nothing. "Nothing" is a reported condition, not a failure — some
    /// publishers offer no checksum at all, and refusing to work with them would only mean the
    /// user installs by hand, unverified, with no record.
    /// </summary>
    public async Task<ResolvedDownload> ResolveAsync(LoaderDescriptor loader, LoaderAsset asset,
                                                     Catalog.LoaderBuild? build = null,
                                                     CancellationToken ct = default)
    {
        var repo = Catalog.LoaderOrigins.GitHubRepoFor(loader.Id);

        var url = !string.IsNullOrWhiteSpace(asset.Url)
            ? asset.Url
            : repo is not null && loader.GitHub is { } release && !string.IsNullOrWhiteSpace(asset.Name)
                ? GitHubAssets.BuildUrl(repo, release.Tag, asset.Name)
                : throw new InvalidOperationException(
                    $"The catalog entry for {loader.Display} has no download for this system.");

        // 🔴 **The last word on the address, whoever produced it.** Two paths reach this line: a
        // URL the publisher stated (GitHub's API, a Bleeding Edge href) and one we assembled from
        // the pinned repository. Checking the address rather than its provenance is what makes the
        // rule impossible to walk around — a field added later, a redirect written into an API
        // answer, a catalog still carrying a stale `url`: all of them end up here.
        //
        // ⚠ It refuses rather than falling back. Downloading something else instead would be a
        // decision made on the user's behalf about which code enters their game.
        if (!Catalog.DownloadOrigins.IsAllowedDownload(url))
        {
            throw new InvalidOperationException(
                $"Refusing to download {loader.Display} from {url}: that address is not one of "
                + "this loader's publishers. Nothing was fetched.");
        }

        // A build read from the publisher already carries whatever digest that publisher offers,
        // and calling it "pinned in the catalog" would credit us with a guarantee we did not make.
        // ⚠ No lookup by tag here either: the pinned tag names a different release entirely, so it
        // would answer with the digest of a file we are not downloading.
        if (build is { IsPinnedFallback: false })
        {
            return string.IsNullOrWhiteSpace(asset.Sha256)
                ? new ResolvedDownload(url, null, IntegrityLevel.None, asset.Bytes)
                : new ResolvedDownload(url, asset.Sha256.Trim().ToLowerInvariant(),
                                       IntegrityLevel.Published, asset.Bytes);
        }

        if (!string.IsNullOrWhiteSpace(asset.Sha256))
            return new ResolvedDownload(url, asset.Sha256.Trim().ToLowerInvariant(), IntegrityLevel.Pinned, asset.Bytes);

        if (repo is not null && loader.GitHub is { } source && !string.IsNullOrWhiteSpace(asset.Name))
        {
            var digests = await _assets.GetDigestsAsync(repo, source.Tag, ct).ConfigureAwait(false);
            if (digests is null)
                return new ResolvedDownload(url, null, IntegrityLevel.Unasked, asset.Bytes);
            if (digests.TryGetValue(asset.Name, out var digest))
                return new ResolvedDownload(url, digest, IntegrityLevel.Published, asset.Bytes);
        }

        return new ResolvedDownload(url, null, IntegrityLevel.None, asset.Bytes);
    }

    /// <summary>
    /// Where downloaded archives are kept between installs.
    ///
    /// ⚠ Beside the tool's other state, not in the game: what is cached is the same file for every
    /// game on this machine, and a copy per game would be the opposite of the point.
    /// </summary>
    public ArchiveCache ArchivesCache() => ArchiveCache.For(_platform.UserDataDirectory);

    /// <summary>Copies an extracted archive into the game, preserving its internal layout.</summary>
    private static void CopyTree(string sourceRoot, string targetPrefix, FileOperations files)
    {
        foreach (var source in Directory.EnumerateFiles(sourceRoot, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(sourceRoot, source).Replace('\\', '/');
            var target = string.IsNullOrEmpty(targetPrefix) ? relative : $"{targetPrefix}/{relative}";
            files.PlaceFile(source, target);
        }
    }

    /// <summary>
    /// Confirms the install is actually there. Returns null when healthy, or what is missing.
    /// Without this an interrupted extraction would be reported as a success, and the user would
    /// go looking for a bug in the mod instead of reinstalling.
    /// </summary>
    private static string? VerifyHealth(InstallPlan plan)
    {
        // Only what this plan claimed to put there. A loader-only install must not fail because
        // no plugin is present: "install the loader" is a complete request, and answering it with
        // "the plugin is missing" would refuse a job that succeeded.
        if (plan.InstallPlugin)
        {
            var pluginDll = Path.Combine(plan.Game.Path,
                plan.Loader.PluginDir.Replace('/', Path.DirectorySeparatorChar),
                LocalTranslationProbe.PluginAssemblyName);

            if (!File.Exists(pluginDll))
                return $"{LocalTranslationProbe.PluginAssemblyName} is not where it should be";
        }

        if (plan.InstallLoader)
        {
            var marker = plan.Loader.Detect.All.FirstOrDefault();
            if (marker is not null)
            {
                var path = Path.Combine(plan.Game.Path, marker.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(path) && !Directory.Exists(path)) return $"{marker} is missing";
            }
        }

        return null;
    }

    private string BuildSuccessMessage(InstallPlan plan, ConfigWriteResult? configured)
    {
        var lines = new List<string> { $"{plan.Game.Name} is ready." };

        // Said plainly, because writing into someone's game without telling them what changed is
        // how a tool loses trust — and because "why is my language wrong" is answered here.
        if (configured is { Written: true, Applied.Count: > 0 })
        {
            lines.Add($"Settings applied: {string.Join(", ", configured.Applied)}.");

            lines.Add(configured.WizardSkipped
                ? "UGT Mod's first-run questions are skipped: they are all answered."
                : "UGT Mod will still ask its first-run questions: some are not answered in Mod "
                  + "defaults yet.");
        }
        else if (configured is { Written: false })
        {
            lines.Add($"Settings could not be written ({configured.Failure}). The game is "
                    + "installed, and UGT Mod will ask its own questions on first launch.");
        }

        if (_platform.NeedsDllOverride(plan.Game) && plan.Loader.ProtonDllOverride is { } dll)
        {
            if (WinePrefixOverride.UserRegistry(plan.Game) is { } userReg
                && WinePrefixOverride.IsSet(userReg, dll, WinePrefixOverride.AppOf(plan.Game)))
            {
                lines.Add($"{(plan.Game.RunsUnderProton ? "Proton" : "Wine")} is set to load {plan.Loader.Display} for this game.");
            }
            else
            {
                // No prefix yet: it is created at the game's first launch.
                var (where, setting) = GameLaunch.DllOverrideAdvice(plan.Game, dll);
                lines.Add("One more step: UGT Mod does not load without it. " + where);
                lines.Add("  " + setting);
                if (plan.Game.RunsUnderProton)
                    lines.Add("Or start the game once, close it, and run Update: UGT Manager then sets it for you.");
            }
        }
        else if (NativeLaunch.Applies(plan.Game, _platform.OsId)
                 && !NativeLaunch.IsInPlace(plan.Game)
                 && NativeLaunch.Advice(plan.Game, plan.Loader) is { } native)
        {
            lines.Add("One more step: UGT Mod does not load without it. " + native.Where);
            lines.Add("  " + native.Setting);
        }

        // 🔴 **.Text, and only the ones that apply.** This printed the OBJECT — every reader got
        // "Note: UnityGameTranslator.Manager.Core.Model.LoaderWarning" and no way to tell whether
        // the install had gone wrong. It also skipped AppliesTo, which exists precisely so a note
        // about macOS never appears on Windows: a warning shown when it is not true teaches people
        // to skip warnings, which is the one habit they must not have.
        foreach (var warning in plan.Loader.Warnings)
        {
            if (!warning.AppliesTo(_platform.OsId, plan.Game.Runtime, plan.InstallLoader)) continue;
            lines.Add($"Note: {warning.Text}");
        }

        return string.Join(Environment.NewLine, lines);
    }

    private static void TryDeleteDirectory(string path)
    {
        // Staging cleanup is best effort — and a staging folder left behind is said.
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch (Exception ex) when (Reading.WriteFailed(ex)) { Faults.Say("InstallEngine.TryDeleteDirectory", ex, Sanitize.Path(path)); }
    }
}
