using System.Reflection;
using System.Reflection.Metadata;
using UnityGameTranslator.Common.UnityFiles;
using static UnityGameTranslator.Manager.Core.GameFiles.ShapeBuilder;

namespace UnityGameTranslator.Manager.Core.GameFiles;

/// <summary>A Unity version as the serialization rules ask about it: a number and its kind of release.</summary>
internal readonly record struct EngineVersion(int Major, int Minor, int Patch, char Kind, int Number)
{
    // The key's layout is UnityVersions.Key's: major, minor, patch on 16 bits each, then the kind and its number.
    public static EngineVersion Of(ulong key)
    {
        int kind = (int)((key >> 8) & 0xFF);
        return new EngineVersion((int)((key >> 48) & 0xFFFF), (int)((key >> 32) & 0xFFFF), (int)((key >> 16) & 0xFFFF),
                                 "abcfpx"[Math.Min(kind, 5)], (int)(key & 0xFF));
    }

    public bool AtLeast(int major, int minor = 0) => Major > major || (Major == major && Minor >= minor);
}

/// <summary>The fields of one class as Unity serializes them, in the order and shape of a type tree.</summary>
/// <param name="Fields">Nodes at depth 1 and below, with the class's fields and its bases' — the header comes from the layout of the class of the object.</param>
/// <param name="UsesManagedReference">One field is a <c>[SerializeReference]</c>: the object ends with a registry of the objects they name.</param>
public sealed record ClassShape(IReadOnlyList<TypeNode> Fields, bool UsesManagedReference);

/// <summary>
/// What Unity serializes of a class of the game — read from the class's declaration in the game's own
/// assemblies (<c>System.Reflection.Metadata</c>: nothing is loaded or run), by the rules the engine
/// follows. The only way to read a MonoBehaviour's fields in a release build, which keeps no type tree.
///
/// 🔴 **A rule here is a fact about Unity, and the engine's rules are not ours to simplify.** The list
/// is the one AssetsTools.NET's generator follows (read from its source, 2026-11-13), with the three
/// corrections the prototype's inventory made to it (analyse/smart-lecture-du-jeu.md): a field of a
/// multidimensional array is not serialized; a <c>[SerializeReference]</c> field of its own declaring
/// type IS; the registry of referenced objects is written once, after the last field.
///
/// ⚠ A class this cannot shape is REFUSED, by name (<see cref="ManagedTypeException"/>) — a field
/// whose type is in an assembly the game does not hold, a built-in type with no layout here. Leaving
/// the field out would read every byte after it wrongly.
/// </summary>
public sealed class ClassShapes
{
    private readonly ManagedTypes _types;
    private readonly EngineVersion _version;
    private readonly Dictionary<string, (ClassShape? Shape, string? Why)> _cache = new(StringComparer.Ordinal);

    public ClassShapes(string managedFolder, ulong versionKey)
    {
        _types = new ManagedTypes(new ManagedAssemblies(managedFolder));
        _version = EngineVersion.Of(versionKey);
    }

    /// <summary>
    /// Shapes for one Unity version over assemblies already read: the game's DLLs do not depend on the
    /// version of the file that holds an object, and a game's bundles can name a dozen of them — each
    /// reading its own copy of every DLL held tens of megabytes apiece.
    /// </summary>
    internal ClassShapes(ManagedTypes types, ulong versionKey)
    {
        _types = types;
        _version = EngineVersion.Of(versionKey);
    }

    /// <summary>The shape of a class, or why it cannot be said. Remembered.</summary>
    public ClassShape? Of(string assembly, string nameSpace, string className, out string? why)
    {
        string key = assembly + "|" + nameSpace + "|" + className;
        if (!_cache.TryGetValue(key, out var known))
        {
            try
            {
                var type = _types.Find(assembly, nameSpace, className);
                known = (new Builder(_types, _version).Build(type), null);
            }
            catch (ManagedTypeException ex) { known = (null, ex.Message); }
            _cache[key] = known;
        }
        why = known.Why;
        return known.Shape;
    }

    // ---------------------------------------------------------------- the rules

