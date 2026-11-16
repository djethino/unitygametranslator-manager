// Port of the prototype's `Il2CppCode.cs` (Uses, Walk, Step and their helpers). The nulls this file handles are LibCpp2IL's own (a type with no base, a method with
// no parameters list, an address no usage names): it keeps the prototype's shapes, so that the tables it fills can be held against the prototype's, table by table.
#nullable disable

using Iced.Intel;
using LibCpp2IL;
using LibCpp2IL.Metadata;
using LibCpp2IL.Reflection;
using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.GameFiles;

/// <summary>
/// WHO USES EACH LITERAL OF AN IL2CPP GAME'S CODE, and how the code makes the names it shows. Since the version 27 of `global-metadata` the link « method → literals » is no longer in the metadata: it is in the native
/// code. A compiled method reads a literal from its global slot (`mov reg, [rip+X]` in 64 bits, `[X]` in 32 bits); LibCpp2IL says which address is the slot of which literal, Iced decodes. The first call of a MANAGED method that
/// follows is the consumer (a call LibCpp2IL does not name is a helper of the runtime, passed over).
///
/// A walk of each method's code follows, along every branch, which register or stack slot holds which load, and answers for each load the managed calls it reaches as an ARGUMENT (`call T::M, argument "name"`).
/// With <c>followWrites</c> it also tells <see cref="CodeFacts"/> what the code writes into fields, what it returns, the pieces of each call, the cells of each array it fills — the same tables the IL reader fills for a Mono game.
///
/// 🔴 It reads a game's code, which is untrusted: managed code, no P/Invoke, nothing loaded or run (audit: <c>analyse/audit-dependances-il2cpp-2026-11-15.md</c>). One instance walks one game, once.
/// </summary>
internal sealed class Il2CppCodeWalk
{
    private readonly bool _followWrites;
    private readonly CodeFacts _facts = new();

    // An origin is held in the walk's state as "@" + its text; the type of the value, when known, beside it.
    private readonly Dictionary<string, Il2CppTypeDefinition> _originType = new(StringComparer.Ordinal);

    // The type of the ELEMENTS of a value that holds some (a `List<SkinDataBase>`, a `SkinDataBase[]`): an element read from it gets that type, so the fields read from the element are named.
    private readonly Dictionary<string, Il2CppTypeDefinition> _originElement = new(StringComparer.Ordinal);

    /// <summary>The instructions of the method being read that load an array type, with its element type.</summary>
    private readonly Dictionary<int, string> _arrayTypes = new();

    private readonly Dictionary<ulong, string> _staticAnswers = new();
    private readonly Dictionary<ulong, bool> _arraySetters = new();

    /// <summary>The method being walked, for <see cref="CodeFacts.WrittenFrom"/>.</summary>
    private string _walking;

    // A value a call answered (state text → that call), on the path walked: the latest call of that path wins
    private Dictionary<string, int> _producedBy = new(StringComparer.Ordinal);

    private const string CellKey = "cell ";

    private static readonly Register[] CallerSaved = { Register.RAX, Register.RCX, Register.RDX, Register.R8, Register.R9, Register.R10, Register.R11 };
    private static readonly Register[] ArgumentRegisters = { Register.RCX, Register.RDX, Register.R8, Register.R9 };

    public Il2CppCodeWalk(bool followWrites) { _followWrites = followWrites; }

    /// <summary>What the walk established: the tables the facts reader hands over.</summary>
    public CodeFacts Facts => _facts;

    /// <summary>
    /// Where the library says what it does: it writes to the console by default (a program with a window has none: it attaches to its parent's). A warning or an error goes to the journal, said; what it
    /// announces as it works (« Initializing Metadata… ») is chatter nobody reads.
    /// </summary>
    private sealed class LibraryLog : LibCpp2IL.Logging.LogWriter
    {
        public override void Info(string message) { }
        public override void Verbose(string message) { }
        public override void Warn(string message) => Journal.Note("LibCpp2IL", "warning: " + message);
        public override void Error(string message) => Journal.Note("LibCpp2IL", "error: " + message);
    }

    /// <summary>The expected answers of a lookup in LibCpp2IL's tables, named: an address the file does not map holds no usage.</summary>
    private static class Lookup
    {
        public static readonly MetadataUsage NoUsage = null;
        public static readonly Il2CppTypeReflectionData NoType = null;
    }

    /// <summary>The usage a metadata slot holds (a literal, a type, a method…), or <see cref="Lookup.NoUsage"/> when the slot points outside the file.</summary>
    private static MetadataUsage UsageAt(ulong slot)
    {
        try { return LibCpp2IlMain.GetLiteralGlobalByAddress(slot); }
        catch (ArgumentOutOfRangeException) { return Lookup.NoUsage; }
    }

    private static Il2CppTypeReflectionData TypeUsageAt(ulong slot)
    {
        try { return LibCpp2IlMain.GetTypeGlobalByAddress(slot); }
        catch (ArgumentOutOfRangeException) { return Lookup.NoType; }
    }

