using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Api;
using UnityGameTranslator.Manager.Core.Detection;
using UnityGameTranslator.Manager.Core.Model;
using UnityGameTranslator.Manager.Core.Platform;

namespace UnityGameTranslator.Manager.Core.Install;

/// <summary>What the user chose to remove. Each level is opt-in and independent.</summary>
/// <param name="UserDataFiles">
/// Exactly which data files go, relative to the mod's folder — or null for "everything the
/// inventory found", which is what a caller that never asked should mean.
///
/// ⚠ A list, not a flag, because "delete my settings and translations" is several decisions
/// wearing one word: somebody may want the fonts gone and the translation kept, and the old
/// all-or-nothing forced them to choose between a stale config and losing work.
/// </param>
public sealed record UninstallChoice(
    bool RemovePlugin = true,
    bool RemoveLoader = false,
    bool RemoveUserData = false,
    IReadOnlyList<string>? UserDataFiles = null);

public sealed record UninstallOutcome(
    bool Success,
    string Message,
    IReadOnlyList<string> Removed,
    IReadOnlyList<string> Kept,

    /// <summary>
    /// Whether the translation was backed up one last time before being deleted.
    ///
    /// ⚠ A yes-or-no, where this used to be the path of a folder outside the game. Printing a path
    /// is an instruction to open a file manager; what somebody needs to hear is that it is where
    /// every other backup is, on a screen they have already seen.
    /// </summary>
    bool LastBackupTaken);

/// <summary>
/// What putting a game back the way it was did.
///
/// A record of its own rather than an UninstallOutcome with a flag: this act removes nothing, and
/// a screen reading "Removed" over a list of files that were WRITTEN is how the two came to be
/// confused in the first place.
/// </summary>
public sealed record RestoreOutcome(
    bool Success,
    string Message,
    IReadOnlyList<string> PutBack);

/// <summary>
/// Removes what we installed, and only that.
///
/// It works from the receipt, never from a list of what a loader is supposed to contain. Three
/// rules follow, and they are the whole point of the design:
///   1. a file is removed only if we wrote it AND its hash is unchanged — otherwise the user
///      edited it, so we leave it and say so;
///   2. a directory is removed only if we created it and it is now empty;
///   3. the loader goes only if we installed it and nothing else depends on it.
/// </summary>
public sealed class UninstallEngine
{
    private readonly IPlatform _platform;
    private readonly LoaderCatalogDocument _catalog;

    public UninstallEngine(IPlatform platform, LoaderCatalogDocument catalog)
    {
        _platform = platform;
        _catalog = catalog;
    }

    public event Action<string>? Status;

    /// <summary>What can be removed for this game, given what is actually installed.</summary>
    public UninstallChoice Available(GameInstall game)
    {
        var receipt = ReceiptStore.Read(game.Path);

        // ⚠ No receipt does not mean nothing of ours is here. A mod dropped in by hand, or put
        // there by a build script, or installed before receipts existed, left the one screen that
        // could remove it showing no button at all — so the answer to "how do I get rid of this"
        // was "edit the folder yourself".
        //
        // What we may act on then is strictly what we can RECOGNISE: our own assembly, by name, at
        // the two documented locations. Never a folder, never a sweep — those hold translations,
        // and nothing here has a record of who wrote them.
        if (receipt is null)
        {
            return FindUnrecordedPlugin(game) is null
                ? new UninstallChoice(false, false, false)
                : new UninstallChoice(RemovePlugin: true, RemoveLoader: false, RemoveUserData: true);
        }

        var loaderRemovable = receipt.Loader?.InstalledByUs == true
                              && CountForeignMods(game, receipt) == 0;

        return new UninstallChoice(
            RemovePlugin: receipt.Plugin is not null,
            RemoveLoader: loaderRemovable,
            RemoveUserData: true);
    }

    /// <summary>
    /// Our assembly sitting in this game with nothing claiming to have put it there, or null.
    ///
    /// ⚠ Recognised by NAME at the documented locations, never by sweeping a folder. It is the only
    /// thing we can be certain is ours without a receipt to read.
    /// </summary>
    private string? FindUnrecordedPlugin(GameInstall game)
    {
        // The installed loader first: it names the one folder our assembly belongs in.
        var detected = LoaderProbe.Detect(game.Path, _catalog);

        var candidates = detected is not null
            ? _catalog.Loaders.Where(l => l.Id == detected.Id)
            // 🔴 **No loader does not mean no plugin of ours.** Removing a loader and leaving the
            // assembly behind puts a game in exactly that state — and this method, which is the
            // only way to clean it, used to give up at the first line because it had no loader to
            // ask. The plugin was then unreachable from the tool that put it there: "no receipt,
            // and no assembly to remove", about a folder holding UnityGameTranslator.dll.
            //
            // Every loader the catalog knows is asked instead. Still by NAME, still only at the
            // documented locations — four folders looked at, never a sweep.
            : _catalog.Loaders;

        foreach (var descriptor in candidates)
        {
            if (LocalTranslationProbe.FindInstalledPlugin(game.Path, descriptor) is { } found)
                return Path.Combine(found.Directory, LocalTranslationProbe.PluginAssemblyName);
        }

        return null;
    }

    /// <summary>Which loader's layout this assembly was sitting in, judged by its folder.</summary>
    private LoaderDescriptor? LoaderOwning(string pluginPath)
    {
        var normalised = pluginPath.Replace(Path.DirectorySeparatorChar, '/');

        return _catalog.Loaders.FirstOrDefault(l =>
        {
            var dir = l.PluginDir.Replace(Path.DirectorySeparatorChar, '/').Trim('/');
            return dir.Length > 0
                   && normalised.Contains("/" + dir + "/", StringComparison.OrdinalIgnoreCase);
        });
    }

    /// <summary>The loader this game's install was built on, read from the receipt.</summary>
    private LoaderDescriptor? DescriptorFor(Receipt receipt) =>
        _catalog.Loaders.FirstOrDefault(l => l.Id == receipt.Loader?.Id)
        ?? _catalog.Loaders.FirstOrDefault(l => l.Id == receipt.Plugin?.Build);

