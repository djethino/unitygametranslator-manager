using System.Text;

namespace UnityGameTranslator.Manager.Core.GameFiles;

/// <summary>
/// Binary files of a known structure that hold texts, read by their structure rather than scanned (2026-11-22, written ahead of the
/// games that ship them): a gettext catalogue (<c>.mo</c>) and an SQLite database. Each is known by its signature, never by a name,
/// and gives its texts already cut into columns: the originals and the translations of a catalogue, each column of each table of a
/// database.
/// </summary>
public static class StructuredFiles
{
    /// <summary>The texts of a known structure, in columns, or null when the bytes are none of them.</summary>
    public static (string How, IReadOnlyList<BlobColumn> Columns)? Read(byte[] b)
    {
        if (b.Length >= 28 && (BitConverter.ToUInt32(b, 0) == 0x950412de || BitConverter.ToUInt32(b, 0) == 0xde120495))
            return Mo(b) is { } mo ? ("gettext catalogue (.mo)", mo) : null;
        if (b.Length >= 100 && b.AsSpan(0, 16).SequenceEqual("SQLite format 3\0"u8))
            return Sqlite.Read(b) is { Count: > 0 } tables ? ("SQLite database", tables) : null;
        return null;
    }

    // ── gettext .mo ─────────────────────────────────────────────────────────────────────────────

    private static IReadOnlyList<BlobColumn>? Mo(byte[] b)
    {
        bool big = BitConverter.ToUInt32(b, 0) == 0xde120495;
        uint U32(long at) => at + 4 > b.Length ? uint.MaxValue
            : big ? (uint)(b[at] << 24 | b[at + 1] << 16 | b[at + 2] << 8 | b[at + 3]) : BitConverter.ToUInt32(b, (int)at);
        uint count = U32(8), originals = U32(12), translations = U32(16);
        if (count == uint.MaxValue || (long)originals + 8L * count > b.Length || (long)translations + 8L * count > b.Length) return null;
        var source = new List<BlobString>();
        var target = new List<BlobString>();
        for (uint i = 0; i < count; i++)
        {
            if (Entry(U32(originals + 8 * i), U32(originals + 8 * i + 4)) is { } s) source.Add(s);
            if (Entry(U32(translations + 8 * i), U32(translations + 8 * i + 4)) is { } t) target.Add(t);
        }
        return new[] { new BlobColumn("originals (msgid)", source), new BlobColumn("translations (msgstr)", target) };

        BlobString? Entry(uint length, uint offset)
        {
            if (length == 0 || length == uint.MaxValue || offset == uint.MaxValue || (long)offset + length > b.Length) return null;
            if (!System.Text.Unicode.Utf8.IsValid(b.AsSpan((int)offset, (int)length))) return null;
            // a plural form is several strings joined by a zero: each is a text
            string text = Encoding.UTF8.GetString(b, (int)offset, (int)length).Replace('\0', '\n');
            return text.Any(char.IsLetter) ? new BlobString(offset, offset + length, text) : null;
        }
    }

    // ── SQLite ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The texts of an SQLite database, read from its own pages (the file format of sqlite.org/fileformat.html): the schema on page 1,
    /// then each table's B-tree, each row's record, each text cell — overflow pages followed. A table WITHOUT ROWID (an index-shaped
    /// tree) is not read, and said through its absence from the columns.
    /// </summary>
    private static class Sqlite
    {
        public static IReadOnlyList<BlobColumn>? Read(byte[] b)
        {
            int pageSize = b[16] << 8 | b[17];
            if (pageSize == 1) pageSize = 65536;
            if (pageSize < 512 || (pageSize & (pageSize - 1)) != 0) return null;
            int usable = pageSize - b[20];
            int encoding = b[56] << 24 | b[57] << 16 | b[58] << 8 | b[59];
            var text = encoding switch { 2 => (Encoding)new UnicodeEncoding(false, false), 3 => new UnicodeEncoding(true, false), _ => new UTF8Encoding(false) };
            var db = new Db(b, pageSize, usable, text);

            var columns = new List<BlobColumn>();
            foreach (var row in db.Rows(1))
            {
                if (row.Count < 5 || row[0] as string != "table" || row[3] is not long root || root < 1) continue;
                string name = row[1] as string ?? "?";
                var byColumn = new SortedDictionary<int, List<BlobString>>();
                foreach (var cells in db.Rows((int)root))
                    for (int c = 0; c < cells.Count; c++)
                        if (cells[c] is string s && s.Any(char.IsLetter))
                        {
                            if (!byColumn.TryGetValue(c, out var list)) byColumn[c] = list = new List<BlobString>();
                            list.Add(new BlobString(0, 0, s));
                        }
                foreach (var (c, list) in byColumn) columns.Add(new BlobColumn($"table {name}, column {c + 1}", list));
            }
            return columns;
        }

