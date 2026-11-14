namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>One call the code makes, with where each argument came from.</summary>
/// <param name="Callee">`Type::Method`.</param>
/// <param name="In">The calling method.</param>
/// <param name="Arguments">The arguments' origins, the object first for an instance method (a constructor's is the object it makes).</param>
/// <param name="From">For each argument, the index in <see cref="CodeFacts.Calls"/> of the call that answered it; -1 when none did.</param>
public sealed record CodeCall(string Callee, string In, List<string> Arguments, List<int> From);

/// <summary>A field written with what a call answered (a table's column read into a field).</summary>
public sealed record FieldCall(string Field, int Call, string In);

/// <summary>
/// What reading a game's CODE establishes about its texts: how a name the game shows is MADE. A Mono game's code is read as IL
/// (<see cref="GameFiles.MonoCodeFacts"/>); an IL2CPP game's native code is read by another reader, which will fill the same
/// tables — what uses them (tokens, recipes) does not know which reader wrote them.
///
/// An ORIGIN is a text: `this T`, `argument "x" of T::M`, `return of T::M() of (…)`, `T.f of (…)`, `static T.f`, `literal "…"`,
/// `element of (…)`, `new T in M @IL_0012`, `?` when the reading lost the trace. Nothing is guessed: what the reading cannot
/// follow is `?`.
///
/// Port of the prototype's `CodeFacts.cs`; the prototype's own run on the same game, listed table by table, is the proof.
/// </summary>
public sealed class CodeFacts
{
    /// <summary>Every literal the code passes as the text TO REPLACE of a `Replace`, with how often the text put in its place was computed or was itself a literal.</summary>
    public Dictionary<string, (int Computed, int Literal)> Replaced { get; } = new(StringComparer.Ordinal);

    /// <summary>For each literal replaced by a computed text, where that text came from, with how often.</summary>
    public Dictionary<string, Dictionary<string, int>> ReplacedFrom { get; } = new(StringComparer.Ordinal);

    /// <summary>For each field written, the origin of the value and the method that writes it (`origin   — in T::M`).</summary>
    public Dictionary<string, Dictionary<string, int>> WrittenFrom { get; } = new(StringComparer.Ordinal);

    /// <summary>For each method (`T::M`), what it gives back.</summary>
    public Dictionary<string, Dictionary<string, int>> Returns { get; } = new(StringComparer.Ordinal);

    /// <summary>For each text parameter of a method (`argument "x" of T::M`), the origins callers hand it, and where.</summary>
    public Dictionary<string, Dictionary<string, int>> PassedFrom { get; } = new(StringComparer.Ordinal);

    /// <summary>Every call with all its arguments, in register order — what argument-by-argument tables cannot pair: the pieces of one Concat, the file a table reader opens and the column it reads.</summary>
    public List<CodeCall> Calls { get; } = new();

    /// <summary>A field written with what a call answered.</summary>
    public List<FieldCall> FieldCalls { get; } = new();

    /// <summary>What the code stores in each cell of an array it makes, with the index of the call that answered it (-1 if none).</summary>
    public Dictionary<string, SortedDictionary<int, (string Origin, int From)>> ArrayStores { get; } = new(StringComparer.Ordinal);

    /// <summary>The cells of each array a call was handed, as they stood at that call: per call, per array. Filled by a reader that walks paths (IL2CPP); the IL reader leaves it empty.</summary>
    public Dictionary<int, Dictionary<string, SortedDictionary<int, (string Origin, int From)>>> CallArrays { get; } = new();

    /// <summary>Every value seen put in each cell of an array, one per branch that fills it. Filled by a reader that walks paths (IL2CPP); the IL reader leaves it empty.</summary>
    public Dictionary<string, SortedDictionary<int, List<(string Origin, int From)>>> ArrayCellValues { get; } = new(StringComparer.Ordinal);

    /// <summary>Where each call is made (index in <see cref="Calls"/> to the instruction's address), when the reader knows it: a loop walked twice records its call twice at ONE address.</summary>
    public Dictionary<int, ulong> CallSites { get; } = new();

    /// <summary>The calls (indexes in <see cref="Calls"/>) whose answer a method gives back.</summary>
    public Dictionary<string, HashSet<int>> ReturnCalls { get; } = new(StringComparer.Ordinal);

    /// <summary>The names of the methods each assembly declares: a text naming a method of the code that writes it is a command the game parses, not a line it shows.</summary>
    public Dictionary<string, HashSet<string>> MethodNames { get; } = new(StringComparer.Ordinal);

    /// <summary>The assembly of each type.</summary>
    public Dictionary<string, string> TypeAssembly { get; } = new(StringComparer.Ordinal);

    /// <summary>The type of each field named (`HeroData.heroName` → `System.String`): a text the player fills is a string.</summary>
    public Dictionary<string, string> FieldTypes { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// The fillings an array can have: one value per cell, every combination of the values its cells were seen given. One filling
    /// when no cell has two values; none known: null.
    /// </summary>
    public List<SortedDictionary<int, (string Origin, int From)>>? CellVariants(int call, string array)
    {
        if (!ArrayCellValues.TryGetValue(array, out var seen)) return CellsAt(call, array) is { } one ? new() { one } : null;
        var variants = new List<SortedDictionary<int, (string Origin, int From)>> { new() };
        foreach (var (cell, values) in seen)
            variants = variants.SelectMany(v => values.Select(x => new SortedDictionary<int, (string Origin, int From)>(v) { [cell] = x })).ToList();
        return variants;
    }

    /// <summary>
    /// The cells of an array a call is handed: every cell the walk saw filled for it, the cells the call's own path filled over
    /// them. A cell filled on a branch the walk did not take to this call stays; a cell the path chose is the path's. Null when none are known.
    /// </summary>
    public SortedDictionary<int, (string Origin, int From)>? CellsAt(int call, string array)
    {
        bool any = ArrayStores.TryGetValue(array, out var known);
        if (!(call >= 0 && CallArrays.TryGetValue(call, out var handed) && handed.TryGetValue(array, out var onPath))) return any ? known : null;
        var merged = any ? new SortedDictionary<int, (string Origin, int From)>(known!) : new SortedDictionary<int, (string Origin, int From)>();
        foreach (var c in onPath) merged[c.Key] = c.Value;
        return merged;
    }

    /// <summary>Note a method of an assembly.</summary>
    public void Method(string assembly, string type, string name)
    {
        if (!MethodNames.TryGetValue(assembly, out var names)) MethodNames[assembly] = names = new HashSet<string>(StringComparer.Ordinal);
        names.Add(name);
        TypeAssembly[type] = assembly;
    }

    /// <summary>One more occurrence of <paramref name="value"/> under <paramref name="key"/>.</summary>
    public static void Count(Dictionary<string, Dictionary<string, int>> table, string key, string value)
    {
        if (!table.TryGetValue(key, out var by)) table[key] = by = new Dictionary<string, int>(StringComparer.Ordinal);
        by[value] = by.TryGetValue(value, out int n) ? n + 1 : 1;
    }

    /// <summary>A `Replace` of the literal <paramref name="text"/>: by a literal, or by a computed text from <paramref name="byOrigin"/>.</summary>
    public void Replace(string text, bool byLiteral, string? byOrigin)
    {
        var c = Replaced.TryGetValue(text, out var v) ? v : (Computed: 0, Literal: 0);
        Replaced[text] = byLiteral ? (c.Computed, c.Literal + 1) : (c.Computed + 1, c.Literal);
        if (!byLiteral) Count(ReplacedFrom, text, byOrigin ?? "?");
    }
}
