using System.Diagnostics;
using UnityGameTranslator.Manager.Core.Diagnostics;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// WHERE A PASS LOOKS BEFORE EACH PIECE OF WORK: the person's stop, and the stage it tells the screen. Checked where the work is, never by waiting: the chain calls <see cref="Check"/> between its
/// steps, from the reading of the files (its own progress) and before each question it asks (<see cref="PassAsker"/>), so a stop comes at the end of the unit in hand; what was answered is in the
/// ledger and a new pass picks up where this one was.
///
/// 🔴 It used to refuse a start while a game ran or the memory free was under an estimate, to stop a pass when a game started and when it held twice its estimate. None of it was in the prototype
/// that measured the chain for a month, and nobody asked for it for the pass (2026-11-15): the pass works at low priority (<see cref="Lowered"/>) and says what it takes (<see cref="PassEstimate"/>),
/// and that is all.
/// 🔴 What the person then asked for, 2026-11-15 (« pourquoi tu m'as empêché de charger mon modèle »): a game that runs pauses the pass at its next REQUEST and the pass lets its own model go. That is not here, it is where a request leaves
/// (<see cref="PassModel.GameRunning"/>): this guard looks between pieces of work, the reading of files included, which asks nothing of the server.
/// </summary>
public sealed class PassGuard
{
    private readonly CancellationToken _stop;
    private readonly Action<string>? _seen;

    /// <param name="stop">The person's stop: a pass is stopped at its next question, never in the middle of one.</param>
    /// <param name="seen">Told the stage each time the guard looks (before each question and each step): how a screen shows where the pass is.</param>
    public PassGuard(CancellationToken stop = default, Action<string>? seen = null)
    {
        _stop = stop;
        _seen = seen;
    }

    /// <summary>Looks before a piece of work: stops the pass when the person asked to, and tells the stage.</summary>
    /// <exception cref="OperationCanceledException">The person's stop.</exception>
    public void Check(string stage)
    {
        _stop.ThrowIfCancellationRequested();
        _seen?.Invoke(stage);
    }

    /// <summary>
    /// Lowers this process's priority for the length of the pass; disposing puts it back. When the system refuses, the pass runs as it is
    /// and <paramref name="refused"/> says why (also in the journal).
    /// </summary>
    public static LowPriority Lowered(out string? refused)
    {
        refused = null;
        using var me = Process.GetCurrentProcess();
        var before = me.PriorityClass;
        try { me.PriorityClass = ProcessPriorityClass.BelowNormal; }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or PlatformNotSupportedException)
        {
            refused = "the system does not let the pass lower its priority: " + ex.Message;
            Journal.Note("PassGuard.Lowered", refused);
            return new LowPriority(before, false);
        }
        return new LowPriority(before, true);
    }

    /// <summary>
    /// The pass's low priority, put back when disposed. ⚠ On macOS and Linux an unprivileged process may lower its priority (raise its nice
    /// value) but never raise it again: putting it back is refused (EACCES, measured on the macOS VM 2026-12-07), and the Manager then stays at
    /// low priority until it closes — which only yields to other programs. <see cref="StaysLow"/> says so, and the journal too.
    /// </summary>
    public sealed class LowPriority : IDisposable
    {
        private readonly ProcessPriorityClass _before;
        private readonly bool _changed;
        internal LowPriority(ProcessPriorityClass before, bool changed) { _before = before; _changed = changed; }

        /// <summary>Why the priority could not be put back, or null: it was, or it was never lowered.</summary>
        public string? StaysLow { get; private set; }

        public void Dispose()
        {
            if (!_changed) return;
            using var me = Process.GetCurrentProcess();
            try { me.PriorityClass = _before; }
            catch (System.ComponentModel.Win32Exception ex)
            {
                StaysLow = "the system does not let the Manager raise its priority again; it stays low until the Manager closes: " + ex.Message;
                Journal.Note("PassGuard.Lowered", StaysLow);
            }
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
        var left = ledger.Store(QuestionLedger.LeftOf(step), model, effort, rule);
        foreach (var q in left.Questions) _left[q] = left.Get(q);
    }

    // the questions the model could not answer, kept as an answer is (QuestionLedger.LeftOf): not asked again until the person asks them again
    private readonly Dictionary<string, string> _left = new(StringComparer.Ordinal);

    /// <summary>Questions the model could not answer in an earlier run, met again and not asked (the person's « Ask again » clears them).</summary>
    public int LeftBefore { get; private set; }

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
        // a question that did not fit in the window is said so again: the caller asks it in parts, as it did when it was cut
        if (_left.TryGetValue(q, out var why)) { LeftBefore++; throw new QuestionNotRecorded(q, why, final: true) { DidNotFit = why.StartsWith(Api.AiFailure.DidNotFit, StringComparison.Ordinal) }; }
        _guard?.Check(_step);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        // 🔴 The model reads the question AS IT WAS WRITTEN: the ledger alone keeps it with LF (one question, however a file was checked out). A list sent with other line ends than the ones
        // its answers were measured with is answered differently on the places a model hesitates over (QuestionLines).
        try { answer = _ask(question); }
        catch (QuestionNotRecorded failed) when (failed.Final) { Keep(q, failed.Reason); throw; }
        Progress?.Sent(clock.Elapsed);
        if (Reads?.Invoke(answer) is { } unreadable)
        {
            PassJournal.Unreadable(_step, _model, _effort, unreadable, answer);
            Keep(q, unreadable);
            throw new QuestionNotRecorded(q, "the model's reply", null, 0, unreadable, final: true);
        }
        _ledger.Append(new LedgerEntry(_step, _pass, _model, _effort, _rule, q, answer));
        _held[q] = answer;
        Asked++;
        return answer;
    }

    /// <summary>A question the model could not answer, kept with why: a later pass meets it and does not ask it again.</summary>
    private void Keep(string question, string reason)
    {
        string why = reason.Split('\n')[0];
        _ledger.Append(new LedgerEntry(QuestionLedger.LeftOf(_step), _pass, _model, _effort, _rule, question, why));
        _left[question] = why;
    }
}
