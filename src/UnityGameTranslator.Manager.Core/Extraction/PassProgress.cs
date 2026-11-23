using System.Globalization;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>Where a pass is, at one moment: the phase, the unit counted, how many are done, how many there are when that is known, and the longest the rest can take when it can be said.</summary>
/// <param name="Unit">What is counted: « question », « place », « container », « unit », « text ».</param>
/// <param name="Total">How many there are; null when the phase cannot say before it has run (the families' maximum is a total: « at most »).</param>
/// <param name="Left">At most how long is left at the pace measured in THIS run; null until a question has been sent and answered, and whenever the total is not known.</param>
/// <param name="Stage">The step of the ledger being asked now (`routing`, `shaping-transforms`…), or null between questions.</param>
/// <param name="Task">What the model is doing for it, as the person reads it: « Waiting for the model m… », « 1,204 characters received », « Asking again (2 of 2)… »; null when nothing is asked.</param>
/// <param name="Unanswered">How many questions have no answer so far in this run.</param>
/// <param name="Part">The part of the step in hand, when the step is made of several (the checks of step 6: « texts in capitals »); null otherwise.</param>
/// <param name="Time">The clock of the pass (its start, this run's start, the time it ran before), once the run has begun.</param>
/// <param name="SilentFor">How long since the model last said anything for the task in hand (a fragment, or the question sent); null when nothing is asked. No fragment arriving IS the sign of a question that is not being answered: it is said as the fact it is, and the screen reads it again every second.</param>
public sealed record ProgressSnapshot(string? Phase, string Unit, int Done, int? Total, TimeSpan? Left, string? Stage = null, string? Task = null, int Unanswered = 0, TimeSpan? SilentFor = null, string? Part = null, bool Asked = false, PassTime? Time = null)
{
    /// <summary>« question 12 of 80 », « text 1,204 of 8,376 », « place 40 »: what is done so far, as the person reads it.</summary>
    public string Words => Total is { } total ? $"{Unit} {Math.Min(Done + 1, total):N0} of {total:N0}" : $"{Unit} {Done + 1:N0}";

    /// <summary>« up to about 6 min left at this model's pace »; null when nothing measured can be said.</summary>
    public string? LeftWords => Left is { } left ? "up to about " + PassProgress.Duration(left) + " left at this model's pace" : null;
}

/// <summary>
/// WHERE A PASS IS, as the screen shows it: the phase in hand and its question N of M. M is said only where the phase knows it before it runs (a question per place, per unit, per text; the
/// families' maximum); the time left is said only from a MEASURE of this run — the time the questions really sent took (the ones read from the ledger cost nothing) times the questions that
/// remain — and is therefore the most the rest can take, never a figure invented. Updated from the pass's own thread; whoever reads it is told through <see cref="Changed"/>.
/// </summary>
public sealed class PassProgress
{
    private readonly object _lock = new();
    private string? _phase;
    private string _unit = "";
    private int _done, _sentQuestions;
    private int? _total;
    private TimeSpan _sentTime, _pending;
    private string? _stage, _task, _part;
    private int _unanswered;
    private bool _asked;   // a question of this phase went to the model (Doing, Sent): until then, every one done was read back
    private DateTime _taskAt;
    private PassTime? _time;
    private readonly Func<DateTime> _now;

    /// <param name="now">The clock; the checks hold it still.</param>
    public PassProgress(Func<DateTime>? now = null) => _now = now ?? (() => DateTime.UtcNow);

    /// <summary>The step being asked, and what the model is doing for it, said by the pass as it goes.</summary>
    public void Doing(string? stage, string? task)
    {
        lock (_lock) { _stage = stage; _task = task; _taskAt = _now(); if (task is not null) _asked = true; }
        Changed?.Invoke(Snapshot());
    }

    /// <summary>The run began: the clock of its pass, said with every picture from now on.</summary>
    public void Clock(PassTime time)
    {
        lock (_lock) { _time = time; }
        Changed?.Invoke(Snapshot());
    }

    /// <summary>How many questions have no answer so far in this run.</summary>
    public void Unanswered(int count)
    {
        lock (_lock) { if (_unanswered == count) return; _unanswered = count; }
        Changed?.Invoke(Snapshot());
    }

