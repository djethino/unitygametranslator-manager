using UnityGameTranslator.Manager.Core.Detection;
using UnityGameTranslator.Manager.Core.Install;
using UnityGameTranslator.Manager.Core.Model;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>
/// Which .NET libraries a game lacks for the mod, which copies may be put beside it, and the edits
/// that tell a loader where to find them.
///
/// ⚠ The assemblies here are built by hand, so each case says exactly what it tests. The same
/// rules were run on real games before these cases were written (2026-09-21): seven games where the
/// mod works answered "nothing missing", a game lacking netstandard got the four libraries later
/// proven in play, and a game from 2021.3 was refused on the Linux-only build of its archive.
/// </summary>
internal static class RuntimeLibrariesChecks
{
    private static TypeShape Type(params string[] members) =>
        new(new HashSet<string>(members, StringComparer.Ordinal), null);

    private static TypeShape Derived(TypeName baseName, params string[] members) =>
        new(new HashSet<string>(members, StringComparer.Ordinal), baseName);

    private static AssemblyShape Assembly(string name, Dictionary<string, TypeShape> types,
                                          Dictionary<string, string>? forwards = null,
                                          string[]? natives = null, TypeUse[]? uses = null) =>
        new(name, types, forwards, natives, uses);

    private static Func<string, AssemblyShape?> Set(params AssemblyShape[] shapes) =>
        name => shapes.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    public static void WhatAGameLacks()
    {
        Program.Section("Runtime libraries: what a game lacks for the mod");

        var mscorlib = Assembly("mscorlib", new()
        {
            ["System.Object"] = Type(".ctor", "ToString"),
            ["System.Collections.Generic.List`1"] = Type(".ctor", "Add"),
        });
        var system = Assembly("System", new()
        {
            ["System.Collections.Generic.Queue`1"] = Type(".ctor", "Enqueue"),
            ["System.Uri"] = Derived(new TypeName("mscorlib", "System.Object"), ".ctor"),
        });
        var strippedSystem = Assembly("System", new()
        {
            ["System.Uri"] = Derived(new TypeName("mscorlib", "System.Object"), ".ctor"),
        });
        var facade = Assembly("netstandard", new(), new Dictionary<string, string>
        {
            ["System.Collections.Generic.List`1"] = "mscorlib",
            ["System.Collections.Generic.Queue`1"] = "System",
            ["System.Net.Http.HttpClient"] = "System.Net.Http",
        });

        var needs = new[]
        {
            new TypeUse("netstandard", "System.Collections.Generic.List`1", "Add"),
            new TypeUse("netstandard", "System.Collections.Generic.Queue`1", "Enqueue"),
            new TypeUse("System", "System.Uri", "ToString"),
            new TypeUse("UnityEngine.CoreModule", "UnityEngine.GameObject", "Find"),
        };

        var complete = new RuntimeLibraries.Layers(Set(mscorlib, system, facade,
            Assembly("System.Net.Http", new() { ["System.Net.Http.HttpClient"] = Type(".ctor") })));

        Program.Check(RuntimeLibraries.Missing(needs, complete).Count == 0,
            "a game with everything: nothing missing",
            "and UnityEngine is never counted — it is not a class library");

        Program.Check(RuntimeLibraries.Missing(needs, new RuntimeLibraries.Layers(Set(mscorlib, system)))
                          .SequenceEqual(new[] { "netstandard" }),
            "no netstandard: netstandard, and nothing behind it yet",
            "what stops first is what the list names; the install finds the rest");

        Program.Check(RuntimeLibraries.Missing(needs, new RuntimeLibraries.Layers(Set(mscorlib, strippedSystem, facade)))
                          .SequenceEqual(new[] { "System" }),
            "Queue<T> stripped out of System: System, not netstandard",
            "the facade only forwards — the library to replace is the one that failed to answer");

        Program.Check(RuntimeLibraries.Resolve(new TypeUse("System", "System.Uri", "ToString"), complete) is null,
            "a member found on the type it derives from", "ToString is Object's, asked of Uri");

        Program.Check(RuntimeLibraries.Resolve(new TypeUse("System", "System.Uri", "Nope"), complete)
                          is { Kind: RuntimeLibraries.StopKind.MissingMember, Assembly: "System" },
            "a member found nowhere stops at the type's own library", "");
    }

