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

    private static string Write(byte[] bytes)
    {
        var path = Path.Combine(Path.GetTempPath(), "ugt-macho-" + Guid.NewGuid().ToString("N"));
        File.WriteAllBytes(path, bytes);
        return path;
    }
}
