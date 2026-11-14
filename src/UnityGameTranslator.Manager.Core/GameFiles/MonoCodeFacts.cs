using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.GameFiles;

/// <summary>What reading a Mono game's code established, and what it could not read.</summary>
public sealed record CodeFactsReading(CodeFacts Facts, int Assemblies, IReadOnlyList<string> NotRead)
{
    public ReadVerdict Verdict => Assemblies > 0 ? (NotRead.Count == 0 ? ReadVerdict.Read : ReadVerdict.ReadInPart)
        : NotRead.Count > 0 ? ReadVerdict.NotRead : ReadVerdict.NothingToRead;
}

/// <summary>
/// Reads the IL of a Mono game's assemblies for what it establishes about its texts (<see cref="CodeFacts"/>). Each method's IL
/// is read in order with a symbolic stack: every value carries its ORIGIN. The IL is a stack machine with full names — no
/// register to follow. Instructions with no meaning here move the stack by what the runtime declares of them. At a branch
/// target the stack the IL requires there is taken from the path that falls into it; one reached only by a jump starts empty
/// and a pop of nothing is `?` — what the walk does not know, said, never guessed.
///
/// Port of the prototype's `MonoCode.Facts`. Metadata is read with System.Reflection.Metadata, a part of .NET: nothing is
/// loaded or run.
/// </summary>
public static class MonoCodeFacts
{
    public static CodeFactsReading Read(string managedFolder)
    {
        var facts = new CodeFacts();
        var notRead = new List<string>();
        int read = 0;
        var dlls = Directory.GetFiles(managedFolder, "*.dll");
        Array.Sort(dlls, (a, b) => StringComparer.OrdinalIgnoreCase.Compare(Path.GetFileName(a), Path.GetFileName(b)));
        foreach (var path in dlls)
        {
            string name = Path.GetFileName(path);
            try
            {
                using var pe = new PEReader(File.OpenRead(path));
                if (!pe.HasMetadata) continue;
                int unreadable = 0;
                string? why = null;
                Facts(pe, pe.GetMetadataReader(), facts, m => { unreadable++; why ??= m; });
                read++;
                if (unreadable > 0) notRead.Add($"{name}: {unreadable} methods whose body or signature this reader cannot decode ({why})");
            }
            catch (BadImageFormatException ex) { notRead.Add($"{name}: {ex.Message}"); }
            catch (InvalidOperationException ex) { notRead.Add($"{name}: {ex.Message}"); }
            catch (IOException ex) { notRead.Add($"{name}: {ex.Message}"); }
            catch (UnauthorizedAccessException ex) { notRead.Add($"{name}: {ex.Message}"); }
        }
        return new CodeFactsReading(facts, read, notRead);
    }

