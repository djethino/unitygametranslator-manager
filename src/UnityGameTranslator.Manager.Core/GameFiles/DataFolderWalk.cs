using UnityGameTranslator.Common.UnityFiles;

namespace UnityGameTranslator.Manager.Core.GameFiles;

/// <summary>
/// An object of one class, met while walking a game's data folder. Valid only inside the visit that
/// received it: the stream belongs to the walk, which closes it when the file is done.
/// </summary>
/// <param name="File">The data file, relative to the data folder, with '/'.</param>
/// <param name="Inner">The file inside a bundle; null for a serialized file on disk.</param>
/// <param name="Serialized">The serialized file the object is in.</param>
/// <param name="Info">Where the object is, in <paramref name="Stream"/>.</param>
/// <param name="Instance">Which serialized file of the walk this is (0, 1, 2…, every one opened counts, whatever it holds): the same number in two walks of one folder, so what two readings found can be put back in the order the files came in.</param>
/// <param name="VersionKey">The Unity version kept for this file (<see cref="UnityVersions.Key"/>); 0 when nothing names one.</param>
public sealed record WalkedObject(string File, string? Inner, SerializedFile Serialized,
                                  SerializedFile.ObjectInfo Info, Stream Stream, ulong VersionKey, int Instance = 0)
{
    /// <summary>Where it was read: the data file, and in a bundle the file inside it.</summary>
    public string Where => Inner is null ? File : File + "/" + Inner;
}

/// <summary>A file, or an object of one, that this reader did not read — and why. Never dropped.</summary>
/// <param name="Inner">The file inside a bundle, when the refusal is about it alone.</param>
/// <param name="PathId">The object, when the refusal is about it alone.</param>
public sealed record WalkRefusal(string File, string? Inner, long? PathId, string Reason)
{
    public override string ToString() =>
        File + (Inner is null ? "" : "/" + Inner) + (PathId is null ? "" : $" #{PathId}") + ": " + Reason;
}

/// <summary>What a walk did, in numbers that do not hide a refusal behind an empty list.</summary>
/// <param name="FilesSeen">Every file under the data folder.</param>
/// <param name="NotUnityData">Files that are not Unity data (DLLs, images, configs): counted, not named — a game holds thousands.</param>
/// <param name="SerializedFilesRead">Serialized files opened — on disk or inside a bundle.</param>
/// <param name="ObjectsVisited">Objects of the asked class handed to the visit.</param>
/// <param name="NotRead">Everything refused, each with its reason.</param>
/// <param name="FallbackVersion">The version used for a file that names none (0 when none is known).</param>
public sealed record WalkResult(int FilesSeen, int NotUnityData, int SerializedFilesRead, int ObjectsVisited,
                                IReadOnlyList<WalkRefusal> NotRead, ulong FallbackVersion);

/// <summary>
/// Walks a game's data folder and hands over every object of one class — in every serialized file,
/// the ones inside bundles included.
///
/// 🔴 **A piece meant to move into `common`.** It does what <see cref="GameFonts"/> does privately
/// (the same files in the same order, the same version kept for each file) with the class and what
/// is read of an object left to the caller, so that `GameFonts` can use it too and a folder has ONE
/// walk. It names nothing of the Manager and calls only the public pieces of `UnityFiles`. Until
/// then the two walks exist side by side; <c>DataFolderWalkChecks</c> and the comparison bench hold
/// them to the same files, order and versions. The debt, in analyse/smart-suivi-manager.md.
///
/// ⚠ Where it differs from GameFonts, on purpose: it NAMES what it cannot read, down to the object
/// (a failing object does not abandon the rest of its file), and a UnityWeb / UnityRaw bundle is
/// named as refused where GameFonts says nothing.
/// </summary>
public static class DataFolderWalk
{
    /// <param name="dataFolder">The "&lt;Game&gt;_Data" folder.</param>
    /// <param name="classId">The class of the objects wanted (Unity's class id).</param>
    /// <param name="engineVersion">The game's Unity version when known; otherwise each file's own, then the folder's main file's.</param>
    /// <param name="visit">Called once per object; a <see cref="UnityFileFormatException"/> it throws is recorded for that object.</param>
    /// <param name="progress">Files done, of how many; called from the reading thread.</param>
    public static WalkResult Run(string dataFolder, int classId, string? engineVersion,
                                 Action<WalkedObject> visit, Action<int, int>? progress = null)
        => Run(dataFolder, new[] { classId }, engineVersion, visit, progress);

    /// <summary>
    /// The same walk for several classes at once, so a folder is read ONCE when a step needs two (Transform and
    /// RectTransform). The class of the object met is <c>o.Info.ClassId</c>.
    /// </summary>
    public static WalkResult Run(string dataFolder, int[] classIds, string? engineVersion,
                                 Action<WalkedObject> visit, Action<int, int>? progress = null)
    {
        var files = GameFileOrder.Files(dataFolder).ToArray();
        var instances = new int[1];

        var refused = new List<WalkRefusal>();

        ulong fallback = UnityVersions.Key(engineVersion);
        if (fallback == 0) fallback = MainVersion(dataFolder, refused);

        int notUnity = 0, serializedRead = 0, visited = 0;

        for (int i = 0; i < files.Length; i++)
        {
            var counts = ReadFile(files[i], Relative(dataFolder, files[i]), classIds, fallback, visit, refused, instances);
            if (counts.NotUnity) notUnity++;
            serializedRead += counts.Serialized;
            visited += counts.Objects;
            progress?.Invoke(i + 1, files.Length);
        }

        return new WalkResult(files.Length, notUnity, serializedRead, visited, refused, fallback);
    }