    /// <summary>
    /// Every read of a literal by a method: its text, the DLL of the reading method, and what consumes it — the same shapes as the IL reader's (`call T::M`, `no call` when no managed call follows).
    /// <paramref name="unread"/> counts the methods whose code could not be mapped (said by the caller, never swallowed). The binary and the metadata are loaded here and let go at the end.
    /// </summary>
    public List<(string Text, string Assembly, string Consumer)> Uses(string game, string data, out int methods, out int unread)
    {
        string metadata = Path.Combine(data, "il2cpp_data", "Metadata", "global-metadata.dat");
        string binary = Path.Combine(game, "GameAssembly.dll");
        // 🔴 the library asks a person for the addresses of a binary it cannot find them in, on the console, when this is set: it never is here
        LibCpp2IL.Logging.LibLogger.Writer = new LibraryLog();
        if (LibCpp2IlMain.Settings.AllowManualMetadataAndCodeRegInput) throw new InvalidOperationException("LibCpp2IL was left allowed to ask for addresses by hand");
        var version = LibCpp2IlMain.GetVersionFromGlobalGameManagers(File.ReadAllBytes(Path.Combine(data, "globalgamemanagers")));
        if (!LibCpp2IlMain.LoadFromFile(binary, metadata, version)) throw new InvalidDataException("LibCpp2IL could not load " + binary);
        try
        {
            // 32 or 64 bits, from the PE header: a 32-bit game reads a slot at an ABSOLUTE address
            int bitness;
            using (var f = File.OpenRead(binary))
            {
                var h = new byte[0x400];
                f.ReadExactly(h);
                bitness = BitConverter.ToUInt16(h, BitConverter.ToInt32(h, 0x3c) + 4) == 0x14c ? 32 : 64;
            }

            // every method with code, in address order — a method's code ends where the next one starts
            var defs = LibCpp2IlMain.TheMetadata.methodDefs.Where(m => m.MethodPointer != 0).GroupBy(m => m.MethodPointer).Select(g => g.First()).OrderBy(m => m.MethodPointer).ToList();
            foreach (var d in LibCpp2IlMain.TheMetadata.methodDefs)
                if (d.DeclaringType?.FullName is string declaring) _facts.Method(d.DeclaringType.DeclaringAssembly?.Name ?? "?", declaring, d.Name);
            var bin = LibCpp2IlMain.Binary;
            var content = bin.GetRawBinaryContent();
            var uses = new List<(string, string, string)>();
            methods = defs.Count;
            unread = 0;
            for (int i = 0; i < defs.Count; i++)
            {
                var m = defs[i];
                ulong start = m.MethodPointer, end = i + 1 < defs.Count ? defs[i + 1].MethodPointer : start + 0x4000;
                if (end <= start || end - start > 0x40000) end = start + 0x4000;   // a gap (data, padding) is not the method
                if (!bin.TryMapVirtualAddressToRaw(start, out long raw) || raw <= 0) { unread++; continue; }
                int len = (int)Math.Min((long)(end - start), content.LongLength - raw);
                if (len <= 0) { unread++; continue; }
                var decoder = Iced.Intel.Decoder.Create(bitness, new ByteArrayCodeReader(content, (int)raw, len), start);
                var ins = new List<Instruction>();
                while (decoder.IP < end)
                {
                    decoder.Decode(out var x);
                    if (x.IsInvalid) break;
                    ins.Add(x);
                }

                string assembly = m.DeclaringType?.DeclaringAssembly?.Name ?? "?";
                var loads = new Dictionary<int, string>();   // instruction index → the literal it LOADS (`mov reg, [slot]`)
                var nextCall = new Dictionary<int, string>();
                var others = new Dictionary<int, string>();   // the other reads of a literal's slot
                var classes = new Dictionary<int, Il2CppTypeDefinition>();   // `mov reg, [slot]` of a class: where its statics are read from
                _arrayTypes.Clear();
                for (int k = 0; k < ins.Count; k++)
                {
                    if (Slot(ins[k], bitness) is not ulong slot) continue;
                    if (!bin.TryMapVirtualAddressToRaw(slot, out _)) continue;   // outside the file's sections: no slot there
                    if (bitness == 64 && ins[k].Mnemonic == Mnemonic.Mov && ins[k].Op0Kind == OpKind.Register
                        && ClassAt(slot) is Il2CppTypeDefinition cls) { classes[k] = cls; continue; }
                    // the type of an ARRAY (`mov rcx, [String[] TypeInfo]` before the runtime's array maker): what it makes is one
                    if (bitness == 64 && ins[k].Mnemonic == Mnemonic.Mov && ins[k].Op0Kind == OpKind.Register && ArrayTypeAt(slot) is string element) { _arrayTypes[k] = element; continue; }
                    var lit = UsageAt(slot);
                    // the lookup also answers the slot of a type, a method, a field: only a string literal is one
                    if (lit == null || lit.Type != MetadataUsageType.StringLiteral) continue;
                    string consumer = "no call";
                    for (int j = k + 1; j < ins.Count && j < k + 60; j++)
                    {
                        if (ins[j].FlowControl != FlowControl.Call) continue;
                        if (!LibCpp2IlMain.MethodsByPtr.TryGetValue(ins[j].NearBranchTarget, out var ms) || ms.Count == 0) continue;
                        consumer = $"call {ms[0].DeclaringType?.FullName}::{ms[0].Name}";
                        break;
                    }

                    nextCall[k] = consumer;
                    if (ins[k].Mnemonic == Mnemonic.Mov && ins[k].Op0Kind == OpKind.Register) loads[k] = lit.AsLiteral();
                    else others[k] = lit.AsLiteral();
                }

                // Every other read (`lea rcx, [slot]` + a runtime call: the method's metadata initialisation) stays a use, with the first call after it, as before the arguments were read:
                // dropping them moved the literals a method stores in an array or a field into `List.ctor` / `no call` units, judged "not read on screen" (46 seen lines lost for 1 gained).
                foreach (var (k, text) in others) uses.Add((text, assembly, nextCall[k]));
                // x64: the call each literal is an ARGUMENT of, and which one — a function taking a message and the name of a method to call back puts them in two units, where the first call
                // after the read mixed them. 32 bits (arguments on the stack) and a literal never seen as an argument keep the first call after the read.
                var asArgument = bitness == 64 && (loads.Count > 0 || _followWrites) ? Walk(ins, loads, classes, m) : new Dictionary<int, HashSet<string>>();
                foreach (var (k, text) in loads)
                {
                    if (asArgument.TryGetValue(k, out var consumers)) foreach (var c in consumers) uses.Add((text, assembly, c));
                    else uses.Add((text, assembly, nextCall[k]));
                }
            }

            return uses;
        }
        finally
        {
            LibCpp2IlMain.Reset();
        }
    }

    // ─── what a slot, a class, a field is ──────────────────────────────────────────────────────────────

    private static Il2CppTypeDefinition TypeOf(Il2CppTypeReflectionData t) =>
        t == null || t.isArray || t.isPointer ? null : t.baseType;

    /// <summary>A declared type, a generic parameter (`T`) standing for <paramref name="element"/> — what the owner holds.</summary>
    private static Il2CppTypeDefinition TypeIn(Il2CppTypeReflectionData t, Il2CppTypeDefinition element) =>
        t != null && t.variableGenericParamName != null ? element : TypeOf(t);

    /// <summary>The elements' type of a value of type <paramref name="t"/>: an array's, a one-parameter generic's (`List&lt;X&gt;`).</summary>
    private static Il2CppTypeDefinition ElementsOf(Il2CppTypeReflectionData t, Il2CppTypeDefinition element)
    {
        if (t == null) return null;
        if (t.isArray) return TypeIn(t.arrayType, element);
        if (t.isGenericType && t.genericParams?.Length == 1) return TypeIn(t.genericParams[0], element);
        return null;
    }

    private string Origin(string text, Il2CppTypeDefinition type, Il2CppTypeDefinition element = null)
    {
        _originType[text] = type;
        if (element != null) _originElement[text] = element;
        return "@" + text;
    }

    /// <summary>The element type of the array type a metadata slot names, or null.</summary>
    private static string ArrayTypeAt(ulong slot) => TypeUsageAt(slot) is { isArray: true } t ? TypeOf(t.arrayType)?.FullName ?? "?" : null;

    /// <summary>The class a metadata slot names (a `TypeInfo` usage), or null.</summary>
    private static Il2CppTypeDefinition ClassAt(ulong slot) => TypeOf(TypeUsageAt(slot));

    /// <summary>The field of <paramref name="type"/> (or a base type) at this offset, instance or static.</summary>
    private static Il2CppFieldReflectionData FieldAt(Il2CppTypeDefinition type, long offset, bool isStatic)
    {
        for (var t = type; t != null; t = TypeOf(t.BaseType))
        {
            foreach (var f in t.FieldInfos ?? Array.Empty<Il2CppFieldReflectionData>())
                if (f.FieldOffset == offset && f.Attributes.HasFlag(System.Reflection.FieldAttributes.Static) == isStatic) return f;
            if (isStatic) break;   // statics are the class's own
        }

        return null;
    }

    private static ulong? Slot(in Instruction x, int bitness)
    {
        if (x.IsIPRelativeMemoryOperand) return x.IPRelativeMemoryAddress;
        if (bitness == 32)
            for (int o = 0; o < x.OpCount; o++)
                if (x.GetOpKind(o) == OpKind.Memory && x.MemoryBase == Register.None && x.MemoryIndex == Register.None) return x.MemoryDisplacement64;
        return null;
    }

