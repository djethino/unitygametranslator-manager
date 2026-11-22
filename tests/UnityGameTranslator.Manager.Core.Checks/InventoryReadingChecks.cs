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
            w.Write(lines.Length);
            int n = 0;
            foreach (var line in lines)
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

        // four strings only: the zero byte before each one-byte length also reads as a big-endian 16-bit length — the same strings
        var small = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/Small", WriterContainer(), false) }, literals, false);
        Program.Check(AllLines(small), "a small BinaryWriter container still gives every line, whichever shape reads them",
            small.Describe() + " | " + string.Join(" / ", small.Strings.Select(s => s.How)));

        var ecbContainer = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/Sheet", AesEcb(Utf16Container()), false) }, literals, true);
        Program.Check(AllLines(ecbContainer) && ecbContainer.Deciphered == 1 && ecbContainer.Strings[0].How.StartsWith("AES ECB → UTF-16", StringComparison.Ordinal),
            "a container CIPHERED with a key of the code opens and is read (the plaintext is binary, not text)", ecbContainer.Describe());

        var cbcGzip = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/Sheet", AesCbc(Gzip(WriterContainer())), false) }, literals, true);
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

        var drowned = TextDeciphering.Run(new[] { new UnreadAsset("textasset:a/Mixed", mixed, false) }, literals, false);
        Program.Check(drowned.Strings.Count == 1 && drowned.Strings[0].How == "UTF-16, length in bytes (32-bit)" && drowned.Strings[0].Strings.Count >= 200 * lines.Length,
            "a container after random bytes is still read, in its own shape", drowned.Describe());
    }
}
