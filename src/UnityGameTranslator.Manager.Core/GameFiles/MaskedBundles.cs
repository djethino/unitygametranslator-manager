using System.Text;

namespace UnityGameTranslator.Manager.Core.GameFiles;

/// <summary>
/// A Unity bundle a game has masked so that tools do not open it (2026-11-22, written ahead of the games that do it — common in
/// games published in China and in ports from mobile): bytes added BEFORE the bundle's signature, or every byte XORed with one
/// key. Both are found by the signature itself (<c>UnityFS</c>, <c>UnityWeb</c>, <c>UnityRaw</c>, each followed by a zero), and the
/// bundle is then read through a view that removes the mask — nothing is written to disk.
///
/// The signature is looked for in the head of the file only (<see cref="Head"/>): a game prepends a few bytes, never megabytes, and
/// reading a whole video to look for it would cost more than every other reading of the game.
/// </summary>
public static class MaskedBundles
{
    /// <summary>How far into a file the signature of a masked bundle is looked for.</summary>
    public const int Head = 1 << 16;

    private static readonly byte[][] Signatures =
    {
        Encoding.ASCII.GetBytes("UnityFS\0"), Encoding.ASCII.GetBytes("UnityWeb\0"), Encoding.ASCII.GetBytes("UnityRaw\0"),
    };

    /// <summary>The mask of a bundle hidden in this stream (where it starts, the XOR key — 0 for none), or null when there is none.</summary>
    public static (long Offset, byte Key)? Find(Stream stream)
    {
        var head = new byte[(int)Math.Min(Head, stream.Length)];
        stream.Position = 0;
        int n = 0, read;
        while (n < head.Length && (read = stream.Read(head, n, head.Length - n)) > 0) n += read;
        stream.Position = 0;
        if (n < 9) return null;

        // XORed with one byte, from the very start: the key is what turns the first byte into 'U'
        byte key = (byte)(head[0] ^ (byte)'U');
        if (key != 0)
            foreach (var sig in Signatures)
                if (n >= sig.Length && Enumerable.Range(0, sig.Length).All(i => (byte)(head[i] ^ key) == sig[i])) return (0, key);

        // bytes added before the signature
        foreach (var sig in Signatures)
        {
            int at = head.AsSpan(1, n - 1).IndexOf(sig);
            if (at >= 0) return (at + 1, 0);
        }
        return null;
    }

    /// <summary>A read-only view of <paramref name="inner"/> from <paramref name="offset"/>, each byte XORed with <paramref name="key"/>.</summary>
    public sealed class View : Stream
    {
        private readonly Stream _inner;
        private readonly long _offset;
        private readonly byte _key;

        public View(Stream inner, long offset, byte key)
        {
            _inner = inner;
            _offset = offset;
            _key = key;
            _inner.Position = offset;
        }

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => _inner.Length - _offset;

        public override long Position
        {
            get => _inner.Position - _offset;
            set => _inner.Position = value + _offset;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int n = _inner.Read(buffer, offset, count);
            if (_key != 0) for (int i = offset; i < offset + n; i++) buffer[i] ^= _key;
            return n;
        }

        public override long Seek(long offset, SeekOrigin origin) => Position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => Position + offset,
            _ => Length + offset,
        };

        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException("a view of a game's file is read-only");
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException("a view of a game's file is read-only");
    }
}
