using System.Text;
using UnityGameTranslator.Manager.Core.GameFiles;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>The witness of a reader of a game's code: the prototype's inventory streamed for its `code:` sources, and the identity of a reading with it (value by value).</summary>
internal static class PrototypeInventoryChecks
{
    public static void Choosing()
    {
        Program.Section("Code readers: one for a Mono game, none yet for an IL2CPP game, and the inventory says so");

        string root = Path.Combine(Path.GetTempPath(), "ugt-check-readers-" + Guid.NewGuid().ToString("N"));
        try
        {
            string mono = Path.Combine(root, "mono"), monoData = Path.Combine(mono, "G_Data");
            Directory.CreateDirectory(Path.Combine(monoData, "Managed"));
            string il2cpp = Path.Combine(root, "il2cpp"), il2cppData = Path.Combine(il2cpp, "G_Data");
            Directory.CreateDirectory(Path.Combine(il2cppData, "il2cpp_data"));
            File.WriteAllBytes(Path.Combine(il2cpp, "GameAssembly.dll"), new byte[] { 1 });
            string both = Path.Combine(root, "both"), bothData = Path.Combine(both, "G_Data");
            Directory.CreateDirectory(Path.Combine(bothData, "Managed"));
            File.WriteAllBytes(Path.Combine(both, "GameAssembly.dll"), new byte[] { 1 });

            Program.Check(CodeReaders.For(mono, monoData) is MonoCodeReader, "a game with a Managed folder is read by the IL reader", "");
            Program.Check(CodeReaders.For(il2cpp, il2cppData) is null && CodeReaders.For(both, bothData) is null, "a game with a GameAssembly (or no Managed folder) has no reader yet: it is said, not read in part", "");

            var read = GameInventory.Read(il2cpp, il2cppData, 1L << 30);
            Program.Check(read.Sources.Count == 0 && read.NotRead.Count == 1 && read.NotRead[0].Contains("IL2CPP", StringComparison.Ordinal),
                "the inventory of such a game holds nothing and says why", string.Join("; ", read.NotRead));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    public static void Witness()
    {
        Program.Section("Prototype inventory: the code sources are streamed, and a reading is compared value by value");

        string file = Path.Combine(Path.GetTempPath(), "ugt-check-protoinv-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            // more than the read buffer (1 MB) so a value falls across two reads; field and textasset sources are not code and must not be kept
            var json = new StringBuilder("{\"Sources\":[");
            json.Append("{\"Id\":\"field:Cls:name\",\"Kind\":\"values\",\"Text\":null,\"Values\":[{\"Path\":\"a/b\",\"Value\":\"not code\",\"Asset\":3}],\"Owner\":null,\"Size\":1},");
            int expected = 0;
            for (int i = 0; i < 6000; i++)
            {
                json.Append($"{{\"Id\":\"code:Assembly-CSharp.dll|call T{i % 7}::M{i % 13}\",\"Kind\":\"values\",\"Text\":null,\"Values\":[{{\"Path\":\"{i}\",\"Value\":\"text number {i} " + new string('x', 200) + $"\",\"Asset\":-1}},{{\"Path\":\"{i + 1}\",\"Value\":\"é “quoted” \\\"escaped\\\" {i}\",\"Asset\":-1}}],\"Owner\":null,\"Size\":2}},");
                expected += 2;
            }

            json.Append("{\"Id\":\"textasset:x\",\"Kind\":\"blob\",\"Text\":\"hello\",\"Values\":[],\"Owner\":null,\"Size\":5}],\"Assets\":[{\"Id\":\"code:never\",\"Values\":[{\"Path\":\"1\",\"Value\":\"v\"}]}],\"Runtime\":\"il2cpp\"}");
            File.WriteAllText(file, json.ToString(), new UTF8Encoding(false));
            Program.Check(new FileInfo(file).Length > 2 * (1 << 20), "the file is larger than two reads of the buffer", new FileInfo(file).Length.ToString());

            var values = PrototypeInventory.CodeValues(file);
            Program.Check(values.Count == expected && values[0] == new PrototypeCodeValue("Assembly-CSharp.dll", "call T0::M0", "0", "text number 0 " + new string('x', 200))
                          && values[1].Text == "é “quoted” \"escaped\" 0" && values[^1].Offset == "6000" && values.All(v => v.Dll == "Assembly-CSharp.dll"),
                "only the values of `code:` sources are kept, whole, across the chunks, with the DLL and the consumer cut from the id; what follows the sources is not read", values.Count + " of " + expected);

            var mine = values.Select(v => new CodeLiteral(v.Dll, v.Consumer, int.Parse(v.Offset), v.Text)).ToList();
            var same = PrototypeInventory.Compare(mine, values);
            Program.Check(same.Identical && same.Shared == expected, "a reading that holds the same values is identical", $"{same.Shared} shared");

            var changed = mine.Skip(1).Append(new CodeLiteral("Assembly-CSharp.dll", "call Z::Z", 9, "extra")).Append(mine[5]).ToList();
            var different = PrototypeInventory.Compare(changed, values);
            Program.Check(!different.Identical && different.OnlyPrototype.Count == 1 && different.OnlyPrototype[0].EndsWith("|0|text number 0 " + new string('x', 200), StringComparison.Ordinal)
                          && different.OnlyMine.Count == 2 && different.OnlyMine.Any(k => k.EndsWith("|extra", StringComparison.Ordinal)) && different.Shared == expected - 1,
                "a value missing, a value more, and one that is twice where the prototype has it once: each is named", $"mine {different.OnlyMine.Count}, prototype {different.OnlyPrototype.Count}");
        }
        finally { if (File.Exists(file)) File.Delete(file); }

        // when this machine holds the prototype's own inventory of a game (a bench, never a check others can run): its code sources are counted, so a later reader has a witness to be held to
        string? real = Environment.GetEnvironmentVariable("UGT_PROTOTYPE_INVENTORY");
        if (real is { Length: > 0 } && File.Exists(real))
        {
            var codes = PrototypeInventory.CodeValues(real);
            Console.WriteLine($"  ..    the prototype's inventory {real}: {codes.Count} code values, {codes.Select(c => c.Dll + "|" + c.Consumer).Distinct().Count()} code sources");
        }
    }
}
