using System.Collections.Immutable;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using UnityGameTranslator.Manager.Core.Diagnostics;

namespace UnityGameTranslator.Manager.Core.GameFiles;

/// <summary>One use of a text literal of a game's code: what the code does with it.</summary>
/// <param name="Dll">The assembly file the literal is in (`Assembly-CSharp.dll`).</param>
/// <param name="Consumer">What takes the text: "call X::Y", "field X::Y", "returned by X::Y", "kept in X::Y", "unknown", or "unused" (no method loads it).</param>
/// <param name="Offset">The literal's place in the assembly's user-string heap; with the DLL it names the literal.</param>
public sealed record CodeLiteral(string Dll, string Consumer, int Offset, string Text);

/// <summary>Every text literal of a Mono game's code and who uses it, with everything not read named.</summary>
public sealed class CodeLiteralsReading
{
    internal CodeLiteralsReading(IReadOnlyList<CodeLiteral> literals, IReadOnlyCollection<string> every, bool callsDecryptor,
                                 IReadOnlyList<string> notRead, bool derivesKeys = false, IReadOnlyCollection<int>? derivationCounts = null)
    {
        DerivesKeys = derivesKeys;
        DerivationCounts = derivationCounts ?? Array.Empty<int>();
        Literals = literals;
        Every = every;
        CallsDecryptor = callsDecryptor;
        NotRead = notRead;
    }

    /// <summary>One entry per use of a literal, in the order of the assemblies and of their methods (a literal used twice appears twice).</summary>
    public IReadOnlyList<CodeLiteral> Literals { get; }

    /// <summary>Every distinct literal, letters or not: the candidates for a key (the deciphering).</summary>
    public IReadOnlyCollection<string> Every { get; }

    /// <summary>The game's code calls a symmetric decryptor (a reference to `CreateDecryptor`).</summary>
    public bool CallsDecryptor { get; }

    /// <summary>The game's code derives a key from a password (it builds an <c>Rfc2898DeriveBytes</c> or a <c>PasswordDeriveBytes</c>).</summary>
    public bool DerivesKeys { get; }

    /// <summary>
    /// The whole numbers the methods that build a key derivation load — among them its count of iterations, which the code writes as
    /// a number, not a text. Empty when the code is native (IL2CPP): the count is then in machine code (<see cref="TextDeciphering"/>
    /// tries the default and the common counts, and says it).
    /// </summary>
    public IReadOnlyCollection<int> DerivationCounts { get; }

    private IReadOnlyCollection<string>? _secrets;

    /// <summary>
    /// The literals the code hands to something with a cryptographic name — a call, a field or a method whose name says crypt,
    /// cipher, a key derivation, a salt, a password, a secret, XOR, XXTEA, RC4, AES, DES: the passwords and salts a key is derived
    /// from, the keys of a stream cipher (<see cref="TextDeciphering"/>). A few dozen in a game, where every literal is tens of
    /// thousands: the only set small enough to try in pairs. A name, never a game: these are the words of the .NET API and of
    /// the code that wraps it.
    /// </summary>
    public IReadOnlyCollection<string> Secrets => _secrets ??= Literals
        .Where(l => !IsPlatform(l.Dll) && SecretUse.IsMatch(l.Consumer)).Select(l => l.Text).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>
    /// The runtime's and the engine's own assemblies (the framework, Mono's security library, Unity's modules): their cryptographic code
    /// is a library's, its literals error messages — 505 of them on one game, 255 000 pairs to derive keys from for nothing. A game's
    /// secrets are in the game's assemblies.
    /// </summary>
    private static bool IsPlatform(string dll) =>
        dll.StartsWith("System", StringComparison.OrdinalIgnoreCase) || dll.StartsWith("Mono.", StringComparison.OrdinalIgnoreCase)
        || dll.StartsWith("mscorlib", StringComparison.OrdinalIgnoreCase) || dll.StartsWith("netstandard", StringComparison.OrdinalIgnoreCase)
        || dll.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase) || dll.StartsWith("UnityEngine", StringComparison.OrdinalIgnoreCase)
        || dll.StartsWith("Unity.", StringComparison.OrdinalIgnoreCase);

    private static readonly System.Text.RegularExpressions.Regex SecretUse = new(
        @"crypt|cipher|derivebytes|rijndael|\baes|aes\b|tripledes|\bdes\b|xor|xxtea|rc4|blowfish|salt|passw|secret",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>What this reader did not read: an assembly it could not open, and method bodies it could not decode — each said once.</summary>
    public IReadOnlyList<string> NotRead { get; }

    public ReadVerdict Verdict =>
        Literals.Count > 0 ? (NotRead.Count == 0 ? ReadVerdict.Read : ReadVerdict.ReadInPart)
        : NotRead.Count > 0 ? ReadVerdict.NotRead
        : ReadVerdict.NothingToRead;
}

