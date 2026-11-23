using System.Security.Cryptography;
using System.Text;

namespace UnityGameTranslator.Manager.Core.GameFiles;

/// <summary>A TextAsset that was not text as stored, handed to the deciphering.</summary>
/// <param name="Id">The inventory id (<see cref="TextAssetRead.SourceId"/>).</param>
/// <param name="Bytes">Its bytes (null only from a caller that did not hold them: counted unread).</param>
public sealed record UnreadAsset(string Id, byte[]? Bytes, bool Base64);

/// <summary>A text the deciphering opened, or a base64 text that stayed as written.</summary>
public sealed record DecipheredText(string Id, string Text);

/// <summary>The strings a binary container held (<see cref="BlobStrings"/>), with the way to them: "AES ECB → gzip → UTF-16, length in bytes (32-bit)".</summary>
public sealed record DecipheredStrings(string Id, string How, IReadOnlyList<BlobString> Strings, IReadOnlyList<BlobColumn> Columns);

/// <summary>What the deciphering did, in numbers that name what stayed unread.</summary>
public sealed class DecipherResult
{
    internal DecipherResult(IReadOnlyList<DecipheredText> texts, IReadOnlyList<DecipheredStrings> strings, IReadOnlyList<string> unread,
                            IReadOnlyDictionary<string, int> unreadLengths, int total, int encoded, int deciphered, string? how,
                            int base64Stayed, bool callsDecryptor)
    {
        Texts = texts;
        Strings = strings;
        Unread = unread;
        UnreadLengths = unreadLengths;
        Total = total;
        Encoded = encoded;
        Deciphered = deciphered;
        How = how;
        Base64Stayed = base64Stayed;
        CallsDecryptor = callsDecryptor;
    }

    /// <summary>The texts made readable, and the base64 ones nothing could open (kept as written).</summary>
    public IReadOnlyList<DecipheredText> Texts { get; }

    /// <summary>The binary containers read string by string, whatever layers were opened first.</summary>
    public IReadOnlyList<DecipheredStrings> Strings { get; }

    /// <summary>The ids that stay unread: a key computed at launch, another cipher, a shape no reader knows — said, never lost in silence.</summary>
    public IReadOnlyList<string> Unread { get; }

    /// <summary>The length in bytes of each unread one, so that what is said says how much was left.</summary>
    public IReadOnlyDictionary<string, int> UnreadLengths { get; }

    /// <summary>TextAssets handed over.</summary>
    public int Total { get; }

    /// <summary>Base64 that was only an encoding: its bytes were text.</summary>
    public int Encoded { get; }

    /// <summary>Opened with a key found in the game's code.</summary>
    public int Deciphered { get; }

    /// <summary>"AES ECB, key of 256 bits from the code" and the like; null when nothing was opened that way.</summary>
    public string? How { get; }

    public int Base64Stayed { get; }

    public bool CallsDecryptor { get; }

    public string Describe() =>
        $"{Total} TextAsset(s) not text as stored: {Encoded} base64 only, {Deciphered} deciphered" + (How is null ? "" : $" ({How})")
        + $", {Strings.Count} read as containers of strings ({Strings.Sum(s => s.Strings.Count)} strings)"
        + $", {Base64Stayed} base64 read by nothing (kept as written), {Unread.Count} unread"
        + (CallsDecryptor ? "" : "; the code calls no decryptor");
}

