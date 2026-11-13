using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.GameFiles;

/// <summary>
/// The order a game's files are met in: a folder's files by name without regard to case, then its subfolders, the
/// first subfolder's files before the second's, and each subfolder's own subfolders after all of those (a queue).
///
/// "Without regard to case" is no culture's and no runtime's: each character of a name is replaced by its capital as the
/// Unicode Character Database gives it — the tables the socle's <see cref="Casing"/> carries, the project's one Unicode (18.0),
/// the language-independent mapping (so the Turkish ı gives I like i does, İ stays İ, "ß" gives "SS") — and the
/// capitals are compared code unit by code unit. Two names that give the same capitals are told apart by their plain
/// ordinal order. The same names give the same order on every system, whatever its language or its runtime's settings.
/// </summary>
public static class GameFileOrder
{
    private static void Sort(string[] paths)
    {
        var keys = paths.Select(p => Capitals(Path.GetFileName(p))).ToArray();
        var names = paths.Select(Path.GetFileName).ToArray();
        var order = Enumerable.Range(0, paths.Length).ToArray();
        Array.Sort(order, (a, b) => Compare(keys[a], names[a]!, keys[b], names[b]!));
        var sorted = order.Select(i => paths[i]).ToArray();
        Array.Copy(sorted, paths, paths.Length);
    }

    private static int Compare(string keyX, string x, string keyY, string y)
    {
        int c = string.CompareOrdinal(keyX, keyY);
        return c != 0 ? c : string.CompareOrdinal(x, y);
    }

    /// <summary>How two names are ordered: by their capitals, and for names that give the same capitals, by their plain order.</summary>
    public static int CompareNames(string x, string y) => Compare(Capitals(x), x, Capitals(y), y);

    /// <summary>The name with each character written as its capital (Unicode's, see above).</summary>
    public static string Capitals(string name)
    {
        var sb = new System.Text.StringBuilder(name.Length);
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (c < 0x80) { sb.Append(c is >= 'a' and <= 'z' ? (char)(c - 32) : c); continue; }
            int length = char.IsHighSurrogate(c) && i + 1 < name.Length && char.IsLowSurrogate(name[i + 1]) ? 2 : 1;
            string one = name.Substring(i, length);
            // the socle gives a capital (ß gives "Ss"): the letters it leaves small are written as capitals too ("SS")
            foreach (char m in Casing.UpperFirst(one) ?? one) sb.Append(m is >= 'a' and <= 'z' ? (char)(m - 32) : m);
            i += length - 1;
        }
        return sb.ToString();
    }

    /// <summary>Every file under <paramref name="root"/>, full paths, in the order above.</summary>
    public static List<string> Files(string root)
    {
        var order = new List<string>();
        var pending = new Queue<string>();
        pending.Enqueue(root);
        while (pending.Count > 0)
        {
            var folder = pending.Dequeue();

            var files = Directory.GetFiles(folder);
            Sort(files);
            order.AddRange(files);

            var folders = Directory.GetDirectories(folder);
            Sort(folders);
            foreach (var sub in folders) pending.Enqueue(sub);
        }
        return order;
    }
}
