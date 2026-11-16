using UnityGameTranslator.Manager.Core.Detection;
using UnityGameTranslator.Manager.Core.Model;
using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.GameFiles;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>What the reading of an IL2CPP game's code decides BEFORE it loads anything: which metadata it reads, and what it says of the others. The reading itself is held against the prototype's inventory by the parity bench (opt-in, it needs games).</summary>
internal static class Il2CppChecks
{
    private static string Game(int? version, bool plain = true, string? literal = null)
    {
        string game = Path.Combine(Path.GetTempPath(), "ugt-check-il2cpp-" + Guid.NewGuid().ToString("N"));
        string metadata = Path.Combine(game, "Some_Data", "il2cpp_data", "Metadata");
        Directory.CreateDirectory(metadata);
        File.WriteAllText(Path.Combine(game, "Some_Data", "globalgamemanagers"), "");
        File.WriteAllText(Path.Combine(game, "GameAssembly.dll"), "");
        var head = new byte[32];
        BitConverter.GetBytes(plain ? 0xFAB11BAFu : 0x12345678u).CopyTo(head, 0);
        BitConverter.GetBytes(version ?? 0).CopyTo(head, 4);
        var file = head.ToList();
        if (literal is not null)
        {
            // one string literal: the table (offset 8: where, 12: its size) is one entry of length and index, the texts' data (offset 16) follows it
            var text = System.Text.Encoding.UTF8.GetBytes(literal);
            BitConverter.GetBytes(32).CopyTo(head, 8);
            BitConverter.GetBytes(8).CopyTo(head, 12);
            BitConverter.GetBytes(40).CopyTo(head, 16);
            file = head.Concat(BitConverter.GetBytes(text.Length)).Concat(BitConverter.GetBytes(0)).Concat(text).ToList();
        }
        File.WriteAllBytes(Path.Combine(metadata, "global-metadata.dat"), file.ToArray());
        return game;
    }

