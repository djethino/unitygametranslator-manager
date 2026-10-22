using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Detection;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>The format a mod assembly reads, read from the assembly itself (Detection/ModFormat).</summary>
internal static class ModFormatChecks
{
    internal static void ReadFromTheAssembly()
    {
        Program.Section("The format a mod reads, read from its assembly");

        // The mechanism, on a constant whose value is not the default answer: a reader that always
        // said 1 would pass the two checks below, and this one fails it.
        string socle = typeof(TranslationFormat).Assembly.Location;
        Program.Check(ModFormat.Int32Constant(socle, "UnityGameTranslator.Common", nameof(ConfigVersion), nameof(ConfigVersion.Current)) == ConfigVersion.Current
                      && ConfigVersion.Current != TranslationFormat.Unannounced,
            "a constant is read from an assembly's metadata, value for value",
            $"read ConfigVersion.Current as {ModFormat.Int32Constant(socle, "UnityGameTranslator.Common", nameof(ConfigVersion), nameof(ConfigVersion.Current))} (it is {ConfigVersion.Current})");

        // The socle's own assembly carries the constant, exactly as a mod does once it is merged in.
        string common = typeof(TranslationFormat).Assembly.Location;
        Program.Check(ModFormat.Of(common) == TranslationFormat.Current,
            "an assembly carrying TranslationFormat answers its Current",
            $"read {ModFormat.Of(common)} from {Path.GetFileName(common)}: a mod installed and never run must answer as well as one that has run");

        // An assembly without it — a mod released before the rule — reads the format 1.
        string manager = typeof(ModFormat).Assembly.Location;
        Program.Check(ModFormat.Of(manager) == TranslationFormat.Unannounced,
            "an assembly without the constant is a mod older than the rule: format 1",
            $"read {ModFormat.Of(manager)} from {Path.GetFileName(manager)}");
    }
}
