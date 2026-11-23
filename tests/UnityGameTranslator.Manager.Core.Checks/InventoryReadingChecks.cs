using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using UnityGameTranslator.Manager.Core.GameFiles;

namespace UnityGameTranslator.Manager.Core.Checks;

// Stand-ins for a game's code: this assembly has the literals and the calls the reader must tell apart. Every text here
// is invented for the check; nothing comes from a game.
internal static class CodeFixture
{
    public static string Stored = "";
    public static void Show(string text) { Stored = text; }
    public static void Reach()
    {
        Show("fixture literal given to a call");
        Stored = "fixture literal stored in a field";
        Show(string.Format("fixture literal formatted {0}", 1));   // Format returns a string: the text goes on to Show
    }

    // never called: only the REFERENCE to a decryptor matters
    public static void Decrypts() { using var aes = Aes.Create(); using var d = aes.CreateDecryptor(); }
}

/// <summary>
/// What a game's code, the files beside it and its ciphered TextAssets give to the inventory.
///
/// 🔴 Why: a text literal is useful only with the place that uses it (a label, a path, a log line say different things
/// about it); a file beside the game and the inside of a zip are inputs nobody vouches for; and a key found in the code
/// opens a TextAsset only when everything agrees. Built here from invented texts, byte by byte.
/// </summary>
internal static class InventoryReadingChecks
{
    public static void CodeLiterals()
    {
        Program.Section("Code literals: the text and what takes it");

        string folder = Path.Combine(Path.GetTempPath(), "ugt-check-code-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(folder);
            // The game's Managed folder: this assembly holds the fixture code above.
            File.Copy(typeof(CodeFixture).Assembly.Location, Path.Combine(folder, "Game.dll"));

            var read = MonoCodeLiterals.Read(folder);
            string Consumer(string text) => read.Literals.Where(l => l.Text == text).Select(l => l.Consumer).FirstOrDefault() ?? "(none)";

            Program.Check(Consumer("fixture literal given to a call").StartsWith("call ", StringComparison.Ordinal) && Consumer("fixture literal given to a call").EndsWith("CodeFixture::Show", StringComparison.Ordinal),
                "a literal passed to a method is that method's: the call", Consumer("fixture literal given to a call"));
            Program.Check(Consumer("fixture literal stored in a field").StartsWith("field ", StringComparison.Ordinal) && Consumer("fixture literal stored in a field").EndsWith("CodeFixture::Stored", StringComparison.Ordinal),
                "a literal stored in a field is that field's", Consumer("fixture literal stored in a field"));
            Program.Check(Consumer("fixture literal formatted {0}").EndsWith("CodeFixture::Show", StringComparison.Ordinal),
                "a call that RETURNS a string is not the consumer: the text goes on to the next call", Consumer("fixture literal formatted {0}"));
            Program.Check(read.Literals.All(l => l.Dll == "Game.dll"), "each literal names the file it is in", string.Join(",", read.Literals.Select(l => l.Dll).Distinct()));
            Program.Check(read.CallsDecryptor, "a reference to a decryptor is seen", read.CallsDecryptor.ToString());
            Program.Check(read.Every.Contains("fixture literal given to a call"), "every literal is kept for the keys, with or without a letter", read.Every.Count.ToString());

            File.WriteAllBytes(Path.Combine(folder, "Native.dll"), new byte[] { 0x4D, 0x5A, 0x00, 0x00 });
            var withBroken = MonoCodeLiterals.Read(folder);
            Program.Check(withBroken.NotRead.Any(n => n.StartsWith("Native.dll", StringComparison.Ordinal)) && withBroken.Literals.Count == read.Literals.Count,
                "a file that is no assembly is named, the others are still read", string.Join("; ", withBroken.NotRead));
        }
        finally { Directory.Delete(folder, true); }
    }

