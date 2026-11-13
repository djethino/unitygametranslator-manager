using System.Security.Cryptography;
using System.Text;

namespace UnityGameTranslator.Manager.Core.GameFiles;

/// <summary>A TextAsset that was not text as stored, handed to the deciphering.</summary>
/// <param name="Id">The inventory id (<see cref="TextAssetRead.SourceId"/>).</param>
/// <param name="Bytes">Its bytes: null for a binary asset a block cipher cannot have written (counted, never held).</param>
public sealed record UnreadAsset(string Id, byte[]? Bytes, bool Base64);

/// <summary>A text the deciphering opened, or a base64 text that stayed as written.</summary>
public sealed record DecipheredText(string Id, string Text);

/// <summary>What the deciphering did, in numbers that name what stayed unread.</summary>
public sealed class DecipherResult
{
    internal DecipherResult(IReadOnlyList<DecipheredText> texts, IReadOnlyList<string> unread, int total, int encoded, int deciphered,
                            string? how, int base64Stayed, bool callsDecryptor)
    {
        Texts = texts;
        Unread = unread;
        Total = total;
        Encoded = encoded;
        Deciphered = deciphered;
        How = how;
        Base64Stayed = base64Stayed;
        CallsDecryptor = callsDecryptor;
    }

    /// <summary>The texts made readable, and the base64 ones nothing could open (kept as written).</summary>
    public IReadOnlyList<DecipheredText> Texts { get; }

    /// <summary>The ids that stay binary and unread: a key computed at launch, another cipher — said, never lost in silence.</summary>
    public IReadOnlyList<string> Unread { get; }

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
        + $", {Base64Stayed} base64 read by nothing (kept as written), {Unread.Count} binary unread"
        + (CallsDecryptor ? "" : "; the code calls no decryptor");
}

/// <summary>
/// Reads the TextAssets that are not text as stored, when the game's own files allow it: a game may store its sheets of
/// text ciphered, its code holding the key and the decryptor. In order:
/// ① base64 that is only an encoding: its bytes are text — taken;
/// ② a block cipher (AES), tried only when the code calls a decryptor: the keys are the code's literals — their bytes as
///    written (UTF-8, UTF-16), as base64, as hexadecimal — of 16, 24 or 32 bytes; ECB, and CBC whose IV is zero, a literal
///    of 16 bytes, or the message's first block. A key is searched on the LONGEST message, judged on blocks no IV touches,
///    and kept only when the whole message reads as clean text with a valid padding — and, when there are several
///    messages, when it reads another one too. A gzip inside is opened.
/// What stays unread is counted and said: a key computed at launch (derived, assembled, hidden) or another cipher cannot
/// be read without running the game.
///
/// 🔴 This reads the data of a game the person owns, on their machine, with a key the game's own code holds. Nothing it
/// finds — a key, a text — is written anywhere but into the result handed to the caller: never a journal, never a file.
///
/// Port of the prototype's `Inventory.Decipher`.
/// </summary>
public static class TextDeciphering
{
    /// <param name="literals">Every literal of the game's code (<see cref="CodeLiteralsReading.Every"/>): the candidates for a key.</param>
    /// <param name="callsDecryptor">The code calls a symmetric decryptor (<see cref="CodeLiteralsReading.CallsDecryptor"/>): without it no key is tried.</param>
    public static DecipherResult Run(IReadOnlyList<UnreadAsset> unread, IReadOnlyCollection<string> literals, bool callsDecryptor)
    {
        bool decrypts = callsDecryptor;
        var texts = new List<DecipheredText>();
        int encoded = 0, deciphered = 0;
        var left = new List<UnreadAsset>();
        var cipher = new List<(string Id, byte[] Data, byte[] Stored, bool Base64)>();

        foreach (var u in unread)
        {
            if (u.Bytes is null) { left.Add(u); continue; }
            byte[] data = u.Bytes;
            if (u.Base64)
            {
                if (FromBase64(Encoding.ASCII.GetString(u.Bytes).Replace("\r", "").Replace("\n", "").Trim()) is not { } decoded) { left.Add(u); continue; }
                data = decoded;
                if (CleanText(data) is string plain) { texts.Add(new DecipheredText(u.Id, plain)); encoded++; continue; }
            }
            if (data.Length % 16 == 0 && data.Length >= 32) cipher.Add((u.Id, data, u.Bytes, u.Base64));
            else left.Add(u);
        }

        string? how = null;
        if (cipher.Count > 0 && decrypts)
        {
            var keys = KeyCandidates(literals).ToList();
            var ivs = new List<byte[]> { new byte[16] };
            ivs.AddRange(literals.Select(s => Encoding.UTF8.GetBytes(s)).Where(b => b.Length == 16));
            var ordered = cipher.OrderByDescending(c => c.Data.Length).ToList();
            // one cipher object for the whole search: a game's code holds tens of thousands of literals, and making one
            // per candidate key was most of the time spent (70 s on a game that holds no ciphered text at all)
            using var probe = Aes.Create();
            foreach (var key in keys)
            {
                var found = TryKey(probe, key, ordered[0].Data, ivs);
                if (found is null) continue;
                var (mode, iv) = found.Value;
                if (ordered.Count > 1 && !ordered.Skip(1).Any(c => Open(key, mode, iv, c.Data) is not null)) continue;
                foreach (var c in ordered)
                {
                    if (Open(key, mode, iv, c.Data) is string text) { texts.Add(new DecipheredText(c.Id, text)); deciphered++; }
                    else left.Add(new UnreadAsset(c.Id, c.Stored, c.Base64));
                }
                how = $"AES {mode}, key of {key.Length * 8} bits from the code";
                cipher.Clear();
                break;
            }
        }
        foreach (var c in cipher) left.Add(new UnreadAsset(c.Id, c.Stored, c.Base64));

        // a base64 text nothing read: the text it was
        int stayed = 0;
        var unreadIds = new List<string>();
        foreach (var u in left)
        {
            if (u.Base64)
            {
                if (u.Bytes is not null && GameTextAssets.DecodeAsText(u.Bytes) is { Length: > 0 } text) texts.Add(new DecipheredText(u.Id, text));
                stayed++;
            }
            else unreadIds.Add(u.Id);
        }
        return new DecipherResult(texts, unreadIds, unread.Count, encoded, deciphered, how, stayed, decrypts);
    }

