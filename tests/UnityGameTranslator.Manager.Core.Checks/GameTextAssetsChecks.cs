using System.Text;
using UnityGameTranslator.Common.UnityFiles;
using UnityGameTranslator.Manager.Core.GameFiles;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>
/// The TextAssets of a game, read with `common`'s own readers — on files BUILT here, byte by byte.
///
/// 🔴 **What these hold.** The reader is proved against the prototype's inventory on real games (a
/// bench outside the repository, machine-local); these checks hold what the bench cannot keep
/// in the repository: the rules of what a TextAsset IS (text, base64, binary, nothing), the walk's
/// order and the version it keeps, and above all that an empty list never stands for three
/// things — a file this reader refuses is NAMED, with its reason.
///
/// ⚠ No game is read. A serialized file (format 22) and two bundles (uncompressed, LZ4) are written
/// in memory and put in a temporary folder.
/// </summary>
internal static class GameTextAssetsChecks
{
    // ---------------------------------------------------------------- building files

    private static byte[] Padded(byte[] bytes)
    {
        var o = new MemoryStream();
        var w = new BinaryWriter(o);
        w.Write(bytes.Length);
        w.Write(bytes);
        while (o.Length % 4 != 0) w.Write((byte)0);
        return o.ToArray();
    }

    /// <summary>A TextAsset's data: m_Name then m_Script, each a length, its bytes, a pad to four.</summary>
    private static byte[] TextAsset(string name, byte[] script, byte[]? trailing = null)
    {
        var o = new MemoryStream();
        o.Write(Padded(Encoding.UTF8.GetBytes(name)));
        o.Write(Padded(script));
        if (trailing is not null) o.Write(trailing);
        return o.ToArray();
    }

    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    /// <summary>A serialized file of format 22, no type tree, one object per entry, all of the given class.</summary>
    private static byte[] Serialized(IReadOnlyList<(long PathId, byte[] Data)> objects, string version = "2021.3.27f1",
                                     int classId = GameTextAssets.ClassId, long sizeOverride = -1) =>
        Serialized(objects.Select(o => (o.PathId, o.Data, classId)).ToList(), version, sizeOverride, null);

    /// <summary>The same, with a class per object and the files this one points into (a reference's file id N is entry N - 1).</summary>
    internal static byte[] Serialized(IReadOnlyList<(long PathId, byte[] Data, int ClassId)> objects, string version, long sizeOverride,
                                      IReadOnlyList<string>? externals)
    {
        var classes = objects.Select(o => o.ClassId).Distinct().ToList();
        var data = new MemoryStream();
        var starts = new List<long>();
        foreach (var (_, d, _) in objects)
        {
            while (data.Length % 8 != 0) data.WriteByte(0);
            starts.Add(data.Length);
            data.Write(d);
        }

        var meta = new MemoryStream();
        var m = new BinaryWriter(meta);
        m.Write(Encoding.ASCII.GetBytes(version + "\0"));
        m.Write(19);          // platform
        m.Write((byte)0);     // no type trees
        m.Write(classes.Count);
        foreach (int classId in classes)
        {
            m.Write(classId);
            m.Write((byte)0);     // not stripped
            m.Write((short)-1);   // no script
            if (classId == 114) m.Write(new byte[16]);   // the script id of a MonoBehaviour's type
            m.Write(new byte[16]);
        }
        m.Write(objects.Count);
        const int headerSize = 48;
        while ((headerSize + meta.Length) % 4 != 0) m.Write((byte)0);
        for (int i = 0; i < objects.Count; i++)
        {
            m.Write(objects[i].PathId);
            m.Write(starts[i]);
            m.Write((uint)(sizeOverride >= 0 ? sizeOverride : objects[i].Data.Length));
            m.Write(classes.IndexOf(objects[i].ClassId));   // type index
        }
        m.Write(0);           // script types
        m.Write(externals?.Count ?? 0);
        foreach (var external in externals ?? new List<string>())
        {
            m.Write((byte)0);                // its empty string
            m.Write(new byte[16]);
            m.Write(0);
            m.Write(Encoding.ASCII.GetBytes(external + "\0"));
        }
        m.Write(0); m.Write((byte)0);   // reference types, user information
        var metaBytes = meta.ToArray();

        long dataOffset = (headerSize + metaBytes.Length + 15) / 16 * 16;
        var file = new MemoryStream();
        var f = new BinaryWriter(file);
        void Big32(uint v) { f.Write((byte)(v >> 24)); f.Write((byte)(v >> 16)); f.Write((byte)(v >> 8)); f.Write((byte)v); }
        void Big64(ulong v) { Big32((uint)(v >> 32)); Big32((uint)v); }
        Big32(0); Big32(0); Big32(22); Big32(0);
        f.Write((byte)0); f.Write(new byte[3]);
        Big32((uint)metaBytes.Length); Big64((ulong)(dataOffset + data.Length)); Big64((ulong)dataOffset); Big64(0);
        f.Write(metaBytes);
        while (file.Length < dataOffset) f.Write((byte)0);
        f.Write(data.ToArray());
        return file.ToArray();
    }

