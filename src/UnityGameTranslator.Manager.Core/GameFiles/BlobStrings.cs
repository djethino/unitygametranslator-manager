using System.Text;

namespace UnityGameTranslator.Manager.Core.GameFiles;

/// <summary>One string read in a binary blob: where it starts (the length before it), where its bytes end, and its text.</summary>
public readonly record struct BlobString(long Offset, long End, string Text);

/// <summary>Strings of a container that belong together (<see cref="BlobStrings.Columns"/>): a column, or what is left grouped by the bytes before each string.</summary>
public sealed record BlobColumn(string Name, IReadOnlyList<BlobString> Strings);

/// <summary>The strings a binary blob holds, and how they were written.</summary>
/// <param name="How">The shape that read them: "UTF-16, length in bytes (32-bit)" and the like.</param>
public sealed record BlobStringsFound(string How, IReadOnlyList<BlobString> Strings);

/// <summary>
/// The texts of a binary container: a file a game wrote with its own serializer, every string preceded by its length. The most
/// common way of all to store a sheet of texts in binary — .NET's <c>BinaryWriter</c>, Java's <c>DataOutput</c>, most hand-made
/// table formats. Seen on 2026-11-22: a game kept its whole dialogue (about 19 000 English sentences, and the same in three other
/// languages) in one TextAsset of this shape, which every reader of the Manager and of the prototype took for binary and left —
/// in silence.
///
/// Shapes read, each tried on the whole blob: UTF-16 with a 32-bit length in bytes · UTF-16 with a 32-bit length in characters ·
/// UTF-8 with a 32-bit length in bytes · UTF-8 with a 7-bit encoded length (<c>BinaryWriter</c>, protobuf, Yarn Spinner) · UTF-8 and
/// UTF-16 with a 16-bit length (little and big endian) · a length counting the terminating zero, 32 or 64 bits (BSON, compiled Lua
/// 5.1/5.2) · a one-byte length plus one (compiled Lua 5.3) · Lua 5.4's size plus one · MessagePack's four string forms. A string is taken only when its bytes decode strictly, hold no control character but line
/// breaks and tabs, and hold a letter; the scan then jumps over it.
///
/// 🔴 **Chance decides nothing.** Random bytes also hold short "strings" — mostly for the shapes with a one-byte length (measured:
/// about 1 900 per megabyte of random bytes with the 7-bit length, none with the 32-bit UTF-16 one). So each shape is also run on the
/// same bytes SHUFFLED (same byte values, structure gone, a fixed seed so the answer never changes): that count is what chance gives
/// here. A shape is kept only when it finds far more than chance: more than chance plus four times its spread (a Poisson count's
/// spread is its square root), chance never counted below one string — a decision of 2026-11-22, recorded: a blob holding five strings or
/// fewer is not read as a container (it stays unread, and is said). Among the shapes kept, the one whose strings hold the most bytes
/// is the blob's; on a tie the first in the list (two shapes can read the same strings: the zero byte before a one-byte length is
/// also a big-endian 16-bit one). No size, no language, no game is named anywhere in this rule.
/// </summary>
public static class BlobStrings
{
    private delegate bool Length(byte[] b, int at, out int length, out int head);

    /// <param name="Tail">Bytes after the string that must be zero: a length that counts its terminating zero (BSON, Lua's strings).</param>
    private sealed record Shape(string How, Length ReadLength, Encoding Encoding, int Unit, int Tail = 0);

    // Not the throwing decoders: validity is CHECKED before decoding (Decode), never caught after
    private static readonly Encoding Utf8 = new UTF8Encoding(false, false);
    private static readonly Encoding Utf16 = new UnicodeEncoding(false, false, false);
    private static readonly Encoding Utf16Be = new UnicodeEncoding(true, false, false);

