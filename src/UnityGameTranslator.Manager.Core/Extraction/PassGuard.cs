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
/// running (the person is playing, the machine is theirs), it does not start when the memory free cannot hold what it announces, it
/// stops when a game starts, it works at low priority, and it says so when it goes well past what it announced.
///
/// Checked where the work is, never by waiting: the chain calls <see cref="Check"/> between its steps, from the reading of the files
/// (its own progress) and before each question it asks (<see cref="PassAsker"/>), so a stop comes at the end of the unit in hand,
/// not at the next tick of a clock; what was answered is in the ledger and a new pass picks up where this one was. A refusal gives its
/// reason and what reopens the button: the game closed, the memory freed (an event, never a delay to wait out).
///
/// 🔴 Written after a measure run while a game was open: a rule kept in a message is a rule forgotten at the next heavy run.
/// What counts as « a game is running » is not decided here: it is given (the Manager's own sweep of the games it knows,
/// <see cref="Detection.RunningGames"/>). What the pass will take is not a number set by hand: <see cref="PassEstimate"/>.
/// </summary>
public sealed class PassGuard
{
    /// <summary>
    /// How far past its announcement a pass may go before it is stopped: twice. The estimate takes the top of eight measured games
    /// (<see cref="PassEstimate"/>), so a pass past twice its estimate is not a heavy game, it is a defect of the estimate or of the reading —
    /// said as one, not stopped as a routine.
    /// </summary>
    public const double Overrun = 2.0;

    private readonly Func<IReadOnlyCollection<string>> _runningGames;
    private readonly long _freeMemory;
    private readonly Func<long> _held;
    private readonly CancellationToken _stop;
    private readonly Action<string>? _seen;

    /// <param name="runningGames">The folders of the games running right now.</param>
    /// <param name="estimate">What the pass announces it will take (<see cref="PassEstimate.Peak"/>).</param>
    /// <param name="freeMemory">What the machine has free now (<see cref="GameFiles.GameInventory.MemoryLeft"/>).</param>
    /// <param name="held">What the pass holds now; the process's working set when none is given.</param>
    /// <param name="stop">The person's stop: a pass is stopped at its next question, never in the middle of one.</param>
    /// <param name="seen">Told the stage each time the guard looks (before each question and each step): how a screen shows where the pass is.</param>
    public PassGuard(Func<IReadOnlyCollection<string>> runningGames, long estimate, long freeMemory, Func<long>? held = null, CancellationToken stop = default, Action<string>? seen = null)
    {
        _stop = stop;
        _seen = seen;
        _runningGames = runningGames;
        Estimate = estimate;
        _freeMemory = freeMemory;
        _held = held ?? (() => { using var me = Process.GetCurrentProcess(); return me.WorkingSet64; });
    }

    /// <summary>What the pass announced it would take, in bytes.</summary>
    public long Estimate { get; }

    /// <summary>
    /// Why a pass may not start now, or null: a game is running, or the memory free is less than the pass announces. Said BEFORE the
    /// click, where the control is greyed, with what reopens it.
    /// </summary>
    public string? WhyNotNow()
    {
        var running = _runningGames();
        if (running.Count > 0)
            return $"A game is running ({string.Join(", ", running.Select(Path.GetFileName))}). Close it first: reading a game takes the machine's memory.";
        if (Estimate > _freeMemory)
            return $"Reading this game takes about {Estimate / 1048576:N0} MB and {_freeMemory / 1048576:N0} MB are free. Close other programs, then try again.";
        return null;
    }

    /// <summary>
    /// Stops the pass, saying why, when a game is running or the pass holds more than <see cref="Overrun"/> times what it announced.
    /// </summary>
    /// <exception cref="PassStopped">The reason is in the exception.</exception>
    public void Check(string stage)
    {
        _stop.ThrowIfCancellationRequested();
        _seen?.Invoke(stage);
        var running = _runningGames();
        if (running.Count > 0)
            throw new PassStopped(stage, $"a game started ({string.Join(", ", running.Select(Path.GetFileName))}). What was answered is kept: a new pass takes up where this one stopped.");
        long held = _held();
        if (held > Estimate * Overrun)
            throw new PassStopped(stage, $"it holds {held / 1048576:N0} MB, more than {Overrun:0} times the {Estimate / 1048576:N0} MB announced: the estimate is wrong for this game, and that is a defect to report.");
    }