/// <summary>
/// Reads the text literals of a Mono game's assemblies, and for each the instruction that takes it: in the IL, a
/// string load is followed by the instruction that consumes the text — a call, a field it is stored in, a return.
/// That is a fact of the binary, and it becomes the place of the text (`Assembly-CSharp.dll|call TMPro.TMP_Text::set_text`).
/// A call that RETURNS a string (Format, Concat, a getter…) is not the consumer: the text goes on to the next one — the
/// signature says so, no list of method names does.
///
/// Port of the prototype's `MonoCode.Uses` and `Inventory.ReadMonoUserStrings`; same answers on the test games
/// (the comparison bench holds it). Metadata is read with System.Reflection.Metadata, a part of .NET: nothing is loaded
/// or run.
/// </summary>
public static class MonoCodeLiterals
{
    internal static readonly Dictionary<short, OpCode> OpCodes = typeof(System.Reflection.Emit.OpCodes)
        .GetFields().Select(f => (OpCode)f.GetValue(null)!).ToDictionary(o => o.Value);

    public static CodeLiteralsReading Read(string managedFolder)
    {
        var literals = new List<CodeLiteral>();
        var every = new HashSet<string>(StringComparer.Ordinal);
        var notRead = new List<string>();
        bool decrypts = false;
        var counts = new HashSet<int>();
        bool derives = false;

        var dlls = Directory.GetFiles(managedFolder, "*.dll");
        Array.Sort(dlls, (a, b) => StringComparer.OrdinalIgnoreCase.Compare(Path.GetFileName(a), Path.GetFileName(b)));
        foreach (var path in dlls)
        {
            string name = Path.GetFileName(path);
            try
            {
                using var pe = new PEReader(File.OpenRead(path));
                if (!pe.HasMetadata) continue;   // a native library: no .NET code to read
                var md = pe.GetMetadataReader();
                // a call to a symmetric decryptor: a reference to another assembly's CreateDecryptor (the framework
                // DEFINES it, a game only references it)
                if (md.MemberReferences.Any(h => md.GetString(md.GetMemberReference(h).Name) == "CreateDecryptor")) decrypts = true;

                // an obfuscator's mark: the texts of such code may be ciphered in it (decrypted at run time), so the literals read
                // here can miss most of them — said, so the person knows the capture in the game is what sees them (2026-11-22)
                if (ObfuscatorOf(md) is { } obfuscator)
                    notRead.Add($"{name}: obfuscated ({obfuscator}): its texts may be ciphered in the code and decrypted when the game runs; UGT Mod's capture in the game sees them");

                int unreadable = 0;
                string? unreadableWhy = null;
                foreach (var (offset, consumer) in Uses(pe, md, why => { unreadable++; unreadableWhy ??= why; }, name, counts, ref derives).Distinct())
                {
                    string text = md.GetUserString(MetadataTokens.UserStringHandle(offset));
                    every.Add(text);
                    if (HasLetter(text)) literals.Add(new CodeLiteral(name, consumer, offset, text));
                }
                if (unreadable > 0) notRead.Add($"{name}: {unreadable} method bodies this reader cannot decode, their literals are not read ({unreadableWhy})");
            }
            catch (BadImageFormatException ex) { notRead.Add($"{name}: {ex.Message}"); }
            catch (InvalidOperationException ex) { notRead.Add($"{name}: {ex.Message}"); }
            catch (IOException ex) { notRead.Add($"{name}: {ex.Message}"); }
            catch (UnauthorizedAccessException ex) { notRead.Add($"{name}: {ex.Message}"); }
        }

        return new CodeLiteralsReading(literals, every, decrypts, notRead, derives, counts);
    }