    // ─── the walk ───────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Walks one method's code from its entry along every branch, knowing which register or stack slot (`[rsp+X]`, `[rbp+X]`) holds which literal load, and answers, for each load, the managed calls it reaches as an
    /// argument — `call T::M, argument "name"` (the parameter's name from the metadata; RCX of an instance method is the object itself: `call T::M, on the text`). At each Replace it also notes what RDX (the old text)
    /// and R8 (the new text) hold. A call clobbers the caller-saved registers; anything else written into a register forgets what it held. A path stops at a return or a jump out of the method (a jump to a managed
    /// method is a tail call: its arguments count); a state already seen at an instruction is not walked again. x64 only.
    /// </summary>
    private Dictionary<int, HashSet<string>> Walk(List<Instruction> ins, Dictionary<int, string> loads, Dictionary<int, Il2CppTypeDefinition> classes, Il2CppMethodDefinition self)
    {
        var found = new Dictionary<int, HashSet<string>>();
        _walking = $"{self.DeclaringType?.FullName}::{self.Name}";
        _producedBy = new Dictionary<string, int>(StringComparer.Ordinal);
        int lastCall = -1;
        ulong callAt = 0;   // the address of the call being told (CodeFacts.CallSites)
        static bool IsLoad(string v) => v.Length > 0 && v[0] != '@';
        // factsOnly: a generic method's instance (`List<string>.Add`) — told to the facts, never as a literal's consumer: the extraction's units were measured with those calls passed over
        void Arguments(Dictionary<string, string> state, Il2CppMethodDefinition m, bool factsOnly = false)
        {
            var parameters = m.Parameters ?? Array.Empty<Il2CppParameterReflectionData>();
            for (int r = 0; r < ArgumentRegisters.Length && !factsOnly; r++)
            {
                if (!state.TryGetValue(ArgumentRegisters[r].ToString(), out var load) || !IsLoad(load)) continue;
                int p = m.IsStatic ? r : r - 1;
                string what = p < 0 ? "on the text" : p < parameters.Length ? $"argument \"{parameters[p].ParameterName}\"" : $"argument {p + 1}";
                int k = int.Parse(load);
                if (!found.TryGetValue(k, out var set)) found[k] = set = new HashSet<string>(StringComparer.Ordinal);
                set.Add($"call {m.DeclaringType?.FullName}::{m.Name}, {what}");
            }

            // where each TEXT argument of a call comes from: what a caller hands `GenerateHeroData(…, name)`
            if (_followWrites)
                for (int r = 0; r < ArgumentRegisters.Length; r++)
                {
                    int p = m.IsStatic ? r : r - 1;
                    if (p < 0 || p >= parameters.Length || TypeOf(parameters[p].Type)?.FullName != "System.String") continue;
                    string key = $"argument \"{parameters[p].ParameterName}\" of {m.DeclaringType?.FullName}::{m.Name}";
                    string origin = !state.TryGetValue(ArgumentRegisters[r].ToString(), out var a) ? "?"
                        : IsLoad(a) ? "literal " + JsonText.Quote(loads[int.Parse(a)]) : a.Substring(1);
                    CodeFacts.Count(_facts.PassedFrom, key, $"{origin}   — in {_walking}");
                }

            // the whole call, every argument together: the pieces of one Concat, a table reader's file and column — what argument-by-argument tables cannot pair
            if (_followWrites)
            {
                var all = new List<string>();
                var from = new List<int>();
                int count = (m.IsStatic ? 0 : 1) + parameters.Length;
                for (int r = 0; r < Math.Min(count, ArgumentRegisters.Length); r++)
                {
                    bool has = state.TryGetValue(ArgumentRegisters[r].ToString(), out var a);
                    all.Add(!has ? "?" : IsLoad(a) ? "literal " + JsonText.Quote(loads[int.Parse(a)]) : a.Substring(1));
                    from.Add(has && _producedBy.TryGetValue(a, out int by) ? by : -1);
                }

                _facts.Calls.Add(new CodeCall($"{m.DeclaringType?.FullName}::{m.Name}", _walking, all, from));
                lastCall = _facts.Calls.Count - 1;
                _facts.CallSites[lastCall] = callAt;
                // an array handed to the call, as filled on THIS path: one `object[]` made once and refilled before each of seven `Format` calls kept only the last fill
                foreach (string arg in all)
                    if (CellsOnPath(state, arg) is { } cellsNow)
                    {
                        if (!_facts.CallArrays.TryGetValue(lastCall, out var handed)) _facts.CallArrays[lastCall] = handed = new Dictionary<string, SortedDictionary<int, (string Origin, int From)>>(StringComparer.Ordinal);
                        handed[arg] = cellsNow;
                    }
            }

            if (IsReplace(m) && state.TryGetValue("RDX", out var old) && IsLoad(old))
            {
                bool literal = state.TryGetValue("R8", out var by) && IsLoad(by);
                _facts.Replace(loads[int.Parse(old)], literal, by?.Substring(1));
            }
        }

        var at = new Dictionary<ulong, int>(ins.Count);
        for (int i = 0; i < ins.Count; i++) at[ins[i].IP] = i;
        var seen = new HashSet<(int, string)>();
        // each path carries what its own calls answered: a value made before a branch is the call made on THIS path
        var work = new Stack<(int Index, Dictionary<string, string> State, Dictionary<string, int> Produced)>();
        // what the method is handed: the object itself (an instance method) and its arguments
        var entry = new Dictionary<string, string>();
        var selfParams = self.Parameters ?? Array.Empty<Il2CppParameterReflectionData>();
        for (int r = 0; r < ArgumentRegisters.Length; r++)
        {
            int p = self.IsStatic ? r : r - 1;
            if (p < 0) entry[ArgumentRegisters[r].ToString()] = Origin($"this {self.DeclaringType?.FullName}", self.DeclaringType);
            else if (p < selfParams.Length) entry[ArgumentRegisters[r].ToString()] = Origin($"argument \"{selfParams[p].ParameterName}\" of {self.DeclaringType?.FullName}::{self.Name}", TypeOf(selfParams[p].Type));
        }

        work.Push((0, entry, new Dictionary<string, int>(StringComparer.Ordinal)));
        var variants = new HashSet<(int, string, string)>();
        // the instructions a jump lands on: where two paths join
        var joins = new HashSet<int>(ins.Where(y => y.FlowControl is FlowControl.ConditionalBranch or FlowControl.UnconditionalBranch)
            .Select(y => at.TryGetValue(y.NearBranchTarget, out int t) ? t : -1).Where(t => t >= 0));
        while (work.Count > 0)
        {
            var (i, state, produced) = work.Pop();
            _producedBy = produced;
            bool lastLeg = false, called = false;   // a path met again with other arguments: up to its next call only (ArgumentsOf)
            int legSteps = 0;
            while (i < ins.Count)
            {
                if (lastLeg && (called || ++legSteps > ins.Count)) break;   // its call told — or none ahead: the leg ends
                string sig = Signature(state);
                var x = ins[i];
                if (!seen.Add((i, sig)) && !lastLeg)
                {
                    // where two paths join (a jump's target): other arguments go on to the next call (the first path's own were kept when it went by)
                    if (lastLeg || !joins.Contains(i) || !variants.Add((i, sig, ArgumentsOf(state)))) break;
                    lastLeg = true;
                    called = false;   // its next call from HERE (the path made others before the join)
                }
                else if (joins.Contains(i)) variants.Add((i, sig, ArgumentsOf(state)));
                if (x.FlowControl == FlowControl.Call)
                {
                    called = true;
                    callAt = x.IP;
                    bool managed = LibCpp2IlMain.MethodsByPtr.TryGetValue(x.NearBranchTarget, out var ms) && ms.Count > 0;
                    // an instance of a generic method (`List<string>.Add` at its own address): its base method, for the facts
                    var generic = !managed && LibCpp2IlMain.Binary.ConcreteGenericImplementationsByAddress.TryGetValue(x.NearBranchTarget, out var gs) && gs.Count > 0
                        ? gs[0].BaseMethod : null;
                    // SHARED generic code (one body for every `List<T>` of reference types): no name at its address, but the caller hands it the method it runs as — a MethodRef loaded into an argument register just before
                    bool shared = false;
                    if (!managed && generic == null && SharedMethodBefore(ins, i) is Il2CppMethodDefinition sm) { generic = sm; shared = true; }
                    lastCall = -1;
                    // the runtime's array maker handed an array type: the array it makes, named by where it is made
                    string newArray = !managed && generic == null && state.TryGetValue("RCX", out var arrayType) && arrayType.StartsWith("@array ", StringComparison.Ordinal) ? arrayType.Substring(7) : null;
                    if (managed) Arguments(state, ms[0]);
                    else if (generic != null) Arguments(state, generic, factsOnly: true);
                    // a runtime helper handed the address of a field and a value: the write barrier after a store into that field (`Il2CppCodeGenWriteBarrier(&obj->field, value)`: RCX, RDX);
                    // the store itself was told at the `mov`, so this only tells a value the `mov` did not have
                    else if (state.TryGetValue("RCX", out var address) && address.StartsWith("@&", StringComparison.Ordinal)
                             && state.TryGetValue("RDX", out var put) && put.StartsWith("@", StringComparison.Ordinal))
                        Written(address.Substring(2), put, loads);
                    // what the call is made on, for its answer's name: `HeroData.get_Name of (this LoadPanel)` (a shared generic call too: `List<T>.get_Item` named by its MethodRef above)
                    string onOrigin = (managed ? !ms[0].IsStatic : shared && !generic.IsStatic) && state.TryGetValue("RCX", out var rcx) && !IsLoad(rcx) ? rcx.Substring(1) : null;
                    string on = onOrigin != null ? " of (" + onOrigin + ")" : "";
                    // what the object the call is made on holds: a `T` it answers is one of those (`List<X>.get_Item`)
                    Il2CppTypeDefinition onHolds = null;
                    if (onOrigin != null) _originElement.TryGetValue(onOrigin, out onHolds);
                    // a runtime helper handed a class: the object it makes (`il2cpp_codegen_object_new(HeroData_TypeInfo)`)
                    string made = !managed && state.TryGetValue("RCX", out var klass) && klass.StartsWith("@class ", StringComparison.Ordinal)
                        && !(state.TryGetValue("RDX", out var castee) && castee.StartsWith("@", StringComparison.Ordinal) && !castee.StartsWith("@class ", StringComparison.Ordinal))
                        ? klass.Substring(7) : null;
                    // a runtime helper handed an object and a class: a cast, answering the object (`Resources.Load(…)` cast to TextAsset before `get_text()`)
                    string cast = null;
                    if (!managed && generic == null && made == null && state.TryGetValue("RCX", out var c1) && state.TryGetValue("RDX", out var c2))
                    {
                        bool k1 = c1.StartsWith("@class ", StringComparison.Ordinal), k2 = c2.StartsWith("@class ", StringComparison.Ordinal);
                        if (k1 != k2) { string obj = k1 ? c2 : c1; if (obj.StartsWith("@", StringComparison.Ordinal) && !obj.StartsWith("@&", StringComparison.Ordinal)) cast = obj; }
                    }

                    // an unnamed helper that answers a static field (IL2CPP's accessor shape, its body folded with others'): its body walked by the same steps, its answer kept when it is a static
                    string inlined = !managed && generic == null && made == null && cast == null ? StaticAnswerOf(x.NearBranchTarget) : null;
                    // the runtime's array store (`SetAt(array, index, value)`): a cell of an array made here
                    if (!managed && generic == null && state.TryGetValue("RCX", out var storedIn) && ArrayMade(storedIn)
                        && state.TryGetValue("RDX", out var index) && index.StartsWith("@int ", StringComparison.Ordinal) && int.TryParse(index.Substring(5), out int cellAt)
                        && cellAt >= 0 && state.TryGetValue("R8", out var cellValue) && IsArraySetter(x.NearBranchTarget))
                        StoreCell(storedIn.Substring(1), cellAt, cellValue, loads, state);
                    foreach (var reg in CallerSaved) state.Remove(reg.ToString());
                    if (newArray != null) { state["RAX"] = $"@new {newArray}[] in {_walking} @{x.IP:X}"; i++; continue; }
                    if (inlined != null) { state["RAX"] = inlined; i++; continue; }
                    if (cast != null) { state["RAX"] = cast; i++; continue; }
                    if (made != null && _originType.TryGetValue("class " + made, out var madeType))
                        // where it is made: two lists made by one method are two objects
                        state["RAX"] = Origin($"new {made} in {_walking} @{x.IP:X}", madeType);
                    else if (managed && ms[0].ReturnType != null && TypeIn(ms[0].ReturnType, onHolds) is var rt)
                    {
                        // a call already on the path (`x = x.Next()` in a loop): the same origin, so the walk ends
                        // `()`: a method taking nothing, which a variable's path can call
                        string call = $"return of {ms[0].DeclaringType?.FullName}::{ms[0].Name}{((ms[0].Parameters?.Length ?? 0) == 0 ? "()" : "(…)")}";
                        // a text COMPOSED here (Concat, Format) is named by where it is composed: two of them alive at once in one method would be one origin, and the call that made the first taken for the second's
                        if (ms[0].DeclaringType?.FullName == "System.String" && ms[0].Name is "Concat" or "Format") call = call.Replace("(…)", $"(…@{x.IP:X})");
                        state["RAX"] = on.Contains(call + " ", StringComparison.Ordinal) || on.EndsWith(call + ")", StringComparison.Ordinal)
                            ? "@" + on.Substring(5, on.Length - 6) : Origin(call + on, rt, ElementsOf(ms[0].ReturnType, onHolds));
                        // the call that made this value, for the field it is stored into: the same text from two calls on one reader (`GetValueAt` per column) is told apart by the latest call
                        if (lastCall >= 0) _producedBy[state["RAX"]] = lastCall;
                    }
                    // a collection's indexer run as shared code, on an object whose elements the walk knows: one of them
                    else if (shared && generic.Name == "get_Item" && onOrigin != null && onHolds != null)
                        state["RAX"] = Origin(onOrigin.StartsWith("element of (", StringComparison.Ordinal) ? onOrigin : $"element of ({onOrigin})", onHolds);
                    // what a generic method's instance answers (`Resources.Load<TextAsset>("GameData/…")`): named, so that what is read from it is followed (its `T` is the instance's, not known here)
                    else if (generic != null && _followWrites)
                    {
                        state["RAX"] = Origin($"return of {generic.DeclaringType?.FullName}::{generic.Name}(…)", null);
                        if (lastCall >= 0) _producedBy[state["RAX"]] = lastCall;
                    }

                    i++;
                    continue;
                }

                // what the method gives back: `HeroData::HeroName()` returns `HeroData.heroName of (this HeroData)`
                if (x.FlowControl == FlowControl.Return && _followWrites && state.TryGetValue("RAX", out var given) && given.StartsWith("@", StringComparison.Ordinal))
                {
                    CodeFacts.Count(_facts.Returns, _walking, given.Substring(1));
                    if (_producedBy.TryGetValue(given, out int answeredBy)) ReturnedCall(answeredBy);
                }

                // a SWITCH (`jmp rcx` through a table of offsets): every case walked, each with the state at the jump
                if (x.FlowControl == FlowControl.IndirectBranch && !lastLeg)
                    foreach (int target in JumpTable(ins, i, at))
                        work.Push((target, new Dictionary<string, string>(state), new Dictionary<string, int>(_producedBy, StringComparer.Ordinal)));
                if (x.FlowControl is FlowControl.Return or FlowControl.IndirectBranch or FlowControl.Interrupt or FlowControl.Exception) break;
                if (x.FlowControl == FlowControl.UnconditionalBranch)
                {
                    if (at.TryGetValue(x.NearBranchTarget, out int t)) { i = t; continue; }
                    // a jump out of the method: a tail call when it lands on a managed method; this path ends
                    if (LibCpp2IlMain.MethodsByPtr.TryGetValue(x.NearBranchTarget, out var tail) && tail.Count > 0)
                    {
                        callAt = x.IP;
                        Arguments(state, tail[0]);
                        // its answer is this method's: the call was just told
                        if (_followWrites) ReturnedCall(lastCall);
                    }

                    break;
                }

                // a last leg goes straight to its call: it opens no other path (the walk it rejoined has them all)
                if (x.FlowControl == FlowControl.ConditionalBranch && !lastLeg && at.TryGetValue(x.NearBranchTarget, out int b))
                    work.Push((b, new Dictionary<string, string>(state), new Dictionary<string, int>(_producedBy, StringComparer.Ordinal)));
                Step(x, i, state, loads, classes);
                i++;
            }
        }

        return found;
    }

