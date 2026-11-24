using System.Text.Json.Nodes;
using UnityGameTranslator.Manager.Core.Ai;
using UnityGameTranslator.Manager.Core.Detection;
using UnityGameTranslator.Manager.Core.Install;
using UnityGameTranslator.Manager.Core.Model;
using UnityGameTranslator.Manager.Core.Settings;
using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>
/// The Manager's reading of a game's config.json against the contract:
/// <c>common/spec/config/cases.json</c>, the `manager` verdict of each case.
///
/// 🔴 **The same file the mod is held to.** What this tool shows of a game's setup is read off a
/// file the mod writes (GameConfigWriter.Read, the mirror of what Intended writes); a key read
/// differently here than the mod means it is a screen that lies about a game. The cases say what
/// each file means, once, for both readers.
///
/// ⚠ Read exactly as the tool reads: the document is written into a game folder made for the
/// occasion, under the loader's data folder, and Read is asked about that game.
/// </summary>
internal static class ConfigContractChecks
{
    /// <summary>
    /// How the mod asks its AI server (ModAiTuning), written by Mod defaults and a game's Set up: numbers as numbers, a seed of none as no key, and a file the mod
    /// wrote with its defaults (« 0.0 », « null ») found the same as Mod defaults's — no difference that is not one.
    /// </summary>
    internal static void TheModsAiTuning()
    {
        Program.Section("config.json: how the mod asks its AI server");
        var descriptor = new LoaderDescriptor { Id = "bepinex5", UserDataDir = "BepInEx/plugins/UnityGameTranslator" };
        var gamePath = Path.Combine(Path.GetTempPath(), "ugt-config-tuning-" + Guid.NewGuid().ToString("N"));
        try
        {
            var folder = Path.Combine(gamePath, "BepInEx", "plugins", "UnityGameTranslator");
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, LocalTranslationProbe.ConfigFileName);
            // what the mod writes at its first load: its defaults, a float written with its point
            File.WriteAllText(file, """{ "translation_backend": "llm", "ai_temperature": 0.0, "ai_temperature_repair": 0.3, "ai_temperature_retranslate": 0.8, "ai_seed": null, "ai_seed_repair": null, "ai_seed_retranslate": null, "ai_max_attempts": 3 }""");

            var writer = new GameConfigWriter(null);
            var defaults = new InstallerSettings { TranslationBackend = "llm", EnableAi = true };
            var tuningLines = writer.Compare(gamePath, descriptor, defaults, "French").Where(d => d.Key.StartsWith("ai_temperature", StringComparison.Ordinal) || d.Key.StartsWith("ai_seed", StringComparison.Ordinal) || d.Key == "ai_max_attempts").ToList();
            Program.Check(tuningLines.Count == 0, "the mod's own defaults in a game are no difference with Mod defaults's (0.0 is 0, null is no seed)",
                string.Join(" | ", tuningLines.Select(d => d.Key)));

            var read = GameConfigWriter.Read(gamePath, descriptor).Values;
            Program.Check(read.AiTemperature == "0" && read.AiTemperatureRepair == "0.3" && read.AiSeed == "" && read.AiMaxAttempts == "3",
                "read back in the written form of an answer: a seed of null is the answer « no seed »", $"{read.AiTemperature} {read.AiTemperatureRepair} [{read.AiSeed}] {read.AiMaxAttempts}");

            defaults.AiTuning = new ModAiTuning { Temperature = 0.5, RepairTemperature = 0.3, RetranslateTemperature = 0.8, Seed = 42, Attempts = 5 };
            Program.Check(writer.Compare(gamePath, descriptor, defaults, "French").Count(d => d.Writes && (d.Key == "ai_temperature" || d.Key == "ai_seed" || d.Key == "ai_max_attempts")) == 3,
                "a temperature, a seed and a number of requests that differ are three differences", "");
            writer.Apply(gamePath, descriptor, defaults, "French");
            var written = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
            Program.Check(written["ai_temperature"]!.GetValueKind() == System.Text.Json.JsonValueKind.Number && written["ai_temperature"]!.GetValue<double>() == 0.5
                          && written["ai_seed"]!.GetValue<int>() == 42 && written["ai_max_attempts"]!.GetValue<int>() == 5,
                "they are written as numbers, the way the mod reads them — never as text", written.ToJsonString());

            // a game's own answers win over its file and Mod defaults, value by value
            var tuned = ModSettingsResolver.TuningOf(new ModAiTuning(), new GameModOverrides { AiTemperature = "1.2", AiSeed = "" }, new GameModOverrides { AiSeed = "7", AiMaxAttempts = "4" });
            Program.Check(tuned.Temperature == 1.2 && tuned.Seed is null && tuned.Attempts == 4 && tuned.RepairTemperature == 0.3,
                "a game's own answer, then its file, then Mod defaults; « no seed » answered here wins over a seed in the file", $"{tuned.Temperature} {tuned.Seed} {tuned.Attempts}");
        }
        finally
        {
            try { Directory.Delete(gamePath, true); } catch (IOException) { }
        }
    }

    internal static void WhatAGamesConfigSays()
    {
        Program.Section("config.json against the spec's cases");

        var casesPath = Find("common", "spec", "config", "cases.json");
        Program.Check(casesPath is not null, "the config contract's cases are found",
            "this check reads them; without them, it proves nothing");
        if (casesPath is null) return;

        var doc = JsonNode.Parse(File.ReadAllText(casesPath))!.AsObject();
        var descriptor = new LoaderDescriptor { Id = "bepinex5", UserDataDir = "BepInEx/plugins/UnityGameTranslator" };
        int held = 0;

        foreach (var node in doc["cases"]!.AsArray())
        {
            var c = node!.AsObject();
            var expects = c["manager"] as JsonObject;
            if (expects is null) continue;
            held++;

            var id = c["id"]!.GetValue<string>();
            var why = c["why"]!.GetValue<string>();
            var text = c["raw"] is JsonNode raw
                ? raw.GetValue<string>()
                : c["document"]!.ToJsonString();

            var gamePath = Path.Combine(Path.GetTempPath(), "ugt-config-contract-" + Guid.NewGuid().ToString("N"));
            try
            {
                var folder = Path.Combine(gamePath, "BepInEx", "plugins", "UnityGameTranslator");
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, LocalTranslationProbe.ConfigFileName), text);

                var snapshot = GameConfigWriter.Read(gamePath, descriptor);
                var derived = Derive(snapshot, GameConfigWriter.ReadAi(gamePath, descriptor));

                var failures = new List<string>();
                foreach (var expectation in expects)
                {
                    if (!derived.TryGetValue(expectation.Key, out var actual))
                    {
                        failures.Add($"{expectation.Key}: not a value this side derives");
                        continue;
                    }
                    var detail = Agrees(expectation.Value, actual);
                    if (detail is not null) failures.Add($"{expectation.Key}: {detail}");
                }

                Program.Check(failures.Count == 0, id, failures.Count == 0 ? why : string.Join("; ", failures) + " — " + why);
            }
            finally
            {
                try { Directory.Delete(gamePath, recursive: true); } catch { /* a temp folder left behind proves nothing */ }
            }
        }

        Program.Check(held >= 6, $"{held} cases carry a reading for this side",
            "fewer than the contract holds: the file was mis-read");
    }

    /// <summary>
    /// The other direction: what this tool WRITES must mean, once the mod has loaded it, what was
    /// asked. The mod rewrites `enable_ai: true` + `translation_backend: none` to `llm` (a file
    /// older than the backend choice, spec/config x-migrations) — so a game set to "Community
    /// translations only" beside Mod defaults' AI switched on started its AI at launch.
    /// </summary>
    internal static void WhatThisToolWritesStaysWhatWasAsked()
    {
        Program.Section("config.json as this tool writes it");

        var descriptor = new LoaderDescriptor { Id = "bepinex5", UserDataDir = "BepInEx/plugins/UnityGameTranslator" };

        foreach (var backend in new[] { "none", "capture", "llm", "google", "deepl" })
        {
            var gamePath = Path.Combine(Path.GetTempPath(), "ugt-config-write-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(Path.Combine(gamePath, "BepInEx", "plugins", "UnityGameTranslator"));

                // Mod defaults with translation on — the very situation of the defect.
                var settings = new InstallerSettings { TranslationBackend = backend, EnableAi = true };
                var result = new GameConfigWriter(null).Apply(gamePath, descriptor, settings, "French");

                var written = JsonNode.Parse(File.ReadAllText(Path.Combine(
                    gamePath, "BepInEx", "plugins", "UnityGameTranslator", LocalTranslationProbe.ConfigFileName)))!.AsObject();
                var enableAi = written["enable_ai"]?.GetValue<bool>();
                var writtenBackend = written["translation_backend"]?.GetValue<string>();

                bool noTranslation = backend is "none" or "capture";
                Program.Check(result.Written && writtenBackend is not null
                              && !(enableAi == true && writtenBackend == "none")
                              && (!noTranslation || enableAi == false),
                    $"backend {backend}: the mod reads back what was asked",
                    $"wrote translation_backend={writtenBackend}, enable_ai={enableAi} — "
                    + "the mod turns enable_ai:true + none into llm at load");

                // And what THIS tool reads back is what it wrote: a game's own settings are shown,
                // and applied again, from this read.
                var readBack = GameConfigWriter.Read(gamePath, descriptor).Values.TranslationBackend;
                Program.Check(readBack == backend,
                    $"backend {backend}: UGT Manager reads back what it wrote",
                    $"read {readBack} — \"captures only\" came back as \"community\" on the next Apply (2026-09-28)");

                // The comparison the one-click decides its work by: nothing left against what was
                // just written, and a change seen against every other backend.
                var writer = new GameConfigWriter(null);
                var same = writer.Compare(gamePath, descriptor, settings, "French")
                                 .Where(d => d.Key == "translation_backend").ToList();
                var others = new[] { "none", "capture", "llm", "google", "deepl" }.Where(b => b != backend)
                    .All(other => writer.Compare(gamePath, descriptor,
                                      new InstallerSettings { TranslationBackend = other, EnableAi = true }, "French")
                                  .Any(d => d.Key == "translation_backend" && d.Writes));
                Program.Check(same.Count == 0 && others,
                    $"backend {backend}: a change of backend is work for the one-click",
                    "community and captures only are both \"none\" in the file; compared raw, the one-click "
                    + "saw nothing to do while the form counted a change (2026-09-28)");
            }
            finally
            {
                try { Directory.Delete(gamePath, recursive: true); } catch { /* a temp folder left behind proves nothing */ }
            }
        }

        // 🔴 A key is sealed with the identity of whoever reads it. Off Windows, a Windows build runs
        // through Wine and its mod reads with Wine's identity: sealed here, the key was unreadable
        // there, and the mod cleared it (audit 2026-09-28, analyse/audit-os-2026-09-28.md).
        var windowsGame = Path.Combine(Path.GetTempPath(), "ugt-seal-win-" + Guid.NewGuid().ToString("N"));
        var nativeGame = Path.Combine(Path.GetTempPath(), "ugt-seal-lin-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(windowsGame, "Game_Data"));
            File.WriteAllText(Path.Combine(windowsGame, "Game.exe"), "");
            Directory.CreateDirectory(Path.Combine(nativeGame, "Game_Data"));
            File.WriteAllText(Path.Combine(nativeGame, "Game.x86_64"), "");

            Program.Check(!GameConfigWriter.SharesThisMachinesIdentity(windowsGame, windowsHost: false)
                          && GameConfigWriter.SharesThisMachinesIdentity(nativeGame, windowsHost: false)
                          && GameConfigWriter.SharesThisMachinesIdentity(windowsGame, windowsHost: true),
                "off Windows, a Windows build's keys are written for Wine's reader, not sealed for this machine",
                "sealed with the host's identity, the mod under Proton could not read them and cleared them");
        }
        finally
        {
            try { Directory.Delete(windowsGame, recursive: true); } catch { /* a temp folder left behind proves nothing */ }
            try { Directory.Delete(nativeGame, recursive: true); } catch { /* a temp folder left behind proves nothing */ }
        }
    }

    /// <summary>
    /// The language chosen for a game on its card goes in with the install, whatever the game
    /// follows — and a translation it holds still decides (GameLanguages.TargetFor).
    /// </summary>
    internal static void TheTargetChosenForAGameIsTheOneWritten()
    {
        Program.Section("The language chosen for a game");

        var descriptor = new LoaderDescriptor { Id = "bepinex5", UserDataDir = "BepInEx/plugins/UnityGameTranslator" };
        var game = new GameInstall { Name = "A game", Path = Path.Combine(Path.GetTempPath(), "ugt-no-game-" + Guid.NewGuid().ToString("N")) };
        var chosen = new GamePreference { ApplyModDefaults = true, Mod = new GameModOverrides { TargetLanguage = "Swedish" } };

        Program.Check(GameLanguages.TargetFor(new GameReport { Game = game }, descriptor, chosen, "fr") == "Swedish",
            "a game with no file gets the language chosen for it, not Mod defaults'",
            "the language is answered on the card, not by Use Mod defaults — the one-click wrote French over it");

        Program.Check(GameLanguages.TargetFor(new GameReport { Game = game }, descriptor, null, "fr") == "French",
            "with nothing chosen, Mod defaults' language", "the person's own target");

        var published = new OnlineTranslation { Id = 1, TargetLanguage = "German", Uuid = "uuid-1" };
        Program.Check(GameLanguages.TargetFor(new GameReport { Game = game, MatchingOnline = published }, descriptor, chosen, "fr") == "German",
            "a published translation the game holds still decides", "its target is what the file is");
    }

    /// <summary>
    /// The game confirmed for an installation (`game_choice`, common GameChoices) is written alone,
    /// read back as it was written, and anything a publication could not send reads as nothing.
    /// </summary>
    internal static void TheConfirmedGameRoundTrips()
    {
        Program.Section("config.json: the game confirmed here");

        var descriptor = new LoaderDescriptor { Id = "bepinex5", UserDataDir = "BepInEx/plugins/UnityGameTranslator" };
        var gamePath = Path.Combine(Path.GetTempPath(), "ugt-config-game-" + Guid.NewGuid().ToString("N"));
        var folder = Path.Combine(gamePath, "BepInEx", "plugins", "UnityGameTranslator");
        var file = Path.Combine(folder, LocalTranslationProbe.ConfigFileName);

        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(file, "{\"target_language\":\"French\",\"game_choice\":null}");

            Program.Check(GameConfigWriter.ReadGameChoice(gamePath, descriptor) is null,
                "nothing confirmed reads as nothing", "the fresh file the mod writes says null");

            var written = new GameConfigWriter(null).WriteGameChoice(gamePath, descriptor,
                new GameChoice("steam", "500", "Lost Echo"));
            var back = GameConfigWriter.ReadGameChoice(gamePath, descriptor);

            Program.Check(written.Written && back is { Source: "steam", Id: "500", Name: "Lost Echo" },
                "the game confirmed reads back as it was written", "Change, Switch game and a publication write it");

            Program.Check(JsonNode.Parse(File.ReadAllText(file))![GameConfigWriter.TargetLanguageKey]?.GetValue<string>() == "French",
                "writing it leaves every other setting as the game has it", "one key, one act");

            File.WriteAllText(file, "{\"game_choice\":{\"source\":\"itch\",\"id\":\"7\",\"name\":\"X\"}}");
            Program.Check(GameConfigWriter.ReadGameChoice(gamePath, descriptor) is null,
                "a choice a publication could not send reads as nothing", "an unknown source is not a game_pick");
        }
        finally
        {
            try { Directory.Delete(gamePath, recursive: true); } catch { /* a temp folder left behind proves nothing */ }
        }
    }

    /// <summary>
    /// The source language reaches a game only as a person declared it for THAT game — never from
    /// Mod defaults, which cannot know it (analyse/manager-reglages-avances.md, part A).
    /// </summary>
    internal static void TheSourceLanguageIsDeclaredNeverGuessed()
    {
        Program.Section("config.json: the source language");

        var descriptor = new LoaderDescriptor { Id = "bepinex5", UserDataDir = "BepInEx/plugins/UnityGameTranslator" };

        JsonObject Written(GamePreference? perGame)
        {
            var gamePath = Path.Combine(Path.GetTempPath(), "ugt-config-source-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(Path.Combine(gamePath, "BepInEx", "plugins", "UnityGameTranslator"));
                new GameConfigWriter(null).Apply(gamePath, descriptor,
                    new InstallerSettings { TranslationBackend = "llm", EnableAi = true }, "French", perGame: perGame);
                return JsonNode.Parse(File.ReadAllText(Path.Combine(
                    gamePath, "BepInEx", "plugins", "UnityGameTranslator", LocalTranslationProbe.ConfigFileName)))!.AsObject();
            }
            finally
            {
                try { Directory.Delete(gamePath, recursive: true); } catch { /* a temp folder left behind proves nothing */ }
            }
        }

        var undeclared = Written(null);
        Program.Check(undeclared[GameConfigWriter.SourceLanguageKey] is null
                      && undeclared[GameConfigWriter.StrictSourceKey] is null,
            "Mod defaults alone write no source language and no strict switch",
            "nothing can read the language a game is written in; a guess retires lines for good");

        var declared = Written(new GamePreference
        {
            Mod = new GameModOverrides { SourceLanguage = "English", StrictSourceLanguage = true },
        });
        Program.Check(declared[GameConfigWriter.SourceLanguageKey]?.GetValue<string>() == "English"
                      && declared[GameConfigWriter.StrictSourceKey]?.GetValue<bool>() == true,
            "a source declared for the game is written with its strict switch, at install",
            "so the one-click can start a game with strict source armed, before any line is translated");
    }

    /// <summary>
    /// Every optional shortcut of the contract is in ModShortcuts.All — the one list Mod defaults,
    /// Set up, Apply and the one-click all read — with the mod's own words for it.
    ///
    /// 🔴 **A shortcut added to the mod and forgotten here is invisible in this tool**, and nothing
    /// else would say so: every screen walks the list, so a missing entry is simply a row that is
    /// not there, and a game's key that is never written. Asked of the contract, not of a copy.
    /// </summary>
    internal static void EveryShortcutOfTheContractIsListed()
    {
        Program.Section("the optional shortcuts against the contract");

        var schemaPath = Find("common", "spec", "config", "schema.json");
        var optionsPath = Find("common", "spec", "screens", "options.json");
        Program.Check(schemaPath is not null && optionsPath is not null, "the config contract and the Options screen are found",
            "the check reads the library's own files");
        if (schemaPath is null || optionsPath is null) return;

        var properties = JsonNode.Parse(File.ReadAllText(schemaPath))?["properties"]?.AsObject();
        var contract = properties?
            .Where(p => p.Key.EndsWith("_hotkey", StringComparison.Ordinal) && p.Key != "settings_hotkey"
                        && (string?)p.Value?["x-writer"] == "both")
            .Select(p => p.Key).OrderBy(k => k, StringComparer.Ordinal).ToList() ?? new List<string>();
        var listed = ModShortcuts.All.Select(s => s.Key).OrderBy(k => k, StringComparer.Ordinal).ToList();

        Program.Check(contract.Count > 0 && contract.SequenceEqual(listed),
            "ModShortcuts lists exactly the contract's optional shortcuts",
            $"contract {string.Join(",", contract)} | listed {string.Join(",", listed)}");

        string options = File.ReadAllText(optionsPath);
        var unworded = ModShortcuts.All
            .Where(s => !options.Contains("\"" + s.Label + "\"", StringComparison.Ordinal)
                        || !options.Contains("\"" + s.Hint + "\"", StringComparison.Ordinal))
            .Select(s => s.Key).ToList();
        Program.Check(unworded.Count == 0, "each one carries the label and hint the mod's Options shows",
            unworded.Count == 0 ? "the same shortcut reads the same in both products" : "not in options.json: " + string.Join(",", unworded));
    }

    /// <summary>
    /// The optional shortcuts: Mod defaults FILL an empty one and keep what a game set; a game's own
    /// answer replaces; a key that does not travel is never written (analyse/manager-reglages-avances.md, part B).
    /// </summary>
    internal static void ShortcutsFillThenReplace()
    {
        Program.Section("config.json: the optional shortcuts");

        var descriptor = new LoaderDescriptor { Id = "bepinex5", UserDataDir = "BepInEx/plugins/UnityGameTranslator" };

        JsonObject After(string existing, GamePreference? perGame)
        {
            var gamePath = Path.Combine(Path.GetTempPath(), "ugt-config-keys-" + Guid.NewGuid().ToString("N"));
            try
            {
                var folder = Path.Combine(gamePath, "BepInEx", "plugins", "UnityGameTranslator");
                Directory.CreateDirectory(folder);
                var file = Path.Combine(folder, LocalTranslationProbe.ConfigFileName);
                File.WriteAllText(file, existing);

                var defaults = new InstallerSettings
                {
                    Shortcuts = new Dictionary<string, string>
                    {
                        ["toggle_translations_hotkey"] = "F5",
                        ["toggle_ai_hotkey"] = "F6",
                        ["force_scan_hotkey"] = "Ctrl+Q", // a letter: does not travel
                    },
                };

                new GameConfigWriter(null).Apply(gamePath, descriptor, defaults, "French", perGame: perGame);
                return JsonNode.Parse(File.ReadAllText(file))!.AsObject();
            }
            finally
            {
                try { Directory.Delete(gamePath, recursive: true); } catch { /* a temp folder left behind proves nothing */ }
            }
        }

        // The mod writes "" for every shortcut it leaves empty; one of them is set in the game.
        var written = After("""{ "toggle_translations_hotkey": "", "toggle_ai_hotkey": "F9", "force_scan_hotkey": "" }""", null);

        Program.Check(written["toggle_translations_hotkey"]?.GetValue<string>() == "F5",
            "Mod defaults fill a shortcut the game left empty", "the mod writes \"\" for none; a present key is not a set one");
        Program.Check(written["toggle_ai_hotkey"]?.GetValue<string>() == "F9",
            "and keep one the game already set", "set in the game, against the keyboard as that game reads it");
        Program.Check(written["force_scan_hotkey"]?.GetValue<string>() == "",
            "a key that does not travel between games is never written", "the panel key's limit, for every shortcut");

        var replaced = After("""{ "toggle_ai_hotkey": "F9" }""", new GamePreference
        {
            Mod = new GameModOverrides { Shortcuts = new Dictionary<string, string> { ["toggle_ai_hotkey"] = "" } },
        });

        Program.Check(replaced["toggle_ai_hotkey"]?.GetValue<string>() == ""
                      && replaced["toggle_translations_hotkey"]?.GetValue<string>() == "F5",
            "a shortcut decided for the game replaces what it holds — even \"none\"",
            "the game's own settings are the one place a game's shortcut is changed");

        var own = new GameModOverrides { Shortcuts = new Dictionary<string, string> { ["toggle_ai_hotkey"] = "F2" } };
        var copy = own.Copy();
        copy.Shortcuts!["toggle_ai_hotkey"] = "F3";
        Program.Check(own.Shortcuts["toggle_ai_hotkey"] == "F2",
            "a copy of a game's answers does not share its shortcut map",
            "a draft edited on screen would otherwise edit what is stored");
    }

    /// <summary>
    /// The interface file kept by UGT Manager: imported only when it states its language, placed
    /// only in a game of that language, and replaced only by an act that says so — Mod defaults
    /// applied, or the game's Replace — while its switch is overridable per game like the rest
    /// (analyse/manager-reglages-avances.md, part C; user's rules, 2026-09-25).
    /// </summary>
    internal static void TheInterfaceFileFollowsTheAct()
    {
        Program.Section("The UGT Mod interface file");

        var root = Path.Combine(Path.GetTempPath(), "ugt-modui-" + Guid.NewGuid().ToString("N"));
        var descriptor = new LoaderDescriptor { Id = "bepinex5", UserDataDir = "BepInEx/plugins/UnityGameTranslator" };

        try
        {
            Directory.CreateDirectory(root);
            var library = new ModUiLibrary(Path.Combine(root, "manager"));

            var nameless = Path.Combine(root, "nameless.json");
            File.WriteAllText(nameless, """{ "Apply": { "v": "Appliquer", "t": "M" } }""");
            Program.Check(library.Import(nameless) is not null && library.Current is null,
                "a file that does not state its language is refused",
                "nothing could say which games it fits, and the mod would set it aside in all of them");

            var french = Path.Combine(root, "french.json");
            File.WriteAllText(french, """{ "_target_language": "French", "Apply": { "v": "Appliquer", "t": "M" }, "Close": { "v": "Fermer", "t": "M" } }""");
            Program.Check(library.Import(french) is null && library.Current is { Language: "French", Lines: 2 },
                "a file stating its language is kept, and read back", "language and line count come from the file");

            string GameWith(string? ownFile)
            {
                var game = Path.Combine(root, "game-" + Guid.NewGuid().ToString("N"));
                var data = Path.Combine(game, "BepInEx", "plugins", "UnityGameTranslator");
                Directory.CreateDirectory(data);
                File.WriteAllText(Path.Combine(data, LocalTranslationProbe.ConfigFileName), """{ "translate_mod_ui": null }""");
                if (ownFile is not null) File.WriteAllText(Path.Combine(data, ModUi.FileName), ownFile);
                return game;
            }

            JsonObject Config(string game) => JsonNode.Parse(File.ReadAllText(Path.Combine(
                game, "BepInEx", "plugins", "UnityGameTranslator", LocalTranslationProbe.ConfigFileName)))!.AsObject();

            string? InterfaceFile(string game)
            {
                var file = Path.Combine(game, "BepInEx", "plugins", "UnityGameTranslator", ModUi.FileName);
                return File.Exists(file) ? File.ReadAllText(file) : null;
            }

            var writer = new GameConfigWriter(null, library);
            Program.Check(!new InstallerSettings().TranslateModUi,
                "translating UGT Mod's interface is off until somebody ticks it",
                "an option is never chosen on the person's behalf");

            var settings = new InstallerSettings { TranslateModUi = true };

            var empty = GameWith(null);
            writer.Apply(empty, descriptor, settings, "French");
            Program.Check(InterfaceFile(empty)?.Contains("Appliquer") == true
                          && Config(empty)[GameConfigWriter.TranslateModUiKey]?.GetValue<bool>() == true,
                "placed in a French game that has none, with its switch", "the undecided null is filled");

            var other = GameWith(null);
            writer.Apply(other, descriptor, settings, "German");
            Program.Check(InterfaceFile(other) is null && Config(other)[GameConfigWriter.TranslateModUiKey] is null,
                "not placed in a game of another language, and its switch not written",
                "the mod would set it aside; the switch without the file says nothing");

            const string itsOwn = """{ "_target_language": "French", "Apply": { "v": "Valider", "t": "M" } }""";
            var own = GameWith(itsOwn);
            writer.Apply(own, descriptor, settings, "French");
            Program.Check(InterfaceFile(own)?.Contains("Valider") == true
                          && !writer.Compare(own, descriptor, settings, "French").Any(d => d.Key == ModUi.FileName),
                "a game's own settings keep its own interface file, and do not offer to replace it",
                "replacing it is somebody's act — Mod defaults applied, or the game's Replace button");

            // Applying Mod defaults replaces it, and says so first (user's decision, 2026-09-25).
            var defaulted = GameWith(itsOwn);
            var listed = writer.Compare(defaulted, descriptor, settings, "French", modUi: ModUiWrite.Replace)
                               .FirstOrDefault(d => d.Key == ModUi.FileName);
            writer.Apply(defaulted, descriptor, settings, "French", modUi: ModUiWrite.Replace);
            Program.Check(listed is { Writes: true, Note: not null } && InterfaceFile(defaulted)?.Contains("Appliquer") == true,
                "Mod defaults applied to a game replace its own file, listed with a note first",
                "the differences are what the act is confirmed from");

            var twice = new GameConfigWriter(null, library)
                .Compare(defaulted, descriptor, settings, "French", modUi: ModUiWrite.Replace);
            Program.Check(!twice.Any(d => d.Key == ModUi.FileName),
                "the same file is not offered again", "nothing would change");

            // The switch: Mod defaults replace the game's answer; a game's own answer wins in its own act.
            var said = GameWith(null);
            File.WriteAllText(Path.Combine(said, "BepInEx", "plugins", "UnityGameTranslator", LocalTranslationProbe.ConfigFileName),
                              """{ "translate_mod_ui": false }""");
            writer.Apply(said, descriptor, settings, "French");
            Program.Check(Config(said)[GameConfigWriter.TranslateModUiKey]?.GetValue<bool>() == false && InterfaceFile(said) is null,
                "a game's own no is kept by its own settings, and no file goes in",
                "the file is placed only while the game is to translate the interface");

            writer.Apply(said, descriptor, settings, "French", modUi: ModUiWrite.Replace);
            Program.Check(Config(said)[GameConfigWriter.TranslateModUiKey]?.GetValue<bool>() == true
                          && InterfaceFile(said)?.Contains("Appliquer") == true,
                "Mod defaults applied write their switch over the game's, with the file",
                "Mod defaults replace, like every setting they hold");

            var answered = new GamePreference { Mod = new GameModOverrides { TranslateModUi = false } };
            writer.Apply(said, descriptor, settings, "French", perGame: answered);
            Program.Check(Config(said)[GameConfigWriter.TranslateModUiKey]?.GetValue<bool>() == false,
                "an answer given for this game is written over what the game holds",
                "overridable per game like the rest");

            var off = GameWith(null);
            writer.Apply(off, descriptor, new InstallerSettings { TranslateModUi = false }, "French");
            Program.Check(InterfaceFile(off) is null,
                "no file goes into a game that is not to translate the interface", "it would say nothing there");

            var on = GameWith(null);
            writer.Apply(on, descriptor, new InstallerSettings { TranslateModUi = false }, "French",
                         perGame: new GamePreference { Mod = new GameModOverrides { TranslateModUi = true } });
            Program.Check(InterfaceFile(on)?.Contains("Appliquer") == true
                          && Config(on)[GameConfigWriter.TranslateModUiKey]?.GetValue<bool>() == true,
                "turned on for a game with no file, its Apply places the one from Mod defaults",
                "the switch and the file go in together");

            Program.Check(new GameModOverrides { TranslateModUi = true }
                              .PendingAgainst(new GameModOverrides { TranslateModUi = false }) == 1,
                "a game's own answer about the interface counts in its Apply (N)", "it is a setting like the others");

            var view = library.ViewOf(Path.Combine(own, "BepInEx", "plugins", "UnityGameTranslator"), "French");
            Program.Check(view is { Replaceable: true, InGame.Lines: 1, KeptFits: true, Same: false },
                "Set up sees a game's own file and offers to replace it", "both files, the kept one fits, they differ");
            library.PlaceInto(Path.Combine(own, "BepInEx", "plugins", "UnityGameTranslator"), "French", replace: true);
            Program.Check(InterfaceFile(own)?.Contains("Appliquer") == true,
                "Replace puts the kept file in place of the game's", "the one act that does, on a game set up here");

            // A file this tool creates says which migrations its values are past; one that exists
            // keeps its own number (common's ConfigVersion).
            var fresh = Path.Combine(root, "game-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(fresh, "BepInEx", "plugins", "UnityGameTranslator"));
            writer.Apply(fresh, descriptor, new InstallerSettings { TranslateModUi = false }, "French",
                         modUi: ModUiWrite.Replace);
            Program.Check(Config(fresh)[ConfigVersion.Key]?.GetValue<int>() == ConfigVersion.Current
                          && Config(fresh)[GameConfigWriter.TranslateModUiKey]?.GetValue<bool>() == false,
                "a config created here carries the current config_version beside Mod defaults' no",
                "without it the mod runs its migrations at the first launch and turns that no back into undecided");
            Program.Check(Config(said)[ConfigVersion.Key] is null,
                "an existing config keeps its own config_version", "an older one is still the mod's to migrate");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* a temp folder left behind proves nothing */ }
        }
    }

    private static Dictionary<string, object?> Derive(GameConfigSnapshot s, GameAiSettings ai) => new()
    {
        // How the game asks a backend for a line — what the browser editor's Retranslate is
        // answered with while the game is closed, and the same numbers the mod's "read" states.
        ["Ai.IsTranslationEnabled"] = ai.IsTranslationEnabled,
        ["Ai.BackendLabel"] = ai.Label,
        ["Ai.AttemptsAllowed"] = ai.AttemptsAllowed,
        ["Ai.TemperatureNormal"] = ai.TemperatureNormal,
        ["Ai.TemperatureRepair"] = ai.TemperatureRepair,
        ["Ai.TemperatureRetranslate"] = ai.TemperatureRetranslate,
        ["Ai.SeedRetranslate"] = ai.SeedRetranslate,
        ["Ai.StrictSourceLanguage"] = ai.StrictSourceLanguage,

        ["Exists"] = s.Exists,
        ["FirstRunCompleted"] = s.FirstRunCompleted,
        ["InGameHotkey"] = s.InGameHotkey,
        ["AutoTranslate"] = s.AutoTranslate,
        ["IsConfigured"] = s.IsConfigured,
        ["Values.TargetLanguage"] = s.Values.TargetLanguage,
        ["Values.TranslationBackend"] = s.Values.TranslationBackend,
        ["Values.AiUrl"] = s.Values.AiUrl,
        ["Values.AiModel"] = s.Values.AiModel,
        ["Values.AiApiKey"] = s.Values.AiApiKey,
        ["Values.GoogleApiKey"] = s.Values.GoogleApiKey,
        ["Values.DeeplApiKey"] = s.Values.DeeplApiKey,
        ["Values.DeeplUseFree"] = s.Values.DeeplUseFree,
        ["Values.ModOnlineMode"] = s.Values.ModOnlineMode,
        ["Values.AutoDownload"] = s.Values.AutoDownload,
        ["Values.NotifyUpdates"] = s.Values.NotifyUpdates,
        ["Values.CheckModUpdates"] = s.Values.CheckModUpdates,
        ["Values.MergeStrategy"] = s.Values.MergeStrategy,
        ["Values.NotificationsEnabled"] = s.Values.NotificationsEnabled,
        ["Values.NotificationPosition"] = s.Values.NotificationPosition,
        ["Values.Channel"] = s.Values.Channel,
    };

    private static string? Agrees(JsonNode? expected, object? actual)
    {
        if (expected is null) return actual is null ? null : $"expected null, got {Show(actual)}";
        var value = expected.AsValue();
        if (value.TryGetValue<bool>(out var b)) return Equals(actual, b) ? null : $"expected {b}, got {Show(actual)}";
        if (value.TryGetValue<string>(out var str)) return string.Equals(actual as string, str, StringComparison.Ordinal) ? null : $"expected \"{str}\", got {Show(actual)}";
        if (value.TryGetValue<long>(out var n)) return actual is not null && actual is not bool && actual is not string && Convert.ToInt64(actual) == n ? null : $"expected {n}, got {Show(actual)}";
        // A temperature: written 2.0 in the case, compared as a number, never as text.
        if (value.TryGetValue<double>(out var d)) return actual is double or int && Math.Abs(Convert.ToDouble(actual) - d) < 1e-9 ? null : $"expected {d}, got {Show(actual)}";
        return $"unsupported expectation {expected.ToJsonString()}";
    }

    private static string Show(object? value) => value is null ? "null" : $"\"{value}\"";

    internal static string? Find(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(new[] { dir.FullName }.Concat(parts).ToArray());
            if (File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        return null;
    }
}
