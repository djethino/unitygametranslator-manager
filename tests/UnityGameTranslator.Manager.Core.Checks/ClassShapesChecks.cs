using System.Reflection;
using System.Text;
using UnityGameTranslator.Common.UnityFiles;
using UnityGameTranslator.Manager.Core.GameFiles;

// Stand-ins for the engine's own types, by NAME: the shape of a class is read from its declaration, and a
// game's assemblies refer to UnityEngine's by name. They live in this assembly so the check has a real one to read.
namespace UnityEngine
{
    public class Object { }
    public class MonoBehaviour : Object { }
    [AttributeUsage(AttributeTargets.Field)] public sealed class SerializeField : Attribute { }
    [AttributeUsage(AttributeTargets.Field)] public sealed class SerializeReference : Attribute { }
    [Serializable] public struct Rect { public float x, y, width, height; }
    [Serializable] public struct Vector3 { public float x, y, z; }
    [Serializable] public sealed class Gradient { }
    [Serializable] public sealed class AnimationCurve { }
    [Serializable] public struct PropertyName { }
}

namespace Fixture
{
    public enum Small : byte { A, B }
    public enum Big : long { A }

    [Serializable] public struct Pair { public float a, b; }

    [Serializable] public class Item
    {
        public string name;
        public int level;
        public Item child;                       // its own type: not serialized
    }

    [Serializable] public class Box<T> { public T value; }

    public class Parent { public int fromParent; }

    [Serializable] public class Deep0 { public int v; public Deep1? next; }
    [Serializable] public class Deep1 { public int v; public Deep2? next; }
    [Serializable] public class Deep2 { public int v; public Deep3? next; }
    [Serializable] public class Deep3 { public int v; public Deep4? next; }
    [Serializable] public class Deep4 { public int v; public Deep5? next; }
    [Serializable] public class Deep5 { public int v; public Deep6? next; }
    [Serializable] public class Deep6 { public int v; public Deep7? next; }
    [Serializable] public class Deep7 { public int v; public Deep8? next; }
    [Serializable] public class Deep8 { public int v; public Deep9? next; }
    [Serializable] public class Deep9 { public int v; public Deep10? next; }
    [Serializable] public class Deep10 { public int v; public Deep11? next; }
    [Serializable] public class Deep11 { public int v; public Deep12? next; }
    [Serializable] public class Deep12 { public int v; }

    public abstract class Shape { }
    public interface IThing { }
    [Serializable] public class NotMarked { }

    public class Builtins : UnityEngine.MonoBehaviour
    {
        public UnityEngine.Gradient gradient = new();
        public UnityEngine.AnimationCurve curve = new();
        public UnityEngine.PropertyName name;
    }

    public class Chain : UnityEngine.MonoBehaviour { public Deep0 start = new(); }

    public class Refusals : UnityEngine.MonoBehaviour
    {
        public Shape? abstractField;             // abstract: not serialized
        public IThing? interfaceField;           // an interface: not serialized
        public class Unmarked { public int x; }
        public Unmarked? noSerializable;         // no [Serializable]: not serialized
        public int kept;
    }

    public class Probe : Parent
    {
        public int count;
        [UnityEngine.SerializeField] private string title = "";
        private string hidden = "";              // private, no attribute
        public static int shared;
        public const int Constant = 1;
        public readonly int fixedValue = 3;
        [NonSerialized] public int skipped;
        public List<Item> items = new();
        public string[] names = Array.Empty<string>();
        public int[,] grid = new int[0, 0];      // rank above one: not serialized
        public List<List<int>> nested = new();   // a list of lists: not serialized
        public Dictionary<string, int> map = new();
        public Small small;
        public Big big;                          // 64 bit enum: not serialized
        public Pair pair;
        [UnityEngine.SerializeReference] public object any = new();
        public UnityEngine.Object link = new();
        public byte[] blob = Array.Empty<byte>();
        public bool flag;
        public char ch;
        public UnityEngine.Rect rect;
        public UnityEngine.Vector3 position;
        public Box<int> box = new();
        [UnityEngine.SerializeReference] public Probe? self;   // its own type, by reference: serialized
        public Item single = new();

        public int HiddenIsUsed() => hidden.Length + title.Length;
    }

    public class Mini : UnityEngine.MonoBehaviour
    {
        public int a;
        public string s = "";
        public List<Item> items = new();
    }
}

