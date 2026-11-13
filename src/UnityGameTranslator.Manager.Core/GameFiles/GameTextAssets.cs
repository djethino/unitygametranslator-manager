using System.Text;
using UnityGameTranslator.Common.UnityFiles;

namespace UnityGameTranslator.Manager.Core.GameFiles;

/// <summary>What one TextAsset turned out to be, decided from its bytes alone.</summary>
public enum TextAssetKind
{
    /// <summary>Text as stored, with a letter in it: what the smart reads.</summary>
    Text,

    /// <summary>Text that is base64 whole: kept as written, and a candidate for decoding later.</summary>
    Base64,

    /// <summary>Not text as stored (a zero byte, no UTF-16 mark): binary, or encrypted — said, never guessed at.</summary>
    Binary,

    /// <summary>No byte at all.</summary>
    Empty,

    /// <summary>Decodes, but holds no letter or holds a replacement character: not a text a player reads.</summary>
    NoText,
}

/// <summary>One TextAsset of a game, with what became of it.</summary>
/// <param name="Text">The decoded text for <see cref="TextAssetKind.Text"/>, <see cref="TextAssetKind.Base64"/> and <see cref="TextAssetKind.NoText"/>; null otherwise.</param>
/// <param name="Length">The length of its bytes.</param>
public sealed record TextAssetRead(string File, string? Inner, long PathId, string Name, TextAssetKind Kind,
                                   string? Text, int Length)
{
    public string Where => Inner is null ? File : File + "/" + Inner;
}

/// <summary>
/// What a reading found, said so that an empty list cannot mean three things.
/// </summary>
public enum ReadVerdict
{
    /// <summary>Nothing to read here: the files read hold no object of the class.</summary>
    NothingToRead,

    /// <summary>Read, and nothing was refused.</summary>
    Read,

    /// <summary>Read, and some files or objects were refused — they are named.</summary>
    ReadInPart,

    /// <summary>Could not read: something was refused and not one object was read.</summary>
    NotRead,
}

/// <summary>The TextAssets of a game, and everything a reader of them must be told.</summary>
public sealed class TextAssetReading
{
    internal TextAssetReading(IReadOnlyList<TextAssetRead> objects, WalkResult walk)
    {
        Objects = objects;
        Walk = walk;
    }

    /// <summary>Every TextAsset read, whatever it became (see <see cref="TextAssetRead.Kind"/>), in the order the walk met them.</summary>
    public IReadOnlyList<TextAssetRead> Objects { get; }

    /// <summary>The walk's own account: files seen, Unity files read, and each refusal with its reason.</summary>
    public WalkResult Walk { get; }

    public IReadOnlyList<WalkRefusal> NotRead => Walk.NotRead;

    public ReadVerdict Verdict =>
        Objects.Count > 0 ? (NotRead.Count == 0 ? ReadVerdict.Read : ReadVerdict.ReadInPart)
        : NotRead.Count > 0 ? ReadVerdict.NotRead
        : ReadVerdict.NothingToRead;

    public int Count(TextAssetKind kind) => Objects.Count(o => o.Kind == kind);

    /// <summary>"Not text as stored", as the inventory counts them: binary and base64.</summary>
    public int NotTextAsStored => Count(TextAssetKind.Binary) + Count(TextAssetKind.Base64);

    /// <summary>One line the screen and the log can both say.</summary>
    public string Describe() => Verdict switch
    {
        ReadVerdict.NothingToRead => $"No TextAsset in the {Walk.SerializedFilesRead} Unity file(s) read.",
        ReadVerdict.Read => $"{Objects.Count} TextAsset(s) read: {Count(TextAssetKind.Text)} text, {NotTextAsStored} not text as stored.",
        ReadVerdict.ReadInPart => $"{Objects.Count} TextAsset(s) read, {NotRead.Count} refusal(s): see the list.",
        _ => $"Could not read: {NotRead.Count} refusal(s), no TextAsset read.",
    };
}

/// <summary>
/// The TextAssets of a game's data files — what the inventory of the prototype calls its « blobs » —
/// read with `common`'s own readers, never with a third-party library.
///
/// ⚠ Layout. A TextAsset is <c>m_Name</c> then <c>m_Script</c>, each a length, its bytes, a pad to
/// four, in every Unity version of the type tree dump (3.4 to 6000.6; before 2017.1 a <c>m_PathName</c>
/// follows). The bytes are read here, along that layout, because `TypeTreeWalker` gives a string
/// field back as UTF-8 text and loses what the decision needs (a zero byte, a UTF-16 mark). The
/// layout is CHECKED on every object, never assumed: a type tree the file kept must start with the
/// same two strings, and the object must end where the layout ends. What fails is refused by name.
/// Debt: the byte order is read from the file's header, and the generated layout table is not used
/// — both belong in `common` (analyse/smart-suivi-manager.md, « ce qui manque dans common »).
/// </summary>
public static class GameTextAssets
{
    /// <summary>Unity's class id of TextAsset.</summary>
    public const int ClassId = 49;

