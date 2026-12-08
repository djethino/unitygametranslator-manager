using UnityGameTranslator.Manager.Core.Ai;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>What counts as an installed Ollama: a program that can be run, never a link left behind by an app put in the Trash.</summary>
internal static class OllamaProbeChecks
{
    public static void Finding()
    {
        Program.Section("Ollama probe: an installed program, not a link to nothing");

        var folder = Path.Combine(Path.GetTempPath(), $"ugt-ollama-probe-{Environment.ProcessId}");
        Directory.CreateDirectory(folder);
        try
        {
            var program = Path.Combine(folder, "ollama-real");
            File.WriteAllText(program, "");
            Program.Check(OllamaProbe.Present(program), "a program that is there is found", program);
            Program.Check(!OllamaProbe.Present(Path.Combine(folder, "missing")), "a program that is not there is not", "missing");

            // A link needs a right Windows gives only to developers and administrators: where it is refused, the case is the Mac's and the Linux's, checked there
            var good = Path.Combine(folder, "ollama-link");
            var broken = Path.Combine(folder, "ollama-broken");
            bool linked;
            try
            {
                File.CreateSymbolicLink(good, program);
                File.CreateSymbolicLink(broken, Path.Combine(folder, "gone"));
                linked = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"  (links cannot be made here: {ex.GetType().Name} — checked on macOS and Linux)");
                linked = false;
            }
            if (linked)
            {
                Program.Check(OllamaProbe.Present(good), "a link to a program that is there is found", good);
                Program.Check(!OllamaProbe.Present(broken), "a link whose program is gone is not (an Ollama.app put in the Trash leaves /usr/local/bin/ollama behind)", broken);
            }
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
