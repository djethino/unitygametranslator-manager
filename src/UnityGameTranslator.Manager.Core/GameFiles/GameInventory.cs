using System.Text.RegularExpressions;

namespace UnityGameTranslator.Manager.Core.GameFiles;

/// <summary>
/// One text of a source, with where it was and which asset holds it. Its place is held in TWO halves — what names the asset
/// (<c>file/object/id</c>, the same for every text of that asset) and the field in it (the same in every asset of that script),
/// each a pool copy when it is read: kept whole, the paths of one game's millions of texts were all distinct strings.
/// </summary>
public readonly struct InventoryValue
{
    private readonly string _of;
    private readonly string? _field;

    /// <param name="path">Where in the source: <c>file/object/id:field.path</c> for a field, the heap offset for a literal of the code; cut at the first colon.</param>
    /// <param name="asset">The asset (an index of <see cref="GameInventory.Assets"/>) that holds it; -1 when none.</param>
    /// <param name="pool">When given, the halves and the value are its copies.</param>
    public InventoryValue(string path, string value, int asset, StringPool? pool = null)
    {
        int colon = path.IndexOf(':');
        _of = colon < 0 ? path : path.Substring(0, colon);
        _field = colon < 0 ? null : path.Substring(colon + 1);
        if (pool is not null) { _of = pool.Held(_of); _field = _field is null ? null : pool.Held(_field); value = pool.Held(value); }
        Value = value;
        Asset = asset;
    }

    internal InventoryValue(string of, string? field, string value, int asset)
    {
        _of = of;
        _field = field;
        Value = value;
        Asset = asset;
    }

    public string Path => _field == null ? _of : _of + ":" + _field;

    /// <summary>The place in the source without what names the asset: the field's path for a field, the offset for a literal of the code. The pool's own copy: nothing is built.</summary>
    public string FieldPath => _field ?? _of;
    public string Value { get; }
    public int Asset { get; }
}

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

    /// <summary>
    /// The primitives (path to text) of each asset that holds a text, OUTSIDE the arrays of its fields (<see cref="InArray"/>);
    /// <see cref="InventoryValue.Asset"/> indexes it. What the steps read of an asset is the fields that tell it from another
    /// asset of its script and the object it sits on, never the elements of its lists, which are nearly all of its primitives.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<KeyValuePair<string, string>>> Assets { get; }

    /// <summary>The scenes' tree: for each serialized file, each object's parent object.</summary>
    public SceneTreeReading Tree { get; }

    /// <summary>Everything one of the readings refused or could not read, each said with the reading it comes from.</summary>
    public IReadOnlyList<string> NotRead { get; }

    public string? UnityVersion { get; }

    public ReadVerdict Verdict => Sources.Count > 0 ? (NotRead.Count == 0 ? ReadVerdict.Read : ReadVerdict.ReadInPart)
        : NotRead.Count > 0 ? ReadVerdict.NotRead : ReadVerdict.NothingToRead;

    private static readonly Regex Index = new(@"\[\d+\]", RegexOptions.Compiled);

    /// <summary>
    /// The values serialized in the game's assets for each `Type.field` (the short type name), every source of that owner in
    /// reading order: what a field the code never writes holds, since Unity loads it.
    /// </summary>
    public Dictionary<string, List<string>> SerializedFields() => Sources.Where(s => s.Owner != null)
        .GroupBy(s => s.Owner!, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.SelectMany(s => s.Values.Select(v => v.Value)).ToList(), StringComparer.Ordinal);

    /// <summary>Whether a field's path goes through an array (`items[3].name`): an element of a list, not a field of the object.</summary>
    public static bool InArray(string path) => Index.IsMatch(path);

    /// <summary>A path with each index replaced by `[*]`: the field as the class declares it.</summary>
    public static string Generalize(string path) => Index.Replace(path, "[*]");

    /// <summary>
    /// Reads a game, Mono or IL2CPP. What an IL2CPP game's metadata version does not allow reading (its code, its scripts' fields) is said in
    /// <c>NotRead</c>, never read in part.
    /// </summary>
    /// <summary>
    /// The budget the reading of the game's files holds its texts in: what the machine lets this program hold, less what this program already holds. 🔴 This is the rule of the reading since it
    /// was written (e72e4af; the prototype has NO budget and reads without bound), and it is NOT a measure of free memory: it ignores what the other programs hold. A known fault, to be measured
    /// before it is changed: the reading's behaviour is not changed by a change of wording elsewhere.
    /// </summary>
    public static long MemoryLeft() => GC.GetGCMemoryInfo().TotalAvailableMemoryBytes - GC.GetTotalMemory(false);

    /// <summary>
    /// The memory still FREE on the machine (or in the container this program is limited to), for what is SAID to a person: what it may hold, less what everything running holds — this program's
    /// included — as the runtime saw it at its last collection (measured 2026-11-15 against Windows: 81,113 MB here, 81,361 MB reported at the same moment).
    /// </summary>
    public static long MemoryFree() { var info = GC.GetGCMemoryInfo(); return Math.Max(0, info.TotalAvailableMemoryBytes - info.MemoryLoadBytes); }

    /// <param name="memoryBytes">The memory left to hold the files beside the game in (<see cref="MemoryLeft"/>).</param>
    public static GameInventory Read(string game, string dataFolder, long memoryBytes, string? engineVersion = null, Action<int, int>? progress = null)
    {
        var notRead = new List<string>();
        // the reader of this game's code, chosen by how it was built; none: said, never read in part
        if (CodeReaders.For(game, dataFolder) is not { } codeReader)
        {
            notRead.Add("no reader reads this game's code: no `Managed` folder and no IL2CPP metadata");
            return new GameInventory(Array.Empty<InventorySource>(), Array.Empty<IReadOnlyList<KeyValuePair<string, string>>>(),
                SceneTree.Read(dataFolder, engineVersion), notRead, engineVersion);
        }

        var code = codeReader.Literals();
        foreach (var n in code.NotRead) notRead.Add("code: " + n);

        var assets = GameTextAssets.Read(dataFolder, engineVersion);
        foreach (var r in assets.NotRead) notRead.Add("TextAsset: " + r);

        // The fields are composed as the walk meets them, never kept: a game's texts are millions of records, each with its own
        // copy of every string. The pool holds ONE copy of each; the order is the prototype's — each serialized file in turn,
        // its TextAssets, then its MonoBehaviours.
        var pool = new StringPool();
        var composer = new Composer(pool);
        // a code read whole (no consumer said) is one source of its own: `code:global-metadata`
        foreach (var l in code.Literals) composer.Value(l.Consumer.Length == 0 ? $"code:{l.Dll}" : $"code:{l.Dll}|{l.Consumer}", l.Offset.ToString(System.Globalization.CultureInfo.InvariantCulture), l.Text, -1, null);
        var primitives = new List<AssetFieldValues>();
        var objects = assets.Objects;
        int ti = 0;
        void TextAssetsUpTo(int instance)
        {
            for (; ti < objects.Count && objects[ti].Instance <= instance; ti++)
                if (objects[ti].Kind == TextAssetKind.Text) composer.Blob(objects[ti].SourceId, objects[ti].Text!);
        }

        // the texts of the object being walked: its primitives follow, once its fields are all given, when it holds a text
        var walking = new List<StringField>();
        var fieldBlobs = new List<UnreadAsset>();
        // an IL2CPP game's types come from its metadata: of a version never measured, or one that is not plain, the library is not asked (it refuses, and the walk would stop the whole reading)
        string? fieldsWhy = null;
        if (File.Exists(Path.Combine(game, "GameAssembly.dll")))
        {
            string? metadata = Il2CppMetadata.PathIn(dataFolder);
            fieldsWhy = metadata is null ? "the game's IL2CPP metadata (global-metadata.dat) was not found"
                : Il2CppMetadata.VersionOf(metadata) is not { } version ? "metadata not plain (encrypted?)"
                : Il2CppMetadata.Reads(version) ? null : Il2CppMetadata.WhyNotRead(version);
        }
        var fields = fieldsWhy is not null ? null : MonoBehaviourFields.Read(dataFolder,
            f => { if (f.Value.Any(char.IsLetter)) walking.Add(f); },   // a text has a letter; an empty path or a number is a primitive, not a text
            engineVersion, progress,
            p =>
            {
                int asset = primitives.Count;
                primitives.Add(AssetFieldValues.Of(p.Values.Where(v => !InArray(v.Key)).ToList(), pool));
                TextAssetsUpTo(p.Instance);
                foreach (var f in walking)
                    composer.Value("field:" + f.Class + ":" + Generalize(f.Path), $"{f.File}/{f.ObjectName}/{f.PathId}", f.Path, f.Value, asset, f.Owner + "." + f.Field);
                walking.Clear();
            },
            bytes: b => fieldBlobs.Add(new UnreadAsset($"field-bytes:{b.Class}.{b.Path}@{b.File}/{b.ObjectName}/{b.PathId}", b.Bytes, false)));
        if (fieldsWhy is not null) notRead.Add("MonoBehaviour: the fields of the game's scripts are not read: " + fieldsWhy);
        if (fields is not null)
        {
            foreach (var r in fields.Refused) notRead.Add("MonoBehaviour: " + r);
            foreach (var r in fields.Walk.NotRead) notRead.Add("MonoBehaviour: " + r);
            foreach (var r in fields.Scripts.Walk.NotRead) notRead.Add("MonoScript: " + r);
        }

        var loose = GameLooseFiles.Read(Path.Combine(dataFolder, "StreamingAssets"), memoryBytes);
        foreach (var r in loose.NotRead) notRead.Add("file: " + r);

        var tree = SceneTree.Read(dataFolder, engineVersion);

        // the TextAssets that are not text as stored, and the bytes of the scripts' fields (a serializer's data): peeled alike
        var unread = assets.Objects.Where(o => o.Kind is TextAssetKind.Base64 or TextAssetKind.Binary or TextAssetKind.NoText)
            .Select(o => new UnreadAsset(o.SourceId, o.Bytes, o.Kind == TextAssetKind.Base64)).Concat(fieldBlobs).Concat(loose.Binaries).ToList();
        // the counts of iterations of a key derivation: written in the code (Mono); in native code (IL2CPP) they cannot be read, so the
        // counts code commonly writes are tried — a guess, and said as one in the description of the result
        var counts = code.DerivationCounts.Count > 0 || !code.DerivesKeys ? code.DerivationCounts : CommonDerivationCounts;
        var deciphered = TextDeciphering.Run(unread, code.Every, code.CallsDecryptor, code.Secrets, counts);
        // 🔴 What stays unread is SAID (2026-11-22: a game's whole dialogue sat in one such asset and the pass ended "Finished"):
        // its name and its size, so the person knows where the texts the pass did not find may be
        foreach (var id in deciphered.Unread.Where(id => id.StartsWith("textasset:", StringComparison.Ordinal)))
            notRead.Add($"TextAsset: {id} ({deciphered.UnreadLengths.GetValueOrDefault(id):N0} bytes): not text, no key of the code opens it, no strings found in it");
        // the byte arrays of scripts' fields that read as nothing are counted, not named: a game holds many (masks, hashes, packed numbers)
        var fieldUnread = deciphered.Unread.Where(id => id.StartsWith("field-bytes:", StringComparison.Ordinal)).ToList();
        if (fieldUnread.Count > 0)
            notRead.Add($"MonoBehaviour: {fieldUnread.Count:N0} array(s) of bytes in scripts' fields ({fieldUnread.Sum(id => (long)deciphered.UnreadLengths.GetValueOrDefault(id)):N0} bytes) read as no text");
        var looseUnread = deciphered.Unread.Where(id => id.StartsWith("file:", StringComparison.Ordinal)).ToList();
        if (looseUnread.Count > 0)
            notRead.Add($"file: {looseUnread.Count:N0} data file(s) beside the data read as no text ({looseUnread.Sum(id => (long)deciphered.UnreadLengths.GetValueOrDefault(id)):N0} bytes): "
                        + "in " + string.Join(", ", looseUnread.Select(id => id.Substring("file:".Length)).Select(f => f.LastIndexOf('/') is var s and > 0 ? f.Substring(0, s) : "StreamingAssets").Distinct()));
        if (loose.NotText > 0)
            notRead.Add($"file: {loose.NotText:N0} file(s) beside the data are pictures, sounds, videos, fonts or programs, or too large to hold: not read");

        TextAssetsUpTo(int.MaxValue);   // those of the files whose MonoBehaviours hold no text

        foreach (var t in loose.Texts) composer.Blob(t.Id, t.Text);
        foreach (var t in deciphered.Texts) composer.Blob(t.Id, t.Text);
        // A container's strings, one source per column (BlobStrings.Columns): flat, a sheet of every language with its keys and
        // file names would be ONE unit the routing keeps whole ("mixed") — every language of it translated. Cut, each column is
        // judged on its own. The place is the asset, the field the column.
        foreach (var s in deciphered.Strings)
            foreach (var column in s.Columns)
                foreach (var one in column.Strings)
                    composer.Value("strings:" + s.Id + "|" + column.Name, PlaceOf(s.Id), column.Name, one.Text, -1, null);

        return new GameInventory(composer.Sources, primitives, tree, notRead, engineVersion);
    }

    /// <summary>
    /// The counts of iterations code most often gives a key derivation, tried when the code is native and its own count unreadable:
    /// the defaults of the .NET API (1 000), of the samples copied the most (10 000, 100 000), and the powers of two after them.
    /// </summary>
    private static readonly int[] CommonDerivationCounts = { 1000, 2000, 4096, 5000, 10000, 20000, 65536, 100000 };

    /// <summary>The place of a blob's strings: its id without its kind (`textasset:`, `field-bytes:`, `file:` — a place is cut at its first colon).</summary>
    private static string PlaceOf(string id) => id.IndexOf(':') is var colon and >= 0 ? id.Substring(colon + 1) : id;

    /// <summary>Builds the list of sources: a source is created by its first value, a blob gets a number when its name is taken.</summary>
    private sealed class Composer
    {
        private readonly StringPool _pool;
        private readonly Dictionary<string, InventorySource> _byId = new(StringComparer.Ordinal);
        public Composer(StringPool pool) { _pool = pool; }
        public List<InventorySource> Sources { get; } = new();

        /// <summary>A literal of the code: its place is the heap offset.</summary>
        public void Value(string id, string offset, string value, int asset, string? owner) => Add(id, new InventoryValue(_pool.Held(offset), null, _pool.Held(value), asset), owner);

        /// <summary>A field of an asset: the asset's name, then the field's path in it.</summary>
        public void Value(string id, string of, string field, string value, int asset, string? owner)
        {
            // a place is cut at its FIRST colon, as every reader of it cuts it: an object whose name holds a colon moves its tail to the field
            int colon = of.IndexOf(':');
            if (colon >= 0) { field = of.Substring(colon + 1) + ":" + field; of = of.Substring(0, colon); }
            Add(id, new InventoryValue(_pool.Held(of), _pool.Held(field), _pool.Held(value), asset), owner);
        }

        private void Add(string id, InventoryValue value, string? owner)
        {
            if (!_byId.TryGetValue(id, out var source))
            {
                source = new InventorySource(id, false, null);
                _byId[id] = source;
                Sources.Add(source);
            }
            source.Owner ??= owner;
            source.Values.Add(value);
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
