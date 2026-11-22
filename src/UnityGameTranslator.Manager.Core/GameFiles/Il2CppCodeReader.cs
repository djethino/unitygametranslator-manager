using System.Text;
using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.GameFiles;

/// <summary>
/// The `global-metadata.dat` of an IL2CPP game, as far as this reader needs it: its version, and the table of its string literals. The version decides whether the code can be read at all (<see cref="Reads"/>).
///
/// Port of the prototype's `Inventory.ReadIl2CppLiterals` (the header offsets are those of the format: literal table at 8 and 12, literal data at 16).
/// </summary>
public static class Il2CppMetadata
{
    private const uint Magic = 0xFAB11BAF;

    /// <summary>
    /// The versions of the metadata this Manager reads the code of: the ones the prototype's reading was MEASURED on, across thirteen games (27, 29, 31). A game outside them is refused, with the version said —
    /// version 39 (Unity 6000.3 and later) is out of scope for now: the library lets one through and gives no consumer (≈ 7 GB measured). 28 and 30 were never met, so never measured.
    /// </summary>
    public static readonly IReadOnlyList<int> Measured = new[] { 27, 29, 31 };

    /// <summary>The metadata file of a game, or null when it has none.</summary>
    public static string? PathIn(string dataFolder)
    {
        string path = Path.Combine(dataFolder, "il2cpp_data", "Metadata", "global-metadata.dat");
        return File.Exists(path) ? path : null;
    }

    /// <summary>The version written in the header, or null when the file is not plain metadata (a game that encrypts it: said by the caller).</summary>
    public static int? VersionOf(string metadataPath)
    {
        using var f = File.OpenRead(metadataPath);
        var head = new byte[8];
        if (f.Read(head, 0, 8) < 8 || BitConverter.ToUInt32(head, 0) != Magic) return null;
        return BitConverter.ToInt32(head, 4);
    }

    /// <summary>Whether the code of a game with this metadata version is read.</summary>
    public static bool Reads(int version) => Measured.Contains(version);

    /// <summary>The sentence a refusal says, for a version this reader does not read.</summary>
    public static string WhyNotRead(int version) =>
        version > Measured[^1]
            ? $"UGT Manager does not read the code of games built with Unity 6000.3 or later yet (IL2CPP metadata version {version}). Smart needs it."
            : $"UGT Manager does not read the code of games with IL2CPP metadata version {version} (it reads versions {string.Join(", ", Measured)}). Smart needs it.";

    /// <summary>The string literals of the metadata: every one (the candidates for a key), and for each text with a letter its first index (what names the literal).</summary>
    public sealed record Literals(IReadOnlyCollection<string> Every, IReadOnlyList<KeyValuePair<string, int>> WithLetter, bool CallsDecryptor, int OutOfBounds, bool DerivesKeys = false);

    public static Literals ReadLiterals(string metadataPath)
    {
        var b = File.ReadAllBytes(metadataPath);
        int litOff = BitConverter.ToInt32(b, 8), litSize = BitConverter.ToInt32(b, 12), dataOff = BitConverter.ToInt32(b, 16);
        var every = new HashSet<string>(StringComparer.Ordinal);
        var firstIndex = new Dictionary<string, int>(StringComparer.Ordinal);   // text → its first index, in the order the texts first appear
        int outOfBounds = 0;
        for (int i = 0; i < litSize / 8; i++)
        {
            int e = litOff + i * 8, len = BitConverter.ToInt32(b, e), idx = BitConverter.ToInt32(b, e + 4);
            if (len < 0 || dataOff + idx + len > b.Length) { outOfBounds++; continue; }
            string s = Encoding.UTF8.GetString(b, dataOff + idx, len);
            every.Add(s);
            if (s.Any(char.IsLetter)) firstIndex.TryAdd(s, i);
        }

        // ⚠ weaker than the IL reader's: the code's calls are compiled, so the decryptor is known only by its name kept in the metadata — which a stripped build keeps when something may call it.
        // The deciphering's own guards decide.
        bool decrypts = b.AsSpan().IndexOf("CreateDecryptor\0"u8) >= 0;
        bool derives = b.AsSpan().IndexOf("Rfc2898DeriveBytes\0"u8) >= 0 || b.AsSpan().IndexOf("PasswordDeriveBytes\0"u8) >= 0;
        return new Literals(every, firstIndex.ToList(), decrypts, outOfBounds, derives);
    }
}

/// <summary>
/// An IL2CPP game's code, read from its native `GameAssembly` and its metadata (LibCpp2IL names which address is the slot of which literal, Iced decodes the instructions: <see cref="Il2CppCodeWalk"/>). Nothing is loaded or run.
/// What it could not read is said in <c>NotRead</c>, never swallowed.
/// </summary>
public sealed class Il2CppCodeReader : ICodeReader
{
    private readonly string _game, _data;