    /// <summary>
    /// Lowers this process's priority for the length of the pass; disposing puts it back. When the system refuses, the pass runs as it is
    /// and <paramref name="refused"/> says why.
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

/// <summary>
/// ASKING A MODEL ONLY WHAT THE LEDGER DOES NOT HOLD — the one door a real pass asks its questions through. A question already answered
/// (same step, same model, same level, same instruction) is read from the ledger; any other is checked against the guard, asked, and its
/// answer appended BEFORE it is used. So a pass stopped anywhere, by the guard or by the person, loses nothing: run again with the same
/// pass number it asks exactly the questions it had not yet asked, in the same order, and the ledger ends as an uninterrupted pass's.
/// </summary>
public sealed class PassAsker
{
    private readonly QuestionLedger _ledger;
    private readonly string _step, _model, _effort, _rule;
    private readonly int _pass;
    private readonly PassGuard? _guard;
    private readonly Func<string, string> _ask;
    private readonly Dictionary<string, string> _held = new(StringComparer.Ordinal);

    /// <summary>Told how long each request that really goes to the model takes: the pace the screen's time left is measured from.</summary>
    public PassProgress? Progress { get; init; }

    /// <summary>Whether a reply can be read (<see cref="PassReplies.Why"/>): the reason it cannot, or null. A reply that cannot never enters the ledger and is no answer.</summary>
    public Func<string, string?>? Reads { get; init; }

    /// <param name="rule">The fingerprint of the step's instruction (<see cref="QuestionLedger.RuleOf"/>).</param>
    /// <param name="pass">The pass's number: a pass picked up again keeps it.</param>
    /// <param name="ask">What really asks the model: the question to its answer.</param>
    public PassAsker(QuestionLedger ledger, string step, string model, string effort, string rule, int pass, PassGuard? guard, Func<string, string> ask)
    {
        _ledger = ledger; _step = step; _model = model; _effort = effort; _rule = rule; _pass = pass; _guard = guard; _ask = ask;
        var store = ledger.Store(step, model, effort, rule);
        foreach (var q in store.Questions) _held[q] = store.Get(q);
    }

    /// <summary>The answer already held for a question, or null: nothing is asked, nothing is counted.</summary>
    public string? Peek(string question) => _held.TryGetValue(RecordedAnswers<string>.WithLfLineEnds(question), out var answer) ? answer : null;

    /// <summary>The answer already held for the first question that <paramref name="match"/> accepts, or null: how a term kept from an earlier pass is found whatever its note said then.</summary>
    public string? PeekWhere(Func<string, bool> match)
    {
        foreach (var (question, answer) in _held)
            if (match(question)) return answer;
        return null;
    }

    /// <summary>Questions taken from the ledger.</summary>
    public int Reused { get; private set; }

    /// <summary>Questions put to the model.</summary>
    public int Asked { get; private set; }

    /// <summary>The answer to a question: from the ledger, or from the model once the guard allows it.</summary>
    public string Ask(string question)
    {
        string q = RecordedAnswers<string>.WithLfLineEnds(question);
        if (_held.TryGetValue(q, out var answer)) { Reused++; return answer; }
        _guard?.Check(_step);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        answer = _ask(q);
        Progress?.Sent(clock.Elapsed);
        if (Reads?.Invoke(answer) is { } unreadable)
        {
            PassJournal.Unreadable(_step, _model, _effort, unreadable, answer);
            throw new QuestionNotRecorded(q, "the model's reply", null, 0, unreadable);
        }
        _ledger.Append(new LedgerEntry(_step, _pass, _model, _effort, _rule, q, answer));
        _held[q] = answer;
        Asked++;
        return answer;
    }
}
