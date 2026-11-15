namespace UnityGameTranslator.Manager.Core.Diagnostics;

/// <summary>
/// WHAT A PROCESS THAT DIES SAYS, in both places a person looks (user, 2026-11-15, a crash of the window that left <c>crash.txt</c> and NOTHING in <c>manager.log</c>: the journal is where a report starts,
/// and it said nothing of the end of its own run). <c>crash.txt</c> holds the whole exception, one file overwritten (the last crash is the one worth reading); the journal gets one line naming it and what it was.
/// Written through <see cref="Sanitize"/>: both files are meant to be pasted into a public issue.
/// 🔴 It writes; it never swallows. The process still dies: it now says why.
/// </summary>
public static class CrashReport
{
    public const string FileName = "crash.txt";

    /// <summary>Writes <c>crash.txt</c> in <paramref name="folder"/> and one line to the journal; returns the file's path.</summary>
    public static string Write(string folder, string version, string os, object? exception)
    {
        Directory.CreateDirectory(folder);
        string report = $"UnityGameTranslator Manager {version} — {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC\n{os}\n\n{exception}\n";
        string path = Path.Combine(folder, FileName);
        File.WriteAllText(path, Sanitize.Text(report));
        Journal.Event("Crash", Sanitize.Text($"the program stopped on {Said(exception)}. The whole report is in {FileName}."));
        return path;
    }

    /// <summary>The type and the first line of what was thrown, as the journal says it.</summary>
    private static string Said(object? exception)
    {
        if (exception is not Exception thrown) return exception?.ToString()?.Split('\n')[0] ?? "something that is not an exception";
        string first = thrown.Message.Split('\n')[0].TrimEnd('\r', '.');
        return $"{thrown.GetType().Name}: {first}";
    }
}