    private static void Facts(PEReader pe, MetadataReader md, CodeFacts facts, Action<string> unreadable)
    {
        var names = new MonoCodeLiterals.Names();
        string assemblyName = md.IsAssembly ? md.GetString(md.GetAssemblyDefinition().Name) : "?";
        foreach (var mh in md.MethodDefinitions)
        {
            var m = md.GetMethodDefinition(mh);
            facts.Method(assemblyName, MonoCodeLiterals.FullName(md, m.GetDeclaringType()), md.GetString(m.Name));
            if (m.RelativeVirtualAddress == 0) continue;
            byte[] il;
            try { il = pe.GetMethodBody(m.RelativeVirtualAddress).GetILBytes()!; }
            catch (BadImageFormatException ex) { unreadable(ex.Message); continue; }
            string type = MonoCodeLiterals.FullName(md, m.GetDeclaringType());
            string self = $"{type}::{md.GetString(m.Name)}";
            bool isStatic = (m.Attributes & MethodAttributes.Static) != 0;
            var parameterNames = m.GetParameters().Select(p => md.GetParameter(p)).Where(p => p.SequenceNumber > 0)
                .ToDictionary(p => p.SequenceNumber - 1, p => md.GetString(p.Name));
            MethodSignature<string> own;
            try { own = m.DecodeSignature(names, null); }
            catch (BadImageFormatException ex) { unreadable(ex.Message); continue; }

            // decode once, with each instruction's offset (branch targets are offsets)
            var ins = new List<(int At, OpCode Op, int Operand, int Next)>();
            for (int at = 0; at < il.Length;)
            {
                int start = at;
                short v = il[at] == 0xFE && at + 1 < il.Length ? (short)(0xFE00 | il[at + 1]) : il[at];
                if (!MonoCodeLiterals.OpCodes.TryGetValue(v, out var op)) break;
                at += op.Size;
                int size = MonoCodeLiterals.OperandSize(op, il, at);
                int operand = size == 4 && at + 4 <= il.Length ? BitConverter.ToInt32(il, at)
                    : size == 1 && at < il.Length ? (op.OperandType == OperandType.ShortInlineBrTarget ? (sbyte)il[at] : il[at])
                    : size == 2 && at + 2 <= il.Length ? BitConverter.ToInt16(il, at) : 0;
                at += size;
                ins.Add((start, op, operand, at));
            }
            var jumpedTo = new HashSet<int>();
            foreach (var x in ins)
                if (x.Op.OperandType is OperandType.InlineBrTarget or OperandType.ShortInlineBrTarget) jumpedTo.Add(x.Next + x.Operand);

            var stack = new List<string>();
            var locals = new Dictionary<int, string>();
            // a value a call answered → that call's index in Calls (the latest wins)
            var producedBy = new Dictionary<string, int>(StringComparer.Ordinal);
            string Pop() { if (stack.Count == 0) return "?"; string s = stack[^1]; stack.RemoveAt(stack.Count - 1); return s; }
            string Arg(int n) => !isStatic && n == 0 ? $"this {type}"
                : parameterNames.TryGetValue(isStatic ? n : n - 1, out var pn) ? $"argument \"{pn}\" of {self}" : $"argument {n} of {self}";
            bool flowEnded = false;
            foreach (var x in ins)
            {
                if (jumpedTo.Contains(x.At) && flowEnded) stack.Clear();
                flowEnded = false;
                var op = x.Op;
                string name = op.Name!;
                if (op == OpCodes.Ldstr)
                {
                    stack.Add("literal " + JsonText.Quote(md.GetUserString(MetadataTokens.UserStringHandle(x.Operand & 0x00FFFFFF))));
                    continue;
                }
                // a constant: a table column's index
                if (name.StartsWith("ldc.i4", StringComparison.Ordinal))
                {
                    long n = name == "ldc.i4.m1" ? -1 : name.Length == 8 && char.IsDigit(name[7]) ? name[7] - '0' : name == "ldc.i4.s" ? (sbyte)x.Operand : x.Operand;
                    stack.Add($"int {n}");
                    continue;
                }
                // an array made here: one object of its own (`new array in M @IL_0012`), filled by `stelem` below
                if (op == OpCodes.Newarr)
                {
                    Pop();
                    stack.Add($"new array in {self} @IL_{x.At:X4}");
                    continue;
                }
                // a literal stored into an array made here: an item of a list, as `List.Add` is
                if (op == OpCodes.Stelem_Ref || op == OpCodes.Stelem)
                {
                    string value = Pop(); Pop(); string array = Pop();
                    if (array.StartsWith("new ", StringComparison.Ordinal))
                        facts.Calls.Add(new CodeCall("[]::Store", self, new List<string> { array, value }, new List<int> { -1, -1 }));
                    continue;
                }
                // an element read from an array: of what the array holds (`element of (static T.f)`)
                if (op == OpCodes.Ldelem_Ref || op == OpCodes.Ldelem)
                {
                    Pop(); string array = Pop();
                    stack.Add(array.StartsWith("element of (", StringComparison.Ordinal) ? array : $"element of ({array})");
                    continue;
                }
                if (name.StartsWith("ldarg", StringComparison.Ordinal) && !name.StartsWith("ldarga", StringComparison.Ordinal))
                {
                    int n = name == "ldarg.0" ? 0 : name == "ldarg.1" ? 1 : name == "ldarg.2" ? 2 : name == "ldarg.3" ? 3 : x.Operand;
                    stack.Add(Arg(n));
                    continue;
                }
                if (name.StartsWith("ldloc", StringComparison.Ordinal) && !name.StartsWith("ldloca", StringComparison.Ordinal))
                {
                    int n = name.Length == 7 && char.IsDigit(name[6]) ? name[6] - '0' : x.Operand;
                    stack.Add(locals.TryGetValue(n, out var lv) ? lv : "?");
                    continue;
                }
                if (name.StartsWith("stloc", StringComparison.Ordinal))
                {
                    int n = name.Length == 7 && char.IsDigit(name[6]) ? name[6] - '0' : x.Operand;
                    locals[n] = Pop();
                    continue;
                }
                if (op == OpCodes.Dup) { string d = Pop(); stack.Add(d); stack.Add(d); continue; }
                if (op == OpCodes.Ldfld || op == OpCodes.Ldsfld)
                {
                    var (owner, field, _) = FieldOf(md, names, x.Operand);
                    string? on = op == OpCodes.Ldfld ? Pop() : null;
                    stack.Add(on == null ? $"static {owner}.{field}" : $"{owner}.{field} of ({on})");
                    continue;
                }
                if (op == OpCodes.Stfld || op == OpCodes.Stsfld)
                {
                    var (owner, field, fieldType) = FieldOf(md, names, x.Operand);
                    string value = Pop();
                    if (op == OpCodes.Stfld) Pop();
                    // a static field is named as the IL2CPP walk names it (`static T.f`): one table for both readers
                    string written = op == OpCodes.Stsfld ? $"static {owner}.{field}" : $"{owner}.{field}";
                    facts.FieldTypes[written] = fieldType;
                    CodeFacts.Count(facts.WrittenFrom, written, $"{value}   — in {self}");
                    if (producedBy.TryGetValue(value, out int madeBy)) facts.FieldCalls.Add(new FieldCall(written, madeBy, self));
                    continue;
                }
                if (op == OpCodes.Call || op == OpCodes.Callvirt || op == OpCodes.Newobj)
                {
                    if (CalleeOf(md, names, x.Operand) is not { } c) { stack.Clear(); continue; }
                    var args = new string[c.Parameters.Count];
                    for (int i = args.Length - 1; i >= 0; i--) args[i] = Pop();
                    string? on = op != OpCodes.Newobj && c.HasThis ? Pop() : null;
                    for (int i = 0; i < args.Length; i++)
                        if (c.Parameters[i] == "string")
                            CodeFacts.Count(facts.PassedFrom, $"argument \"{c.ParameterNames[i]}\" of {c.Name}", $"{args[i]}   — in {self}");
                    // String.Replace / StringBuilder.Replace(old, new): a literal replaced by a computed text is a token
                    if (c.Name is "System.String::Replace" or "System.Text.StringBuilder::Replace" && args.Length >= 2
                        && c.Parameters[0] == "string" && c.Parameters[1] == "string" && args[0].StartsWith("literal ", StringComparison.Ordinal))
                    {
                        string old = JsonText.Unquote(args[0].Substring(8));
                        bool literal = args[1].StartsWith("literal ", StringComparison.Ordinal);
                        facts.Replace(old, literal, literal ? null : args[1]);
                    }
                    // the whole call, every argument together, the object first (a constructor's is the object it makes)
                    string? made = op == OpCodes.Newobj ? $"new {c.Name.Substring(0, c.Name.IndexOf("::", StringComparison.Ordinal))} in {self} @IL_{x.At:X4}" : null;
                    var all = new List<string>();
                    if (made != null) all.Add(made); else if (on != null) all.Add(on);
                    all.AddRange(args);
                    facts.Calls.Add(new CodeCall(c.Name, self, all, all.Select(a => producedBy.TryGetValue(a, out int by) ? by : -1).ToList()));
                    int index = facts.Calls.Count - 1;
                    if (made != null) stack.Add(made);
                    // an element of a list (`get_Item`): of what the list holds, as an array's element is
                    else if (c.Name.EndsWith("::get_Item", StringComparison.Ordinal) && on != null)
                        stack.Add(on.StartsWith("element of (", StringComparison.Ordinal) ? on : $"element of ({on})");
                    else if (c.Returns != "System.Void" && c.Returns != "Void")
                    {
                        string answer = $"return of {c.Name}{(c.Parameters.Count == 0 ? "()" : "(…)")}{(on != null ? $" of ({on})" : "")}";
                        stack.Add(answer);
                        producedBy[answer] = index;
                    }
                    continue;
                }
                if (op == OpCodes.Ret)
                {
                    if (own.ReturnType != "Void" && stack.Count > 0) CodeFacts.Count(facts.Returns, self, Pop());
                    stack.Clear(); flowEnded = true;
                    continue;
                }
                // anything else: the stack moves as the runtime declares, values with no origin worth naming
                for (int i = Pops(op.StackBehaviourPop); i > 0; i--) Pop();
                for (int i = Pushes(op.StackBehaviourPush); i > 0; i--) stack.Add("?");
                if (op.FlowControl is FlowControl.Branch or FlowControl.Throw) { stack.Clear(); flowEnded = true; }
            }
        }
    }