/// <summary>
/// Reads the TextAssets that are not text as stored, when the game's own files allow it. A game may store its sheets of text
/// encoded, compressed, ciphered with a key its code holds, or written by its own serializer as a binary container — and any of
/// these on top of another (a container gzipped then ciphered then written in base64). So each one is PEELED, layer by layer,
/// until something reads:
/// ① text as it is: UTF-8, or UTF-16 (with its mark, or little endian without one);
/// ② base64 that is only an encoding: its bytes are peeled again;
/// ③ gzip or zlib: what it opens to is peeled again;
/// ④ a binary container of strings, each preceded by its length (<see cref="BlobStrings"/>);
/// ⑤ a block cipher (AES), tried only when the code calls a decryptor: the keys are the code's literals — their bytes as written
///    (UTF-8, UTF-16), as base64, as hexadecimal — of 16, 24 or 32 bytes; ECB, and CBC whose IV is zero, a literal of 16 bytes, or
///    the message's first block. A key is searched on the LONGEST message: first its last block must close on a valid padding (a
///    test no IV touches, and that a wrong key fails about 255 times in 256), then the whole message, opened, must PEEL to
///    something — text, or a container of strings — and, when there are several messages, the key must open another one too.
/// Each layer is used once on a path, so the peeling always ends.
/// What stays unread is counted, named, and its size said: a key computed at launch (derived, assembled, hidden), another cipher,
/// a container of a shape no reader knows cannot be read without running the game.
///
/// 🔴 This reads the data of a game the person owns, on their machine, with a key the game's own code holds. Nothing it
/// finds — a key, a text — is written anywhere but into the result handed to the caller: never a journal, never a file.
///
/// Port of the prototype's `Inventory.Decipher`, widened on 2026-11-22: the prototype read a ciphered TEXT only, and took any
/// binary that was not a whole number of cipher blocks for unreadable — a game's whole dialogue in a binary container among them.
/// </summary>
public static partial class TextDeciphering
{
    /// <summary>What a blob peeled to: a text, or the strings of a container, and the layers opened on the way.</summary>
    private sealed record Peeled(string? Text, BlobStringsFound? Strings, IReadOnlyList<BlobColumn>? Columns, string Path);

