using UnityGameTranslator.Manager.Core.Detection;
using UnityGameTranslator.Manager.Core.Install;
using UnityGameTranslator.Manager.Core.Model;
using UnityGameTranslator.Manager.Core.Platform;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>
/// A native macOS game: a .app bundle whose binary is named by its Info.plist, read by architecture
/// slices, and started through a start file inside the bundle (analyse/manager-macos.md). Every case
/// here runs on any system — the files are built, never taken from a Mac.
/// </summary>
internal static class MacChecks
{
    private const string Plist = """
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0">
        <dict>
            <key>CFBundleExecutable</key>
            <string>My Game</string>
            <key>CFBundleIconFile</key>
            <string>PlayerIcon.icns</string>
        </dict>
        </plist>
        """;

    internal static void WhatAMacBinaryRunsAs()
    {
        Program.Section("A macOS binary: which architecture it runs as");

        var thin = Write([0xCF, 0xFA, 0xED, 0xFE, 0x07, 0x00, 0x00, 0x01]);
        var universal = Write([0xCA, 0xFE, 0xBA, 0xBE, 0, 0, 0, 2,
                               0x01, 0, 0, 0x07, 0, 0, 0, 3, 0, 0, 0x40, 0, 0, 0, 0x10, 0, 0, 0, 0, 14,
                               0x01, 0, 0, 0x0C, 0, 0, 0, 0, 0, 0, 0x80, 0, 0, 0, 0x10, 0, 0, 0, 0, 14]);
        // A class file of Java 8 (major version 0x34), long enough to be read as 52 slices, whose
        // following bytes happen to spell an x86_64 cpu type.
        var classFile = new byte[8 + 52 * 20];
        byte[] header = [0xCA, 0xFE, 0xBA, 0xBE, 0, 0, 0, 0x34, 0x01, 0, 0, 0x07];
        header.CopyTo(classFile, 0);
        var java = Write(classFile);
        try
        {
            Program.Check(MachOFile.ReadArchitectures(thin).SequenceEqual([GameArchitecture.X64])
                          && MachOFile.ReadArchitectures(universal).SequenceEqual([GameArchitecture.X64, GameArchitecture.Arm64]),
                "a single and a universal binary list their architectures",
                "both games installed on the macOS VM are universal (2026-10-26)");

            Program.Check(MachOFile.ReadArchitectures(java).Count == 0,
                "a Java class file is not taken for a universal binary",
                "it shares the magic number; its version read as a slice count would be a garbage list");

            IReadOnlyList<GameArchitecture> both = [GameArchitecture.X64, GameArchitecture.Arm64];
            Program.Check(MachOFile.RunsAs(both, GameArchitecture.X64) == GameArchitecture.X64
                          && MachOFile.RunsAs(both, GameArchitecture.Arm64) == GameArchitecture.Arm64
                          && MachOFile.RunsAs([GameArchitecture.X64], GameArchitecture.Arm64) == GameArchitecture.X64,
                "a universal binary runs as the machine; an Intel one through Rosetta on Apple Silicon",
                "MelonLoader ships x64 only: handed to a game running as arm64 it never loads");
        }
        finally
        {
            File.Delete(thin);
            File.Delete(universal);
            File.Delete(java);
        }
    }

