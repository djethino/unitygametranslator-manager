using System.Text.Json;
using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Diagnostics;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// WHETHER A MODEL'S REPLY CAN BE READ, per step, before it is kept: the object its schema asks for, whatever its spacing, with the field the step reads. A reply that cannot be read is no
/// answer — it never enters the ledger, where it would be read again, unreadable, at every resume — and the question stays to be asked again.
/// </summary>
public static class PassReplies
{
    /// <summary>Why the reply of this step cannot be read, or null when it can. A line of the game or a term is free text: nothing to read in it.</summary>
    public static string? Why(string step, string reply)
    {
        if (step is "translation" or "glossary" or "wholes") return null;
        if (!UnityGameTranslator.Common.Spaces.TrimSpacesStart(reply).StartsWith('{')) return "the reply is not the object asked for: " + Clip(reply);
        try
        {
            using var doc = JsonDocument.Parse(reply);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return "the reply is not the object asked for: " + Clip(reply);
            switch (step)
            {
                case "routing":
                    return RoutingAnswer.WordOf(reply) is null ? "the reply is neither all, some nor none: " + Clip(reply) : null;
                case "hypotheses-code":
                case "shaping":
                case "wrap":
                case "lexicon":
                    return YesNo.Of(reply) == ShapingAnswer.Unreadable ? "the reply is neither yes nor no: " + Clip(reply) : null;
                case "hypotheses": return Has(root, "families");
                case "hypotheses-merge": return Has(root, "groups");
                case "selection": return Has(root, "selections");
                case "shaping-transforms": return Has(root, "transforms");
                case "holes": return Has(root, "pieces");
                default: return null;
            }
        }
        catch (JsonException ex)
        {
            Faults.Say("PassReplies.Why", ex, step);
            return "the reply is not complete JSON: " + Clip(reply);
        }
    }

    private static string? Has(JsonElement root, string field) =>
        root.TryGetProperty(field, out var value) && value.ValueKind == JsonValueKind.Array ? null : $"the reply has no list \"{field}\"";

    private static string Clip(string reply) => reply.Length > 120 ? reply.Substring(0, 120) + "…" : reply;
}
