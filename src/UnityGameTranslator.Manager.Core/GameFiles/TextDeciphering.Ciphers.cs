using System.Security.Cryptography;
using System.Text;

namespace UnityGameTranslator.Manager.Core.GameFiles;

/// <summary>
/// The ciphers a game puts on its texts, tried with what its own code holds (2026-11-22, written ahead of the games that need it:
/// no game of the test bench uses them, every case below is a case of the Manager's checks).
///
/// Block ciphers — AES (keys of 16, 24, 32 bytes), DES (8), TripleDES (16, 24); ECB and CBC; padding PKCS7 checked on the last block:
/// · a key written in the code as it is (as before: UTF-8, UTF-16, base64, hexadecimal), tried when the code calls a decryptor;
/// · a key DERIVED from a password and a salt written in the code — the commonest way of all: <c>Rfc2898DeriveBytes</c> (PBKDF2, its
///   default count of 1 000 and SHA-1) and <c>PasswordDeriveBytes</c> (its defaults), the key and then the IV read from the same
///   derivation, in the orders code writes them (32 + 16, 16 + 16, 24 + 16, 8 + 8, 24 + 8, 16 + 8). A count other than the default
///   is a number the code holds, not a text: such a key stays unread, and that is said.
/// Stream ciphers, tried with the code's SECRETS only (the literals a cryptographic name uses — <see cref="Run"/>):
/// · XOR with one byte (the two most frequent bytes of the blob, and each with the bit of a space: a text's commonest byte is a
///   space, a container's a zero) and XOR with a repeating key of the code;
/// · RC4; XXTEA (the cipher of most Lua packers), with and without the length it often keeps in its last word.
/// A cipher is accepted only when what it opens PEELS to something (text, or a container of strings). A stream cipher, which has no
/// padding to check, is first tried on the head of the blob (<see cref="Head"/>), and opened whole only when the head reads.
/// </summary>
public static partial class TextDeciphering
{
    /// <summary>The bytes a stream cipher is first judged on: a text shows itself, and a container its first strings, long before.</summary>
    private const int Head = 1 << 16;

    private sealed record BlockKey(string Cipher, byte[] Key, IReadOnlyList<byte[]> Ivs, string Origin);

    private static SymmetricAlgorithm Make(string cipher) => cipher switch
    {
        "DES" => DES.Create(),
        "TripleDES" => TripleDES.Create(),
        _ => Aes.Create(),
    };

    private static int BlockOf(string cipher) => cipher == "AES" ? 16 : 8;

