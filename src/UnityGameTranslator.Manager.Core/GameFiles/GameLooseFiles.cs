using System.IO.Compression;

namespace UnityGameTranslator.Manager.Core.GameFiles;

/// <summary>A text found in a file beside the game's data, or inside a zip there.</summary>
/// <param name="Id">`file:&lt;path&gt;` or `zip:&lt;path&gt;/&lt;entry name&gt;`, paths under the folder read, with '/'.</param>
public sealed record LooseText(string Id, string Text);

/// <summary>The files beside a game's data (StreamingAssets), read as text, with everything not read said.</summary>
public sealed class LooseFilesReading
{
    internal LooseFilesReading(IReadOnlyList<LooseText> texts, int filesSeen, int unityFiles, int notText, int zipEntriesNotText,
                               IReadOnlyList<string> notRead, IReadOnlyList<UnreadAsset>? binaries = null)
    {
        Texts = texts;
        Binaries = binaries ?? Array.Empty<UnreadAsset>();
        FilesSeen = filesSeen;
        UnityFiles = unityFiles;
        NotText = notText;
        ZipEntriesNotText = zipEntriesNotText;
        NotRead = notRead;
    }

    /// <summary>
    /// The files that are not text and not a known picture, sound, video, font or program (<see cref="FileSignatures"/>): a game's
    /// own data — a sheet of texts in binary, ciphered, compressed — handed to the peeling (<see cref="TextDeciphering"/>), as the
    /// TextAssets are (2026-11-22).
    /// </summary>
    public IReadOnlyList<UnreadAsset> Binaries { get; }

    /// <summary>Every text read, in the order of the files (a folder's files by name without case, then its subfolders: <see cref="GameFileOrder"/>), a zip's entries in the archive's order.</summary>
    public IReadOnlyList<LooseText> Texts { get; }

    public int FilesSeen { get; }

    /// <summary>Files that start with "Unity": a bundle or a serialized file, read by the walk of the data folder.</summary>
    public int UnityFiles { get; }

    /// <summary>Files that are not text and are a known picture, sound, video, font or program, or too large to hold: counted, not named — a game holds thousands.</summary>
    public int NotText { get; }

    /// <summary>The same for the entries of zips.</summary>
    public int ZipEntriesNotText { get; }

    /// <summary>Each file, zip or entry this reader refused, with why — by a rule said in the reason, never dropped.</summary>
    public IReadOnlyList<string> NotRead { get; }

    public ReadVerdict Verdict =>
        Texts.Count > 0 ? (NotRead.Count == 0 ? ReadVerdict.Read : ReadVerdict.ReadInPart)
        : NotRead.Count > 0 ? ReadVerdict.NotRead
        : ReadVerdict.NothingToRead;
}

/// <summary>
/// Reads, as text, the files beside a game's data: any file whose CONTENT is text, whatever its extension, and the
/// text entries of the zips. A file that starts with "Unity" is a Unity file (the data walk reads it); one that
/// starts with "PK" is a zip.
///
/// 🔴 A zip is an untrusted input. Entries are read in memory only — nothing is extracted to disk — and an entry's
/// name is only a name: it goes into the id, never into a path. The size of what is read is bounded by what the machine
/// can hold, not by a constant — and by ONE rule: what does not fit in the memory left is refused and named. A text
/// is held as the bytes it was read from and the string decoded from them (two bytes a character, never more
/// characters than bytes), so it costs at most <see cref="HeldPerByte"/> bytes of memory for each byte of the file;
/// that must fit in what is left, for one text and for all the entries of one zip together (the inventory keeps them
/// all). What a header declares is checked against what is really read: an entry that holds more or less than it says
/// is refused, named.
///
/// Port of the prototype's `Inventory.ReadLooseFiles`; same texts on the test games (the comparison bench holds it).
/// </summary>
public static class GameLooseFiles
{
    /// <summary>Bytes of memory held for each byte of a text file: the bytes read (1) and the string made of them (2 at most).</summary>
    public const int HeldPerByte = 3;

    /// <summary>The most bytes of text — one file, or all the entries of one zip — that <paramref name="availableBytes"/> of memory can hold.</summary>
    public static long MostBytes(long availableBytes) => availableBytes / HeldPerByte;

    /// <param name="folder">The StreamingAssets folder; absent means nothing to read.</param>
    /// <param name="availableBytes">The memory left to hold texts in (<see cref="GameInventory.MemoryLeft"/>).</param>
    public static LooseFilesReading Read(string folder, long availableBytes)
    {
        var texts = new List<LooseText>();
        var notRead = new List<string>();
        var binaries = new List<UnreadAsset>();
        long heldLeft = availableBytes / 2;   // the binaries held together for the peeling: half the memory left, for all of them
        if (!Directory.Exists(folder)) return new LooseFilesReading(texts, 0, 0, 0, 0, notRead);

        var files = GameFileOrder.Files(folder).ToArray();
        int unity = 0, notText = 0, zipNotText = 0;

        foreach (var path in files)
        {
            string rel = Path.GetRelativePath(folder, path).Replace('\\', '/');
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                string head = Head(stream);
                if (head.StartsWith("PK", StringComparison.Ordinal)) ReadZip(stream, rel, availableBytes, texts, notRead, ref zipNotText);
                else if (head.StartsWith("Unity", StringComparison.Ordinal)) unity++;
                else
                {
                    var bytes = ReadText(stream, MostBytes(availableBytes), out string? why);
                    if (why is not null) notRead.Add($"file:{rel}: {why}");
                    else if (bytes is not null && GameTextAssets.DecodeAsText(bytes) is { Length: > 0 } text) texts.Add(new LooseText("file:" + rel, text));
                    else if (Data(stream, heldLeft) is { } data) { binaries.Add(new UnreadAsset("file:" + rel, data, false)); heldLeft -= data.Length; }
                    else notText++;
                }
            }
            catch (IOException ex) { notRead.Add($"file:{rel}: {ex.Message}"); }
            catch (UnauthorizedAccessException ex) { notRead.Add($"file:{rel}: {ex.Message}"); }
        }

