using LibCpp2IL;

namespace UnityGameTranslator.Manager.Core.GameFiles;

/// <summary>
/// LibCpp2IL, loaded on a game's native binary and its metadata, and let go of at the end of the reading. The library holds ONE game at a time in static state: whatever reads through it holds this, and nothing
/// else reads while it does.
///
/// 🔴 It reads a game's files, which are untrusted: managed code, no P/Invoke, nothing run (audit: <c>analyse/audit-dependances-il2cpp-2026-11-15.md</c>). It never asks a person for an address on a console
/// (<c>AllowManualMetadataAndCodeRegInput</c> is refused when it is set), and what it says of itself goes to the journal, not to a console this program does not have.
/// </summary>
internal sealed class Il2CppLibrary : IDisposable
{
    private Il2CppLibrary(int bitness) { Bitness = bitness; }

    /// <summary>32 or 64, from the binary's PE header: a 32-bit game reads a global slot at an ABSOLUTE address.</summary>
    public int Bitness { get; }

    /// <summary>
    /// Where the library says what it does: it writes to the console by default (a program with a window has none: it attaches to its parent's). A warning or an error goes to the journal, said; what it
    /// announces as it works (« Initializing Metadata… ») is chatter nobody reads.
    /// </summary>
    private sealed class LibraryLog : LibCpp2IL.Logging.LogWriter
    {
        public override void Info(string message) { }
        public override void Verbose(string message) { }
        public override void Warn(string message) => Journal.Note("LibCpp2IL", "warning: " + message);
        public override void Error(string message) => Journal.Note("LibCpp2IL", "error: " + message);
    }

    public static Il2CppLibrary Load(string game, string dataFolder)
    {
        string metadata = Path.Combine(dataFolder, "il2cpp_data", "Metadata", "global-metadata.dat");
        string binary = Path.Combine(game, "GameAssembly.dll");
        LibCpp2IL.Logging.LibLogger.Writer = new LibraryLog();
        // 🔴 the library asks a person for the addresses of a binary it cannot find them in, on the console, when this is set: it never is here
        if (LibCpp2IlMain.Settings.AllowManualMetadataAndCodeRegInput) throw new InvalidOperationException("LibCpp2IL was left allowed to ask for addresses by hand");
        var version = LibCpp2IlMain.GetVersionFromGlobalGameManagers(File.ReadAllBytes(Path.Combine(dataFolder, "globalgamemanagers")));
        if (!LibCpp2IlMain.LoadFromFile(binary, metadata, version)) throw new InvalidDataException("LibCpp2IL could not load " + binary);

        int bitness;
        using (var f = File.OpenRead(binary))
        {
            var h = new byte[0x400];
            f.ReadExactly(h);
            bitness = BitConverter.ToUInt16(h, BitConverter.ToInt32(h, 0x3c) + 4) == 0x14c ? 32 : 64;
        }

        return new Il2CppLibrary(bitness);
    }

    public void Dispose() => LibCpp2IlMain.Reset();
}