    /// <summary>Every key to try: the code's literals as written (when it calls a decryptor), then the keys derived from its secrets.</summary>
    private static IEnumerable<BlockKey> BlockKeys(IReadOnlyCollection<string> literals, IReadOnlyCollection<string> secrets, bool callsDecryptor,
                                                   IReadOnlyCollection<int> counts)
    {
        if (callsDecryptor)
        {
            var iv16 = new List<byte[]> { new byte[16] };
            iv16.AddRange(literals.Select(s => Encoding.UTF8.GetBytes(s)).Where(b => b.Length == 16));
            var iv8 = new List<byte[]> { new byte[8] };
            iv8.AddRange(literals.Select(s => Encoding.UTF8.GetBytes(s)).Where(b => b.Length == 8));
            foreach (var key in KeyCandidates(literals))
            {
                if (Usable("AES", key)) yield return new BlockKey("AES", key, iv16, "from the code");
                if (Usable("DES", key)) yield return new BlockKey("DES", key, iv8, "from the code");
                if (Usable("TripleDES", key)) yield return new BlockKey("TripleDES", key, iv8, "from the code");
            }
        }

        var passwords = secrets.Where(s => s.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        var salts = passwords.Select(s => Encoding.UTF8.GetBytes(s)).ToList();
        (string Cipher, int Key, int Iv)[] orders = { ("AES", 32, 16), ("AES", 16, 16), ("AES", 24, 16), ("DES", 8, 8), ("TripleDES", 24, 8), ("TripleDES", 16, 8) };
        // PBKDF2 is one stream of bytes: the key then the IV are its first bytes, whatever lengths the code reads — derived once per
        // password, salt, count and hash, then cut in every order code writes
        HashAlgorithmName[] hashes = { HashAlgorithmName.SHA1, HashAlgorithmName.SHA256, HashAlgorithmName.SHA512 };
        foreach (var password in passwords)
            foreach (var salt in salts.Where(s => s.Length >= 8))
                foreach (int count in counts)
                    foreach (var hash in hashes)
                    {
                        byte[] stream = Rfc2898DeriveBytes.Pbkdf2(password, salt, count, hash, 48);
                        foreach (var (cipher, keyLength, ivLength) in orders)
                        {
                            var key = stream.AsSpan(0, keyLength).ToArray();
                            var iv = stream.AsSpan(keyLength, ivLength).ToArray();
                            if (Usable(cipher, key))
                                yield return new BlockKey(cipher, key, new[] { iv, new byte[ivLength] }, $"derived (PBKDF2, {count} iterations, {hash.Name}) from the code");
                        }
                    }
        foreach (var password in passwords)
            foreach (var salt in salts)
            {
                foreach (var (cipher, keyLength, ivLength) in orders)
                {
#pragma warning disable SYSLIB0041, SYSLIB0022, CS0618   // the obsolete derivation IS what such games call: read with it, never written
                    using (var pdb = new PasswordDeriveBytes(password, salt))
                    {
                        var key = pdb.GetBytes(keyLength);
                        var iv = pdb.GetBytes(ivLength);
                        if (Usable(cipher, key)) yield return new BlockKey(cipher, key, new[] { iv, new byte[ivLength] }, "derived (PasswordDeriveBytes) from the code");
                    }
#pragma warning restore SYSLIB0041, SYSLIB0022, CS0618
                }
            }
    }

    /// <summary>A key the cipher accepts: .NET refuses DES's weak and semi-weak keys, and TripleDES's that degenerate to DES.</summary>
    /// <summary>
    /// The key as the cipher object takes it. A two-key TripleDES key (16 bytes) is the same cipher as the three-key K1 K2 K1 — and
    /// Windows' own provider refuses it in one-shot calls ("Unknown error 0xc100000d", seen 2026-11-22): handed over in its 24-byte form.
    /// </summary>
    private static byte[] KeyFor(string cipher, byte[] key) =>
        cipher == "TripleDES" && key.Length == 16 ? key.Concat(key.Take(8)).ToArray() : key;

    private static bool Usable(string cipher, byte[] key) => cipher switch
    {
        "DES" => key.Length == 8 && !DES.IsWeakKey(key) && !DES.IsSemiWeakKey(key),
        "TripleDES" => key.Length is 16 or 24 && !TripleDES.IsWeakKey(key),
        _ => key.Length is 16 or 24 or 32,
    };

    /// <summary>Whether <paramref name="k"/> opens <paramref name="data"/>: the padding of the last block first (no IV touches it), then the whole message, peeled.</summary>
    private static (string Mode, byte[]? Iv)? TryBlock(SymmetricAlgorithm alg, BlockKey k, byte[] data)
    {
        int block = BlockOf(k.Cipher);
        alg.Key = KeyFor(k.Cipher, k.Key);
        var last = alg.DecryptEcb(data.AsSpan(data.Length - block, block), PaddingMode.None);
        bool ecb = Unpadded(last, block) is not null;
        bool cbc = Unpadded(Xor(last, data.AsSpan(data.Length - 2 * block, block)), block) is not null;
        if (ecb && OpenBlock(k, "ECB", null, data) is not null) return ("ECB", null);
        if (!cbc) return null;
        foreach (var iv in k.Ivs) if (OpenBlock(k, "CBC", iv, data) is not null) return ("CBC", iv);
        if (OpenBlock(k, "CBC-prefix", null, data) is not null) return ("CBC-prefix", null);
        return null;
    }

    /// <summary>The message opened (valid padding) and peeled, or null.</summary>
    private static Peeled? OpenBlock(BlockKey k, string mode, byte[]? iv, byte[] data)
    {
        int block = BlockOf(k.Cipher);
        if (data.Length % block != 0 || data.Length < 2 * block) return null;
        using var alg = Make(k.Cipher);
        alg.Key = KeyFor(k.Cipher, k.Key);
        byte[]? raw = mode switch
        {
            "ECB" => alg.DecryptEcb(data, PaddingMode.None),
            "CBC" => alg.DecryptCbc(data, iv!, PaddingMode.None),
            _ => data.Length >= 3 * block ? alg.DecryptCbc(data.AsSpan(block), data.AsSpan(0, block), PaddingMode.None) : null,
        };
        if (raw is null || Unpadded(raw, block) is not { } plain) return null;
        return Evident(Peel(plain, base64Done: false, inflateDone: false));
    }

    /// <summary>
    /// Blowfish with a key of the code's secrets (4 to 56 bytes): the padding of the last block first, in ECB and in CBC (zero IV, or
    /// the message's first block as its IV), then the message opened and peeled.
    /// </summary>
    private static (Peeled Peeled, string Layer)? TryBlowfish(byte[] data, IReadOnlyCollection<string> secrets)
    {
        if (data.Length % 8 != 0 || data.Length < 16) return null;
        foreach (var secret in secrets.Distinct(StringComparer.Ordinal))
        {
            var key = Encoding.UTF8.GetBytes(secret);
            if (key.Length is < 4 or > 56) continue;
            var fish = new Blowfish(key);
            var last = fish.Decrypt(data.AsSpan(data.Length - 8).ToArray(), null);
            if (Unpadded(last, 8) is not null && Unpadded(fish.Decrypt(data, null), 8) is { } ecb && Evident(Peel(ecb, base64Done: false, inflateDone: false)) is { } e)
                return (e, "Blowfish ECB with a key from the code");
            var chained = Xor(last, data.AsSpan(data.Length - 16, 8));
            if (Unpadded(chained, 8) is null) continue;
            if (Unpadded(fish.Decrypt(data, new byte[8]), 8) is { } cbc && Evident(Peel(cbc, base64Done: false, inflateDone: false)) is { } c)
                return (c, "Blowfish CBC with a key from the code");
            if (data.Length >= 24 && Unpadded(fish.Decrypt(data.AsSpan(8).ToArray(), data.AsSpan(0, 8).ToArray()), 8) is { } prefixed
                && Evident(Peel(prefixed, base64Done: false, inflateDone: false)) is { } p)
                return (p, "Blowfish CBC with a key from the code");
        }
        return null;
    }

    /// <summary>The stream ciphers, each judged on the head of the blob before it is opened whole; the first that reads, with its name.</summary>
    private static (Peeled Peeled, string Layer)? TryStream(byte[] data, IReadOnlyCollection<string> secrets)
    {
        if (TryBlowfish(data, secrets) is { } blowfish) return blowfish;
        foreach (var (name, open) in StreamCandidates(data, secrets))
        {
            if (data.Length > Head && Peel(open(data.AsSpan(0, Head).ToArray()), base64Done: false, inflateDone: false) is null) continue;
            if (Evident(Peel(open(data), base64Done: false, inflateDone: false)) is { } peeled) return (peeled, name);
        }
        return null;
    }

    private static IEnumerable<(string Name, Func<byte[], byte[]> Open)> StreamCandidates(byte[] data, IReadOnlyCollection<string> secrets)
    {
        var counts = new int[256];
        foreach (byte b in data) counts[b]++;
        var frequent = Enumerable.Range(0, 256).OrderByDescending(b => counts[b]).Take(2).ToList();
        var single = new List<byte>();
        foreach (int f in frequent) { single.Add((byte)f); single.Add((byte)(f ^ 0x20)); }
        foreach (byte k in single.Distinct().Where(k => k != 0))
            yield return ($"XOR with one byte", b => XorRepeating(b, new[] { k }));

        foreach (var secret in secrets.Distinct(StringComparer.Ordinal))
        {
            var key = Encoding.UTF8.GetBytes(secret);
            if (key.Length >= 2) yield return ("XOR with a key from the code", b => XorRepeating(b, key));
            if (key.Length is >= 1 and <= 256) yield return ("RC4 with a key from the code", b => Rc4(b, key));
            if (data.Length % 4 == 0 && data.Length >= 8)
            {
                var k16 = new byte[16];
                Array.Copy(key, k16, Math.Min(16, key.Length));
                yield return ("XXTEA with a key from the code", b => b.Length % 4 == 0 ? XxteaDecrypt(b, k16, keepsLength: false) : b);
                yield return ("XXTEA with a key from the code", b => b.Length % 4 == 0 ? XxteaDecrypt(b, k16, keepsLength: true) : b);
            }
        }
    }

    private static byte[] XorRepeating(byte[] b, byte[] key)
    {
        var r = new byte[b.Length];
        for (int i = 0; i < b.Length; i++) r[i] = (byte)(b[i] ^ key[i % key.Length]);
        return r;
    }

    private static byte[] Rc4(byte[] b, byte[] key)
    {
        var s = new byte[256];
        for (int i = 0; i < 256; i++) s[i] = (byte)i;
        for (int i = 0, j = 0; i < 256; i++)
        {
            j = (j + s[i] + key[i % key.Length]) & 0xFF;
            (s[i], s[j]) = (s[j], s[i]);
        }
        var r = new byte[b.Length];
        for (int n = 0, i = 0, j = 0; n < b.Length; n++)
        {
            i = (i + 1) & 0xFF;
            j = (j + s[i]) & 0xFF;
            (s[i], s[j]) = (s[j], s[i]);
            r[n] = (byte)(b[n] ^ s[(s[i] + s[j]) & 0xFF]);
        }
        return r;
    }

    /// <summary>XXTEA (corrected block TEA) decryption; <paramref name="keepsLength"/>: the plaintext's length is the last 32-bit word, as most packers write it.</summary>
    internal static byte[] XxteaDecrypt(byte[] data, byte[] key16, bool keepsLength)
    {
        int n = data.Length / 4;
        var v = new uint[n];
        Buffer.BlockCopy(data, 0, v, 0, n * 4);
        var k = new uint[4];
        Buffer.BlockCopy(key16, 0, k, 0, 16);
        const uint delta = 0x9E3779B9;
        uint rounds = (uint)(6 + 52 / n);
        uint sum = unchecked(rounds * delta);
        uint y = v[0];
        while (sum != 0)
        {
            uint e = (sum >> 2) & 3;
            for (int p = n - 1; p >= 0; p--)
            {
                uint z = v[p > 0 ? p - 1 : n - 1];
                y = v[p] -= (((z >> 5) ^ (y << 2)) + ((y >> 3) ^ (z << 4))) ^ ((sum ^ y) + (k[(p & 3) ^ e] ^ z));
            }
            unchecked { sum -= delta; }
        }
        var bytes = new byte[n * 4];
        Buffer.BlockCopy(v, 0, bytes, 0, n * 4);
        if (!keepsLength) return bytes;
        int length = BitConverter.ToInt32(bytes, bytes.Length - 4);
        return length >= 0 && length <= bytes.Length - 4 ? bytes.AsSpan(0, length).ToArray() : Array.Empty<byte>();
    }
}