    public static void LooseFilesAndZips()
    {
        Program.Section("Files beside the game: text by content, and zips as untrusted input");

        string root = Path.Combine(Path.GetTempPath(), "ugt-check-loose-" + Guid.NewGuid().ToString("N"));
        string folder = Path.Combine(root, "StreamingAssets");
        try
        {
            Directory.CreateDirectory(folder);
            // 300 bytes of memory left hold 100 bytes of text (three held for each): one text, or all the entries of one zip.
            const long Memory = 300;
            File.WriteAllText(Path.Combine(folder, "notes.dat"), "an invented line of text");
            File.WriteAllBytes(Path.Combine(folder, "picture.bin"), Enumerable.Range(0, 300).Select(i => (byte)(i % 7)).ToArray());   // holds zeros
            File.WriteAllText(Path.Combine(folder, "unity.bundle"), "UnityFS and what follows");
            File.WriteAllText(Path.Combine(folder, "long.txt"), new string('a', 250));

            using (var ms = new MemoryStream())
            {
                using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
                {
                    void Add(string name, byte[] bytes) { using var s = zip.CreateEntry(name).Open(); s.Write(bytes, 0, bytes.Length); }
                    Add("a.txt", Encoding.UTF8.GetBytes("an invented zip text"));
                    Add("../up.txt", Encoding.UTF8.GetBytes("a name that climbs"));
                    Add("big.txt", Encoding.UTF8.GetBytes(new string('b', 150)));
                    Add("bin.dat", new byte[] { 1, 2, 0, 3 });
                    for (int i = 1; i <= 4; i++) Add($"c{i}.txt", Encoding.UTF8.GetBytes(new string((char)('c' + i), 30)));
                }
                File.WriteAllBytes(Path.Combine(folder, "pack.zip"), ms.ToArray());
            }

            var read = GameLooseFiles.Read(folder, Memory);
            string? Text(string id) => read.Texts.FirstOrDefault(t => t.Id == id)?.Text;

            Program.Check(Text("file:notes.dat") == "an invented line of text", "a file is text by its CONTENT, not its extension", Text("file:notes.dat") ?? "(none)");
            Program.Check(read.UnityFiles == 1 && read.Texts.All(t => t.Id != "file:unity.bundle"), "a file that starts with Unity is the data walk's, not read here", read.UnityFiles.ToString());
            Program.Check(read.NotText == 1, "a file with a zero byte is not text: counted, and not held", read.NotText.ToString());
            Program.Check(read.NotRead.Any(n => n.StartsWith("file:long.txt", StringComparison.Ordinal) && n.Contains("100")), "a text over the budget is refused by name, with the budget", string.Join("; ", read.NotRead.Where(n => n.StartsWith("file:long"))));
            Program.Check(Text("zip:pack.zip/a.txt") == "an invented zip text", "a zip's entry is read in memory, its id names the zip and the entry", Text("zip:pack.zip/a.txt") ?? "(none)");
            Program.Check(Text("zip:pack.zip/../up.txt") == "a name that climbs" && !File.Exists(Path.Combine(root, "up.txt")) && !File.Exists(Path.Combine(folder, "..", "up.txt")),
                "an entry's name is only a name: nothing is written at the path it spells", Text("zip:pack.zip/../up.txt") ?? "(none)");
            Program.Check(read.NotRead.Any(n => n.StartsWith("zip:pack.zip/big.txt", StringComparison.Ordinal) && n.Contains("declares 150 bytes")), "an entry that declares more than the budget is refused by name, before it is read", string.Join("; ", read.NotRead.Where(n => n.Contains("big"))));
            Program.Check(read.ZipEntriesNotText == 1, "an entry with a zero byte is not text: counted", read.ZipEntriesNotText.ToString());
            Program.Check(read.NotRead.Any(n => n.StartsWith("zip:pack.zip/c2.txt", StringComparison.Ordinal) && n.Contains("pass what the memory left can hold")) && Text("zip:pack.zip/c1.txt") is not null && Text("zip:pack.zip/c4.txt") is null,
                "the entries of one zip are held to the same total: the one that passes it and the ones after are named, not read", string.Join("; ", read.NotRead.Where(n => n.Contains("c2"))));
            Program.Check(read.Verdict == ReadVerdict.ReadInPart, "some read, some named: read in part", read.Verdict.ToString());

            // A zip whose header lies about the size of an entry: a valid zip made in memory, then the size it announces
            // is changed in its local header and its central directory.
            byte[] Lying(int announced)
            {
                using var ms = new MemoryStream();
                using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
                {
                    var bytes = Encoding.UTF8.GetBytes(new string('t', 50));
                    using var s = zip.CreateEntry("liar.txt").Open();
                    s.Write(bytes, 0, bytes.Length);
                }
                var raw = ms.ToArray();
                void Patch(byte[] signature, int at)
                {
                    int i = raw.AsSpan().IndexOf(signature);
                    BitConverter.GetBytes(announced).CopyTo(raw, i + at);
                }
                Patch(new byte[] { 0x50, 0x4B, 0x03, 0x04 }, 22);   // local header: uncompressed size
                Patch(new byte[] { 0x50, 0x4B, 0x01, 0x02 }, 24);   // central directory: uncompressed size
                return raw;
            }
            void WriteLiar(string name, int announced)
            {
                string liar = Path.Combine(root, "liar-" + name);
                Directory.CreateDirectory(liar);
                File.WriteAllBytes(Path.Combine(liar, "lie.zip"), Lying(announced));
            }
            WriteLiar("more", 80);
            var more = GameLooseFiles.Read(Path.Combine(root, "liar-more"), 3000);
            Program.Check(more.Texts.Count == 0 && more.NotRead.Any(n => n.StartsWith("zip:lie.zip/liar.txt", StringComparison.Ordinal) && n.Contains("holds 50 bytes where its header says 80")),
                "an entry that holds less than its header announces is refused by name, never taken for what it announced", string.Join("; ", more.NotRead));

            // The other lie — more bytes than announced — is not seen by the archive reader either: it stops at the size
            // announced. What is held is that never more than the header says is read, which is what bounds a zip bomb.
            WriteLiar("less", 30);
            var less = GameLooseFiles.Read(Path.Combine(root, "liar-less"), 3000);
            Program.Check(less.Texts.Count == 1 && less.Texts[0].Text.Length <= 30,
                "an entry that holds more than its header announces is never read past what it announces", less.Texts.Count == 1 ? less.Texts[0].Text.Length + " characters" : string.Join("; ", less.NotRead));

            Directory.Delete(folder, true);
            Program.Check(GameLooseFiles.Read(folder, Memory).Verdict == ReadVerdict.NothingToRead, "no folder: nothing to read", "");
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    public static void Deciphering()
    {
        Program.Section("Ciphered TextAssets: opened only with a key the game's code holds");

        // Invented texts and an invented key, built here.
        string key = "an invented key of 32 characters";   // 32 characters = 32 bytes = AES-256
        string text = "First invented line\nSecond invented line\nThird invented line of the sheet";
        byte[] Ecb(string s, string k) { using var a = Aes.Create(); a.Key = Encoding.UTF8.GetBytes(k); return a.EncryptEcb(Encoding.UTF8.GetBytes(s), PaddingMode.PKCS7); }
        byte[] Cbc(string s, string k) { using var a = Aes.Create(); a.Key = Encoding.UTF8.GetBytes(k); return a.EncryptCbc(Encoding.UTF8.GetBytes(s), new byte[16], PaddingMode.PKCS7); }

        var literals = new List<string> { "not a key", "short", key, "another literal" };

        var ecb = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/Sheet", Ecb(text, key), false) }, literals, true);
        Program.Check(ecb.Deciphered == 1 && ecb.Texts.Single().Text == text && ecb.How == "AES ECB, key of 256 bits from the code",
            "AES-ECB opens with a key taken from the code's literals", ecb.Describe());

        var cbc = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/Sheet", Cbc(text, key), false) }, literals, true);
        Program.Check(cbc.Deciphered == 1 && cbc.Texts.Single().Text == text && cbc.How!.StartsWith("AES CBC", StringComparison.Ordinal),
            "AES-CBC with a zero IV opens too", cbc.Describe());

        var noKey = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/Sheet", Ecb(text, key), false) }, new List<string> { "not a key" }, true);
        Program.Check(noKey.Deciphered == 0 && noKey.Unread.SequenceEqual(new[] { "textasset:a/Sheet" }), "no literal is the key: it stays unread, named", noKey.Describe());

        var noDecryptor = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/Sheet", Ecb(text, key), false) }, literals, false);
        Program.Check(noDecryptor.Deciphered == 0 && noDecryptor.Unread.Count == 1 && noDecryptor.Describe().Contains("calls no decryptor"),
            "a code that calls no decryptor: no key is tried, and it is said", noDecryptor.Describe());

        string b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes("An invented line that was only encoded"));
        var encoded = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/Enc", Encoding.ASCII.GetBytes(b64), true) }, literals, false);
        Program.Check(encoded.Encoded == 1 && encoded.Texts.Single().Text == "An invented line that was only encoded", "base64 that is only an encoding is taken", encoded.Describe());

        string blob = Convert.ToBase64String(new byte[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18 });
        var stays = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/Blob", Encoding.ASCII.GetBytes(blob), true) }, literals, true);
        Program.Check(stays.Base64Stayed == 1 && stays.Texts.Single().Text == blob && stays.Unread.Count == 0, "base64 nothing reads stays the text it was", stays.Describe());

        var held = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/Big", null, false) }, literals, true);
        Program.Check(held.Unread.Count == 1 && held.Total == 1, "an asset whose bytes were not held is counted unread", held.Describe());

        LayeredBlobs(key, literals);
    }

    /// <summary>An assembly that carries an obfuscator's mark is said (its texts may be ciphered in the code), one without is not.</summary>
    public static void Obfuscation()
    {
        Program.Section("Obfuscated code is said");
        string root = Path.Combine(Path.GetTempPath(), "ugt-obf-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "marked"));
            Directory.CreateDirectory(Path.Combine(root, "plain"));
            // this assembly defines a ConfusedByAttribute (below): it carries ConfuserEx's mark; the Manager's own core carries none
            File.Copy(typeof(ConfusedByAttribute).Assembly.Location, Path.Combine(root, "marked", "Game.dll"));
            File.Copy(typeof(TextDeciphering).Assembly.Location, Path.Combine(root, "plain", "Game.dll"));
            var marked = MonoCodeLiterals.Read(Path.Combine(root, "marked"));
            var plain = MonoCodeLiterals.Read(Path.Combine(root, "plain"));
            Program.Check(marked.NotRead.Any(n => n.Contains("obfuscated (ConfuserEx)", StringComparison.Ordinal)) && !plain.NotRead.Any(n => n.Contains("obfuscated", StringComparison.Ordinal)),
                "an assembly with an obfuscator's mark is said obfuscated, with the tool; one without is not", string.Join(" | ", marked.NotRead.Concat(plain.NotRead)));
            // the same assembly builds a key derivation with a count of its own (DerivationFixture): read from its code
            Program.Check(marked.DerivesKeys && marked.DerivationCounts.Contains(12345) && !plain.DerivationCounts.Contains(12345),
                "the count of iterations a method gives its key derivation is read from the code", string.Join(",", marked.DerivationCounts));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    /// <summary>Files of a known structure (gettext .mo, SQLite) and the compressions with no gzip header (LZ4 frame, LZMA, Brotli), 2026-11-22.</summary>
    private static void StructuredAndCompressed()
    {
        Program.Section("Gettext catalogues, SQLite databases, LZ4, LZMA and Brotli");
        var empty = new List<string>();

        // a .mo: header, two tables of (length, offset), then the strings
        byte[] Mo((string Id, string Str)[] pairs)
        {
            var strings = new MemoryStream();
            var ids = new List<(int, int)>(); var strs = new List<(int, int)>();
            int baseAt = 28 + pairs.Length * 16;
            foreach (var (id, str) in pairs) { var b = Encoding.UTF8.GetBytes(id); ids.Add((b.Length, baseAt + (int)strings.Length)); strings.Write(b); strings.WriteByte(0); }
            foreach (var (id, str) in pairs) { var b = Encoding.UTF8.GetBytes(str); strs.Add((b.Length, baseAt + (int)strings.Length)); strings.Write(b); strings.WriteByte(0); }
            using var ms = new MemoryStream(); using var w = new BinaryWriter(ms);
            w.Write(0x950412de); w.Write(0); w.Write(pairs.Length); w.Write(28); w.Write(28 + pairs.Length * 8); w.Write(0); w.Write(0);
            foreach (var (l, o) in ids) { w.Write(l); w.Write(o); }
            foreach (var (l, o) in strs) { w.Write(l); w.Write(o); }
            w.Write(strings.ToArray());
            return ms.ToArray();
        }
        var mo = TextDeciphering.Run(new[] { new UnreadAsset("file:fr.mo", Mo(new[] { ("Open the invented door", "Ouvrez la porte inventée"), ("Quit the invented game", "Quittez le jeu inventé") }), false) }, empty, false);
        var moColumns = mo.Strings.SingleOrDefault()?.Columns;
        Program.Check(moColumns is { Count: 2 } && moColumns[0].Strings.Select(s => s.Text).SequenceEqual(new[] { "Open the invented door", "Quit the invented game" })
                      && moColumns[1].Strings.Any(s => s.Text == "Ouvrez la porte inventée"),
            "a gettext catalogue gives its originals and its translations as two columns", mo.Describe());

        var db = TextDeciphering.Run(new[] { new UnreadAsset("file:texts.db", Convert.FromBase64String(BlobFixtures.SqliteDatabase), false) }, empty, false);
        var dbColumns = db.Strings.SingleOrDefault()?.Columns ?? new List<BlobColumn>();
        var en = dbColumns.FirstOrDefault(c => c.Strings.Any(s => s.Text.StartsWith("Invented database line", StringComparison.Ordinal)));
        Program.Check(en is not null && en.Strings.Count == 40 && en.Strings.Any(s => s.Text.Contains("overflow page", StringComparison.Ordinal))
                      && dbColumns.Any(c => c.Strings.Any(s => s.Text == "line_007")) && en.Name.StartsWith("table lines", StringComparison.Ordinal),
            "an SQLite database gives each text column of each table, a row on an overflow page included", string.Join(" / ", dbColumns.Select(c => $"{c.Name}: {c.Strings.Count}")));

        string sheet = string.Join("\n", Enumerable.Range(0, 30).Select(i => $"Invented compressed line {i}."));
        var lzma = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/Lzma", Convert.FromBase64String(BlobFixtures.LzmaAlone), false) }, empty, false);
        Program.Check(lzma.Texts.SingleOrDefault()?.Text == sheet, "an LZMA \"alone\" stream is opened", lzma.Describe());

        byte[] Lz4FrameOf(byte[] plain)
        {
            using var ms = new MemoryStream();
            ms.Write(new byte[] { 0x04, 0x22, 0x4D, 0x18, 0x40, 0x40, 0x00 });   // magic, version 1, blocks of 64 KiB, header checksum (not checked)
            // a block of literals only: token, the length past 15 in bytes of 255 and the rest, then the literals
            var block = new MemoryStream();
            int n = plain.Length;
            block.WriteByte(0xF0); int rest = n - 15; while (rest >= 255) { block.WriteByte(255); rest -= 255; } block.WriteByte((byte)rest);
            block.Write(plain);
            ms.Write(BitConverter.GetBytes((int)block.Length)); ms.Write(block.ToArray());
            ms.Write(BitConverter.GetBytes(0));
            return ms.ToArray();
        }
        var lz4 = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/Lz4", Lz4FrameOf(Encoding.UTF8.GetBytes(sheet)), false) }, empty, false);
        Program.Check(lz4.Texts.SingleOrDefault()?.Text == sheet, "an LZ4 frame is opened, block by block", lz4.Describe());

        // bytes that only LOOK compressed (a zlib header whose check holds, a gzip magic, then garbage) — seen 2026-11-22 in what a wrong
        // key opens: the native inflater refuses them with its own exception, which must be an answer, never a crash
        var garbage = new byte[4096]; new Random(3).NextBytes(garbage);
        var fakeZlib = new byte[] { 0x78, 0x9C }.Concat(garbage).ToArray();
        var fakeGzip = new byte[] { 0x1F, 0x8B, 0x08, 0x00 }.Concat(garbage).ToArray();
        var fakes = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/Z", fakeZlib, false), new UnreadAsset("textasset:a/G", fakeGzip, false) }, empty, false);
        Program.Check(fakes.Unread.Count == 2, "bytes that only look like zlib or gzip are unread, never a crash", fakes.Describe());

        // tiny byte arrays (a script's booleans) are below what chance can be told from: unread, never « a » after a XOR (seen 2026-11-22)
        var tiny = Enumerable.Range(0, 300).Select(i => new UnreadAsset($"field-bytes:F.b{i}", new[] { (byte)(i % 2), (byte)1 }, false)).ToList();
        var tinies = TextDeciphering.Run(tiny, empty, false);
        Program.Check(tinies.Texts.Count == 0 && tinies.Unread.Count == 300, "byte arrays too short to tell from chance give no text: unread", tinies.Describe());

        byte[] Brotli(byte[] plain) { using var ms = new MemoryStream(); using (var br = new BrotliStream(ms, CompressionLevel.Optimal, true)) br.Write(plain); return ms.ToArray(); }
        var brotli = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/Br", Brotli(Encoding.UTF8.GetBytes(sheet)), false) }, empty, false);
        Program.Check(brotli.Texts.SingleOrDefault()?.Text == sheet, "a Brotli stream (no signature at all) is opened", brotli.Describe());

        // Zstandard: a frame that states its size, one written as a stream (no size), two frames one after the other, and one cut short
        var plainSheet = Encoding.UTF8.GetBytes(sheet);
        byte[] framed; using (var compressor = new ZstdSharp.Compressor(3)) framed = compressor.Wrap(plainSheet).ToArray();
        byte[] streamed; using (var ms = new MemoryStream()) { using (var zs = new ZstdSharp.CompressionStream(ms, 3, leaveOpen: true)) zs.Write(plainSheet); streamed = ms.ToArray(); }
        byte[] half; using (var compressor = new ZstdSharp.Compressor(3)) half = compressor.Wrap(plainSheet.AsSpan(0, plainSheet.Length / 2)).ToArray();
        byte[] rest; using (var compressor = new ZstdSharp.Compressor(3)) rest = compressor.Wrap(plainSheet.AsSpan(plainSheet.Length / 2)).ToArray();
        var zstd = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/Zs", framed, false), new UnreadAsset("textasset:a/Zstream", streamed, false),
                                               new UnreadAsset("textasset:a/Ztwo", half.Concat(rest).ToArray(), false) }, empty, false);
        Program.Check(zstd.Texts.Count == 3 && zstd.Texts.All(t => t.Text == sheet), "a Zstandard frame is opened, with its size stated or not, and frames that follow one another are read as one", zstd.Describe());
        var cut = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/Zcut", framed.AsSpan(0, framed.Length - 6).ToArray(), false) }, empty, false);
        Program.Check(cut.Texts.Count == 0 && cut.Unread.Count == 1, "a Zstandard stream cut short is unread, never a crash nor half a text", cut.Describe());
    }

    /// <summary>Masked bundles found by their signature, and the binary files beside the data handed to the peeling (2026-11-22).</summary>
    private static void MaskedAndLoose(Func<byte[]> container)
    {
        Program.Section("Masked bundles, and binary files beside the data");
        var bundle = Encoding.ASCII.GetBytes("UnityFS\0").Concat(Enumerable.Range(0, 200).Select(i => (byte)i)).ToArray();

        var prefixed = new byte[] { 1, 2, 3, 4, 5, 6, 7 }.Concat(bundle).ToArray();
        using (var s = new MemoryStream(prefixed))
        {
            var mask = MaskedBundles.Find(s);
            using var view = new MaskedBundles.View(s, mask?.Offset ?? 0, mask?.Key ?? 0);
            var seen = new byte[bundle.Length]; view.ReadExactly(seen);
            Program.Check(mask == (7, 0) && seen.SequenceEqual(bundle), "a bundle with bytes added before its signature is found, and read from it", $"{mask}");
        }
        var xored = bundle.Select(b => (byte)(b ^ 0x33)).ToArray();
        using (var s = new MemoryStream(xored))
        {
            var mask = MaskedBundles.Find(s);
            using var view = new MaskedBundles.View(s, mask?.Offset ?? 0, mask?.Key ?? 0);
            var seen = new byte[bundle.Length]; view.ReadExactly(seen);
            Program.Check(mask == (0, 0x33) && seen.SequenceEqual(bundle), "a bundle XORed with one byte is found, and read unmasked", $"{mask}");
        }
        using (var s = new MemoryStream(Enumerable.Range(0, 5000).Select(i => (byte)(i * 7)).ToArray()))
            Program.Check(MaskedBundles.Find(s) is null, "a file that holds no bundle's signature is not one", "");

        string root = Path.Combine(Path.GetTempPath(), "ugt-loose-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            File.WriteAllBytes(Path.Combine(root, "dialogue.bytes"), container());
            File.WriteAllBytes(Path.Combine(root, "cover.png"), new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13 });
            var loose = GameLooseFiles.Read(root, 1L << 30);
            Program.Check(loose.Binaries.Select(b => b.Id).SequenceEqual(new[] { "file:dialogue.bytes" }) && loose.NotText == 1,
                "a binary data file beside the data is handed to the peeling; a picture is only counted", $"binaries {string.Join(",", loose.Binaries.Select(b => b.Id))}, not text {loose.NotText}");
            var peeled = TextDeciphering.Run(loose.Binaries, new List<string>(), false);
            Program.Check(peeled.Strings.Count == 1, "and its strings are read like a TextAsset's", peeled.Describe());
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }

        Program.Check(FileSignatures.KnownMedia(new byte[] { 0, 0, 0, 0x20, (byte)'f', (byte)'t', (byte)'y', (byte)'p' }) == "MP4 or QuickTime video"
                      && FileSignatures.KnownMedia(Encoding.ASCII.GetBytes("Hello, invented world")) is null,
            "a video is known by its signature, a text is not a known media", "");
    }