    private sealed class Builder
    {
        private readonly ManagedTypes _types;
        private readonly EngineVersion _v;

        public Builder(ManagedTypes types, EngineVersion version) { _types = types; _v = version; }

        private static readonly HashSet<string> BaseStops = new()
        {
            "System.Object", "UnityEngine.Object", "UnityEngine.MonoBehaviour", "UnityEngine.ScriptableObject",
        };

        // Assemblies Unity does not serialize the types of.
        private static readonly HashSet<string> Blacklisted = new(StringComparer.Ordinal)
        {
            "mscorlib", "netstandard", "System.Core", "System", "System.Private.CoreLib", "System.Collections", "System.Collections.NonGeneric",
        };

        private int SerializationLimit =>
            _v.Major > 2020 || (_v.Major == 2020 && (_v.Minor > 1 || (_v.Minor == 1 && _v.Patch >= 4))) || (_v.Major == 2019 && _v.Minor == 4 && _v.Patch >= 9)
                ? 10 : 7;

        public ClassShape Build(ClassRepr type)
        {
            bool uses = false;
            var fields = new List<ShapeNode>();
            Load(type, fields, SerializationLimit, true, ref uses);
            if (uses) fields.Add(new ShapeNode { Name = "references", Type = "ManagedReferencesRegistry" });
            return new ClassShape(Flatten(fields, 1), uses);
        }

        private void Load(ClassRepr type, List<ShapeNode> into, int depth, bool isRecursiveCall, ref bool uses)
        {
            if (!isRecursiveCall) depth--;

            switch (_types.BaseOf(type))
            {
                case ClassRepr b when !BaseStops.Contains(b.FullName):
                    Load((ClassRepr)ManagedTypes.Substitute(b, type.Args), into, depth, true, ref uses);
                    break;
                case UnresolvedRepr u:
                    throw new ManagedTypeException($"{type.FullName}: its base type cannot be placed ({u.Why})");
            }

            into.AddRange(ReadTypes(type, depth, ref uses));
        }

        private static bool IsList(ClassRepr c) => c.FullName == "System.Collections.Generic.List`1";

        private bool HasAttribute(ClassRepr owner, FieldDefinition field, string fullName) =>
            _types.AttributeNames(owner.Assembly, field.GetCustomAttributes()).Contains(fullName);

        private List<(FieldDefinition Field, TypeRepr Solid, bool IsListOrArray)> Acceptable(ClassRepr type, int depth)
        {
            var valid = new List<(FieldDefinition, TypeRepr, bool)>();
            var reader = type.Assembly.Reader;

            foreach (var handle in type.Definition.GetFields())
            {
                var field = reader.GetFieldDefinition(handle);
                var attributes = field.Attributes;

                bool isPublic = (attributes & FieldAttributes.FieldAccessMask) == FieldAttributes.Public;
                bool named = HasAttribute(type, field, "UnityEngine.SerializeField") || HasAttribute(type, field, "UnityEngine.SerializeReference");
                if (!isPublic && !named) continue;
                if ((attributes & (FieldAttributes.Static | FieldAttributes.NotSerialized | FieldAttributes.InitOnly | FieldAttributes.Literal)) != 0) continue;

                var repr = ManagedTypes.Substitute(_types.DecodeField(type, field), type.Args);
                bool collection = false;
                TypeRepr solid = repr;

                if (repr is ArrayRepr array)
                {
                    // Unity never serializes an array of rank above one (correction of the prototype).
                    if (array.Rank > 1) continue;
                    collection = true;
                    solid = ManagedTypes.Substitute(array.Element, type.Args);
                }
                else if (repr is ClassRepr list && IsList(list) && list.Args.Count == 1)
                {
                    collection = true;
                    solid = list.Args[0];
                }

                if (collection)
                {
                    // Collections are not serialized at and past the limit, nor are collections of collections.
                    if (depth < 0) continue;
                    if (solid is ArrayRepr || (solid is ClassRepr inner && IsList(inner))) continue;
                }
                else if (solid is ClassRepr same && same.FullName == type.FullName && !_types.DerivesFromUnityObject(type)
                         && !HasAttribute(type, field, "UnityEngine.SerializeReference"))
                {
                    // A field of its own declaring type is not serialized — unless it is a [SerializeReference]
                    // (correction of the prototype: references may form cycles, that is what they are for).
                    continue;
                }

                if (solid is UnresolvedRepr u)
                    throw new ManagedTypeException($"{type.FullName}.{reader.GetString(field.Name)}: its type cannot be placed ({u.Why})");
                if (solid is ParamRepr)
                    throw new ManagedTypeException($"{type.FullName}.{reader.GetString(field.Name)}: its type is a generic parameter nobody gave an argument");

                if (IsValidDef(type, field, solid, depth)) valid.Add((field, solid, collection));
            }
            return valid;
        }

