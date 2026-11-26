using UnityGameTranslator.Manager.Core.Api;
using UnityGameTranslator.Manager.Core.Model;
using UnityGameTranslator.Manager.Core.Platform;
using UnityGameTranslator.Manager.Core.Settings;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>What the Manager's own AI uses (Smart defaults): kept apart from the mod's, the key encrypted, nothing invented, and the answer to « which model here? ».</summary>
internal static class SmartSettingsChecks
{
    internal sealed class FolderPlatform : IPlatform
    {
        public FolderPlatform(string folder) { UserDataDirectory = folder; RuntimeStateDirectory = folder; }
        public string OsId => "test";
        public GameArchitecture HostArchitecture => default;
        public IEnumerable<string> SteamRoots() => Array.Empty<string>();
        public IEnumerable<GameRootHint> ExtraGameRoots() => Array.Empty<GameRootHint>();
        public string UserDataDirectory { get; }
        public string RuntimeStateDirectory { get; }
        public string SelfInstallDirectory => UserDataDirectory;
        public string ExecutableFileName => "test";
        public IReadOnlyList<LauncherKind> LauncherKinds => Array.Empty<LauncherKind>();
        public IReadOnlyList<string> CreateLauncher(LauncherKind kind, string executable) => Array.Empty<string>();
        public string? RegisterInstalled(ToolInstallation installation) => null;
        public void UnregisterInstalled(string registration) { }
        public bool IsRegistered(string registration) => false;
        public IReadOnlyList<string>? RegisterPackType(ToolInstallation installation) => null;
        public void UnregisterPackType() { }
        public PackTypeState PackTypeStateFor(ToolInstallation installation) => default;
        public bool? HasDotnetDesktopRuntime(string majorVersion) => null;
        public bool NeedsDllOverride(GameInstall game) => false;
        public bool IsGameRunning(GameInstall game) => false;
        public string? SystemLanguage() => "en";
        public long? VideoMemoryBytes() => null;
        public IEnumerable<string> FontFolders() => Array.Empty<string>();
        public IEnumerable<(string Name, string Path)> RegisteredFonts() => Array.Empty<(string, string)>();
    }

    /// <summary>How a line is asked in a pass: Smart defaults's tuning or the game's, the game's own context and strictness, and a change counted once.</summary>
    public static void Tuning()
    {
        Program.Section("Smart settings: how a line is asked in a pass");
        var measured = SmartResolver.TuningFor(new SmartSettings(), null, null).Lines(null, false);
        Program.Check(measured == Extraction.LineSettings.Defaults, "nothing set: a pass asks as it always did (the mod's defaults)", measured.Said());

        var defaults = new SmartSettings { Tuning = new SmartTuning { Temperature = 0.4, RepairTemperature = 0.6, Seed = 7, Attempts = 5 } };
        var own = new SmartTuning { Temperature = 0.2, RepairTemperature = 0.3, Attempts = 2 };
        Program.Check(SmartResolver.TuningFor(defaults, null, own).Temperature == 0.4 && SmartResolver.TuningFor(defaults, false, own).Temperature == 0.2
                      && SmartResolver.TuningFor(defaults, false, null).Temperature == 0,
            "a game that uses Smart defaults takes its tuning; one that does not takes its own, and none of its own is as measured — never Smart defaults's", "");

        var lines = defaults.Tuning!.Lines("A detective game on an island.", true);
        Program.Check(lines.GameContext == "A detective game on an island." && lines.StrictSourceLanguage && lines.Seed == 7 && lines.Attempts == 5 && lines.RepairTemperature == 0.6,
            "the line settings carry the tuning and the game's own context and strictness", lines.Said());
        Program.Check(SmartTuning.Defaults.Lines("  ", false).GameContext is null, "a blank context is no context", "");

        Program.Check(SmartTuning.Same(null, SmartTuning.Defaults.Copy()) && !SmartTuning.Same(null, defaults.Tuning),
            "nothing set and the measured values are the same tuning; another is not", "");
        Program.Check(defaults.ChangesFrom(new SmartSettings()) == 1 && new SmartSettings { Tuning = SmartTuning.Defaults.Copy() }.ChangesFrom(new SmartSettings()) == 0,
            "a tuning of its own counts one change in Apply (N); the measured values written out count none", "");
    }

