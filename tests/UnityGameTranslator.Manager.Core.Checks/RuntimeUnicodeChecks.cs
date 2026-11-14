using UnityGameTranslator.Checks.Shared;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>
/// The Manager's extraction asks the RUNTIME nothing about a character: the rule, the scanner and the ratchet are written once in common (<c>tests/Shared/RuntimeUnicode.cs</c>); what stays here is
/// the Manager's own folder, its baseline and what it asks the runtime on purpose. The baseline starts at what the code holds and can only go down.
/// </summary>
internal static class RuntimeUnicodeChecks
{
    public const string BaselineName = "runtime-unicode.baseline";
    public const string Regenerate = "dotnet run -- unicode-list runtime-unicode.baseline";

    /// <summary>What the extraction still asks the runtime on purpose, each with its reason; counted exactly.</summary>
    public static readonly (string File, string Kind, int Count, string Reason)[] Exceptions = [];

    private static string? Extraction()
    {
        var root = SilentCatches.FolderHolding("src/UnityGameTranslator.Manager.Core");
        return root is null ? null : Path.Combine(root, "src", "UnityGameTranslator.Manager.Core", "Extraction");
    }

    public static void Run()
    {
        Program.Section("The extraction asks the runtime nothing about a character");
        var folder = Extraction();
        Program.Check(folder is not null, "the Manager's folder is found", "the sources are read from it");
        if (folder is null) return;
        RuntimeUnicode.Verify((passed, what, why) => Program.Check(passed, what, why), folder, Path.Combine(Path.GetDirectoryName(folder)!, "..", "..", "tests", "UnityGameTranslator.Manager.Core.Checks", BaselineName),
            Exceptions, "the Manager's extraction", Regenerate);
    }

    /// <summary>`dotnet run -- unicode-list [file]`: the runtime-Unicode calls still in the extraction, in the baseline's own format.</summary>
    public static int List(string? file)
    {
        var folder = Extraction();
        if (folder is null) { Console.WriteLine("The Manager's sources were not found."); return 2; }
        string listing = RuntimeUnicode.Format(RuntimeUnicode.Inventory(folder), "the Manager's extraction", Regenerate, Exceptions);
        if (file is not null) File.WriteAllText(file, listing, new System.Text.UTF8Encoding(false));
        else Console.Out.Write(listing);
        return 0;
    }
}