    /// <summary>
    /// The ciphers and shapes written ahead of the games that need them (2026-11-22): a key derived from a password, DES and TripleDES,
    /// XOR, RC4, XXTEA, BSON, MessagePack, compiled Lua. Invented passwords, invented lines.
    /// </summary>
    private static void Ciphers(string[] lines, Func<byte[]> utf16Container, Func<int, byte[]> writerContainer)
    {
        Program.Section("Ciphers keyed by the code's secrets, and the other shapes of strings");
        string password = "an invented password", salt = "an invented salt";
        // the code: literals anywhere, and the two secrets handed to a key derivation
        var every = new List<string> { "Play", "Options", password, salt };
        var secrets = new List<string> { password, salt };
        string sheet = string.Join("\n", lines);
        bool Lines(DecipherResult r) => r.Strings.Count == 1 && lines.All(l => r.Strings[0].Strings.Any(s => s.Text == l));

        byte[] Pbkdf2Aes(byte[] plain)
        {
            using var d = new Rfc2898DeriveBytes(password, Encoding.UTF8.GetBytes(salt), 1000, HashAlgorithmName.SHA1);
            using var a = Aes.Create(); a.Key = d.GetBytes(32); var iv = d.GetBytes(16);
            return a.EncryptCbc(plain, iv, PaddingMode.PKCS7);
        }
        var derived = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/D", Pbkdf2Aes(utf16Container()), false) }, every, true, secrets);
        Program.Check(Lines(derived) && derived.How!.Contains("PBKDF2", StringComparison.Ordinal),
            "AES with a key and an IV derived from a password and a salt of the code (Rfc2898DeriveBytes, its defaults)", derived.Describe());

#pragma warning disable SYSLIB0041, SYSLIB0022, CS0618
        byte[] PdbTripleDes(byte[] plain)
        {
            using var d = new PasswordDeriveBytes(password, Encoding.UTF8.GetBytes(salt));
            using var t = TripleDES.Create(); t.Key = d.GetBytes(24); var iv = d.GetBytes(8);
            return t.EncryptCbc(plain, iv, PaddingMode.PKCS7);
        }
#pragma warning restore SYSLIB0041, SYSLIB0022, CS0618
        var tdes = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/T", PdbTripleDes(Encoding.UTF8.GetBytes(sheet)), false) }, every, true, secrets);
        Program.Check(tdes.Texts.SingleOrDefault()?.Text == sheet && tdes.How!.StartsWith("TripleDES", StringComparison.Ordinal),
            "TripleDES with a key derived by PasswordDeriveBytes", tdes.Describe());

        string desKey = "8bytekey";
        byte[] Des(byte[] plain) { using var d = DES.Create(); d.Key = Encoding.UTF8.GetBytes(desKey); return d.EncryptEcb(plain, PaddingMode.PKCS7); }
        var des = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/Des", Des(Encoding.UTF8.GetBytes(sheet)), false) }, new List<string> { desKey }, true);
        Program.Check(des.Texts.SingleOrDefault()?.Text == sheet && des.How!.StartsWith("DES ECB", StringComparison.Ordinal),
            "DES with a key of 8 bytes written in the code", des.Describe());

        byte[] Xor(byte[] b, byte[] k) { var r = new byte[b.Length]; for (int i = 0; i < b.Length; i++) r[i] = (byte)(b[i] ^ k[i % k.Length]); return r; }
        var xorOne = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/X1", Xor(utf16Container(), new byte[] { 0x5A }), false) }, every, false);
        Program.Check(Lines(xorOne) && xorOne.Strings[0].How.StartsWith("XOR with one byte", StringComparison.Ordinal),
            "a container XORed with one byte is opened with no key of the code at all", xorOne.Describe());

        var xorText = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/X2", Xor(Encoding.UTF8.GetBytes(sheet), Encoding.UTF8.GetBytes(password)), false) }, every, false, secrets);
        Program.Check(xorText.Texts.SingleOrDefault()?.Text == sheet, "a text XORed with a repeating key of the code is opened", xorText.Describe());

        byte[] Rc4(byte[] b, byte[] key)
        {
            var s = Enumerable.Range(0, 256).Select(x => (byte)x).ToArray();
            for (int i = 0, j = 0; i < 256; i++) { j = (j + s[i] + key[i % key.Length]) & 0xFF; (s[i], s[j]) = (s[j], s[i]); }
            var r = new byte[b.Length];
            for (int n = 0, i = 0, j = 0; n < b.Length; n++) { i = (i + 1) & 0xFF; j = (j + s[i]) & 0xFF; (s[i], s[j]) = (s[j], s[i]); r[n] = (byte)(b[n] ^ s[(s[i] + s[j]) & 0xFF]); }
            return r;
        }
        var rc4 = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/R", Rc4(writerContainer(50), Encoding.UTF8.GetBytes(salt)), false) }, every, false, secrets);
        Program.Check(Lines(rc4) && rc4.Strings[0].How.StartsWith("RC4", StringComparison.Ordinal), "a container under RC4 with a key of the code is opened", rc4.Describe());

        // XXTEA: encrypted here by the inverse of the reader's own decryption is no proof; a fixed vector is (key 16 zero bytes, one block)
        var k16 = new byte[16]; Array.Copy(Encoding.UTF8.GetBytes(password), k16, 16);
        byte[] XxteaEncrypt(byte[] plain)
        {
            int n = plain.Length / 4; var v = new uint[n]; Buffer.BlockCopy(plain, 0, v, 0, n * 4);
            var k = new uint[4]; Buffer.BlockCopy(k16, 0, k, 0, 16);
            const uint delta = 0x9E3779B9; uint rounds = (uint)(6 + 52 / n), sum = 0, z = v[n - 1], y;
            while (rounds-- > 0)
            {
                unchecked { sum += delta; }
                uint e = (sum >> 2) & 3;
                for (int p = 0; p < n; p++) { y = v[(p + 1) % n]; z = v[p] += (((z >> 5) ^ (y << 2)) + ((y >> 3) ^ (z << 4))) ^ ((sum ^ y) + (k[(p & 3) ^ e] ^ z)); }
            }
            var r = new byte[n * 4]; Buffer.BlockCopy(v, 0, r, 0, n * 4); return r;
        }
        var padded = Encoding.UTF8.GetBytes(sheet).Concat(new byte[(4 - Encoding.UTF8.GetByteCount(sheet) % 4) % 4]).ToArray();
        var withLength = padded.Concat(BitConverter.GetBytes(Encoding.UTF8.GetByteCount(sheet))).ToArray();
        var xxtea = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/Lua", XxteaEncrypt(withLength), false) }, every, false, secrets);
        Program.Check(xxtea.Texts.SingleOrDefault()?.Text == sheet && xxtea.How!.StartsWith("XXTEA", StringComparison.Ordinal),
            "XXTEA with a key of the code, the length kept in its last word (the Lua packers' way)", xxtea.Describe());

        byte[] Bson()
        {
            using var ms = new MemoryStream(); using var w = new BinaryWriter(ms);
            for (int k = 0; k < 60; k++) foreach (var l in lines) { var b = Encoding.UTF8.GetBytes(l); w.Write((byte)2); w.Write(Encoding.ASCII.GetBytes("t\0")); w.Write(b.Length + 1); w.Write(b); w.Write((byte)0); }
            return ms.ToArray();
        }
        var bson = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/Bson", Bson(), false) }, every, false);
        Program.Check(Lines(bson) && bson.Strings[0].How.Contains("counting its zero", StringComparison.Ordinal), "BSON strings (a length that counts the final zero)", bson.Describe());

        byte[] MsgPack()
        {
            using var ms = new MemoryStream();
            for (int k = 0; k < 60; k++) foreach (var l in lines)
            {
                var b = Encoding.UTF8.GetBytes(l);
                ms.WriteByte(0x92); ms.WriteByte((byte)(k & 0x7F));   // an array of two: a number, the text
                if (b.Length <= 31) ms.WriteByte((byte)(0xA0 | b.Length)); else { ms.WriteByte(0xD9); ms.WriteByte((byte)b.Length); }
                ms.Write(b);
            }
            return ms.ToArray();
        }
        var msgpack = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/Mp", MsgPack(), false) }, every, false);
        Program.Check(Lines(msgpack) && msgpack.Strings[0].How.Contains("MessagePack", StringComparison.Ordinal), "MessagePack strings (fixstr and str8)", msgpack.Describe());

        // a count of iterations written in the code, and SHA-256 (the newer constructor)
        byte[] Pbkdf2Sha256(byte[] plain)
        {
            var stream = Rfc2898DeriveBytes.Pbkdf2(password, Encoding.UTF8.GetBytes(salt), 10000, HashAlgorithmName.SHA256, 48);
            using var a = Aes.Create(); a.Key = stream.AsSpan(0, 32).ToArray();
            return a.EncryptCbc(plain, stream.AsSpan(32, 16).ToArray(), PaddingMode.PKCS7);
        }
        var counted = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/C", Pbkdf2Sha256(Encoding.UTF8.GetBytes(sheet)), false) }, every, true, secrets, new[] { 256, 10000 });
        var defaultOnly = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/C", Pbkdf2Sha256(Encoding.UTF8.GetBytes(sheet)), false) }, every, true, secrets);
        Program.Check(counted.Texts.SingleOrDefault()?.Text == sheet && counted.How!.Contains("10000 iterations, SHA256", StringComparison.Ordinal) && defaultOnly.Texts.Count == 0,
            "a key derived with the count the code writes (10 000) and SHA-256 opens; with the default count alone it does not", counted.Describe());

        // Blowfish: the tables (π's digits, computed) held to Schneier's first test vector, then a text in CBC with a key of the code
        var zero = new byte[8]; new Blowfish(new byte[8]).EncryptBlock(zero, 0);
        Program.Check(Convert.ToHexString(zero) == "4EF997456198DD78", "Blowfish's tables are π's digits: Schneier's test vector (key 0, block 0)", Convert.ToHexString(zero));
        byte[] BlowfishCbc(byte[] plain, byte[] key)
        {
            int pad = 8 - plain.Length % 8;
            var data = plain.Concat(Enumerable.Repeat((byte)pad, pad)).ToArray();
            var fish = new Blowfish(key); var prev = new byte[8];
            for (int at = 0; at < data.Length; at += 8)
            {
                for (int i = 0; i < 8; i++) data[at + i] ^= prev[i];
                fish.EncryptBlock(data, at);
                Array.Copy(data, at, prev, 0, 8);
            }
            return data;
        }
        var bf = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/Bf", BlowfishCbc(Encoding.UTF8.GetBytes(sheet), Encoding.UTF8.GetBytes(salt)), false) }, every, false, secrets);
        Program.Check(bf.Texts.SingleOrDefault()?.Text == sheet && bf.How!.StartsWith("Blowfish CBC", StringComparison.Ordinal), "Blowfish CBC with a key of the code is opened", bf.Describe());

        byte[] Lua54()
        {
            using var ms = new MemoryStream();
            ms.Write(new byte[] { 0x1B, (byte)'L', (byte)'u', (byte)'a', 0x54, 0 });
            void Size(long v) { var groups = new List<byte>(); do { groups.Insert(0, (byte)(v & 0x7F)); v >>= 7; } while (v != 0); groups[^1] |= 0x80; ms.Write(groups.ToArray()); }
            for (int k = 0; k < 60; k++) foreach (var l in lines) { var b = Encoding.UTF8.GetBytes(l); ms.WriteByte(0x04); Size(b.Length + 1); ms.Write(b); ms.Write(new byte[] { 0, 0 }); }
            return ms.ToArray();
        }
        var lua54 = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/Luac54", Lua54(), false) }, every, false);
        Program.Check(Lines(lua54), "compiled Lua 5.4: its strings (size plus one, high byte first) are read", lua54.Describe() + " | " + string.Join(" / ", lua54.Strings.Select(s => s.How)));

        byte[] Lua53()
        {
            using var ms = new MemoryStream();
            ms.Write(new byte[] { 0x1B, (byte)'L', (byte)'u', (byte)'a', 0x53, 0 });
            for (int k = 0; k < 60; k++) foreach (var l in lines) { var b = Encoding.UTF8.GetBytes(l); ms.WriteByte(0x04); ms.WriteByte((byte)(b.Length + 1)); ms.Write(b); ms.Write(new byte[] { 0, 0, 0 }); }
            return ms.ToArray();
        }
        var lua = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/Luac", Lua53(), false) }, every, false);
        Program.Check(Lines(lua), "compiled Lua 5.3: its constants' strings are read", lua.Describe() + " | " + string.Join(" / ", lua.Strings.Select(s => s.How)));
    }