    internal static void WhatABundleSays()
    {
        Program.Section("A macOS bundle: what its Info.plist and its icon say");

        Program.Check(MacBundle.PlistString(Plist, "CFBundleExecutable") == "My Game"
                      && MacBundle.PlistString(Plist, "CFBundleIconFile") == "PlayerIcon.icns"
                      && MacBundle.PlistString(Plist, "CFBundleName") is null,
            "a property list naming Apple's DTD is read, key by key",
            "TapNinja.app runs \"Tap Ninja\": the binary is named there, not by the bundle (2026-10-26)");

        Program.Check(MacBundle.PlistString("bplist00\u0001\u0002", "CFBundleExecutable") is null,
            "a binary property list answers nothing, rather than garbage",
            "the bundle's only binary is then taken instead");

        var data = Path.Combine("games", "My Game", "Game.app", "Contents", "Resources", "Data");
        Program.Check(MacBundle.BundleOfDataDirectory(data) == Path.Combine("games", "My Game", "Game.app")
                      && MacBundle.BundleOfDataDirectory(Path.Combine("games", "My Game", "Game_Data")) is null,
            "a bundle's data folder leads back to the bundle; a <Game>_Data does not",
            "everything that names the game's executable follows from this");

        static byte[] Png(int size) =>
        [
            0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10, 0, 0, 0, 13,
            (byte)'I', (byte)'H', (byte)'D', (byte)'R',
            0, 0, 0, (byte)size, 0, 0, 0, (byte)size,
        ];

        static byte[] Entry(string type, byte[] body)
        {
            var length = body.Length + 8;
            return [.. System.Text.Encoding.ASCII.GetBytes(type),
                    (byte)(length >> 24), (byte)(length >> 16), (byte)(length >> 8), (byte)length, .. body];
        }

        byte[] entries = [.. Entry("is32", new byte[20]), .. Entry("ic11", Png(32)), .. Entry("ic07", Png(128))];
        var total = entries.Length + 8;
        byte[] icns = [(byte)'i', (byte)'c', (byte)'n', (byte)'s',
                       (byte)(total >> 24), (byte)(total >> 16), (byte)(total >> 8), (byte)total, .. entries];

        Program.Check(ExecutableIconReader.ParseIcns(icns, 64) is { IsPng: true, Width: 32 }
                      && ExecutableIconReader.ParseIcns(icns, 16) is { Width: 32 }
                      && ExecutableIconReader.ParseIcns(icns, 256) is { Width: 128 },
            "an .icns gives the largest PNG that fits, or the smallest when none does",
            "the same choice as for a Windows icon; an old packed entry is skipped");

        Program.Check(MacPlatform.FirstListed("(\n    \"fr-FR\",\n    \"en-US\"\n)") == "fr-FR"
                      && MacPlatform.FirstListed(null) is null,
            "the system's first chosen language, as `defaults` prints the list",
            "a desktop launch sets no LANG on macOS");
    }

    /// <summary>A sandboxed IL2CPP game in a bundle: found, described, and its start file put in and taken out.</summary>
    internal static void AGameInABundle()
    {
        Program.Section("A macOS game in a bundle: found, and started through its loader");

        var root = Path.Combine(Path.GetTempPath(), "ugt-mac-" + Guid.NewGuid().ToString("N"));
        var folder = Path.Combine(root, "My Game");
        var bundle = Path.Combine(folder, "Game.app");
        var binary = Path.Combine(bundle, "Contents", "MacOS", "My Game");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(binary)!);
            Directory.CreateDirectory(Path.Combine(bundle, "Contents", "Resources", "Data", "il2cpp_data"));
            Directory.CreateDirectory(Path.Combine(bundle, "Contents", "Frameworks"));
            File.WriteAllText(Path.Combine(bundle, "Contents", "Info.plist"), Plist);
            File.WriteAllBytes(Path.Combine(bundle, "Contents", "Frameworks", "GameAssembly.dylib"), []);
            byte[] machO = [0xCF, 0xFA, 0xED, 0xFE, 0x07, 0x00, 0x00, 0x01];
            File.WriteAllBytes(binary, machO);

            Program.Check(UnityGameProbe.FindGameFolders(root).SequenceEqual([folder]),
                "the game's folder is the one holding the .app, never the bundle itself",
                "the loaders go beside the bundle — both macOS builds lay out that way");

            var game = UnityGameProbe.Probe(folder);
            Program.Check(game is { Name: "My Game", ExecutablePath: var exe, Runtime: UnityRuntime.Il2Cpp,
                                    Architecture: GameArchitecture.X64, IsWindowsBuild: false }
                          && exe == bundle,
                "a bundle's game is described: its bundle, IL2CPP from its Frameworks, its slice",
                "Bioprototype's macOS build is IL2CPP where its Linux one is Mono (2026-10-26)");

