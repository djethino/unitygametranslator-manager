using UnityGameTranslator.Common.UnityFiles;

namespace UnityGameTranslator.Manager.Core.GameFiles;

/// <summary>The class a MonoScript names: what a MonoBehaviour is an instance of.</summary>
public sealed record ScriptName(string NameSpace, string Class, string Assembly)
{
    /// <summary>"Namespace.Class", or the class alone when it has no namespace.</summary>
    public string FullName => NameSpace.Length > 0 ? NameSpace + "." + Class : Class;
}

/// <summary>One MonoBehaviour of a game and the class its script names — or why that is not known.</summary>
/// <param name="Script">Null when the script could not be found; <paramref name="Why"/> says why.</param>
public sealed record MonoBehaviourRead(string File, string? Inner, long PathId, string Name, ScriptName? Script, string? Why)
{
    public string Where => Inner is null ? File : File + "/" + Inner;
}

/// <summary>
/// Which layout an object of a class is read along: the type tree the file kept when it kept one, else the
/// generated one for the file's Unity version. A version newer than the dump is said, once.
/// </summary>
internal sealed class LayoutChoice
{
    private readonly int _classId;

    public LayoutChoice(int classId) { _classId = classId; }

    /// <summary>The Unity versions newer than the dump that a generated layout was taken for.</summary>
    public HashSet<string> NewerThanTable { get; } = new(StringComparer.Ordinal);

    /// <summary>The tree to read with and whether it is the whole layout (the file's own) or only its start (generated).</summary>
    public (IReadOnlyList<TypeNode> Tree, bool Whole) For(WalkedObject o)
    {
        var kept = o.Serialized.KeptTreeOf(o.Info);
        if (kept is not null) return (kept, true);

        var generated = ObjectLayouts.For(_classId, o.VersionKey, out bool newer);
        if (newer) NewerThanTable.Add(UnityVersions.Text(o.VersionKey));
        if (generated is null)
            throw new UnityFileFormatException(o.VersionKey == 0
                ? $"class {_classId} in a file that names no Unity version, and none was given"
                : $"no layout of class {_classId} for Unity {UnityVersions.Text(o.VersionKey)}");

        // A MonoBehaviour's generated layout is its header only; a MonoScript's is whole.
        return (generated, _classId != ObjectLayouts.MonoBehaviourClassId);
    }
}

/// <summary>
/// Every MonoScript of a game, by the file it is in and its object id — what turns the reference a
/// MonoBehaviour holds (a file id and an object id) into the name of its class.
///
/// ⚠ Most MonoBehaviours point at a script in ANOTHER file (measured on six Mono games: all but a
/// handful), named by the table of externals of their own file. An external is found here by what the
/// file calls itself: its path for a file of the data folder ("globalgamemanagers.assets"), the name
/// of the entry for a file in a bundle ("archive:/CAB-…/CAB-…" is the entry "CAB-…").
/// </summary>
public sealed class ScriptIndex
{
    private readonly Dictionary<string, Dictionary<long, ScriptName>> _byFile = new(StringComparer.OrdinalIgnoreCase);

    internal ScriptIndex(WalkResult walk, IReadOnlyCollection<string> newerThanTable)
    {
        Walk = walk;
        NewerThanTable = newerThanTable;
    }

    /// <summary>The walk's own account, refusals included: a script file that was refused is a class that will not be found.</summary>
    public WalkResult Walk { get; }

    public IReadOnlyCollection<string> NewerThanTable { get; }

    public int Count => _byFile.Values.Sum(f => f.Count);

    /// <summary>What a file calls itself: the entry's name in a bundle, the relative path otherwise.</summary>
    internal static string KeyOf(string file, string? inner) => inner ?? file;

