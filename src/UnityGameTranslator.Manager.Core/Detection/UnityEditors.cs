using System.Text.Json;

namespace UnityGameTranslator.Manager.Core.Detection;

/// <summary>
/// The Unity editors installed on this computer — the most trustworthy local source of both things a
/// stripped game can lack (user's judgement, 2026-09-21): the .NET class libraries of every system,
/// and the Windows player's engine modules.
///
/// ⚠ Found where the Hub installs them — its default folder, and the one the person moved it to
/// (the Hub writes that path to `secondaryInstallPath.json`, as a JSON string).
///
/// ⚠ On Windows they sit under Program Files, which a game cannot write to without being run as an
/// administrator; on Linux the Hub puts them in the person's own folder. The .NET libraries carry
/// no signature, so that difference is the whole of what makes a copy trustworthy on each system.
/// </summary>
public static class UnityEditors
{
    /// <summary>Each installed editor's version and its root folder (the one holding `Editor/`, or `Unity.app` on macOS).</summary>
    public static IEnumerable<(UnityVersion Version, string Root)> Installed()
    {
        foreach (var hub in HubEditorFolders())
        {
            if (!Directory.Exists(hub)) continue;

            IEnumerable<string> editors;
            try { editors = Directory.EnumerateDirectories(hub).ToList(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Faults.Say("UnityEditors.Installed", e, Sanitize.Path(hub));
                continue;
            }

            foreach (var editor in editors)
            {
                if (UnityVersions.Parse(Path.GetFileName(editor)) is { } version && Directory.Exists(DataOf(editor)))
                    yield return (version, editor);
            }
        }
    }

    /// <summary>
    /// Where an editor keeps its own files: `Editor/Data` on Windows and Linux, inside the
    /// application bundle on macOS (`Unity.app/Contents`).
    /// </summary>
    private static string DataOf(string root) =>
        OperatingSystem.IsMacOS() ? Path.Combine(root, "Unity.app", "Contents") : Path.Combine(root, "Editor", "Data");

    /// <summary>An editor's .NET profile folder (`…/MonoBleedingEdge/lib/mono/unityjit-win32`), or null when it has none.</summary>
    public static string? ClassLibraries(string root, string profile)
    {
        var folder = Path.Combine(DataOf(root), "MonoBleedingEdge", "lib", "mono", profile);
        return File.Exists(Path.Combine(folder, "mscorlib.dll")) ? folder : null;
    }

    /// <summary>
    /// A playback engine's folder, matched without regard to case (Linux editors spell it their own
    /// way). On macOS the engines sit beside the bundle, not inside it.
    /// </summary>
    public static string? PlaybackEngine(string root, string name)
    {
        var engines = OperatingSystem.IsMacOS()
            ? Path.Combine(root, "PlaybackEngines")
            : Path.Combine(DataOf(root), "PlaybackEngines");
        if (!Directory.Exists(engines)) return null;

        try
        {
            return Directory.EnumerateDirectories(engines)
                            .FirstOrDefault(d => Path.GetFileName(d).Equals(name, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Faults.Say("UnityEditors.PlaybackEngine", e, Sanitize.Path(engines));
            return null;
        }
    }

    private static IEnumerable<string> HubEditorFolders()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        if (OperatingSystem.IsWindows())
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Unity", "Hub", "Editor");
        else if (OperatingSystem.IsMacOS())
            yield return Path.Combine("/Applications", "Unity", "Hub", "Editor");
        else
            yield return Path.Combine(home, "Unity", "Hub", "Editor");

        var settings = OperatingSystem.IsWindows()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "UnityHub", "secondaryInstallPath.json")
            : OperatingSystem.IsMacOS()
                ? Path.Combine(home, "Library", "Application Support", "UnityHub", "secondaryInstallPath.json")
                : Path.Combine(home, ".config", "UnityHub", "secondaryInstallPath.json");

        string? secondary = null;
        try
        {
            if (File.Exists(settings)) secondary = JsonSerializer.Deserialize<string>(File.ReadAllText(settings));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            // The Hub's own file, in a state this tool did not produce: its moved folder is then
            // not searched. Nothing is refused on that — the default folder still is, and the card
            // lists what was found. Said.
            Faults.Say("UnityEditors Hub settings", e, Sanitize.Path(settings));
        }

        if (!string.IsNullOrWhiteSpace(secondary)) yield return secondary;
    }
}