    public static void Keeping()
    {
        Program.Section("Smart settings: what the Manager's own AI uses");

        Program.Check(SmartKinds.All.Select(k => k.Id).Distinct().Count() == SmartKinds.All.Count
                      && SmartActionCases.Build("English", "French").Select(c => c.Action).Distinct().All(a => SmartKinds.Of(a) is not null),
            "the kinds of action are one list with one name each, and every action the model test asks is one of them", string.Join(", ", SmartKinds.All.Select(k => k.Id)));

        string folder = Path.Combine(Path.GetTempPath(), "ugt-check-smart-" + Guid.NewGuid().ToString("N"));
        try
        {
            var platform = new FolderPlatform(folder);
            Directory.CreateDirectory(folder);
            var store = new SettingsStore(platform);
            Program.Check(store.Current.Smart.IsEmpty && store.Current.Smart.ChoiceFor("routing") is null, "nothing is chosen until a person chooses it", "");

            store.Current.AiUrl = "http://localhost:11434";   // the MOD's server, not the Manager's
            store.Current.Smart.AiUrl = "http://localhost:8080";
            store.Current.Smart.AiApiKey = "sk-the-secret-key";
            store.Current.Smart.Kinds["routing"] = new SmartKindChoice { Model = "model-a", Effort = "none" };
            store.Current.Smart.Kinds["holes"] = new SmartKindChoice { Model = "model-b" };
            store.Current.Smart.Kinds["shaping"] = new SmartKindChoice { Model = "", Effort = "low" };   // a level with no model: All actions's model at that level, and here All actions has none
            store.Save(store.Current);

            string onDisk = File.ReadAllText(Path.Combine(folder, InstallerSettings.FileName));
            Program.Check(!onDisk.Contains("sk-the-secret-key") && onDisk.Contains("\"ai_api_key\""), "the Manager's key is encrypted on disk, as the mod's is", "");

            var again = new SettingsStore(platform).Current;
            Program.Check(again.Smart.AiApiKey == "sk-the-secret-key" && again.Smart.AiUrl == "http://127.0.0.1:8080" && again.AiUrl == "http://127.0.0.1:11434"
                          && again.Smart.AiUrl != again.AiUrl,
                "reopened, the key is back, the address is the machine's one spelling, and the mod's server is not the Manager's", again.Smart.AiUrl);
            Program.Check(again.Smart.ChoiceFor("routing") is { Model: "model-a", Effort: "none" } && again.Smart.ChoiceFor("holes") is { Model: "model-b", Effort: null }
                          && again.Smart.ChoiceFor("shaping") is null && again.Smart.ChoiceFor("glossary") is null,
                "a model and a level per kind come back; a level with no model, or a kind never chosen, is not set", "");

            // a file from before, or one that says null, chose nothing and loses nothing else
            File.WriteAllText(Path.Combine(folder, InstallerSettings.FileName), "{\"target_language\":\"fr\",\"smart\":null}");
            var old = new SettingsStore(platform).Current;
            Program.Check(old.Smart is not null && old.Smart.IsEmpty && old.TargetLanguage == "fr", "a settings file with no Smart, or a null one, chose nothing", "");
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }

        var defaults = new SmartSettings { Kinds = { ["routing"] = new SmartKindChoice { Model = "default-model", Effort = "low" }, ["holes"] = new SmartKindChoice { Model = "default-holes" } } };
        var own = new Dictionary<string, SmartKindChoice> { ["routing"] = new SmartKindChoice { Model = "game-model" } };
        Program.Check(SmartResolver.For("routing", defaults, null, null) is { Source: SmartChoiceSource.SmartDefaults, Choice.Model: "default-model" }, "a game nobody decided for takes Smart defaults", "");
        Program.Check(SmartResolver.For("routing", defaults, true, own) is { Source: SmartChoiceSource.SmartDefaults, Choice.Model: "default-model" }, "a game that uses Smart defaults ignores what it once held of its own", "");
        Program.Check(SmartResolver.For("routing", defaults, false, own) is { Source: SmartChoiceSource.Game, Choice.Model: "game-model" }, "a game that says it has its own takes its own", "");
        Program.Check(SmartResolver.For("holes", defaults, false, own) is { Source: SmartChoiceSource.NotSet, Choice: null }, "…and a kind it has no choice for is not set: it does not fall back to Smart defaults behind the person's back", "");
        Program.Check(SmartResolver.For("glossary", defaults, null, null) is { Source: SmartChoiceSource.NotSet }, "a kind nobody set is not set", "");

        // « All actions »: what every kind uses unless it has its own; a kind's own wins, and a game that has its own never borrows it
        var withAll = new SmartSettings { All = new SmartKindChoice { Model = "all-model", Effort = "none" }, Kinds = { ["holes"] = new SmartKindChoice { Model = "own-holes" } } };
        Program.Check(SmartResolver.For("glossary", withAll, null, null) is { Source: SmartChoiceSource.AllActions, Choice.Model: "all-model" }, "a kind with no choice of its own follows All actions, and says so", "");
        Program.Check(SmartResolver.For("holes", withAll, null, null) is { Source: SmartChoiceSource.SmartDefaults, Choice.Model: "own-holes" }, "a kind with its own choice keeps it over All actions", "");
        Program.Check(SmartResolver.For("glossary", withAll, false, own) is { Source: SmartChoiceSource.NotSet }, "a game with its own choices does not borrow All actions behind the person's back", "");
        Program.Check(SmartResolver.For("glossary", withAll, false, own, new SmartKindChoice { Model = "game-all" }) is { Source: SmartChoiceSource.Game, Choice.Model: "game-all" }
                      && SmartResolver.For("routing", withAll, false, own, new SmartKindChoice { Model = "game-all" }) is { Choice.Model: "game-model" },
            "a game's own All actions serves the kinds it has no choice for, and a kind of its own wins", "");
        Program.Check(new SmartSettings { All = new SmartKindChoice { Model = " " } }.IsEmpty && !new SmartSettings { All = new SmartKindChoice { Model = "m" } }.IsEmpty,
            "All actions with no model is nothing chosen; with one it is something", "");

        // what Apply (N) counts: what differs from what is decided, nothing else
        var decided = new SmartSettings { AiUrl = "http://s", All = new SmartKindChoice { Model = "m" }, Kinds = { ["holes"] = new SmartKindChoice { Model = "h" } } };
        Program.Check(decided.Copy().ChangesFrom(decided) == 0, "a copy of what is decided has nothing to apply", "");
        var edited = decided.Copy();
        edited.All!.Effort = "low"; edited.Kinds["routing"] = new SmartKindChoice { Model = "r" }; edited.Kinds["holes"] = new SmartKindChoice { Model = "" }; edited.AiUrl = null;
        Program.Check(edited.ChangesFrom(decided) == 4, "the server, All actions and each kind count one each (a kind set back to nothing counts too)", edited.ChangesFrom(decided).ToString());
        var blankLevel = decided.Copy(); blankLevel.Kinds["glossary"] = new SmartKindChoice { Model = "", Effort = "low" };
        // 🔴 changed on the user's word (2026-11-26, « reasoning … devrait être actif »): a level with no model of its own is All actions's model at that level
        Program.Check(blankLevel.ChangesFrom(decided) == 1 && blankLevel.ChoiceFor("glossary") is { Effort: "low" } g && g.Model == decided.All!.Model,
            "a level with no model of its own is a choice: All actions's model, at that level", "");
        var chainWord = new System.Text.RegularExpressions.Regex(@"\bplaces?\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        Program.Check(SmartKinds.All.All(k => k.Does.EndsWith('.') && !chainWord.IsMatch(k.Does) && !chainWord.IsMatch(k.Label)),
            "the lines of the kinds are one sentence each and use no word of the chain's own (place)", "");

        // the server: Smart's own, else the one of Mod defaults, else none — and the key travels with the server it belongs to
        Program.Check(SmartServers.For(new SmartSettings(), "http://m", "mk") is { Source: SmartServerSource.ModDefaults, Url: "http://m", Key: "mk" }, "no server of its own: the smart asks the one of Mod defaults, with that one's key", "");
        Program.Check(SmartServers.For(new SmartSettings { AiUrl = "http://s", AiApiKey = "sk" }, "http://m", "mk") is { Source: SmartServerSource.Own, Url: "http://s", Key: "sk" }, "a server of its own is used with its own key, never the mod's", "");
        Program.Check(SmartServers.For(new SmartSettings { AiUrl = "  " }, "", null) is { Source: SmartServerSource.NotSet, Url: null }, "an empty address is no server, and Mod defaults not filled in leaves none: the smart says so", "");
    }
}