    /// <summary>
    /// The cases of a switch compiled to a jump table (MSVC x64, IL2CPP's compiler): `cmp idx,N` / `ja default` bounds it, `lea base,[imageBase]` / `mov ecx,[base+idx*4+table]` / `add rcx,base` / `jmp rcx` reads it —
    /// N + 1 offsets of four bytes from the image base. The instructions of this method each lands on; none when the shape is not this.
    /// </summary>
    private static List<int> JumpTable(List<Instruction> ins, int jump, Dictionary<ulong, int> at)
    {
        var targets = new List<int>();
        var target = ins[jump].Op0Register;
        int read = -1;
        for (int k = jump - 1; k >= 0 && k >= jump - 6; k--)
            if (ins[k].Mnemonic is Mnemonic.Mov or Mnemonic.Movsxd && ins[k].Op0Kind == OpKind.Register && ins[k].Op1Kind == OpKind.Memory
                && ins[k].Op0Register.GetFullRegister() == target.GetFullRegister() && ins[k].MemoryIndex != Register.None && ins[k].MemoryIndexScale == 4)
            { read = k; break; }
        if (read < 0) return targets;
        var r = ins[read];
        // the base: an address loaded by `lea` just before (the image base)
        ulong? imageBase = null;
        for (int k = read - 1; k >= 0 && k >= read - 6; k--)
            if (ins[k].Mnemonic == Mnemonic.Lea && ins[k].Op0Kind == OpKind.Register && ins[k].Op0Register.GetFullRegister() == r.MemoryBase.GetFullRegister())
            { imageBase = ins[k].MemoryBase == Register.RIP ? ins[k].IPRelativeMemoryAddress : ins[k].MemoryDisplacement64; break; }
        if (imageBase == null) return targets;
        // the bound: `cmp idx, N` before the read
        long count = -1;
        for (int k = read - 1; k >= 0 && k >= read - 12; k--)
            if (ins[k].Mnemonic == Mnemonic.Cmp && ins[k].Op0Kind == OpKind.Register && ins[k].Op0Register.GetFullRegister() == r.MemoryIndex.GetFullRegister()
                && ins[k].Op1Kind is OpKind.Immediate8 or OpKind.Immediate8to32 or OpKind.Immediate32 or OpKind.Immediate8to64 or OpKind.Immediate32to64)
            { count = (long)ins[k].GetImmediate(1) + 1; break; }
        if (count <= 0) return targets;
        var bin = LibCpp2IlMain.Binary;
        var content = bin.GetRawBinaryContent();
        ulong table = imageBase.Value + r.MemoryDisplacement64;
        for (long c = 0; c < count; c++)
        {
            if (!bin.TryMapVirtualAddressToRaw(table + (ulong)(c * 4), out long raw) || raw < 0 || raw + 4 > content.LongLength) break;
            uint offset = BitConverter.ToUInt32(content, (int)raw);
            if (at.TryGetValue(imageBase.Value + offset, out int t)) targets.Add(t);
        }

        return targets.Distinct().ToList();
    }