    private static int Pops(StackBehaviour b) => b switch
    {
        StackBehaviour.Pop0 => 0,
        StackBehaviour.Pop1 or StackBehaviour.Popi or StackBehaviour.Popref => 1,
        StackBehaviour.Pop1_pop1 or StackBehaviour.Popi_pop1 or StackBehaviour.Popi_popi or StackBehaviour.Popi_popi8
            or StackBehaviour.Popi_popr4 or StackBehaviour.Popi_popr8 or StackBehaviour.Popref_pop1 or StackBehaviour.Popref_popi => 2,
        StackBehaviour.Popi_popi_popi or StackBehaviour.Popref_popi_popi or StackBehaviour.Popref_popi_popi8 or StackBehaviour.Popref_popi_popr4
            or StackBehaviour.Popref_popi_popr8 or StackBehaviour.Popref_popi_popref or StackBehaviour.Popref_popi_pop1 => 3,
        _ => 0,
    };

    private static int Pushes(StackBehaviour b) => b switch
    {
        StackBehaviour.Push1 or StackBehaviour.Pushi or StackBehaviour.Pushi8 or StackBehaviour.Pushr4 or StackBehaviour.Pushr8 or StackBehaviour.Pushref => 1,
        StackBehaviour.Push1_push1 => 2,
        _ => 0,
    };

