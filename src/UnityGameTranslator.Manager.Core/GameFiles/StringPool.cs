using System.Collections;

namespace UnityGameTranslator.Manager.Core.GameFiles;

/// <summary>
/// ONE COPY OF EACH STRING while a game is read. The files of a game repeat themselves: thousands of assets of one script have
/// the same field paths and mostly the same values; the largest game measured holds 72 million primitives of which a few million
/// strings are distinct. Held as they come, nearly all of the memory is the same strings again. A pool belongs to ONE reading:
/// it is dropped when the reading is done, never kept between games.
/// </summary>
public sealed class StringPool
{
    private readonly Dictionary<string, string> _held = new(StringComparer.Ordinal);
    private readonly HashSet<string[]> _sequences = new(new SameSequence());

    /// <summary>How many distinct strings are held.</summary>
    public int Count => _held.Count;

    /// <summary>The held copy of <paramref name="s"/>: the first one given.</summary>
    public string Held(string s)
    {
        if (_held.TryGetValue(s, out var held)) return held;
        _held[s] = s;
        return s;
    }

    /// <summary>The held copy of a sequence of strings already held: assets of one script have the same fields in the same order, one array for all of them.</summary>
    internal string[] Held(string[] sequence)
    {
        if (_sequences.TryGetValue(sequence, out var held)) return held;
        _sequences.Add(sequence);
        return sequence;
    }

    /// <summary>Two sequences are the same when they hold the same strings, copy for copy (every string of one was held by the pool).</summary>
    private sealed class SameSequence : IEqualityComparer<string[]>
    {
        public bool Equals(string[]? a, string[]? b)
        {
            if (a is null || b is null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (!ReferenceEquals(a[i], b[i])) return false;
            return true;
        }

        public int GetHashCode(string[] a)
        {
            var h = new HashCode();
            h.Add(a.Length);
            foreach (string s in a) h.Add(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(s));
            return h.ToHashCode();
        }
    }
}

/// <summary>
/// The primitives of one asset, path to value, in the order the object holds them — two arrays, not a dictionary or a list of
/// pairs: the paths are an array SHARED with every asset that has the same ones in the same order, each value is the pool's copy.
/// </summary>
public sealed class AssetFieldValues : IReadOnlyList<KeyValuePair<string, string>>
{
    private readonly string[] _paths;
    private readonly string[] _values;

    private AssetFieldValues(string[] paths, string[] values) { _paths = paths; _values = values; }

    /// <summary>Held through <paramref name="pool"/>: each path and value its copy, the paths of the asset the one array its kind of asset shares.</summary>
    public static AssetFieldValues Of(IReadOnlyList<KeyValuePair<string, string>> primitives, StringPool pool)
    {
        var paths = new string[primitives.Count];
        var values = new string[primitives.Count];
        for (int i = 0; i < paths.Length; i++) { paths[i] = pool.Held(primitives[i].Key); values[i] = pool.Held(primitives[i].Value); }
        return new AssetFieldValues(pool.Held(paths), values);
    }

    /// <summary>Whether the two assets hold their paths in ONE array (the same paths, in the same order).</summary>
    public bool SharesPathsWith(AssetFieldValues other) => ReferenceEquals(_paths, other._paths);

    public int Count => _paths.Length;

    public KeyValuePair<string, string> this[int index] => new(_paths[index], _values[index]);

    public IEnumerator<KeyValuePair<string, string>> GetEnumerator()
    {
        for (int i = 0; i < _paths.Length; i++) yield return new KeyValuePair<string, string>(_paths[i], _values[i]);
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
