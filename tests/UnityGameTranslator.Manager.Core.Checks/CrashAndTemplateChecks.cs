using System.Text.RegularExpressions;
using UnityGameTranslator.Manager.Core.Diagnostics;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>
/// The two things a crash of the window (2026-11-15, the result of a step scrolled) showed: a row template is called with NO row whenever Avalonia empties a recycled container, so its data type says
/// `?` and it draws nothing for null; and a process that dies says so in the journal as well as in crash.txt.
/// </summary>
internal static class CrashAndTemplateChecks
{
    private static string Here([System.Runtime.CompilerServices.CallerFilePath] string path = "") => path;

    public static void Templates()
    {
        Program.Section("Row templates: called with nothing when a row is recycled, and the type says so");

        string gui = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", "src", "UnityGameTranslator.Manager.Gui"));
        var offenders = new List<string>();
        int seen = 0;
        foreach (var file in Directory.GetFiles(gui, "*.cs"))
        {
            string text = File.ReadAllText(file);
            foreach (Match m in Regex.Matches(text, @"FuncDataTemplate<([^<>(]+(?:<[^<>]*>)?[^<>(]*)>"))
            {
                seen++;
                if (!m.Groups[1].Value.TrimEnd().EndsWith("?", StringComparison.Ordinal)) offenders.Add($"{Path.GetFileName(file)}: {m.Value}");
            }
        }

        Program.Check(seen >= 4 && offenders.Count == 0, "every row template of the window has a data type that allows no row (`?`): Avalonia calls it with null when a recycled row is emptied", string.Join(" | ", offenders));
        string results = File.ReadAllText(Path.Combine(gui, "StepResultWindow.cs"));
        Program.Check(results.Contains("if (row is null) return new Panel();", StringComparison.Ordinal), "the template of a step's result draws nothing for a row that is not there", "");
    }

    public static void Crash()
    {
        Program.Section("A process that dies says so in the journal, and its whole report is kept");

        _ = StoppedPassJournalChecks.Text();
        string folder = Path.Combine(Path.GetTempPath(), "ugt-check-crash-" + Guid.NewGuid().ToString("N"));
        try
        {
            int before = StoppedPassJournalChecks.Text().Length;
            Exception thrown;
            try { throw new NullReferenceException("Object reference not set to an instance of an object."); }
            catch (NullReferenceException ex) { thrown = ex; }

            string path = CrashReport.Write(folder, "9.9.9.9", "TestOS 1.0", thrown);
            string report = File.ReadAllText(path);
            string journal = StoppedPassJournalChecks.Text().Substring(before);
            Program.Check(Path.GetFileName(path) == "crash.txt" && report.Contains("NullReferenceException", StringComparison.Ordinal) && report.Contains("9.9.9.9", StringComparison.Ordinal),
                "the whole report is kept in crash.txt, with the version", report.Split('\n')[0]);
            Program.Check(journal.Contains("[Event] Crash: the program stopped on NullReferenceException: Object reference not set", StringComparison.Ordinal) && journal.Contains("crash.txt", StringComparison.Ordinal),
                "and the journal says it, names the type and the file (a report starts at the journal)", journal);

            CrashReport.Write(folder, "9.9.9.9", "TestOS 1.0", new InvalidOperationException("second"));
            Program.Check(Directory.GetFiles(folder).Length == 1 && File.ReadAllText(path).Contains("second", StringComparison.Ordinal) && !File.ReadAllText(path).Contains("NullReference", StringComparison.Ordinal),
                "one file, overwritten: the last crash is the one worth reading", "");
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }

        // the process boundary writes through it, and watches the tasks nobody awaited
        string program = File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", "src", "UnityGameTranslator.Manager.Gui", "Program.cs")));
        Program.Check(program.Contains("CrashReport.Write(", StringComparison.Ordinal) && program.Contains("TaskScheduler.UnobservedTaskException", StringComparison.Ordinal),
            "the entry point writes a crash through CrashReport and says the tasks nobody awaited", "");
    }
}