        private sealed class Db
        {
            private readonly byte[] _b;
            private readonly int _page, _usable;
            private readonly Encoding _text;

            public Db(byte[] b, int page, int usable, Encoding text) { _b = b; _page = page; _usable = usable; _text = text; }

            private int Start(int page) => (page - 1) * _page;

            /// <summary>Every row of the table whose B-tree starts at <paramref name="root"/>, each as its column values.</summary>
            public IEnumerable<List<object?>> Rows(int root)
            {
                var pending = new Stack<int>();
                var seen = new HashSet<int>();
                pending.Push(root);
                while (pending.Count > 0)
                {
                    int page = pending.Pop();
                    if (page < 1 || (long)page * _page > _b.Length || !seen.Add(page)) continue;   // a loop in a damaged file ends here
                    int at = Start(page) + (page == 1 ? 100 : 0);
                    if (at + 12 > _b.Length) continue;
                    byte type = _b[at];
                    int cells = _b[at + 3] << 8 | _b[at + 4];
                    if (at + 12 + 2 * cells > _b.Length) continue;   // a header that says more cells than its page holds: a damaged page, left
                    if (type == 5)
                    {
                        for (int i = cells - 1; i >= 0; i--)
                        {
                            int cell = Start(page) + (_b[at + 12 + 2 * i] << 8 | _b[at + 13 + 2 * i]);
                            if (cell + 4 <= _b.Length) pending.Push(BigEndian(cell));
                        }
                        pending.Push(BigEndian(at + 8));
                        continue;
                    }
                    if (type != 13) continue;
                    for (int i = 0; i < cells; i++)
                    {
                        int cell = Start(page) + (_b[at + 8 + 2 * i] << 8 | _b[at + 9 + 2 * i]);
                        if (cell < _b.Length && Record(cell) is { } values) yield return values;
                    }
                }
            }

            private int BigEndian(int at) => _b[at] << 24 | _b[at + 1] << 16 | _b[at + 2] << 8 | _b[at + 3];

            private List<object?>? Record(int cell)
            {
                long payload = Varint(ref cell);
                Varint(ref cell);   // the row id
                if (payload < 0 || payload > int.MaxValue) return null;
                var data = Payload(cell, (int)payload);
                if (data is null) return null;
                int p = 0;
                long headerSize = Varint(data, ref p);
                var types = new List<long>();
                while (p < headerSize && p < data.Length) types.Add(Varint(data, ref p));
                int body = (int)headerSize;
                var values = new List<object?>();
                foreach (long t in types)
                {
                    int size = t switch { 0 or 8 or 9 => 0, 1 => 1, 2 => 2, 3 => 3, 4 => 4, 5 => 6, 6 or 7 => 8, >= 12 => (int)((t - 12 - (t & 1)) / 2), _ => 0 };
                    if (body + size > data.Length) return values;
                    values.Add(t switch
                    {
                        >= 13 when (t & 1) == 1 => _text.GetString(data, body, size),
                        >= 1 and <= 6 => IntOf(data, body, size),
                        8 => 0L,
                        9 => 1L,
                        _ => null,
                    });
                    body += size;
                }
                return values;
            }

            private static long IntOf(byte[] d, int at, int size)
            {
                long v = (sbyte)d[at];
                for (int i = 1; i < size; i++) v = v << 8 | d[at + i];
                return v;
            }

            /// <summary>The payload of a table leaf cell, its overflow pages followed.</summary>
            private byte[]? Payload(int at, int length)
            {
                int x = _usable - 35;
                int local = length;
                if (length > x)
                {
                    int m = (_usable - 12) * 32 / 255 - 23;
                    int k = m + (length - m) % (_usable - 4);
                    local = k <= x ? k : m;
                }
                if (local < 0 || at + local > _b.Length || local != length && at + local + 4 > _b.Length) return null;
                var data = new byte[length];
                Buffer.BlockCopy(_b, at, data, 0, local);
                int written = local;
                if (written == length) return data;
                int next = BigEndian(at + local);
                var seen = new HashSet<int>();
                while (written < length && next > 0 && (long)next * _page <= _b.Length && seen.Add(next))
                {
                    int start = Start(next);
                    int take = Math.Min(_usable - 4, length - written);
                    Buffer.BlockCopy(_b, start + 4, data, written, take);
                    written += take;
                    next = BigEndian(start);
                }
                return written == length ? data : null;
            }

            private long Varint(ref int at) => Varint(_b, ref at);

            private static long Varint(byte[] d, ref int at)
            {
                long v = 0;
                for (int i = 0; i < 9 && at < d.Length; i++)
                {
                    byte x = d[at++];
                    if (i == 8) return v << 8 | x;
                    v = v << 7 | (long)(x & 0x7F);
                    if ((x & 0x80) == 0) return v;
                }
                return v;
            }
        }
    }
}