    private static string Normalise(string path) => path.Replace('\\', '/').Trim('/');

    /// <summary>
    /// The loader's own folder at the top of the game — "BepInEx" — from where its plugins go, or
    /// null when that says nothing usable.
    ///
    /// 🔴 **The FIRST segment, not the parent of the plugin folder.** The cleanup of what a loader
    /// leaves behind (its cache, its log) used to look in the parent of `plugin_dir`, written when
    /// that was `BepInEx/plugins`. The catalog now gives the mod its own folder,
    /// `BepInEx/plugins/UnityGameTranslator`, so the parent became `BepInEx/plugins`: the cache and
    /// the log were looked for there, never found, and a "complete" uninstall left `BepInEx/` with
    /// both in it (2026-09-23). The first segment is the loader's tree whichever depth the plugin
    /// folder has.
    /// </summary>
    public static string? LoaderTree(string? pluginDir)
    {
        if (string.IsNullOrWhiteSpace(pluginDir)) return null;

        var first = Normalise(pluginDir).Split('/', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();

        // A plugin folder at the game root, or one written with dots, names no tree of the loader's.
        return first is null || first == "." || first == ".." || !Normalise(pluginDir).Contains('/') ? null : first;
    }

    /// <summary>
    /// The loader's own tree, read first from the file that tells its version — which always sits
    /// inside it (`BepInEx/core/…`, `MelonLoader/net6/…`) — and from the plugin folder otherwise.
    ///
    /// ⚠ The plugin folder alone cannot answer for MelonLoader: `Mods/` sits at the game root,
    /// beside `MelonLoader/`, not inside it. Reading only that left the whole MelonLoader tree —
    /// its logs, then the empty folder — behind every complete uninstall (2026-09-23).
    /// </summary>
    public static string? LoaderTree(LoaderDescriptor descriptor) =>
        LoaderTree(descriptor.Detect.VersionFile)
        ?? (descriptor.PluginDirShared ? null : LoaderTree(descriptor.PluginDir));

    /// <summary>
    /// What a loader WRITES while it runs, compiled in and keyed by its tree: inside the tree,
    /// removed whole; beside it at the game root, folders it creates on first launch and removed
    /// only while empty.
    ///
    /// ⚠ **Compiled in, not read from the catalog, on purpose.** Every name here is deleted; a list
    /// that arrives with the fetched catalog would be a list of deletions reaching every
    /// installation at its next launch — the same reason download addresses left the catalog
    /// (<see cref="Catalog.LoaderOrigins"/>). A new loader ships a binary anyway.
    /// </summary>
    private static readonly Dictionary<string, (string[] Inside, string[] EmptyBeside)> Produced =
        new(StringComparer.OrdinalIgnoreCase)
        {
            // BepInEx 6 IL2CPP adds interop/ and unity-libs/: assemblies generated at first launch,
            // regenerated at the next one.
            ["BepInEx"] = (new[] { "cache", "interop", "unity-libs", "LogOutput.log", "ErrorLog.log", "preloader.log" },
                           Array.Empty<string>()),
            ["MelonLoader"] = (new[] { "Latest.log", "Logs" }, new[] { "Mods", "Plugins", "UserLibs" }),
        };

    /// <summary>
    /// The tree <see cref="RemoveLoaderLeftovers"/> may clean for this loader: the one the catalog
    /// points at, and only when it is a key of <see cref="Produced"/>. Null otherwise — nothing
    /// is touched.
    /// </summary>
    public static string? CleanableTree(LoaderDescriptor descriptor) =>
        LoaderTree(descriptor) is { } tree && Produced.ContainsKey(tree) ? tree : null;

    /// <summary>The names <see cref="RemoveLoaderLeftovers"/> would take for a tree — for the checks.</summary>
    public static (IReadOnlyList<string> Inside, IReadOnlyList<string> EmptyBeside) ProducedBy(string tree) =>
        Produced.TryGetValue(tree, out var produced)
            ? (produced.Inside, produced.EmptyBeside)
            : (Array.Empty<string>(), Array.Empty<string>());

    /// <summary>True when <paramref name="candidate"/> is <paramref name="root"/> or sits inside it.</summary>
    private static bool IsWithin(string candidate, string root) =>
        root.Length > 0
        && (candidate.Equals(root, StringComparison.OrdinalIgnoreCase)
            || candidate.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Whether a directory is OURS to remove — the only question that may decide it.
    ///
    /// 🔴 **Not "did we create it".** That was the rule, and it is a different question with a
    /// different answer: `FileOperations.EnsureDirectory` records every level it brings into
    /// existence, so installing into a game whose loader had never run made us the creator of the
    /// LOADER's folder — `Mods/` for MelonLoader, `BepInEx/plugins/` for the others, neither of
    /// which ships inside its own archive. Uninstalling then took them away, and whether it did
    /// depended on nothing but whether the game had been launched once before: same product, same
    /// version, opposite outcome.
    ///
    /// So the answer is read from the catalog, which is where the layout is declared:
    ///   • `userdata_dir` and anything under it — ours, always;
    ///   • `plugin_dir` when it is NOT shared — ours (under BepInEx it is the same folder as
    ///     `userdata_dir`, which is why both are checked and neither is enough alone);
    ///   • our backup folder — ours;
    ///   • everything else, including every parent of those, belongs to the loader or the game.
    ///
    /// ⚠ An unknown loader answers "not ours" for everything but the backup folder. Refusing to
    /// remove a folder we cannot place is a leftover; removing one wrongly is somebody's install.
    /// </summary>
    private static bool OursToRemove(LoaderDescriptor? descriptor, string relativeDir)
    {
        var dir = Normalise(relativeDir);

        // The game folder itself is never a candidate, whatever a path with ".." might produce.
        if (dir.Length == 0 || dir.StartsWith("..", StringComparison.Ordinal)) return false;

        if (IsWithin(dir, Normalise(FileOperations.BackupDirectory))) return true;
        if (descriptor is null) return false;

        if (IsWithin(dir, Normalise(descriptor.UserDataDir))) return true;
        if (ModArchiveLayout.PatcherDirOf(descriptor) is { } patchers && IsWithin(dir, Normalise(patchers))) return true;

        return !descriptor.PluginDirShared && IsWithin(dir, Normalise(descriptor.PluginDir));
    }

    /// <summary>The recorded directories we may act on, in the recorded order.</summary>
    private static List<string> DirsOursToRemove(List<string> dirsCreated,
                                                 LoaderDescriptor? descriptor) =>
        dirsCreated.Where(d => OursToRemove(descriptor, d)).ToList();

    /// <summary>Removes an empty directory, but only one this uninstall owns.</summary>
    private static void TryRemoveEmptyDirectoryIfOurs(string gameRoot, LoaderDescriptor? descriptor,
                                                      string absoluteDirectory)
    {
        var relative = Path.GetRelativePath(gameRoot, absoluteDirectory);
        if (!OursToRemove(descriptor, relative)) return;

        FileOperations.TryRemoveEmptyDirectory(absoluteDirectory);
    }

    /// <summary>
    /// UGT Mod's patcher when no receipt names it — put there by hand, beside a plugin that was too. By name, like the
    /// plugin itself: alone, it would still run at every start of the game.
    /// </summary>
    private static void RemoveUnrecordedPatcher(string gameRoot, LoaderDescriptor? descriptor, ICollection<string> removed)
    {
        if (descriptor is null || ModArchiveLayout.PatcherDirOf(descriptor) is not { } dir) return;

        var folder = Path.Combine(gameRoot, dir.Replace('/', Path.DirectorySeparatorChar));
        var patcher = Path.Combine(folder, ModArchiveLayout.PatcherAssemblyName);
        if (!File.Exists(patcher)) return;

        File.Delete(patcher);
        removed.Add($"{dir}/{ModArchiveLayout.PatcherAssemblyName}");
        TryRemoveEmptyDirectoryIfOurs(gameRoot, descriptor, folder);
    }

    /// <summary>The folders this mod keeps its own things in, deepest concern first.</summary>
    private static IEnumerable<string> OurFolders(LoaderDescriptor descriptor)
    {
        var data = Normalise(descriptor.UserDataDir);
        if (data.Length > 0) yield return data;

        var plugin = Normalise(descriptor.PluginDir);
        if (!descriptor.PluginDirShared
            && plugin.Length > 0
            && !plugin.Equals(data, StringComparison.OrdinalIgnoreCase))
        {
            yield return plugin;
        }
    }

    /// <summary>
    /// Drops our own folders once they hold nothing — regardless of who created them.
    ///
    /// ⚠ Only while empty, so a file we failed to remove keeps its folder, and keeps it findable.
    /// </summary>
    private static void SweepOurEmptyFolders(GameInstall game, FileOperations files,
                                             LoaderDescriptor? descriptor, List<string> removed)
    {
        if (descriptor is null) return;

        foreach (var relative in OurFolders(descriptor))
        {
            // ⚠ Through the guard, never Path.Combine: these names come from the fetched catalog,
            // and this method deletes. See FileOperations.TryResolveInsideGame.
            if (!files.TryResolveInsideGame(relative, out var root)) continue;
            if (!Directory.Exists(root)) continue;

            try
            {
                foreach (var directory in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories)
                                                   .OrderByDescending(d => d.Length))
                {
                    FileOperations.TryRemoveEmptyDirectory(directory);
                }

                if (FileOperations.TryRemoveEmptyDirectory(root)) removed.Add(relative + "/");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Tidying, never a reason to fail an uninstall — said, since the folder stays.
                Faults.Say("UninstallEngine.SweepOurEmptyFolders", ex, relative);
            }
        }
    }

    /// <summary>Drops our backup folder once nothing is left in it. Safe to call at any time.</summary>
    private static void SweepEmptyBackups(GameInstall game)
    {
        var root = Path.Combine(game.Path, FileOperations.BackupDirectory);
        if (!Directory.Exists(root)) return;

        try
        {
            foreach (var directory in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories)
                                               .OrderByDescending(d => d.Length))
            {
                FileOperations.TryRemoveEmptyDirectory(directory);
            }

            FileOperations.TryRemoveEmptyDirectory(root);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Tidying, never a reason to fail an uninstall — said, since the folder stays.
            Faults.Say("UninstallEngine.SweepEmptyBackups", ex);
        }
    }

