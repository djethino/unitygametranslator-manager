using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Detection;
using UnityGameTranslator.Manager.Core.Install;
using UnityGameTranslator.Manager.Core.Model;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>
/// 🔴 A game receives only the format its installed mod reads. A file of the format 2 laid in a game whose mod reads the format 1 would be read as a format 1 without a word: every door that puts a
/// translation file into a game asks ONE guard, and a refused write touches nothing (no file, no backup).
/// </summary>
internal static class FormatGuardChecks
{
    private const string V1 = "{\"_uuid\":\"u\",\"Hello\":{\"v\":\"Bonjour\",\"t\":\"A\"}}";
    private const string V2 = "{\"_engine_version\":2,\"_uuid\":\"u\",\"Hello\":{\"v\":\"Bonjour\",\"t\":\"A\"}}";

    public static void Doors()
    {
        Program.Section("A game receives only the format its mod reads");

        Program.Check(FormatGuard.FormatOf(V1) == 1 && FormatGuard.FormatOf(V2) == 2 && FormatGuard.FormatOf("{\"_engine_version\":0}") == 1 && FormatGuard.FormatOf("not json") == 1,
            "a file's format is its _engine_version: absent, 0 or unreadable is 1", "");
        Program.Check(FormatGuard.Refusal(1, V2) == "UGT Mod in this game reads format 1. This file is format 2. Update UGT Mod, or use Export." && FormatGuard.Refusal(2, V2) is null && FormatGuard.Refusal(1, V1) is null && FormatGuard.Refusal(2, V1) is null,
            "a format the mod does not read is refused with the two formats and the way out; one it reads, or an older one, is not", FormatGuard.Refusal(1, V2) ?? "");

        Program.Check(TranslationFormat.Unannounced == 1 && new UnityGameTranslator.Manager.Core.Model.GameReport { Game = new GameInstall { Name = "none", Path = "none" } }.ModReadsFormat == TranslationFormat.Unannounced,
            "a game with no mod is held to the format 1 a mod nobody announced reads, never to this Manager's own", "");

        string game = Path.Combine(Path.GetTempPath(), "ugt-check-format-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(game);
            var descriptor = new LoaderDescriptor { Id = "bepinex5", UserDataDir = "BepInEx/plugins/UnityGameTranslator" };
            var installer = new TranslationInstaller(platform: null);
            var install = new GameInstall { Name = "format", Path = game };
            string folder = Path.Combine(game, "BepInEx", "plugins", "UnityGameTranslator");
            string file = Path.Combine(folder, LocalTranslationProbe.TranslationFileName);

            // no mod installed: the game is held to what this socle reads (1), so a format 2 is refused at every door and nothing is written
            var refused = installer.Install(install, descriptor, V2, serverHash: null);
            Program.Check(!refused.Written && refused.Failure!.StartsWith("UGT Mod in this game reads format 1", StringComparison.Ordinal) && !File.Exists(file) && !Directory.Exists(Path.Combine(folder, "backups")),
                "Install refuses a format 2: nothing is written and no backup is taken", refused.Failure ?? "");
            var merged = installer.WriteMerged(install, descriptor, V2, V2, serverHash: null, aheadOfServer: 0);
            Program.Check(!merged.Written && merged.Failure!.StartsWith("UGT Mod in this game reads format 1", StringComparison.Ordinal) && !File.Exists(file), "so does a merge", merged.Failure ?? "");

            string backup = Path.Combine(game, "old-backup.json");
            File.WriteAllText(backup, V2);
            var restored = TranslationInstaller.Restore(game, descriptor, backup);
            Program.Check(!restored.Written && restored.Failure!.StartsWith("UGT Mod in this game reads format 1", StringComparison.Ordinal) && !File.Exists(file) && File.Exists(backup), "and the restore of a backup: the backup stays where it is", restored.Failure ?? "");

            // a format 1 goes through as it always did
            var ordinary = installer.Install(install, descriptor, V1, serverHash: null);
            Program.Check(ordinary.Written && File.Exists(file), "a format 1 is installed as before", ordinary.Failure ?? "");
        }
        finally { if (Directory.Exists(game)) Directory.Delete(game, true); }
    }

    /// <summary>🔴 An ancestor is the PUBLISHED version: only a file a server hash names writes one. A Smart file never was published.</summary>
    public static void Ancestor()
    {
        Program.Section("An ancestor is written only for a published version");
        string game = Path.Combine(Path.GetTempPath(), "ugt-check-ancestor-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(game);
            var descriptor = new LoaderDescriptor { Id = "bepinex5", UserDataDir = "BepInEx/plugins/UnityGameTranslator" };
            var installer = new TranslationInstaller(platform: null);
            var install = new GameInstall { Name = "ancestor", Path = game };
            string folder = Path.Combine(game, "BepInEx", "plugins", "UnityGameTranslator");
            string ancestor = Path.Combine(folder, LocalTranslationProbe.AncestorFileName);
            const string V1 = "{\"_uuid\":\"u\",\"Hello\":{\"v\":\"Bonjour\",\"t\":\"A\"}}";

            var published = installer.Install(install, descriptor, V1, serverHash: new string('a', 64));
            Program.Check(published.Written && File.Exists(ancestor) && File.ReadAllText(ancestor) == V1, "a download (a server hash names it) keeps its ancestor: what was written IS the published version", published.Failure ?? "");

            var smart = installer.Install(install, descriptor, V1.Replace("\"u\"", "\"other\""), serverHash: null, installedFrom: "UGT Manager (Smart)");
            Program.Check(smart.Written && !File.Exists(ancestor), "a Smart file, never published, leaves no ancestor, and the one of the other lineage is removed", smart.Failure ?? "");

            var again = installer.Install(install, descriptor, V1, serverHash: null);
            Program.Check(again.Written && !File.Exists(ancestor), "and none is created where there was none", again.Failure ?? "");
        }
        finally { if (Directory.Exists(game)) Directory.Delete(game, true); }
    }
}
