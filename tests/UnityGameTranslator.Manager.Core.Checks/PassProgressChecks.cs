using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>
/// Where a pass is: question N of M where the phase knows M, and a time left only from what this run measured, as the most it can take. Nothing is estimated before a question has been sent.
/// </summary>
internal static class PassProgressChecks
{
    private sealed class Door : IAnswers<string>
    {
        public string Get(string question) => question == "none" ? throw new QuestionNotRecorded(question, "nowhere", null, 0, "") : "answer";
    }

    public static void Quiet()
    {
        Program.Section("Progress: a question that receives nothing says so, and the time left stops being said");

        var now = new DateTime(2026, 11, 15, 21, 24, 4, DateTimeKind.Utc);
        var progress = new PassProgress(() => now);
        progress.Begin("formatting", "question", 79);
        for (int i = 0; i < 77; i++) { progress.Sent(TimeSpan.FromSeconds(0.5)); progress.Tick(); }
        Program.Check(progress.Snapshot().SilentFor is null, "nothing is asked: nothing is silent", "");

        progress.Doing("shaping", "m: 22,093 characters received");
        now += TimeSpan.FromMilliseconds(300);
        var quick = progress.Snapshot();
        Program.Check(quick.SilentFor == TimeSpan.FromMilliseconds(300) && quick.LeftWords is not null, "a fragment 0.3 s ago: the pace of the answered questions still holds, and the time left is said", quick.LeftWords ?? "");

        now += TimeSpan.FromMinutes(4);
        var stuck = progress.Snapshot();
        Program.Check(stuck.SilentFor == TimeSpan.FromMinutes(4) + TimeSpan.FromMilliseconds(300) && stuck.LeftWords is null,
            "four minutes without a character: it is said, and « about 2 s left » is no longer said (a question that outlives the whole pace measured is not at that pace)", stuck.LeftWords ?? "(nothing)");

        progress.Doing("shaping", "m: 22,094 characters received");
        Program.Check(progress.Snapshot().SilentFor == TimeSpan.Zero && progress.Snapshot().LeftWords is not null, "a character arrives: the silence begins again and the estimate is back", "");
        progress.Doing(null, null);
        Program.Check(progress.Snapshot().SilentFor is null, "between questions nothing is silent", "");
    }

    /// <summary>A step only read back from kept answers says so, not that it runs again from zero (user, 2026-11-23).</summary>
    public static void ReadBack()
    {
        Program.Section("Progress: a step read back from its kept answers says so");
        var progress = new PassProgress();
        progress.Begin("families", "question", 40);
        for (int i = 0; i < 12; i++) progress.Tick();
        var reading = progress.Snapshot();
        Program.Check(!reading.Asked && SmartCard.Rereading(reading) && SmartCard.CountLine(reading).StartsWith("Already answered: 12 of 40", StringComparison.Ordinal),
            "questions done with nothing sent: « Already answered », never the count of a step that runs", SmartCard.CountLine(reading));
        progress.Sent(TimeSpan.FromSeconds(2)); progress.Tick();
        var asking = progress.Snapshot();
        Program.Check(asking.Asked && !SmartCard.Rereading(asking) && SmartCard.CountLine(asking).StartsWith("13 of 40", StringComparison.Ordinal),
            "once a question goes to the model, the step's ordinary count", SmartCard.CountLine(asking));
        progress.Begin("filter", "place", 10);
        progress.Tick();
        Program.Check(SmartCard.Rereading(progress.Snapshot()), "the next step begins as read back again until it asks", SmartCard.CountLine(progress.Snapshot()));
    }

