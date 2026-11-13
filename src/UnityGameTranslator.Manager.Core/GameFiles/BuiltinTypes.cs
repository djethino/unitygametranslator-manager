namespace UnityGameTranslator.Manager.Core.GameFiles;

/// <summary>One node of a shape under construction: the class's fields as Unity writes them.</summary>
internal sealed class ShapeNode
{
    public string Name = "", Type = "";
    public int Size = -1;
    public byte TypeFlags;
    public uint Meta;
    public List<ShapeNode> Kids = new();

    public ShapeNode Clone() => new ShapeNode { Name = Name, Type = Type, Size = Size, TypeFlags = TypeFlags, Meta = Meta, Kids = Kids };
}

/// <summary>
/// The types Unity serializes itself, whose layout is not read from the game's code: one table, with the
/// Unity versions each layout holds for.
///
/// 🔴 **Where this comes from (provenance, `VENDORED.md` beside this file).** The layouts and their
/// variants by version are taken from AssetsTools.NET's <c>CommonMonoTemplateHelper</c> (MIT, nesrak1;
/// repository, commit and notice in VENDORED.md) — a work derived from that code, limited to these
/// tables. Of the types below, the dump the socle already generates from (AssetRipper/Tpk, dated) holds
/// ONE layout for Rectf, AABB, BitField, ColorRGBA, Vector2f/3f, int2/int3_storage and SphericalHarmonicsL2:
/// they agree with this table (checked once, 2026-11-13, bench outside the repository). It does not hold
/// RectOffset, GUIStyle, GUIStyleState, BoundsInt nor PropertyName, and holds several layouts under one
/// name for Gradient and AnimationCurve, which is why those are not generated here yet.
/// <c>RenderingLayerMask</c> is not AssetsTools': it was met in a Unity 6 game of the test set and is the
/// same four bytes as <c>LayerMask</c>; the end of every object being checked, a wrong guess is refused.
///
/// ⚠ A type of this list with no layout for the game's Unity version is REFUSED by name
/// (<see cref="ManagedTypeException"/>), never guessed: the objects that hold it are not read.
///
/// Spec of a layout, fields separated by ';' — `name:type`, `name[a-b]` repeats for a to b, types: int, uint,
/// long, float, u8, i8, u16 (a `^` after it: aligned to four after the field), bool, string, `@Name` a struct of
/// this table, `vec:@Name` a list of them, `ptr:Class` a reference to an object.
/// </summary>
internal static class BuiltinTypes
{
    /// <summary>Read like any serializable struct, from the game's own assembly (their fields are public floats).</summary>
    private const string FromAssembly = "=assembly";

    private sealed record Variant(string From, string To, string Fields);