    public UninstallOutcome Apply(GameInstall game, UninstallChoice choice)
    {
        var receipt = ReceiptStore.Read(game.Path);
        if (receipt is null)
        {
            // Nothing recorded, but our assembly is here: remove that one file and say so. The
            // data is deliberately left alone — with no receipt we cannot tell a translation
            // somebody wrote from one they downloaded, and the screen that asks about data is the
            // one that knows.
            if (choice.RemovePlugin && FindUnrecordedPlugin(game) is { } orphan)
            {
                try
                {
                    File.Delete(orphan);

                    // The folder only if it is ours. With no receipt we judge it from the loader
                    // whose layout the assembly was sitting in — and when that cannot be told,
                    // nothing is removed. See OursToRemove.
                    var owner = LoaderOwning(orphan);
                    TryRemoveEmptyDirectoryIfOurs(game.Path, owner, Path.GetDirectoryName(orphan)!);

                    var name = Path.GetRelativePath(game.Path, orphan).Replace('\\', '/');

                    // ⚠ With no loader left in this game, the tree it ran from answers to nobody:
                    // a cache, a log and a row of empty folders no program will ever open again.
                    // This is the state a game lands in when the loader went first and the
                    // assembly stayed — so it is where the leftovers have to be swept, and the
                    // only pass that will ever come here.
                    var swept = new List<string> { name };
                    RemoveUnrecordedPatcher(game.Path, owner, swept);
                    if (LoaderProbe.Detect(game.Path, _catalog) is null)
                        RemoveLoaderLeftovers(game, owner, swept);

                    SweepEmptyBackups(game);

                    // ⚠ Noted even with no receipt to close: an entry may exist from an install
                    // whose receipt has since gone, and if none does, "something of ours was taken
                    // out of this folder on that date" is still the answer somebody will want.
                    new InstallLedger(_platform).RememberRemoval(game.Path);

                    return new UninstallOutcome(true,
                        $"Removed {name}. It was not installed by UnityGameTranslator Manager, so "
                        + "nothing else was touched — your settings and translations are still there.",
                        swept, Array.Empty<string>(), false);
                }
                catch (Exception ex)
                {
                    return new UninstallOutcome(false,
                        $"The plugin could not be removed ({ex.Message}).",
                        Array.Empty<string>(), Array.Empty<string>(), false);
                }
            }

            return new UninstallOutcome(false,
                "No install receipt here, and no UnityGameTranslator assembly to remove.",
                Array.Empty<string>(), Array.Empty<string>(), false);
        }

        if (_platform.IsGameRunning(game))
        {
            return new UninstallOutcome(false, "The game is running. Close it and try again.",
                Array.Empty<string>(), Array.Empty<string>(), false);
        }

        var removed = new List<string>();
        var kept = new List<string>();
        var lastBackupTaken = false;
        var files = new FileOperations(game.Path);

        // ⚠ Read NOW, while the receipt still describes the install. `receipt.Plugin` is set to null
        // a few lines below, and the sweep that needs this runs after that point.
        var descriptor = DescriptorFor(receipt);

        // User data first: it is the only irreplaceable thing here, so its last backup is taken
        // before anything else is touched, even if the rest fails afterwards.
        if (choice.RemoveUserData)
        {
            // ⚠ The session BEFORE the files. The marker is one of the files about to go, and
            // deleting it only forgets the session — it does not end it. What is left behind is a
            // browser tab still accepting saves into a session for a game folder that no longer
            // exists, and a slot held on the site until it expires a day later.
            EndAnyEditSession(game, receipt);

            lastBackupTaken = RemoveUserData(game, receipt, choice, removed, kept);
        }

        if (choice.RemovePlugin)
        {
            if (receipt.Plugin is not null)
            {
                // 🔴 **Filtered, because `DirsCreated` answers the wrong question.** It records what
                // we MATERIALISED, which is not what we OWN: install a mod into a game whose loader
                // has never run and we are the ones who bring `Mods/` — MelonLoader's own folder —
                // into existence. Removing it later took away a folder the loader owns and the user
                // drops mods into, and whether that happened depended on nothing more than whether
                // the game had been launched once before. See OursToRemove.
                RemoveRecorded(files, receipt.Plugin.Files,
                               DirsOursToRemove(receipt.Plugin.DirsCreated, descriptor), removed, kept);
                receipt.Plugin = null;
            }

            // 🔴 **A receipt that does not mention the plugin does not mean there is none.**
            // Installing the loader alone writes a receipt with no Plugin section — that is a real
            // plan, and the ordinary one on a game whose mod was already current. Uninstalling
            // then walked straight past our own assembly and reported success: the folder still
            // held UnityGameTranslator.dll, and nothing said so.
            //
            // Recognised by NAME at the documented locations, exactly as the no-receipt path does.
            // Never a folder and never a sweep — those hold translations.
            if (FindUnrecordedPlugin(game) is { } orphan)
            {
                try
                {
                    File.Delete(orphan);
                    removed.Add(Path.GetRelativePath(game.Path, orphan)
                                    .Replace(Path.DirectorySeparatorChar, '/'));
                    TryRemoveEmptyDirectoryIfOurs(game.Path, descriptor,
                                                  Path.GetDirectoryName(orphan)!);
                }
                catch (Exception ex)
                {
                    kept.Add($"{Path.GetFileName(orphan)} ({ex.GetType().Name})");
                }
            }

            try
            {
                RemoveUnrecordedPatcher(game.Path, descriptor, removed);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                kept.Add($"{ModArchiveLayout.PatcherAssemblyName} ({ex.GetType().Name})");
            }
        }

        // 🔴 **The .NET libraries we added, BEFORE the loader.** Taking our entry out of the loader's
        // configuration gives it back its original bytes, and only then does the loader's own receipt
        // recognise the file as its own to remove. The other order leaves a configuration file that
        // reads as "changed since install" and stays behind for ever.
        //
        // ⚠ They go with the loader, or with the mod when only the mod needed them. A game whose
        // mscorlib stops the LOADER itself keeps them while the loader stays: removing them would
        // leave a loader that cannot start, which is not what "remove the mod" asked for.
        if (receipt.RuntimeLibraries is { } libraries)
        {
            var loaderGoing = choice.RemoveLoader && receipt.Loader is { InstalledByUs: true }
                              && CountForeignMods(game, receipt) == 0;
            var onlyTheModNeedsThem = game.RuntimeLibraries?.LoaderCannotStart != true;

            if (loaderGoing || (choice.RemovePlugin && onlyTheModNeedsThem))
            {
                RuntimeLibrariesInstaller.Remove(game, libraries, removed, kept);
                receipt.RuntimeLibraries = null;
            }
        }

        if (choice.RemoveLoader && receipt.Loader is { InstalledByUs: true } loader)
        {
            var foreign = CountForeignMods(game, receipt);
            if (foreign > 0)
            {
                kept.Add($"{loader.Id} (kept: {Composition.Amount(foreign, "other mod", "other mods")} still use it)");
            }
            else
            {
                RemoveRecorded(files, loader.Files, loader.DirsCreated, removed, kept);
                receipt.Loader = null;

                // What the loader produced while it ran. Only now: with the loader gone and no
                // other mod left, a cache and a log answer to nothing.
                RemoveLoaderLeftovers(game, _catalog.Loaders.FirstOrDefault(l => l.Id == loader.Id),
                                      removed);
            }
        }

        // 🔴 **Our own folders, once nothing of ours is left in them — whoever created them.**
        //
        // Deliberately NOT driven by `DirsCreated`, and deliberately here rather than inside the
        // steps above. Two reasons, and each one produced a real leftover:
        //   • a folder that already existed when we first wrote into it is absent from that list,
        //     so an emptied `UserData/UnityGameTranslator/` stayed behind as a shell bearing our
        //     name after an uninstall that had removed everything in it;
        //   • under BepInEx the plugin and the data share ONE folder, so it only becomes empty
        //     once the data pass AND the assembly have both gone — neither step can see that on
        //     its own.
        SweepOurEmptyFolders(game, files, descriptor, removed);

        // The start file goes with our loader: without the loader it would start nothing.
        if (receipt.StartFile is { } start && receipt.Loader is null)
        {
            try
            {
                NativeLaunch.Remove(game.Path, start, removed);
                receipt.StartFile = null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                kept.Add($"the start file in place of {start.Executable} (could not be changed: {e.Message})");
            }
        }

        // The macOS links and setting go with our loader, like the start file: they serve nothing else.
        if (receipt.MacLayout is { } layout && receipt.Loader is null)
        {
            try
            {
                MacIl2CppLayout.Remove(game.Path, layout, removed, kept);
                receipt.MacLayout = null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                kept.Add($"the BepInEx links and setting for macOS (could not be changed: {e.Message})");
            }
        }

        // The Wine override we wrote for the loader goes when nothing of ours needs it any more:
        // our loader removed, or the last of our files gone. Put back as it was, not deleted
        // blindly — the prefix may have held a value of its own before.
        if (receipt.WineOverride is { } wine
            && (receipt.Loader is null || (receipt.Plugin is null && receipt.Loader.InstalledByUs != true)))
        {
            try
            {
                WinePrefixOverride.Restore(wine);
                removed.Add($"the {wine.Dll} setting in this game's Wine prefix");
                receipt.WineOverride = null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                kept.Add($"the {wine.Dll} setting in this game's Wine prefix (could not be changed: {e.Message})");
            }
        }

        // 🔴 **No restore here.** Uninstalling removes what we put in. Putting back what the game
        // had before is a different act and belongs to a different verb.
        //
        // It used to happen inside this one, silently: somebody asking to remove the mod loader
        // had it removed and its predecessor written back in the same breath, ended up with a
        // loader still detected, and read that as a failed uninstall. Two acts behind one button
        // cannot be told apart by the person pressing it — so they are two buttons.
        var waiting = BackedUpFiles(game).Count;

        // The receipt stays only while it still describes something WE installed. A record of a
        // loader that was already there is not an install of ours: keeping it would make the
        // tool believe it manages a game it no longer touches.
        var ledger = new InstallLedger(_platform);

        if (receipt.Plugin is null && receipt.Loader?.InstalledByUs != true && receipt.RuntimeLibraries is null
            && receipt.WineOverride is null && receipt.StartFile is null && receipt.MacLayout is null)
        {
            ReceiptStore.Delete(game.Path);
            FileOperations.TryRemoveEmptyDirectory(
                Path.Combine(game.Path, FileOperations.BackupDirectory));

            // 🔴 The moment the folder stops being able to answer for itself. Without this line the
            // tool forgets it was ever here — which is exactly the hole found on 2026-09-04, when
            // establishing what had happened to a game took reading file creation timestamps.
            ledger.RememberRemoval(game.Path);
        }
        else
        {
            ReceiptStore.Write(game.Path, receipt);

            // Something of ours is still here — the entry goes back to describing an install.
            ledger.Remember(receipt);
        }

        var message = removed.Count == 0
            ? "Nothing was removed."
            : $"Removed {Composition.Amount(removed.Count, "item", "items")}.";
        if (kept.Count > 0) message += $" {kept.Count} left in place — see the details.";

        // ⚠ Said, not done. These are files this game had before we replaced them: leaving them
        // in a hidden folder without a word would be losing them by silence.
        if (waiting > 0)
        {
            // Names the button as it reads on the game's page ("Restore files (N)"); it used to
            // name one that had been renamed twice since.
            message += $" {Composition.Amount(waiting, "file", "files")} this game had before {(waiting == 1 ? "is" : "are")} kept. "
                     + "\"Restore files\" brings them back.";
        }

        return new UninstallOutcome(true, message, removed, kept, lastBackupTaken);
    }