    private static byte[] Lz4Literals(byte[] input)
    {
        // An LZ4 block of one sequence that is only literals: valid, and the simplest the decoder takes.
        var o = new MemoryStream();
        int n = input.Length;
        o.WriteByte((byte)(Math.Min(n, 15) << 4));
        if (n >= 15)
        {
            int rest = n - 15;
            while (rest >= 255) { o.WriteByte(255); rest -= 255; }
            o.WriteByte((byte)rest);
        }
        o.Write(input);
        return o.ToArray();
    }

    /// <summary>A UnityFS bundle (format 6) with one serialized file in one block: compression 0 (none) or 2 (LZ4).</summary>
    internal static byte[] Bundle(byte[] serialized, string entryName, int compression, string engine = "2021.3.27f1")
    {
        byte[] block = compression == 2 ? Lz4Literals(serialized) : serialized;

        var info = new MemoryStream();
        var w = new BinaryWriter(info);
        void Big32(uint v) { w.Write((byte)(v >> 24)); w.Write((byte)(v >> 16)); w.Write((byte)(v >> 8)); w.Write((byte)v); }
        void Big64(ulong v) { Big32((uint)(v >> 32)); Big32((uint)v); }
        void Big16(ushort v) { w.Write((byte)(v >> 8)); w.Write((byte)v); }
        w.Write(new byte[16]);                  // hash
        Big32(1);                               // one block
        Big32((uint)serialized.Length); Big32((uint)block.Length); Big16((ushort)compression);
        Big32(1);                               // one node
        Big64(0); Big64((ulong)serialized.Length); Big32(4);
        w.Write(Encoding.UTF8.GetBytes(entryName + "\0"));
        var infoBytes = info.ToArray();

        var file = new MemoryStream();
        var f = new BinaryWriter(file);
        void FBig32(uint v) { f.Write((byte)(v >> 24)); f.Write((byte)(v >> 16)); f.Write((byte)(v >> 8)); f.Write((byte)v); }
        f.Write(Encoding.ASCII.GetBytes("UnityFS\0"));
        FBig32(6);
        f.Write(Encoding.ASCII.GetBytes("5.x.x\0"));
        f.Write(Encoding.ASCII.GetBytes(engine + "\0"));
        long sizeAt = file.Length;
        f.Write(new byte[8]);                   // size, patched below
        FBig32((uint)infoBytes.Length); FBig32((uint)infoBytes.Length); FBig32(0);   // block table: not compressed
        f.Write(infoBytes);
        f.Write(block);
        var bytes = file.ToArray();
        var size = BitConverter.GetBytes((long)bytes.Length);
        Array.Reverse(size);
        Array.Copy(size, 0, bytes, sizeAt, 8);
        return bytes;
    }

    private static string Folder() => Path.Combine(Path.GetTempPath(), "ugt-check-textassets-" + Guid.NewGuid().ToString("N"));