        private bool IsValidDef(ClassRepr owner, FieldDefinition field, TypeRepr solid, int depth)
        {
            bool referenced = HasAttribute(owner, field, "UnityEngine.SerializeReference");

            if (solid is PrimitiveRepr p)
            {
                if (p.FullName == "System.String") return true;
                if (p.FullName == "System.Object")
                    return referenced && !(_v.Major == 2019 && _v.Minor == 3 && _v.Patch < 8);
                return p.FullName is not ("System.IntPtr" or "System.UIntPtr");
            }

            var type = (ClassRepr)solid;
            if (type.GenericParameterCount > 0 && _v.Major < 2020) return false;

            if (_types.IsEnum(type))
            {
                string underlying = _types.EnumUnderlying(type);
                return underlying != "System.Int64" && underlying != "System.UInt64";
            }

            if (depth < 0)
                return _types.IsValueType(type) && (ManagedTypes.IsSerializable(type) || BuiltinTypes.Knows(type.FullName));

            if (_types.DerivesFromUnityObject(type) || BuiltinTypes.Knows(type.FullName)) return true;

            if (referenced) return !_types.IsValueType(type) && type.GenericParameterCount == 0;

            if (Blacklisted.Contains(ManagedTypes.AssemblyName(type))) return false;

            return !ManagedTypes.IsAbstract(type) && ManagedTypes.IsSerializable(type);
        }

        private List<ShapeNode> ReadTypes(ClassRepr type, int depth, ref bool uses)
        {
            var nodes = new List<ShapeNode>();
            var reader = type.Assembly.Reader;

            foreach (var (field, solid, collection) in Acceptable(type, depth))
            {
                string name = reader.GetString(field.Name);
                ShapeNode node;
                bool primitive = false, text = false, pointer = false;

                if (solid is PrimitiveRepr p)
                {
                    if (p.FullName == "System.String") { node = Str(name); text = true; }
                    else if (p.FullName == "System.Object")
                    {
                        uses = true;
                        node = new ShapeNode { Name = name, Type = "managedReference", Kids = { _v.AtLeast(2021, 2) ? Long("rid") : Int("id") } };
                    }
                    else { node = PrimitiveNode(name, p.FullName); primitive = true; }
                }
                else
                {
                    var c = (ClassRepr)solid;
                    if (_types.IsEnum(c)) { node = PrimitiveNode(name, _types.EnumUnderlying(c)); primitive = true; }
                    else if (_types.DerivesFromUnityObject(c))
                    {
                        node = new ShapeNode { Name = name, Type = "PPtr<$" + c.Name + ">", Kids = PPtrKids() };
                        pointer = true;
                    }
                    else if (HasAttribute(type, field, "UnityEngine.SerializeReference"))
                    {
                        uses = true;
                        node = new ShapeNode { Name = name, Type = "managedReference", Kids = { _v.AtLeast(2021, 2) ? Long("rid") : Int("id") } };
                    }
                    else
                    {
                        node = new ShapeNode { Name = name, Type = c.Name };
                        if (BuiltinTypes.Knows(c.FullName) && !BuiltinTypes.IsFromAssembly(c.FullName))
                        {
                            node.Kids = BuiltinTypes.Fields(c.FullName, _v, PPtrKids);

                            // A PropertyName is one string in the versions that write it so, whatever its template says.
                            if (c.FullName == "UnityEngine.PropertyName" && node.Kids.Count == 1 && node.Kids[0].Type == "string")
                                node = Str(name);
                        }
                        else if (ManagedTypes.IsSerializable(c) || BuiltinTypes.Knows(c.FullName))
                        {
                            var inner = new List<ShapeNode>();
                            Load(c, inner, depth, false, ref uses);
                            node.Kids = inner;
                        }
                    }
                }

                if (collection)
                    node = primitive || text || pointer || node.Type == "managedReference" ? Vector(node) : VectorWithType(node);
                nodes.Add(node);
            }
            return nodes;
        }