    private static readonly Dictionary<string, Variant[]> Table = new(StringComparer.Ordinal)
    {
        ["UnityEngine.Color"] = new[] { new Variant("", "", FromAssembly) },
        ["UnityEngine.Vector2"] = new[] { new Variant("", "", FromAssembly) },
        ["UnityEngine.Vector3"] = new[] { new Variant("", "", FromAssembly) },
        ["UnityEngine.Vector4"] = new[] { new Variant("", "", FromAssembly) },
        ["UnityEngine.Quaternion"] = new[] { new Variant("", "", FromAssembly) },
        ["UnityEngine.Matrix4x4"] = new[] { new Variant("", "", FromAssembly) },

        ["UnityEngine.LayerMask"] = new[] { new Variant("", "", "m_Bits:uint") },
        ["UnityEngine.RenderingLayerMask"] = new[] { new Variant("", "", "m_Bits:uint") },
        ["UnityEngine.Color32"] = new[] { new Variant("", "", "rgba:uint") },
        ["UnityEngine.Rect"] = new[] { new Variant("", "", "x:float;y:float;width:float;height:float") },
        ["UnityEngine.RectOffset"] = new[] { new Variant("", "", "m_Left:int;m_Right:int;m_Top:int;m_Bottom:int") },
        ["UnityEngine.Vector2Int"] = new[] { new Variant("", "", "x:int;y:int") },
        ["UnityEngine.Vector3Int"] = new[] { new Variant("", "", "x:int;y:int;z:int") },
        ["UnityEngine.Bounds"] = new[] { new Variant("", "", "m_Center:@Vector3f;m_Extent:@Vector3f") },
        ["UnityEngine.BoundsInt"] = new[] { new Variant("", "", "m_Position:@int3_storage;m_Size:@int3_storage") },

        ["UnityEngine.AnimationCurve"] = new[]
        {
            new Variant("", "5.3", "m_Curve:vec:@Keyframe;m_PreInfinity:int;m_PostInfinity:int"),
            new Variant("5.3", "", "m_Curve:vec:@Keyframe;m_PreInfinity:int;m_PostInfinity:int;m_RotationOrder:int"),
        },

        ["UnityEngine.Gradient"] = new[]
        {
            new Variant("", "5.6", "key[0-7]:@ColorRGBAi"),
            new Variant("5.6", "2022.2", "key[0-7]:@ColorRGBAf;ctime[0-7]:u16;atime[0-7]:u16;m_Mode:int;m_NumColorKeys:u8;m_NumAlphaKeys:u8^"),
            new Variant("2022.2", "", "key[0-7]:@ColorRGBAf;ctime[0-7]:u16;atime[0-7]:u16;m_Mode:u8;m_ColorSpace:i8;m_NumColorKeys:u8;m_NumAlphaKeys:u8^"),
        },

        // Stored as a class holding one string from the versions below, one int before (the version
        // rule of AssetsTools, kept to major.minor.patch; its alpha/beta refinements are not carried).
        ["UnityEngine.PropertyName"] = new[]
        {
            new Variant("", "2018.4.25", "id:int"),
            new Variant("2018.4.25", "2019.0", "id:string"),
            new Variant("2019.0", "2019.4.3", "id:int"),
            new Variant("2019.4.3", "2020.0", "id:string"),
            new Variant("2020.0", "2020.1", "id:int"),
            new Variant("2020.1", "", "id:string"),
        },

        ["UnityEngine.SphericalHarmonicsL2"] = new[] { new Variant("", "", "sh[0-26]:float") },

        ["UnityEngine.GUIStyle"] = new[]
        {
            new Variant("", "4", "m_Name:string;m_Normal:@GUIStyleState;m_Hover:@GUIStyleState;m_Active:@GUIStyleState;m_Focused:@GUIStyleState;"
                + "m_OnNormal:@GUIStyleState;m_OnHover:@GUIStyleState;m_OnActive:@GUIStyleState;m_OnFocused:@GUIStyleState;m_Border:@RectOffset;"
                + "m_Padding:@RectOffset;m_Margin:@RectOffset;m_Overflow:@RectOffset;m_Font:ptr:Font;m_ImagePosition:int;m_Alignment:int;m_WordWrap:bool^;"
                + "m_TextClipping:int;m_ContentOffset:@Vector2f;m_ClipOffset:@Vector2f;m_FixedWidth:float;m_FixedHeight:float;m_FontSize:int;m_FontStyle:int;m_StretchWidth:bool^;m_StretchHeight:bool^"),
            new Variant("4", "", "m_Name:string;m_Normal:@GUIStyleState;m_Hover:@GUIStyleState;m_Active:@GUIStyleState;m_Focused:@GUIStyleState;"
                + "m_OnNormal:@GUIStyleState;m_OnHover:@GUIStyleState;m_OnActive:@GUIStyleState;m_OnFocused:@GUIStyleState;m_Border:@RectOffset;"
                + "m_Margin:@RectOffset;m_Padding:@RectOffset;m_Overflow:@RectOffset;m_Font:ptr:Font;m_FontSize:int;m_FontStyle:int;m_Alignment:int;"
                + "m_WordWrap:bool;m_RichText:bool^;m_TextClipping:int;m_ImagePosition:int;m_ContentOffset:@Vector2f;m_FixedWidth:float;m_FixedHeight:float;"
                + "m_StretchWidth:bool;m_StretchHeight:bool^"),
        },
    };

    // The structs a layout above names with '@' — their own table, with the variants they have.
    private static readonly Dictionary<string, Variant[]> Structs = new(StringComparer.Ordinal)
    {
        ["Vector2f"] = new[] { new Variant("", "", "x:float;y:float") },
        ["Vector3f"] = new[] { new Variant("", "", "x:float;y:float;z:float") },
        ["int3_storage"] = new[] { new Variant("", "", "x:int;y:int;z:int") },
        ["ColorRGBAf"] = new[] { new Variant("", "", "r:float;g:float;b:float;a:float") },
        ["ColorRGBAi"] = new[] { new Variant("", "", "rgba:uint") },
        ["GUIStyleState"] = new[] { new Variant("", "", "m_Background:ptr:Texture2D;m_TextColor:@ColorRGBAf") },
        ["RectOffset"] = new[] { new Variant("", "", "m_Left:int;m_Right:int;m_Top:int;m_Bottom:int") },
        ["Keyframe"] = new[]
        {
            new Variant("", "2018.1", "time:float;value:float;inSlope:float;outSlope:float"),
            new Variant("2018.1", "", "time:float;value:float;inSlope:float;outSlope:float;weightedMode:int;inWeight:float;outWeight:float"),
        },
    };