    private static void Put(string folder, string relative, byte[] bytes)
    {
        var path = Path.Combine(folder, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }

    // ---------------------------------------------------------------- checks

    public static void WhatATextAssetIs()
    {
        Program.Section("TextAssets: what bytes are text");

        TextAssetKind K(byte[] b, out string? t) => GameTextAssets.Decide(b, out t);

        Program.Check(K(Utf8("Press START"), out var plain) == TextAssetKind.Text && plain == "Press START", "plain text is text", "what the smart reads");
        Program.Check(K(Array.Empty<byte>(), out _) == TextAssetKind.Empty, "no byte is empty", "neither text nor binary");
        Program.Check(K(new byte[] { 0x50, 0x4B, 0x00, 0x01, 0x02 }, out var bin) == TextAssetKind.Binary && bin is null, "a zero byte makes it binary", "an archive or a cipher, never read as text");
        var utf16 = new byte[] { 0xFF, 0xFE }.Concat(Encoding.Unicode.GetBytes("Hi there")).ToArray();
        Program.Check(K(utf16, out var u16) == TextAssetKind.Text && u16 == "Hi there", "UTF-16 with its mark is text, zero bytes and all", "a game may ship its tables so");
        var bom = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Utf8("Menu")).ToArray();
        Program.Check(K(bom, out var u8) == TextAssetKind.Text && u8 == "Menu", "a UTF-8 mark is not part of the text", "the first key would differ by an invisible character");
        Program.Check(K(Utf8("QUJDREVGR0hJSktMTU5PUFFSU1RVVldY"), out var b64) == TextAssetKind.Base64 && b64 == "QUJDREVGR0hJSktMTU5PUFFSU1RVVldY",
            "a text that is base64 whole is named so, kept as written", "it may be decoded later; never silently");
        Program.Check(K(Utf8("{ }"), out _) == TextAssetKind.NoText && K(Utf8("3.3.6"), out _) == TextAssetKind.NoText,
            "text with no letter is not a text a player reads — and is named, not dropped", "an empty list cannot hide it");
        Program.Check(K(new byte[] { 0x41, 0xFF, 0xFE, 0x42 }, out _) == TextAssetKind.NoText,
            "bytes that are not UTF-8 become a replacement character: not text", "the same rule as the inventory");
    }

    public static void ReadFromFiles()
    {
        Program.Section("TextAssets: read from files built here");

        string folder = Folder();
        try
        {
            var objects = new List<(long, byte[])>
            {
                (11, TextAsset("Menu", Utf8("Start\nOptions"))),
                (12, TextAsset("Table", new byte[] { 1, 0, 2, 0 })),
                (13, TextAsset("Menu", Utf8("Quit"))),                 // the same name twice
                (14, TextAsset("Nothing", Array.Empty<byte>())),
            };
            var serialized = Serialized(objects);
            Put(folder, "sub/level1", Serialized(new List<(long, byte[])> { (5, TextAsset("Second", Utf8("after"))) }));   // sorts after "level0"
            Put(folder, "level0", serialized);
            Put(folder, "b.bundle", Bundle(Serialized(new List<(long, byte[])> { (21, TextAsset("InBundle", Utf8("packed text"))) }), "CAB-aaaa", 0));
            Put(folder, "c.bundle", Bundle(Serialized(new List<(long, byte[])> { (31, TextAsset("InLz4", Utf8("compressed text, longer than fifteen bytes of literals"))) }), "CAB-bbbb", 2));
            Put(folder, "readme.txt", Utf8("not a Unity file"));

            var read = GameTextAssets.Read(folder, "2021.3.27f1");

            Program.Check(read.Verdict == ReadVerdict.Read && read.NotRead.Count == 0, "read, nothing refused", read.Describe());
            Program.Check(read.Objects.Count == 7, "every TextAsset is read, whatever it became", $"{read.Objects.Count} of 7");
            Program.Check(read.Objects.Select(o => o.Where).SequenceEqual(new[] { "b.bundle/CAB-aaaa", "c.bundle/CAB-bbbb", "level0", "level0", "level0", "level0", "sub/level1" }),
                "files in the order a game's files are met (a folder's files by name without case, then its subfolders), bundles by their entry", "one stated order, the same on every system");
            var level0 = read.Objects.Where(o => o.File == "level0").ToList();
            Program.Check(level0.Select(o => o.PathId).SequenceEqual(new long[] { 11, 12, 13, 14 }) && level0.Select(o => o.Name).SequenceEqual(new[] { "Menu", "Table", "Menu", "Nothing" }),
                "path ids and names, repeated names kept apart by the path id", "the name alone is not an identity");
            Program.Check(level0.Select(o => o.Kind).SequenceEqual(new[] { TextAssetKind.Text, TextAssetKind.Binary, TextAssetKind.Text, TextAssetKind.Empty }),
                "each is told what it is", "text, binary, text, empty");
            Program.Check(level0[0].Text == "Start\nOptions" && level0[1].Text is null, "the text is given, a binary has none", "no guess at what it holds");
            Program.Check(read.Objects.Single(o => o.Name == "InBundle").Text == "packed text" && read.Objects.Single(o => o.Name == "InLz4").Text == "compressed text, longer than fifteen bytes of literals",
                "an uncompressed bundle and an LZ4 bundle give their TextAssets", "Addressables bundles hold most of some games' texts");
            Program.Check(read.Walk.FilesSeen == 5 && read.Walk.NotUnityData == 1 && read.Walk.SerializedFilesRead == 4,
                "files are counted: seen, not Unity data, serialized read", $"{read.Walk.FilesSeen} / {read.Walk.NotUnityData} / {read.Walk.SerializedFilesRead}");
            Program.Check(read.NotTextAsStored == 1, "not text as stored counts binary and base64", "the inventory's own count");
        }
        finally { Directory.Delete(folder, true); }
    }

