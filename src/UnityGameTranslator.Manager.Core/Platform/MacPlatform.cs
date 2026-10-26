using System.Diagnostics;
using UnityGameTranslator.Manager.Core.Model;

namespace UnityGameTranslator.Manager.Core.Platform;

/// <summary>
/// macOS.
///
/// What differs from Linux and is handled here: Steam and the tool's own data live under
/// ~/Library/Application Support, the system's language is a preference rather than an environment
/// variable, and a game is a .app bundle (read by Detection.MacBundle, not here).
///
/// ⚠ What macOS does itself, so this adapter does not: UGT Manager ships as a .app bundle
/// (prepare-release.ps1), installed by moving it to Applications and removed by the Trash, and its
/// Info.plist declares the .ugtpack type, which the system registers. So no launcher, no entry in a
/// list of installed programs, no file-type registration from here — SelfInstaller refuses, saying
/// where to put the app. Every such answer below is "nothing", never a pretence of having done it.
/// </summary>
public sealed class MacPlatform : IPlatform
{
    public string OsId => "macos";

    /// <summary>
    /// The application's bundle. ⚠ One contract with prepare-release.ps1 ($macAppName), which packs
    /// it: the updater looks for exactly this folder in the archive it downloads.
    /// </summary>
    public const string AppBundleName = "UGT Manager.app";

    public GameArchitecture HostArchitecture => GameArchitectures.OfThisMachine;

    private static string Home =>
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    private static string ApplicationSupport => Path.Combine(Home, "Library", "Application Support");

    /// <summary>
    /// Steam keeps its own folder here, steamapps included; libraries on other drives are listed in
    /// its libraryfolders.vdf, which the Steam scanner reads from this root like on every system.
    /// </summary>
    public IEnumerable<string> SteamRoots()
    {
        var steam = Path.Combine(ApplicationSupport, "Steam");
        if (Directory.Exists(Path.Combine(steam, "steamapps"))) yield return steam;
    }

    /// <summary>
    /// Heroic's default folder, as on Linux. ⚠ Not /Applications: games installed there sit as bare
    /// bundles among every other application, and that folder would become "the game's folder" the
    /// loaders are written into.
    /// </summary>
    public IEnumerable<GameRootHint> ExtraGameRoots()
    {
        var heroic = Path.Combine(Home, "Games", "Heroic");
        if (Directory.Exists(heroic)) yield return new GameRootHint(heroic, GameStore.Manual);

        // 🔸 Windows games run through Wine on a Mac live inside a bottle's drive_c, where Windows
        // stores install them. Not tested with real bottles yet (2026-10-26): the folders are those
        // CrossOver and Whisky document, and the stores' Windows defaults.
        foreach (var bottles in new[]
                 {
                     Path.Combine(ApplicationSupport, "CrossOver", "Bottles"),
                     Path.Combine(Home, "Library", "Containers", "com.isaacmarovitz.Whisky", "Bottles"),
                 })
        {
            foreach (var root in WindowsGameFoldersIn(bottles)) yield return new GameRootHint(root, GameStore.Manual);
        }
    }

    private static IReadOnlyList<string> BottlesIn(string bottles)
    {
        try { return Directory.EnumerateDirectories(bottles).ToList(); }
        catch (Exception ex) when (Reading.Failed(ex))
        {
            // A bottle folder this account cannot read: its games are not listed — noted.
            Journal.Note("MacPlatform.ExtraGameRoots", $"{Sanitize.Path(bottles)}: not searched ({ex.GetType().Name})");
            return [];
        }
    }

    /// <summary>Where Steam, Epic and GOG put Windows games, in each bottle of a folder of bottles.</summary>
    private static IEnumerable<string> WindowsGameFoldersIn(string bottles)
    {
        if (!Directory.Exists(bottles)) yield break;

        foreach (var bottle in BottlesIn(bottles))
        {
            var drive = Path.Combine(bottle, "drive_c");
            foreach (var relative in new[]
                     {
                         Path.Combine("Program Files (x86)", "Steam", "steamapps", "common"),
                         Path.Combine("Program Files", "Steam", "steamapps", "common"),
                         Path.Combine("Program Files", "Epic Games"),
                         Path.Combine("Program Files (x86)", "GOG Galaxy", "Games"),
                         "GOG Games",
                     })
            {
                var folder = Path.Combine(drive, relative);
                if (Directory.Exists(folder)) yield return folder;
            }
        }
    }

    public string UserDataDirectory => Path.Combine(ApplicationSupport, "unitygametranslator-manager");

    /// <summary>$TMPDIR: per-user on macOS already, unlike /tmp on Linux.</summary>
    public string RuntimeStateDirectory => Path.GetTempPath();

