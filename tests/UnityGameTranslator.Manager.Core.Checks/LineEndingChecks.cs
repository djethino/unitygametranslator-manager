using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Detection;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>
/// A translation file's lines are LF only before they are hashed or compared (the contract,
/// `spec/translation-file/schema.json`): the same content written with CRLF, a lone CR or LF is ONE
/// fingerprint here, as it is at the site and in the mod.
///
/// 🔴 Why: the Manager hashed the raw text, so a file whose texts held a CR hashed differently from
/// the hash the server issued for the same content, and read as "changed" for a file nobody touched.
/// </summary>
internal static class LineEndingChecks
{
    private const string Backslash = "\\";

    // How a JSON file spells a line ending inside a string: a backslash and a letter.
    private static readonly string EscLf = Backslash + "n";
    private static readonly string EscCrLf = Backslash + "r" + Backslash + "n";
    private static readonly string EscCr = Backslash + "r";

    private static string Json(string eol) =>
        "{ \"_uuid\": \"abc-123\", \"Line" + eol + "one\": { \"v\": \"Ligne" + eol + "un\", \"t\": \"A\" }, \"Plain\": \"Simple\" }";

    private static string? Hash(string json) =>
        LocalTranslationProbe.ReadFile(json) is { } file ? ContentHash.Of(file.Lines, file.Uuid ?? "") : null;

    public static void OneFingerprintWhateverTheLineEndings()
    {
        Program.Section("A translation file: line endings are LF before the hash");

        string lf = Hash(Json(EscLf))!, crlf = Hash(Json(EscCrLf))!, cr = Hash(Json(EscCr))!;
        Program.Check(lf == crlf && lf == cr, "the same content in LF, CRLF and CR is one fingerprint", $"{lf[..8]} / {crlf[..8]} / {cr[..8]}");

        // What a normal file hashes to is untouched: the rule only acts where a CR is.
        string nl = "\n";
        var plain = new List<KeyValuePair<string, TranslationLine>>
        {
            new("Line" + nl + "one", new TranslationLine("Ligne" + nl + "un", "A")),
            new("Plain", TranslationLine.Bare("Simple")),
        };
        Program.Check(lf == ContentHash.Of(plain, "abc-123"), "a file with no CR hashes as it always did", "independently built lines, same fingerprint");

        // A file saved with CRLF between its tokens is plain JSON to the parser and was always fine.
        string spaced = Json(EscLf).Replace("{ ", "{\r\n ");
        Program.Check(Hash(spaced) == lf, "CRLF between the tokens changes nothing", "an editor saved the file that way");

        // What is COMPARED reads the same way: the key is found whichever ending the file had.
        string folder = Path.Combine(Path.GetTempPath(), "ugt-check-lineend-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string path = Path.Combine(folder, "translations.json");
            File.WriteAllText(path, Json(EscCrLf));
            var lines = LocalTranslationProbe.ReadLines(path);
            Program.Check(lines is not null && lines.ContainsKey("Line" + nl + "one") && lines["Line" + nl + "one"].Value == "Ligne" + nl + "un",
                "the lines a comparison uses are LF too", "the ancestor and the file meet on the same keys");
        }
        finally { Directory.Delete(folder, true); }
    }

    /// <summary>
    /// 🔴 One file, written five ways (a line ending inside a text spelled LF, CRLF or CR, and the file's own layout in LF or in CRLF): ONE hash, and it is the one the SITE's
    /// `TranslationService::computeHash` gives the same five files (measured 2026-11-15 by running the site's own code on these exact texts). A reader that hashed a CR would call a
    /// file nobody touched « modified ».
    /// </summary>
    public static void ManyWaysOneFile()
    {
        Program.Section("One file written five ways has the hash the site gives it");
        const string siteHash = "e85470385eb1d7d1e56a5b87eb66410d496609d466f59f2e56ec94414d5a8205";
        string Doc(string escape, string layout) =>
            "{" + layout + "  \"_uuid\": \"abc-123\"," + layout + "  \"Line" + escape + "one\": { \"v\": \"Ligne" + escape + "un\", \"t\": \"A\" }," + layout + "  \"Plain\": \"Simple\"" + layout + "}";
        var forms = new (string Name, string Json)[]
        {
            ("escaped LF", Doc(EscLf, "\n")),
            ("escaped CRLF", Doc(EscCrLf, "\n")),
            ("escaped CR", Doc(EscCr, "\n")),
            ("escaped LF in a CRLF layout", Doc(EscLf, "\r\n")),
            ("escaped CRLF in a CRLF layout", Doc(EscCrLf, "\r\n")),
        };
        foreach (var (name, json) in forms)
            Program.Check(Hash(json) == siteHash, $"{name}: the hash is the site's", Hash(json) ?? "null");
    }
}