    public static void ARefusalIsNamed()
    {
        Program.Section("TextAssets: what cannot be read is named, never an empty list");

        // 1. Nothing to read: a Unity file with no TextAsset in it.
        string empty = Folder();
        try
        {
            Put(empty, "level0", Serialized(new List<(long, byte[])>()));
            var r = GameTextAssets.Read(empty, "2021.3.27f1");
            Program.Check(r.Verdict == ReadVerdict.NothingToRead && r.NotRead.Count == 0 && r.Walk.SerializedFilesRead == 1,
                "a Unity file with no TextAsset says: nothing to read", r.Describe());
        }
        finally { Directory.Delete(empty, true); }

        // 2. Could not read: the only Unity file is an older web bundle.
        string web = Folder();
        try
        {
            Put(web, "old.unity3d", Encoding.ASCII.GetBytes("UnityWeb\0" + new string('x', 200)));
            var r = GameTextAssets.Read(web, "2021.3.27f1");
            Program.Check(r.Verdict == ReadVerdict.NotRead && r.NotRead.Count == 1 && r.NotRead[0].File == "old.unity3d" && r.NotRead[0].Reason.Contains("UnityWeb"),
                "an older web bundle is refused BY NAME, and the verdict is not 'nothing to read'", r.Describe());
        }
        finally { Directory.Delete(web, true); }

        // 3. Read in part: a good file, and a bundle whose block table lies about the file.
        string part = Folder();
        try
        {
            Put(part, "level0", Serialized(new List<(long, byte[])> { (1, TextAsset("Good", Utf8("fine text"))) }));
            var bundle = Bundle(Serialized(new List<(long, byte[])> { (2, TextAsset("Lost", Utf8("never seen"))) }), "CAB-x", 0);
            Put(part, "broken.bundle", bundle.Take(bundle.Length - 40).ToArray());
            var r = GameTextAssets.Read(part, "2021.3.27f1");
            Program.Check(r.Verdict == ReadVerdict.ReadInPart && r.Objects.Count == 1 && r.NotRead.Count == 1 && r.NotRead[0].File == "broken.bundle" && r.NotRead[0].Reason.Length > 0,
                "a truncated bundle is named with its reason while the rest is read", r.Describe() + " | " + string.Join(" ; ", r.NotRead));
        }
        finally { Directory.Delete(part, true); }

        // 4. An object that lies outside its file: refused with its path id; its neighbours are read.
        string outside = Folder();
        try
        {
            var good = Serialized(new List<(long, byte[])> { (1, TextAsset("A", Utf8("alpha"))), (2, TextAsset("B", Utf8("beta"))) });
            Put(outside, "level0", good);
            Put(outside, "level1", Serialized(new List<(long, byte[])> { (9, TextAsset("C", Utf8("gamma"))) }, sizeOverride: 1 << 20));
            var r = GameTextAssets.Read(outside, "2021.3.27f1");
            Program.Check(r.Verdict == ReadVerdict.ReadInPart && r.Objects.Count == 2 && r.NotRead.Any(n => n.File == "level1"),
                "an object lying outside its file is refused with its file named", string.Join(" ; ", r.NotRead));
        }
        finally { Directory.Delete(outside, true); }

        // 6. A serialized file cut short (a failed copy) is NAMED, not counted as "not Unity data".
        string cut = Folder();
        try
        {
            var whole = Serialized(new List<(long, byte[])> { (1, TextAsset("Lost", Utf8("cut off"))) });
            Put(cut, "level0", whole.Take(whole.Length - 8).ToArray());
            Put(cut, "level1", Serialized(new List<(long, byte[])> { (2, TextAsset("Kept", Utf8("whole"))) }));
            Put(cut, "readme.txt", Utf8("not a Unity file at all"));
            var r = GameTextAssets.Read(cut, "2021.3.27f1");
            Program.Check(r.Verdict == ReadVerdict.ReadInPart && r.Objects.Count == 1 && r.NotRead.Count == 1 && r.NotRead[0].File == "level0"
                          && r.NotRead[0].Reason.Contains("says") && r.Walk.NotUnityData == 1,
                "a truncated serialized file is named with what disagrees; a text file is only counted", string.Join(" ; ", r.NotRead));
        }
        finally { Directory.Delete(cut, true); }

        // 5. The layout is checked, not assumed: bytes after m_Script (another layout) refuse THAT object only.
        string layout = Folder();
        try
        {
            Put(layout, "level0", Serialized(new List<(long, byte[])>
            {
                (1, TextAsset("Fine", Utf8("one"))),
                (2, TextAsset("Longer", Utf8("two"), trailing: new byte[] { 9, 9, 9, 9 })),
                (3, TextAsset("AlsoFine", Utf8("three"))),
            }));
            var r = GameTextAssets.Read(layout, "2021.3.27f1");
            Program.Check(r.Objects.Count == 2 && r.NotRead.Count == 1 && r.NotRead[0].PathId == 2 && r.NotRead[0].Reason.Contains("layout"),
                "an object longer than the layout is refused by path id, the others read", string.Join(" ; ", r.NotRead));
        }
        finally { Directory.Delete(layout, true); }
    }