    private static readonly Shape[] Shapes =
    {
        new("UTF-16, length in bytes (32-bit)", Int32Length, Utf16, 2),
        new("UTF-16, length in characters (32-bit)", Int32Chars, Utf16, 2),
        new("UTF-8, length in bytes (32-bit)", Int32Length, Utf8, 1),
        new("UTF-8, 7-bit encoded length", SevenBitLength, Utf8, 1),
        new("UTF-8, length in bytes (16-bit)", UInt16Length, Utf8, 1),
        new("UTF-8, length in bytes (16-bit, big endian)", UInt16BeLength, Utf8, 1),
        new("UTF-16, length in bytes (16-bit)", UInt16Length, Utf16, 2),
        new("UTF-16 big endian, length in bytes (16-bit, big endian)", UInt16BeLength, Utf16Be, 2),
        new("UTF-8, length in bytes counting its zero (32-bit: BSON, Lua 5.1)", Int32CountingZero, Utf8, 1, Tail: 1),
        new("UTF-8, length in bytes counting its zero (64-bit: Lua 5.1 and 5.2 on 64 bits)", Int64CountingZero, Utf8, 1, Tail: 1),
        new("UTF-8, one-byte length plus one (Lua 5.3)", BytePlusOne, Utf8, 1),
        new("UTF-8, MessagePack strings", MessagePackLength, Utf8, 1),
        new("UTF-8, Lua 5.4 size plus one (high byte first, the last marked)", Lua54Length, Utf8, 1),
    };

    /// <summary>The strings of <paramref name="blob"/>, or null when no shape finds more than chance would.</summary>
    public static BlobStringsFound? Find(byte[] blob)
    {
        if (blob.Length < 4) return null;
        byte[]? shuffled = null;
        BlobStringsFound? best = null;
        long bestCovered = 0;
        foreach (var shape in Shapes)
        {
            var found = Scan(blob, shape, out long covered);
            if (found.Count == 0) continue;
            shuffled ??= Shuffled(blob);
            // chance is never taken below one string: a single string in a blob is no evidence of a container (bytes opened with a
            // wrong key hold one now and then), so a container shows at least six
            int chance = Math.Max(1, Scan(shuffled, shape, out _).Count);
            if (found.Count <= chance + 4 * Math.Sqrt(chance)) continue;
            if (covered > bestCovered) { bestCovered = covered; best = new BlobStringsFound(shape.How, found); }
        }
        return best;
    }

    /// <summary>
    /// The strings of a container cut into what belongs together, so that each piece can be judged on its own: a sheet holds its
    /// keys, file names and every language side by side, and judged whole it is "mixed" — kept whole, every language translated.
    ///
    /// A table written column by column puts a column's cells one after another with nothing between them but empty cells (zero
    /// bytes: a length of 0); a run of strings separated only by zeros is a COLUMN. A run worth a unit of its own holds more
    /// strings than one question shows of a unit (<paramref name="worthAUnit"/>, the routing's own sample size): a shorter one is a
    /// few fields of a record. Those, and the strings alone, are grouped by how many bytes come before each string since the one
    /// before it — in a stream of records that is a field's place (a command's name, its parameter), whatever its language.
    /// Names: "column N" (in the order met), "after N bytes".
    /// </summary>
    public static IReadOnlyList<BlobColumn> Columns(byte[] blob, IReadOnlyList<BlobString> strings, int worthAUnit)
    {
        var runs = new List<List<BlobString>>();
        var current = new List<BlobString>();
        long previousEnd = 0;
        foreach (var s in strings)
        {
            bool zeros = true;
            for (long k = previousEnd; k < s.Offset; k++) if (blob[k] != 0) { zeros = false; break; }
            if (current.Count > 0 && !zeros) { runs.Add(current); current = new List<BlobString>(); }
            current.Add(s);
            previousEnd = s.End;
        }
        if (current.Count > 0) runs.Add(current);

        var columns = new List<BlobColumn>();
        var rest = new SortedDictionary<long, List<BlobString>>();
        int n = 0;
        previousEnd = 0;
        foreach (var run in runs)
        {
            if (run.Count > worthAUnit) { columns.Add(new BlobColumn($"column {++n}", run)); previousEnd = run[^1].End; continue; }
            foreach (var s in run)
            {
                long gap = s.Offset - previousEnd;
                if (!rest.TryGetValue(gap, out var list)) rest[gap] = list = new List<BlobString>();
                list.Add(s);
                previousEnd = s.End;
            }
        }
        foreach (var (gap, list) in rest) columns.Add(new BlobColumn($"after {gap} bytes", list));
        return columns;
    }

