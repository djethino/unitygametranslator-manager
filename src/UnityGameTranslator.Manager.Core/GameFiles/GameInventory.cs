using System.Text.RegularExpressions;

namespace UnityGameTranslator.Manager.Core.GameFiles;

/// <summary>One text of a source, with where it was and which asset holds it.</summary>
/// <param name="Path">Where in the source: <c>file/object/id:field.path</c> for a field, the heap offset for a literal of the code.</param>
/// <param name="Asset">The asset (an index of <see cref="GameInventory.Assets"/>) that holds it; -1 when none.</param>
public readonly record struct InventoryValue(string Path, string Value, int Asset);

/// <summary>
/// A place the game keeps texts: a set of values that share a name (a component's field, a code consumer), or one
/// text taken whole (a TextAsset, a file beside the game).
/// </summary>
public sealed class InventorySource
{
    public InventorySource(string id, bool isBlob, string? text)
    {
        Id = id;
        IsBlob = isBlob;
        Text = text;
    }

    /// <summary>`field:Class:path[*]`, `code:Assembly.dll|consumer`, `textasset:file/Name`, `file:path`, `zip:path/entry` — a `#2` after a repeated name.</summary>
    public string Id { get; }

    /// <summary>One text taken whole (a blob); false for a set of values.</summary>
    public bool IsBlob { get; }

    public string? Text { get; }

    public List<InventoryValue> Values { get; } = new();

    /// <summary>For a field: `Type.field`, the class that declares the first text's field and its name.</summary>
    public string? Owner { get; set; }
}

/// <summary>
/// What a Mono game's files hold as text, in one place: the sources in the order the game's files are met, the
/// primitives of every asset that holds a text, and the tree of the scenes. Everything the next steps ask about a
/// game, read once, with everything not read named.
///
/// ⚠ Kept whole in memory. The comparison with the prototype needs the whole list; what the product keeps, and
/// how it streams the largest games, is decided with what the screen takes up after a closing (not decided).
/// </summary>
public sealed class GameInventory
{
    internal GameInventory(IReadOnlyList<InventorySource> sources, IReadOnlyList<IReadOnlyList<KeyValuePair<string, string>>> assets,
                           SceneTreeReading tree, IReadOnlyList<string> notRead, string? unityVersion)
    {
        Sources = sources;
        Assets = assets;
        Tree = tree;
        NotRead = notRead;
        UnityVersion = unityVersion;
    }

    /// <summary>Sources in the order the prototype's inventory has them: the code, then each serialized file in turn (its TextAssets, then its MonoBehaviours), the files beside the game, the TextAssets that had to be opened.</summary>
    public IReadOnlyList<InventorySource> Sources { get; }

    /// <summary>The primitives (path to text) of each asset that holds a text; <see cref="InventoryValue.Asset"/> indexes it.</summary>
    public IReadOnlyList<IReadOnlyList<KeyValuePair<string, string>>> Assets { get; }

    /// <summary>The scenes' tree: for each serialized file, each object's parent object.</summary>
    public SceneTreeReading Tree { get; }

    /// <summary>Everything one of the readings refused or could not read, each said with the reading it comes from.</summary>
    public IReadOnlyList<string> NotRead { get; }

    public string? UnityVersion { get; }

    public ReadVerdict Verdict => Sources.Count > 0 ? (NotRead.Count == 0 ? ReadVerdict.Read : ReadVerdict.ReadInPart)
        : NotRead.Count > 0 ? ReadVerdict.NotRead : ReadVerdict.NothingToRead;

    private static readonly Regex Index = new(@"\[\d+\]", RegexOptions.Compiled);

    /// <summary>A path with each index replaced by `[*]`: the field as the class declares it.</summary>
    public static string Generalize(string path) => Index.Replace(path, "[*]");

    /// <summary>
    /// Reads a Mono game. A game of the IL2CPP runtime is not read yet: it is said, never read in part
    /// (its code and its scripts need a reader this Manager does not have).
    /// </summary>
    /// <summary>The memory the process may still use: what the machine lets it hold, less what it already holds.</summary>
    public static long MemoryLeft() => GC.GetGCMemoryInfo().TotalAvailableMemoryBytes - GC.GetTotalMemory(false);