    public string SelfInstallDirectory => Path.Combine(UserDataDirectory, "bin");

    public string ExecutableFileName => "unitygametranslator-manager";

    public IReadOnlyList<LauncherKind> LauncherKinds => [];

    public IReadOnlyList<string> CreateLauncher(LauncherKind kind, string executable) => [];

    public string? RegisterInstalled(ToolInstallation installation) => null;

    public void UnregisterInstalled(string registration)
    {
    }

    /// <summary>Nothing was registered, so nothing can be missing. See RegisterInstalled.</summary>
    public bool IsRegistered(string registration) => true;

    /// <summary>
    /// Null: on macOS a file type is declared by the application bundle's own Info.plist
    /// (prepare-release.ps1), which the system registers by itself — nothing is written from here.
    /// </summary>
    public IReadOnlyList<string>? RegisterPackType(ToolInstallation installation) => null;

    public void UnregisterPackType()
    {
    }

    public PackTypeState PackTypeStateFor(ToolInstallation installation) => PackTypeState.Absent;

    /// <summary>The .NET Desktop Runtime is a Windows product; a Windows game here runs inside Wine.</summary>
    public bool? HasDotnetDesktopRuntime(string majorVersion) => null;

    /// <summary>A Windows build here runs through Wine (CrossOver, Whisky, the Game Porting Toolkit).</summary>
    public bool NeedsDllOverride(GameInstall game) => game.IsWindowsBuild;

    /// <summary>
    /// The first of the languages chosen in the system's settings, as `defaults` prints them:
    /// <c>( "fr-FR", "en-US" )</c>. LANG is the fallback — a terminal sets it, a desktop launch
    /// usually does not.
    /// </summary>
    public string? SystemLanguage()
    {
        var listed = Commands.Output("defaults", ["read", "-g", "AppleLanguages"], TimeSpan.FromSeconds(5));
        if (FirstListed(listed) is { } preferred) return preferred;

        var lang = Environment.GetEnvironmentVariable("LANG");
        return string.IsNullOrWhiteSpace(lang) ? null : lang.Trim();
    }

    /// <summary>The first entry of a list as `defaults read` prints it, or null. Pure, for the checks.</summary>
    public static string? FirstListed(string? printed)
    {
        foreach (var raw in (printed ?? "").Split('\n'))
        {
            var entry = raw.Trim().Trim(',').Trim().Trim('"');
            if (entry.Length >= 2 && char.IsLetter(entry[0])) return entry;
        }
        return null;
    }

    /// <summary>
    /// Null: not read yet on macOS. Never blocking — the whole list of models is then shown with
    /// its requirements (see IPlatform).
    /// </summary>
    public long? VideoMemoryBytes() => null;

    /// <summary>The socle's one list for macOS — the folders the mod of a native game reads.</summary>
    public IEnumerable<string> FontFolders() =>
        UnityGameTranslator.Common.SystemFontFolders
            .For(UnityGameTranslator.Common.SystemFontFolders.Os.MacOs, home: Home)
            .Where(Directory.Exists);

    /// <summary>macOS keeps no table the mod reads: fonts are found by file name alone.</summary>
    public IEnumerable<(string Name, string Path)> RegisteredFonts() => [];

    /// <summary>
    /// 🔴 Every process, by the file it runs from: a native game's binary is inside its bundle,
    /// inside the game's folder. No name filter on purpose — the bundle's binary is named by its
    /// Info.plist, not by the bundle (see RunningGames). Precision beats speed here.
    ///
    /// ⚠ A Windows game under Wine runs Wine's program, outside the folder: it is recognised by the
    /// path Wine was given on its command line instead (MacWineProcesses).
    /// </summary>
    public bool IsGameRunning(GameInstall game)
    {
        if (string.IsNullOrEmpty(game.Path)) return false;

        if (game.IsWindowsBuild)
            return Detection.MacWineProcesses.CommandLines().Any(line => Detection.MacWineProcesses.Runs(line, game));

        // The real path: a process reports its file with every link resolved (/tmp reads as
        // /private/tmp, measured 2026-10-26), so a library reached through a link must be too.
        var root = Path.TrimEndingDirectorySeparator(Detection.RealPath.Of(game.Path)) + Path.DirectorySeparatorChar;
        var self = Environment.ProcessId;

        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                if (process.Id == self) continue;
                try
                {
                    var file = process.MainModule?.FileName;
                    if (file is not null && file.StartsWith(root, StringComparison.Ordinal)) return true;
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                    // A system process, another account's, or one that ended meanwhile: expected and
                    // irrelevant here — one line for all of them, as on Windows.
                    Journal.Note("MacPlatform.IsGameRunning", $"some processes could not be asked where they run from ({ex.GetType().Name})");
                }
            }
        }
        return false;
    }
}
