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
///  · a floor that every game takes whatever its size.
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

    /// <summary>The peak announced for a game whose `*_Data` folder is given.</summary>
    public static long Peak(string dataFolder)
    {
        long data = Directory.EnumerateFiles(dataFolder, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
        string managed = Path.Combine(dataFolder, "Managed");
        long assemblies = Directory.Exists(managed) ? Directory.EnumerateFiles(managed, "*.dll").Sum(f => new FileInfo(f).Length) : 0;
        return Of(data, assemblies);
    }

    /// <summary>The estimate from the two sizes.</summary>
    public static long Of(long dataBytes, long assemblyBytes) => FloorBytes + (long)(DataFactor * dataBytes) + (long)(AssembliesFactor * assemblyBytes);
}