    /// <summary>The marks obfuscators leave in an assembly they processed (an attribute or a type of their own), by the tool's name.</summary>
    private static readonly (string Mark, string Tool)[] ObfuscatorMarks =
    {
        ("ConfusedByAttribute", "ConfuserEx"), ("BeebyteObfuscator", "Beebyte"), ("Beebyte.Obfuscator", "Beebyte"),
        ("DotfuscatorAttribute", "Dotfuscator"), ("BabelObfuscatorAttribute", "Babel"), ("ObfuscatedByGoliath", "Goliath"),
        ("SmartAssembly.Attributes", "SmartAssembly"), ("Xenocode", "Xenocode"),
        ("ObfuscatedByAgileDotNetAttribute", "Agile.NET"), ("NETGuard", "NETGuard"), ("Eazfuscator", "Eazfuscator"),
        ("CryptoObfuscator", "Crypto Obfuscator"), ("ZYXDNGuarder", "DNGuard"),
    };

    internal static string? ObfuscatorOf(MetadataReader md)
    {
        foreach (var h in md.TypeDefinitions)
        {
            var t = md.GetTypeDefinition(h);
            string full = md.GetString(t.Namespace) + "." + md.GetString(t.Name);
            foreach (var (mark, tool) in ObfuscatorMarks) if (full.Contains(mark, StringComparison.Ordinal)) return tool;
        }
        foreach (var h in md.TypeReferences)
        {
            var t = md.GetTypeReference(h);
            string full = md.GetString(t.Namespace) + "." + md.GetString(t.Name);
            foreach (var (mark, tool) in ObfuscatorMarks) if (full.Contains(mark, StringComparison.Ordinal)) return tool;
        }
        return null;
    }

    private static bool HasLetter(string s)
    {
        foreach (char c in s) if (char.IsLetter(c)) return true;
        return false;
    }