    public static void Clock()
    {
        Program.Section("Progress: the clock of a pass — started, resumed, ended, this run, in all");
        string folder = Path.Combine(Path.GetTempPath(), "ugt-pass-time-" + Guid.NewGuid().ToString("N"));
        try
        {
            var t0 = new DateTimeOffset(DateTime.Today.AddHours(10));
            var first = PassTimes.Begin(folder, t0);
            string running = PassTimes.Line(first, t0.AddMinutes(10), running: true);
            Program.Check(running == $"Started {PassTimes.At(t0, t0)} · Running for 10 min", "a first run says its start and how long it runs, no total yet", running);
            PassTimes.End(folder, t0.AddMinutes(15));
            string ended = PassTimes.Line(PassTimes.Read(folder)!, t0.AddMinutes(20), running: false);
            Program.Check(ended == $"Started {PassTimes.At(t0, t0)} · Ended {PassTimes.At(t0.AddMinutes(15), t0)} · Total 15 min", "a stopped pass says when it ended and how long it ran", ended);

            // 🔴 a pause is not a new pass: the start stays, the total adds up, the pause is not counted
            var resumed = PassTimes.Begin(folder, t0.AddMinutes(60));
            string again = PassTimes.Line(resumed, t0.AddMinutes(65), running: true);
            Program.Check(again == $"Started {PassTimes.At(t0, t0)} · Resumed {PassTimes.At(t0.AddMinutes(60), t0)} · Running for 5 min · Total 20 min",
                "a run taken up again keeps the pass's start, says when it resumed, and counts both runs, never the pause", again);
            PassTimes.End(folder, t0.AddMinutes(70));
            Program.Check(PassTimes.Read(folder)!.Before == TimeSpan.FromMinutes(25), "the second run joins the total when it ends", PassTimes.Read(folder)!.Before.ToString());
            Program.Check(PassTimes.End(folder, t0.AddMinutes(80)) is null && PassTimes.Read(folder)!.Before == TimeSpan.FromMinutes(25), "an end with no run in hand adds nothing", PassTimes.Read(folder)!.Before.ToString());

            Program.Check(PassTimes.At(t0.AddDays(-1), t0).Contains(' '), "another day is said with its date", PassTimes.At(t0.AddDays(-1), t0));

            // the whole Reset begins the pass again from nothing, and its clock with it
            SmartGameState.DeleteAnswers(folder, SmartOperations.Extraction);
            Program.Check(PassTimes.Read(folder) is null, "deleting every answer deletes the clock: the next run is a new pass", File.Exists(Path.Combine(folder, PassTimes.FileName)) ? "still there" : "");
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    public static void Counting()
    {
        Program.Section("Progress: question N of M, and the most the rest can take");

        var progress = new PassProgress();
        var seen = new List<ProgressSnapshot>();
        progress.Changed = seen.Add;
        progress.Begin("formatting", "unit", 10);
        Program.Check(progress.Snapshot().Words == "unit 1 of 10" && progress.Snapshot().Left is null, "a phase that knows its total says « unit 1 of 10 », and no time left: nothing has been measured", progress.Snapshot().Words);

        for (int i = 0; i < 3; i++) progress.Tick();
        Program.Check(progress.Snapshot().Left is null && progress.Snapshot().Words == "unit 4 of 10", "questions read from the ledger cost nothing and say nothing of the pace: no time left from them", progress.Snapshot().Words);

        progress.Sent(TimeSpan.FromSeconds(2));
        progress.Sent(TimeSpan.FromSeconds(2));
        progress.Tick();
        var snap = progress.Snapshot();
        Program.Check(snap.Left == TimeSpan.FromSeconds(24) && snap.LeftWords == "up to about 24 s left at this model's pace",
            "a question that took 4 s over two requests, six left: at most 24 s, said as the most", snap.LeftWords ?? "(nothing)");

        progress.Begin("holes", "unit");
        progress.Sent(TimeSpan.FromSeconds(1));
        progress.Tick();
        Program.Check(progress.Snapshot().Left is null && progress.Snapshot().Words == "unit 2", "a phase that does not know its total says no total and no time left", progress.Snapshot().Words);
        progress.SetTotal(5);
        Program.Check(progress.Snapshot().Left == TimeSpan.FromSeconds(4), "…until it does: the total arrives and the pace measured so far is used", progress.Snapshot().Words);
        progress.Unit("container");
        Program.Check(progress.Snapshot().Words == "container 1" && progress.Snapshot().Left is null, "a phase that changes what it counts begins again, with no total", progress.Snapshot().Words);

        Program.Check(PassProgress.Duration(TimeSpan.FromSeconds(40)) == "40 s" && PassProgress.Duration(TimeSpan.FromSeconds(371)) == "6 min" && PassProgress.Duration(TimeSpan.FromMinutes(80)) == "1 h 20 min",
            "a time is said as a person reads it", PassProgress.Duration(TimeSpan.FromSeconds(371)));

        // the door counts a question done whatever came of it
        var counted = new CountedAnswers<string>(new Door(), progress, () => progress.Unit("container"));
        progress.Begin("filter", "place", 3);
        counted.Get("a");
        try { counted.Get("none"); } catch (QuestionNotRecorded) { }
        Program.Check(progress.Snapshot().Done == 2 && progress.Snapshot().Unit == "container", "a question nobody could answer counts as done, and the first one moves the count to its own unit", progress.Snapshot().Words);
        Program.Check(seen.Count > 5, "whoever shows it is told at each change", seen.Count.ToString());
    }
}