    private static List<BlobString> Scan(byte[] b, Shape shape, out long covered)
    {
        var found = new List<BlobString>();
        covered = 0;
        int i = 0;
        while (i < b.Length)
        {
            if (At(b, i, shape) is { } here)
            {
                // a byte before a string can itself read as a short length (a type tag before a Lua string): the string the next byte
                // starts, when it reaches further, is the one taken
                if (At(b, i + 1, shape) is { } next && next.End > here.End) { i++; continue; }
                found.Add(here);
                covered += shape.Encoding.GetByteCount(here.Text);   // the strings' own bytes: a shape that reads the same strings with a longer head is not "more"
                i = (int)here.End;
                continue;
            }
            i++;
        }
        return found;
    }

    /// <summary>
    /// The bytes as a text a person could read: strict decoding, no control character but line breaks and tabs, no character that
    /// no text holds (unassigned, private use, a lone surrogate), a letter. Judged byte by byte BEFORE anything is built: the scan
    /// asks at every position, and a wrong guess must be refused within a few bytes, not after decoding tens of kilobytes.
    /// </summary>
    private static string? Decode(Encoding encoding, byte[] b, int at, int count)
    {
        if (ReferenceEquals(encoding, Utf8))
        {
            for (int k = at; k < at + count; k++)
                if (b[k] < 0x20 && b[k] is not (0x09 or 0x0A or 0x0D) || b[k] == 0x7F) return null;
            if (!System.Text.Unicode.Utf8.IsValid(b.AsSpan(at, count))) return null;
        }
        else
        {
            bool big = ReferenceEquals(encoding, Utf16Be);
            for (int k = at; k + 1 < at + count; k += 2)
            {
                char c = (char)(big ? b[k] << 8 | b[k + 1] : b[k] | b[k + 1] << 8);
                if (char.IsHighSurrogate(c))
                {
                    if (k + 3 >= at + count) return null;
                    char low = (char)(big ? b[k + 2] << 8 | b[k + 3] : b[k + 2] | b[k + 3] << 8);
                    if (!char.IsLowSurrogate(low)) return null;
                    k += 2;
                    continue;
                }
                if (!Readable(c)) return null;
            }
        }
        string text = encoding.GetString(b, at, count);
        bool letter = false;
        for (int k = 0; k < text.Length; k++)
        {
            char c = text[k];
            if (char.IsSurrogate(c)) continue;   // a pair, already checked above
            if (!Readable(c)) return null;
            if (!letter && char.IsLetter(c)) letter = true;
        }
        return letter ? text : null;
    }