    /// <summary>
    /// A value put in a cell of an array made here, for the Concat or Format that takes the array: kept for the method (the last fill) and in the PATH's state (`cell &lt;array&gt;#&lt;n&gt;`, copied at every fork like the
    /// registers) — what a call is handed is what its own path filled, not another branch's.
    /// </summary>
    private void StoreCell(string array, int cell, string put, Dictionary<int, string> loads, Dictionary<string, string> state)
    {
        if (put == null) return;
        string origin = put.Length > 0 && put[0] != '@' ? "literal " + JsonText.Quote(loads[int.Parse(put)]) : put.Substring(1);
        int by = _producedBy.TryGetValue(put, out int b) ? b : -1;
        if (!_facts.ArrayStores.TryGetValue(array, out var cells)) _facts.ArrayStores[array] = cells = new SortedDictionary<int, (string, int)>();
        cells[cell] = (origin, by);
        // every value seen in the cell, one per branch that fills it
        if (!_facts.ArrayCellValues.TryGetValue(array, out var seen)) _facts.ArrayCellValues[array] = seen = new SortedDictionary<int, List<(string, int)>>();
        if (!seen.TryGetValue(cell, out var values)) seen[cell] = values = new List<(string, int)>();
        if (!values.Any(v => v.Item1 == origin)) values.Add((origin, by));
        // `@` first: an origin, out of the state's Signature (told apart, a path per fill made one game's walk endless)
        state[$"{CellKey}{array}#{cell}"] = "@" + origin + "\u0001" + by;
    }

    /// <summary>The cells of an array as the walked path filled them (<see cref="StoreCell"/>); null when it filled none.</summary>
    private static SortedDictionary<int, (string Origin, int From)> CellsOnPath(Dictionary<string, string> state, string array)
    {
        SortedDictionary<int, (string, int)> cells = null;
        string prefix = CellKey + array + "#";
        foreach (var p in state)
        {
            if (!p.Key.StartsWith(prefix, StringComparison.Ordinal) || !int.TryParse(p.Key.Substring(prefix.Length), out int n)) continue;
            int sep = p.Value.LastIndexOf('\u0001');
            (cells ??= new SortedDictionary<int, (string, int)>())[n] = (p.Value.Substring(1, sep - 1), int.Parse(p.Value.Substring(sep + 1)));
        }

        return cells;
    }

    /// <summary>
    /// Whether an unnamed function is IL2CPP's array STORE helper — `SetAt(array: RCX, index: RDX, value: R8)`: the index checked against the array's length (`cmp edx, [rcx+18h]`), then R8 written into the cell
    /// (`lea rcx, [rcx+rdx*8]`, `add rcx, 20h`, `mov [rcx], r8`). What an `object[]` handed to `String.Format` is filled with: stored through this call, not by a `mov` into the array. The shape of a 64-bit IL2CPP
    /// array (length at 18h, data at 20h), not of a game. Kept per address.
    /// </summary>
    private bool IsArraySetter(ulong target)
    {
        if (_arraySetters.TryGetValue(target, out bool known)) return known;
        bool lengthChecked = false, indexed = false, stored = false;
        var bin = LibCpp2IlMain.Binary;
        if (bin.TryMapVirtualAddressToRaw(target, out long raw) && raw > 0)
        {
            var content = bin.GetRawBinaryContent();
            var decoder = Iced.Intel.Decoder.Create(64, new ByteArrayCodeReader(content, (int)raw, (int)Math.Min(0x60, content.LongLength - raw)), target);
            for (int k = 0; k < 16; k++)
            {
                decoder.Decode(out var y);
                if (y.IsInvalid || y.FlowControl is FlowControl.Return or FlowControl.Call) break;
                if (y.Mnemonic == Mnemonic.Cmp && y.Op0Kind == OpKind.Register && y.Op0Register.GetFullRegister() == Register.RDX
                    && y.Op1Kind == OpKind.Memory && y.MemoryBase == Register.RCX && y.MemoryIndex == Register.None && y.MemoryDisplacement64 == 0x18)
                    lengthChecked = true;
                if (y.Op1Kind == OpKind.Memory && y.MemoryBase == Register.RCX && y.MemoryIndex.GetFullRegister() == Register.RDX && y.MemoryIndexScale == 8) indexed = true;
                if (y.Op0Kind == OpKind.Memory && y.Mnemonic == Mnemonic.Mov && y.Op1Kind == OpKind.Register && y.Op1Register.GetFullRegister() == Register.R8
                    && (y.MemoryIndex.GetFullRegister() == Register.RDX && y.MemoryIndexScale == 8 || indexed))
                    stored = true;
                if (y.FlowControl == FlowControl.UnconditionalBranch && stored) break;
            }
        }

        bool setter = lengthChecked && stored;
        _arraySetters[target] = setter;
        return setter;
    }

