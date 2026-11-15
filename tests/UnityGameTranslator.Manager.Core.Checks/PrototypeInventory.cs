using System.Buffers;
using System.Text.Json;
using UnityGameTranslator.Manager.Core.GameFiles;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>One value of a `code:` source of the prototype's inventory: the DLL and the consumer in the source's id, the heap place, the text.</summary>
internal sealed record PrototypeCodeValue(string Dll, string Consumer, string Offset, string Text);

/// <summary>How far a reading of a game's code is from the prototype's, value by value (a multiset: the same text consumed twice at two places counts twice).</summary>
internal sealed record CodeIdentity(int Shared, IReadOnlyList<string> OnlyMine, IReadOnlyList<string> OnlyPrototype)
{
    public bool Identical => OnlyMine.Count == 0 && OnlyPrototype.Count == 0;
}

/// <summary>
/// THE PROTOTYPE'S INVENTORY AS THE WITNESS of a reader of a game's code (<c>prototypes/recipe-probe/out/&lt;game&gt;/inventory.cache.json</c>, up to several GB): streamed, never loaded whole, and only the
/// `code:` sources are kept. A reader of the code of an IL2CPP game is accepted when it gives, for the same game, the same values as the prototype's own (the rule of the port: the prototype is the reference).
/// </summary>
internal static class PrototypeInventory
{
    /// <summary>The values of every `code:Dll|consumer` source of the file, in file order.</summary>
    public static List<PrototypeCodeValue> CodeValues(string path)
    {
        var result = new List<PrototypeCodeValue>();
        using var stream = File.OpenRead(path);
        var buffer = ArrayPool<byte>.Shared.Rent(1 << 20);
        try
        {
            var state = new JsonReaderState();
            int filled = 0;
            bool inSources = false;
            int depth = 0;
            string? id = null;           // the id of the source being read, when it is a code source
            string? offset = null, text = null, property = null;
            bool inValues = false;
            while (true)
            {
                int n = stream.Read(buffer, filled, buffer.Length - filled);
                bool final = n == 0;
                filled += n;
                var reader = new Utf8JsonReader(buffer.AsSpan(0, filled), final, state);
                while (reader.Read())
                {
                    switch (reader.TokenType)
                    {
                        case JsonTokenType.PropertyName:
                            property = reader.GetString();
                            if (depth == 1 && property == "Sources") inSources = true;
                            else if (depth == 1) inSources = false;
                            break;
                        case JsonTokenType.StartObject:
                        case JsonTokenType.StartArray:
                            depth++;
                            if (inSources && reader.TokenType == JsonTokenType.StartArray && depth == 4 && property == "Values") inValues = true;
                            break;
                        case JsonTokenType.EndObject:
                        case JsonTokenType.EndArray:
                            if (inValues && reader.TokenType == JsonTokenType.EndArray && depth == 4) inValues = false;
                            if (inValues && reader.TokenType == JsonTokenType.EndObject && depth == 5 && id is not null && offset is not null && text is not null)
                            {
                                int bar = id.IndexOf('|');
                                result.Add(new PrototypeCodeValue(bar < 0 ? id.Substring(5) : id.Substring(5, bar - 5), bar < 0 ? "" : id.Substring(bar + 1), offset, text));
                            }
                            if (reader.TokenType == JsonTokenType.EndObject && depth == 5) { offset = null; text = null; }
                            if (reader.TokenType == JsonTokenType.EndObject && depth == 3) id = null;
                            depth--;
                            if (depth == 1 && inSources && reader.TokenType == JsonTokenType.EndArray) inSources = false;
                            break;
                        case JsonTokenType.String when inSources:
                            if (depth == 3 && property == "Id") { string v = reader.GetString()!; id = v.StartsWith("code:", StringComparison.Ordinal) ? v : null; }
                            else if (inValues && depth == 5 && property == "Path") offset = reader.GetString();
                            else if (inValues && depth == 5 && property == "Value") text = reader.GetString();
                            break;
                    }
                }

                state = reader.CurrentState;
                if (final) break;
                int consumed = (int)reader.BytesConsumed;
                buffer.AsSpan(consumed, filled - consumed).CopyTo(buffer);
                filled -= consumed;
                if (filled == buffer.Length) throw new InvalidDataException("a value of the inventory is larger than the read buffer: " + path);
            }
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }

        return result;
    }

    /// <summary>The identity of a reading of the code with the prototype's values: every value of one is in the other, as many times.</summary>
    public static CodeIdentity Compare(IEnumerable<CodeLiteral> mine, IEnumerable<PrototypeCodeValue> prototype)
    {
        static string Key(string dll, string consumer, string offset, string text) => $"{dll}|{consumer}|{offset}|{text}";
        var left = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var l in mine) { string k = Key(l.Dll, l.Consumer, l.Offset.ToString(System.Globalization.CultureInfo.InvariantCulture), l.Text); left[k] = left.GetValueOrDefault(k) + 1; }
        var right = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var p in prototype) { string k = Key(p.Dll, p.Consumer, p.Offset, p.Text); right[k] = right.GetValueOrDefault(k) + 1; }

        int shared = 0;
        var onlyMine = new List<string>();
        var onlyPrototype = new List<string>();
        foreach (var (k, count) in left)
        {
            int other = right.GetValueOrDefault(k);
            shared += Math.Min(count, other);
            for (int i = other; i < count; i++) onlyMine.Add(k);
        }

        foreach (var (k, count) in right)
            for (int i = left.GetValueOrDefault(k); i < count; i++) onlyPrototype.Add(k);
        return new CodeIdentity(shared, onlyMine, onlyPrototype);
    }
}