    public static void WhatGoesBesideAGame()
    {
        Program.Section("Runtime libraries: the smallest set that holds");

        var gameCorlib = Assembly("mscorlib", new()
        {
            ["System.Object"] = Type(".ctor"),
            ["System.String"] = Derived(new TypeName(null, "System.Object"), "Concat"),
        });

        var archiveCorlib = Assembly("mscorlib", new()
        {
            ["System.Object"] = Type(".ctor"),
            ["System.String"] = Derived(new TypeName(null, "System.Object"), "Concat", "Join"),
        });

        var archiveFacade = Assembly("netstandard", new(), new Dictionary<string, string>
        {
            ["System.String"] = "mscorlib",
            ["System.Net.Http.HttpClient"] = "System.Net.Http",
        });

        // A complete System.Net.Http that asks mscorlib for something the game's stripped copy lacks.
        var archiveHttp = Assembly("System.Net.Http",
            new() { ["System.Net.Http.HttpClient"] = Type(".ctor") },
            uses: new[] { new TypeUse("mscorlib", "System.String", "Join") });

        // And a library whose own references Unity never satisfies — its archive lacks them too.
        var archiveSerialization = Assembly("System.Runtime.Serialization",
            new() { ["System.Runtime.Serialization.DataContractAttribute"] = Type(".ctor") },
            uses: new[] { new TypeUse("System.ServiceModel.Internals", "System.Runtime.Fx", "Assert") });

        var archive = Set(archiveCorlib, archiveFacade, archiveHttp, archiveSerialization);
        var game = Set(gameCorlib);

        var needs = new[]
        {
            new TypeUse("netstandard", "System.String", "Concat"),
            new TypeUse("netstandard", "System.Net.Http.HttpClient", ".ctor"),
        };

        var selection = RuntimeLibraries.Select(needs, game, archive);
        Program.Check(selection.Complete && selection.Chosen.SequenceEqual(new[] { "mscorlib", "netstandard", "System.Net.Http" }),
            "grown until the ADDED libraries resolve too",
            "HttpClient needs String.Join, which only a complete mscorlib has");

        var withSerialization = RuntimeLibraries.Select(
            needs.Append(new TypeUse("System.Runtime.Serialization", "System.Runtime.Serialization.DataContractAttribute", ".ctor")).ToList(),
            game, archive);
        Program.Check(withSerialization.Complete && withSerialization.Chosen.Contains("System.Runtime.Serialization"),
            "a reference Unity itself never satisfies is not held against it",
            "the archive's own library names an assembly the archive does not carry");

        var impossible = RuntimeLibraries.Select(new[] { new TypeUse("netstandard", "System.Nothing") }, game, archive);
        Program.Check(!impossible.Complete,
            "a need no copy can meet is reported, not dropped", "the install then refuses rather than half-works");

        Program.Check(RuntimeLibraries.Select(new[] { new TypeUse("mscorlib", "System.Object", ".ctor") }, game, archive)
                          .Chosen.Count == 0,
            "nothing lacking: nothing chosen", "a game is only changed where it has to be");

        // An added netstandard forwards to libraries the GAME has, stripped — its own code then
        // reaches them through the facade (DataView, measured in play on 2026-09-21).
        var forwardingFacade = Assembly("netstandard", new(), new Dictionary<string, string>
        {
            ["System.String"] = "mscorlib",
            ["System.Data.DataView"] = "System.Data",
            ["System.Drawing.Point"] = "System.Drawing",
        });
        var strippedData = Assembly("System.Data", new() { ["System.Data.DataTable"] = Type(".ctor") });
        var completeData = Assembly("System.Data", new()
        {
            ["System.Data.DataTable"] = Type(".ctor"),
            ["System.Data.DataView"] = Type(".ctor"),
        });
        var drawing = Assembly("System.Drawing", new() { ["System.Drawing.Point"] = Type(".ctor") });

        var facadeSelection = RuntimeLibraries.Select(new[] { new TypeUse("netstandard", "System.String", "Concat") },
                                                      Set(archiveCorlib, strippedData),
                                                      Set(archiveCorlib, forwardingFacade, completeData, drawing));
        Program.Check(facadeSelection.Chosen.SequenceEqual(new[] { "netstandard", "System.Data" }),
            "an added facade completes what it forwards to, when stripped",
            "the game's stripped System.Data lacks the DataView netstandard now points at");
        Program.Check(!facadeSelection.Chosen.Contains("System.Drawing"),
            "...but not what the game never had",
            "nothing of the game's reached System.Drawing before, and nothing will");
    }

