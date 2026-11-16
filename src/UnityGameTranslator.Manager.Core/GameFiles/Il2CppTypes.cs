// The types of an IL2CPP game's code, as LibCpp2IL names them, put in the form Unity's serialization rules are written for (ClassShapes). The nulls this file handles are the library's own (a type with no base, a field
// whose type it cannot name): they are said as what they are, never guessed.
#nullable disable

using System.Reflection;
using LibCpp2IL;
using LibCpp2IL.Metadata;
using LibCpp2IL.Reflection;

namespace UnityGameTranslator.Manager.Core.GameFiles;

/// <summary>A class of an IL2CPP game's metadata.</summary>
internal sealed class Il2CppClassDef : ClassDef, IEquatable<Il2CppClassDef>
{
    public Il2CppClassDef(Il2CppTypeDefinition definition) { Definition = definition; }

    public Il2CppTypeDefinition Definition { get; }

    public override string Name => Definition.Name;

    /// <summary>"Namespace.Name", nested types as "Outer/Inner" — the shape the IL reader gives.</summary>
    public override string FullName => Definition.DeclaringType is { } outer ? new Il2CppClassDef(outer).FullName + "/" + Name : Definition.FullName;

    public override int GenericParameterCount => Definition.GenericContainer?.genericParameterCount ?? 0;

    /// <summary>The simple name of the image (`mscorlib.dll` → `mscorlib`), as the IL reader names an assembly.</summary>
    public override string AssemblyName
    {
        get
        {
            string name = Definition.DeclaringAssembly?.Name ?? "";
            return name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
        }
    }

    public override bool IsInterface => Definition.IsInterface;
    public override bool IsAbstract => Definition.IsAbstract;
    public override bool IsSerializable => ((TypeAttributes)Definition.Flags & TypeAttributes.Serializable) != 0;

    public bool Equals(Il2CppClassDef other) => other is not null && ReferenceEquals(Definition, other.Definition);
    public override bool Equals(object obj) => obj is Il2CppClassDef other && Equals(other);
    public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Definition);
}

/// <summary>
/// The types of an IL2CPP game, read from its metadata through LibCpp2IL (<see cref="Il2CppLibrary"/>, loaded for as long as this is used). The rules that follow from a type's bases are the same as a Mono game's
/// (<see cref="TypeRules"/>); only where a type, its fields and their attributes come from differs.
/// </summary>
internal sealed class Il2CppTypes : ITypeSource
{
    private readonly Dictionary<string, Dictionary<string, Il2CppTypeDefinition>> _topLevel = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<int, Il2CppTypeDefinition> _byTypeIndex;

    private static LibCpp2IL.Metadata.Il2CppMetadata Metadata => LibCpp2IlMain.TheMetadata ?? throw new InvalidOperationException("LibCpp2IL holds no game");

    // ---------------------------------------------------------------- finding a type

    public ClassRepr Find(string assembly, string nameSpace, string className)
    {
        string wanted = assembly.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? assembly : assembly + ".dll";
        if (!_topLevel.TryGetValue(wanted, out var types))
        {
            var image = Metadata.imageDefinitions.FirstOrDefault(i => string.Equals(i.Name, wanted, StringComparison.OrdinalIgnoreCase))
                ?? throw new ManagedTypeException($"assembly {assembly} is not in the game's metadata");
            types = new Dictionary<string, Il2CppTypeDefinition>(StringComparer.Ordinal);
            foreach (var t in image.Types)
                if (t.DeclaringType is null) types.TryAdd(t.FullName, t);
            _topLevel[wanted] = types;
        }

        var parts = className.Split('/');
        string full = nameSpace.Length > 0 ? nameSpace + "." + parts[0] : parts[0];
        var type = types.TryGetValue(full, out var top) ? top : throw new ManagedTypeException($"{full} is not in {assembly}");
        for (int i = 1; i < parts.Length; i++)
            type = type.NestedTypes?.FirstOrDefault(n => n.Name == parts[i]) ?? throw new ManagedTypeException($"{className} has no nested type {parts[i]} in {assembly}");
        return new ClassRepr(new Il2CppClassDef(type), Array.Empty<TypeRepr>());
    }

    // ---------------------------------------------------------------- types as the code names them

    public TypeRepr BaseOf(ClassRepr type)
    {
        var def = ((Il2CppClassDef)type.Def).Definition;
        // a base is a class even when it is `System.Object` or `System.ValueType`: the IL names it by a type reference, never by the primitive code a field of that type has
        return def.RawBaseType is null ? null : Repr(def.BaseType, def, asClass: true);
    }

    private static readonly HashSet<string> Primitives = new(StringComparer.Ordinal)
    {
        "System.Boolean", "System.Byte", "System.SByte", "System.Char", "System.Int16", "System.UInt16", "System.Int32", "System.UInt32",
        "System.Int64", "System.UInt64", "System.Single", "System.Double", "System.String", "System.Object", "System.IntPtr", "System.UIntPtr",
    };