    /// <summary>
    /// The layers a game may put on its sheet of texts, alone and stacked (2026-11-22: a whole dialogue sat in a binary container
    /// of UTF-16 strings, each preceded by its length in bytes, which every reader took for binary). Invented lines, invented key.
    /// </summary>
    private static void LayeredBlobs(string key, List<string> literals)
    {
        Program.Section("Binary containers of strings, and every layer on top of one");

        string[] lines = { "Are you listening to the invented captain?", "The invented door is locked.", "Une ligne inventée, en français.", "발명된 문장입니다." };

        // the shape seen in the game: a count, then [int32 bytes][UTF-16] strings between integers
        byte[] Utf16Container()
        {
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            w.Write(lines.Length * 3);
            int n = 0;
            foreach (var line in lines.Concat(lines).Concat(lines))
            {
                w.Write(n++); w.Write(1234567); w.Write(0.5f);
                var bytes = Encoding.Unicode.GetBytes(line);
                w.Write(bytes.Length); w.Write(bytes);
            }
            return ms.ToArray();
        }
        // .NET's BinaryWriter: a 7-bit encoded length, then UTF-8
        byte[] WriterContainer(int times = 1)
        {
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms, Encoding.UTF8);
            int n = 0;
            for (int k = 0; k < times; k++)
                foreach (var line in lines) { w.Write(n++); w.Write(line); w.Write(3.25); }
            return ms.ToArray();
        }
        byte[] Gzip(byte[] b) { using var ms = new MemoryStream(); using (var g = new System.IO.Compression.GZipStream(ms, System.IO.Compression.CompressionLevel.Optimal, true)) g.Write(b); return ms.ToArray(); }
        byte[] Zlib(byte[] b) { using var ms = new MemoryStream(); using (var z = new System.IO.Compression.ZLibStream(ms, System.IO.Compression.CompressionLevel.Optimal, true)) z.Write(b); return ms.ToArray(); }
        byte[] AesEcb(byte[] b) { using var a = Aes.Create(); a.Key = Encoding.UTF8.GetBytes(key); return a.EncryptEcb(b, PaddingMode.PKCS7); }
        byte[] AesCbc(byte[] b) { using var a = Aes.Create(); a.Key = Encoding.UTF8.GetBytes(key); return a.EncryptCbc(b, new byte[16], PaddingMode.PKCS7); }
        bool AllLines(DecipherResult r) => r.Strings.Count == 1 && lines.All(l => r.Strings[0].Strings.Any(s => s.Text == l));

