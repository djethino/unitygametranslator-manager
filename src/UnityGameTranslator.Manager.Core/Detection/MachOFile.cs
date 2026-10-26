using UnityGameTranslator.Manager.Core.Model;

namespace UnityGameTranslator.Manager.Core.Detection;

/// <summary>
/// Just enough Mach-O reading to answer "which architecture will this macOS game run as?" — the
/// counterpart of <see cref="PeFile"/>.
///
/// ⚠ A macOS executable may hold several architectures (a "universal" binary: x86_64 AND arm64),
/// and the one that matters is the one the system will pick, not the list. That answer decides the
/// loader build: MelonLoader publishes an x64 build only, and an x64 library cannot be injected
/// into a game running as arm64.
/// </summary>
public static class MachOFile
{
    private const uint MhMagic = 0xFEEDFACE;      // 32-bit, read little-endian
    private const uint MhMagic64 = 0xFEEDFACF;    // 64-bit, read little-endian
    private const uint FatMagic = 0xCAFEBABE;     // universal, read big-endian
    private const uint FatMagic64 = 0xCAFEBABF;

    private const int CpuArch64 = 0x01000000;
    private const int CpuTypeX86 = 7;
    private const int CpuTypeArm = 12;

    /// <summary>
    /// More slices than any universal binary carries. Java class files share the fat magic, and
    /// their next four bytes — a version — read as a count far above this.
    /// </summary>
    private const uint MaxSlices = 16;

    /// <summary>The architectures a Mach-O file holds; empty when it is not one, or holds none we know.</summary>
    public static IReadOnlyList<GameArchitecture> ReadArchitectures(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            Span<byte> header = stackalloc byte[8];
            if (stream.Read(header) != 8) return [];

            var little = BitConverter.ToUInt32(header[..4]);
            if (little is MhMagic or MhMagic64)
            {
                var single = Of(BitConverter.ToInt32(header[4..8]));
                return single == GameArchitecture.Unknown ? [] : [single];
            }

            var big = BigEndian(header[..4]);
            if (big is not (FatMagic or FatMagic64)) return [];

            var count = BigEndian(header[4..8]);
            if (count is 0 or > MaxSlices) return [];

            // fat_arch: cputype, cpusubtype, offset, size, align (5 × 4 bytes);
            // fat_arch_64: cputype, cpusubtype, offset (8), size (8), align, reserved — 32 bytes.
            var entrySize = big == FatMagic64 ? 32 : 20;
            Span<byte> entry = stackalloc byte[entrySize];
            var found = new List<GameArchitecture>();

            for (var i = 0; i < count; i++)
            {
                if (stream.Read(entry) != entrySize) return [];
                var arch = Of((int)BigEndian(entry[..4]));
                if (arch != GameArchitecture.Unknown && !found.Contains(arch)) found.Add(arch);
            }

            return found;
        }
        catch (Exception ex) when (Reading.Failed(ex))
        {
            // "Unknown" asks the person instead of guessing — the cause of the question is here.
            Faults.Say("MachOFile.ReadArchitectures", ex, Sanitize.Path(path));
            return [];
        }
    }

    /// <summary>
    /// What the system runs a binary holding <paramref name="slices"/> as, on a machine of
    /// <paramref name="host"/>: its own architecture when the binary has it, x86_64 through
    /// Rosetta on an Apple Silicon machine otherwise, and the only slice there is when it is alone.
    /// Unknown when none of that applies — never a guess.
    /// </summary>
    public static GameArchitecture RunsAs(IReadOnlyList<GameArchitecture> slices, GameArchitecture host)
    {
        if (slices.Contains(host)) return host;
        if (host == GameArchitecture.Arm64 && slices.Contains(GameArchitecture.X64)) return GameArchitecture.X64;
        return slices.Count == 1 ? slices[0] : GameArchitecture.Unknown;
    }

    private static GameArchitecture Of(int cpuType) => cpuType switch
    {
        CpuTypeX86 => GameArchitecture.X86,
        CpuTypeX86 | CpuArch64 => GameArchitecture.X64,
        CpuTypeArm | CpuArch64 => GameArchitecture.Arm64,
        _ => GameArchitecture.Unknown,
    };

    private static uint BigEndian(ReadOnlySpan<byte> bytes) =>
        (uint)(bytes[0] << 24 | bytes[1] << 16 | bytes[2] << 8 | bytes[3]);
}
