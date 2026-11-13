using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace UnityGameTranslator.Manager.Core.GameFiles;

/// <summary>A type of the game's code that cannot be said, with why — never a guess in its place.</summary>
public sealed class ManagedTypeException : Exception
{
    public ManagedTypeException(string message) : base(message) { }
}

/// <summary>One assembly of a game's Managed folder, read from its metadata alone (nothing is loaded or run).</summary>
internal sealed class ManagedAssembly
{
    private readonly PEReader _pe;
    private readonly Dictionary<(string NameSpace, string Name), TypeDefinitionHandle> _top = new();
    private readonly Dictionary<(string NameSpace, string Name), EntityHandle> _forwarded = new();

    public string Name { get; }
    public MetadataReader Reader { get; }

    public ManagedAssembly(string name, byte[] bytes)
    {
        Name = name;
        _pe = new PEReader(ImmutableArray.Create(bytes));
        if (!_pe.HasMetadata) throw new ManagedTypeException($"{name} holds no .NET metadata");
        Reader = _pe.GetMetadataReader();

        foreach (var handle in Reader.TypeDefinitions)
        {
            var type = Reader.GetTypeDefinition(handle);
            if (!type.GetDeclaringType().IsNil) continue;
            _top[(Reader.GetString(type.Namespace), Reader.GetString(type.Name))] = handle;
        }
        foreach (var handle in Reader.ExportedTypes)
        {
            var exported = Reader.GetExportedType(handle);
            if (exported.Implementation.Kind == HandleKind.AssemblyReference)
                _forwarded[(Reader.GetString(exported.Namespace), Reader.GetString(exported.Name))] = exported.Implementation;
        }
    }

    public TypeDefinitionHandle? FindTop(string nameSpace, string name) =>
        _top.TryGetValue((nameSpace, name), out var h) ? h : null;

    /// <summary>The assembly a type was moved to (a type forward), when this one says so.</summary>
    public string? ForwardedTo(string nameSpace, string name) =>
        _forwarded.TryGetValue((nameSpace, name), out var impl) && impl.Kind == HandleKind.AssemblyReference
            ? Reader.GetString(Reader.GetAssemblyReference((AssemblyReferenceHandle)impl).Name)
            : null;

    public TypeDefinitionHandle? FindNested(TypeDefinitionHandle outer, string name)
    {
        foreach (var nested in Reader.GetTypeDefinition(outer).GetNestedTypes())
            if (Reader.GetString(Reader.GetTypeDefinition(nested).Name) == name) return nested;
        return null;
    }
}

/// <summary>The assemblies of a game's Managed folder, loaded when a type of them is asked for.</summary>
internal sealed class ManagedAssemblies
{
    private readonly string _folder;
    private readonly Dictionary<string, ManagedAssembly?> _loaded = new(StringComparer.OrdinalIgnoreCase);

    public ManagedAssemblies(string managedFolder) { _folder = managedFolder; }

    public ManagedAssembly? Load(string simpleName)
    {
        if (_loaded.TryGetValue(simpleName, out var known)) return known;

        string name = simpleName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? simpleName[..^4] : simpleName;
        string path = Path.Combine(_folder, name + ".dll");
        ManagedAssembly? assembly = null;
        if (File.Exists(path))
        {
            // Read into memory and released: a game that runs holds its files open.
            assembly = new ManagedAssembly(name, File.ReadAllBytes(path));
        }
        _loaded[simpleName] = assembly;
        return assembly;
    }
}

/// <summary>
/// A type as the game's code names it. <see cref="ClassRepr"/> is a type DEFINED in an assembly of the
/// game (a class, a struct, an enum, an interface), with the arguments of a generic one.
/// </summary>
internal abstract record TypeRepr;

internal sealed record PrimitiveRepr(string FullName) : TypeRepr;

internal sealed record ArrayRepr(TypeRepr Element, int Rank) : TypeRepr;

internal sealed record ParamRepr(int Index, bool OfMethod) : TypeRepr;

/// <summary>A type that could not be placed — its assembly is not in the folder, or it names a pointer. Said when it matters.</summary>
internal sealed record UnresolvedRepr(string Why) : TypeRepr;

internal sealed record ClassRepr(ManagedAssembly Assembly, TypeDefinitionHandle Handle, IReadOnlyList<TypeRepr> Args) : TypeRepr
{
    public TypeDefinition Definition => Assembly.Reader.GetTypeDefinition(Handle);
    public string Name => Assembly.Reader.GetString(Definition.Name);