        var plain16 = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/Xls", Utf16Container(), false) }, literals, false);
        Program.Check(AllLines(plain16) && plain16.Strings[0].How == "UTF-16, length in bytes (32-bit)" && plain16.Unread.Count == 0,
            "a container of UTF-16 strings, each after its length in bytes, is read string by string", plain16.Describe());

        var writer = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/Data", WriterContainer(300), false) }, literals, false);
        Program.Check(AllLines(writer) && writer.Strings[0].How == "UTF-8, 7-bit encoded length" && writer.Strings[0].Strings.Count == 300 * lines.Length,
            "a BinaryWriter container (7-bit length, UTF-8) is read in its own shape", writer.Describe() + " | " + string.Join(" / ", writer.Strings.Select(s => s.How)));

        // twelve strings: the zero byte before each one-byte length also reads as a big-endian 16-bit length — the same strings
        var small = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/Small", WriterContainer(3), false) }, literals, false);
        Program.Check(AllLines(small), "a small BinaryWriter container still gives every line, whichever shape reads them",
            small.Describe() + " | " + string.Join(" / ", small.Strings.Select(s => s.How)));

        // four strings: no more than chance's floor allows — not taken for a container, and said with its size
        var tiny = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/Tiny", WriterContainer(1), false) }, literals, false);
        Program.Check(tiny.Strings.Count == 0 && tiny.Unread.Count == 1, "a blob of four strings is not read as a container (one string is never evidence): unread, said", tiny.Describe());