    public static void TheWalkKeepsTheFilesVersion()
    {
        Program.Section("The walk: the version kept for each file");

        string folder = Folder();
        try
        {
            ulong seen2021 = 0, seenNone = 0, seenBundle = 0;
            Put(folder, "a_level", Serialized(new List<(long, byte[])> { (1, TextAsset("A", Utf8("a"))) }, version: "2021.3.27f1"));
            Put(folder, "b_level", Serialized(new List<(long, byte[])> { (1, TextAsset("B", Utf8("b"))) }, version: "0.0.0"));
            Put(folder, "c.bundle", Bundle(Serialized(new List<(long, byte[])> { (1, TextAsset("C", Utf8("c"))) }, version: "0.0.0"), "CAB-c", 0, engine: "2019.4.1f1"));
            var result = DataFolderWalk.Run(folder, GameTextAssets.ClassId, "2018.4.0f1", o =>
            {
                if (o.File == "a_level") seen2021 = o.VersionKey;
                else if (o.File == "b_level") seenNone = o.VersionKey;
                else seenBundle = o.VersionKey;
            });

            Program.Check(seen2021 == UnityVersions.Key("2021.3.27f1"), "a file that names its version keeps it", UnityVersions.Text(seen2021));
            Program.Check(seenBundle == UnityVersions.Key("2019.4.1f1"), "a file inside a bundle that names none takes the bundle's", UnityVersions.Text(seenBundle));
            Program.Check(seenNone == UnityVersions.Key("2018.4.0f1") && result.FallbackVersion == UnityVersions.Key("2018.4.0f1"),
                "a file that names none takes the one given", UnityVersions.Text(seenNone));
        }
        finally { Directory.Delete(folder, true); }

        // With none given, the game's main file decides.
        string main = Folder();
        try
        {
            Put(main, "globalgamemanagers", Serialized(new List<(long, byte[])>(), version: "2022.3.16f1"));
            Put(main, "level0", Serialized(new List<(long, byte[])> { (1, TextAsset("A", Utf8("a"))) }, version: "0.0.0"));
            ulong got = 0;
            DataFolderWalk.Run(main, GameTextAssets.ClassId, null, o => got = o.VersionKey);
            Program.Check(got == UnityVersions.Key("2022.3.16f1"), "with none given, globalgamemanagers names the game's version", UnityVersions.Text(got));
        }
        finally { Directory.Delete(main, true); }
    }
}