        private static ShapeNode PrimitiveNode(string name, string fullName) => fullName switch
        {
            "System.Boolean" => Prim(name, "UInt8", 1, aligned: true),
            "System.SByte" => Prim(name, "SInt8", 1, aligned: true),
            "System.Byte" => Prim(name, "UInt8", 1, aligned: true),
            "System.Char" => Prim(name, "UInt16", 2, aligned: true),
            "System.Int16" => Prim(name, "SInt16", 2, aligned: true),
            "System.UInt16" => Prim(name, "UInt16", 2, aligned: true),
            "System.Int32" => Int(name),
            "System.UInt32" => UInt(name),
            "System.Int64" => Long(name),
            "System.UInt64" => Prim(name, "UInt64", 8),
            "System.Double" => Prim(name, "double", 8),
            "System.Single" => Float(name),
            _ => throw new ManagedTypeException($"a field of type {fullName}"),
        };

        private List<ShapeNode> PPtrKids() => _v.Major >= 5
            ? new List<ShapeNode> { Int("m_FileID"), Long("m_PathID") }
            : new List<ShapeNode> { Int("m_FileID"), Int("m_PathID") };
    }
}

/// <summary>The nodes Unity writes for the shapes every class is made of: primitives, strings, arrays.</summary>
internal static class ShapeBuilder
{
    internal static ShapeNode Prim(string name, string type, int size, bool aligned = false) =>
        new ShapeNode { Name = name, Type = type, Size = size, Meta = aligned ? 0x4000u : 0u };

    internal static ShapeNode Int(string name) => Prim(name, "int", 4);
    internal static ShapeNode UInt(string name) => Prim(name, "unsigned int", 4);
    internal static ShapeNode Long(string name) => Prim(name, "SInt64", 8);
    internal static ShapeNode Float(string name) => Prim(name, "float", 4);
    internal static ShapeNode Bool(string name, bool aligned = false) => Prim(name, "bool", 1, aligned);
    internal static ShapeNode UShort(string name) => Prim(name, "UInt16", 2);
    internal static ShapeNode Byte(string name, bool aligned = false) => Prim(name, "UInt8", 1, aligned);
    internal static ShapeNode SByte(string name) => Prim(name, "SInt8", 1);

    internal static ShapeNode ArrayOf(ShapeNode data)
    {
        // The element is "data", never aligned by itself: the array is, once, after all its elements.
        var element = data.Clone();
        element.Name = "data";
        element.Meta &= ~0x4000u;
        return new ShapeNode { Name = "Array", Type = "Array", TypeFlags = 1, Meta = 0x4001, Kids = { Int("size"), element } };
    }

    internal static ShapeNode Str(string name) => new ShapeNode
    {
        Name = name, Type = "string", Meta = 0x8001,
        Kids = { ArrayOf(Prim("data", "char", 1)) },
    };

    internal static ShapeNode Vector(ShapeNode field) => new ShapeNode { Name = field.Name, Type = "vector", Kids = { ArrayOf(field) } };
    internal static ShapeNode VectorWithType(ShapeNode field) => new ShapeNode { Name = field.Name, Type = field.Type, Kids = { ArrayOf(field) } };

    internal static List<TypeNode> Flatten(IEnumerable<ShapeNode> roots, int depth)
    {
        var list = new List<TypeNode>();
        void Add(ShapeNode n, int d)
        {
            list.Add(new TypeNode(d, n.Type, n.Name, n.Size, n.TypeFlags, n.Meta));
            foreach (var kid in n.Kids) Add(kid, d + 1);
        }
        foreach (var root in roots) Add(root, depth);
        return list;
    }
}