    /// <summary>The key an external's path stands for, or null when it names no file of the game (a built-in resource).</summary>
    internal static string? KeyOfExternal(string pathName)
    {
        if (pathName.StartsWith("archive:/", StringComparison.Ordinal))
        {
            int slash = pathName.LastIndexOf('/');
            return pathName.Substring(slash + 1);
        }

        // Unity names its built-in resource files "Library/…" inside a build and keeps them under "Resources/".
        if (pathName.StartsWith("Library/", StringComparison.OrdinalIgnoreCase)
            && (pathName.EndsWith("unity default resources", StringComparison.OrdinalIgnoreCase)
                || pathName.EndsWith("unity_builtin_extra", StringComparison.OrdinalIgnoreCase)))
            return "Resources/" + pathName.Substring("Library/".Length);

        return pathName;
    }

    internal void Add(string key, long pathId, ScriptName script)
    {
        if (!_byFile.TryGetValue(key, out var file)) _byFile[key] = file = new Dictionary<long, ScriptName>();
        file[pathId] = script;
    }

    /// <summary>The class of the script a reference names, or why it cannot be said.</summary>
    internal ScriptName? Find(string fileKey, SerializedFile from, int fileId, long pathId, out string? why)
    {
        why = null;

        // A reference to nothing (file 0, object 0): the script was deleted, Unity's "missing script".
        if (fileId == 0 && pathId == 0)
        {
            why = "its script reference is empty (a missing script)";
            return null;
        }

        string? key = fileKey;
        if (fileId != 0)
        {
            var externals = from.Externals;
            if (fileId < 0 || fileId > externals.Count)
            {
                why = $"its script is in file {fileId}, and this file points into {externals.Count}";
                return null;
            }
            key = KeyOfExternal(externals[fileId - 1].PathName);
            if (key is null)
            {
                why = $"its script is in '{externals[fileId - 1].PathName}'";
                return null;
            }
        }

        if (!_byFile.TryGetValue(key, out var scripts))
        {
            why = fileId == 0
                ? $"its script is in this file, which holds no script ({key})"
                : $"its script is in '{key}', which holds no script this reader found";
            return null;
        }
        if (!scripts.TryGetValue(pathId, out var script))
        {
            why = $"'{key}' holds no script with the object id {pathId}";
            return null;
        }
        return script;
    }

    /// <summary>Reads every MonoScript of the data folder. Refusals are in <see cref="Walk"/>.</summary>
    public static ScriptIndex Build(string dataFolder, string? engineVersion = null, Action<int, int>? progress = null)
    {
        var choice = new LayoutChoice(ObjectLayouts.MonoScriptClassId);
        var walkers = new Dictionary<IReadOnlyList<TypeNode>, ObjectWalker>();
        var found = new List<(string Key, long PathId, ScriptName Script)>();

        var walk = DataFolderWalk.Run(dataFolder, ObjectLayouts.MonoScriptClassId, engineVersion, o =>
        {
            var (tree, _) = choice.For(o);
            if (!walkers.TryGetValue(tree, out var walker)) walkers[tree] = walker = new ObjectWalker(tree);

            var names = new NamesVisitor();
            walker.Walk(new UnityFileReader(o.Stream, o.Serialized.BigEndian), o.Info.Start, o.Info.Start + o.Info.Size, names, "MonoScript");
            found.Add((KeyOf(o.File, o.Inner), o.Info.PathId, new ScriptName(names.NameSpace ?? "", names.Class ?? "", names.Assembly ?? "")));
        }, progress);

        var index = new ScriptIndex(walk, choice.NewerThanTable);
        foreach (var (key, pathId, script) in found) index.Add(key, pathId, script);
        return index;
    }

    private sealed class NamesVisitor : IObjectVisitor
    {
        public string? Class, NameSpace, Assembly;

        public void Value(in FieldSite site, object value)
        {
            if (value is not string text) return;
            switch (site.Path)
            {
                case "m_ClassName": Class = text; break;
                case "m_Namespace": NameSpace = text; break;
                case "m_AssemblyName": Assembly = text; break;
            }
        }