        var ecbContainer = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/Sheet", AesEcb(Utf16Container()), false) }, literals, true);
        Program.Check(AllLines(ecbContainer) && ecbContainer.Deciphered == 1 && ecbContainer.Strings[0].How.StartsWith("AES ECB → UTF-16", StringComparison.Ordinal),
            "a container CIPHERED with a key of the code opens and is read (the plaintext is binary, not text)", ecbContainer.Describe());

        var cbcGzip = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/Sheet", AesCbc(Gzip(WriterContainer(3))), false) }, literals, true);
        Program.Check(AllLines(cbcGzip) && cbcGzip.Strings[0].How.StartsWith("AES CBC → gzip → UTF-8", StringComparison.Ordinal),
            "a container gzipped then ciphered (CBC, zero IV) opens through both layers", cbcGzip.Describe());

        var b64Ecb = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/Sheet", Encoding.ASCII.GetBytes(Convert.ToBase64String(AesEcb(Utf16Container()))), true) }, literals, true);
        Program.Check(AllLines(b64Ecb) && b64Ecb.Strings[0].How.StartsWith("base64 → AES ECB → UTF-16", StringComparison.Ordinal),
            "base64 of a ciphered container: three layers peeled", b64Ecb.Describe());

        string sheet = string.Join("\n", lines);
        var gz = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/Gz", Gzip(Encoding.UTF8.GetBytes(sheet)), false) }, literals, false);
        Program.Check(gz.Texts.SingleOrDefault()?.Text == sheet, "a gzipped text with no cipher is opened", gz.Describe());

