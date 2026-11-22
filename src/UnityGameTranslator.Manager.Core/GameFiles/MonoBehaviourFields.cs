using UnityGameTranslator.Common.UnityFiles;

namespace UnityGameTranslator.Manager.Core.GameFiles;

/// <summary>One string field of a MonoBehaviour, with where it was met — handed over and not kept.</summary>
/// <param name="Class">The script's class, "Namespace.Name".</param>
/// <param name="Path">The concrete path in the object: <c>items.Array[3].name</c>, <c>references[7]&lt;Foo&gt;.label</c>.</param>
/// <param name="Owner">The class that declares the field, by its short name (no namespace): the one a recipe or a template writes.</param>
/// <param name="Field">The field's name.</param>
/// <param name="Instance">Which serialized file of the walk it was in (<see cref="WalkedObject.Instance"/>).</param>
public readonly record struct StringField(string File, string? Inner, long PathId, string ObjectName, string Class,
                                          string Path, string Owner, string Field, string Value, int Instance = 0);

/// <summary>An array of bytes in a field of a MonoBehaviour — a serializer's data, perhaps a sheet of texts — handed to the peeling (<see cref="TextDeciphering"/>). A picture, a sound or a font is never handed over (<see cref="FileSignatures"/>).</summary>
public sealed record FieldBytes(string File, string? Inner, long PathId, string ObjectName, string Class, string Path, byte[] Bytes);