        return new LooseFilesReading(texts, files.Length, unity, notText, zipNotText, notRead, binaries);
    }

    /// <summary>
    /// The bytes of a file that is not text, to be peeled — or null for a known picture, sound, video, font or program, and for a file
    /// larger than the memory left can hold (counted with the files not read).
    /// </summary>
    private static byte[]? Data(Stream stream, long heldLeft)
    {
        if (stream.Length == 0 || stream.Length > heldLeft) return null;
        var head = new byte[Math.Min(16, (int)stream.Length)];
        stream.Position = 0;
        int n = stream.Read(head, 0, head.Length);
        if (FileSignatures.KnownMedia(head.AsSpan(0, n)) is not null) return null;
        var all = new byte[stream.Length];
        stream.Position = 0;
        int at = 0, read;
        while (at < all.Length && (read = stream.Read(all, at, all.Length - at)) > 0) at += read;
        return at == all.Length ? all : null;
    }

    private static string Head(Stream stream)
    {
        var buffer = new byte[8];
        int n = stream.Read(buffer, 0, buffer.Length);
        stream.Position = 0;
        return System.Text.Encoding.ASCII.GetString(buffer, 0, n);
    }

    private static void ReadZip(Stream stream, string rel, long availableBytes, List<LooseText> texts, List<string> notRead, ref int notText)
    {
        long most = MostBytes(availableBytes), taken = 0;
        ZipArchive zip;
        try { zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true); }
        catch (InvalidDataException ex) { notRead.Add($"zip:{rel}: not a zip this reader opens ({ex.Message})"); return; }

        using (zip)
        {
            foreach (var entry in zip.Entries)
            {
                if (entry.Length == 0) continue;   // a folder, or an empty file
                string id = "zip:" + rel + "/" + entry.FullName;
                try
                {
                    if (entry.Length > most)
                    {
                        notRead.Add($"{id}: declares {entry.Length} bytes, more than the memory left can hold as text ({most} bytes)");
                        continue;
                    }
                    if (taken + entry.Length > most)
                    {
                        notRead.Add($"{id}: the entries of this zip already read, with this one, pass what the memory left can hold as text ({most} bytes); this and the entries after it are not read");
                        return;
                    }
                    taken += entry.Length;

                    using var entryStream = entry.Open();
                    var bytes = ReadText(entryStream, most, out string? why);
                    if (why is not null) { notRead.Add($"{id}: {why}"); continue; }
                    if (bytes is null) { notText++; continue; }
                    if (bytes.Length != entry.Length) { notRead.Add($"{id}: holds {bytes.Length} bytes where its header says {entry.Length}"); continue; }
                    if (GameTextAssets.DecodeAsText(bytes) is { Length: > 0 } text) texts.Add(new LooseText(id, text));
                    else notText++;
                }
                catch (InvalidDataException ex) { notRead.Add($"{id}: {ex.Message}"); }
                catch (NotSupportedException ex) { notRead.Add($"{id}: {ex.Message}"); }
            }
        }
    }

    /// <summary>
    /// The bytes of a stream when they can be text, null when a zero byte shows they are not (no UTF-16 mark): the
    /// scan stops there, so a large binary file is never held. <paramref name="refused"/> says why a text
    /// was not read, when it passes the budget.
    /// </summary>
    private static byte[]? ReadText(Stream stream, long budget, out string? refused)
    {
        refused = null;
        var memory = new MemoryStream();
        var chunk = new byte[81920];
        bool markKnown = false, utf16Mark = false;
        int n;
        while ((n = stream.Read(chunk, 0, chunk.Length)) > 0)
        {
            if (!markKnown && memory.Length + n >= 2)
            {
                var first = new byte[2];
                int have = (int)Math.Min(memory.Length, 2);
                Array.Copy(memory.GetBuffer(), first, have);
                for (int i = have; i < 2; i++) first[i] = chunk[i - have];
                utf16Mark = first[0] == 0xFF && first[1] == 0xFE || first[0] == 0xFE && first[1] == 0xFF;
                markKnown = true;
            }
            if (markKnown && !utf16Mark && Array.IndexOf(chunk, (byte)0, 0, n) >= 0) return null;
            if (memory.Length + n > budget)
            {
                refused = $"holds more than the memory left can hold as text ({budget} bytes) and shows no zero byte: not read";
                return null;
            }
            memory.Write(chunk, 0, n);
        }
        var all = memory.ToArray();
        // A byte that came before the mark could be known (a first chunk of one byte) was not scanned: the whole, once.
        if (!utf16Mark && Array.IndexOf(all, (byte)0) >= 0) return null;
        return all.Length == 0 ? null : all;
    }
}