    /// <summary>
    /// Takes out the .NET libraries this tool added, and nothing else — the Compatibility card's own
    /// verb. The loader and the mod stay; the receipt goes on describing them.
    ///
    /// ⚠ Offered even while the game still lacks them, because it is the way back if a game behaves
    /// differently with them in place. Said in the confirmation: the mod stops at load afterwards.
    /// </summary>
    public UninstallOutcome RemoveRuntimeLibraries(GameInstall game)
    {
        var receipt = ReceiptStore.Read(game.Path);
        if (receipt?.RuntimeLibraries is not { } libraries)
        {
            return new UninstallOutcome(false, "No .NET libraries were added to this game by UnityGameTranslator Manager.",
                Array.Empty<string>(), Array.Empty<string>(), false);
        }

        if (_platform.IsGameRunning(game))
        {
            return new UninstallOutcome(false, "The game is running. Close it and try again.",
                Array.Empty<string>(), Array.Empty<string>(), false);
        }

        var removed = new List<string>();
        var kept = new List<string>();

        RuntimeLibrariesInstaller.Remove(game, libraries, removed, kept);
        receipt.RuntimeLibraries = null;

        var ledger = new InstallLedger(_platform);
        if (receipt.Plugin is null && receipt.Loader?.InstalledByUs != true)
        {
            ReceiptStore.Delete(game.Path);
            ledger.RememberRemoval(game.Path);
        }
        else
        {
            ReceiptStore.Write(game.Path, receipt);
            ledger.Remember(receipt);
        }

        var message = removed.Count == 0
            ? "Nothing was removed."
            : $"Removed {Composition.Amount(removed.Count, "item", "items")}.";
        if (kept.Count > 0) message += $" {kept.Count} left in place — see the details.";

        return new UninstallOutcome(true, message, removed, kept, false);
    }