            var melon = new LoaderDescriptor { Id = "melonloader", Display = "MelonLoader" };
            var recorded = NativeLaunch.Install(game!, melon, existing: null);
            var moved = binary + ".ugt";
            var script = File.ReadAllText(binary);
            Program.Check(recorded is { Executable: "Game.app/Contents/MacOS/My Game", MovedTo: "Game.app/Contents/MacOS/My Game.ugt" }
                          && File.ReadAllBytes(moved).SequenceEqual(machO)
                          && NativeLaunch.IsInPlace(game!)
                          && script.Contains("cd \"$(dirname \"$(readlink -f \"$0\")\")/../../..\" || exit 1")
                          && script.Contains("export DYLD_INSERT_LIBRARIES=\"$PWD/MelonLoader.Bootstrap.dylib")
                          && script.Contains("exec './Game.app/Contents/MacOS/My Game.ugt' \"$@\"")
                          && !script.Contains('\r'),
                "the start file takes the binary's place inside the bundle",
                "Steam opens a bundle through LaunchServices, which passes no DYLD_INSERT_LIBRARIES on");

            Program.Check(UnityGameProbe.Probe(folder) is { Architecture: GameArchitecture.X64 },
                "once installed, the game is still read as what it runs as",
                "read through the start file, both installed games were refused by their own install (2026-10-26)");

            const string shipped ="#!/bin/sh\n# MACOS: architectures to run the game as\narchpreference=\"arm64,x86_64\"\n"
                                   + "        export ARCHPREFERENCE=\"${archpreference}\"\n";
            Program.Check(NativeLaunch.WithArchPreference(shipped, GameArchitecture.X64)
                              == shipped.Replace("archpreference=\"arm64,x86_64\"", "archpreference=\"x86_64\"")
                          && NativeLaunch.WithArchPreference(shipped, GameArchitecture.Arm64) == shipped,
                "BepInEx's script runs the game as the slice the loader was chosen for",
                "its arm64-first default stopped on an Intel Mac: \"Unknown architecture: arm64\" (2026-10-26)");