    /// <summary>"Namespace.Name", nested types as "Outer/Inner" — the shape Cecil gives.</summary>
    public string FullName
    {
        get
        {
            var outer = Definition.GetDeclaringType();
            if (!outer.IsNil) return new ClassRepr(Assembly, outer, Array.Empty<TypeRepr>()).FullName + "/" + Name;
            string ns = Assembly.Reader.GetString(Definition.Namespace);
            return ns.Length > 0 ? ns + "." + Name : Name;
        }
    }

    public int GenericParameterCount => Definition.GetGenericParameters().Count;
}

/// <summary>Reads types out of the game's assemblies and answers the questions Unity's serialization asks of them.</summary>
internal sealed class ManagedTypes
{
    private readonly ManagedAssemblies _assemblies;

    public ManagedTypes(ManagedAssemblies assemblies) { _assemblies = assemblies; }

    public ManagedAssemblies Assemblies => _assemblies;

    // ---------------------------------------------------------------- finding a type

    /// <summary>A type by its assembly and name ("Outer/Inner" for a nested one), or why not.</summary>
    public ClassRepr Find(string assembly, string nameSpace, string className)
    {
        var asm = _assemblies.Load(assembly) ?? throw new ManagedTypeException($"assembly {assembly} is not in the Managed folder");

        var parts = className.Split('/');
        var top = Locate(asm, nameSpace, parts[0], 0) ?? throw new ManagedTypeException($"{(nameSpace.Length > 0 ? nameSpace + "." : "")}{parts[0]} is not in {assembly}");
        var type = top;
        for (int i = 1; i < parts.Length; i++)
        {
            var nested = type.Assembly.FindNested(type.Handle, parts[i]) ?? throw new ManagedTypeException($"{className} has no nested type {parts[i]} in {assembly}");
            type = new ClassRepr(type.Assembly, nested, Array.Empty<TypeRepr>());
        }
        return type;
    }

    // A top-level type in an assembly, following a type forward to the assembly it moved to.
    private ClassRepr? Locate(ManagedAssembly asm, string nameSpace, string name, int hops)
    {
        if (asm.FindTop(nameSpace, name) is { } handle) return new ClassRepr(asm, handle, Array.Empty<TypeRepr>());
        if (hops < 8 && asm.ForwardedTo(nameSpace, name) is { } target && _assemblies.Load(target) is { } moved)
            return Locate(moved, nameSpace, name, hops + 1);
        return null;
    }

    private TypeRepr Resolve(ManagedAssembly from, TypeReferenceHandle handle)
    {
        var reader = from.Reader;
        var reference = reader.GetTypeReference(handle);
        string name = reader.GetString(reference.Name), nameSpace = reader.GetString(reference.Namespace);
        var scope = reference.ResolutionScope;

        switch (scope.Kind)
        {
            case HandleKind.AssemblyReference:
            {
                string assembly = reader.GetString(reader.GetAssemblyReference((AssemblyReferenceHandle)scope).Name);
                var asm = _assemblies.Load(assembly);
                if (asm is null) return new UnresolvedRepr($"{nameSpace}.{name}: assembly {assembly} is not in the Managed folder");
                return (TypeRepr?)Locate(asm, nameSpace, name, 0) ?? new UnresolvedRepr($"{nameSpace}.{name} is not in {assembly}");
            }
            case HandleKind.TypeReference:
            {
                var outer = Resolve(from, (TypeReferenceHandle)scope);
                if (outer is not ClassRepr o) return outer;
                var nested = o.Assembly.FindNested(o.Handle, name);
                return nested is { } n ? new ClassRepr(o.Assembly, n, Array.Empty<TypeRepr>()) : new UnresolvedRepr($"{o.FullName}/{name} is not found");
            }
            default:
            {
                // The module itself, or another module of this assembly: the type is in this assembly.
                var local = Locate(from, nameSpace, name, 0);
                return (TypeRepr?)local ?? new UnresolvedRepr($"{nameSpace}.{name} is not found");
            }
        }
    }

    // ---------------------------------------------------------------- decoding signatures

    // The base type of a class, as the game's code writes it (arguments of a generic base still to be substituted).
    public TypeRepr? BaseOf(ClassRepr type)
    {
        var def = type.Definition;
        if (def.BaseType.IsNil) return null;
        return DecodeEntity(type.Assembly, def.BaseType);
    }