    /// <summary>
    /// Removes recorded files whose content still matches what we wrote, then the directories we
    /// created, deepest first and only while empty.
    /// </summary>
    private void RemoveRecorded(FileOperations files, List<ReceiptFile> recorded,
                                List<string> dirsCreated, List<string> removed, List<string> kept)
    {
        foreach (var file in recorded)
        {
            string path;
            try { path = files.ResolveInsideGame(file.Path); }
            catch (Exception ex) { kept.Add($"{file.Path} ({ex.Message})"); continue; }

            if (!File.Exists(path)) continue; // already gone: nothing to report

            // A changed hash means the user (or another tool) rewrote this file. Deleting it
            // would destroy work we never made.
            //
            // ⚠ Except our own assemblies, and the exception is the point of the rule rather than a
            // hole in it. What this guard protects is WORK — a translation, a config, a font
            // somebody replaced. UnityGameTranslator.dll is none of those: a different hash there
            // means a build from elsewhere, a dev deployment, a partial update. Keeping it made
            // "Uninstall" leave the mod running in a game it claimed to have cleaned, which is the
            // one outcome this button must never produce.
            var name = Path.GetFileName(file.Path);
            var ours = name.Equals(LocalTranslationProbe.PluginAssemblyName, StringComparison.OrdinalIgnoreCase)
                       || name.Equals(ModArchiveLayout.PatcherAssemblyName, StringComparison.OrdinalIgnoreCase);

            var current = FileOperations.HashFile(path);
            if (!ours && !string.Equals(current, file.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                kept.Add($"{file.Path} (changed since install — left untouched)");
                continue;
            }

            try
            {
                File.Delete(path);
                removed.Add(file.Path);
                Status?.Invoke($"Removed {file.Path}");
            }
            catch (Exception ex)
            {
                kept.Add($"{file.Path} ({ex.GetType().Name})");
            }
        }

        foreach (var dir in Enumerable.Reverse(dirsCreated))
        {
            // A path the guard refuses is one this never deletes; one that cannot be removed is said
            // by TryRemoveEmptyDirectory itself — a directory someone else is using.
            if (files.TryResolveInsideGame(dir, out var full) && FileOperations.TryRemoveEmptyDirectory(full))
                removed.Add(dir + "/");
        }
    }

    /// <summary>
    /// What this game had before we replaced it, still held aside — relative paths, game order.
    ///
    /// Empty when we never overwrote anything, which is the ordinary case: a game with no loader
    /// of its own gets one written into empty space and has nothing to put back.
    /// </summary>
    public static IReadOnlyList<string> BackedUpFiles(GameInstall game)
    {
        var root = Path.Combine(game.Path, FileOperations.BackupDirectory);
        if (!Directory.Exists(root)) return Array.Empty<string>();

        try
        {
            return Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
                            .Select(f => Path.GetRelativePath(root, f)
                                             .Replace(Path.DirectorySeparatorChar, '/'))
                            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                            .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A folder we cannot read is a folder we cannot offer to restore from — and the offer
            // missing from the screen is explained here.
            Faults.Say("UninstallEngine.BackedUpFiles", ex);
            return Array.Empty<string>();
        }
    }

    /// <summary>
    /// Of those, the ones that are actually MISSING from the game right now — what a restore would
    /// really write.
    ///
    /// 🔴 **Not the same number as <see cref="BackedUpFiles"/>, and showing that one was the
    /// mistake.** A game still installed has every one of those paths occupied, so restoring would
    /// write nothing at all — while a button reading "(98)" beside it announced ninety-eight
    /// changes. It counted what is STORED; the only figure worth showing is what would HAPPEN.
    ///
    /// Empty therefore means "nothing to put back", which is the ordinary state of an installed
    /// game and the reason the offer should not appear there at all.
    /// </summary>
    public static IReadOnlyList<string> RestorableFiles(GameInstall game)
    {
        var files = new FileOperations(game.Path);

        var missing = new List<string>();
        foreach (var relative in BackedUpFiles(game))
        {
            // A path the guard refuses is one we would not write to either.
            if (files.TryResolveInsideGame(relative, out var full) && !File.Exists(full)) missing.Add(relative);
        }

        return missing;
    }

    /// <summary>
    /// Puts back what this game had before UnityGameTranslator Manager replaced it.
    ///
    /// 🔴 **Its own act, on purpose, and never folded into an uninstall.** Removing our files and
    /// writing somebody's previous loader back are opposite motions; performed together they leave
    /// a person who asked for a clean game looking at a loader and concluding the tool failed.
    ///
    /// ⚠ Skips any path that exists again: something is using it, and overwriting that would be
    /// this method doing the very thing it exists to undo.
    /// </summary>
    public RestoreOutcome PutBackWhatWasHere(GameInstall game)
    {
        // A running game holds its loader's files open: put back now, they would half-land.
        if (GameWrites.WhyNotNow(_platform, game) is { } running)
            return new RestoreOutcome(false, running, Array.Empty<string>());

        var files = new FileOperations(game.Path);
        var notRestored = new List<string>();
        var restored = RestoreBackups(game, files, notRestored);

        // 🔴 The files that could not be put back are said (2026-10-07): the count alone read as a
        // complete restore while some of the game's own files were still sitting in the backup.
        var stuck = notRestored.Count == 0
            ? ""
            : $" {Composition.Amount(notRestored.Count, "file", "files")} could not be put back and stay in "
              + $"{FileOperations.BackupDirectory}: {string.Join(", ", notRestored)}.";

        return new RestoreOutcome(
            restored.Count > 0,
            restored.Count == 0 && notRestored.Count == 0
                ? "Nothing to restore: UGT Manager did not replace any file of this game."
                : $"Restored {Composition.Amount(restored.Count, "file", "files")} this game had before.{stuck}",
            restored);
    }

    /// <param name="notRestored">Receives each backed-up file that could not be moved back — the
    /// cause of each is in the journal.</param>
    private List<string> RestoreBackups(GameInstall game, FileOperations files, List<string> notRestored)
    {
        var restored = new List<string>();

        var backupRoot = Path.Combine(game.Path, FileOperations.BackupDirectory);
        if (!Directory.Exists(backupRoot)) return restored;

        // Folder by folder: a subfolder that cannot be read is said and skipped, where the lazy
        // AllDirectories walk threw out of this loop and stopped the restore at that point.
        foreach (var backup in Reading.FilesUnder(backupRoot, "UninstallEngine.RestoreBackups walk"))
        {
            var relative = Path.GetRelativePath(backupRoot, backup).Replace('\\', '/');
            try
            {
                var target = files.ResolveInsideGame(relative);
                if (File.Exists(target)) continue; // still in use by something we kept

                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Move(backup, target);
                restored.Add(relative);
            }
            // InvalidOperationException: ResolveInsideGame refusing a path that would leave the game.
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                // Leaving a backup in place is safe; losing the original is not — but it is said,
                // to the journal and to the caller, who names the file on screen.
                Faults.Say("UninstallEngine.RestoreBackups", ex, relative);
                notRestored.Add(relative);
            }
        }

        // ⚠ The folder itself, once it holds nothing. It is ours, it is hidden, and a game left
        // with an empty .ugt-manager-backup after a full uninstall is a trace of a tool somebody
        // has just removed. Only when empty: a backup we failed to restore stays, and stays
        // findable.
        try
        {
            foreach (var directory in Directory.EnumerateDirectories(backupRoot, "*", SearchOption.AllDirectories)
                                               .OrderByDescending(d => d.Length))
            {
                FileOperations.TryRemoveEmptyDirectory(directory);
            }

            FileOperations.TryRemoveEmptyDirectory(backupRoot);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Tidying. Never a reason to report a failed restore — and never unsaid.
            Faults.Say("UninstallEngine.RestoreBackups tidy", ex);
        }

        return restored;
    }