    /// <summary>A field a token names: its declaring type, its name, its type (`System.String` for a text).</summary>
    private static (string Owner, string Name, string Type) FieldOf(MetadataReader r, MonoCodeLiterals.Names names, int token)
    {
        var h = MetadataTokens.EntityHandle(token);
        string Clr(string t) => t == "string" ? "System.String" : t;
        if (h.Kind == HandleKind.FieldDefinition)
        {
            var f = r.GetFieldDefinition((FieldDefinitionHandle)h);
            return (MonoCodeLiterals.FullName(r, f.GetDeclaringType()), r.GetString(f.Name), Clr(f.DecodeSignature(names, null)));
        }
        if (h.Kind == HandleKind.MemberReference)
        {
            var mr = r.GetMemberReference((MemberReferenceHandle)h);
            string t = mr.GetKind() == MemberReferenceKind.Field ? mr.DecodeFieldSignature(names, null) : "?";
            return (MonoCodeLiterals.TypeOf(r, mr.Parent), r.GetString(mr.Name), Clr(t));
        }
        return ("?", "?", "?");
    }

    /// <summary>A method a call names: `T::M`, whether it takes an object, its parameters' types and names, what it returns.</summary>
    private sealed record Callee(string Name, bool HasThis, List<string> Parameters, List<string> ParameterNames, string Returns)
    {
        /// <summary>A signature this reader cannot decode: the call is not followed.</summary>
        public static readonly Callee? NotFollowed = null;
    }

    private static Callee? CalleeOf(MetadataReader r, MonoCodeLiterals.Names names, int token)
    {
        var h = MetadataTokens.EntityHandle(token);
        try
        {
            switch (h.Kind)
            {
                case HandleKind.MethodDefinition:
                {
                    var m = r.GetMethodDefinition((MethodDefinitionHandle)h);
                    var sig = m.DecodeSignature(names, null);
                    var byIndex = m.GetParameters().Select(p => r.GetParameter(p)).Where(p => p.SequenceNumber > 0)
                        .ToDictionary(p => p.SequenceNumber - 1, p => r.GetString(p.Name));
                    var pn = Enumerable.Range(0, sig.ParameterTypes.Length).Select(i => byIndex.TryGetValue(i, out var n) ? n : $"arg{i}").ToList();
                    return new Callee($"{MonoCodeLiterals.FullName(r, m.GetDeclaringType())}::{r.GetString(m.Name)}", sig.Header.IsInstance, sig.ParameterTypes.ToList(), pn,
                        sig.ReturnType == "string" ? "System.String" : sig.ReturnType);
                }
                case HandleKind.MemberReference:
                {
                    var mr = r.GetMemberReference((MemberReferenceHandle)h);
                    if (mr.GetKind() != MemberReferenceKind.Method) return Callee.NotFollowed;
                    var sig = mr.DecodeMethodSignature(names, null);
                    // a reference names no parameter: the position stands for it (`arg0`)
                    var pn = Enumerable.Range(0, sig.ParameterTypes.Length).Select(i => $"arg{i}").ToList();
                    return new Callee($"{MonoCodeLiterals.TypeOf(r, mr.Parent)}::{r.GetString(mr.Name)}", sig.Header.IsInstance, sig.ParameterTypes.ToList(), pn,
                        sig.ReturnType == "string" ? "System.String" : sig.ReturnType);
                }
                case HandleKind.MethodSpecification:
                    return CalleeOf(r, names, MetadataTokens.GetToken(r.GetMethodSpecification((MethodSpecificationHandle)h).Method));
                default: return Callee.NotFollowed;
            }
        }
        catch (BadImageFormatException) { return Callee.NotFollowed; }
    }
}
