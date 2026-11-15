using System.Text.Json.Nodes;
using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Install;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>
/// A pass completes the translation a person made (decided by the user, 2026-11-15): what a person stands behind is the SAME node of their file, what nobody validated may be replaced,
/// the file's own metadata stays, and the file says what it holds. Synthetic texts: never a game's.
/// </summary>
internal static class SmartCompletionChecks
{
    private const string Mine = """
    {
      "_engine_version": 1, "_uuid": "own-lineage", "_game": { "name": "Synthetic", "steam_id": "1" },
      "_source_language": "English", "_target_language": "French",
      "_forked_from": { "site_id": 12, "hash": "h" }, "_local_changes": 5, "_metadata_dirty": true,
      "_fonts": { "Some SDF": { "enabled": true, "fallback": "Other" } }, "_exclusions": [ { "x": 1 } ],
      "Engine": { "v": "Moteur", "t": "V", "i": 1 },
      "Wheel": { "v": "Pneu de vélo", "t": "H", "i": 2 },
      "Keep": { "v": "Keep", "t": "S", "i": 3 },
      "Door": { "v": "Porte (machine)", "t": "A", "i": 4 },
      "Gate": { "v": "Portail", "t": "A", "i": 5 },
      "Old": { "v": "Ancien", "t": "A", "i": 6 },
      "Captured": { "v": "", "t": "H", "i": 7 },
      "Plain": "Simple",
      "Mod text": { "v": "interface", "t": "M", "i": 8 },
      "Left Click": { "v": "Clic gauche", "t": "V", "i": 9 }
    }
    """;

    private const string Pass = """
    {
      "_engine_version": 2, "_uuid": "pass-lineage",
      "_variables": [], "_lists": { "lists": {}, "tokens": [] },
      "Engine": { "v": "Machine moteur", "t": "A", "i": 1, "term": true },
      "Wheel": { "v": "Roue", "t": "A", "i": 2 },
      "Keep": { "v": "Autre", "t": "A", "i": 3 },
      "Door": { "v": "Porte", "t": "A", "i": 4 },
      "Gate": { "v": "Portail", "t": "A", "i": 5 },
      "Captured": { "v": "Capturé", "t": "A", "i": 6 },
      "Plain": { "v": "Simple", "t": "A", "i": 7, "term": true },
      "Left click": { "v": "Clic gauche (autre casse)", "t": "A", "i": 8 },
      "Window": { "v": "Fenêtre", "t": "A", "i": 9 },
      "Fuel": { "v": "Carburant", "t": "A", "i": 10, "term": true }
    }
    """;

    private static JsonObject Obj(string json) => JsonNode.Parse(json)!.AsObject();