    /// <summary>Whether Unity serializes this type itself — it never goes through the rules for a class of the game.</summary>
    public static bool Knows(string fullName) => Table.ContainsKey(fullName);

    /// <summary>True when the type is read from the game's assembly like any struct (Vector3, Color…).</summary>
    public static bool IsFromAssembly(string fullName) =>
        Table.TryGetValue(fullName, out var variants) && variants.Length == 1 && variants[0].Fields == FromAssembly;

    /// <summary>
    /// The fields of a built-in type for a Unity version. Throws <see cref="ManagedTypeException"/> when the
    /// table holds no layout of it for that version — the objects holding it are then refused.
    /// </summary>
    public static List<ShapeNode> Fields(string fullName, EngineVersion version, Func<List<ShapeNode>> ptrKids)
    {
        var variants = Table[fullName];
        var chosen = Pick(variants, version) ?? throw new ManagedTypeException(
            $"the layout of {fullName} is not known for Unity {version.Major}.{version.Minor}.{version.Patch}");
        return Parse(chosen.Fields, version, ptrKids, fullName);
    }

    private static Variant? Pick(Variant[] variants, EngineVersion v)
    {
        foreach (var variant in variants)
            if (AtLeast(v, variant.From) && Below(v, variant.To)) return variant;
        return null;
    }

    private static bool AtLeast(EngineVersion v, string from) => from.Length == 0 || Compare(v, from) >= 0;
    private static bool Below(EngineVersion v, string to) => to.Length == 0 || Compare(v, to) < 0;

    private static int Compare(EngineVersion v, string text)
    {
        var parts = text.Split('.').Select(int.Parse).ToArray();
        int[] mine = { v.Major, v.Minor, v.Patch };
        for (int i = 0; i < parts.Length; i++)
            if (mine[i] != parts[i]) return mine[i].CompareTo(parts[i]);
        return 0;
    }

    private static List<ShapeNode> Parse(string spec, EngineVersion v, Func<List<ShapeNode>> ptrKids, string owner)
    {
        var nodes = new List<ShapeNode>();
        foreach (var item in spec.Split(';'))
        {
            int colon = item.IndexOf(':');
            string name = item.Substring(0, colon), type = item.Substring(colon + 1);

            var names = new List<string>();
            int open = name.IndexOf('[');
            if (open >= 0)
            {
                var range = name.Substring(open + 1, name.Length - open - 2).Split('-');
                for (int i = int.Parse(range[0]); i <= int.Parse(range[1]); i++) names.Add(name.Substring(0, open) + i);
            }
            else names.Add(name);

            foreach (var n in names) nodes.Add(Node(n, type, v, ptrKids, owner));
        }
        return nodes;
    }

    private static ShapeNode Node(string name, string type, EngineVersion v, Func<List<ShapeNode>> ptrKids, string owner)
    {
        bool aligned = type.EndsWith("^", StringComparison.Ordinal);
        if (aligned) type = type.Substring(0, type.Length - 1);

        ShapeNode Prim(string t, int size) => new ShapeNode { Name = name, Type = t, Size = size, Meta = aligned ? 0x4000u : 0u };

        switch (type)
        {
            case "int": return Prim("int", 4);
            case "uint": return Prim("unsigned int", 4);
            case "long": return Prim("SInt64", 8);
            case "float": return Prim("float", 4);
            case "u8": return Prim("UInt8", 1);
            case "i8": return Prim("SInt8", 1);
            case "u16": return Prim("UInt16", 2);
            case "bool": return Prim("bool", 1);
            case "string": return ShapeBuilder.Str(name);
        }

        if (type.StartsWith("ptr:", StringComparison.Ordinal))
            return new ShapeNode { Name = name, Type = "PPtr<" + type.Substring(4) + ">", Kids = ptrKids() };

        bool list = type.StartsWith("vec:", StringComparison.Ordinal);
        string structName = (list ? type.Substring(4) : type).TrimStart('@');
        if (!Structs.TryGetValue(structName, out var variants))
            throw new InvalidOperationException($"the table of built-in types names {structName} (in {owner}) and holds none");

        var chosen = Pick(variants, v) ?? throw new ManagedTypeException(
            $"the layout of {structName}, part of {owner}, is not known for Unity {v.Major}.{v.Minor}.{v.Patch}");
        var node = new ShapeNode { Name = name, Type = structName, Kids = Parse(chosen.Fields, v, ptrKids, structName) };
        return list ? ShapeBuilder.Vector(node) : node;
    }
}
