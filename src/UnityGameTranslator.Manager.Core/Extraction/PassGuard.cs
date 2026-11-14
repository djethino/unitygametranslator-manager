using System.Diagnostics;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>A pass stopped by its guard, and why: a named outcome, never a failure nobody explains.</summary>
public sealed class PassStopped : Exception
{
    public PassStopped(string stage, string reason) : base($"The pass stopped during {stage}: {reason}") { Stage = stage; Reason = reason; }

    public string Stage { get; }
    public string Reason { get; }
}

/// <summary>
/// WHAT A HEAVY PASS OWES THE MACHINE IT RUNS ON — a pass reads a whole game and may hold gigabytes: it does not start while a game is
/// running (the person is playing, the machine is theirs), it stops when one starts, it works at low priority, and it stops, saying
/// so, when it holds more than the share of the machine's free memory it was given at the start.
///
/// Checked where the work is, never by waiting: the chain calls <see cref="Check"/> between its steps and from the reading of the
/// files (its own progress), so a stop comes at the next piece of work, not at the next tick of a clock.
///
/// 🔴 Written after a measure run while a game was open: a rule kept in a message is a rule forgotten at the next heavy run.
/// What counts as « a game is running » is not decided here: it is given (the Manager's own sweep of the games it knows,
/// <see cref="Detection.RunningGames"/>).
/// </summary>
public sealed class PassGuard
{
    /// <summary>The share of the free memory a pass may hold: three quarters, leaving the rest to the machine and the game a person may start.</summary>
    public const double MemoryShare = 0.75;

    private readonly Func<IReadOnlyCollection<string>> _runningGames;
    private readonly Func<long> _held;

    /// <param name="runningGames">The folders of the games running right now.</param>
    /// <param name="freeMemory">What the machine has free, when the pass starts (<see cref="GameFiles.GameInventory.MemoryLeft"/>).</param>
    /// <param name="held">What the pass holds now; the process's working set when none is given.</param>
    public PassGuard(Func<IReadOnlyCollection<string>> runningGames, long freeMemory, Func<long>? held = null)
    {
        _runningGames = runningGames;
        Ceiling = (long)(freeMemory * MemoryShare);
        _held = held ?? (() => { using var me = Process.GetCurrentProcess(); return me.WorkingSet64; });
    }

    /// <summary>The most the pass may hold, in bytes: said when it is stopped for it.</summary>
    public long Ceiling { get; }

    /// <summary>Why a pass may not start now, or null: a game is running. Said BEFORE the click, where the control is greyed.</summary>
    public string? WhyNotNow()
    {
        var running = _runningGames();
        return running.Count == 0 ? null : $"A game is running ({string.Join(", ", running.Select(Path.GetFileName))}). Close it first: reading a game takes the machine's memory.";
    }

    /// <summary>Stops the pass, saying why, when a game is running or the pass holds more than it may.</summary>
    /// <exception cref="PassStopped">The reason is in the exception.</exception>
    public void Check(string stage)
    {
        if (WhyNotNow() is string game) throw new PassStopped(stage, game);
        long held = _held();
        if (held > Ceiling) throw new PassStopped(stage, $"it holds {held / 1048576:N0} MB, over the {Ceiling / 1048576:N0} MB it may take ({MemoryShare:P0} of the memory free when it started).");
    }

    /// <summary>
    /// Lowers this process's priority for the length of the pass; disposing puts it back. False, with the reason, when the system refuses:
    /// the pass then runs as it is and says so.
    /// </summary>
    public static IDisposable Lowered(out string? refused)
    {
        refused = null;
        using var me = Process.GetCurrentProcess();
        var before = me.PriorityClass;
        try { me.PriorityClass = ProcessPriorityClass.BelowNormal; }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or PlatformNotSupportedException)
        {
            refused = "the system does not let the pass lower its priority: " + ex.Message;
            return new Restore(before, false);
        }
        return new Restore(before, true);
    }

    private sealed class Restore : IDisposable
    {
        private readonly ProcessPriorityClass _before;
        private readonly bool _changed;
        public Restore(ProcessPriorityClass before, bool changed) { _before = before; _changed = changed; }

        public void Dispose()
        {
            if (!_changed) return;
            using var me = Process.GetCurrentProcess();
            me.PriorityClass = _before;
        }
    }
}
