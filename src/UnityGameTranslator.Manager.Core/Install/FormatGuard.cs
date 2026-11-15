using System.Text.Json;
using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Detection;
using UnityGameTranslator.Manager.Core.Diagnostics;
using UnityGameTranslator.Manager.Core.Model;

namespace UnityGameTranslator.Manager.Core.Install;

/// <summary>
/// WHAT FORMAT OF TRANSLATION FILE A GAME MAY RECEIVE: the one its INSTALLED mod reads, never more. A file of the format 2 (terms, the new slots) laid in a game whose mod reads the format 1 would be read
/// as a format 1 without a word — the mod released before the rule « reads the format 1 and says nothing » (<see cref="TranslationFormat.Unannounced"/>) — and its lines would come out wrong in play.
///
/// 🔴 ONE guard, read by every door that puts a translation file into a game (<see cref="TranslationInstaller.Install"/>, <see cref="TranslationInstaller.WriteMerged"/>, both restores of a backup) and
/// by the screens that grey a verb for it. What the mod reads is what the site's rule already uses for a download (<see cref="GameReport.ModReadsFormat"/>): the constant <c>TranslationFormat.Current</c>
/// read FROM the installed assembly (<see cref="ModFormat"/>), so it is the same on a game never launched; the file's own is its <c>_engine_version</c> (<see cref="TranslationFormat.OfFile"/>).
/// </summary>
public static class FormatGuard
{
    /// <summary>
    /// The format of a file: that of what it CONTAINS (<see cref="TranslationFormat.OfContent"/> — a `_lists` section, or a line with a field of the format 2), and never less than
    /// the one it says it is (its `_engine_version`). 🔴 The stamp alone let a file whose content is of the format 2, stamped 1, go into a game whose mod reads 1 and to a server
    /// that keeps 1 (2026-11-15): every door asks THIS. 1 when the text is not a translation file.
    /// </summary>
    public static int FormatOf(string json) => Math.Max(StampOf(json), ContentFormatOf(json));

    /// <summary>The format a file says it is: its `_engine_version`, 1 when it says nothing or is not readable as a translation file.</summary>
    public static int StampOf(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("_engine_version", out var version) && version.ValueKind == JsonValueKind.Number && version.TryGetInt32(out int n))
                return TranslationFormat.OfFile(n);
        }
        catch (JsonException)
        {
            // a file that is not JSON is refused by whoever reads it, with its own words; here it says nothing about a format
            Journal.Note("FormatGuard", "a translation file that is not JSON was asked its format: read as format 1");
        }

        return 1;
    }

    /// <summary>The format of what the file CONTAINS, whatever it says it is (<see cref="TranslationFormat.OfContent"/>); 1 when it is not a translation file.</summary>
    public static int ContentFormatOf(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return 1;
            // the lines as this tool reads them everywhere (their fields of the format 2 included): a second reading here would be a second truth
            var file = LocalTranslationProbe.ReadFile(json);
            return file is null ? 1 : TranslationFormat.OfContent(doc.RootElement.TryGetProperty("_lists", out _), file.Value.Lines.Select(l => l.Value));
        }
        catch (JsonException)
        {
            Journal.Note("FormatGuard", "a translation file that is not JSON was asked its content format: read as format 1");
            return 1;
        }
    }

    /// <summary>
    /// The file with its `_engine_version` raised to the format of its content when the stamp is lower; the same text, byte for byte, when it is not.
    /// 🔴 Every writer of a translation file of this tool passes what it writes through here: a Manager that marks a term in a format 1 file (or merges a line
    /// of the format 2 into one) must say so in the stamp, or the next reader — the mod, the site, this tool — trusts a number the file contradicts.
    /// </summary>
    public static string Stamped(string json)
    {
        int content = ContentFormatOf(json);
        if (content <= StampOf(json)) return json;
        var node = System.Text.Json.Nodes.JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        if (node is not System.Text.Json.Nodes.JsonObject root) return json;
        root["_engine_version"] = content;
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }

    /// <summary>The sentence a person reads when a file is of a newer format than the game's mod reads: the fact, the two formats, the way out.</summary>
    public static string Sentence(int modReads, int fileFormat) =>
        $"UGT Mod in this game reads format {modReads}. This file is format {fileFormat}. Update UGT Mod, or use Export.";

    /// <summary>Why this file may not be laid in this game, or null when its mod reads it. A game with no mod yet is held to what this socle reads (<see cref="TranslationFormat.Current"/>).</summary>
    public static string? Refusal(string gamePath, LoaderDescriptor descriptor, string json) => Refusal(LocalTranslationProbe.ReadModFormat(gamePath, descriptor), json);

    /// <summary>The same, for a mod whose format is already known (<see cref="GameReport.ModReadsFormat"/>).</summary>
    public static string? Refusal(int modReads, string json)
    {
        int format = FormatOf(json);
        return TranslationFormat.Reads(modReads, format) ? null : Sentence(modReads, format);
    }
}