    /// <summary>Every 16-, 24- or 32-byte reading of a literal of the code: as written (UTF-8, UTF-16), base64, hexadecimal.</summary>
    private static IEnumerable<byte[]> KeyCandidates(IEnumerable<string> literals)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in literals)
        {
            var forms = new List<byte[]> { Encoding.UTF8.GetBytes(s), Encoding.Unicode.GetBytes(s) };
            if (s.Length % 4 == 0 && s.Length >= 24 && FromBase64(s) is { } fromBase64) forms.Add(fromBase64);
            if (s.Length is 32 or 48 or 64 && s.All(Uri.IsHexDigit)) forms.Add(Convert.FromHexString(s));
            foreach (var f in forms)
                if (f.Length is 16 or 24 or 32 && seen.Add(Convert.ToBase64String(f))) yield return f;
        }
    }

    /// <summary>Whether <paramref name="key"/> opens <paramref name="data"/>: judged first on what no IV touches, then the whole message with each IV.</summary>
    private static (string Mode, byte[]? Iv)? TryKey(Aes aes, byte[] key, byte[] data, List<byte[]> ivs)
    {
        aes.Key = key;
        var two = aes.DecryptEcb(data.AsSpan(0, 32), PaddingMode.None);
        bool ecb = Printable(two, 0, 32);
        bool cbc = Printable(Xor(two.AsSpan(16, 16), data.AsSpan(0, 16)), 0, 16);
        if (ecb && Open(key, "ECB", null, data) is not null) return ("ECB", null);
        if (!cbc) return null;
        foreach (var iv in ivs) if (Open(key, "CBC", iv, data) is not null) return ("CBC", iv);
        // the IV written as the message's first block
        if (Open(key, "CBC-prefix", null, data) is not null) return ("CBC-prefix", null);
        return null;
    }

    /// <summary>The message opened as clean text (valid padding; a gzip inside opened), or null.</summary>
    private static string? Open(byte[] key, string mode, byte[]? iv, byte[] data)
    {
        using var aes = Aes.Create();
        aes.Key = key;
        // Decrypted WITHOUT padding, and the padding checked here: a wrong key is the usual answer, so it is a condition
        // (PKCS7: the last byte says how many bytes of that value close the message), not an exception. Every message
        // handed in is a whole number of blocks (the caller keeps no other), so the cipher has nothing to refuse.
        byte[]? raw = mode switch
        {
            "ECB" => aes.DecryptEcb(data, PaddingMode.None),
            "CBC" => aes.DecryptCbc(data, iv!, PaddingMode.None),
            _ => data.Length >= 48 ? aes.DecryptCbc(data.AsSpan(16), data.AsSpan(0, 16), PaddingMode.None) : null,
        };
        if (raw is null || Unpadded(raw) is not { } plain) return null;
        if (plain.Length > 2 && plain[0] == 0x1F && plain[1] == 0x8B)
        {
            var opened = Gunzip(plain);
            if (opened.Bytes is null) return null;
            plain = opened.Bytes;
        }
        return CleanText(plain);
    }

    /// <summary>PKCS7: the last byte says how many bytes of that value close the message; null when it does not hold.</summary>
    private static byte[]? Unpadded(byte[] raw)
    {
        if (raw.Length == 0) return null;
        int pad = raw[^1];
        if (pad < 1 || pad > 16 || pad > raw.Length) return null;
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

    /// <summary>Bytes that may be the start of UTF-8 text: no control byte but line breaks and tabs.</summary>
    private static bool Printable(byte[] b, int start, int count)
    {
        for (int i = start; i < start + count; i++)
            if (b[i] < 0x20 && b[i] is not (0x09 or 0x0A or 0x0D) || b[i] == 0x7F) return false;
        return true;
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
