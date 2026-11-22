using System.Numerics;

namespace UnityGameTranslator.Manager.Core.GameFiles;

/// <summary>
/// Blowfish (Schneier, 1993) — decryption only, for the texts a game ciphered with it (a common choice of the libraries games copy).
/// .NET has none. Its initial tables are the hexadecimal digits of π: computed here once (Machin's formula, in whole numbers),
/// never typed, and held to Schneier's own test vector by the Manager's checks.
/// </summary>
public sealed class Blowfish
{
    private static readonly Lazy<uint[]> PiWords = new(ComputePiWords);

    private readonly uint[] _p = new uint[18];
    private readonly uint[] _s = new uint[1024];

    /// <param name="key">4 to 56 bytes.</param>
    public Blowfish(byte[] key)
    {
        if (key.Length is < 4 or > 56) throw new ArgumentException("a Blowfish key holds 4 to 56 bytes", nameof(key));
        var pi = PiWords.Value;
        Array.Copy(pi, 0, _p, 0, 18);
        Array.Copy(pi, 18, _s, 0, 1024);
        for (int i = 0, k = 0; i < 18; i++)
        {
            uint word = 0;
            for (int j = 0; j < 4; j++, k++) word = word << 8 | key[k % key.Length];
            _p[i] ^= word;
        }
        uint l = 0, r = 0;
        for (int i = 0; i < 18; i += 2) { Encrypt(ref l, ref r); _p[i] = l; _p[i + 1] = r; }
        for (int i = 0; i < 1024; i += 2) { Encrypt(ref l, ref r); _s[i] = l; _s[i + 1] = r; }
    }

    private uint F(uint x) => ((_s[x >> 24] + _s[256 + ((x >> 16) & 0xFF)]) ^ _s[512 + ((x >> 8) & 0xFF)]) + _s[768 + (x & 0xFF)];

    private void Encrypt(ref uint l, ref uint r)
    {
        for (int i = 0; i < 16; i++) { l ^= _p[i]; r ^= F(l); (l, r) = (r, l); }
        (l, r) = (r, l);
        r ^= _p[16];
        l ^= _p[17];
    }

    private void Decrypt(ref uint l, ref uint r)
    {
        for (int i = 17; i > 1; i--) { l ^= _p[i]; r ^= F(l); (l, r) = (r, l); }
        (l, r) = (r, l);
        r ^= _p[1];
        l ^= _p[0];
    }

    /// <summary>Encrypts one 8-byte block in place (big-endian words) — used by the checks to hold the tables to the test vector.</summary>
    public void EncryptBlock(byte[] block, int at)
    {
        uint l = Word(block, at), r = Word(block, at + 4);
        Encrypt(ref l, ref r);
        Put(block, at, l); Put(block, at + 4, r);
    }

    /// <summary>The message decrypted in ECB, or in CBC with <paramref name="iv"/> (8 bytes); its length a multiple of 8.</summary>
    public byte[] Decrypt(byte[] data, byte[]? iv)
    {
        var output = new byte[data.Length];
        uint pl = iv is null ? 0 : Word(iv, 0), pr = iv is null ? 0 : Word(iv, 4);
        for (int at = 0; at + 8 <= data.Length; at += 8)
        {
            uint cl = Word(data, at), cr = Word(data, at + 4);
            uint l = cl, r = cr;
            Decrypt(ref l, ref r);
            if (iv is not null) { l ^= pl; r ^= pr; pl = cl; pr = cr; }
            Put(output, at, l); Put(output, at + 4, r);
        }
        return output;
    }

    private static uint Word(byte[] b, int at) => (uint)(b[at] << 24 | b[at + 1] << 16 | b[at + 2] << 8 | b[at + 3]);

    private static void Put(byte[] b, int at, uint v) { b[at] = (byte)(v >> 24); b[at + 1] = (byte)(v >> 16); b[at + 2] = (byte)(v >> 8); b[at + 3] = (byte)v; }

    /// <summary>The 1 042 words after π's point, in hexadecimal: π = 16·atan(1/5) − 4·atan(1/239), in fixed point with guard bits.</summary>
    private static uint[] ComputePiWords()
    {
        const int words = 18 + 1024;
        int bits = words * 32 + 64;
        BigInteger one = BigInteger.One << bits;
        BigInteger pi = 16 * ArcTanInverse(5, one) - 4 * ArcTanInverse(239, one);
        BigInteger fraction = pi - (3 * one);
        var result = new uint[words];
        for (int i = 0; i < words; i++)
        {
            fraction <<= 32;
            BigInteger word = fraction >> bits;
            result[i] = (uint)word;
            fraction -= word << bits;
        }
        return result;
    }

    private static BigInteger ArcTanInverse(int x, BigInteger one)
    {
        BigInteger x2 = (BigInteger)x * x, term = one / x, sum = term;
        for (int n = 3, sign = -1; !term.IsZero; n += 2, sign = -sign)
        {
            term /= x2;
            sum += sign * (term / n);
        }
        return sum;
    }
}