    public static void CompletesWithoutTouchingWhatIsValidated()
    {
        Program.Section("A pass completes a person's translation and touches nothing they validated");
        var done = SmartCompletion.Of(Mine, Pass);
        Program.Check(done.Json is not null && done.Failure is null, "two readable files give a completed file", done.Failure ?? "");
        var mine = Obj(Mine);
        var file = Obj(done.Json!);

        Program.Check(new[] { "Engine", "Wheel", "Keep", "Left Click", "Mod text" }.All(k => k == "Engine" ? file[k]!["v"]!.ToString() == "Moteur" && file[k]!["t"]!.ToString() == "V" && file[k]!["i"]!.ToString() == "1"
                                                                                             : JsonNode.DeepEquals(file[k], mine[k])),
            "a line a person stands behind (V, H with words, S, the mod's own M) is the same JSON as in their file: nothing but the mark of a term may be added", "");
        Program.Check(file["Engine"]!["term"]!.GetValue<bool>() && file["Engine"]!["v"]!.ToString() == "Moteur", "their line that is a term receives the mark, its text and its tag stay", file["Engine"]!.ToJsonString());
        Program.Check(file["Door"]!["v"]!.ToString() == "Porte" && file["Door"]!["t"]!.ToString() == "A" && file["Door"]!["i"]!.ToString() == "4",
            "an unvalidated line the pass says otherwise is replaced, its rank kept", file["Door"]!.ToJsonString());
        Program.Check(JsonNode.DeepEquals(file["Gate"], mine["Gate"]) && JsonNode.DeepEquals(file["Old"], mine["Old"]),
            "one it says the same, or does not have, stays as it was", "");
        Program.Check(file["Captured"]!["v"]!.ToString() == "Capturé", "a capture nobody wrote (an H with nothing in it) is filled by the pass", file["Captured"]!.ToJsonString());
        Program.Check(file["Plain"]!["v"]!.ToString() == "Simple" && file["Plain"]!["term"]!.GetValue<bool>(), "a bare line is an unvalidated A that carries the mark when it is a term", file["Plain"]!.ToJsonString());
        Program.Check(file["Left click"]!["v"]!.ToString() == "Clic gauche (autre casse)" && file["Left Click"]!["v"]!.ToString() == "Clic gauche",
            "a key that differs by one letter is another line: both are in the file, nothing is merged", "");
        Program.Check(file["Window"]!["i"]!.GetValue<int>() == 11 && file["Fuel"]!["i"]!.GetValue<int>() == 12 && file["Fuel"]!["term"]!.GetValue<bool>() && file["Window"]!["t"]!.ToString() == "A",
            "new lines come after the file's own, tagged A, ranked from the highest rank it has", $"{file["Window"]} {file["Fuel"]}");

        Program.Check(done.Result is { NewLines: 3, ValidatedKept: 4, Replaced: 2, Marked: 2 }, "the counts are the file's and the pass's", done.Result is { } r ? $"{r.NewLines} {r.ValidatedKept} {r.Replaced} {r.Marked}" : "");
        Program.Check(done.Announcement == "3 new lines · 4 validated lines kept · 2 unvalidated lines replaced · 2 lines marked as terms", "the announcement says it before anything is written", done.Announcement ?? "");

        Program.Check(file["_uuid"]!.ToString() == "own-lineage" && file["_forked_from"]!["site_id"]!.GetValue<int>() == 12 && file["_fonts"]!["Some SDF"]!["fallback"]!.ToString() == "Other"
                      && file["_exclusions"]!.AsArray().Count == 1 && file["_source_language"]!.ToString() == "English" && file["_metadata_dirty"]!.GetValue<bool>(),
            "the file's own lineage, origin, fonts, exclusions and languages stay: completing is a local change like an edit", "");
        Program.Check(file["_local_changes"]!.GetValue<int>() == 5 + 3 + 2 + 2, "the count of unpublished lines rises by the new, the replaced and the marked", file["_local_changes"]!.ToString());
        Program.Check(file["_engine_version"]!.GetValue<int>() == 2 && file["_lists"] is not null, "a file that holds terms and the game's lists says it is of the format 2, and the file's own stamp is raised", file["_engine_version"]!.ToString());
    }

    public static void RefusesWhatItCannotPutTogether()
    {
        Program.Section("What cannot be put together is refused, said, and writes nothing");
        const string withVariable = """{ "_uuid": "u", "_variables": [ { "id": 1, "name": "Gold", "class": "Wallet", "path": "gold" } ], "A": { "v": "a", "t": "V" } }""";
        const string otherVariable = """{ "_uuid": "p", "_variables": [ { "id": 1, "name": "Gems", "class": "Wallet", "path": "gems" } ], "A": { "v": "a", "t": "A" } }""";
        var refused = SmartCompletion.Of(withVariable, otherVariable);
        Program.Check(refused.Json is null && refused.Failure!.Contains("variable", StringComparison.Ordinal), "a game variable both declare under one number, differently, is refused: the lines citing it would read another", refused.Failure ?? "");

        var same = SmartCompletion.Of(withVariable, withVariable.Replace("\"V\"", "\"A\""));
        Program.Check(same.Json is not null, "the same variable declared twice is the same variable", same.Failure ?? "");
        Program.Check(SmartCompletion.Of("not json", Pass).Json is null && SmartCompletion.Of(Mine, "[]").Json is null, "a file that is not a translation is refused, never read as an empty one", "");

        var brought = SmartCompletion.Of("""{ "_uuid": "u", "A": { "v": "a", "t": "V" } }""", """{ "_uuid": "p", "_variables": [ { "id": 2, "name": "Gems", "class": "Wallet", "path": "gems" } ], "B": { "v": "b", "t": "A" } }""");
        Program.Check(Obj(brought.Json!)["_variables"]!.AsArray().Count == 1, "a variable the file does not hold comes in with the lines that cite it", "");
    }

