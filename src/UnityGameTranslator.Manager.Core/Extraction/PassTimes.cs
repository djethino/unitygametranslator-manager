using System.Globalization;
using System.Text.Json;
using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Diagnostics;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// When a game's pass began, when its last run began and ended, and how long it has run in all.
/// </summary>
/// <param name="Started">The first run since the answers were last deleted (a whole Reset): the start of THIS pass.</param>
/// <param name="Before">How long the runs that ended took together, the one in hand not counted.</param>
/// <param name="RunStarted">When the last run began (the one in hand while it runs).</param>
/// <param name="Ended">When the last run ended; null while it runs, or when it never said (the Manager was closed under it: that run is not counted, its length is not known).</param>
public sealed record PassTime(DateTimeOffset Started, TimeSpan Before, DateTimeOffset RunStarted, DateTimeOffset? Ended)
{
    /// <summary>Whether a run came before the last one: the last one took the pass up again.</summary>
    public bool Resumed => RunStarted > Started;
}

/// <summary>
/// THE CLOCK OF A PASS, kept beside its answers (user, 2026-11-23: « les heures de début/reprise, fin et temps depuis le début de la passe et temps total »,
/// in addition to the estimate of what is left). A pause and a resume are one pass: the start stays, the time adds up. Only the act that deletes every
/// answer (<see cref="SmartGameState.DeleteAnswers"/>) starts it again from nothing — a step's own Reset leaves the pass and its time.
/// </summary>
public static class PassTimes
{
    public const string FileName = "pass-time.json";

    public static PassTime? Read(string folder)
    {
        string path = Path.Combine(folder, FileName);
        if (!File.Exists(path)) return null;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
            var root = doc.RootElement;
            DateTimeOffset? ended = root.TryGetProperty("ended", out var e) && e.ValueKind == JsonValueKind.String ? e.GetDateTimeOffset() : null;
            return new PassTime(root.GetProperty("started").GetDateTimeOffset(), TimeSpan.FromSeconds(root.GetProperty("seconds").GetDouble()), root.GetProperty("runStarted").GetDateTimeOffset(), ended);
        }
        catch (Exception ex) when (Reading.Failed(ex) || ex is KeyNotFoundException or FormatException)
        {
            // a clock that cannot be read is no clock: the card shows no time, and the next run starts it again
            Faults.Say("PassTimes.Read", ex, Path.GetFileName(folder));
            return null;
        }
    }

    /// <summary>A run begins: the pass's start is kept, or set now when there is none.</summary>
    public static PassTime Begin(string folder, DateTimeOffset now)
    {
        var before = Read(folder);
        var time = before is null ? new PassTime(now, TimeSpan.Zero, now, null) : before with { RunStarted = now, Ended = null };
        Write(folder, time);
        return time;
    }

    /// <summary>The run in hand ends: its length joins the total.</summary>
    public static PassTime? End(string folder, DateTimeOffset now)
    {
        if (Read(folder) is not { Ended: null } running) return null;
        var time = running with { Before = running.Before + (now - running.RunStarted), Ended = now };
        Write(folder, time);
        return time;
    }

    public static void Delete(string folder)
    {
        string path = Path.Combine(folder, FileName);
        if (File.Exists(path)) File.Delete(path);
    }

    private static void Write(string folder, PassTime time)
    {
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, FileName), temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(new { started = time.Started, seconds = Math.Round(time.Before.TotalSeconds, 1), runStarted = time.RunStarted, ended = time.Ended },
            new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>
    /// The clock as the card says it, on one line:
    /// running — « Started 14:02 · Running for 12 min », and once taken up again « Started Nov 22 14:02 · Resumed 15:30 · Running for 12 min · Total 1 h 40 min »;
    /// stopped — « Started 14:02 · Ended 16:10 · Total 1 h 52 min ». The total is the time the pass RAN, pauses left out.
    /// </summary>
    public static string Line(PassTime time, DateTimeOffset now, bool running)
    {
        var parts = new List<string> { "Started " + At(time.Started, now) };
        if (running)
        {
            if (time.Resumed) parts.Add("Resumed " + At(time.RunStarted, now));
            parts.Add("Running for " + PassProgress.Duration(now - time.RunStarted));
            if (time.Resumed) parts.Add("Total " + PassProgress.Duration(time.Before + (now - time.RunStarted)));
        }
        else
        {
            if (time.Ended is { } ended) parts.Add("Ended " + At(ended, now));
            if (time.Before > TimeSpan.Zero) parts.Add("Total " + PassProgress.Duration(time.Before));
        }

        return string.Join(" · ", parts);
    }

    /// <summary>« 14:02 » today, « Nov 22 14:02 » another day: the hour as a clock shows it, in the computer's own time.</summary>
    public static string At(DateTimeOffset at, DateTimeOffset now)
    {
        var local = at.ToLocalTime();
        return local.Date == now.ToLocalTime().Date ? local.ToString("HH:mm", CultureInfo.InvariantCulture) : local.ToString("MMM d HH:mm", CultureInfo.InvariantCulture);
    }
}
