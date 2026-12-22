using System.Text.Json;
using UnityGameTranslator.Manager.Core.Model;
using UnityGameTranslator.Manager.Core.Platform;

namespace UnityGameTranslator.Manager.Core.Detection;

/// <summary>
/// Stores other than Steam. They give us a name and a path but no usable game id, so games found
/// here can still be installed — they just cannot be matched against the online catalog until
/// the user tells us which game it is.
/// </summary>
public sealed class StoreScanner
{
    private readonly IPlatform _platform;

    public StoreScanner(IPlatform platform) => _platform = platform;

    public IEnumerable<GameInstall> Scan()
    {
        foreach (var hint in _platform.ExtraGameRoots())
        {
            // ⚠ GOG used to be walked one level less than everything else, with nothing saying
            // why — so a GOG game shipped inside a subfolder was invisible where the same layout
            // was found anywhere else. One depth, decided in one place: UnityGameProbe.NestingDepth.
            var games = hint.Store switch
            {
                GameStore.Epic when Path.GetFileName(hint.Path) == EpicInstallations.FileName => ScanEpicInstallations(hint.Path),
                GameStore.Epic => ScanEpicManifests(hint.Path),
                _ => ScanFolder(hint.Path, hint.Store),
            };

            foreach (var game in games) yield return game;
        }
    }

    /// <summary>Epic's launcher since December 2026: every installation in one file (see EpicInstallations).</summary>
    private static IEnumerable<GameInstall> ScanEpicInstallations(string file)
    {
        var lines = new List<string>();
        try
        {
            // Shared for writing: the launcher may be adding a line at this moment.
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            while (reader.ReadLine() is { } line) lines.Add(line);
        }
        catch (Exception ex) when (Reading.Failed(ex))
        {
            // No Epic game can be listed from here: said.
            Faults.Say("StoreScanners Epic installations", ex, Sanitize.Path(file));
            yield break;
        }

        foreach (var entry in EpicInstallations.Read(lines))
        {
            if (!Directory.Exists(entry.Folder)) continue;

            // Same rule as the manifests below: several games in one folder, and the id names none of them.
            var games = UnityGameProbe.ProbeDeclaredFolder(entry.Folder, declaredName: null, GameStore.Epic);
            foreach (var game in games)
            {
                if (games.Count == 1) game.StoreAppId = entry.LaunchId;
                yield return game;
            }
        }
    }

    /// <summary>Epic's launcher before December 2026: one JSON manifest per installed game.</summary>
    private static IEnumerable<GameInstall> ScanEpicManifests(string manifestDir)
    {
        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(manifestDir, "*.item"); }
        catch (Exception ex) when (Reading.Failed(ex))
        {
            // No Epic game can be listed from here: said.
            Faults.Say("StoreScanners Epic manifests", ex, Sanitize.Path(manifestDir));
            yield break;
        }

        foreach (var file in files)
        {
            string? location = null;
            string? name = null;
            string? appName = null;

            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                var rootElement = doc.RootElement;
                if (rootElement.TryGetProperty("InstallLocation", out var loc)) location = loc.GetString();
                if (rootElement.TryGetProperty("DisplayName", out var dn)) name = dn.GetString();

                // The launcher's own id for this title. Read while the manifest is open: it is
                // what lets the game be started through Epic, which some titles insist on.
                if (rootElement.TryGetProperty("AppName", out var an)) appName = an.GetString();
            }
            catch (Exception ex) when (Reading.Failed(ex))
            {
                // One malformed manifest must not stop the scan — but its game is missing from the
                // list, and that is said.
                Faults.Say("StoreScanners Epic manifest", ex, Sanitize.Path(file));
                continue;
            }

            if (string.IsNullOrWhiteSpace(location) || !Directory.Exists(location)) continue;

            // Same rule as Steam: the manifest points at a folder, and the game is not always at
            // the top of it. Several games found means the manifest names none of them, so the
            // launcher's own id is not attached either — starting the wrong title through Epic is
            // worse than offering no shortcut at all.
            var games = UnityGameProbe.ProbeDeclaredFolder(location, name, GameStore.Epic);

            foreach (var game in games)
            {
                if (games.Count == 1) game.StoreAppId = appName;

                // Judged by GameInventory.ScanAll, with every other game, in parallel.
                yield return game;
            }
        }
    }

    /// <summary>
    /// A plain folder of games, walked to a bounded depth.
    ///
    /// ⚠ The walk itself lives in <see cref="UnityGameProbe.FindGameFolders"/> — it is the same
    /// walk Steam needs, and two copies of "how deep do we look" is how Steam came to have its own
    /// answer of zero.
    ///
    /// ⚠ Finds, does not judge: a caller that needs verdicts calls ModdabilityProbe.Evaluate — the
    /// scan does it for every game at once, in parallel; the folders window only counts.
    /// </summary>
    public static IEnumerable<GameInstall> ScanFolder(string root, GameStore store,
                                                      int maxDepth = UnityGameProbe.NestingDepth)
    {
        foreach (var folder in UnityGameProbe.FindGameFolders(root, maxDepth))
        {
            var game = UnityGameProbe.Probe(folder, null, store);
            if (game is null) continue;

            yield return game;
        }
    }
}