    /// <summary>🔴 Apply waits for something only when the game's file does not already hold the pass: a second click would write the same lines again and take a backup of them.</summary>
    public static void NothingWaitsOnceApplied()
    {
        Program.Section("Nothing waits once the game's file holds the pass");
        var completed = SmartCompletion.Of(Mine, Pass).Json!;
        Program.Check(SmartCompletion.WouldChange(Mine, Pass, SmartStart.FromTranslation) && !SmartCompletion.WouldChange(completed, Pass, SmartStart.FromTranslation),
            "completing: the person's file waits for the pass, the completed file does not", "");
        var zero = SmartCompletion.Of(Mine, Pass, fromZero: true).Json!;
        Program.Check(SmartCompletion.WouldChange(Mine, Pass, SmartStart.ZeroLinesOnly) && !SmartCompletion.WouldChange(zero, Pass, SmartStart.ZeroLinesOnly),
            "zero, lines only: the same", "");
        Program.Check(SmartCompletion.WouldChange(Mine, Pass, SmartStart.ZeroEverything) && !SmartCompletion.WouldChange(Pass, Pass, SmartStart.ZeroEverything),
            "zero, everything: the file waits until it holds exactly the pass's lines", "");
        Program.Check(SmartCompletion.WouldChange(null, Pass, SmartStart.FromTranslation) && SmartCompletion.WouldChange("not json", Pass, SmartStart.FromTranslation),
            "a game with no translation always has something to put; a file that cannot be compared is not said to be done", "");
        var edited = Obj(completed); edited["Window"]!["v"] = "Autre";
        Program.Check(SmartCompletion.WouldChange(edited.ToJsonString(), Pass, SmartStart.FromTranslation), "a line of the pass altered after it was applied is an unvalidated line the pass would replace again: something waits", "");
    }

    public static void StartFromZero()
    {
        Program.Section("Start from zero, lines only: the lines go, everything else stays");
        var zero = SmartCompletion.Of(Mine, Pass, fromZero: true);
        var file = Obj(zero.Json!);
        var mine = Obj(Mine);
        Program.Check(file["Engine"]!["v"]!.ToString() == "Machine moteur" && file["Wheel"]!["v"]!.ToString() == "Roue" && file["Keep"]!["v"]!.ToString() == "Autre" && !file.ContainsKey("Old"),
            "the lines of the game the file held, validated or not, are the pass's now; one the pass has not is gone", file["Engine"]!.ToJsonString());
        Program.Check(JsonNode.DeepEquals(file["Mod text"], mine["Mod text"]), "the mod's own interface line stays: it is not a line of the game", "");
        Program.Check(file["_uuid"]!.ToString() == "own-lineage" && file["_forked_from"] is not null && file["_fonts"]!["Some SDF"]!["fallback"]!.ToString() == "Other" && file["_exclusions"]!.AsArray().Count == 1,
            "the identity, the fonts and the exclusions stay", "");
        Program.Check(zero.Result is { NewLines: 10, ValidatedKept: 0, Replaced: 0 }, "every line of the pass comes in as new", zero.Result is { } r ? $"{r.NewLines} {r.ValidatedKept} {r.Replaced}" : "");
    }

    public static void WritesAsASmartCompletion()
    {
        Program.Section("A completed translation is written like any other: guarded, backed up, ancestor left alone");
        var done = SmartCompletion.Of(Mine, Pass);
        string game = Path.Combine(Path.GetTempPath(), "ugt-check-completed-" + Guid.NewGuid().ToString("N"));
        try
        {
            var descriptor = new UnityGameTranslator.Manager.Core.Model.LoaderDescriptor { Id = "bepinex5", PluginDir = "BepInEx/plugins", UserDataDir = "BepInEx/plugins/UnityGameTranslator" };
            var install = new UnityGameTranslator.Manager.Core.Model.GameInstall { Name = "completed", Path = game };
            string folder = Path.Combine(game, "BepInEx", "plugins", "UnityGameTranslator");
            Directory.CreateDirectory(folder);
            string file = Path.Combine(folder, UnityGameTranslator.Manager.Core.Detection.LocalTranslationProbe.TranslationFileName);
            string ancestor = Path.Combine(folder, UnityGameTranslator.Manager.Core.Detection.LocalTranslationProbe.AncestorFileName);
            File.WriteAllText(file, Mine);
            File.WriteAllText(ancestor, "{\"_uuid\":\"own-lineage\"}");
            var installer = new TranslationInstaller(platform: null);

            var refused = installer.WriteCompleted(install, descriptor, done.Json!);
            Program.Check(!refused.Written && File.ReadAllText(file) == Mine && !Directory.Exists(Path.Combine(folder, "backups")),
                "a game whose mod does not read the format 2 gets nothing: the file is as it was and no backup is taken", refused.Failure ?? "");

            File.Copy(typeof(TranslationFormat).Assembly.Location, Path.Combine(folder, UnityGameTranslator.Manager.Core.Detection.LocalTranslationProbe.PluginAssemblyName));
            var written = installer.WriteCompleted(install, descriptor, done.Json!);
            var back = UnityGameTranslator.Manager.Core.Install.TranslationBackupStore.List(game, descriptor);
            Program.Check(written.Written && Obj(File.ReadAllText(file))["Fuel"] is not null && File.ReadAllText(ancestor) == "{\"_uuid\":\"own-lineage\"}",
                "for a mod that reads it the file is written and the ancestor is untouched", written.Failure ?? "");
            Program.Check(back.Count == 1 && back[0].Reason == BackupReason.SmartCompleted, "the file as it was is kept, under its own reason", back.Count == 1 ? back[0].Reason.ToString() : back.Count.ToString());
        }
        finally { if (Directory.Exists(game)) Directory.Delete(game, true); }
    }