    private static string Root([System.Runtime.CompilerServices.CallerFilePath] string path = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, "..", ".."));

    /// <summary>
    /// The four packages that read a game's native code are the ones AUDITED (analyse/audit-dependances-il2cpp-2026-11-15.md §9: MIT, owners read on nuget.org the 2026-11-16): the exact version and the
    /// content hash NuGet recorded for each when they were read. A package that moves, or changes under the same version, stops here — and a person reads the audit again before this list moves.
    /// </summary>
    public static void AuditedPackages()
    {
        Program.Section("IL2CPP: the packages that read native code are the audited ones");

        var audited = new Dictionary<string, (string Version, string Hash)>
        {
            ["Samboy063.LibCpp2IL"] = ("2022.1.0-pre-release.18", "9zJdTAeErpwJpYDHYwwI0MAC1OyBEfC1ce7dpAOYRUUYCfeaKVWxnSCcyaoY6HDzIoxPkhbfllbwOe49ZmUYuQ=="),
            ["Iced"] = ("1.17.0", "8x+HCVTl/HHTGpscH3vMBhV8sknN/muZFw9s3TsI8SA6+c43cOTCi2+jE4KsU8pNLbJ++iF2ZFcpcXHXtDglnw=="),
            ["AssetRipper.Primitives"] = ("3.1.3", "djZbN/+EXmI+Oia9Pm0LyjZVCPLf60TPSL5rGb7mBEYM5F4CN3nPFXvl2yA5LanPZoHS1Yq7PghGUmkP7Pv9RQ=="),
            ["Samboy063.WasmDisassembler"] = ("2022.1.0-pre-release.15", "e6qw81SHS+fS7iZ3qfqZBavVarYbkPElNgDCANF6dNFTYq5+hc80am+4FqQDl+ZVNS47bZDZobxIzHhmriCXGg=="),
        };
        foreach (var project in new[] { "UnityGameTranslator.Manager.Core", "UnityGameTranslator.Manager.Gui", "UnityGameTranslator.Manager.Cli" })
        {
            string file = Path.Combine(Root(), "src", project, "packages.lock.json");
            Program.Check(File.Exists(file), $"{project} has its lock file (restored from it, never from a range)", file);
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(file));
            var graph = doc.RootElement.GetProperty("dependencies").GetProperty("net8.0");
            var found = audited.Keys.Where(k => graph.TryGetProperty(k, out var e) && e.GetProperty("resolved").GetString() == audited[k].Version && e.GetProperty("contentHash").GetString() == audited[k].Hash).ToList();
            Program.Check(found.Count == audited.Count, $"{project}: the four packages are the audited versions with the audited content", string.Join(", ", audited.Keys.Except(found)));
        }

        // the restore is locked for a build and a check, and a publish for one runtime restores into a lock file of its own (it would be refused by the committed one)
        string props = File.ReadAllText(Path.Combine(Root(), "Directory.Build.props")), release = File.ReadAllText(Path.Combine(Root(), "prepare-release.ps1"));
        Program.Check(props.Contains("<RestoreLockedMode>true</RestoreLockedMode>", StringComparison.Ordinal) && props.Contains("<NuGetLockFilePath>$(MSBuildProjectDirectory)/obj/publish.packages.lock.json</NuGetLockFilePath>", StringComparison.Ordinal)
                      && release.Contains("-p:PublishRestore=true", StringComparison.Ordinal),
            "the restore is locked, and a publish for one runtime has a lock file of its own", "");

        // the reader must keep the library from asking a person for addresses on a console (audit §5): the walk refuses to run when it is allowed
        string library = File.ReadAllText(Path.Combine(Root(), "src", "UnityGameTranslator.Manager.Core", "GameFiles", "Il2CppLibrary.cs"));
        Program.Check(library.Contains("if (LibCpp2IlMain.Settings.AllowManualMetadataAndCodeRegInput) throw", StringComparison.Ordinal),
            "every reading through LibCpp2IL refuses to run if it was left allowed to ask for addresses by hand", "");
    }

    public static void Metadata()
    {
        Program.Section("IL2CPP: which metadata the code is read for, and what is said of the others");

        Program.Check(Il2CppMetadata.Measured.SequenceEqual(new[] { 27, 29, 31 }) && Il2CppMetadata.Reads(29) && !Il2CppMetadata.Reads(39) && !Il2CppMetadata.Reads(28) && !Il2CppMetadata.Reads(24),
            "the versions read are those the prototype was measured on (27, 29, 31): 39 (Unity 6000.3) and the ones never met are not", string.Join(",", Il2CppMetadata.Measured));
        Program.Check(Il2CppMetadata.WhyNotRead(39) == "UGT Manager does not read the code of games built with Unity 6000.3 or later yet (IL2CPP metadata version 39). Smart needs it."
                      && Il2CppMetadata.WhyNotRead(28).Contains("version 28", StringComparison.Ordinal) && Il2CppMetadata.WhyNotRead(28).Contains("27, 29, 31", StringComparison.Ordinal),
            "a version this reader does not read is refused with the version said, and the ones it reads", Il2CppMetadata.WhyNotRead(39));

        string v39 = Game(39, literal: "Play now"), v31 = Game(31), encrypted = Game(31, plain: false);
        try
        {
            string data39 = Path.Combine(v39, "Some_Data");
            Program.Check(Il2CppMetadata.VersionOf(Il2CppMetadata.PathIn(data39)!) == 39 && Il2CppMetadata.VersionOf(Il2CppMetadata.PathIn(Path.Combine(encrypted, "Some_Data"))!) is null && Il2CppMetadata.PathIn(Path.Combine(v39, "nowhere")) is null,
                "the version is read from the header, a file that is not plain metadata has none, a game with no metadata has no file", "");

            // the reader is the game's, chosen by how it was built — a native game is never given the IL reader
            Program.Check(CodeReaders.For(v31, Path.Combine(v31, "Some_Data")) is Il2CppCodeReader && CodeReaders.For(v31, Path.Combine(v31, "nowhere")) is null,
                "a game with a GameAssembly and its metadata gets the native reader; one with no metadata gets none (said, never read in part)", "");

            // like the prototype (Inventory.cs, its reading of version 39): the code is not read — no library is asked to try it (≈ 7 GB measured for no consumer) — and the literals stay whole in
            // `code:global-metadata`, said
            var refused = new Il2CppCodeReader(v39, data39).Literals();
            Program.Check(refused.Literals.Count == 1 && refused.Literals[0] is { Dll: "global-metadata", Consumer: "", Text: "Play now" }
                          && refused.NotRead.SequenceEqual(new[] { "il2cpp code not read, literals kept whole: " + Il2CppMetadata.WhyNotRead(39) }),
                "a game of metadata 39 keeps its literals whole and says why the code is not read", string.Join(" | ", refused.NotRead));
            var facts = new Il2CppCodeReader(v39, data39).Facts();
            Program.Check(facts.Assemblies == 0 && facts.NotRead.SequenceEqual(new[] { Il2CppMetadata.WhyNotRead(39) }), "the facts of the same game are refused the same way", string.Join(" | ", facts.NotRead));
            var cipher = new Il2CppCodeReader(encrypted, Path.Combine(encrypted, "Some_Data")).Literals();
            Program.Check(cipher.Literals.Count == 0 && cipher.NotRead.Count == 1 && cipher.NotRead[0].StartsWith("metadata not plain", StringComparison.Ordinal), "encrypted metadata is said, not read", string.Join(" | ", cipher.NotRead));

            // the pass is refused with the same fact, before it asks anything; a measured version still lacks the scripts' fields (T3)
            Program.Check(SmartPassPlan.WhyUnreadable(UnityRuntime.Il2Cpp, v39) == Il2CppMetadata.WhyNotRead(39)
                          && SmartPassPlan.WhyUnreadable(UnityRuntime.Il2Cpp, v31) == "UGT Manager does not run Smart on IL2CPP games yet.",
                "the pass says the metadata version when that is what stops it, and that Smart does not run there yet otherwise", SmartPassPlan.WhyUnreadable(UnityRuntime.Il2Cpp, v39) ?? "");
        }
        finally { foreach (var g in new[] { v39, v31, encrypted }) Directory.Delete(g, true); }
    }
}
