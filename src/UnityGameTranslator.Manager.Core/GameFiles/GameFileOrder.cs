namespace UnityGameTranslator.Manager.Core.GameFiles;

/// <summary>
/// The order a game's files are met in: a folder's files by name without regard to case, then its subfolders, the
/// first subfolder's files before the second's, and each subfolder's own subfolders after all of those (a queue).
///
/// 🔴 Why one stated order: the questions put to a model quote the first texts of a list and a sample spread over it,
/// so the order of the texts is part of the question, and it comes from the order the files are read in. The file
/// system's own order is not the same on Windows, Linux and macOS (and is not promised), which would give a game three
/// different sets of questions. This is the order Windows gives, written down so that it holds everywhere; it is what
/// the comparison with the prototype (which asked the system) reproduces on the test games.
/// </summary>
public static class GameFileOrder
{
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
            Array.Sort(files, (a, b) => StringComparer.OrdinalIgnoreCase.Compare(Path.GetFileName(a), Path.GetFileName(b)));
            order.AddRange(files);

            var folders = Directory.GetDirectories(folder);
            Array.Sort(folders, (a, b) => StringComparer.OrdinalIgnoreCase.Compare(Path.GetFileName(a), Path.GetFileName(b)));
            foreach (var sub in folders) pending.Enqueue(sub);
        }
        return order;
    }
}
