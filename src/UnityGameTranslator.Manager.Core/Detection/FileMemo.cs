using System.Collections.Concurrent;

namespace UnityGameTranslator.Manager.Core.Detection;

/// <summary>
/// What was read from a file, remembered against the file's stamp — its last write and its length —
/// and read again only when one of them moved.
///
/// 🔴 **Why** (2026-10-22): a game's report is built for every game on every redraw of the list,
/// and four of its reads went to disk every time — the mod's assembly read whole for its format,
/// and the game's config.json parsed three times over. Measured: 700-800 ms summed over threads
/// per pass on 69 games, three passes at start, while what they read had not changed. The same
/// rule as <see cref="LocalTranslationProbe.Read"/>, which the translation file already follows.
///
/// ⚠ Keyed on the stamp, never on a duration: the mod rewrites config.json while somebody plays,
/// and a remembered answer with a lifetime would describe a file that has since changed. A write
/// that moves neither the time nor the length is not a write NTFS produces.
///
/// ⚠ A file that does not exist is read every time and never remembered: its absence is cheap to
/// ask and its arrival must be seen at once. Safe across threads; the values handed out are shared,
/// so they must be immutable or read-only to their callers.
/// </summary>
public sealed class FileMemo<T>
{
    private readonly ConcurrentDictionary<string, (DateTime Written, long Length, T Value)> _read =
        new(StringComparer.OrdinalIgnoreCase);

    public T Get(string path, Func<string, T> read)
    {
        FileInfo file;
        try
        {
            file = new FileInfo(path);
            if (!file.Exists) return read(path);
        }
        catch (Exception ex) when (Diagnostics.Reading.Failed(ex))
        {
            // No stamp to remember against: read afresh, and said — every pass then pays the read.
            Diagnostics.Journal.Note("FileMemo", $"{Diagnostics.Sanitize.Path(path)}: no file stamp ({ex.GetType().Name}), read afresh");
            return read(path);
        }

        var written = file.LastWriteTimeUtc;
        var length = file.Length;
        if (_read.TryGetValue(path, out var known) && known.Written == written && known.Length == length)
            return known.Value;

        var value = read(path);
        _read[path] = (written, length, value);
        return value;
    }
}