    // 2017.1.0b2: the first version of the dump whose TextAsset has no m_PathName after m_Script.
    private static readonly ulong PathNameGone = UnityVersions.Key("2017.1.0b2");

    public static TextAssetReading Read(string dataFolder, string? engineVersion = null, Action<int, int>? progress = null)
    {
        var found = new List<TextAssetRead>();
        var walk = DataFolderWalk.Run(dataFolder, ClassId, engineVersion, o => found.Add(ReadObject(o)), progress);
        return new TextAssetReading(found, walk);
    }

    private static TextAssetRead ReadObject(WalkedObject o)
    {
        CheckTree(o);

        var reader = new UnityFileReader(o.Stream, BigEndianOf(o.Stream));
        long end = o.Info.Start + o.Info.Size;
        reader.Position = o.Info.Start;

        var name = reader.Bytes(reader.Count());
        reader.Align(4);
        var script = reader.Bytes(reader.Count());
        reader.Align(4);

        if (reader.Position > end)
            throw new UnityFileFormatException($"TextAsset {o.Info.PathId} reads past its {o.Info.Size} byte(s): not the layout it was written with");

        // From 2017.1 the object ends with m_Script. A longer one is another layout: said, not taken.
        if (reader.Position != end && (o.VersionKey == 0 || o.VersionKey >= PathNameGone))
            throw new UnityFileFormatException($"TextAsset {o.Info.PathId} has {end - reader.Position} byte(s) after m_Script: not the layout this reader knows");

        var kind = Decide(script, out var text);
        return new TextAssetRead(o.File, o.Inner, o.Info.PathId, Encoding.UTF8.GetString(name), kind, text, script.Length);
    }

    /// <summary>A tree the file kept must begin with the two strings the reader walks over.</summary>
    private static void CheckTree(WalkedObject o)
    {
        var tree = o.Serialized.KeptTreeOf(o.Info);
        if (tree is null) return;

        // Depth 0 is the object itself; its first two children, at depth 1, are the fields.
        var top = tree.Where(n => n.Depth == 1).Take(2).ToList();
        if (top.Count < 2 || top[0].Name != "m_Name" || top[1].Name != "m_Script" || top[0].Type != "string" || top[1].Type != "string")
            throw new UnityFileFormatException($"TextAsset {o.Info.PathId}: its type tree does not begin with m_Name and m_Script as strings");
    }

    // The byte order of an object's data is the file's: byte 16 of the header, in every format.
    private static bool BigEndianOf(Stream stream)
    {
        long at = stream.Position;
        stream.Position = 16;
        int flag = stream.ReadByte();
        stream.Position = at;
        if (flag is not (0 or 1)) throw new UnityFileFormatException($"a serialized file whose byte order is {flag}");
        return flag == 1;
    }

    /// <summary>
    /// What a TextAsset's bytes are. The rules of the prototype's inventory (Decode, IsBase64, IsText),
    /// kept the same on purpose: the comparison with it is the proof.
    /// </summary>
    public static TextAssetKind Decide(byte[] bytes, out string? text)
    {
        text = null;
        if (bytes.Length == 0) return TextAssetKind.Empty;

        bool utf16Mark = bytes.Length > 1 && (bytes[0] == 0xFF && bytes[1] == 0xFE || bytes[0] == 0xFE && bytes[1] == 0xFF);
        if (Array.IndexOf(bytes, (byte)0) >= 0 && !utf16Mark) return TextAssetKind.Binary;

        using (var r = new StreamReader(new MemoryStream(bytes), new UTF8Encoding(false, false), detectEncodingFromByteOrderMarks: true))
            text = r.ReadToEnd();

        if (IsBase64(text)) return TextAssetKind.Base64;
        return IsText(text) ? TextAssetKind.Text : TextAssetKind.NoText;
    }

    /// <summary>Text, not binary: no zero, no replacement character, holds a letter.</summary>
    private static bool IsText(string s)
    {
        bool letter = false;
        foreach (char c in s)
        {
            if (c == '\0' || c == '\uFFFD') return false;
            if (!letter && char.IsLetter(c)) letter = true;
        }
        return letter;
    }

    /// <summary>A text that is base64 whole: its alphabet only (line breaks allowed), a length the encoding allows.</summary>
    private static bool IsBase64(string text)
    {
        string t = text.Trim();
        if (t.Length < 24) return false;
        int n = 0;
        foreach (char c in t)
        {
            if (c is '\r' or '\n') continue;
            if (!(c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '+' or '/' or '=')) return false;
            n++;
        }
        return n % 4 == 0;
    }
}