            var removed = new List<string>();
            NativeLaunch.Remove(folder, recorded!, removed);
            Program.Check(File.ReadAllBytes(binary).SequenceEqual(machO) && !File.Exists(moved),
                "uninstall gives the bundle its binary back",
                "the game folder must end as the game left it");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>A native macOS IL2CPP game under BepInEx 6: what its archive lacks, and Rosetta on Apple Silicon.</summary>
    internal static void BepInExIl2CppOnAMac()
    {
        Program.Section("A macOS IL2CPP game under BepInEx 6: links, setting, Rosetta");

        var links = MacIl2CppLayout.LinksFor("My Game.app", "My Game.app/Contents/MacOS/My Game");
        Program.Check(links.Count == 2
                      && links[0] is { Path: "My Game_Data", Target: "My Game.app/Contents/Resources/Data" }
                      && links[1] is { Path: "GameAssembly.dylib", Target: "My Game.app/Contents/Frameworks/GameAssembly.dylib" },
            "the data folder is linked under the name BepInEx derives from the moved binary",
            "BepInEx looks for <ProcessName>_Data beside the bundle; the process is \"My Game.ugt\", so \"My Game\"");

        const string cfg = "[Caching]\nEnableAssemblyCache = true\n\n[IL2CPP]\n## comment\nScanMethodRefs = true\n";
        var (set, previous) = MacIl2CppLayout.SetValue(cfg, "IL2CPP", "ScanMethodRefs", "false");
        var (created, none) = MacIl2CppLayout.SetValue(null, "IL2CPP", "ScanMethodRefs", "false");
        Program.Check(previous == "true" && MacIl2CppLayout.ValueOf(set, "IL2CPP", "ScanMethodRefs") == "false"
                      && MacIl2CppLayout.SetValue(set, "IL2CPP", "ScanMethodRefs", previous!).Text == cfg
                      && none is null && created == "[IL2CPP]\nScanMethodRefs = false\n"
                      && MacIl2CppLayout.ValueOf(MacIl2CppLayout.RemoveKey(created, "IL2CPP", "ScanMethodRefs"), "IL2CPP", "ScanMethodRefs") is null,
            "ScanMethodRefs is set, then put back as it was — or removed when it was absent",
            "the generator fails on a universal GameAssembly; the setting goes with our loader");

        Program.Check(MacIl2CppLayout.ValueOf("[Other]\nScanMethodRefs = true\n", "IL2CPP", "ScanMethodRefs") is null,
            "a key of the same name in another section is not ours",
            "BepInEx.cfg is read section by section");

        Program.Check(MacIl2CppLayout.SettingsFor(false).Count == 0
                      && MacIl2CppLayout.SettingsFor(true) is [("IL2CPP", "ScanMethodRefs", "false")],
            "method scanning is turned off only when GameAssembly is universal, and nothing else is changed",
            "UGT Mod's patcher runs before BepInEx's relay of Unity's log, which can therefore stay on");

        var root = Path.Combine(Path.GetTempPath(), "ugt-maclayout-" + Guid.NewGuid().ToString("N"));
        try
        {
            var config = Path.Combine(root, MacIl2CppLayout.ConfigFile);
            Directory.CreateDirectory(Path.GetDirectoryName(config)!);
            File.WriteAllText(config, "[IL2CPP]\nScanMethodRefs = true\n\n[Logging]\nUnityLogListening = false\n");
            var record = new ReceiptMacLayout
            {
                Settings =
                [
                    new ReceiptSetting { Section = "IL2CPP", Key = "ScanMethodRefs", Value = "false", Previous = "true" },
                    new ReceiptSetting { Section = "Logging", Key = "UnityLogListening", Value = "false", Previous = null },
                ],
            };
            var removed = new List<string>();
            var kept = new List<string>();
            MacIl2CppLayout.Remove(root, record, removed, kept);
            var after = File.ReadAllText(config);
            Program.Check(kept.Count == 1 && kept[0].Contains("ScanMethodRefs = true") && removed.Count == 1
                          && MacIl2CppLayout.ValueOf(after, "IL2CPP", "ScanMethodRefs") == "true"
                          && MacIl2CppLayout.ValueOf(after, "Logging", "UnityLogListening") is null,
                "uninstall takes back each setting on its own: one changed since is left and said, one that was absent goes",
                "the person's own value is never overwritten by ours being taken back");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }

        GameInstall Game(GameArchitecture runsAs, params GameArchitecture[] slices) =>
            new() { Name = "g", Path = "g", Architecture = runsAs, MacSlices = slices };
        Program.Check(NativeLaunch.RunsUnderRosetta(Game(GameArchitecture.Arm64, GameArchitecture.X64, GameArchitecture.Arm64), "x64")
                      && !NativeLaunch.RunsUnderRosetta(Game(GameArchitecture.Arm64, GameArchitecture.Arm64), "x64")
                      && !NativeLaunch.RunsUnderRosetta(Game(GameArchitecture.X64, GameArchitecture.X64, GameArchitecture.Arm64), "x64")
                      && !NativeLaunch.RunsUnderRosetta(Game(GameArchitecture.Arm64, GameArchitecture.X64, GameArchitecture.Arm64), "universal"),
            "an Intel-only loader on Apple Silicon runs the game's x86_64 slice through Rosetta — when it has one",
            "BepInEx 6 publishes its macOS builds for Intel only; an arm64-only game cannot take it");
    }

