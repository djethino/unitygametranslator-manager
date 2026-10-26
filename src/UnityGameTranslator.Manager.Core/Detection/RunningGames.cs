using System.Diagnostics;
using UnityGameTranslator.Manager.Core.Model;

namespace UnityGameTranslator.Manager.Core.Detection;

/// <summary>
/// Which of these games are running right now, from ONE look at the machine.
///
/// ⚠ Why this exists next to IPlatform.IsGameRunning rather than instead of it: that one answers
/// for a single game and, to do it, opens the main module of every process on the machine. Asking
/// it fifty-three times, every few seconds, would be a couple of thousand handle opens for a badge
/// on a list. It stays where it is — the install and uninstall engines ask about one game, once,
/// at the moment it matters, and there precision beats speed.
///
/// This one is the opposite trade. It is meant to run while somebody watches a window, so it is
/// built to cost almost nothing:
///
/// · one enumeration of the processes, which needs no handle at all — the name is free;
/// · the names are matched against the executables we already know the games have;
/// · only for the few that match is a path resolved, which is the part that costs.
///
/// So a machine with three hundred processes and fifty games opens a handle for the one or two
/// processes that could possibly be a game.
///
/// 🔸 What it cannot see: a game running as another user or elevated, where the path cannot be
/// read. It answers "not running" there, and the install engine's own check — which fails loudly
/// rather than quietly — is what catches that case.
/// </summary>
public sealed class RunningGames
{
    private readonly HashSet<string> _running;

    private RunningGames(HashSet<string> running) => _running = running;

    /// <summary>Nothing running: what a sweep that could not be taken should look like.</summary>
    public static RunningGames None { get; } = new(new HashSet<string>(StringComparer.OrdinalIgnoreCase));

    /// <summary>Game folders currently holding a running process.</summary>
    public IReadOnlyCollection<string> Paths => _running;

    public bool IsRunning(GameInstall game) => _running.Contains(game.Path);

    public bool IsRunning(string gamePath) => _running.Contains(gamePath);

    /// <summary>
    /// This sweep, with games being started counted as running (<see cref="LaunchWatch"/>): every
    /// guard on "is it running" then holds from the click, not from the process appearing.
    /// </summary>
    public RunningGames With(IEnumerable<string> gamePaths)
    {
        var running = new HashSet<string>(_running, StringComparer.OrdinalIgnoreCase);
        foreach (var path in gamePaths) running.Add(path);
        return new RunningGames(running);
    }

    /// <summary>True when this sweep says something different from that one.</summary>
    public bool Differs(RunningGames other) => !_running.SetEquals(other._running);

    public static RunningGames Sweep(IEnumerable<GameInstall> games)
    {
        var running = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        games = games as IReadOnlyCollection<GameInstall> ?? games.ToList();

        // 🍎 A Windows game through Wine on a Mac runs Wine's program, named nothing like the game:
        // read from the command lines instead, once for all of them (MacWineProcesses).
        if (OperatingSystem.IsMacOS() && games.Where(g => g.IsWindowsBuild).ToList() is { Count: > 0 } throughWine)
        {
            var lines = MacWineProcesses.CommandLines();
            foreach (var game in throughWine)
                if (lines.Any(line => MacWineProcesses.Runs(line, game))) running.Add(game.Path);
        }

        // What a process would have to be called to be one of these games, and which games that
        // name could belong to. Two games can carry the same executable name — a repack and an
        // original, say — so the value is a list.
        var byName = new Dictionary<string, List<GameInstall>>(StringComparer.OrdinalIgnoreCase);
        var onLinux = OperatingSystem.IsLinux();

        void Index(string name, GameInstall game)
        {
            if (name.Length == 0) return;
            if (!byName.TryGetValue(name, out var list)) byName[name] = list = [];
            if (!list.Contains(game)) list.Add(game);
        }

        foreach (var game in games)
        {
            if (game.ExecutablePath is not { Length: > 0 } executable) continue;

            // macOS: the process carries the name of the binary inside the bundle, which its
            // Info.plist chooses — TapNinja.app runs "Tap Ninja" (MacBundle).
            if (MacBundle.IsBundleName(executable))
            {
                if (MacBundle.ExecutableName(executable) is { } binary) Index(binary, game);
                continue;
            }

            Index(Path.GetFileNameWithoutExtension(executable), game);

            // ⚠ Linux keeps 15 bytes of a process name: a long executable name is only ever seen
            // cut, and neither the full name nor its stem would match (see LinuxGameProcess).
            if (onLinux) Index(LinuxGameProcess.CommOf(Path.GetFileName(executable)), game);
        }

        if (byName.Count == 0) return running.Count == 0 ? None : new RunningGames(running);

        Process[] processes;
        try
        {
            processes = Process.GetProcesses();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException
                                       or PlatformNotSupportedException)
        {
            // No list of processes: no game is seen running, so writes are not refused on that
            // ground — which makes the failure worth saying.
            Faults.Say("RunningGames.GetProcesses", ex);
            return running.Count == 0 ? None : new RunningGames(running);
        }

        foreach (var process in processes)
        {
            try
            {
                // As given, then without its extension: on Linux a process keeps it — "Game.x86_64",
                // or "Game.ugt" behind UGT Manager's start file (NativeLaunch) — and the kernel
                // cuts the name at 15 characters, which a stem survives better than a full name.
                if (!byName.TryGetValue(process.ProcessName, out var candidates)
                    && !byName.TryGetValue(Path.GetFileNameWithoutExtension(process.ProcessName), out candidates))
                    continue;

                // Only now is a handle opened, and only for a process whose name says it might be
                // one of these games.
                //
                // 🔴 Not MainModule on Linux: for a Proton or Wine game it is Wine's loader, outside
                // the game's folder, and the game was never seen running. /proc answers for both
                // kinds of game there (LinuxGameProcess).
                if (onLinux)
                {
                    foreach (var game in candidates)
                    {
                        if (LinuxGameProcess.Holds(process.Id, LinuxGameProcess.RootOf(game.Path))) running.Add(game.Path);
                    }
                    continue;
                }

                var file = process.MainModule?.FileName;
                if (file is null) continue;

                foreach (var game in candidates)
                {
                    if (IsInside(game.Path, file)) running.Add(game.Path);
                }
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                // Access denied (a process of another account, or elevated), or one that ended
                // between the enumeration and the question. A game's name matched here, so the one
                // left unverified is named.
                Journal.Note("RunningGames", $"'{process.ProcessName}' matched a game's name but could not be asked where it runs from ({ex.GetType().Name})");
            }
            finally
            {
                process.Dispose();
            }
        }

        return new RunningGames(running);
    }

    private static bool IsInside(string folder, string file)
    {
        try
        {
            // macOS reports a process's file with every link resolved (/tmp as /private/tmp,
            // measured 2026-10-26): the folder is compared the same way there.
            var root = OperatingSystem.IsMacOS() ? RealPath.Of(folder) : Path.GetFullPath(folder);
            if (!root.EndsWith(Path.DirectorySeparatorChar)) root += Path.DirectorySeparatorChar;

            return Path.GetFullPath(file).StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            // A path the system will not resolve is not one a running game lives under.
            Journal.Note("RunningGames.IsInside", $"{Sanitize.Path(file)}: not a resolvable path ({ex.GetType().Name})");
            return false;
        }
    }
}