        var zl = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/Zl", Zlib(Encoding.UTF8.GetBytes(sheet)), false) }, literals, false);
        Program.Check(zl.Texts.SingleOrDefault()?.Text == sheet, "a zlib text is opened", zl.Describe());

        var u16 = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/U16", Encoding.Unicode.GetBytes(sheet), false) }, literals, false);
        Program.Check(u16.Texts.SingleOrDefault()?.Text == sheet, "UTF-16 text with no byte order mark is read as text", u16.Describe());

        var b64Gzip = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/B", Encoding.ASCII.GetBytes(Convert.ToBase64String(Gzip(Encoding.UTF8.GetBytes(sheet)))), true) }, literals, false);
        Program.Check(b64Gzip.Texts.SingleOrDefault()?.Text == sheet, "base64 of a gzipped text: both layers peeled", b64Gzip.Describe());

        var random = new byte[1 << 20];
        new Random(7).NextBytes(random);
        var noise = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/Noise", random, false) }, literals, true);
        Program.Check(noise.Strings.Count == 0 && noise.Texts.Count == 0 && noise.Unread.SequenceEqual(new[] { "textasset:a/Noise" })
                      && noise.UnreadLengths["textasset:a/Noise"] == random.Length,
            "a megabyte of random bytes gives no container (chance alone holds ~1 900 one-byte-length \"strings\"): unread, its size said", noise.Describe());