    public Il2CppCodeReader(string game, string dataFolder) { _game = game; _data = dataFolder; }

    public CodeLiteralsReading Literals()
    {
        string? path = Il2CppMetadata.PathIn(_data);
        if (path is null) return Nothing("the game's IL2CPP metadata (global-metadata.dat) was not found");
        if (Il2CppMetadata.VersionOf(path) is not { } version) return Nothing("metadata not plain (encrypted?)");

        var meta = Il2CppMetadata.ReadLiterals(path);
        var notRead = new List<string>();
        if (meta.OutOfBounds > 0) notRead.Add($"{meta.OutOfBounds} string literals of the metadata lie outside the file");
        var literals = new List<CodeLiteral>();

        // A version that was never measured is not walked (the prototype's own reader refuses version 39 too, and keeps the literals whole, said): the inventory still
        // holds every text, with no consumer to say what each is for.
        if (!Il2CppMetadata.Reads(version))
        {
            Journal.Note("Il2CppCodeReader", $"the code of {Path.GetFileName(_game)} was not read: {Il2CppMetadata.WhyNotRead(version)}");
            notRead.Add("il2cpp code not read, literals kept whole: " + Il2CppMetadata.WhyNotRead(version));
            foreach (var (s, i) in meta.WithLetter) literals.Add(new CodeLiteral("global-metadata", "", i, s));
            return new CodeLiteralsReading(literals, meta.Every, meta.CallsDecryptor, notRead, meta.DerivesKeys);
        }

        var walk = new Il2CppCodeWalk(followWrites: false);
        List<(string Text, string Assembly, string Consumer)> uses;
        int unreadMethods;
        try
        {
            uses = walk.Uses(_game, _data, out int methods, out unreadMethods);
            if (unreadMethods > 0) notRead.Add($"il2cpp methods whose code could not be mapped ({unreadMethods} of {methods})");
        }
        // FormatException: a metadata version LibCpp2IL does not read; the others: a file it cannot open or a layout it does not know. The code is then not read and the literals stay whole in
        // `code:global-metadata`, said — the inventory still holds the texts, with no consumer to say what each is for.
        catch (Exception ex) when (ex is InvalidDataException or IOException or ArgumentException or InvalidOperationException or FormatException)
        {
            Journal.Note("Il2CppCodeReader", $"the code of {Path.GetFileName(_game)} was not read: {ex.Message}");
            notRead.Add("il2cpp code not read, literals kept whole: " + ex.Message);
            foreach (var (s, i) in meta.WithLetter) literals.Add(new CodeLiteral("global-metadata", "", i, s));
            return new CodeLiteralsReading(literals, meta.Every, meta.CallsDecryptor, notRead, meta.DerivesKeys);
        }

        var firstIndex = meta.WithLetter.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        var read = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (text, assembly, consumer) in uses.Distinct())
        {
            if (!firstIndex.TryGetValue(text, out int i)) continue;   // no letter
            read.Add(text);
            literals.Add(new CodeLiteral(assembly, consumer, i, text));
        }

        foreach (var (s, i) in meta.WithLetter)
            if (!read.Contains(s)) literals.Add(new CodeLiteral("global-metadata", "unused", i, s));
        return new CodeLiteralsReading(literals, meta.Every, meta.CallsDecryptor, notRead, meta.DerivesKeys);
    }

    public CodeFactsReading Facts()
    {
        string? path = Il2CppMetadata.PathIn(_data);
        if (path is null) return new CodeFactsReading(new CodeFacts(), 0, new[] { "the game's IL2CPP metadata (global-metadata.dat) was not found" });
        if (Il2CppMetadata.VersionOf(path) is not { } version) return new CodeFactsReading(new CodeFacts(), 0, new[] { "metadata not plain (encrypted?)" });
        if (!Il2CppMetadata.Reads(version)) return new CodeFactsReading(new CodeFacts(), 0, new[] { Il2CppMetadata.WhyNotRead(version) });

        var walk = new Il2CppCodeWalk(followWrites: true);
        var notRead = new List<string>();
        try
        {
            walk.Uses(_game, _data, out int methods, out int unread);
            if (unread > 0) notRead.Add($"il2cpp methods whose code could not be mapped ({unread} of {methods})");
            return new CodeFactsReading(walk.Facts, 1, notRead);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or ArgumentException or InvalidOperationException or FormatException)
        {
            Journal.Note("Il2CppCodeReader", $"the code of {Path.GetFileName(_game)} was not read for its facts: {ex.Message}");
            notRead.Add("il2cpp code not read: " + ex.Message);
            return new CodeFactsReading(new CodeFacts(), 0, notRead);
        }
    }

    private static CodeLiteralsReading Nothing(string why) =>
        new(Array.Empty<CodeLiteral>(), Array.Empty<string>(), false, new[] { why });
}