        public void Pointer(in FieldSite site, int fileId, long pathId) { }
        public void Skipped(in FieldSite site, long length) { }
    }
}

/// <summary>The MonoBehaviours of a game and the class of each, with every refusal named.</summary>
public sealed class MonoBehaviourReading
{
    internal MonoBehaviourReading(IReadOnlyList<MonoBehaviourRead> objects, WalkResult walk, ScriptIndex scripts, IReadOnlyCollection<string> newer)
    {
        Objects = objects;
        Walk = walk;
        Scripts = scripts;
        NewerThanTable = newer;
    }

    public IReadOnlyList<MonoBehaviourRead> Objects { get; }
    public WalkResult Walk { get; }
    public ScriptIndex Scripts { get; }
    public IReadOnlyCollection<string> NewerThanTable { get; }

    /// <summary>The MonoBehaviours whose class is not known, each with why.</summary>
    public IEnumerable<MonoBehaviourRead> Unplaced => Objects.Where(o => o.Script is null);

    /// <summary>Everything refused, in the walks of the scripts and of the MonoBehaviours.</summary>
    public IEnumerable<WalkRefusal> NotRead => Scripts.Walk.NotRead.Concat(Walk.NotRead);

    public ReadVerdict Verdict
    {
        get
        {
            bool refusals = NotRead.Any() || Unplaced.Any();
            return Objects.Count > 0 && Objects.Any(o => o.Script is not null) ? (refusals ? ReadVerdict.ReadInPart : ReadVerdict.Read)
                 : refusals ? ReadVerdict.NotRead
                 : ReadVerdict.NothingToRead;
        }
    }
}

/// <summary>Reads the class of every MonoBehaviour of a game — the first step of reading the fields its scripts declare.</summary>
public static class MonoBehaviourScripts
{
    public static MonoBehaviourReading Read(string dataFolder, string? engineVersion = null, Action<int, int>? progress = null)
    {
        var scripts = ScriptIndex.Build(dataFolder, engineVersion);

        var choice = new LayoutChoice(ObjectLayouts.MonoBehaviourClassId);
        var walkers = new Dictionary<IReadOnlyList<TypeNode>, ObjectWalker>();
        var found = new List<MonoBehaviourRead>();

        var walk = DataFolderWalk.Run(dataFolder, ObjectLayouts.MonoBehaviourClassId, engineVersion, o =>
        {
            var (tree, whole) = choice.For(o);
            if (!walkers.TryGetValue(tree, out var walker)) walkers[tree] = walker = new ObjectWalker(tree);

            var header = new HeaderVisitor();
            walker.Walk(new UnityFileReader(o.Stream, o.Serialized.BigEndian), o.Info.Start, o.Info.Start + o.Info.Size, header, "MonoBehaviour", wholeObject: whole);

            if (header.Script is not { } pointer)
                throw new UnityFileFormatException($"MonoBehaviour {o.Info.PathId} has no m_Script in its layout");

            var script = scripts.Find(ScriptIndex.KeyOf(o.File, o.Inner), o.Serialized, pointer.FileId, pointer.PathId, out var why);
            found.Add(new MonoBehaviourRead(o.File, o.Inner, o.Info.PathId, header.Name ?? "", script, why));
        }, progress);

        return new MonoBehaviourReading(found, walk, scripts, choice.NewerThanTable);
    }

    private sealed class HeaderVisitor : IObjectVisitor
    {
        public (int FileId, long PathId)? Script;
        public string? Name;

        public void Value(in FieldSite site, object value)
        {
            if (site.Path == "m_Name" && value is string text) Name = text;
        }

        public void Pointer(in FieldSite site, int fileId, long pathId)
        {
            if (site.Path == "m_Script") Script = (fileId, pathId);
        }

        public void Skipped(in FieldSite site, long length) { }
    }
}
