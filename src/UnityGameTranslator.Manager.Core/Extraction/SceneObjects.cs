using UnityGameTranslator.Manager.Core.GameFiles;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// The objects of a game's scenes and prefabs: which components sit on the same object. A label is an object carrying a
/// component that shows a text and, often, a component that fetches its translation by a key — a localisation component:
/// then the shown text is a DEFAULT, replaced at launch (the player sees the table's text, the default only flashes). Only
/// components that hold a text are known: they are what the inventory keeps.
///
/// Port of the prototype's `Objects` (Units.cs); the comparison with it on the test games is the proof.
///
/// ⚠ Where the prototype's defect is kept, to be equal to it: an object is named by the data file that holds it (the
/// bundle, for an object inside a bundle), so two objects of two files of ONE bundle that share a number are taken for
/// one. Said here so the day it matters is not a surprise; the fix is to name an object by its file inside the bundle too.
/// </summary>
public sealed class SceneObjects
{
    private readonly Dictionary<int, int> _objectOf = new();                 // asset → object
    private readonly Dictionary<int, List<int>> _assetsOf = new();           // object → assets
    private readonly Dictionary<int, string> _classOf = new();               // asset → component class
    private readonly Dictionary<int, List<(string Field, string Value)>> _textsOf = new();   // asset → its texts

    // ⚠ The « panel » of a text (the texts its scene groups it with, climbing the scenes' tree) was computed here and kept for
    // every key, and nothing used it: the person decided on 2026-11-09 that it does not enter the translation (its bench lost as
    // much as it gained). Kept whole, a panel ran to thousands of texts on a large game. The scenes' tree is still READ by the
    // inventory (GameInventory.Tree), for the day it is used again — then with a bounded neighbourhood, never the whole group.

    public SceneObjects(GameInventory inventory) : this(inventory.Sources, inventory.Assets) { }

    /// <param name="sources">The sources of the inventory; the fields of components are what is used.</param>
    /// <param name="assets">The primitives of each asset that holds a text (<see cref="GameInventory.Assets"/>).</param>
    public SceneObjects(IEnumerable<InventorySource> sources, IReadOnlyList<IReadOnlyList<KeyValuePair<string, string>>> assets)
    {
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var s in sources.Where(s => !s.IsBlob && s.Id.StartsWith("field:", StringComparison.Ordinal)))
        {
            int c = s.Id.IndexOf(':', 6);
            string cls = c < 0 ? s.Id.Substring(6) : s.Id.Substring(6, c - 6);
            foreach (var v in s.Values.Where(v => v.Asset >= 0))
            {
                _classOf[v.Asset] = cls;
                if (!_textsOf.TryGetValue(v.Asset, out var l)) _textsOf[v.Asset] = l = new();
                l.Add((v.Path.Substring(v.Path.IndexOf(':') + 1), v.Value));
                if (_objectOf.ContainsKey(v.Asset)) continue;

                string? pid = null, fileId = null;
                foreach (var p in assets[v.Asset])
                {
                    if (p.Key == "m_GameObject.m_PathID") pid = p.Value;
                    else if (p.Key == "m_GameObject.m_FileID") fileId = p.Value;
                }
                if (pid is null || pid == "0") continue;

                // the object is named by the file of the component and its reference to the object
                string head = v.Path.Substring(0, v.Path.IndexOf(':'));
                string file = head.Substring(0, Math.Max(0, head.LastIndexOf('/', Math.Max(0, head.LastIndexOf('/') - 1))));
                string key = file + "|" + fileId + "|" + pid;
                if (!ids.TryGetValue(key, out int o)) ids[key] = o = ids.Count;
                _objectOf[v.Asset] = o;
                if (!_assetsOf.TryGetValue(o, out var members)) _assetsOf[o] = members = new();
                members.Add(v.Asset);
            }
        }
    }

    /// <summary>The component class of a text's asset; null when unknown.</summary>
    public string? ClassOf(int asset) => asset >= 0 && _classOf.TryGetValue(asset, out var c) ? c : null;

    /// <summary>One asset's texts (field, value).</summary>
    public IReadOnlyList<(string Field, string Value)> TextsOf(int asset) =>
        _textsOf.TryGetValue(asset, out var l) ? l : Array.Empty<(string, string)>();

    /// <summary>
    /// What else sits on the objects of a unit's texts: per component class, on how many of its texts' objects, with one
    /// of its texts. Empty when the unit's texts are on no object, or alone on theirs.
    /// </summary>
    public List<(string Class, int Texts, string? Example)> Neighbours(GameUnit u)
    {
        var count = new Dictionary<string, (int N, string? Ex)>(StringComparer.Ordinal);
        for (int i = 0; i < u.Texts.Count; i++)
        {
            int a = u.Asset[i];
            if (a < 0 || !_objectOf.TryGetValue(a, out int o)) continue;
            foreach (var cls in _assetsOf[o].Where(b => b != a && _classOf[b] != _classOf[a]).Select(b => (b, _classOf[b])).GroupBy(p => p.Item2))
            {
                count.TryGetValue(cls.Key, out var c);
                string? ex = c.Ex ?? _textsOf[cls.First().b].Select(t => $"{t.Field}: {t.Value}").FirstOrDefault();
                count[cls.Key] = (c.N + 1, ex);
            }
        }
        return count.OrderByDescending(p => p.Value.N).Select(p => (p.Key, p.Value.N, p.Value.Ex)).ToList();
    }

    /// <summary>The other text fields of the same component as one text (the record it belongs to); empty when none.</summary>
    public IEnumerable<(string Field, string Value)> FieldsOf(int asset, string except) =>
        asset >= 0 && _textsOf.TryGetValue(asset, out var l) ? l.Where(t => t.Field != except) : Enumerable.Empty<(string, string)>();

    /// <summary>Whether the object of a text also carries a component of the given class.</summary>
    public bool Carries(int asset, string cls) =>
        asset >= 0 && _objectOf.TryGetValue(asset, out int o) && _assetsOf[o].Any(b => b != asset && _classOf[b] == cls);

    /// <summary>Whether the object of a text carries any other component that holds a text.</summary>
    public bool HasNeighbour(int asset) =>
        asset >= 0 && _objectOf.TryGetValue(asset, out int o) && _assetsOf[o].Any(b => b != asset && _classOf[b] != _classOf[asset]);

    /// <summary>The neighbours as one line of facts, within a room of characters; null when there are none.</summary>
    public string? Line(GameUnit u, int room)
    {
        var n = Neighbours(u);
        if (n.Count == 0) return null;
        var sb = new System.Text.StringBuilder($"on the same objects as its {u.Texts.Count} texts:");
        foreach (var (cls, texts, ex) in n)
        {
            string add = $" {cls} on {texts} ({GameUnits.Clip((ex ?? "").Replace("\n", "⏎"), 40)});";
            if (sb.Length + add.Length > room) { sb.Append(" …"); break; }
            sb.Append(add);
        }
        return sb.ToString();
    }
}