namespace UnityGameTranslator.Manager.Core.Checks
{
    /// <summary>
    /// What Unity serializes of a class, read from the class's declaration in an assembly — on a real
    /// assembly (this one), with the engine's types stood in by name. Each rule is one the engine follows
    /// and each has a field here that breaks it: leaving one out reads every byte after it wrongly.
    /// </summary>
    internal static class ClassShapesChecks
    {
        private static string Describe(IReadOnlyList<TypeNode> nodes, int depth) =>
            string.Join(",", nodes.Where(n => n.Depth == depth).Select(n => n.Name + ":" + n.Type));

        public static void WhatUnitySerializes()
        {
            Program.Section("Class shapes: what Unity serializes of a class, from its declaration");

            string folder = Path.Combine(Path.GetTempPath(), "ugt-check-shapes-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                // The game's Managed folder: this assembly, and the runtime assemblies it points into.
                string self = typeof(ClassShapesChecks).Assembly.Location;
                File.Copy(self, Path.Combine(folder, Path.GetFileName(self)));
                string runtime = System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory();
                foreach (var name in new[] { "System.Runtime.dll", "System.Collections.dll", "System.Private.CoreLib.dll" })
                    File.Copy(Path.Combine(runtime, name), Path.Combine(folder, name));
                string assembly = Path.GetFileNameWithoutExtension(self);

                var shapes = new ClassShapes(folder, UnityVersions.Key("2021.3.27f1"));
                var probe = shapes.Of(assembly, "Fixture", "Probe", out var why);
                Program.Check(probe is not null, "a class of a game is shaped from its assembly", why ?? "ok");
                if (probe is null) return;

                string top = Describe(probe.Fields, 1);
                Program.Check(top == "fromParent:int,count:int,title:string,items:Item,names:vector,small:UInt8,pair:Pair,any:managedReference,link:PPtr<$Object>,blob:vector,flag:UInt8,ch:UInt16,rect:Rect,position:Vector3,box:Box`1,self:managedReference,single:Item,references:ManagedReferencesRegistry",
                    "public and [SerializeField] fields, bases first, in declaration order", top);

                var left = new[] { "hidden", "shared", "Constant", "fixedValue", "skipped", "grid", "nested", "map", "big" };
                Program.Check(left.All(f => !probe.Fields.Any(n => n.Name == f)),
                    "not serialized: private, static, constant, readonly, [NonSerialized], rank above one, a list of lists, a map, a 64-bit enum",
                    string.Join(",", left.Where(f => probe.Fields.Any(n => n.Name == f))));

                Program.Check(probe.UsesManagedReference && probe.Fields[^1].Type == "ManagedReferencesRegistry",
                    "a [SerializeReference] ends the object with the registry of what they name, once", probe.Fields[^1].Type);

                var item = probe.Fields.SkipWhile(n => n.Name != "items").Skip(1).TakeWhile(n => n.Depth > 1).Where(n => n.Depth == 4).ToList();
                Program.Check(string.Join(",", item.Select(n => n.Name)) == "name,level",
                    "a field of its own declaring type is not serialized (the class Item holds no 'child')", string.Join(",", item.Select(n => n.Name)));

                // Rank and element of the two collections.
                var after = probe.Fields.SkipWhile(n => n.Name != "names").Skip(1).First();
                Program.Check(after.Name == "Array" && after.IsArray, "a collection is a node with an Array under it", after.Name);

                // The version decides: a generic class is a field only from Unity 2020.
                var old = new ClassShapes(folder, UnityVersions.Key("2019.4.20f1")).Of(assembly, "Fixture", "Probe", out _);
                Program.Check(old is not null && !old.Fields.Any(n => n.Name == "box") && probe.Fields.Any(n => n.Name == "box"),
                    "a field of a generic class is serialized from 2020, not before", "the version is asked of every rule that has one");

                // The reference's width: a long from 2021.2, an int before.
                var anyOld = old!.Fields.SkipWhile(n => n.Name != "any").Skip(1).First();
                var anyNew = probe.Fields.SkipWhile(n => n.Name != "any").Skip(1).First();
                Program.Check(anyNew.Name == "rid" && anyOld.Name == "id", "a reference's id is a long from Unity 2021.2", anyOld.Name + " / " + anyNew.Name);

                // The depth limit of the engine: a chain of nested classes is cut at ten levels from 2020.1.4, seven before.
                int Links(ClassShape shape) => shape.Fields.Count(n => n.Name == "next");
                var chain21 = shapes.Of(assembly, "Fixture", "Chain", out _)!;
                var chain19 = new ClassShapes(folder, UnityVersions.Key("2019.1.0f1")).Of(assembly, "Fixture", "Chain", out _)!;
                Program.Check(Links(chain21) == 10 && Links(chain19) == 7,
                    "nested classes are cut at the engine's depth limit: ten levels from 2020.1.4, seven before", $"{Links(chain19)} / {Links(chain21)} links");

                var refusals = shapes.Of(assembly, "Fixture", "Refusals", out _)!;
                Program.Check(Describe(refusals.Fields, 1) == "kept:int",
                    "an abstract type, an interface and a class with no [Serializable] are not serialized", Describe(refusals.Fields, 1));

                // The built-in types come from a table by Unity version.
                var built = shapes.Of(assembly, "Fixture", "Builtins", out _)!;
                var oldBuilt = new ClassShapes(folder, UnityVersions.Key("5.2.0f1")).Of(assembly, "Fixture", "Builtins", out _)!;
                string Under(ClassShape sh, string field) => string.Join(",", sh.Fields.SkipWhile(n => n.Name != field).Skip(1).TakeWhile(n => n.Depth > 1).Where(n => n.Depth == 2).Select(n => n.Name));
                Program.Check(Under(built, "gradient").EndsWith("m_Mode,m_NumColorKeys,m_NumAlphaKeys") && Under(built, "gradient").Contains("ctime0") && !Under(oldBuilt, "gradient").Contains("ctime0")
                              && Under(oldBuilt, "gradient").StartsWith("key0"),
                    "a built-in type has the layout of the game's Unity version (a Gradient: eight colours before 5.6; an AnimationCurve has no rotation order before 5.3)", Under(oldBuilt, "gradient").Length + " / " + Under(built, "gradient").Length);
                Program.Check(!Under(oldBuilt, "curve").Contains("m_RotationOrder") && built.Fields.Any(n => n.Name == "name" && n.Type == "string"),
                    "an AnimationCurve and a PropertyName follow the version too", Under(built, "curve"));

                // A class that is not there says so, by name.
                var missing = shapes.Of("NotAnAssembly", "", "X", out var missingWhy);
                Program.Check(missing is null && missingWhy!.Contains("NotAnAssembly"), "an assembly the game does not hold is named, not skipped", missingWhy ?? "silent");
                var unknown = shapes.Of(assembly, "Fixture", "Nope", out var unknownWhy);
                Program.Check(unknown is null && unknownWhy!.Contains("Nope"), "a class that is not in its assembly is named", unknownWhy ?? "silent");

                // Read the bytes of a Mini with the shape: a number, a string, a list of Item.
                var mini = shapes.Of(assembly, "Fixture", "Mini", out _)!;
                var tree = new List<TypeNode> { new TypeNode(0, "Mini", "Base", -1, 0, 0x8000) };
                tree.AddRange(mini.Fields);

                var ms = new MemoryStream();
                var w = new BinaryWriter(ms);
                void Text(string t) { var b = Encoding.UTF8.GetBytes(t); w.Write(b.Length); w.Write(b); while (ms.Length % 4 != 0) w.Write((byte)0); }
                w.Write(42);
                Text("Sword");
                w.Write(2);
                Text("Axe"); w.Write(3);
                Text("Bow"); w.Write(7);
                var bytes = ms.ToArray();

                var seen = new List<string>();
                new ObjectWalker(tree).Walk(new UnityFileReader(new MemoryStream(bytes), bigEndian: false), 0, bytes.Length, new Collect(seen), "Mini");
                Program.Check(string.Join("|", seen) == "a=42|s=Sword|items.Array[0].name=Axe|items.Array[0].level=3|items.Array[1].name=Bow|items.Array[1].level=7",
                    "the shape reads the bytes of an object, field by field", string.Join("|", seen));
            }
            finally { Directory.Delete(folder, true); }
        }

        private sealed class Collect : IObjectVisitor
        {
            private readonly List<string> _into;
            public Collect(List<string> into) { _into = into; }
            public void Value(in FieldSite site, object value) => _into.Add(site.Path + "=" + value);
            public void Pointer(in FieldSite site, int fileId, long pathId) { }
            public void Skipped(in FieldSite site, long length) { }
        }
    }
}