    /// <param name="literals">Every literal of the game's code (<see cref="CodeLiteralsReading.Every"/>): the candidates for a key.</param>
    /// <param name="callsDecryptor">The code calls a symmetric decryptor (<see cref="CodeLiteralsReading.CallsDecryptor"/>): without it no literal is tried as a key as written.</param>
    /// <param name="secrets">The literals the code hands to something with a cryptographic name (<see cref="CodeLiteralsReading.Secrets"/>): passwords and salts to derive a key from, keys of a stream cipher.</param>
    public static DecipherResult Run(IReadOnlyList<UnreadAsset> unread, IReadOnlyCollection<string> literals, bool callsDecryptor,
                                     IReadOnlyCollection<string>? secrets = null, IReadOnlyCollection<int>? derivationCounts = null)
    {
        // the API's own default count of iterations, then every count the code that derives writes (DerivationCounts)
        // A count above a million is no count: a game derives its key when it starts, and a million rounds already cost it a second —
        // a larger number in that method is a mask or a size (decided 2026-11-22), and deriving with it would hold the reading for minutes.
        var counts = new[] { 1000 }.Concat((derivationCounts ?? Array.Empty<int>()).Where(c => c <= 1_000_000)).Distinct().ToList();
        secrets ??= Array.Empty<string>();
        bool decrypts = callsDecryptor;
        var texts = new List<DecipheredText>();
        var strings = new List<DecipheredStrings>();
        int encoded = 0, deciphered = 0;
        var left = new List<UnreadAsset>();
        var cipher = new List<(string Id, byte[] Data, byte[] Stored, bool Base64)>();

        foreach (var u in unread)
        {
            // too short to tell anything from chance (a text needs Evidence bytes, a container six strings): unread at once
            if (u.Bytes is null || u.Bytes.Length < Evidence) { left.Add(u); continue; }
            // a base64 asset reads as its own (base64) text first: that is not a reading, the peeling must go under it
            var peeled = u.Base64 ? PeelUnderBase64(u.Bytes) : Peel(u.Bytes, base64Done: false, inflateDone: false);
            // XOR with one byte keeps a UTF-16 text valid UTF-16 (other letters): such a blob can read "as is" as garbage. Its most
            // frequent byte, when it is not zero, is tried as the key first, and the reading that holds the more wins
            if (!u.Base64 && peeled?.Text is null && MostFrequentByte(u.Bytes) is var top && top != 0
                && Evident(Peel(XorRepeating(u.Bytes, new[] { top }), base64Done: false, inflateDone: false)) is { } unxored
                && Weight(unxored) > Weight(peeled))
            {
                Take(u.Id, unxored with { Path = Join("XOR with one byte", unxored.Path) }, texts, strings);
                deciphered++;
                continue;
            }
            if (peeled is not null)
            {
                Take(u.Id, peeled, texts, strings);
                if (u.Base64 && peeled.Text is not null && peeled.Path == "base64") encoded++;
                continue;
            }
            // a cipher: the stored bytes, or what the base64 they are written in stands for
            byte[] data = u.Base64 && Base64Text(u.Bytes) is { } decoded ? decoded : u.Bytes;
            cipher.Add((u.Id, data, u.Bytes, u.Base64));
        }

        string? how = null;
        var blockable = cipher.Where(c => c.Data.Length % 8 == 0 && c.Data.Length >= 16).OrderByDescending(c => c.Data.Length).ToList();
        if (blockable.Count > 0 && (decrypts || secrets.Count > 0))
        {
            // one cipher object per kind for the whole search: a game's code holds tens of thousands of literals, and making one
            // per candidate key was most of the time spent (70 s on a game that holds no ciphered text at all)
            var probes = new Dictionary<(string, int), SymmetricAlgorithm>();   // one per cipher AND key length: a reused object refuses a key of another size
            try
            {
                foreach (var key in BlockKeys(literals, secrets, decrypts, counts))
                {
                    int block = BlockOf(key.Cipher);
                    var mine = blockable.Where(c => c.Data.Length % block == 0 && c.Data.Length >= 2 * block).ToList();
                    if (mine.Count == 0) continue;
                    if (!probes.TryGetValue((key.Cipher, key.Key.Length), out var probe)) probes[(key.Cipher, key.Key.Length)] = probe = Make(key.Cipher);
                    var found = TryBlock(probe, key, mine[0].Data);
                    if (found is null) continue;
                    var (mode, iv) = found.Value;
                    if (mine.Count > 1 && !mine.Skip(1).Any(c => OpenBlock(key, mode, iv, c.Data) is not null)) continue;
                    foreach (var c in mine)
                    {
                        if (OpenBlock(key, mode, iv, c.Data) is not { } peeled) continue;
                        Take(c.Id, peeled with { Path = Join((c.Base64 ? "base64 → " : "") + key.Cipher + " " + mode, peeled.Path) }, texts, strings);
                        deciphered++;
                        cipher.RemoveAll(x => x.Id == c.Id);
                    }
                    how = $"{key.Cipher} {mode}, key of {key.Key.Length * 8} bits {key.Origin}";
                    break;
                }
            }
            finally { foreach (var probe in probes.Values) probe.Dispose(); }
        }

        // what no block cipher opened: the stream ciphers, with the code's secrets only
        foreach (var c in cipher.ToList())
        {
            if (TryStream(c.Data, secrets) is not { } opened) continue;
            Take(c.Id, opened.Peeled with { Path = Join((c.Base64 ? "base64 → " : "") + opened.Layer, opened.Peeled.Path) }, texts, strings);
            deciphered++;
            how ??= opened.Layer;
            cipher.Remove(c);
        }
        foreach (var c in cipher) left.Add(new UnreadAsset(c.Id, c.Stored, c.Base64));

        // a base64 text nothing read: the text it was
        int stayed = 0;
        var unreadIds = new List<string>();
        var lengths = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var u in left)
        {
            if (u.Base64)
            {
                if (u.Bytes is not null && GameTextAssets.DecodeAsText(u.Bytes) is { Length: > 0 } text) texts.Add(new DecipheredText(u.Id, text));
                stayed++;
            }
            else
            {
                unreadIds.Add(u.Id);
                lengths[u.Id] = u.Bytes?.Length ?? 0;
            }
        }
        return new DecipherResult(texts, strings, unreadIds, lengths, unread.Count, encoded, deciphered, how, stayed, decrypts);
    }

    /// <summary>
    /// The fewest bytes a text found through a GUESS (a key tried, a byte XORed, UTF-16 with no mark) must hold to be taken for one:
    /// random bytes come out as clean printable text with a letter about once in 2.7 per byte, so 14 bytes do by chance about once in a
    /// million — the bound below which a « text » is only chance (2026-11-22: 21 468 one-byte arrays of a game's scripts XORed into
    /// « a »). A container answers to its own test (BlobStrings).
    /// </summary>
    private const int Evidence = 14;

    private static Peeled? Evident(Peeled? p) => p is { Text: { } text } && System.Text.Encoding.UTF8.GetByteCount(text) < Evidence ? null : p;

    private static byte MostFrequentByte(byte[] b)
    {
        var counts = new int[256];
        foreach (byte x in b) counts[x]++;
        int best = 0;
        for (int v = 1; v < 256; v++) if (counts[v] > counts[best]) best = v;
        return (byte)best;
    }

    /// <summary>How much a reading holds: a text above any container, a container by the bytes of its strings.</summary>
    private static long Weight(Peeled? p) => p is null ? -1 : p.Text is not null ? long.MaxValue : p.Strings!.Strings.Sum(s => (long)s.Text.Length);

    private static void Take(string id, Peeled peeled, List<DecipheredText> texts, List<DecipheredStrings> strings)
    {
        if (peeled.Text is not null) texts.Add(new DecipheredText(id, peeled.Text));
        else strings.Add(new DecipheredStrings(id, Join(peeled.Path, peeled.Strings!.How), peeled.Strings.Strings, peeled.Columns!));
    }

    private static string Join(string a, string b) => a.Length == 0 ? b : b.Length == 0 ? a : a + " → " + b;

    /// <summary>A base64 asset peeled from what its base64 stands for (never read as its own letters); null when that reads as nothing.</summary>
    private static Peeled? PeelUnderBase64(byte[] stored) =>
        Base64Text(stored) is { } decoded && Peel(decoded, base64Done: true, inflateDone: false) is { } under
            ? under with { Path = Join("base64", under.Path) }
            : null;

    /// <summary>
    /// The blob as text, or as a container of strings, opening base64 and gzip / zlib on the way (each once); null when nothing reads.
    /// A text found as stored has an empty path; the path names every layer opened, in order.
    /// </summary>
    private static Peeled? Peel(byte[] data, bool base64Done, bool inflateDone)
    {
        if (CleanText(data) is string utf8)
        {
            // base64 text is letters too: what it stands for is looked at first, the letters themselves are not the reading
            if (!base64Done && Base64Text(data) is { } under64 && Peel(under64, base64Done: true, inflateDone) is { } underBase64Text)
                return underBase64Text with { Path = Join("base64", underBase64Text.Path) };
            return new Peeled(utf8, null, null, "");
        }
        if (Utf16Text(data) is string utf16 && (HasUtf16Mark(data) || utf16.Length >= Evidence * 3)) return new Peeled(utf16, null, null, "UTF-16");

        if (!inflateDone && Inflate(data) is { } inflated
            && Peel(inflated.Bytes, base64Done, inflateDone: true) is { } underInflate)
            return underInflate with { Path = Join(inflated.How, underInflate.Path) };

        // a file of a known structure (a gettext catalogue, an SQLite database) is read by that structure, already in columns
        if (StructuredFiles.Read(data) is { } structured)
            return new Peeled(null, new BlobStringsFound(structured.How, structured.Columns.SelectMany(c => c.Strings).ToList()), structured.Columns, "");

        return BlobStrings.Find(data) is { } found
            ? new Peeled(null, found, BlobStrings.Columns(data, found.Strings, Extraction.Questions.RoutingQuestion.Shown), "")
            : null;
    }

    private static bool HasUtf16Mark(byte[] b) => b.Length >= 2 && (b[0] == 0xFF && b[1] == 0xFE || b[0] == 0xFE && b[1] == 0xFF);

    /// <summary>UTF-16 text: with its byte order mark, or little endian without one (an even length, decoding strictly, clean, a letter).</summary>
    private static string? Utf16Text(byte[] b)
    {
        if (b.Length < 2 || b.Length % 2 != 0) return null;
        bool le = b[0] == 0xFF && b[1] == 0xFE, be = b[0] == 0xFE && b[1] == 0xFF;
        int from = le || be ? 2 : 0;
        // a surrogate must come in a pair: checked here, before decoding, never caught after
        for (int k = from; k + 1 < b.Length; k += 2)
        {
            char u = (char)(be ? b[k] << 8 | b[k + 1] : b[k] | b[k + 1] << 8);
            if (char.IsLowSurrogate(u)) return null;
            if (!char.IsHighSurrogate(u)) continue;
            if (k + 3 >= b.Length) return null;
            char low = (char)(be ? b[k + 2] << 8 | b[k + 3] : b[k + 2] | b[k + 3] << 8);
            if (!char.IsLowSurrogate(low)) return null;
            k += 2;
        }
        string t = new UnicodeEncoding(be, false, false).GetString(b, from, b.Length - from);
        foreach (char c in t)
        {
            if (char.IsControl(c) && c is not ('\n' or '\r' or '\t')) return null;
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c)
                is System.Globalization.UnicodeCategory.OtherNotAssigned or System.Globalization.UnicodeCategory.PrivateUse) return null;
        }
        return GameTextAssets.IsText(t) ? t : null;
    }

    /// <summary>The bytes are base64 text whole (its alphabet, line breaks allowed, a length the encoding allows): what they stand for.</summary>
    private static byte[]? Base64Text(byte[] b)
    {
        if (b.Length < 24) return null;
        var sb = new StringBuilder(b.Length);
        foreach (byte x in b)
        {
            if (x is (byte)'\r' or (byte)'\n') continue;
            if (!(x is >= (byte)'A' and <= (byte)'Z' or >= (byte)'a' and <= (byte)'z' or >= (byte)'0' and <= (byte)'9' or (byte)'+' or (byte)'/' or (byte)'=')) return null;
            sb.Append((char)x);
        }
        return sb.Length % 4 == 0 ? FromBase64(sb.ToString()) : null;
    }

    /// <summary>
    /// What a compressed blob opens to: gzip (1F 8B), zlib (a header whose check holds), an LZ4 frame (its magic), a Zstandard frame (its magic), an LZMA "alone"
    /// stream (properties, dictionary and size that hold), Brotli (no signature at all: tried last, accepted only when it opens whole);
    /// null when it is none or does not open.
    /// </summary>
    private static (byte[] Bytes, string How)? Inflate(byte[] b)
    {
        if (Lz4Frame(b) is { } lz4) return (lz4, "LZ4 frame");
        if (b.Length > 4 && b[0] == 0x28 && b[1] == 0xB5 && b[2] == 0x2F && b[3] == 0xFD)
            return Unzstd(b).Bytes is { Length: > 0 } zs ? (zs, "Zstandard") : null;
        if (LzmaAlone(b) is { } lzma) return (lzma, "LZMA");
        if (b.Length > 2 && b[0] == 0x1F && b[1] == 0x8B)
            return Gunzip(b).Bytes is { } g ? (g, "gzip") : null;
        if (b.Length > 2 && (b[0] & 0x0F) == 8 && (b[0] << 8 | b[1]) % 31 == 0)
        {
            return Unzlib(b).Bytes is { } z ? (z, "zlib") : null;
        }
        return Unbrotli(b).Bytes is { Length: > 0 } br ? (br, "Brotli") : null;
    }

    /// <summary>An LZ4 frame (magic 04 22 4D 18): its blocks decoded one by one; null when it is none or a block does not decode.</summary>
    private static byte[]? Lz4Frame(byte[] b)
    {
        if (b.Length < 7 || b[0] != 0x04 || b[1] != 0x22 || b[2] != 0x4D || b[3] != 0x18) return null;
        byte flags = b[4], bd = b[5];
        if ((flags >> 6) != 1) return null;
        int maxBlock = ((bd >> 4) & 7) switch { 4 => 64 << 10, 5 => 256 << 10, 6 => 1 << 20, 7 => 4 << 20, _ => 0 };
        if (maxBlock == 0) return null;
        bool blockChecksum = (flags & 0x10) != 0, contentSize = (flags & 0x08) != 0, dictionary = (flags & 0x01) != 0;
        int at = 6 + (contentSize ? 8 : 0) + (dictionary ? 4 : 0) + 1;
        using var output = new MemoryStream();
        while (at + 4 <= b.Length)
        {
            uint word = BitConverter.ToUInt32(b, at);
            at += 4;
            if (word == 0) return output.ToArray();
            int size = (int)(word & 0x7FFFFFFF);
            if (size > maxBlock || at + size > b.Length) return null;
            var block = b.AsSpan(at, size).ToArray();
            at += size + (blockChecksum ? 4 : 0);
            if ((word & 0x80000000) != 0) { output.Write(block); continue; }
            if (Lz4Try(block, maxBlock).Bytes is not { } decoded) return null;
            output.Write(decoded);
        }
        return null;
    }

    /// <summary>One LZ4 block of a frame; <see cref="Gunzipped.Corrupt"/> when it does not decode.</summary>
    private static Gunzipped Lz4Try(byte[] block, int maxBlock)
    {
        try
        {
            var buffer = UnityGameTranslator.Common.UnityFiles.Lz4Block.DecodeUpTo(block, maxBlock, out int written);
            return new Gunzipped(buffer.AsSpan(0, written).ToArray());
        }
        catch (UnityGameTranslator.Common.UnityFiles.UnityFileFormatException) { return Gunzipped.Corrupt; }
    }

    /// <summary>
    /// A Zstandard stream (magic 28 B5 2F FD), its frames one after another, whether they state their size or not; <see cref="Gunzipped.Corrupt"/>
    /// when it does not decode or ends before its last frame does.
    /// </summary>
    private static Gunzipped Unzstd(byte[] b)
    {
        try
        {
            using var input = new MemoryStream(b, writable: false);
            using var zstd = new ZstdSharp.DecompressionStream(input);
            using var output = new MemoryStream();
            zstd.CopyTo(output);
            return new Gunzipped(output.ToArray());
        }
        catch (ZstdSharp.ZstdException) { return Gunzipped.Corrupt; }
        catch (EndOfStreamException) { return Gunzipped.Corrupt; }
    }

    /// <summary>An LZMA "alone" stream: properties (a byte below 225), a dictionary of a power of two, a known size; null otherwise.</summary>
    private static byte[]? LzmaAlone(byte[] b)
    {
        if (b.Length < 14 || b[0] >= 9 * 5 * 5) return null;
        uint dict = BitConverter.ToUInt32(b, 1);
        if (dict < 4096 || (dict & (dict - 1)) != 0) return null;
        long size = BitConverter.ToInt64(b, 5);
        // a size of -1 is unknown (most tools write it so): decoded until the end marker. Any other must fit what a blob can expand to
        if (size != -1 && (size <= 0 || size > int.MaxValue)) return null;
        var input = new byte[b.Length - 8];
        Buffer.BlockCopy(b, 0, input, 0, 5);
        Buffer.BlockCopy(b, 13, input, 5, b.Length - 13);
        return LzmaTry(input, (int)size).Bytes;
    }

    private static Gunzipped LzmaTry(byte[] input, int size)
    {
        try
        {
            return new Gunzipped(size < 0 ? UnityGameTranslator.Common.UnityFiles.LzmaDecoder.DecodeUntilEnd(input)
                                          : UnityGameTranslator.Common.UnityFiles.LzmaDecoder.Decode(input, size));
        }
        catch (UnityGameTranslator.Common.UnityFiles.UnityFileFormatException) { return Gunzipped.Corrupt; }
    }

    /// <summary>
    /// What a Brotli stream opens to; <see cref="Gunzipped.Corrupt"/> when it does not (Brotli has no signature: most blobs are not).
    /// Through the decoder's own status, never an exception: invalid data is its usual answer here.
    /// </summary>
    private static Gunzipped Unbrotli(byte[] b)
    {
        using var decoder = new System.IO.Compression.BrotliDecoder();
        using var output = new MemoryStream();
        var buffer = new byte[1 << 16];
        int at = 0;
        while (true)
        {
            var status = decoder.Decompress(b.AsSpan(at), buffer, out int consumed, out int written);
            at += consumed;
            output.Write(buffer, 0, written);
            if (status == System.Buffers.OperationStatus.Done) return at == b.Length ? new Gunzipped(output.ToArray()) : Gunzipped.Corrupt;
            if (status != System.Buffers.OperationStatus.DestinationTooSmall) return Gunzipped.Corrupt;
        }
    }


    /// <summary>Every 8-, 16-, 24- or 32-byte reading of a literal of the code: as written (UTF-8, UTF-16), base64, hexadecimal.</summary>
    private static IEnumerable<byte[]> KeyCandidates(IEnumerable<string> literals)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in literals)
        {
            var forms = new List<byte[]> { Encoding.UTF8.GetBytes(s), Encoding.Unicode.GetBytes(s) };
            if (s.Length % 4 == 0 && s.Length >= 24 && FromBase64(s) is { } fromBase64) forms.Add(fromBase64);
            if (s.Length is 16 or 32 or 48 or 64 && s.All(Uri.IsHexDigit)) forms.Add(Convert.FromHexString(s));
            foreach (var f in forms)
                if (f.Length is 8 or 16 or 24 or 32 && seen.Add(Convert.ToBase64String(f))) yield return f;
        }
    }

    /// <summary>PKCS7: the last byte says how many bytes of that value close the message; null when it does not hold.</summary>
    private static byte[]? Unpadded(byte[] raw, int block)
    {
        if (raw.Length == 0) return null;
        int pad = raw[^1];
        if (pad < 1 || pad > block || pad > raw.Length) return null;
        for (int i = raw.Length - pad; i < raw.Length; i++) if (raw[i] != pad) return null;
        return raw.AsSpan(0, raw.Length - pad).ToArray();
    }

    /// <summary>What a gzip opens to; <see cref="Corrupt"/> when it does not open (a wrong key leaves such a message).</summary>
    private readonly record struct Gunzipped(byte[]? Bytes)
    {
        public static readonly Gunzipped Corrupt = default;
    }

    private static Gunzipped Gunzip(byte[] gzip)
    {
        try
        {
            using var gz = new System.IO.Compression.GZipStream(new MemoryStream(gzip), System.IO.Compression.CompressionMode.Decompress);
            using var ms = new MemoryStream();
            gz.CopyTo(ms);
            return new Gunzipped(ms.ToArray());
        }
        catch (InvalidDataException) { return Gunzipped.Corrupt; }
        catch (IOException) { return Gunzipped.Corrupt; }   // the native inflater's own refusal (its ZLibException, not public) of bytes that only looked compressed
    }

    /// <summary>What a zlib stream opens to; <see cref="Gunzipped.Corrupt"/> when it does not open (a header can pass its check by chance).</summary>
    private static Gunzipped Unzlib(byte[] zlib)
    {
        try
        {
            using var z = new System.IO.Compression.ZLibStream(new MemoryStream(zlib), System.IO.Compression.CompressionMode.Decompress);
            using var ms = new MemoryStream();
            z.CopyTo(ms);
            return new Gunzipped(ms.ToArray());
        }
        catch (InvalidDataException) { return Gunzipped.Corrupt; }
        catch (IOException) { return Gunzipped.Corrupt; }   // the native inflater's own refusal (its ZLibException, not public) of bytes that only looked compressed
    }

    private static byte[]? FromBase64(string text)
    {
        var buffer = new byte[text.Length / 4 * 3 + 3];
        return Convert.TryFromBase64String(text, buffer, out int written) ? buffer.AsSpan(0, written).ToArray() : null;
    }

    private static byte[] Xor(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
    {
        var r = new byte[a.Length];
        for (int i = 0; i < a.Length; i++) r[i] = (byte)(a[i] ^ b[i]);
        return r;
    }

    /// <summary>Strict UTF-8 that is text: no control character but line breaks and tabs, holds a letter.</summary>
    private static string? CleanText(byte[] b)
    {
        if (!System.Text.Unicode.Utf8.IsValid(b)) return null;
        string t = Encoding.UTF8.GetString(b);
        if (t.Length > 0 && t[0] == '﻿') t = t[1..];
        foreach (char c in t) if (char.IsControl(c) && c is not ('\n' or '\r' or '\t')) return null;
        return GameTextAssets.IsText(t) ? t : null;
    }
}