    /// <summary>
    /// What the loader PRODUCED while it ran — caches and logs — once the loader itself is gone.
    ///
    /// 🔴 **Not "files we installed", and that is why nothing removed them.** The rule this class
    /// rests on is that we only delete what we wrote; a cache written by BepInEx on its first
    /// launch was never ours. But once the loader is removed and no other mod is left, those files
    /// answer to nothing at all — an uninstall that reports success and leaves BepInEx/cache,
    /// BepInEx/LogOutput.log and a tree of empty folders has not finished.
    ///
    /// ⚠ **config/ is deliberately kept.** It holds settings — BepInEx's own, and any other mod's
    /// that ever ran here. Caches and logs regenerate in seconds; a configuration does not, and
    /// somebody reinstalling later would notice its absence and not know why.
    /// </summary>
    private static void RemoveLoaderLeftovers(GameInstall game, LoaderDescriptor? descriptor,
                                              List<string> removed)
    {
        if (descriptor is null) return;

        // 🔴 **Nothing deleted here is named by the fetched catalog.** The catalog only picks WHICH
        // compiled entry of <see cref="Produced"/> applies, through the tree it points at; a tree
        // that is not one of those keys — `premiumbowling_Data`, `UserData`, `C:` — ends the pass
        // before anything is touched. Before that rule the tree came straight from the catalog
        // and the empty-folder sweep below would have walked whatever folder it named.
        var files = new FileOperations(game.Path);

        if (CleanableTree(descriptor) is not { } tree
            || !Produced.TryGetValue(tree, out var produced)
            || !files.TryResolveInsideGame(tree, out var root)
            || !Directory.Exists(root)
            || IsLink(root))
        {
            return;
        }

        // Folders the loader owns at the game root, only while empty: anything still in one belongs
        // to another mod, and CountForeignMods refused the removal before we ever got here.
        // MelonLoader's Mods/ is one of them — the LOADER's, which is why every plugin uninstall
        // leaves it alone; once the loader is gone it answers to nobody.
        foreach (var name in produced.EmptyBeside)
        {
            if (files.TryResolveInsideGame(name, out var beside)
                && FileOperations.TryRemoveEmptyDirectory(beside))
            {
                removed.Add(name + "/");
            }
        }

        foreach (var name in produced.Inside)
        {
            var path = Path.Combine(root, name);

            try
            {
                // A link is removed as a link: its target is somebody else's folder.
                if (Directory.Exists(path)) Directory.Delete(path, recursive: !IsLink(path));
                else if (File.Exists(path)) File.Delete(path);
                else continue;

                removed.Add(Path.GetRelativePath(game.Path, path)
                                .Replace(Path.DirectorySeparatorChar, '/'));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A log still held open by a crashed game is not a failed uninstall — but what
                // stayed behind is said.
                Faults.Say("UninstallEngine.loader leftovers", ex, name);
            }
        }

        // Never through a link: an empty folder at the other end is not the loader's.
        var walk = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
        };