    /// <summary>Where the files of a UGT Mod archive go: the plugin folder, and BepInEx's own for the patcher.</summary>
    internal static void WhereTheModArchiveGoes()
    {
        Program.Section("Where the files of a UGT Mod archive go");

        LoaderDescriptor Loader(string id, string dir) => new() { Id = id, PluginDir = dir };
        var il2cpp = Loader("bepinex6-il2cpp", "BepInEx/plugins/UnityGameTranslator");

        Program.Check(ModArchiveLayout.TargetOf("UnityGameTranslator.dll", il2cpp) == "BepInEx/plugins/UnityGameTranslator/UnityGameTranslator.dll"
                      && ModArchiveLayout.TargetOf("patchers/" + ModArchiveLayout.PatcherAssemblyName, il2cpp)
                      == "BepInEx/patchers/UnityGameTranslator/" + ModArchiveLayout.PatcherAssemblyName,
            "the patcher goes to BepInEx/patchers, the mod to its plugin folder",
            "BepInEx reads patchers from that folder only: left with the plugin, it never runs and the game stops at start-up");

        Program.Check(ModArchiveLayout.PatcherDirOf(Loader("melonloader", "Mods")) is null
                      && ModArchiveLayout.PatcherDirOf(Loader("bepinex5", "BepInEx/plugins/UnityGameTranslator")) is null
                      && ModArchiveLayout.PatcherDirOf(Loader("bepinex6-il2cpp", "BepInEx/plugins")) is null,
            "no other loader has one, and never BepInEx/patchers itself",
            "that folder is shared with other people's patchers, and uninstall removes what this names");
    }

