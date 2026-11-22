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
/// <param name="Instance">Which serialized file of the walk it was in (<see cref="WalkedObject.Instance"/>).</param>
/// <param name="Bytes">What the deciphering peels (<see cref="TextDeciphering"/>): the bytes of every TextAsset that is not text as stored — base64, binary, or decoding to no text. A binary one can be a container of strings whatever its length, so all are held (2026-11-22: a game's whole dialogue was a binary TextAsset of a length no cipher writes). Null for a text.</param>
public sealed record TextAssetRead(string File, string? Inner, long PathId, string Name, TextAssetKind Kind,
                                   string? Text, int Length, byte[]? Bytes = null, int Instance = 0)
{
    public string Where => Inner is null ? File : File + "/" + Inner;

    /// <summary>The id the inventory gives its text: the data file (the bundle, for one inside a bundle) and the asset's name.</summary>
    public string SourceId => "textasset:" + File + "/" + Name;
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
/// ⚠ Layout. A TextAsset is <c>m_Name</c> then <c>m_Script</c>, strings, in every Unity version of the
/// type tree dump (3.4 to 6000.6; before 2017.1 a <c>m_PathName</c> follows). A release build keeps no
/// type tree, so the layout is built here and read with `common`'s walker, the two strings asked as
/// BYTES (a zero byte, a UTF-16 mark or binary content must not become text). The object must end
/// where the layout ends — checked on every object, refused by name when it does not. Debt: the
/// layout belongs to `common`'s generated layouts, beside Font's.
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

    // The layout of a TextAsset, built here: two strings. Unity strips a release build's type trees;
    // the class has been these two fields first in every version of the type tree dump (3.4 to 6000.6).
    private static readonly TypeNode[] Layout =
    {
        new TypeNode(0, "TextAsset", "Base", -1, 0, 0x8000),
        new TypeNode(1, "string", "m_Name", -1, 0, 0x8001),
        new TypeNode(2, "Array", "Array", -1, 1, 0x4001),
        new TypeNode(3, "SInt32", "size", 4, 0, 0x1),
        new TypeNode(3, "char", "data", 1, 0, 0x1),
        new TypeNode(1, "string", "m_Script", -1, 0, 0x8001),
        new TypeNode(2, "Array", "Array", -1, 1, 0x4001),
        new TypeNode(3, "SInt32", "size", 4, 0, 0x1),
        new TypeNode(3, "char", "data", 1, 0, 0x1),
    };

    private static readonly string[] Wanted = { "m_Name", "m_Script" };

    private static TextAssetRead ReadObject(WalkedObject o)
    {
        // The tree the file kept, when it kept one, is the file's own truth; otherwise the layout above.
        var kept = o.Serialized.KeptTreeOf(o.Info);
        var fields = o.Serialized.Fields(o.Info, kept ?? Layout, Wanted, null, Wanted, out long end);

        if (fields.GetValueOrDefault("m_Name") is not byte[] name || fields.GetValueOrDefault("m_Script") is not byte[] script)
            throw new UnityFileFormatException($"TextAsset {o.Info.PathId}: its type tree has no m_Name and m_Script as strings");

        // From 2017.1 the object ends with m_Script. A longer one is another layout: said, not taken.
        // (Only our own layout is held to it: a tree the file kept says what is after.)
        long objectEnd = o.Info.Start + o.Info.Size;
        if (kept is null && end != objectEnd && (o.VersionKey == 0 || o.VersionKey >= PathNameGone))
            throw new UnityFileFormatException($"TextAsset {o.Info.PathId} has {objectEnd - end} byte(s) after m_Script: not the layout this reader knows");

        var kind = Decide(script, out var text);
        byte[]? held = kind is TextAssetKind.Base64 or TextAssetKind.Binary or TextAssetKind.NoText ? script : null;
        return new TextAssetRead(o.File, o.Inner, o.Info.PathId, Encoding.UTF8.GetString(name), kind, text, script.Length, held, o.Instance);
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

    /// <summary>The bytes as text a player could read, or null: decoded like a TextAsset, and kept only when it passes <see cref="IsText"/>.</summary>
    internal static string? DecodeAsText(byte[] bytes)
    {
        Decide(bytes, out var text);
        return text is not null && IsText(text) ? text : null;
    }

    /// <summary>Text, not binary: no zero, no replacement character, holds a letter.</summary>
    internal static bool IsText(string s)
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