/// <summary>
/// Every primitive of one MonoBehaviour that holds text — what a recipe's `where` reads, what the units' neighbours
/// are made of: concrete path to value, as text, in the order of the object's fields. A path met twice keeps its
/// first place and its last value.
/// </summary>
/// <param name="Values">Strings as they are, booleans "True"/"False", numbers in the format the caller asked for.</param>
/// <param name="Instance">Which serialized file of the walk it was in (<see cref="WalkedObject.Instance"/>).</param>
public sealed record AssetPrimitives(string File, string? Inner, long PathId, string ObjectName, string Class,
                                     IReadOnlyList<KeyValuePair<string, string>> Values, int Instance = 0);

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
    /// <param name="primitives">When given, called for each object that holds text with all its primitives (see <see cref="AssetPrimitives"/>).</param>
    /// <param name="numbers">How floating-point values are written into <see cref="AssetPrimitives"/>; invariant when null (never the machine's culture).</param>
    public static FieldsReading Read(string dataFolder, Action<StringField> visit, string? engineVersion = null,
                                     Action<int, int>? progress = null, Action<AssetPrimitives>? primitives = null,
                                     IFormatProvider? numbers = null, Action<FieldBytes>? bytes = null)
    {
        numbers ??= System.Globalization.CultureInfo.InvariantCulture;
        // the types of the game's code: its assemblies when it is Mono, its metadata (through LibCpp2IL, held while the objects are read) when it is IL2CPP
        string game = Path.GetDirectoryName(dataFolder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) ?? dataFolder;
        string managed = Path.Combine(dataFolder, "Managed");
        Il2CppLibrary? library = null;
        ITypeSource sharedTypes;
        if (File.Exists(Path.Combine(game, "GameAssembly.dll")))
        {
            library = Il2CppLibrary.Load(game, dataFolder);
            sharedTypes = new Il2CppTypes();
        }
        else
        {
            if (!Directory.Exists(managed))
                throw new DirectoryNotFoundException("no Managed folder in " + dataFolder + ": this reads games of the Mono runtime");
            sharedTypes = new ManagedTypes(new ManagedAssemblies(managed));
        }

        try
        {
            return ReadObjects(dataFolder, visit, engineVersion, progress, primitives, numbers, sharedTypes, bytes);
        }
        finally
        {
            library?.Dispose();
        }
    }

    private static FieldsReading ReadObjects(string dataFolder, Action<StringField> visit, string? engineVersion, Action<int, int>? progress,
                                             Action<AssetPrimitives>? primitives, IFormatProvider numbers, ITypeSource sharedTypes,
                                             Action<FieldBytes>? bytes)
    {
        var scripts = ScriptIndex.Build(dataFolder, engineVersion);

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
            var visitor = new FieldVisitor(o, primitives is not null, numbers, wantsBytes: bytes is not null);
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
                    var header = new FieldVisitor(o, false, numbers);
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
                        .Walk(new UnityFileReader(o.Stream, o.Serialized.BigEndian), o.Info.Start, end, visitor, ShortName(script.FullName));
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
            strings += visitor.Flush(script.FullName, visit, primitives, bytes);
            if (done.RegistryNotRead is { } unread)
            {
                registriesUnread++;
                refused.Add(new FieldsRefusal(o.Where, o.Info.PathId, script.FullName, "read except its registry of references: " + unread));
            }
        }, progress);

        return new FieldsReading(walk, scripts, refused, objects, read, registriesUnread, strings);
    }

    /// <summary>The class name after the last dot: the owner of the fields its own declaration holds.</summary>
    private static string ShortName(string fullName) => fullName.Substring(fullName.LastIndexOf('.') + 1);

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
    private sealed class FieldVisitor : IObjectVisitor, IObjectBytesVisitor
    {
        private readonly bool _wantsBytes;
        private readonly List<(string Path, byte[] Bytes)> _bytes = new();
        private readonly WalkedObject _o;
        private readonly List<(string Path, string Owner, string Field, string Value)> _pending = new();
        private readonly List<KeyValuePair<string, string>>? _prims;
        private readonly IFormatProvider _numbers;
        private string _name = "";

        public (int FileId, long PathId)? Script;

        public FieldVisitor(WalkedObject o, bool keepPrimitives, IFormatProvider numbers, bool wantsBytes = false)
        {
            _o = o;
            _wantsBytes = wantsBytes;
            _numbers = numbers;
            if (keepPrimitives) _prims = new List<KeyValuePair<string, string>>();
        }

        public void Value(in FieldSite site, object value)
        {
            _prims?.Add(new KeyValuePair<string, string>(site.Path, AsText(value)));
            if (value is not string text) return;
            if (site.Path == "m_Name") { _name = text; return; }
            _pending.Add((site.Path, site.Owner, site.Field, text));
        }

        public void Pointer(in FieldSite site, int fileId, long pathId)
        {
            if (site.Path == "m_Script") Script = (fileId, pathId);
            // a reference is two primitives in the object's tree: the file it points into and the object in it
            _prims?.Add(new KeyValuePair<string, string>(site.Path + ".m_FileID", fileId.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            _prims?.Add(new KeyValuePair<string, string>(site.Path + ".m_PathID", pathId.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        private string AsText(object value) => value switch
        {
            string s => s,
            bool b => b ? "True" : "False",
            IFormattable f => f.ToString(null, _numbers),
            _ => value.ToString() ?? "",
        };

        public void Skipped(in FieldSite site, long length) { }

        // the bytes of an array of a field: a serializer's data is peeled for texts, a picture or a sound never held
        public bool Wants(in FieldSite site, int length) => _wantsBytes && length > 0;

        public void Bytes(in FieldSite site, byte[] bytes)
        {
            if (FileSignatures.KnownMedia(bytes) is null) _bytes.Add((site.Path, bytes));
        }

        public int Flush(string cls, Action<StringField> visit, Action<AssetPrimitives>? primitives, Action<FieldBytes>? bytes = null)
        {
            if (bytes is not null)
                foreach (var (path, data) in _bytes) bytes(new FieldBytes(_o.File, _o.Inner, _o.Info.PathId, _name, cls, path, data));
            // an object whose type tree the file kept was walked before its class was known: its own fields were owned by "MonoBehaviour"
            string own = ShortName(cls);
            foreach (var (path, owner, field, value) in _pending)
                visit(new StringField(_o.File, _o.Inner, _o.Info.PathId, _name, cls, path, owner == "MonoBehaviour" ? own : owner, field, value, _o.Instance));

            // an object with no text is not an asset of the inventory
            if (primitives is not null && _prims is not null && _pending.Any(p => p.Value.Any(char.IsLetter)))
            {
                var order = new List<string>();
                var last = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var (path, value) in _prims)
                {
                    if (!last.ContainsKey(path)) order.Add(path);
                    last[path] = value;
                }
                primitives(new AssetPrimitives(_o.File, _o.Inner, _o.Info.PathId, _name, cls,
                    order.Select(p => new KeyValuePair<string, string>(p, last[p])).ToList(), _o.Instance));
            }
            return _pending.Count;
        }
    }
}