    /// <summary>
    /// What an unnamed function answers when that is a static field: its body decoded up to its first `ret` and walked by <see cref="Step"/> (calls inside it — the class's initialisation — passed over, the
    /// fall-through path taken), RAX read at the end. Null for anything else: only a static is a fact the walk can carry out of a body it does not own. Kept per address.
    /// </summary>
    private string StaticAnswerOf(ulong target)
    {
        if (_staticAnswers.TryGetValue(target, out var known)) return known;
        string answer = null;
        var bin = LibCpp2IlMain.Binary;
        if (bin.TryMapVirtualAddressToRaw(target, out long raw) && raw > 0)
        {
            var content = bin.GetRawBinaryContent();
            var decoder = Iced.Intel.Decoder.Create(64, new ByteArrayCodeReader(content, (int)raw, (int)Math.Min(0x400, content.LongLength - raw)), target);
            var body = new List<Instruction>();
            while (true)
            {
                decoder.Decode(out var y);
                if (y.IsInvalid) { body.Clear(); break; }
                body.Add(y);
                if (y.FlowControl == FlowControl.Return) break;
                if (decoder.IP >= target + 0x400) { body.Clear(); break; }   // no return in reach: not a small accessor
            }

            var classes = new Dictionary<int, Il2CppTypeDefinition>();
            for (int k = 0; k < body.Count; k++)
            {
                var y = body[k];
                if (y.Mnemonic != Mnemonic.Mov || y.Op0Kind != OpKind.Register || y.Op1Kind != OpKind.Memory || y.MemoryIndex != Register.None) continue;
                if (y.MemoryBase != Register.None && y.MemoryBase != Register.RIP) continue;
                ulong slot = y.MemoryBase == Register.RIP ? y.IPRelativeMemoryAddress : y.MemoryDisplacement64;
                if (bin.TryMapVirtualAddressToRaw(slot, out _) && ClassAt(slot) is Il2CppTypeDefinition c) classes[k] = c;
            }

            var state = new Dictionary<string, string>();
            var loads = new Dictionary<int, string>();
            for (int k = 0; k < body.Count; k++)
            {
                var y = body[k];
                if (y.FlowControl == FlowControl.Call) { foreach (var reg in CallerSaved) state.Remove(reg.ToString()); continue; }
                if (y.FlowControl is FlowControl.Return) break;
                if (y.FlowControl is FlowControl.ConditionalBranch or FlowControl.UnconditionalBranch) continue;   // the fall-through
                Step(y, k, state, loads, classes);
            }

            if (state.TryGetValue("RAX", out var rax) && rax.StartsWith("@static ", StringComparison.Ordinal)) answer = rax;
        }

        _staticAnswers[target] = answer;
        return answer;
    }

    /// <summary>
    /// The method a call to SHARED generic code runs as: a MethodRef usage loaded from a metadata slot into an argument register (`mov r8,[slot]`), looked for back from the call to the previous call — this call's own
    /// arguments. Null when there is none.
    /// </summary>
    private static Il2CppMethodDefinition SharedMethodBefore(List<Instruction> ins, int call)
    {
        for (int k = call - 1; k >= 0 && ins[k].FlowControl != FlowControl.Call; k--)
        {
            var y = ins[k];
            if (y.Mnemonic != Mnemonic.Mov || y.OpCount != 2 || y.Op0Kind != OpKind.Register || y.Op1Kind != OpKind.Memory) continue;
            if (!ArgumentRegisters.Contains(y.Op0Register.GetFullRegister())) continue;
            if (y.MemoryBase != Register.None && y.MemoryBase != Register.RIP) continue;
            var usage = UsageAt(y.MemoryBase == Register.RIP ? y.IPRelativeMemoryAddress : y.MemoryDisplacement64);
            if (usage is { Type: MetadataUsageType.MethodRef } && usage.AsGenericMethodRef() is { BaseMethod: { } m }) return m;
            if (usage is { Type: MetadataUsageType.MethodDef } && usage.AsMethod() is { } d) return d;
        }

        return null;
    }

    /// <summary>The BCL's two Replace that take the old text then the new one (an instance method: RCX, RDX, R8).</summary>
    private static bool IsReplace(Il2CppMethodDefinition m) =>
        m.Name == "Replace" && m.DeclaringType?.FullName is "System.String" or "System.Text.StringBuilder";