    /// <summary>A type the metadata names, as the IL reader would have decoded it: a primitive, an array, a generic parameter, a class with the arguments it is given.</summary>
    private TypeRepr Repr(Il2CppTypeReflectionData t, Il2CppTypeDefinition owner, bool asClass = false)
    {
        if (t is null) return new UnresolvedRepr("a type the metadata does not name");
        if (t.isPointer) return new UnresolvedRepr("a pointer");
        if (t.isArray) return new ArrayRepr(Repr(t.arrayType, owner), t.arrayRank);
        if (t.variableGenericParamName != null)
        {
            // the library numbers a parameter among ALL the game's: its place in the class that declares it is what a base or a field says (`class A<T> : B<T>`)
            var own = owner?.GenericContainer?.GenericParameters.FirstOrDefault(g => g.Index == t.variableGenericParamIndex);
            return new ParamRepr(own is null ? (int)t.variableGenericParamIndex : own.genericParameterIndexInOwner, false);
        }
        if (!t.isType || t.baseType is null) return new UnresolvedRepr("a type the metadata does not name");

        if (!asClass && !t.isGenericType && Primitives.Contains(t.baseType.FullName)) return new PrimitiveRepr(t.baseType.FullName);
        var args = t.isGenericType && t.genericParams is { } p ? p.Select(x => Repr(x, owner)).ToList() : new List<TypeRepr>();
        return new ClassRepr(new Il2CppClassDef(t.baseType), args);
    }

    // ---------------------------------------------------------------- fields and their attributes

    public IReadOnlyList<FieldDecl> FieldsOf(ClassRepr type)
    {
        var def = ((Il2CppClassDef)type.Def).Definition;
        var fields = new List<FieldDecl>();
        var declared = def.Fields ?? Array.Empty<Il2CppFieldDefinition>();
        for (int i = 0; i < declared.Length; i++)
        {
            var field = declared[i];
            fields.Add(new FieldDecl(field.Name, def.FieldAttributes[i], () => Repr(field.FieldType, def), () => AttributeNamesOf(def, field)));
        }

        return fields;
    }

    /// <summary>
    /// The names of the custom attributes of a field, as the metadata holds them: from version 29 a blob per token (a count, then the index of the constructor of each attribute), before it a range of attribute types.
    /// Read as the library reads them — the blob's own layout, which no public member of it exposes.
    /// </summary>
    private IReadOnlyCollection<string> AttributeNamesOf(Il2CppTypeDefinition owner, Il2CppFieldDefinition field)
    {
        var metadata = Metadata;
        var image = owner.DeclaringAssembly;
        var names = new List<string>();

        if (LibCpp2IlMain.MetadataVersion >= 29f)
        {
            var ranges = metadata.AttributeDataRanges;
            int first = image.customAttributeStart, count = (int)image.customAttributeCount;
            int low = first, high = first + count - 1, at = -1;
            while (low <= high)
            {
                int mid = low + (high - low) / 2;
                uint token = ranges[mid].token;
                if (token == field.token) { at = mid; break; }
                if (token < field.token) low = mid + 1; else high = mid - 1;
            }

            if (at < 0) return names;
            long blobStart = metadata.metadataHeader.attributeDataOffset + ranges[at].startOffset;
            long blobEnd = at + 1 < ranges.Count ? metadata.metadataHeader.attributeDataOffset + ranges[at + 1].startOffset : metadata.metadataHeader.attributeDataOffset + metadata.metadataHeader.attributeDataCount;
            var blob = metadata.ReadByteArrayAtRawAddress(blobStart, (int)(blobEnd - blobStart));
            int position = 0;
            uint attributes = ReadCompressed(blob, ref position);
            for (uint i = 0; i < attributes && position + 4 <= blob.Length; i++)
            {
                uint constructor = BitConverter.ToUInt32(blob, position);
                position += 4;
                if (constructor < metadata.methodDefs.Length && metadata.methodDefs[constructor].DeclaringType is { } declaring) names.Add(declaring.FullName);
            }

            return names;
        }

        var range = metadata.GetCustomAttributeData(image, field.customAttributeIndex, field.token, out _);
        if (range is null) return names;
        _byTypeIndex ??= metadata.typeDefs.GroupBy(t => t.ByvalTypeIndex).ToDictionary(g => g.Key, g => g.First());
        for (int i = 0; i < range.count; i++)
            if (_byTypeIndex.TryGetValue(metadata.attributeTypes[range.start + i], out var attribute)) names.Add(attribute.FullName);
        return names;
    }

    /// <summary>A count the way IL2CPP writes one: a byte below 128 stands for itself; 128 to 191 and 192 to 223 are the high bits of two and four bytes; 240 is a full word; 254 and 255 are the two reserved values.</summary>
    private static uint ReadCompressed(byte[] blob, ref int position)
    {
        byte b = blob[position++];
        if (b < 128) return b;
        if (b == 255) return 0xFFFFFFFF;
        if (b == 254) return 0xFFFFFFFE;
        if (b == 240) { uint word = BitConverter.ToUInt32(blob, position); position += 4; return word; }
        if ((b & 0xC0) == 0x80) return ((uint)(b & 0x3F) << 8) | blob[position++];
        uint high = (uint)(b & 0x1F) << 24;
        high |= (uint)blob[position++] << 16;
        high |= (uint)blob[position++] << 8;
        return high | blob[position++];
    }

    // ---------------------------------------------------------------- what a type is

    public bool IsEnum(ClassRepr type) => TypeRules.IsEnum(this, type);

    public bool IsValueType(ClassRepr type) => TypeRules.IsValueType(this, type);

    public string EnumUnderlying(ClassRepr type)
    {
        var def = ((Il2CppClassDef)type.Def).Definition;
        var fields = def.Fields ?? Array.Empty<Il2CppFieldDefinition>();
        for (int i = 0; i < fields.Length; i++)
        {
            if ((def.FieldAttributes[i] & FieldAttributes.Static) != 0) continue;
            if (Repr(fields[i].FieldType, def) is PrimitiveRepr p) return p.FullName;
        }

        throw new ManagedTypeException($"enum {type.FullName} has no value field");
    }

    public bool DerivesFromUnityObject(ClassRepr type) => TypeRules.DerivesFromUnityObject(this, type);
}