    public static void WhichCopiesMayBeUsed()
    {
        Program.Section("Runtime libraries: which copies may be put beside a game");

        var linuxSystem = Assembly("System", new() { ["System.Uri"] = Type() }, natives: new[] { "System.Native", "kernel32.dll" });
        var neutralHttp = Assembly("System.Net.Http", new() { ["System.Net.Http.HttpClient"] = Type() });
        // The System.Data every Windows game of 2018.4–2020.3 ships: it names a Unix native for
        // Kerberos SQL logins, and is a Windows build all the same.
        var windowsData = Assembly("System.Data", new() { ["System.Data.DataSet"] = Type() },
                                   natives: new[] { "System.Net.Security.Native", "System.IO.Compression.DeflateStreamNative" });
        var archive = Set(linuxSystem, neutralHttp, windowsData);

        Program.Check(RuntimeLibraries.UnixOnly(new[] { "System", "System.Net.Http", "System.Data" }, archive)
                          .SequenceEqual(new[] { "System" }),
            "a library calling System.Native is Linux-only",
            "measured: no Windows build of a game carries System.Native");
        Program.Check(!RuntimeLibraries.UnixOnly(new[] { "System.Data" }, archive).Any(),
            "System.Net.Security.Native does not make a library Linux-only",
            "11 Windows games of 2018.4–2020.3 ship a System.Data that names it (2026-09-23)");

        var game = Set(Assembly("System", new() { ["System.Uri"] = Type(), ["System.Net.NetworkInformation.Ping"] = Type() }));
        Program.Check(RuntimeLibraries.NotSameFamily(new[] { "System" }, game, archive).Count == 1,
            "a public type the game has and the copy lacks: not the same family",
            "the game's own code may name it");

        var plumbing = Set(Assembly("System", new()
        {
            ["System.Uri"] = Type(),
            ["Microsoft.CodeAnalysis.EmbeddedAttribute"] = new TypeShape(new HashSet<string>(), null, Visible: false),
        }));
        Program.Check(RuntimeLibraries.NotSameFamily(new[] { "System" }, plumbing, archive).Count == 0,
            "an internal type the copy lacks is not held against it",
            "measured: patch releases differ in plumbing, and 17 of 25 games were refused for it");

        var generated = Set(Assembly("System", new() { ["System.Uri"] = Type(), ["<PrivateImplementationDetails>"] = Type() }));
        Program.Check(RuntimeLibraries.NotSameFamily(new[] { "System" }, generated, archive).Count == 0,
            "compiler-generated names are not held against a copy", "they are produced per build");

        Program.Check(RuntimeLibraries.NotSameFamily(new[] { "System.Net.Http" }, game, archive).Count == 0,
            "a library the game lacks cannot be compared, and is not refused for it", "");
    }

