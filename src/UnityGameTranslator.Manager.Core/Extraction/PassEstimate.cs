using UnityGameTranslator.Manager.Core.GameFiles;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// WHAT A PASS WILL TAKE, SAID BEFORE IT STARTS — from the size of the files it will read, nothing else (no file is opened). Compared
/// with the memory free at the start, it is what refuses a pass with its reason before the click; compared with what the pass holds, it
/// is what says a pass has gone further than announced.
///
/// MEASURED (2026-11-14, process peaks of the cold chain's steps on eight Mono games, `analyse/smart-suivi-manager.md`):
///  · the code facts hold the IL's calls of every assembly of `Managed`: 22 to 26 times their bytes (bio 29 MB gave 700 MB, wild-at-heart
///    21 MB gave 470 MB, timberborn 45 MB gave 1 160 MB);
///  · the inventory and the units hold the texts, not the files: 0.1 to 0.9 of the data folder, the largest ratios on the smallest
///    folder (179 MB gave 161 MB) and on the most text-dense of the big ones (7 709 MB gave 3 527 MB, 0.46; 916 MB gave 404 MB, 0.44);
///  · a floor that every game takes whatever its size;
///  · the native code of an IL2CPP game (its `GameAssembly` and metadata) is read twice, for the literals then for the facts, each reading in a process of its own on thirteen games (2026-11-16, `banc-unity/tools/
///    parity-codepeak.ps1`): the peak of the literals is 5.7 to 7.9 times the bytes read, the facts 9.9 to 14.0 (the heaviest: 1 142 MB for 112 MB).
/// So the estimate takes the top of what was measured: it announces more than a game takes, rarely less. It is not a limit.
/// </summary>
public static class PassEstimate
{
    /// <summary>What every pass takes, however small the game.</summary>
    public const long FloorBytes = 150L << 20;

    /// <summary>Peak of the code facts per byte of assemblies: measured 22 to 26, 25 taken.</summary>
    public const double AssembliesFactor = 25;

    /// <summary>Peak of the inventory and units per byte of the data folder: measured 0.1 to 0.9, 0.5 taken (the most text-dense large games measured 0.44 and 0.46).</summary>
    public const double DataFactor = 0.5;

    /// <summary>Peak of the facts of an IL2CPP game's native code per byte of its `GameAssembly` and metadata: measured 9.9 to 14.0 on thirteen games, 14 taken. The code is read while the data folder's texts are not held.</summary>
    public const double NativeFactor = 14;

    /// <summary>The peak announced for a game whose `*_Data` folder is given.</summary>
    public static long Peak(string dataFolder)
    {
        long data = Directory.EnumerateFiles(dataFolder, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
        string managed = Path.Combine(dataFolder, "Managed");
        long assemblies = Directory.Exists(managed) ? Directory.EnumerateFiles(managed, "*.dll").Sum(f => new FileInfo(f).Length) : 0;
        // an IL2CPP game: the native binary next to the data folder, and its metadata inside it (already counted in the data, where it is read as code instead)
        string? game = Path.GetDirectoryName(dataFolder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        string binary = game is null ? "" : Path.Combine(game, "GameAssembly.dll");
        long native = 0;
        if (File.Exists(binary))
        {
            native = new FileInfo(binary).Length;
            if (Il2CppMetadata.PathIn(dataFolder) is { } metadata) native += new FileInfo(metadata).Length;
        }

        return Of(data, assemblies, native);
    }

    /// <summary>The estimate from the sizes: the data folder, the managed assemblies, the native code (an IL2CPP game).</summary>
    public static long Of(long dataBytes, long assemblyBytes, long nativeBytes = 0) =>
        FloorBytes + (long)(DataFactor * dataBytes) + (long)(AssembliesFactor * assemblyBytes) + (long)(NativeFactor * nativeBytes);
}