    internal static int OperandSize(OpCode op, byte[] il, int at) => op.OperandType switch
    {
        OperandType.InlineNone => 0,
        OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
        OperandType.InlineVar => 2,
        OperandType.InlineI8 or OperandType.InlineR => 8,
        OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, at),
        _ => 4,
    };

    /// <summary>A type as a short readable name — enough to tell a string from anything else.</summary>
    internal sealed class Names : ISignatureTypeProvider<string, object?>
    {
        public string GetPrimitiveType(PrimitiveTypeCode t) => t == PrimitiveTypeCode.String ? "string" : t.ToString();
        public string GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle h, byte k) => FullName(r, h);
        public string GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte k)
        {
            var t = r.GetTypeReference(h);
            return $"{r.GetString(t.Namespace)}.{r.GetString(t.Name)}".TrimStart('.');
        }
        public string GetTypeFromSpecification(MetadataReader r, object? c, TypeSpecificationHandle h, byte k) => r.GetTypeSpecification(h).DecodeSignature(this, c);
        public string GetSZArrayType(string e) => e + "[]";
        public string GetArrayType(string e, ArrayShape s) => e + "[,]";
        public string GetByReferenceType(string e) => e + "&";
        public string GetPointerType(string e) => e + "*";
        public string GetGenericInstantiation(string g, ImmutableArray<string> a) => g;
        public string GetGenericTypeParameter(object? c, int i) => "T" + i;
        public string GetGenericMethodParameter(object? c, int i) => "M" + i;
        public string GetFunctionPointerType(MethodSignature<string> s) => "fn";
        public string GetModifiedType(string m, string u, bool r) => u;
        public string GetPinnedType(string e) => e;
    }

    internal static string FullName(MetadataReader r, TypeDefinitionHandle h)
    {
        var t = r.GetTypeDefinition(h);
        string name = r.GetString(t.Name), ns = r.GetString(t.Namespace);
        var outer = t.GetDeclaringType();
        return !outer.IsNil ? FullName(r, outer) + "/" + name : ns.Length > 0 ? ns + "." + name : name;
    }

    internal static string TypeOf(MetadataReader r, EntityHandle h) => h.Kind switch
    {
        HandleKind.TypeDefinition => FullName(r, (TypeDefinitionHandle)h),
        HandleKind.TypeReference => new Names().GetTypeFromReference(r, (TypeReferenceHandle)h, 0),
        HandleKind.TypeSpecification => r.GetTypeSpecification((TypeSpecificationHandle)h).DecodeSignature(new Names(), null),
        _ => "?",
    };

    /// <summary>The method a token names, as `Type::Name`, and whether it returns a string.</summary>
    private static (string Name, bool ReturnsString) Method(MetadataReader r, int token)
    {
        var h = MetadataTokens.EntityHandle(token);
        var names = new Names();
        switch (h.Kind)
        {
            case HandleKind.MethodDefinition:
            {
                var m = r.GetMethodDefinition((MethodDefinitionHandle)h);
                return ($"{FullName(r, m.GetDeclaringType())}::{r.GetString(m.Name)}", m.DecodeSignature(names, null).ReturnType == "string");
            }
            case HandleKind.MemberReference:
            {
                var m = r.GetMemberReference((MemberReferenceHandle)h);
                bool str = m.GetKind() == MemberReferenceKind.Method && m.DecodeMethodSignature(names, null).ReturnType == "string";
                return ($"{TypeOf(r, m.Parent)}::{r.GetString(m.Name)}", str);
            }
            case HandleKind.MethodSpecification:
                return Method(r, MetadataTokens.GetToken(r.GetMethodSpecification((MethodSpecificationHandle)h).Method));
            default: return ("?", false);
        }
    }

    private static string Field(MetadataReader r, int token)
    {
        var h = MetadataTokens.EntityHandle(token);
        if (h.Kind == HandleKind.FieldDefinition)
        {
            var f = r.GetFieldDefinition((FieldDefinitionHandle)h);
            return $"{FullName(r, f.GetDeclaringType())}::{r.GetString(f.Name)}";
        }
        if (h.Kind == HandleKind.MemberReference)
        {
            var m = r.GetMemberReference((MemberReferenceHandle)h);
            return $"{TypeOf(r, m.Parent)}::{r.GetString(m.Name)}";
        }
        return "?";
    }

    /// <summary>
    /// Every use of a string literal in a DLL: its heap offset and what consumes it. <paramref name="unreadable"/> is
    /// called once per method body that cannot be decoded.
    /// </summary>
    private static List<(int Heap, string Consumer)> Uses(PEReader pe, MetadataReader md, Action<string> unreadable, string dll,
                                                          HashSet<int> derivationCounts, ref bool derives)
    {
        var uses = new List<(int, string)>();
        var loaded = new HashSet<int>();
        foreach (var mh in md.MethodDefinitions)
        {
            var m = md.GetMethodDefinition(mh);
            if (m.RelativeVirtualAddress == 0) continue;
            byte[] il;
            try { il = pe.GetMethodBody(m.RelativeVirtualAddress).GetILBytes()!; }
            catch (BadImageFormatException ex) { unreadable(ex.Message); continue; }
            string self = $"{FullName(md, m.GetDeclaringType())}::{md.GetString(m.Name)}";

            // decode once: (opcode, operand) in order
            var ins = new List<(OpCode Op, int Operand)>();
            for (int at = 0; at < il.Length;)
            {
                short v = il[at] == 0xFE && at + 1 < il.Length ? (short)(0xFE00 | il[at + 1]) : il[at];
                if (!OpCodes.TryGetValue(v, out var op)) break;
                at += op.Size;
                int size = OperandSize(op, il, at);
                int operand = size == 4 && at + 4 <= il.Length ? BitConverter.ToInt32(il, at) : size == 1 && at < il.Length ? (sbyte)il[at] : 0;
                ins.Add((op, operand));
                at += size;
            }

            // a method that builds a key derivation: the whole numbers it loads are candidates for its count of iterations
            if (ins.Any(x => x.Op == System.Reflection.Emit.OpCodes.Newobj && Method(md, x.Operand).Name.Contains("DeriveBytes::.ctor", StringComparison.Ordinal)))
            {
                derives = true;
                foreach (var x in ins)
                    if ((x.Op == System.Reflection.Emit.OpCodes.Ldc_I4 || x.Op == System.Reflection.Emit.OpCodes.Ldc_I4_S) && x.Operand > 1)
                        derivationCounts.Add(x.Operand);
            }

            for (int i = 0; i < ins.Count; i++)
            {
                if (ins[i].Op != System.Reflection.Emit.OpCodes.Ldstr) continue;
                int heap = ins[i].Operand & 0x00FFFFFF;
                loaded.Add(heap);
                string consumer = "unknown";
                for (int j = i + 1; j < ins.Count; j++)
                {
                    var op = ins[j].Op;
                    if (op == System.Reflection.Emit.OpCodes.Call || op == System.Reflection.Emit.OpCodes.Callvirt || op == System.Reflection.Emit.OpCodes.Newobj)
                    {
                        var (name, str) = Method(md, ins[j].Operand);
                        if (str && op != System.Reflection.Emit.OpCodes.Newobj) continue;   // returns a string: the text goes on
                        consumer = "call " + name;
                        break;
                    }
                    if (op == System.Reflection.Emit.OpCodes.Stfld || op == System.Reflection.Emit.OpCodes.Stsfld) { consumer = "field " + Field(md, ins[j].Operand); break; }
                    if (op == System.Reflection.Emit.OpCodes.Ret) { consumer = "returned by " + self; break; }
                    if (op.Name!.StartsWith("stloc") || op.Name.StartsWith("stelem") || op.FlowControl is FlowControl.Branch or FlowControl.Cond_Branch) { consumer = "kept in " + self; break; }
                }
                uses.Add((heap, consumer));
            }
        }

        // a literal of the heap no method loads (an attribute's argument, a dead method's string)
        foreach (var off in Heap(md, dll)) if (!loaded.Contains(off)) uses.Add((off, "unused"));
        return uses;
    }

    private static List<int> Heap(MetadataReader md, string dll)
    {
        var offsets = new List<int>();
        int size = md.GetHeapSize(HeapIndex.UserString);
        var h = MetadataTokens.UserStringHandle(1);
        while (!h.IsNil && MetadataTokens.GetHeapOffset(h) < size)
        {
            int off = MetadataTokens.GetHeapOffset(h);
            offsets.Add(off);
            UserStringHandle next;
            try { next = md.GetNextHandle(h); }
            catch (BadImageFormatException ex)
            {
                // padding after the last entry: the heap is done — a case every assembly may show, said once per file
                Journal.Note("code literals", $"{dll}: the user-string heap ends in padding ({ex.Message})");
                break;
            }
            if (MetadataTokens.GetHeapOffset(next) <= off) break;
            h = next;
        }
        return offsets;
    }
}