    /// <summary>UGT Manager updating itself on a Mac: which archive, and the bundle swapped whole.</summary>
    internal static void HowTheMacAppUpdates()
    {
        Program.Section("UGT Manager on macOS: which archive, and the bundle replaced whole");

        Program.Check(Update.SelfUpdater.AssetName("macos", GameArchitecture.Arm64, "1.0.0") == "UnityGameTranslatorManager-v1.0.0-osx-arm64.tar.gz"
                      && Update.SelfUpdater.AssetName("macos", GameArchitecture.X64, "1.0.0") == "UnityGameTranslatorManager-v1.0.0-osx-x64.tar.gz"
                      && Update.SelfUpdater.AssetName("linux", GameArchitecture.Arm64, "1.0.0") is null,
            "each Mac gets the archive of its own processor, named as prepare-release.ps1 writes it",
            "a name that differs is an update that is quietly never found");

        var app = Path.Combine("Applications", "UGT Manager.app");
        Program.Check(MacBundle.BundleOfBinary(Path.Combine(app, "Contents", "MacOS", "unitygametranslator-manager")) == app
                      && MacBundle.BundleOfBinary(Path.Combine("opt", "ugt", "unitygametranslator-manager")) is null
                      && MacBundle.IsTranslocated("/private/var/folders/x/AppTranslocation/1A2B/d/UGT Manager.app"),
            "the running bundle is found from its binary, and macOS's temporary copy is told apart",
            "an update written into the temporary copy would vanish at the next launch");

        var root = Path.Combine(Path.GetTempPath(), "ugt-update-" + Guid.NewGuid().ToString("N"));
        var bundle = Path.Combine(root, "Applications", Platform.MacPlatform.AppBundleName);
        var extracted = Path.Combine(root, "staging");
        try
        {
            Directory.CreateDirectory(Path.Combine(bundle, "Contents", "MacOS"));
            File.WriteAllText(Path.Combine(bundle, "Contents", "MacOS", "unitygametranslator-manager"), "old");
            File.WriteAllText(Path.Combine(bundle, "Contents", "Info.plist"), "old plist");
            Directory.CreateDirectory(Path.Combine(extracted, Platform.MacPlatform.AppBundleName, "Contents", "MacOS"));
            File.WriteAllText(Path.Combine(extracted, Platform.MacPlatform.AppBundleName, "Contents", "MacOS", "unitygametranslator-manager"), "new");
            File.WriteAllText(Path.Combine(extracted, Platform.MacPlatform.AppBundleName, "Contents", "Info.plist"), "new plist");

            var previous = Update.SelfUpdater.ReplaceBundle(bundle, extracted, "unitygametranslator-manager", "0.5.4");
            Program.Check(File.ReadAllText(Path.Combine(bundle, "Contents", "MacOS", "unitygametranslator-manager")) == "new"
                          && File.ReadAllText(Path.Combine(bundle, "Contents", "Info.plist")) == "new plist"
                          && File.ReadAllText(Path.Combine(previous, "Contents", "MacOS", "unitygametranslator-manager")) == "old",
                "the whole bundle is replaced, the old one kept aside until the new one has run",
                "the binary alone under the old bundle's seal would no longer verify");

            Program.Check(Update.SelfUpdater.ClearPreviousBundles(bundle) == 1 && !Directory.Exists(previous) && Directory.Exists(bundle),
                "the next start clears the old bundle, and only it", "a copy left behind would sit in the Applications folder for ever");

            Directory.CreateDirectory(Path.Combine(extracted, "empty"));
            var refused = false;
            try { Update.SelfUpdater.ReplaceBundle(bundle, Path.Combine(extracted, "empty"), "unitygametranslator-manager", "0.5.5"); }
            catch (InvalidOperationException) { refused = true; }
            Program.Check(refused && File.ReadAllText(Path.Combine(bundle, "Contents", "MacOS", "unitygametranslator-manager")) == "new",
                "a download without the bundle replaces nothing", "the tool that runs must never be removed for nothing");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>A Windows game through Wine on a Mac, recognised on Wine's command line.</summary>
    internal static void WhichWineGameRuns()
    {
        Program.Section("A Windows game through Wine on a Mac: seen running from Wine's command line");

        var folder = Path.Combine("Bottles", "Steam", "drive_c", "Program Files (x86)", "Steam", "steamapps", "common", "My Game");
        var game = new GameInstall { Name = "My Game", Path = folder, ExecutablePath = Path.Combine(folder, "My Game.exe") };

        Program.Check(MacWineProcesses.Runs(@"wine64-preloader C:\Program Files (x86)\Steam\steamapps\common\My Game\My Game.exe", game)
                      && MacWineProcesses.Runs("\"/Applications/CrossOver.app/Contents/SharedSupport/CrossOver/bin/wine\" \"C:\\Games\\my game\\MY GAME.EXE\" -screen", game),
            "the game's folder and executable at the end of a path on Wine's command line, whatever the drive and the case",
            "Wine's process is Wine's own program: read from the file it runs, the game was never seen running and could be written into");

        Program.Check(MacWineProcesses.Runs(@"C:\Program Files (x86)\Steam\steamapps\common\My Game\My Game.exe -screen 1", game),
            "a process Wine renamed after the game is seen too: its line starts with the game's own path",
            "Wine commonly names its process after the Windows program it runs");

        Program.Check(!MacWineProcesses.Runs(@"wine64-preloader C:\Games\Other\My Game.exe", game)
                      && !MacWineProcesses.Runs(@"wine64-preloader C:\Games\My Game\My Game.exe.bak", game)
                      && !MacWineProcesses.Runs("/usr/bin/ssh host", game),
            "another game's executable of the same name, or a longer file name, is not this game",
            "a write refused for nothing would be a game that cannot be set up while another one plays");

        Program.Check(!MacWineProcesses.Runs(@"zsh -c perl -e ""sleep 60"" ""C:\Games\My Game\My Game.exe""", game)
                      && !MacWineProcesses.Runs(@"grep -r C:\Games\My Game\My Game.exe /tmp", game),
            "a command that merely names the path is not the game",
            "measured: the shell running a test script was taken for the running game (2026-10-26)");
    }

    private static string Write(byte[] bytes)
    {
        var path = Path.Combine(Path.GetTempPath(), "ugt-macho-" + Guid.NewGuid().ToString("N"));
        File.WriteAllBytes(path, bytes);
        return path;
    }
}