        foreach (var directory in Directory.EnumerateDirectories(root, "*", walk)
                                           .OrderByDescending(d => d.Length))
        {
            FileOperations.TryRemoveEmptyDirectory(directory);
        }

        FileOperations.TryRemoveEmptyDirectory(root);
    }

    private static bool IsLink(string path) =>
        File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);

    /// <summary>
    /// End a browser session open on this game before its translation is removed.
    ///
    /// ⚠ Only one we can prove is ours to end. A marker whose key does not decrypt belongs to
    /// another account of this computer; we are already refusing to write into their setup, and
    /// closing their editor would be the same trespass by another route.
    ///
    /// ⚠ Best effort, and deliberately not awaited into a failure: an uninstall must not be
    /// blocked by a site that does not answer. What is at stake is a slot on the site, not the
    /// user's data — the data is copied aside a few lines below.
    /// </summary>
    private void EndAnyEditSession(GameInstall game, Receipt receipt)
    {
        var descriptor = _catalog.Loaders.FirstOrDefault(l => l.Id == receipt.Loader?.Id)
                         ?? _catalog.Loaders.FirstOrDefault(l => l.Id == receipt.Plugin?.Build);
        if (descriptor is null) return;

        var marker = EditSessionMarkers.Read(game.Path, descriptor);
        if (marker is null || !marker.Endable) return;

        try
        {
            if (!new EditSessionClient().CloseAsync(marker.ModKey!).Wait(TimeSpan.FromSeconds(5)))
                Journal.Note("UninstallEngine.EndAnyEditSession", "UGT Website did not answer within five seconds; the session expires on its own");
        }
        catch (AggregateException ex)
        {
            // Unreachable site. The session then expires on its own; stopping an uninstall over it
            // would be a worse answer than letting it lapse — said, all the same.
            Faults.Say("UninstallEngine.EndAnyEditSession", ex.GetBaseException());
        }
    }

    /// <summary>
    /// Deletes what was ticked, and takes one last backup first when the history survives.
    ///
    /// 🔴 **Nothing is copied out of the game any more.** Every ticked file used to be copied to
    /// `%LOCALAPPDATA%\…\removed\&lt;game&gt;-&lt;stamp&gt;\` before being deleted: one folder per
    /// uninstall, never listed, never bounded, never restorable, and holding the only copies of
    /// translations somebody had explicitly asked to delete. A safety net nobody can reach is not
    /// one — it is an accumulating pile of other people's work with a path printed once.
    ///
    /// What replaces it is the folder that already has a screen, a bound and a Restore button: when
    /// the backups are NOT among what is being deleted, the translation is backed up one last time,
    /// reason <see cref="BackupReason.Removed"/>, and that backup stays with the game. When the
    /// backups ARE ticked, nothing is kept — which is the explicit request, said in figures in the
    /// confirmation before anything is touched.
    ///
    /// ⚠ Settings are no longer copied anywhere either, and that is deliberate: `config.json`
    /// carries the API token, and stashing an identity in an unlisted folder for ever is the
    /// opposite of what the rest of this project does with secrets. Its group already promises the
    /// honest outcome — the mod asks again from scratch — and a token is revocable server-side.
    /// </summary>
    /// <returns>Whether a last backup was taken, so the caller can say so.</returns>
    private bool RemoveUserData(GameInstall game, Receipt receipt, UninstallChoice choice,
                                List<string> removed, List<string> kept)
    {
        var descriptor = _catalog.Loaders.FirstOrDefault(l => l.Id == receipt.Loader?.Id)
                         ?? _catalog.Loaders.FirstOrDefault(l => l.Id == receipt.Plugin?.Build);
        if (descriptor is null) return false;

        var userData = UserDataInventory.FolderFor(game.Path, descriptor);
        if (userData is null) return false;

        var chosen = choice.UserDataFiles
                     ?? UserDataInventory.Scan(game.Path, descriptor)
                                         .SelectMany(g => g.Items)
                                         .Select(i => i.RelativePath)
                                         .ToList();

        if (chosen.Count == 0) return false;

        // ⚠ **Before a single file goes**, and only when there is somewhere for it to survive. Taken
        // with the fonts and images: they are on the same list, so a backup without them would
        // restore a translation nobody can read.
        //
        // ⚠ Automatic rather than deliberate, like every other removal — the row reads "When the
        // translation was removed", so it is recognisable and can be pressed into Keep. The cost is
        // that five later replacements would age it out; the alternative, a deliberate backup, has
        // a full list to refuse against and would make this act behave two different ways.
        var keepingHistory = !chosen.Any(UserDataInventory.IsBackup);
        var lastBackupTaken = false;

        if (keepingHistory
            && chosen.Any(r => r.Equals(LocalTranslationProbe.TranslationFileName,
                                        StringComparison.OrdinalIgnoreCase)))
        {
            var backup = TranslationBackupStore.TakeAutomatic(game.Path, descriptor, BackupReason.Removed,
                                                              withAssets: true);

            // 🔴 **A removal does not go on without the copy that protects it** (2026-10-07). The
            // answer was ignored and "backed up one last time" was announced whatever happened —
            // then the translation was deleted. Nothing of the selection goes: the fonts and images
            // are only worth deleting together with the translation that names them. Same rule as
            // RestoreBackups below: leaving a file in place is safe, losing the only copy is not.
            if (backup == TranslationBackupStore.TakeResult.Failed)
            {
                kept.Add($"UGT Mod's folder, {Composition.Amount(chosen.Count, "file", "files")}. "
                         + "Not deleted: the translation could not be backed up first.");
                return false;
            }
            lastBackupTaken = backup == TranslationBackupStore.TakeResult.Taken;
        }

        foreach (var relative in chosen)
        {
            var source = Path.Combine(userData, relative.Replace('/', Path.DirectorySeparatorChar));

            // ⚠ Never outside the mod's folder, whatever the list says. A relative path is data,
            // and data that walks up with ".." would have this delete something it never listed.
            var full = Path.GetFullPath(source);
            if (!full.StartsWith(Path.GetFullPath(userData), StringComparison.OrdinalIgnoreCase))
            {
                kept.Add($"{relative} (outside UGT Mod's folder)");
                continue;
            }

            if (!File.Exists(full)) continue;

            // ⚠ The last backup was taken above, out of this loop, so this one only deletes. Copying
            // here is what produced the unreachable pile: a file at a time, into a folder chosen by
            // a timestamp, with no idea what the set added up to.
            try
            {
                File.Delete(full);
                removed.Add(relative);
            }
            catch (Exception ex)
            {
                kept.Add($"{relative} ({ex.GetType().Name})");
            }
        }

        // ⚠ The empty folders are NOT swept here any more — see SweepOurEmptyFolders, called once
        // at the end of Apply. Under BepInEx this folder also holds the assembly, so sweeping from
        // here could only ever reach the sub-folders: the root stays occupied until the plugin step
        // has run, and that step is the next one. Doing it in one place afterwards is the only
        // position from which the whole answer is visible.
        return lastBackupTaken;
    }

    /// <summary>Mods other than ours sharing the loader. Any of them blocks removing it.</summary>
    private int CountForeignMods(GameInstall game, Receipt receipt) =>
        ForeignMods(game, receipt).Count;

    /// <summary>
    /// The same neighbours, named — so a refusal can be shown rather than merely counted.
    ///
    /// ⚠ An unknown layout answers with one unnamed neighbour rather than none. Reporting "nothing
    /// depends on this" about a folder we cannot read is the mistake that costs somebody else's
    /// mods, and it is the one direction this must never fail in.
    /// </summary>
    public IReadOnlyList<string> ForeignMods(GameInstall game, Receipt? receipt = null)
    {
        receipt ??= ReceiptStore.Read(game.Path);

        var descriptor = _catalog.Loaders.FirstOrDefault(l => l.Id == receipt?.Loader?.Id);
        if (descriptor is null) return new[] { "another mod (this loader's layout is unknown here)" };

        return LoaderProbe.Detect(game.Path, _catalog)?.ForeignMods ?? Array.Empty<string>();
    }

}