    /// <summary>
    /// Unity's old .NET 3.5 runtime, told from the runtime a game ships — the four layouts measured
    /// on real games (2026-09-21), and a 4.x game beside them that must not be taken for one.
    /// </summary>
    public static void WhichRuntimeIsTooOld()
    {
        Program.Section("Runtime libraries: the old .NET 3.5 runtime");

        var root = Path.Combine(Path.GetTempPath(), "ugt-legacy-" + Guid.NewGuid().ToString("N"));
        try
        {
            GameInstall Game(string name, params string[] files)
            {
                var path = Path.Combine(root, name);
                var data = Path.Combine(path, name + "_Data");
                Directory.CreateDirectory(data);
                foreach (var file in files)
                {
                    var full = Path.Combine(path, file.Replace("{data}", name + "_Data"));
                    Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                    File.WriteAllBytes(full, Array.Empty<byte>());
                }
                return new GameInstall { Name = name, Path = path, DataDirectory = data, Runtime = UnityRuntime.Mono };
            }

            var beside = Game("beside", "Mono/EmbedRuntime/mono.dll");
            var embedded = Game("embedded", "{data}/Mono/EmbedRuntime/mono.dll");
            var flat = Game("flat", "{data}/Mono/mono.dll");
            var linux = Game("linux", "{data}/Mono/x86_64/libmono.so");
            var modern = Game("modern", "MonoBleedingEdge/EmbedRuntime/mono-2.0-bdwgc.dll");
            var unknown = Game("unknown");

            Program.Check(new[] { beside, embedded, flat, linux }.All(MonoProfiles.RunsLegacyRuntime),
                "each place Unity put the old runtime is recognised",
                "beside the executable, in the data folder with or without EmbedRuntime, and on Linux");
            Program.Check(!MonoProfiles.RunsLegacyRuntime(modern),
                "a game on the 4.x runtime is not one", "its runtime is read, not inferred from an absence");
            Program.Check(!MonoProfiles.RunsLegacyRuntime(unknown),
                "no runtime found at all is not one either", "an unknown layout is not proof of an old runtime");

            ModdabilityProbe.Evaluate(flat);
            Program.Check(flat is { Verdict: ModdabilityVerdict.LegacyRuntime, RuntimeLibraries: null },
                "such a game is refused for its runtime, with no libraries said to be missing",
                "nothing is missing that could be added: the runtime itself is too old");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    /// <summary>
    /// The warnings about where libraries come from are said in full once per machine, then the
    /// source is only named — whichever screen showed them first (user's decision, 2026-09-21).
    /// </summary>
    public static void WhatIsSaidOnce()
    {
        Program.Section("Runtime libraries: warnings said in full once");

        var game = new GameInstall
        {
            Name = "g", Path = @"C:\games\g",
            RuntimeLibraries = new RuntimeLibraryNeed(new[] { "netstandard" }, false, "2021.3.6", null),
        };
        var loader = new LoaderDescriptor { Id = "bepinex5", Display = "BepInEx 5", PluginDir = "BepInEx/plugins", UserDataDir = "BepInEx/plugins" };
        var fromUnity = new ClassLibrarySource(ClassLibrarySourceKind.UnityDownload, "unity", null,
                                               UnityVersions.Parse("2021.3.6f1")!, true, null, "unityjit-win32");
        var plan = new InstallPlan(game, loader, false, "plugin.zip", ReleaseChannel.Stable)
        {
            SupplyRuntimeLibraries = true,
            ClassLibrarySource = fromUnity,
        };

        var settings = new InstallerSettings();
        var first = plan.WithNoticesRead(settings).Describe().ToList();

        Program.Check(first.Any(l => l.Contains(Catalog.RuntimeLibraryOrigins.UnityTermsUrl)) && first.Contains(LocalCopies.NotAffiliated),
            "the first download from Unity shows its terms and that the tool is not Unity's",
            "said before anything is fetched, the first time");

        Program.Check(LocalCopies.RecordNoticesRead(settings, plan)
                      && settings.UnityDownloadNoticeRead && !settings.LocalCopyNoticeRead,
            "accepting it records that notice, and only that one",
            "a copy from another game has its own warning, still unread");

        var later = plan.WithNoticesRead(settings).Describe().ToList();
        Program.Check(!later.Any(l => l.Contains(Catalog.RuntimeLibraryOrigins.UnityTermsUrl))
                      && !later.Contains(LocalCopies.NotAffiliated)
                      && later.Any(l => l.Contains(fromUnity.Label)),
            "later, the source is named and the notice is not repeated",
            "once per machine, from the install button or the one-click alike");
    }

    public static void WhichProfileServesAGame()
    {
        Program.Section("Runtime libraries: which release and which profile");

        Program.Check(RuntimeLibraries.ReleaseName("2018.4.36f1") == "2018.4.36", "a final release drops its suffix", "what the receipt records");
        Program.Check(RuntimeLibraries.ReleaseName("2021.2.0a10") == "2021.2.0a10", "an alpha keeps it", "");
        Program.Check(RuntimeLibraries.ReleaseName("2019.4.40p1") == "2019.4.40", "a patch release uses its base", "");
        Program.Check(RuntimeLibraries.ReleaseName(null) is null && RuntimeLibraries.ReleaseName("banana") is null,
            "an unreadable version names no release", "nothing is guessed");

        var windows = EngineModules.Platform.Windows;
        var linux = EngineModules.Platform.Linux;
        Program.Check(MonoProfiles.Profile(windows, UnityVersions.Parse("2021.3.6f1")!) == "unityjit-win32"
                      && MonoProfiles.Profile(linux, UnityVersions.Parse("6000.0.50f1")!) == "unityjit-linux",
            "from 2021.2, the profile of the game's own system", "the Linux one calls System.Native, no Windows machine has it");
        Program.Check(MonoProfiles.Profile(windows, UnityVersions.Parse("2021.1.28f1")!) == "4.5"
                      && MonoProfiles.Profile(linux, UnityVersions.Parse("2018.4.36f1")!) == "4.5",
            "before 2021.2, the one profile every system used", "measured: a 2018 game ran on it");

        // An editor's profile keeps its facades apart — missed once, found by a real install.
        var profile = Path.Combine(Path.GetTempPath(), "ugt-profile-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(profile, "Facades"));
            File.WriteAllText(Path.Combine(profile, "mscorlib.dll"), "");
            File.WriteAllText(Path.Combine(profile, "Facades", "netstandard.dll"), "");

            var folders = new[] { profile, Path.Combine(profile, "Facades") };
            Program.Check(RuntimeLibraries.FileIn(folders, "netstandard") == Path.Combine(profile, "Facades", "netstandard.dll")
                          && RuntimeLibraries.FileIn(folders, "mscorlib") == Path.Combine(profile, "mscorlib.dll")
                          && RuntimeLibraries.FileIn(folders, "System.Nothing") is null,
                "an editor's facades are found in Facades/", "netstandard sits there, and a game needs it beside the rest");
        }
        finally
        {
            try { Directory.Delete(profile, recursive: true); } catch { /* a temp folder left behind proves nothing */ }
        }
    }

    public static void HowALoaderIsTold()
    {
        Program.Section("Runtime libraries: the loader's search-path setting");

        var doorstop = LoaderSearchPath.For("bepinex5", windowsBuild: true)!;
        var melon = LoaderSearchPath.For("melonloader", windowsBuild: true)!;
        var entry = LoaderSearchPath.Folder;

        const string emptyIni = "[General]\nenabled = true\n\n[UnityMono]\n# comment\ndll_search_path_override =\ndebug_enabled = false\n";
        var added = LoaderSearchPath.Add(emptyIni, doorstop, entry);
        Program.Check(added.Contains($"dll_search_path_override = {entry}\n") && added.Contains("debug_enabled = false"),
            "an empty setting takes our folder, the rest untouched", "BepInEx 5 ships it empty");
        Program.Check(LoaderSearchPath.Remove(added, doorstop, entry) == emptyIni,
            "and removing it gives the file back as it was", "byte for byte");

        const string bepinex6 = "[UnityMono]\r\ndll_search_path_override = \"BepInEx\\core\"\r\n";
        var alongside = LoaderSearchPath.Add(bepinex6, doorstop, entry);
        Program.Check(alongside.Contains($"dll_search_path_override = \"{entry};BepInEx\\core\"\r\n"),
            "an existing value is kept, ours first, quotes and CRLF kept",
            "BepInEx 6 already lists its own folder there");
        Program.Check(LoaderSearchPath.Entries(alongside, doorstop).SequenceEqual(new[] { entry, "BepInEx\\core" }),
            "both entries read back in order", "");
        Program.Check(LoaderSearchPath.Add(alongside, doorstop, entry.ToUpperInvariant() + "/") == alongside,
            "adding it twice changes nothing", "compared as a path");
        Program.Check(LoaderSearchPath.Remove(alongside, doorstop, entry) == bepinex6,
            "removing ours leaves theirs exactly", "");

        Program.Check(LoaderSearchPath.Add(null, melon, entry) == $"[unityengine]\nmono_search_path_override = \"{entry}\"\n",
            "MelonLoader before its first launch: a file of our one key",
            "it reads a partial file, completes it and writes it back whole");

        const string loaderCfg = "[loader]\ndebug_mode = false\n\n[unityengine]\nversion_override = \"\"\n";
        var inserted = LoaderSearchPath.Add(loaderCfg, melon, entry);
        Program.Check(inserted.Contains($"[unityengine]\nmono_search_path_override = \"{entry}\"\nversion_override"),
            "a section without the key gets it, quoted as TOML wants", "");
        Program.Check(LoaderSearchPath.Remove(inserted, melon, entry).Contains("mono_search_path_override = \"\""),
            "removed from TOML: an empty string, still valid", "");

        Program.Check(LoaderSearchPath.For("bepinex6-il2cpp", true) is null,
            "IL2CPP: no class library to complete", "");
        Program.Check(melon.MinimumLoaderVersion == "0.7.1" && LoaderSearchPath.For("melonloader", false)!.Separator == ':',
            "MelonLoader: from 0.7.1, separated as the system separates", "read in its sources");

        // run_bepinex.sh as BepInEx 5.4.23.5 ships it, cut down: the setting near the top, and the
        // same name assigned again where the script reads its command line.
        var script = LoaderSearchPath.For("bepinex5", windowsBuild: false)!;
        const string runBepInEx = "#!/bin/sh\n# Overrides default Mono DLL search path\ndll_search_path_override=\"\"\n"
                                  + "debug_enable=\"0\"\n    --doorstop-mono-dll-search-path-override)\n"
                                  + "        dll_search_path_override=\"$2\"\n";
        var told = LoaderSearchPath.Add(runBepInEx, script, entry);
        Program.Check(script.File == "run_bepinex.sh"
                      && told.Contains($"\ndll_search_path_override=\"{entry}\"\ndebug_enable")
                      && told.Contains("        dll_search_path_override=\"$2\"\n"),
            "a native game's BepInEx is told in run_bepinex.sh, at its first assignment, with no space around '='",
            "Doorstop there reads no doorstop_config.ini: the ini written for such a game was read by nothing (2026-10-26)");
        Program.Check(LoaderSearchPath.Remove(told, script, entry) == runBepInEx,
            "and removing it gives the script back as it was", "byte for byte");
    }

    /// <summary>
    /// 🔴 A sequence, not a rule: what an install left in place is undone by things that happen
    /// AFTER it — a loader update, a game update — and only reading the files again notices.
    /// </summary>
    public static void WhatStillStandsAfterwards()
    {
        Program.Section("Runtime libraries: what still stands afterwards, on real files");

        var root = Path.Combine(Path.GetTempPath(), "ugt-runtime-libraries-" + Guid.NewGuid().ToString("N"));

        try
        {
            Directory.CreateDirectory(Path.Combine(root, LoaderSearchPath.Folder));

            const string shipped = "[UnityMono]\r\n# comment\r\ndll_search_path_override =\r\ndebug_enabled = false\r\n";
            var configPath = Path.Combine(root, "doorstop_config.ini");
            var setting = LoaderSearchPath.For("bepinex5", windowsBuild: true)!;

            File.WriteAllText(configPath, LoaderSearchPath.Add(shipped, setting, LoaderSearchPath.Folder));
            File.WriteAllText(Path.Combine(root, "Game.exe"), "");

            var library = Path.Combine(root, LoaderSearchPath.Folder, "netstandard.dll");
            File.WriteAllText(library, "not really a library");

            var recorded = new Model.ReceiptRuntimeLibraries
            {
                Unity = "2018.4.36",
                Files = { new Model.ReceiptFile { Path = $"{LoaderSearchPath.Folder}/netstandard.dll", Sha256 = FileOperations.HashFile(library) } },
                DirsCreated = { LoaderSearchPath.Folder },
                ConfigFile = "doorstop_config.ini",
                ConfigEntry = LoaderSearchPath.Folder,
            };
            ReceiptStore.Write(root, new Model.Receipt { RuntimeLibraries = recorded });

            var game = new Model.GameInstall
            {
                Name = "test", Path = root, ExecutablePath = Path.Combine(root, "Game.exe"),
                Runtime = Model.UnityRuntime.Mono, UnityVersion = "2018.4.36f1",
                RuntimeLibraries = new Model.RuntimeLibraryNeed(new[] { "netstandard" }, false, "2018.4.36", null),
            };
            var loader = new Model.DetectedLoader { Id = "bepinex5", Display = "BepInEx 5", PluginDir = "BepInEx/plugins" };

            Model.RuntimeLibrariesState State(Model.DetectedLoader? by) =>
                RuntimeLibrariesInstaller.StateOf(game, by, Array.Empty<Model.GameInstall>(), null, null, online: true);

            Program.Check(State(loader).Status == Model.RuntimeLibrariesStatus.InPlace,
                "added, and the loader told: in place", "");

            File.WriteAllText(configPath, shipped);
            var afterLoaderUpdate = State(loader);
            // Offered exactly when a source exists — none for this made-up game, which has neither a
            // Mono engine nor an editor of its release on this computer.
            Program.Check(afterLoaderUpdate is { Status: Model.RuntimeLibrariesStatus.Missing, BlocksTheMod: true }
                          && afterLoaderUpdate.WriteOffered == (afterLoaderUpdate.ClassLibrarySource is not null),
                "the loader rewrote its configuration: missing again, offered where a source exists",
                "a loader update drops our entry without a word");

            File.WriteAllText(configPath, LoaderSearchPath.Add(shipped, setting, LoaderSearchPath.Folder));
            game.UnityVersion = "2019.4.1f1";
            Program.Check(State(loader).Status == Model.RuntimeLibrariesStatus.WrongVersion,
                "the game moved to another Unity: chosen for the wrong one", "a game update");
            game.UnityVersion = "2018.4.36f1";

            Program.Check(State(null).Status == Model.RuntimeLibrariesStatus.Missing,
                "no loader left to read them: missing", "");

            // ── The engine modules: a second batch, reconciled the same way ──
            var needWithModules = new Model.RuntimeLibraryNeed(new[] { "netstandard" }, false, "2018.4.36", null,
                new Model.EngineModuleNeed(new[] { "UnityEngine.CoreModule" }, new[] { "UnityEngine.CoreModule" },
                                           "2018.4.36f1", "6cd387d23174", null));
            game.RuntimeLibraries = needWithModules;

            Program.Check(State(loader) is { Status: Model.RuntimeLibrariesStatus.Missing, Detail: "the engine modules were never added" },
                "modules now lacking, only the .NET batch in place: missing",
                "an install from before engine modules existed is not 'in place'");

            var module = Path.Combine(root, LoaderSearchPath.Folder, "UnityEngine.CoreModule.dll");
            File.WriteAllText(module, "not really a module");
            recorded.Modules = new Model.ReceiptEngineModules
            {
                Unity = "2018.4.30f1", GameUnity = "2018.4.36f1", SourceKind = "editor", SourceId = "editor:x", Source = "an editor",
                Files = { new Model.ReceiptFile { Path = $"{LoaderSearchPath.Folder}/UnityEngine.CoreModule.dll", Sha256 = FileOperations.HashFile(module) } },
            };
            ReceiptStore.Write(root, new Model.Receipt { RuntimeLibraries = recorded });

            Program.Check(State(loader).Status == Model.RuntimeLibrariesStatus.InPlace,
                "both batches in place, modules from an older release: in place",
                "an older source chosen on purpose is not a game update");

            // The engine states a newer build (the .NET batch is held to the game's version apart).
            game.RuntimeLibraries = needWithModules with { Modules = needWithModules.Modules! with { Build = "2018.4.37f1" } };
            Program.Check(State(loader) is { Status: Model.RuntimeLibrariesStatus.WrongVersion } moved
                          && moved.Detail!.Contains("engine modules"),
                "the game moved on: the modules no longer fit", "their release is compared with the game's at install");
            game.RuntimeLibraries = needWithModules;

            File.Delete(module);
            Program.Check(State(loader).Status == Model.RuntimeLibrariesStatus.Missing,
                "a module deleted (Steam's 'verify files'): missing", "");
            File.WriteAllText(module, "not really a module");
            game.RuntimeLibraries = new Model.RuntimeLibraryNeed(new[] { "netstandard" }, false, "2018.4.36", null);

            var removed = new List<string>();
            var kept = new List<string>();
            RuntimeLibrariesInstaller.Remove(game, recorded, removed, kept);

            Program.Check(File.ReadAllText(configPath) == shipped,
                "removed: the loader's configuration is back byte for byte",
                "so the loader's own receipt still recognises it as its own to remove");
            Program.Check(!File.Exists(library) && !Directory.Exists(Path.Combine(root, LoaderSearchPath.Folder)) && kept.Count == 0,
                "and our folder is gone", "");

            // A library somebody replaced by hand is theirs now.
            Directory.CreateDirectory(Path.Combine(root, LoaderSearchPath.Folder));
            File.WriteAllText(library, "somebody else's build");
            var keptAgain = new List<string>();
            RuntimeLibrariesInstaller.Remove(game, recorded, new List<string>(), keptAgain);
            Program.Check(File.Exists(library) && keptAgain.Count == 1,
                "a library changed since it was added is left, and said", "the rule every removal here follows");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* a temp folder left behind proves nothing */ }
        }
    }
}