    public static void StartFromZeroEverythingEndToEnd()
    {
        Program.Section("Start from zero, everything: the pass's file takes the file's place, and what was there is backed up");
        string game = Path.Combine(Path.GetTempPath(), "ugt-check-everything-" + Guid.NewGuid().ToString("N"));
        try
        {
            var descriptor = new UnityGameTranslator.Manager.Core.Model.LoaderDescriptor { Id = "bepinex5", PluginDir = "BepInEx/plugins", UserDataDir = "BepInEx/plugins/UnityGameTranslator" };
            var install = new UnityGameTranslator.Manager.Core.Model.GameInstall { Name = "everything", Path = game };
            string folder = Path.Combine(game, "BepInEx", "plugins", "UnityGameTranslator");
            Directory.CreateDirectory(folder);
            File.Copy(typeof(TranslationFormat).Assembly.Location, Path.Combine(folder, UnityGameTranslator.Manager.Core.Detection.LocalTranslationProbe.PluginAssemblyName));
            string file = Path.Combine(folder, UnityGameTranslator.Manager.Core.Detection.LocalTranslationProbe.TranslationFileName);
            string ancestor = Path.Combine(folder, UnityGameTranslator.Manager.Core.Detection.LocalTranslationProbe.AncestorFileName);
            File.WriteAllText(file, Mine);
            File.WriteAllText(ancestor, "{\"_uuid\":\"own-lineage\"}");

            var written = new TranslationInstaller(platform: null).Install(install, descriptor, Pass, serverHash: null, installedFrom: "UGT Manager (Smart)", languages: ("English", "French"), reason: BackupReason.SmartReplaced);
            var now = Obj(File.ReadAllText(file));
            Program.Check(written.Written && now["_uuid"]!.ToString() == "pass-lineage" && now["_forked_from"] is null && now["_fonts"] is null && now["Engine"]!["v"]!.ToString() == "Machine moteur" && now["Old"] is null,
                "the file is the pass's: its lines, its identity, none of the old file's lines, fonts or link to the published translation", written.Failure ?? "");
            Program.Check(!File.Exists(ancestor), "the ancestor of the old lineage is gone: it described an agreement about another file", "");
            Program.Check(now["_source"] is null && now["_source_language"]!.ToString() == "English", "a file nothing has met yet has no `_source` (not an empty one) though it states its languages", now["_source"]?.ToJsonString() ?? "");

            // an empty `_source` is schema-valid and reads as « never synced » (no hash): the old files that carry one stay what they were
            File.WriteAllText(file, "{\"_uuid\":\"u\",\"_source\":{},\"A\":{\"v\":\"a\",\"t\":\"V\"}}");
            var empty = UnityGameTranslator.Manager.Core.Detection.LocalTranslationProbe.Read(game, descriptor);
            Program.Check(empty is { SourceHash: null } && empty.EntryCount == 1, "a file with an empty `_source` is read as never synced", empty?.SourceHash ?? "(none)");
            var back = TranslationBackupStore.List(game, descriptor);
            Program.Check(back.Count == 1 && back[0].Reason == BackupReason.SmartReplaced, "what was there is kept, under the reason « replaced »", back.Count == 1 ? back[0].Reason.ToString() : back.Count.ToString());
        }
        finally { if (Directory.Exists(game)) Directory.Delete(game, true); }
    }
}
