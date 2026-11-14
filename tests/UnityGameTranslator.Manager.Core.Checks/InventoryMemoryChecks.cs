using UnityGameTranslator.Manager.Core.GameFiles;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>
/// What an inventory holds grows with the DISTINCT strings of a game, not with how many times it says them: one game's 72 million
/// primitives were a few million distinct strings, and held as they came they were 33 GB. Invented assets, each string handed
/// over as a fresh copy as a walk of the files gives them.
/// </summary>
internal static class InventoryMemoryChecks
{
    private sealed record Held(List<AssetFieldValues> Assets, List<InventoryValue> Texts);

    private static Held Build(int assets, int primitives, int texts, int distinctPaths, int distinctValues)
    {
        var pool = new StringPool();
        var held = new Held(new List<AssetFieldValues>(), new List<InventoryValue>());
        string Fresh(string s) => new(s.AsSpan());   // as the walk gives it: a copy of its own every time
        for (int a = 0; a < assets; a++)
        {
            var prims = new List<KeyValuePair<string, string>>();
            for (int i = 0; i < primitives; i++)
                prims.Add(new KeyValuePair<string, string>(Fresh("items.Array.data[" + (i % distinctPaths) + "].some.long.path.of.a.field"), Fresh("value number " + ((a + i) % distinctValues))));
            held.Assets.Add(AssetFieldValues.Of(prims, pool));
            for (int t = 0; t < texts; t++)
                held.Texts.Add(new InventoryValue(Fresh("level" + (a % 4) + "/object" + a + "/" + a + ":lines[" + (t % distinctPaths) + "].text"), Fresh("a text of the game, number " + ((a + t) % distinctValues)), a, pool));
        }
        return held;
    }

    private static long Retained(Func<Held> make, out Held kept)
    {
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        long before = GC.GetTotalMemory(true);
        kept = make();
        return GC.GetTotalMemory(true) - before;
    }

    public static void Grows()
    {
        Program.Section("Inventory memory: it grows with the distinct strings, not with the times a game says them");

        const int primitives = 200, texts = 50, distinct = 40;
        long small = Retained(() => Build(500, primitives, texts, distinct, distinct), out var a);
        long large = Retained(() => Build(2000, primitives, texts, distinct, distinct), out var b);
        GC.KeepAlive(a); GC.KeepAlive(b);
        long morePrimitives = 1500L * primitives, moreTexts = 1500L * texts;
        double perExtra = (large - small) / (double)(morePrimitives + moreTexts);
        // an extra primitive is one reference to a held value, an extra text one value of the inventory (two references, an index, and
        // the halves' own references): a few tens of bytes. The same strings kept as they come cost a hundred bytes and more each.
        var pool = new StringPool();
        KeyValuePair<string, string> P(string k, string v) => new(new string(k.AsSpan()), new string(v.AsSpan()));
        var one = AssetFieldValues.Of(new[] { P("a", "1"), P("b", "2") }, pool);
        var same = AssetFieldValues.Of(new[] { P("a", "7"), P("b", "8") }, pool);
        var other = AssetFieldValues.Of(new[] { P("b", "1"), P("a", "2") }, pool);
        Program.Check(one.SharesPathsWith(same) && !one.SharesPathsWith(other) && same[1].Value == "8" && other[0].Key == "b",
            "assets that have the same fields in the same order hold one array of paths, each its own values; another order is another array", "");
        Program.Check(perExtra < 40, "each primitive and text added costs a few references, not a string of its own",
            $"{perExtra:F1} bytes each over {morePrimitives + moreTexts:N0} added (retained {small / 1024:N0} KB then {large / 1024:N0} KB)");
    }
}
