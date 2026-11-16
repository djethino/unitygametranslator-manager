using System.Text.Encodings.Web;
using System.Text.Json;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// THE SPACINGS A REAL SERVER WRITES ONE REPLY IN. Read off the ledgers of a real pass (a 27B model behind a local server, the schema asked for as `response_format`), not written from the
/// schema: the same object came back compact, on one line with a space after each colon and comma, with its braces alone on their lines and the keys at no, one or two spaces from the
/// margin (the most frequent of all, for the one-word answers), and indented at the top with each element of a list on a line of its own. What reads a reply reads the VALUE;
/// a stand-in that always wrote the same bytes could not tell a reader that compares them.
///
/// Used by the stand-in model of the bench and by the checks: one list, so that the two cannot drift apart.
/// </summary>
public static class ReplyShapes
{
    /// <summary>How many spacings there are.</summary>
    public const int Count = 8;

    private static readonly JsonSerializerOptions Relaxed = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The same JSON value written in spacing number <paramref name="variant"/> (0 is the text as given); a text that is not an object is returned as it is.</summary>
    public static string Of(string compact, int variant)
    {
        if (!UnityGameTranslator.Common.Spaces.TrimSpacesStart(compact).StartsWith('{')) return compact;
        // a reply the prototype recorded that is NOT whole JSON (a model's answer cut off) is sent as it was: the reader of the chain must meet the same bytes the prototype's did, never a stand-in that repairs it
        JsonDocument doc;
        try { doc = JsonDocument.Parse(compact); }
        catch (JsonException ex) { UnityGameTranslator.Manager.Core.Diagnostics.Journal.Note("ReplyShapes", "a recorded reply is not whole JSON and is sent as recorded: " + ex.Message); return compact; }
        using var _ = doc;
        var root = doc.RootElement;
        switch (variant % Count)
        {
            case 0: return compact;
            case 1: return Serialize(root, new JsonSerializerOptions(Relaxed) { WriteIndented = true });
            case 2: return Serialize(root, new JsonSerializerOptions(Relaxed) { WriteIndented = true }).Replace("\n", "\r\n");
            case 3: return OnePerLine(root, "");
            case 4: return OnePerLine(root, " ");
            case 5: return OnePerLine(root, "  ");
            case 6: return OneLine(root);
            default: return Hybrid(root);
        }
    }

    private static string Serialize(JsonElement element, JsonSerializerOptions options) => JsonSerializer.Serialize(element, options);

    /// <summary>`{`, then each key of the object on a line, `"key": value` with the value on one line, then `}` alone on its last line.</summary>
    private static string OnePerLine(JsonElement root, string margin) =>
        "{\n" + string.Join(",\n", root.EnumerateObject().Select(p => margin + Quote(p.Name) + ": " + OneLine(p.Value))) + "\n}";

    /// <summary>The top of the object indented by two spaces, each element of a list on a line of its own, each element written on one line.</summary>
    private static string Hybrid(JsonElement root) =>
        "{\n" + string.Join(",\n", root.EnumerateObject().Select(p => "  " + Quote(p.Name) + ": " + (p.Value.ValueKind == JsonValueKind.Array && p.Value.GetArrayLength() > 0
            ? "[\n" + string.Join(",\n", p.Value.EnumerateArray().Select(e => "    " + OneLine(e))) + "\n  ]"
            : OneLine(p.Value)))) + "\n}";

    /// <summary>A value on one line, a space after each colon and each comma.</summary>
    private static string OneLine(JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object: return "{" + string.Join(", ", value.EnumerateObject().Select(p => Quote(p.Name) + ": " + OneLine(p.Value))) + "}";
            case JsonValueKind.Array: return "[" + string.Join(", ", value.EnumerateArray().Select(OneLine)) + "]";
            case JsonValueKind.String: return Quote(value.GetString()!);
            default: return value.GetRawText();
        }
    }

    private static string Quote(string text) => JsonSerializer.Serialize(text, Relaxed);
}
