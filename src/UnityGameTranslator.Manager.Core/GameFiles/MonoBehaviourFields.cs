using UnityGameTranslator.Common.UnityFiles;

namespace UnityGameTranslator.Manager.Core.GameFiles;

/// <summary>One string field of a MonoBehaviour, with where it was met — handed over and not kept.</summary>
/// <param name="Class">The script's class, "Namespace.Name".</param>
/// <param name="Path">The concrete path in the object: <c>items.Array[3].name</c>, <c>references[7]&lt;Foo&gt;.label</c>.</param>
/// <param name="Owner">The class that declares the field.</param>
/// <param name="Field">The field's name.</param>
public readonly record struct StringField(string File, string? Inner, long PathId, string ObjectName, string Class,
                                          string Path, string Owner, string Field, string Value);

/// <summary>An object whose fields were not read, with why — never read in part.</summary>
public sealed record FieldsRefusal(string Where, long PathId, string Class, string Reason)
{
    public override string ToString() => $"{Where} #{PathId} ({Class}): {Reason}";
}

/// <summary>What a reading of the MonoBehaviours' strings did, with every object it could not read named.</summary>
public sealed class FieldsReading
{
    internal FieldsReading(WalkResult walk, ScriptIndex scripts, IReadOnlyList<FieldsRefusal> refused, int objects, int read, int registriesUnread, long strings)
    {
        Walk = walk;
        Scripts = scripts;
        Refused = refused;
        Objects = objects;
        ObjectsRead = read;
        RegistriesNotRead = registriesUnread;
        Strings = strings;
    }

    public WalkResult Walk { get; }
    public ScriptIndex Scripts { get; }

    /// <summary>MonoBehaviours whose fields were NOT read (or not whole), each with why.</summary>
    public IReadOnlyList<FieldsRefusal> Refused { get; }

    public int Objects { get; }

    /// <summary>Objects read, whole except for a registry the reason says was not read (<see cref="RegistriesNotRead"/>).</summary>
    public int ObjectsRead { get; }

    public int RegistriesNotRead { get; }
    public long Strings { get; }

    public ReadVerdict Verdict =>
        ObjectsRead > 0 ? (Refused.Count == 0 && !Scripts.Walk.NotRead.Any() && !Walk.NotRead.Any() ? ReadVerdict.Read : ReadVerdict.ReadInPart)
        : (Refused.Count > 0 || Walk.NotRead.Count > 0 || Scripts.Walk.NotRead.Count > 0) ? ReadVerdict.NotRead
        : ReadVerdict.NothingToRead;
}

/// <summary>
/// The string fields of every MonoBehaviour of a Mono game: the class of each (<see cref="MonoBehaviourScripts"/>),
/// its fields from the file's own type tree when it kept one, else shaped from the game's own assemblies
/// (<see cref="ClassShapes"/>), read with the socle's <see cref="ObjectWalker"/>, each string handed over.
///
/// 🔴 An object that cannot be read — a class this cannot shape, bytes that are not its layout — is
/// REFUSED and named, and none of its strings is handed over; a registry that cannot be read is
/// counted and said.
/// </summary>
public static class MonoBehaviourFields
{
    public static FieldsReading Read(string dataFolder, Action<StringField> visit, string? engineVersion = null,
                                     Action<int, int>? progress = null)
    {
        string managed = Path.Combine(dataFolder, "Managed");
        if (!Directory.Exists(managed))
            throw new DirectoryNotFoundException("no Managed folder in " + dataFolder + ": this reads games of the Mono runtime");

        var scripts = ScriptIndex.Build(dataFolder, engineVersion);
        var sharedTypes = new ManagedTypes(new ManagedAssemblies(managed));

        var choice = new LayoutChoice(ObjectLayouts.MonoBehaviourClassId);
        var shapesByVersion = new Dictionary<ulong, ClassShapes>();
        var trees = new Dictionary<(string Class, IReadOnlyList<TypeNode> Header, ulong Version), IReadOnlyList<TypeNode>>();
        var walkers = new Dictionary<(IReadOnlyList<TypeNode>, ulong), ObjectWalker>();
        var referenced = new Dictionary<(ulong, string), IReadOnlyList<TypeNode>?>();
        var refused = new List<FieldsRefusal>();
        int objects = 0, read = 0, registriesUnread = 0;
        long strings = 0;

        string? currentFile = null;

        var walk = DataFolderWalk.Run(dataFolder, ObjectLayouts.MonoBehaviourClassId, engineVersion, o =>
        {
            objects++;

            // A walker and the tree it walks are worth keeping while a file's objects come (many share a class), not
            // for the whole game: a game holds tens of thousands of classes and each walker is some KB. The walk hands
            // a file's objects together, so a new file is the event that ends their use.
            if (o.Where != currentFile)
            {
                currentFile = o.Where;
                walkers.Clear();
                trees.Clear();
            }
            var (layout, whole) = choice.For(o);
            long end = o.Info.Start + o.Info.Size;

            if (!shapesByVersion.TryGetValue(o.VersionKey, out var shapes))
                shapesByVersion[o.VersionKey] = shapes = new ClassShapes(sharedTypes, o.VersionKey);

            // Which class this is: the header's m_Script. With a type tree the file kept, the header is part
            // of the one walk; otherwise it is read first, and the fields are walked once the class is known.
            var visitor = new FieldVisitor(o);
            ScriptName? script = null;
            string? why = null;
            ObjectWalk done;

            try
            {
                if (whole)
                {
                    done = WalkerFor(walkers, layout, o.VersionKey, shapes, referenced)
                        .Walk(new UnityFileReader(o.Stream, o.Serialized.BigEndian), o.Info.Start, end, visitor, "MonoBehaviour");
                    script = scripts.Find(ScriptIndex.KeyOf(o.File, o.Inner), o.Serialized, visitor.Script?.FileId ?? 0, visitor.Script?.PathId ?? 0, out why);
                }
                else
                {
                    var header = new FieldVisitor(o);
                    WalkerFor(walkers, layout, o.VersionKey, shapes, referenced)
                        .Walk(new UnityFileReader(o.Stream, o.Serialized.BigEndian), o.Info.Start, end, header, "MonoBehaviour", wholeObject: false);
                    if (header.Script is not { } pointer)
                        throw new UnityFileFormatException($"MonoBehaviour {o.Info.PathId} has no m_Script in its layout");

                    script = scripts.Find(ScriptIndex.KeyOf(o.File, o.Inner), o.Serialized, pointer.FileId, pointer.PathId, out why);
                    if (script is null)
                    {
                        refused.Add(new FieldsRefusal(o.Where, o.Info.PathId, "?", why ?? "its class is not known"));
                        return;
                    }

                    var shape = shapes.Of(script.Assembly, script.NameSpace, script.Class, out var shapeWhy);
                    if (shape is null)
                    {
                        refused.Add(new FieldsRefusal(o.Where, o.Info.PathId, script.FullName, shapeWhy ?? "its fields cannot be shaped"));
                        return;
                    }

                    var key = (script.FullName, layout, o.VersionKey);
                    if (!trees.TryGetValue(key, out var tree))
                    {
                        var all = new List<TypeNode>(layout);
                        all.AddRange(shape.Fields);
                        trees[key] = tree = all;
                    }

                    done = WalkerFor(walkers, tree, o.VersionKey, shapes, referenced)
                        .Walk(new UnityFileReader(o.Stream, o.Serialized.BigEndian), o.Info.Start, end, visitor, script.FullName);
                }
            }
            catch (UnityFileFormatException ex)
            {
                // What was handed to the visitor belongs to an object that is refused: dropped.
                refused.Add(new FieldsRefusal(o.Where, o.Info.PathId, script?.FullName ?? "?", ex.Message));
                return;
            }

            if (script is null)
            {
                refused.Add(new FieldsRefusal(o.Where, o.Info.PathId, "?", why ?? "its class is not known"));
                return;
            }

            read++;
            strings += visitor.Flush(script.FullName, visit);
            if (done.RegistryNotRead is { } unread)
            {
                registriesUnread++;
                refused.Add(new FieldsRefusal(o.Where, o.Info.PathId, script.FullName, "read except its registry of references: " + unread));
            }
        }, progress);

        return new FieldsReading(walk, scripts, refused, objects, read, registriesUnread, strings);
    }