    /// <param name="memoryBytes">The memory left to hold the files beside the game in (<see cref="MemoryLeft"/>).</param>
    public static GameInventory Read(string game, string dataFolder, long memoryBytes, string? engineVersion = null, Action<int, int>? progress = null)
    {
        var notRead = new List<string>();
        string managed = Path.Combine(dataFolder, "Managed");
        if (!Directory.Exists(managed) || File.Exists(Path.Combine(game, "GameAssembly.dll")))
        {
            notRead.Add("this game runs on IL2CPP: its code and the fields of its scripts are not read yet");
            return new GameInventory(Array.Empty<InventorySource>(), Array.Empty<IReadOnlyList<KeyValuePair<string, string>>>(),
                SceneTree.Read(dataFolder, engineVersion), notRead, engineVersion);
        }

        var code = MonoCodeLiterals.Read(managed);
        foreach (var n in code.NotRead) notRead.Add("code: " + n);

        var assets = GameTextAssets.Read(dataFolder, engineVersion);
        foreach (var r in assets.NotRead) notRead.Add("TextAsset: " + r);

        var strings = new List<StringField>();
        var primitives = new List<AssetPrimitives>();
        var fields = MonoBehaviourFields.Read(dataFolder, strings.Add, engineVersion, progress, primitives.Add);
        foreach (var r in fields.Refused) notRead.Add("MonoBehaviour: " + r);
        foreach (var r in fields.Walk.NotRead) notRead.Add("MonoBehaviour: " + r);
        foreach (var r in fields.Scripts.Walk.NotRead) notRead.Add("MonoScript: " + r);

        var loose = GameLooseFiles.Read(Path.Combine(dataFolder, "StreamingAssets"), memoryBytes);
        foreach (var r in loose.NotRead) notRead.Add("file: " + r);

        var tree = SceneTree.Read(dataFolder, engineVersion);

        var unread = assets.Objects.Where(o => o.Kind is TextAssetKind.Base64 or TextAssetKind.Binary)
            .Select(o => new UnreadAsset(o.SourceId, o.Bytes, o.Kind == TextAssetKind.Base64)).ToList();
        var deciphered = TextDeciphering.Run(unread, code.Every, code.CallsDecryptor);

        var composer = new Composer();
        foreach (var l in code.Literals) composer.Value($"code:{l.Dll}|{l.Consumer}", l.Offset.ToString(System.Globalization.CultureInfo.InvariantCulture), l.Text, -1, null);

        // Each serialized file in turn: its TextAssets, then its MonoBehaviours — the order the prototype met them in.
        // The two readings walked the same files, so an instance number is the same in both.
        var assetIndex = new Dictionary<(int Instance, long PathId), int>();
        for (int i = 0; i < primitives.Count; i++) assetIndex[(primitives[i].Instance, primitives[i].PathId)] = i;

        int ti = 0, si = 0;
        while (ti < assets.Objects.Count || si < strings.Count)
        {
            int instance = Math.Min(ti < assets.Objects.Count ? assets.Objects[ti].Instance : int.MaxValue,
                                    si < strings.Count ? strings[si].Instance : int.MaxValue);
            for (; ti < assets.Objects.Count && assets.Objects[ti].Instance == instance; ti++)
                if (assets.Objects[ti].Kind == TextAssetKind.Text) composer.Blob(assets.Objects[ti].SourceId, assets.Objects[ti].Text!);

            for (; si < strings.Count && strings[si].Instance == instance; si++)
            {
                var f = strings[si];
                if (!f.Value.Any(char.IsLetter)) continue;   // a text has a letter; an empty path or a number is a primitive, not a text
                int asset = assetIndex.TryGetValue((instance, f.PathId), out var a) ? a : -1;
                composer.Value("field:" + f.Class + ":" + Generalize(f.Path), $"{f.File}/{f.ObjectName}/{f.PathId}:{f.Path}", f.Value, asset, f.Owner + "." + f.Field);
            }
        }

        foreach (var t in loose.Texts) composer.Blob(t.Id, t.Text);
        foreach (var t in deciphered.Texts) composer.Blob(t.Id, t.Text);

        return new GameInventory(composer.Sources, primitives.Select(p => p.Values).ToList(), tree, notRead, engineVersion);
    }

    /// <summary>Builds the list of sources: a source is created by its first value, a blob gets a number when its name is taken.</summary>
    private sealed class Composer
    {
        private readonly Dictionary<string, InventorySource> _byId = new(StringComparer.Ordinal);
        public List<InventorySource> Sources { get; } = new();

        public void Value(string id, string path, string value, int asset, string? owner)
        {
            if (!_byId.TryGetValue(id, out var source))
            {
                source = new InventorySource(id, false, null);
                _byId[id] = source;
                Sources.Add(source);
            }
            source.Owner ??= owner;
            source.Values.Add(new InventoryValue(path, value, asset));
        }

        public void Blob(string id, string text)
        {
            if (string.IsNullOrEmpty(text) || !GameTextAssets.IsText(text)) return;
            string unique = id;
            int n = 2;
            while (_byId.ContainsKey(unique)) unique = id + "#" + n++;
            var source = new InventorySource(unique, true, text);
            _byId[unique] = source;
            Sources.Add(source);
        }
    }
}