    private readonly record struct FileCounts(bool NotUnity, int Serialized, int Objects);

    private static FileCounts ReadFile(string path, string file, int[] classIds, ulong fallback,
                                       Action<WalkedObject> visit, List<WalkRefusal> refused, int[] instances)
    {
        int serialized = 0, objects = 0;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

            if (UnityBundle.LooksLikeOne(stream))
            {
                var bundle = UnityBundle.Open(stream);
                ulong key = UnityVersions.Key(bundle.EngineVersion);
                foreach (var entry in bundle.Entries)
                {
                    if (!entry.IsSerializedFile) continue;
                    try
                    {
                        using var inner = bundle.Open(entry);
                        objects += ReadSerialized(inner, key != 0 ? key : fallback, classIds, file, entry.Path, visit, refused, instances);
                        serialized++;
                    }
                    catch (UnityFileFormatException ex)
                    {
                        Refuse(refused, new WalkRefusal(file, entry.Path, null, ex.Message));
                    }
                }
                return new FileCounts(false, serialized, objects);
            }

            var probe = SerializedFile.Probe(stream, out var disagreement);
            if (probe == SerializedProbe.Serialized)
            {
                objects += ReadSerialized(stream, fallback, classIds, file, null, visit, refused, instances);
                return new FileCounts(false, 1, objects);
            }

            // The header of a serialized file in a file of another size: cut short, or not what it was.
            // Said, where a file of another kind is only counted.
            if (probe == SerializedProbe.SizeDisagrees)
            {
                Refuse(refused, new WalkRefusal(file, null, null, disagreement!));
                return new FileCounts(false, 0, 0);
            }

            // The older web bundles are Unity data this reader does not open: said, where a file of
            // another kind is only counted.
            if (StartsWith(stream, "UnityWeb") || StartsWith(stream, "UnityRaw"))
            {
                Refuse(refused, new WalkRefusal(file, null, null, "an older web bundle (UnityWeb / UnityRaw), not one this reader opens"));
                return new FileCounts(false, 0, 0);
            }

            return new FileCounts(true, 0, 0);
        }
        catch (UnityFileFormatException ex) { Refuse(refused, new WalkRefusal(file, null, null, ex.Message)); }
        catch (IOException ex) { Refuse(refused, new WalkRefusal(file, null, null, ex.Message)); }
        catch (UnauthorizedAccessException ex) { Refuse(refused, new WalkRefusal(file, null, null, ex.Message)); }

        return new FileCounts(false, serialized, objects);
    }

    private static int ReadSerialized(Stream stream, ulong bundleOrFallback, int[] classIds, string file, string? inner,
                                      Action<WalkedObject> visit, List<WalkRefusal> refused, int[] instances)
    {
        var serialized = SerializedFile.Open(stream);
        int instance = instances[0]++;
        ulong key = UnityVersions.Key(serialized.EngineVersion);
        if (key == 0) key = bundleOrFallback;

        int objects = 0;
        foreach (var info in serialized.Objects)
        {
            if (Array.IndexOf(classIds, info.ClassId) < 0) continue;
            objects++;
            try { visit(new WalkedObject(file, inner, serialized, info, stream, key, instance)); }
            catch (UnityFileFormatException ex) { Refuse(refused, new WalkRefusal(file, inner, info.PathId, ex.Message)); }
        }
        return objects;
    }

    /// <summary>
    /// The version written in globalgamemanagers, mainData or data.unity3d — the game's own. A main
    /// file this reader cannot open is refused by name here; the walk reaches the same file and finds
    /// the same fault, which is then said once, not twice (<see cref="Refuse"/>).
    /// </summary>
    internal static ulong MainVersion(string dataFolder, List<WalkRefusal> refused)
    {
        foreach (var name in new[] { "globalgamemanagers", "mainData", "data.unity3d" })
        {
            var path = Path.Combine(dataFolder, name);
            if (!File.Exists(path)) continue;

            try
            {
                using var stream = File.OpenRead(path);
                ulong key = 0;
                if (UnityBundle.LooksLikeOne(stream)) key = UnityVersions.Key(UnityBundle.Open(stream).EngineVersion);
                else if (SerializedFile.LooksLikeOne(stream)) key = UnityVersions.Key(SerializedFile.Open(stream).EngineVersion);
                if (key != 0) return key;
            }
            catch (UnityFileFormatException ex) { Refuse(refused, new WalkRefusal(name, null, null, ex.Message)); }
            catch (IOException ex) { Refuse(refused, new WalkRefusal(name, null, null, ex.Message)); }
            catch (UnauthorizedAccessException ex) { Refuse(refused, new WalkRefusal(name, null, null, ex.Message)); }
        }
        return 0;
    }

    /// <summary>Adds a refusal unless the very same one is already said.</summary>
    private static void Refuse(List<WalkRefusal> refused, WalkRefusal refusal)
    {
        if (!refused.Contains(refusal)) refused.Add(refusal);
    }

    private static bool StartsWith(Stream stream, string text)
    {
        long at = stream.Position;
        try
        {
            var head = new byte[text.Length];
            stream.Position = 0;
            int n = stream.Read(head, 0, head.Length);
            return n == head.Length && System.Text.Encoding.ASCII.GetString(head) == text;
        }
        finally { stream.Position = at; }
    }

    private static string Relative(string root, string path)
    {
        if (root.Length > 0 && path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            return path.Substring(root.Length).TrimStart('\\', '/').Replace('\\', '/');
        return Path.GetFileName(path);
    }
}