    /// <summary>Called, from the pass's thread, whenever the picture changes.</summary>
    public Action<ProgressSnapshot>? Changed { get; set; }

    /// <summary>A phase begins: its unit, and its total when it is known.</summary>
    public void Begin(string phase, string unit, int? total = null)
    {
        lock (_lock) { _phase = phase; _unit = unit; _total = total; _done = 0; _sentQuestions = 0; _sentTime = TimeSpan.Zero; _pending = TimeSpan.Zero; _part = null; _asked = false; }
        Changed?.Invoke(Snapshot());
    }

    /// <summary>A part of the step in hand begins (a check of step 6): its name, and its count from zero.</summary>
    public void Part(string part)
    {
        lock (_lock) { _part = part; _done = 0; _total = null; _sentQuestions = 0; _sentTime = TimeSpan.Zero; _pending = TimeSpan.Zero; }
        Changed?.Invoke(Snapshot());
    }

    /// <summary>The unit of the phase changes (the selection of a phase that routed places): the count begins again, and its total is not known.</summary>
    public void Unit(string unit)
    {
        lock (_lock) { _unit = unit; _total = null; _done = 0; }
        Changed?.Invoke(Snapshot());
    }

    /// <summary>The total becomes known (the families' maximum is announced before the first question).</summary>
    public void SetTotal(int total)
    {
        lock (_lock) { _total = total; }
        Changed?.Invoke(Snapshot());
    }

    /// <summary>A request really went to the model and came back, in this long.</summary>
    public void Sent(TimeSpan took)
    {
        lock (_lock) { _pending += took; _asked = true; }
        Changed?.Invoke(Snapshot());
    }

    /// <summary>One question of the phase is done, asked or read from the ledger.</summary>
    public void Tick()
    {
        lock (_lock)
        {
            _done++;
            if (_pending > TimeSpan.Zero) { _sentQuestions++; _sentTime += _pending; _pending = TimeSpan.Zero; }
        }

        Changed?.Invoke(Snapshot());
    }

    public ProgressSnapshot Snapshot()
    {
        lock (_lock)
        {
            TimeSpan? left = _total is { } total && _sentQuestions > 0 && total > _done ? TimeSpan.FromTicks(_sentTime.Ticks / _sentQuestions * (total - _done)) : null;
            TimeSpan? silent = _task is not null ? _now() - _taskAt : null;
            // 🔴 the pace measured is the pace of questions that were ANSWERED: a question in hand that has been silent for longer than a whole question took at that pace is not at that pace, and the time left cannot be said
            if (left is not null && silent is { } quiet && quiet > TimeSpan.FromTicks(_sentTime.Ticks / _sentQuestions)) left = null;
            // a question really went to the model in this phase (or is out now): until then every one done was READ from the kept answers
            return new ProgressSnapshot(_phase, _unit, _done, _total, left, _stage, _task, _unanswered, silent, _part, _asked, _time);
        }
    }

    /// <summary>A length of time as a person reads it: « 40 s », « 6 min », « 1 h 20 min ».</summary>
    public static string Duration(TimeSpan span)
    {
        if (span < TimeSpan.FromMinutes(1)) return Math.Max(1, (int)Math.Round(span.TotalSeconds)).ToString(CultureInfo.InvariantCulture) + " s";
        if (span < TimeSpan.FromHours(1)) return ((int)Math.Round(span.TotalMinutes)).ToString(CultureInfo.InvariantCulture) + " min";
        int minutes = (int)Math.Round(span.TotalMinutes);
        return $"{minutes / 60} h {minutes % 60} min";
    }
}

/// <summary>An answers door that counts each question of its phase as it is done (asked or read), so the screen can say question N of M.</summary>
public sealed class CountedAnswers<T> : IAnswers<T>
{
    private readonly IAnswers<T> _inner;
    private readonly PassProgress? _progress;
    private readonly Action? _first;
    private bool _begun;

    /// <param name="first">Done once, before the first question: the phase's count moves to another unit.</param>
    public CountedAnswers(IAnswers<T> inner, PassProgress? progress, Action? first = null) { _inner = inner; _progress = progress; _first = first; }

    public T Get(string question)
    {
        if (!_begun) { _begun = true; _first?.Invoke(); }
        try { return _inner.Get(question); }
        finally { _progress?.Tick(); }
    }
}