    private static bool Readable(char c)
    {
        if (c is '\n' or '\r' or '\t') return true;
        var category = System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c);
        return category is not (System.Globalization.UnicodeCategory.Control or System.Globalization.UnicodeCategory.OtherNotAssigned
                                or System.Globalization.UnicodeCategory.PrivateUse or System.Globalization.UnicodeCategory.Surrogate)
               && c != '�';
    }

    private static bool Int32Length(byte[] b, int at, out int length, out int head)
    {
        head = 4; length = 0;
        if (at + 4 > b.Length) return false;
        length = BitConverter.ToInt32(b, at);
        return length > 0;
    }

    /// <summary>The string that starts at <paramref name="i"/> in this shape, or null.</summary>
    private static BlobString? At(byte[] b, int i, Shape shape)
    {
        if (i >= b.Length) return null;
        if (!shape.ReadLength(b, i, out int bytes, out int head) || bytes <= 0 || bytes % shape.Unit != 0) return null;
        if ((long)i + head + bytes + shape.Tail > b.Length || !ZeroTail(b, i + head + bytes, shape.Tail)) return null;
        return Decode(shape.Encoding, b, i + head, bytes) is { } text ? new BlobString(i, (long)i + head + bytes + shape.Tail, text) : null;
    }

    private static bool ZeroTail(byte[] b, int at, int count)
    {
        for (int k = 0; k < count; k++) if (b[at + k] != 0) return false;
        return true;
    }

    private static bool Int32CountingZero(byte[] b, int at, out int length, out int head)
    {
        bool ok = Int32Length(b, at, out int counted, out head);
        length = ok ? counted - 1 : 0;
        return length > 0;
    }

    private static bool Int64CountingZero(byte[] b, int at, out int length, out int head)
    {
        head = 8; length = 0;
        if (at + 8 > b.Length) return false;
        long counted = BitConverter.ToInt64(b, at);
        if (counted < 2 || counted > int.MaxValue) return false;
        length = (int)counted - 1;
        return true;
    }

    private static bool BytePlusOne(byte[] b, int at, out int length, out int head)
    {
        head = 1; length = 0;
        if (at >= b.Length || b[at] < 2 || b[at] == 0xFF) return false;
        length = b[at] - 1;
        return true;
    }

    /// <summary>Lua 5.4's dumped size: seven bits a byte, the most significant first, the LAST byte marked by its high bit; a string's is its length plus one.</summary>
    private static bool Lua54Length(byte[] b, int at, out int length, out int head)
    {
        length = 0; head = 0;
        long v = 0;
        while (at + head < b.Length && head < 5)
        {
            byte x = b[at + head++];
            v = v << 7 | (long)(x & 0x7F);
            if ((x & 0x80) != 0)
            {
                if (v < 2 || v - 1 > int.MaxValue) return false;
                length = (int)(v - 1);
                return true;
            }
        }
        return false;
    }

    /// <summary>MessagePack's four string forms: fixstr (length in the type byte), str8, str16, str32 (big endian).</summary>
    private static bool MessagePackLength(byte[] b, int at, out int length, out int head)
    {
        length = 0; head = 0;
        if (at >= b.Length) return false;
        byte t = b[at];
        if (t is >= 0xA0 and <= 0xBF) { head = 1; length = t & 0x1F; return length > 0; }
        if (t == 0xD9 && at + 2 <= b.Length) { head = 2; length = b[at + 1]; return length > 0; }
        if (t == 0xDA && at + 3 <= b.Length) { head = 3; length = b[at + 1] << 8 | b[at + 2]; return length > 0; }
        if (t == 0xDB && at + 5 <= b.Length)
        {
            head = 5;
            long l = (long)b[at + 1] << 24 | (long)b[at + 2] << 16 | (long)b[at + 3] << 8 | b[at + 4];
            length = l > int.MaxValue ? 0 : (int)l;
            return length > 0;
        }
        return false;
    }

    private static bool Int32Chars(byte[] b, int at, out int length, out int head)
    {
        bool ok = Int32Length(b, at, out int chars, out head);
        length = ok && chars <= int.MaxValue / 2 ? chars * 2 : 0;
        return ok && length > 0;
    }

    private static bool UInt16Length(byte[] b, int at, out int length, out int head)
    {
        head = 2; length = 0;
        if (at + 2 > b.Length) return false;
        length = b[at] | b[at + 1] << 8;
        return length > 0;
    }

    private static bool UInt16BeLength(byte[] b, int at, out int length, out int head)
    {
        head = 2; length = 0;
        if (at + 2 > b.Length) return false;
        length = b[at] << 8 | b[at + 1];
        return length > 0;
    }

    /// <summary>.NET's <c>BinaryWriter</c> length: seven bits a byte, the high bit says another byte follows (five at most).</summary>
    private static bool SevenBitLength(byte[] b, int at, out int length, out int head)
    {
        length = 0; head = 0;
        int shift = 0;
        while (at + head < b.Length && head < 5)
        {
            byte x = b[at + head++];
            length |= (x & 0x7F) << shift;
            if ((x & 0x80) == 0) return length > 0;
            shift += 7;
        }
        return false;
    }

    /// <summary>The same bytes in an order with no structure left: what chance alone finds in them. A fixed seed: the same blob always gets the same answer.</summary>
    private static byte[] Shuffled(byte[] blob)
    {
        var copy = (byte[])blob.Clone();
        var random = new Random(blob.Length);
        for (int i = copy.Length - 1; i > 0; i--)
        {
            int j = random.Next(i + 1);
            (copy[i], copy[j]) = (copy[j], copy[i]);
        }
        return copy;
    }
}
