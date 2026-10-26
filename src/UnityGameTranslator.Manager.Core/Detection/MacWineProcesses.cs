using UnityGameTranslator.Manager.Core.Model;
using UnityGameTranslator.Manager.Core.Platform;

namespace UnityGameTranslator.Manager.Core.Detection;

/// <summary>
/// 🍎 Which Windows games are running through Wine on a Mac (CrossOver, Whisky, any Wine).
///
/// ⚠ The process of such a game is Wine's own program, outside the game's folder, so the file a
/// process runs from — what macOS answers for every other game — never points at it. Linux reads
/// the files each process has mapped (/proc); macOS has no /proc. What Wine does leave is the game's
/// Windows path on its command line (<c>wine64-preloader C:\…\common\Game\Game.exe</c>), which
/// <c>ps</c> shows for every process of this account.
///
/// A game is recognised by the two last parts of that path — its folder and its executable — read
/// the same whatever the drive letter or the separator: the Windows path Wine was given and the
/// game's folder on disk agree there and nowhere else. Not tested with a real Wine yet (2026-10-26).
/// </summary>
public static class MacWineProcesses
{
    /// <summary>The command lines of this account's processes, read once; empty when `ps` cannot be run (noted by Commands).</summary>
    public static IReadOnlyList<string> CommandLines() =>
        Commands.Output("ps", ["-axww", "-o", "args="], TimeSpan.FromSeconds(5))
            ?.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        ?? [];

    /// <summary>
    /// Whether a command line runs this game's executable — its folder's name and the file's, as the
    /// end of a path. Pure, so the checks can hold it.
    /// </summary>
    public static bool Runs(string commandLine, GameInstall game)
    {
        if (!game.IsWindowsBuild || game.ExecutablePath is not { Length: > 0 } executable) return false;

        var folder = Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetDirectoryName(executable) ?? ""));
        var file = Path.GetFileName(executable);
        if (folder.Length == 0 || file.Length == 0) return false;

        var wanted = "/" + folder + "/" + file;
        var line = commandLine.Replace('\\', '/');

        for (var at = line.IndexOf(wanted, StringComparison.OrdinalIgnoreCase); at >= 0;
             at = line.IndexOf(wanted, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            // The executable's name must end there: "Game.exe" is not "Game.exe.bak".
            var end = at + wanted.Length;
            if (end < line.Length && line[end] is not (' ' or '"' or '\'')) continue;

            if (GivenToWine(line[..at])) return true;
        }
        return false;
    }

    /// <summary>
    /// Whether what comes before the path makes it the program Wine runs, not a word some other
    /// command mentions: Wine named first (wine, wine64-preloader…), or Wine having renamed its process
    /// after the game, so the line starts with the game's Windows path itself (<c>C:/…</c>).
    ///
    /// 🔴 Measured on the macOS VM (2026-10-26): without it, the shell running a script that merely
    /// contained the path was taken for the game — any terminal command naming it would have been.
    /// </summary>
    private static bool GivenToWine(string before)
    {
        if (before.Contains("wine", StringComparison.OrdinalIgnoreCase)) return true;

        var start = before.TrimStart('"', '\'');
        return start.Length >= 3 && char.IsAsciiLetter(start[0]) && start[1] == ':' && start[2] == '/'
               && !start.Contains(".exe", StringComparison.OrdinalIgnoreCase);
    }
}
