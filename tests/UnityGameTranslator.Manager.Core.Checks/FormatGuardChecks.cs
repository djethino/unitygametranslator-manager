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

    // a file whose CONTENT is of the format 2 and whose stamp says 1 (a term marked in a format 1 file, a line of the format 2 merged into one)
    private const string V2UnderStamp1 = "{\"_engine_version\":1,\"_uuid\":\"u\",\"Engine\":{\"v\":\"Moteur\",\"t\":\"V\",\"term\":true}}";
    private const string ListsUnderStamp1 = "{\"_engine_version\":1,\"_uuid\":\"u\",\"_lists\":{\"lists\":{},\"tokens\":[]},\"Hello\":{\"v\":\"Bonjour\",\"t\":\"A\"}}";

    /// <summary>🔴 The format of a file is that of what it contains, never less than its stamp: one function for the door of a game and for the publication.</summary>
    public static void ContentNotStamp()
    {
        Program.Section("A file's format is that of its content, never less than its stamp");
        Program.Check(FormatGuard.FormatOf(V2UnderStamp1) == 2 && FormatGuard.FormatOf(ListsUnderStamp1) == 2 && FormatGuard.StampOf(V2UnderStamp1) == 1,
            "a line with a field of the format 2, or a _lists section, makes the file format 2 whatever it says", $"{FormatGuard.FormatOf(V2UnderStamp1)} {FormatGuard.FormatOf(ListsUnderStamp1)}");
        Program.Check(FormatGuard.FormatOf(V1) == 1 && FormatGuard.FormatOf(V2) == 2 && FormatGuard.FormatOf("{\"_engine_version\":2,\"_uuid\":\"u\"}") == 2 && FormatGuard.FormatOf("not json") == 1,
            "a plain format 1 file stays 1; the stamp is a floor (a file stamped 2 is 2); text that is not a file is 1", "");
        Program.Check(FormatGuard.Refusal(1, V2UnderStamp1) is { } && FormatGuard.Refusal(2, V2UnderStamp1) is null,
            "the door of a game refuses a content of the format 2 stamped 1 for a mod that reads 1, and lets it in for one that reads 2", FormatGuard.Refusal(1, V2UnderStamp1) ?? "");

        // the publication asks the same function
        var standing = new UnityGameTranslator.Manager.Core.Api.LineageStanding(UnityGameTranslator.Manager.Core.Api.PublishOutcome.NewTranslation, null, null, null);
        Program.Check(standing.FormatWall(FormatGuard.FormatOf(V2UnderStamp1)) is { } && standing.FormatWall(FormatGuard.FormatOf(V1)) is null,
            "a server that keeps the format 1 meets a wall for a content of the format 2 stamped 1, and none for a format 1 file", standing.FormatWall(FormatGuard.FormatOf(V2UnderStamp1)) ?? "");

        // what this tool writes says what it holds
        string stamped = FormatGuard.Stamped(V2UnderStamp1);
        Program.Check(FormatGuard.StampOf(stamped) == 2 && FormatGuard.Stamped(V1) == V1 && FormatGuard.Stamped(V2) == V2,
            "a file whose stamp is under its content is stamped with its content; one that is not is the same text, byte for byte", "");

        // the writers: a mod that reads 2 is a copy of the socle's assembly under the plugin's name; one that reads 1 has no such assembly
        string game = Path.Combine(Path.GetTempPath(), "ugt-check-stamp-" + Guid.NewGuid().ToString("N"));
        try
        {
            var descriptor = new LoaderDescriptor { Id = "bepinex5", PluginDir = "BepInEx/plugins", UserDataDir = "BepInEx/plugins/UnityGameTranslator" };
            var install = new GameInstall { Name = "stamp", Path = game };
            string plugin = Path.Combine(game, "BepInEx", "plugins", "UnityGameTranslator");
            Directory.CreateDirectory(plugin);
            string file = Path.Combine(plugin, LocalTranslationProbe.TranslationFileName);
            var installer = new TranslationInstaller(platform: null);

            var refused = installer.WriteMerged(install, descriptor, V2UnderStamp1, V1, serverHash: null, aheadOfServer: 0);
            Program.Check(!refused.Written && !File.Exists(file), "a merge whose content is of the format 2, stamped 1, is refused for a game with no mod reading 2: nothing is written", refused.Failure ?? "");

            File.Copy(typeof(TranslationFormat).Assembly.Location, Path.Combine(plugin, LocalTranslationProbe.PluginAssemblyName));
            var merged = installer.WriteMerged(install, descriptor, V2UnderStamp1, V1, serverHash: null, aheadOfServer: 0);
            Program.Check(merged.Written && FormatGuard.StampOf(File.ReadAllText(file)) == 2, "for a game whose mod reads 2 a merged file is written with the stamp of its content", merged.Failure ?? "");
            File.Delete(file);
            var laid = installer.Install(install, descriptor, V2UnderStamp1, serverHash: null);
            Program.Check(laid.Written && FormatGuard.StampOf(File.ReadAllText(file)) == 2, "so is an installed one", laid.Failure ?? "");
            var edited = installer.WriteEditedSession(install, descriptor, V1, V2UnderStamp1);
            Program.Check(edited.Written && FormatGuard.StampOf(File.ReadAllText(file)) == 2, "so is one that came back from the browser's editor", edited.Failure ?? "");
        }
        finally { if (Directory.Exists(game)) Directory.Delete(game, true); }
    }

    /// <summary>The Manager reads the fields of the format 2 as the file holds them: the socle's own hash vectors, line for line.</summary>
    public static void ReadsTheFieldsOfTheFormat2()
    {
        Program.Section("The fields of the format 2 are read, and hash as the socle says");
        var path = ConfigContractChecks.Find("common", "corpus", "rules", "sync.json");
        var cases = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path!))!["cases"]!.AsArray().Where(c => c!["op"]!.GetValue<string>() == "content_hash" && c["out"] is System.Text.Json.Nodes.JsonValue
            // the serialiser alone, on lines that still hold a CR: this tool's reader makes them LF before it hashes (LineEndingChecks), as the contract says
            && !c["id"]!.GetValue<string>().Contains("carriage-return")).ToList();
        int wrong = 0, v2 = 0;
        var detail = new List<string>();
        foreach (var c in cases)
        {
            var input = c!["in"]!;
            var root = new System.Text.Json.Nodes.JsonObject { ["_uuid"] = input["uuid"]!.GetValue<string>() };
            foreach (var line in input["lines"]!.AsObject()) root[line.Key] = line.Value?.DeepClone();
            var read = LocalTranslationProbe.ReadFile(root.ToJsonString())!.Value;
            string hash = UnityGameTranslator.Common.ContentHash.Of(read.Lines, read.Uuid ?? "");
            if (c["id"]!.GetValue<string>().Contains("/v2-")) v2++;
            if (hash != c["out"]!.GetValue<string>()) { wrong++; detail.Add(c["id"]!.GetValue<string>()); }
        }

        Program.Check(wrong == 0 && v2 >= 10, $"every content_hash vector of the socle ({cases.Count}, {v2} of them of the format 2) hashes the same through this tool's reader", string.Join(", ", detail));
    }
}