        // a real container drowned in random bytes still stands out: the strings are far more than chance gives
        var mixed = new byte[random.Length + Utf16Container().Length * 200];
        Buffer.BlockCopy(random, 0, mixed, 0, random.Length);
        for (int k = 0; k < 200; k++) Buffer.BlockCopy(Utf16Container(), 0, mixed, random.Length + k * Utf16Container().Length, Utf16Container().Length);
        // a sheet written COLUMN by column: its keys, then its first language, then its second — empty cells are a length of 0
        byte[] ColumnSheet(int rows)
        {
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            void Str(string v) { var bytes = Encoding.Unicode.GetBytes(v); w.Write(bytes.Length); w.Write(bytes); }
            w.Write(3); w.Write(rows);   // the sheet's own header: columns, rows
            for (int r = 0; r < rows; r++) Str($"talk_{r:D5}");
            w.Write(77);                 // between two columns, whatever the serializer writes
            for (int r = 0; r < rows; r++) Str($"발명된 대사 {r}번");
            w.Write(78);
            for (int r = 0; r < rows; r++) { if (r % 7 == 3) w.Write(0); else Str($"Invented line number {r}, spoken aloud."); }
            return ms.ToArray();
        }
        var sheet3 = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/Sheet3", ColumnSheet(40), false) }, literals, false).Strings.Single();
        var english = sheet3.Columns.Where(c => c.Strings.Any(s => s.Text.StartsWith("Invented line", StringComparison.Ordinal))).ToList();
        Program.Check(sheet3.Columns.Count == 3 && english.Count == 1 && english[0].Strings.All(s => s.Text.StartsWith("Invented line", StringComparison.Ordinal))
                      && english[0].Strings.Count == 40 - Enumerable.Range(0, 40).Count(r => r % 7 == 3)
                      && sheet3.Columns.All(c => c.Name.StartsWith("column ", StringComparison.Ordinal)),
            "a sheet written column by column is cut into its columns, an empty cell keeping its column whole: keys, one language, the other",
            string.Join(" / ", sheet3.Columns.Select(c => $"{c.Name}: {c.Strings.Count}")));

        // a stream of records: [id][key][a float, a count][text] — each field known by what comes before it
        byte[] Records(int count)
        {
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            void Str(string v) { var bytes = Encoding.Unicode.GetBytes(v); w.Write(bytes.Length); w.Write(bytes); }
            for (int r = 0; r < count; r++) { w.Write(r); Str($"Cmd_Say{r % 5}"); w.Write(0.5f); w.Write(r * 3); Str($"Invented record {r} has its own words."); }
            return ms.ToArray();
        }
        var stream = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/Records", Records(60), false) }, literals, false).Strings.Single();
        var spoken = stream.Columns.Where(c => c.Strings.Any(s => s.Text.StartsWith("Invented record", StringComparison.Ordinal))).ToList();
        Program.Check(spoken.Count == 1 && spoken[0].Strings.Count == 60 && spoken[0].Strings.All(s => s.Text.StartsWith("Invented record", StringComparison.Ordinal))
                      && stream.Columns.Count == 2,
            "a stream of records is cut by what comes before each string: the commands apart from the words",
            string.Join(" / ", stream.Columns.Select(c => $"{c.Name}: {c.Strings.Count}")));

        Ciphers(lines, Utf16Container, WriterContainer);
        MaskedAndLoose(Utf16Container);
        StructuredAndCompressed();

        var drowned = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/Mixed", mixed, false) }, literals, false);
        Program.Check(drowned.Strings.Count == 1 && drowned.Strings[0].How == "UTF-16, length in bytes (32-bit)" && drowned.Strings[0].Strings.Count >= 200 * lines.Length,
            "a container after random bytes is still read, in its own shape", drowned.Describe());
    }
}

/// <summary>The mark ConfuserEx leaves in what it processed — defined here so that this assembly carries it (InventoryReadingChecks.Obfuscation).</summary>
[AttributeUsage(AttributeTargets.Assembly)]
internal sealed class ConfusedByAttribute : Attribute { }

/// <summary>A key derivation with a count of its own, for InventoryReadingChecks.Obfuscation to find in this assembly's code. Never called.</summary>
internal static class DerivationFixture
{
    internal static object Derive() => new System.Security.Cryptography.Rfc2898DeriveBytes("an invented password", new byte[8], 12345, System.Security.Cryptography.HashAlgorithmName.SHA256);
}