    private TypeRepr DecodeEntity(ManagedAssembly asm, EntityHandle handle) => handle.Kind switch
    {
        HandleKind.TypeDefinition => new ClassRepr(asm, (TypeDefinitionHandle)handle, Array.Empty<TypeRepr>()),
        HandleKind.TypeReference => Resolve(asm, (TypeReferenceHandle)handle),
        HandleKind.TypeSpecification => asm.Reader.GetTypeSpecification((TypeSpecificationHandle)handle).DecodeSignature(new Bound(this, asm), null),
        _ => new UnresolvedRepr("a base type that is none of the three"),
    };

    /// <summary>The same decoding with the assembly the signature belongs to (a field's signature is read in its own assembly).</summary>
    public TypeRepr DecodeField(ClassRepr owner, FieldDefinition field) =>
        field.DecodeSignature(new Bound(this, owner.Assembly), null);

    private sealed class Bound : ISignatureTypeProvider<TypeRepr, object?>
    {
        private readonly ManagedTypes _types;
        private readonly ManagedAssembly _asm;

        public Bound(ManagedTypes types, ManagedAssembly asm) { _types = types; _asm = asm; }

        public TypeRepr GetPrimitiveType(PrimitiveTypeCode typeCode) => ManagedTypes.Primitive(typeCode);
        public TypeRepr GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => new ClassRepr(_asm, handle, Array.Empty<TypeRepr>());
        public TypeRepr GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind) => _types.Resolve(_asm, handle);
        public TypeRepr GetTypeFromSpecification(MetadataReader reader, object? context, TypeSpecificationHandle handle, byte rawTypeKind) =>
            reader.GetTypeSpecification(handle).DecodeSignature(this, context);
        public TypeRepr GetSZArrayType(TypeRepr elementType) => new ArrayRepr(elementType, 1);
        public TypeRepr GetArrayType(TypeRepr elementType, ArrayShape shape) => new ArrayRepr(elementType, shape.Rank);
        public TypeRepr GetGenericInstantiation(TypeRepr genericType, ImmutableArray<TypeRepr> typeArguments) =>
            genericType is ClassRepr c ? c with { Args = typeArguments } : genericType;
        public TypeRepr GetGenericTypeParameter(object? genericContext, int index) => new ParamRepr(index, false);
        public TypeRepr GetGenericMethodParameter(object? genericContext, int index) => new ParamRepr(index, true);
        public TypeRepr GetByReferenceType(TypeRepr elementType) => new UnresolvedRepr("a reference type");
        public TypeRepr GetPointerType(TypeRepr elementType) => new UnresolvedRepr("a pointer");
        public TypeRepr GetFunctionPointerType(MethodSignature<TypeRepr> signature) => new UnresolvedRepr("a function pointer");
        public TypeRepr GetModifiedType(TypeRepr modifier, TypeRepr unmodifiedType, bool isRequired) => unmodifiedType;
        public TypeRepr GetPinnedType(TypeRepr elementType) => elementType;
    }

    internal static TypeRepr Primitive(PrimitiveTypeCode code) => code switch
    {
        PrimitiveTypeCode.Boolean => new PrimitiveRepr("System.Boolean"),
        PrimitiveTypeCode.Byte => new PrimitiveRepr("System.Byte"),
        PrimitiveTypeCode.SByte => new PrimitiveRepr("System.SByte"),
        PrimitiveTypeCode.Char => new PrimitiveRepr("System.Char"),
        PrimitiveTypeCode.Int16 => new PrimitiveRepr("System.Int16"),
        PrimitiveTypeCode.UInt16 => new PrimitiveRepr("System.UInt16"),
        PrimitiveTypeCode.Int32 => new PrimitiveRepr("System.Int32"),
        PrimitiveTypeCode.UInt32 => new PrimitiveRepr("System.UInt32"),
        PrimitiveTypeCode.Int64 => new PrimitiveRepr("System.Int64"),
        PrimitiveTypeCode.UInt64 => new PrimitiveRepr("System.UInt64"),
        PrimitiveTypeCode.Single => new PrimitiveRepr("System.Single"),
        PrimitiveTypeCode.Double => new PrimitiveRepr("System.Double"),
        PrimitiveTypeCode.String => new PrimitiveRepr("System.String"),
        PrimitiveTypeCode.Object => new PrimitiveRepr("System.Object"),
        PrimitiveTypeCode.IntPtr => new PrimitiveRepr("System.IntPtr"),
        PrimitiveTypeCode.UIntPtr => new PrimitiveRepr("System.UIntPtr"),
        _ => new UnresolvedRepr($"the primitive {code}"),
    };

    // ---------------------------------------------------------------- generics

    /// <summary>A type with the generic parameters of the type that holds it replaced by that type's arguments.</summary>
    public static TypeRepr Substitute(TypeRepr type, IReadOnlyList<TypeRepr> args)
    {
        switch (type)
        {
            case ParamRepr { OfMethod: false } p when p.Index < args.Count: return args[p.Index];
            case ArrayRepr a: return a with { Element = Substitute(a.Element, args) };
            case ClassRepr c when c.Args.Count > 0: return c with { Args = c.Args.Select(x => Substitute(x, args)).ToList() };
            default: return type;
        }
    }

    // ---------------------------------------------------------------- questions about a type

    public static string AssemblyName(ClassRepr type) =>
        type.Assembly.Reader.GetString(type.Assembly.Reader.GetAssemblyDefinition().Name);

    public bool IsEnum(ClassRepr type) => BaseFullName(type) == "System.Enum";

    public bool IsValueType(ClassRepr type) => BaseFullName(type) is "System.ValueType" or "System.Enum";

    private string? BaseFullName(ClassRepr type) => BaseOf(type) switch
    {
        ClassRepr b => b.FullName,
        _ => null,
    };

    public static bool IsInterface(ClassRepr type) => (type.Definition.Attributes & TypeAttributes.Interface) != 0;
    public static bool IsAbstract(ClassRepr type) => (type.Definition.Attributes & TypeAttributes.Abstract) != 0;
    public static bool IsSerializable(ClassRepr type) => (type.Definition.Attributes & TypeAttributes.Serializable) != 0;

    /// <summary>The primitive an enum is stored as (the type of its value__ field).</summary>
    public string EnumUnderlying(ClassRepr type)
    {
        foreach (var handle in type.Definition.GetFields())
        {
            var field = type.Assembly.Reader.GetFieldDefinition(handle);
            if ((field.Attributes & FieldAttributes.Static) != 0) continue;
            if (DecodeField(type, field) is PrimitiveRepr p) return p.FullName;
        }
        throw new ManagedTypeException($"enum {type.FullName} has no value field");
    }

    /// <summary>Whether a type derives from UnityEngine.Object — what Unity stores as a reference to another object.</summary>
    public bool DerivesFromUnityObject(ClassRepr type)
    {
        if (IsInterface(type)) return false;
        if (type.FullName == "UnityEngine.Object") return true;

        for (var current = BaseOf(type); current is not null;)
        {
            if (current is not ClassRepr c)
                throw new ManagedTypeException($"{type.FullName}: a base type cannot be placed ({(current as UnresolvedRepr)?.Why})");
            if (c.FullName == "UnityEngine.Object") return true;
            if (c.FullName == "System.Object") return false;
            current = BaseOf(c);
        }
        return false;
    }

    /// <summary>The names of a field's custom attributes, as "Namespace.Name".</summary>
    public IEnumerable<string> AttributeNames(ManagedAssembly asm, CustomAttributeHandleCollection attributes)
    {
        var reader = asm.Reader;
        foreach (var handle in attributes)
        {
            var attribute = reader.GetCustomAttribute(handle);
            EntityHandle declaring = default;
            if (attribute.Constructor.Kind == HandleKind.MemberReference)
                declaring = (EntityHandle)reader.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent;
            else if (attribute.Constructor.Kind == HandleKind.MethodDefinition)
                declaring = reader.GetMethodDefinition((MethodDefinitionHandle)attribute.Constructor).GetDeclaringType();
            if (declaring.IsNil) continue;

            if (declaring.Kind == HandleKind.TypeReference)
            {
                var type = reader.GetTypeReference((TypeReferenceHandle)declaring);
                string ns = reader.GetString(type.Namespace), name = reader.GetString(type.Name);
                yield return ns.Length > 0 ? ns + "." + name : name;
            }
            else if (declaring.Kind == HandleKind.TypeDefinition)
            {
                var type = reader.GetTypeDefinition((TypeDefinitionHandle)declaring);
                string ns = reader.GetString(type.Namespace), name = reader.GetString(type.Name);
                yield return ns.Length > 0 ? ns + "." + name : name;
            }
        }
    }
}