    private static ObjectWalker WalkerFor(Dictionary<(IReadOnlyList<TypeNode>, ulong), ObjectWalker> walkers, IReadOnlyList<TypeNode> tree,
                                          ulong version, ClassShapes shapes, Dictionary<(ulong, string), IReadOnlyList<TypeNode>?> referenced)
    {
        // The resolver depends on the version (the shapes do), so a walker is one per tree and version.
        if (!walkers.TryGetValue((tree, version), out var walker))
            walkers[(tree, version)] = walker = new ObjectWalker(tree, (cls, ns, asm) => ReferencedTree(referenced, shapes, version, asm, ns, cls));
        return walker;
    }

    // The tree of a class a [SerializeReference] names: its fields alone, with no registry of its own.
    private static IReadOnlyList<TypeNode>? ReferencedTree(Dictionary<(ulong, string), IReadOnlyList<TypeNode>?> cache, ClassShapes shapes,
                                                           ulong version, string assembly, string nameSpace, string className)
    {
        var key = (version, assembly + "|" + nameSpace + "|" + className);
        if (cache.TryGetValue(key, out var known)) return known;

        var shape = shapes.Of(assembly, nameSpace, className, out _);
        IReadOnlyList<TypeNode>? tree = null;
        if (shape is not null)
        {
            var nodes = new List<TypeNode> { new TypeNode(0, className, "Base", -1, 0, 0) };
            nodes.AddRange(shape.Fields.Where(n => n.Type != "ManagedReferencesRegistry"));
            tree = nodes;
        }
        cache[key] = tree;
        return tree;
    }

    /// <summary>Collects an object's strings and its script reference; handed over only when the object is known to be whole.</summary>
    private sealed class FieldVisitor : IObjectVisitor
    {
        private readonly WalkedObject _o;
        private readonly List<(string Path, string Owner, string Field, string Value)> _pending = new();
        private string _name = "";

        public (int FileId, long PathId)? Script;

        public FieldVisitor(WalkedObject o) { _o = o; }

        public void Value(in FieldSite site, object value)
        {
            if (value is not string text) return;
            if (site.Path == "m_Name") { _name = text; return; }
            _pending.Add((site.Path, site.Owner, site.Field, text));
        }

        public void Pointer(in FieldSite site, int fileId, long pathId)
        {
            if (site.Path == "m_Script") Script = (fileId, pathId);
        }

        public void Skipped(in FieldSite site, long length) { }

        public int Flush(string cls, Action<StringField> visit)
        {
            foreach (var (path, owner, field, value) in _pending)
                visit(new StringField(_o.File, _o.Inner, _o.Info.PathId, _name, cls, path, owner, field, value));
            return _pending.Count;
        }
    }
}