    // What makes a state new: where the literal LOADS are, as before origins were followed. An origin rides along with the first path that brings it: told apart, every path of a method was a new state and one
    // game's walk never ended (over ten minutes where it took seconds).
    private static string Signature(Dictionary<string, string> state) =>
        string.Join("\u0001", state.Where(p => p.Value.Length > 0 && p.Value[0] != '@').OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + "=" + p.Value));

    // What the next call is handed: a path met again under the same signature but with other ARGUMENTS goes on to that call, tells it, and stops (Walk). Putting the arguments in the signature instead made one
    // game's walk go from 9 s to more than ten minutes. ⚠ TRIED and taken out: the cells a path filled in this key (no variant more was walked, and two other lines were lost).
    private static string ArgumentsOf(Dictionary<string, string> state) =>
        string.Join("\u0001", ArgumentRegisters.Select(r => state.TryGetValue(r.ToString(), out var v) ? v : ""));

    /// <summary>A stack slot as a name, when the operand is one (`[rsp+X]`, `[rbp+X]`, no index).</summary>
    private static string StackSlot(in Instruction x, int operand) =>
        x.GetOpKind(operand) == OpKind.Memory && x.MemoryIndex == Register.None && x.MemoryBase is Register.RSP or Register.RBP
            ? $"{x.MemoryBase}{(long)x.MemoryDisplacement64:+0;-0}" : null;

    private void Step(in Instruction x, int i, Dictionary<string, string> state, Dictionary<int, string> loads, Dictionary<int, Il2CppTypeDefinition> classes)
    {
        if (x.OpCount == 0) return;
        // IL2CPP's inlined type check: an object's class (or its hierarchy) compared to a class (`cmp [rcx+rax*8-8], r8`) — past the check, the object IS of that class. First: the comparison may read memory,
        // which the stores below would take for a write.
        if (x.Mnemonic == Mnemonic.Cmp && x.OpCount == 2) { CheckedAs(x, state); return; }
        // a register or slot holds the LOAD (its index), so that what reaches a call is told per read
        if (loads.ContainsKey(i)) { state[x.Op0Register.GetFullRegister().ToString()] = i.ToString(); return; }
        // a class's pointer: its statics are read through it (`mov rax, [cls]`, `mov rax, [rax+X]`, `mov rax, [rax+off]`)
        if (classes.TryGetValue(i, out var cls)) { state[x.Op0Register.GetFullRegister().ToString()] = Origin($"class {cls.FullName}", cls); return; }
        if (_arrayTypes.TryGetValue(i, out var arrayOf)) { state[x.Op0Register.GetFullRegister().ToString()] = "@array " + arrayOf; return; }
        // the address of a CELL of an array made here (`lea rcx, [arr+28h]`: cell 1, after the 0x20 bytes of its header)
        if (x.Mnemonic == Mnemonic.Lea && x.Op0Kind == OpKind.Register && x.MemoryIndex == Register.None && x.MemoryBase != Register.None
            && state.TryGetValue(x.MemoryBase.GetFullRegister().ToString(), out var arrayMade) && ArrayMade(arrayMade)
            && (long)x.MemoryDisplacement64 >= 0x20 && ((long)x.MemoryDisplacement64 - 0x20) % 8 == 0)
        {
            state[x.Op0Register.GetFullRegister().ToString()] = $"@&cell {((long)x.MemoryDisplacement64 - 0x20) / 8} of ({arrayMade.Substring(1)})";
            return;
        }

        // a read through a register holding an origin: a field of it — or, from a class, the block of its statics
        if (x.Mnemonic == Mnemonic.Mov && x.OpCount == 2 && x.Op0Kind == OpKind.Register && x.Op1Kind == OpKind.Memory
            // RBP too when it holds an object (a register like another — `this`), never the frame
            && x.MemoryBase != Register.None && x.MemoryBase != Register.RSP && x.MemoryIndex == Register.None
            && state.TryGetValue(x.MemoryBase.GetFullRegister().ToString(), out var baseValue) && !(baseValue.Length > 0 && baseValue[0] != '@'))
        {
            string dest0 = x.Op0Register.GetFullRegister().ToString();
            string of = baseValue.Substring(1);
            _originType.TryGetValue(of, out var type);
            long offset = (long)x.MemoryDisplacement64;
            if (of.StartsWith("class ", StringComparison.Ordinal)) { state[dest0] = Origin("statics of " + of.Substring(6), type); return; }
            // an object's class (`mov r10, [rax]`, offset 0) and what is read from it (its hierarchy): kept as "klass of (X)", so that the inlined type check that compares it to a class can tell X's type (CheckedAs)
            if (offset == 0 && !of.StartsWith("klass of (", StringComparison.Ordinal) && !of.StartsWith("statics of ", StringComparison.Ordinal))
            { state[dest0] = Origin($"klass of ({of})", null); return; }
            if (of.StartsWith("klass of (", StringComparison.Ordinal)) { state[dest0] = "@" + of; return; }
            if (of.StartsWith("statics of ", StringComparison.Ordinal))
            {
                var sf = type != null ? FieldAt(type, offset, isStatic: true) : null;
                if (sf != null) { state[dest0] = Origin($"static {type.FullName}.{sf.Field.Name}", TypeOf(sf.Field.FieldType), ElementsOf(sf.Field.FieldType, null)); return; }
            }
            // an array read at a FIXED place (`mov r8, [items+50h]`: element 6 of a list's array) — an element too
            else if ((type == null || FieldAt(type, offset, isStatic: false) == null) && offset >= 0x20 && _originElement.TryGetValue(of, out var fixedElement))
            {
                state[dest0] = Origin(of.StartsWith("element of (", StringComparison.Ordinal) ? of : $"element of ({of})", fixedElement);
                return;
            }
            // the inner array of a collection whose own type the walk does not hold (a generic instance, `List<string>`): what it holds goes on with it (`[list+10h]` then `[items+50h]`)
            // (a generic class's own fields carry no offset the instance's code uses: not found, the same)
            else if ((type == null || FieldAt(type, offset, isStatic: false) == null) && offset < 0x20 && _originElement.TryGetValue(of, out var inner))
            {
                state[dest0] = Origin(of.StartsWith("items of (", StringComparison.Ordinal) ? of : $"items of ({of})", null, inner);
                return;
            }
            else if (type != null && FieldAt(type, offset, isStatic: false) is { } f)
            {
                // a field already on the path (a list walked `node = node.next`): the path stays the same, so the walk ends
                string step = $".{f.Field.Name}";
                string path = of.EndsWith(step, StringComparison.Ordinal) || of.Contains(step + " ", StringComparison.Ordinal) ? of : $"{type.FullName}{step} of ({of})";
                _originElement.TryGetValue(of, out var held);
                state[dest0] = Origin(path, TypeIn(f.Field.FieldType, held), ElementsOf(f.Field.FieldType, held));
                return;
            }
        }

        // an element of an array (`mov rcx, [items + i*8 + 20h]`, the inlined read of a list): of the type its owner holds
        if (x.Mnemonic == Mnemonic.Mov && x.OpCount == 2 && x.Op0Kind == OpKind.Register && x.Op1Kind == OpKind.Memory
            && x.MemoryBase != Register.None && x.MemoryIndex != Register.None
            && state.TryGetValue(x.MemoryBase.GetFullRegister().ToString(), out var arrayValue) && arrayValue.StartsWith("@", StringComparison.Ordinal)
            && _originElement.TryGetValue(arrayValue.Substring(1), out var elementType))
        {
            string of = arrayValue.Substring(1);
            string element = of.StartsWith("element of (", StringComparison.Ordinal) ? of : $"element of ({of})";
            state[x.Op0Register.GetFullRegister().ToString()] = Origin(element, elementType);
            return;
        }

        // the address of a field (`lea rdx, [obj+off]`): IL2CPP writes an object field through its write barrier, `il2cpp_gc_wbarrier_set_field(obj, &obj->field, value)` — told when that call comes (Walk)
        if (x.Mnemonic == Mnemonic.Lea && x.Op0Kind == OpKind.Register && FieldOfOperand(x, state) is string addressed)
        {
            state[x.Op0Register.GetFullRegister().ToString()] = Origin("&" + addressed, null);
            return;
        }

        if (x.Op0Kind == OpKind.Memory)
        {
            // a field written: `mov [obj+off], reg`, or through its address taken just before (`lea rcx, [obj+off]`, `mov [rcx], reg` — the shape IL2CPP gives a store followed by its write barrier)
            if (x.Mnemonic == Mnemonic.Mov && x.OpCount == 2 && x.Op1Kind == OpKind.Register && CellOf(x, state) is var (array, cell) && array != null)
            {
                // a cell of an array made here: what is put in it, for the Concat that takes the array
                state.TryGetValue(x.Op1Register.GetFullRegister().ToString(), out var put);
                StoreCell(array, cell, put, loads, state);
            }
            else if (x.Mnemonic == Mnemonic.Mov && x.OpCount == 2 && x.Op1Kind == OpKind.Register)
            {
                string written = FieldOfOperand(x, state);
                if (written == null && x.MemoryIndex == Register.None && x.MemoryDisplacement64 == 0 && x.MemoryBase != Register.None
                    && state.TryGetValue(x.MemoryBase.GetFullRegister().ToString(), out var addr) && addr.StartsWith("@&", StringComparison.Ordinal))
                    written = addr.Substring(2);
                if (written != null)
                {
                    state.TryGetValue(x.Op1Register.GetFullRegister().ToString(), out var value);
                    Written(written, value, loads);
                }
            }

            // a store into a stack slot: it now holds what the source register held, or nothing known
            if (StackSlot(x, 0) is string slot)
            {
                if (x.Mnemonic == Mnemonic.Mov && x.OpCount == 2 && x.Op1Kind == OpKind.Register
                    && state.TryGetValue(x.Op1Register.GetFullRegister().ToString(), out var v)) state[slot] = v;
                else state.Remove(slot);
            }

            return;
        }

        if (x.Op0Kind != OpKind.Register || x.Mnemonic is Mnemonic.Cmp or Mnemonic.Test or Mnemonic.Push) return;   // reads only
        string dest = x.Op0Register.GetFullRegister().ToString();
        if (x.Mnemonic == Mnemonic.Mov && x.OpCount == 2)
        {
            string from = x.Op1Kind == OpKind.Register ? x.Op1Register.GetFullRegister().ToString() : StackSlot(x, 1);
            if (from != null && state.TryGetValue(from, out var v)) { state[dest] = v; return; }
            // a constant (`mov edx, 1`): a column's index handed to a table reader
            if (x.Op1Kind is OpKind.Immediate8 or OpKind.Immediate16 or OpKind.Immediate32 or OpKind.Immediate32to64 or OpKind.Immediate8to32 or OpKind.Immediate8to64)
            { state[dest] = Origin($"int {(long)x.GetImmediate(1)}", null); return; }
        }

        // a conditional copy (`cmovne rcx, r9`): the inlined cast of IL2CPP — the object when the check holds, 0 otherwise; the object is what the code goes on with
        if (x.Mnemonic.ToString().StartsWith("Cmov", StringComparison.Ordinal) && x.OpCount == 2 && x.Op1Kind == OpKind.Register
            && state.TryGetValue(x.Op1Register.GetFullRegister().ToString(), out var moved) && moved.StartsWith("@", StringComparison.Ordinal))
        { state[dest] = moved; return; }
        // a conditional copy from memory (`cmovne rsi, ["\n"]`): the register keeps one of two values — the one it held is kept
        if (x.Mnemonic.ToString().StartsWith("Cmov", StringComparison.Ordinal) && state.ContainsKey(dest)) return;
        // `lea edx, [r9+1]` with r9 a known constant: that constant plus the displacement (a column index)
        if (x.Mnemonic == Mnemonic.Lea && x.Op1Kind == OpKind.Memory && x.MemoryIndex == Register.None && x.MemoryBase != Register.None
            && state.TryGetValue(x.MemoryBase.GetFullRegister().ToString(), out var baseInt) && baseInt.StartsWith("@int ", StringComparison.Ordinal)
            && long.TryParse(baseInt.Substring(5), out long n0))
        { state[dest] = Origin($"int {n0 + (long)x.MemoryDisplacement64}", null); return; }
        // `xor edx, edx`: the constant 0
        if (x.Mnemonic == Mnemonic.Xor && x.OpCount == 2 && x.Op1Kind == OpKind.Register && x.Op1Register.GetFullRegister() == x.Op0Register.GetFullRegister())
        { state[dest] = Origin("int 0", null); return; }
        // `add rcx, 3D8h` on a class's statics block: the address of one of its static fields (written through the barrier like an instance field)
        if (x.Mnemonic == Mnemonic.Add && x.OpCount == 2 && x.Op1Kind is OpKind.Immediate32 or OpKind.Immediate32to64 or OpKind.Immediate8to64
            && state.TryGetValue(dest, out var block) && block.StartsWith("@statics of ", StringComparison.Ordinal)
            && _originType.TryGetValue(block.Substring(1), out var owner) && owner != null
            && FieldAt(owner, (long)x.GetImmediate(1), isStatic: true) is { } staticField)
        {
            string name = $"static {owner.FullName}.{staticField.Field.Name}";
            _facts.FieldTypes[name] = TypeOf(staticField.Field.FieldType)?.FullName ?? "?";
            state[dest] = Origin("&" + name, null);
            return;
        }

        state.Remove(dest);
    }

    /// <summary>A comparison of "klass of (X)" with "class T", either way round: X's type becomes T.</summary>
    private void CheckedAs(in Instruction ins, Dictionary<string, string> state)
    {
        var x = ins;   // a copy: a local function cannot use an `in` parameter
        string Value(int operand)
        {
            var kind = x.GetOpKind(operand);
            if (kind == OpKind.Register) return state.TryGetValue(x.GetOpRegister(operand).GetFullRegister().ToString(), out var v) ? v : null;
            if (kind == OpKind.Memory && x.MemoryBase != Register.None) return state.TryGetValue(x.MemoryBase.GetFullRegister().ToString(), out var m) ? m : null;
            return null;
        }

        string a = Value(0), b = Value(1);
        if (a == null || b == null) return;
        string klass = a.StartsWith("@klass of (", StringComparison.Ordinal) ? a : b.StartsWith("@klass of (", StringComparison.Ordinal) ? b : null;
        string cls = a.StartsWith("@class ", StringComparison.Ordinal) ? a : b.StartsWith("@class ", StringComparison.Ordinal) ? b : null;
        if (klass == null || cls == null || !_originType.TryGetValue(cls.Substring(1), out var t) || t == null) return;
        string obj = klass.Substring("@klass of (".Length, klass.Length - "@klass of (".Length - 1);
        _originType[obj] = t;
    }

    /// <summary>A call whose answer the method being walked gives back (<see cref="CodeFacts.ReturnCalls"/>).</summary>
    private void ReturnedCall(int call)
    {
        if (call < 0) return;
        if (!_facts.ReturnCalls.TryGetValue(_walking, out var calls)) _facts.ReturnCalls[_walking] = calls = new HashSet<int>();
        calls.Add(call);
    }

    /// <summary>An ARRAY made in the method walked (`@new System.String[] in M @IP`) — not any object made there: the fields of a `new HeroData` are at the same kind of offsets, and are fields.</summary>
    private static bool ArrayMade(string v) => v.StartsWith("@new ", StringComparison.Ordinal) && v.Contains("[] in ", StringComparison.Ordinal);

    /// <summary>The array and cell a store writes: through a cell's address (`mov [rcx], reg` after `lea rcx, [arr+28h]`), or straight into the array (`mov [arr+28h], reg`); (null, 0) otherwise.</summary>
    private static (string Array, int Cell) CellOf(in Instruction x, Dictionary<string, string> state)
    {
        if (x.MemoryIndex != Register.None || x.MemoryBase == Register.None || !state.TryGetValue(x.MemoryBase.GetFullRegister().ToString(), out var b)) return (null, 0);
        long d = (long)x.MemoryDisplacement64;
        if (d == 0 && b.StartsWith("@&cell ", StringComparison.Ordinal))
        {
            int sp = b.IndexOf(' ', 7);
            return (b.Substring(sp + 5, b.Length - sp - 6), int.Parse(b.Substring(7, sp - 7)));
        }

        if (ArrayMade(b) && d >= 0x20 && (d - 0x20) % 8 == 0) return (b.Substring(1), (int)((d - 0x20) / 8));
        return (null, 0);
    }

    /// <summary>`T.field` when the memory operand is a field of an origin of known type (`[reg+off]`, no index), else null.</summary>
    private string FieldOfOperand(in Instruction x, Dictionary<string, string> state)
    {
        if (x.MemoryBase == Register.None || x.MemoryBase == Register.RSP || x.MemoryIndex != Register.None) return null;
        if (!state.TryGetValue(x.MemoryBase.GetFullRegister().ToString(), out var b) || b.Length == 0 || b[0] != '@') return null;
        if (!_originType.TryGetValue(b.Substring(1), out var type) || type == null) return null;
        // a store straight into a class's statics block (`mov [statics+X], rbx`, no `add` before it): a static field
        if (b.StartsWith("@statics of ", StringComparison.Ordinal))
        {
            var sf = FieldAt(type, (long)x.MemoryDisplacement64, isStatic: true);
            if (sf == null) return null;
            string staticName = $"static {type.FullName}.{sf.Field.Name}";
            _facts.FieldTypes[staticName] = TypeOf(sf.Field.FieldType)?.FullName ?? "?";
            return staticName;
        }

        var f = FieldAt(type, (long)x.MemoryDisplacement64, isStatic: false);
        if (f == null) return null;
        string name = $"{type.FullName}.{f.Field.Name}";
        _facts.FieldTypes[name] = TypeOf(f.Field.FieldType)?.FullName ?? "?";
        return name;
    }

    private void Written(string field, string value, Dictionary<int, string> loads)
    {
        if (value != null && _producedBy.TryGetValue(value, out int made)) _facts.FieldCalls.Add(new FieldCall(field, made, _walking));
        string origin = value == null ? "?" : value[0] != '@' ? "literal " + JsonText.Quote(loads[int.Parse(value)]) : value.Substring(1);
        CodeFacts.Count(_facts.WrittenFrom, field, $"{origin}   — in {_walking}");
    }
}
