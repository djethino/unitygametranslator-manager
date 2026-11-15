using UnityGameTranslator.Manager.Core.Api;
using UnityGameTranslator.Manager.Core.Diagnostics;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>What a person is told while a pass waits for its server: the fact, with its way out, and how long before the next try (null when only a gesture can go on).</summary>
/// <param name="Fact">The sentence: what is wrong, and what to do about it (<see cref="AiFailure.Sentence"/> with the screen that holds the address and the key).</param>
/// <param name="SecondsLeft">Seconds before the pass tries again by itself; null when it waits for a gesture (a key the server does not accept cannot be mended by waiting).</param>
public sealed record PassAttention(string Fact, int? SecondsLeft);

/// <summary>
/// A PASS THAT CANNOT REACH ITS SERVER WAITS — it does not stop. The question in hand stays the question in hand (nothing is recorded for it, nothing is marked unanswered); the pass tries again
/// every <see cref="Every"/> when the fact can mend by itself (nothing at the address, a server that errs), and goes on at once when the person does something about it (<see cref="RetryNow"/>:
/// the server was started again, the key corrected in Smart defaults). Only Stop ends it: a pass left for the night does not die because the server restarted.
///
/// 🔴 The ONE wait of the pass, and a legitimate one by the rule that nothing waits: a server that is not there is an outside system that sends no signal, so the question is not « which event »
/// but « how often to look » — said on the screen with its countdown, and cut short by a gesture. Twenty seconds is the person's (2026-11-15: « réessayer 20 sec après et mettre un bouton pour
/// relancer tout de suite si l'utilisateur fait une action pour corriger le problème »).
/// </summary>
public sealed class PassWait
{
    /// <summary>How often a pass looks for its server again by itself: the person's own figure (2026-11-15).</summary>
    public static readonly TimeSpan Every = TimeSpan.FromSeconds(20);

    private readonly TimeSpan _every;
    private readonly SemaphoreSlim _go = new(0);
    private DateTime? _since;

    /// <param name="every">How often to look again; <see cref="Every"/> unless a check wants it shorter.</param>
    public PassWait(TimeSpan? every = null) => _every = every ?? Every;

    /// <summary>Told what the pass is waiting for each second, and null when it waits no more: how a screen shows it (called from the pass's thread).</summary>
    public Action<PassAttention?>? Changed { get; set; }

    /// <summary>Whether the pass is waiting now.</summary>
    public bool Waiting => _since is not null;

    /// <summary>Goes on at once: the person did something about it. A press when the pass is not waiting is nothing.</summary>
    public void RetryNow()
    {
        if (Waiting) _go.Release();
    }

    /// <summary>
    /// Waits for the next try, then returns so that the SAME question is asked again. <paramref name="automatic"/>: the pass looks again by itself every <see cref="Every"/>; else it waits for
    /// <see cref="RetryNow"/> alone. The first wait of a run of failures is written to the journal; so is its end (<see cref="Resume"/>).
    /// </summary>
    /// <exception cref="OperationCanceledException">The person's stop.</exception>
    public void Hold(string step, string? model, AiFailure failure, string fact, bool automatic, CancellationToken stop)
    {
        if (_since is null)
        {
            _since = DateTime.UtcNow;
            Journal.Event("SmartPass.Waiting", $"step={step} model={model ?? "none"} | {failure.Account} | {(automatic ? $"asks again every {_every.TotalSeconds:0} s" : "waits for a gesture")} | told to the person: \"{fact}\"");
        }

        var deadline = DateTime.UtcNow + _every;
        while (true)
        {
            stop.ThrowIfCancellationRequested();
            int? left = automatic ? Math.Max(0, (int)Math.Ceiling((deadline - DateTime.UtcNow).TotalSeconds)) : null;
            Changed?.Invoke(new PassAttention(fact, left));
            if (automatic && DateTime.UtcNow >= deadline) return;
            // one second at a time so the countdown moves; the person's gesture, or the stop, ends the slice at once
            if (_go.Wait(TimeSpan.FromSeconds(1) < _every ? TimeSpan.FromSeconds(1) : _every, stop)) return;
        }
    }

    /// <summary>The server answered again: the wait is over, said once to the journal and to the screen.</summary>
    public void Resume(string step)
    {
        if (_since is not { } since) return;
        _since = null;
        while (_go.CurrentCount > 0) _go.Wait(0);
        Journal.Event("SmartPass.Resumed", $"step={step} | the server answered again after {(DateTime.UtcNow - since).TotalSeconds:0} s");
        Changed?.Invoke(null);
    }
}
