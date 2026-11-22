namespace UnityGameTranslator.Manager.Core.GameFiles;

/// <summary>
/// The formats a blob of bytes is recognised as before anyone looks for texts in it: a picture, a sound, a video, a font, a
/// program. Such a blob holds no sheet of texts, and peeling it (<see cref="TextDeciphering"/>) would only cost time — and, in the
/// gigabytes of a game's videos, a great deal of it. Formats by their own published signatures, never by a file name.
/// </summary>
public static class FileSignatures
{
    private static readonly (string Name, int At, byte[] Magic)[] Media =
    {
        ("PNG picture", 0, new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }),
        ("JPEG picture", 0, new byte[] { 0xFF, 0xD8, 0xFF }),
        ("GIF picture", 0, "GIF8"u8.ToArray()),
        ("DDS texture", 0, "DDS "u8.ToArray()),
        ("KTX texture", 0, new byte[] { 0xAB, 0x4B, 0x54, 0x58 }),
        ("PVR texture", 0, new byte[] { 0x50, 0x56, 0x52, 0x03 }),
        ("ASTC texture", 0, new byte[] { 0x13, 0xAB, 0xA1, 0x5C }),
        ("RIFF file (WAV, AVI, WebP)", 0, "RIFF"u8.ToArray()),
        ("Ogg sound or video", 0, "OggS"u8.ToArray()),
        ("FLAC sound", 0, "fLaC"u8.ToArray()),
        ("MP3 sound", 0, "ID3"u8.ToArray()),
        ("MP4 or QuickTime video", 4, "ftyp"u8.ToArray()),
        ("WebM or Matroska video", 0, new byte[] { 0x1A, 0x45, 0xDF, 0xA3 }),
        ("FMOD sound bank", 0, "FSB5"u8.ToArray()),
        ("FMOD studio bank", 8, "FEV "u8.ToArray()),
        ("Wwise sound bank", 0, "BKHD"u8.ToArray()),
        ("Wwise package", 0, "AKPK"u8.ToArray()),
        ("TrueType font", 0, new byte[] { 0x00, 0x01, 0x00, 0x00, 0x00 }),
        ("OpenType font", 0, "OTTO"u8.ToArray()),
        ("WOFF font", 0, "wOFF"u8.ToArray()),
        ("WOFF2 font", 0, "wOF2"u8.ToArray()),
        ("Windows program or library", 0, "MZ"u8.ToArray()),
        ("ELF program or library", 0, new byte[] { 0x7F, 0x45, 0x4C, 0x46 }),
        ("Mach-O program or library", 0, new byte[] { 0xCF, 0xFA, 0xED, 0xFE }),
    };

    /// <summary>The name of the picture, sound, video, font or program format these bytes start as, or null.</summary>
    public static string? KnownMedia(ReadOnlySpan<byte> head)
    {
        foreach (var (name, at, magic) in Media)
            if (head.Length >= at + magic.Length && head.Slice(at, magic.Length).SequenceEqual(magic)) return name;
        return null;
    }
}
