using UnityGameTranslator.Common.UnityFiles;

namespace UnityGameTranslator.Manager.Core.GameFiles;

/// <summary>
/// The tree of one serialized file: for each object (a GameObject's id), the GameObject of its parent.
/// Only objects that HAVE a parent are listed: a root has none.
/// </summary>
/// <param name="Inner">The file inside a bundle; null for a serialized file on disk.</param>
public sealed record SceneTreeFile(string File, string? Inner, IReadOnlyDictionary<long, long> Parents)
{
    public string Where => Inner is null ? File : File + "/" + Inner;
}

/// <summary>The scenes' and prefabs' tree of a game, and everything a reader of it must be told.</summary>
public sealed class SceneTreeReading
{
    internal SceneTreeReading(IReadOnlyList<SceneTreeFile> files, int transforms, int fathersElsewhere,
                              int fathersMissing, WalkResult walk, IReadOnlyCollection<string> newer)
    {
        Files = files;
        Transforms = transforms;
        FathersElsewhere = fathersElsewhere;
        FathersMissing = fathersMissing;
        Walk = walk;
        NewerThanTable = newer;
    }

    /// <summary>Every serialized file that holds at least one parent link, in the order the walk met them.</summary>
    public IReadOnlyList<SceneTreeFile> Files { get; }

    /// <summary>Transforms and RectTransforms read.</summary>
    public int Transforms { get; }

    /// <summary>Transforms whose parent is in ANOTHER file: not followed (a link there would be guessed), counted.</summary>
    public int FathersElsewhere { get; }

    /// <summary>Transforms whose parent Transform is not in their own file: not followed, counted.</summary>
    public int FathersMissing { get; }

    /// <summary>The walk's own account, with each refusal (a file, or one object) and its reason.</summary>
    public WalkResult Walk { get; }

    /// <summary>The Unity versions newer than the dump the layouts were taken from.</summary>
    public IReadOnlyCollection<string> NewerThanTable { get; }

    public IReadOnlyList<WalkRefusal> NotRead => Walk.NotRead;

    public long Links => Files.Sum(f => (long)f.Parents.Count);

    public ReadVerdict Verdict =>
        Transforms > 0 ? (NotRead.Count == 0 ? ReadVerdict.Read : ReadVerdict.ReadInPart)
        : NotRead.Count > 0 ? ReadVerdict.NotRead
        : ReadVerdict.NothingToRead;

    public string Describe() => Verdict switch
    {
        ReadVerdict.NothingToRead => "No scene tree: the files read hold no Transform.",
        ReadVerdict.NotRead => $"The scene tree could not be read: {NotRead.Count} refusals, no Transform read.",
        ReadVerdict.Read => $"Scene tree read: {Links:N0} parent links from {Transforms:N0} Transforms.",
        _ => $"Scene tree read in part: {Links:N0} parent links from {Transforms:N0} Transforms; {NotRead.Count} refused.",
    };
}

/// <summary>
/// Reads the tree of a game's scenes and prefabs from its Transforms and RectTransforms: each names its
/// GameObject and its parent Transform; the parent's GameObject is read from that Transform.
/// Same result as the prototype's step (Inventory, "the tree"), proven against it by the comparison bench.
/// </summary>
public static class SceneTree
{
    public static SceneTreeReading Read(string dataFolder, string? engineVersion = null, Action<int, int>? progress = null)
    {
        var transform = new LayoutChoice(ObjectLayouts.TransformClassId);
        var rect = new LayoutChoice(ObjectLayouts.RectTransformClassId);
        var walkers = new Dictionary<IReadOnlyList<TypeNode>, ObjectWalker>();

        var files = new List<SceneTreeFile>();
        string? currentKey = null;
        var objectOf = new Dictionary<long, long>();   // Transform id -> its GameObject id
        var fatherOf = new Dictionary<long, long>();   // Transform id -> parent Transform id (same file)
        string currentFile = "";
        string? currentInner = null;
        int transforms = 0, elsewhere = 0, missing = 0;

        void Close()
        {
            if (currentKey is null) return;
            var parents = new Dictionary<long, long>();
            foreach (var (t, father) in fatherOf)
            {
                if (objectOf.TryGetValue(father, out long parentObject)) parents[objectOf[t]] = parentObject;
                else missing++;
            }
            if (parents.Count > 0) files.Add(new SceneTreeFile(currentFile, currentInner, parents));
            objectOf.Clear();
            fatherOf.Clear();
        }

        var walk = DataFolderWalk.Run(dataFolder, new[] { ObjectLayouts.TransformClassId, ObjectLayouts.RectTransformClassId },
            engineVersion, o =>
        {
            // The walk hands over a file's objects together, file after file.
            string key = o.Where;
            if (key != currentKey)
            {
                Close();
                currentKey = key;
                currentFile = o.File;
                currentInner = o.Inner;
            }

            var (tree, _) = (o.Info.ClassId == ObjectLayouts.TransformClassId ? transform : rect).For(o);
            if (!walkers.TryGetValue(tree, out var walker)) walkers[tree] = walker = new ObjectWalker(tree);

            var links = new LinksVisitor();
            walker.Walk(new UnityFileReader(o.Stream, o.Serialized.BigEndian), o.Info.Start, o.Info.Start + o.Info.Size, links, "Transform");

            if (links.GameObject is not { } owner)
                throw new UnityFileFormatException($"Transform {o.Info.PathId} has no m_GameObject in its layout");
            if (owner.FileId != 0)
                throw new UnityFileFormatException($"Transform {o.Info.PathId} belongs to a GameObject of another file (file id {owner.FileId}); not followed");

            transforms++;
            objectOf[o.Info.PathId] = owner.PathId;
            if (links.Father is { } father && father.PathId != 0)
            {
                if (father.FileId == 0) fatherOf[o.Info.PathId] = father.PathId;
                else elsewhere++;
            }
        }, progress);
        Close();

        var newer = new HashSet<string>(transform.NewerThanTable, StringComparer.Ordinal);
        newer.UnionWith(rect.NewerThanTable);
        return new SceneTreeReading(files, transforms, elsewhere, missing, walk, newer);
    }

    private sealed class LinksVisitor : IObjectVisitor
    {
        public (int FileId, long PathId)? GameObject, Father;

        public void Value(in FieldSite site, object value) { }

        public void Pointer(in FieldSite site, int fileId, long pathId)
        {
            if (site.Path == "m_GameObject") GameObject = (fileId, pathId);
            else if (site.Path == "m_Father") Father = (fileId, pathId);
        }

        public void Skipped(in FieldSite site, long length) { }
    }
}
