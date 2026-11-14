using System.Diagnostics;
using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>What a heavy pass owes the machine: no start while a game runs or the memory cannot hold it, a stop when a game starts, a stop far over what it announced, a lowered priority; and what a stopped pass loses (nothing).</summary>
internal static class PassGuardChecks
{
    public static void Owing()
    {
        Program.Section("Pass guard: what a heavy pass owes the machine");

        var running = new List<string>();
        long held = 100L << 20;
        long estimate = 1L << 30, free = 4L << 30;
        var guard = new PassGuard(() => running, estimate, free, () => held);

        Program.Check(guard.WhyNotNow() is null, "with no game running and memory enough a pass may start", guard.WhyNotNow() ?? "");
        guard.Check("a step");

        var tight = new PassGuard(() => running, estimate, estimate - 1, () => held);
        Program.Check(tight.WhyNotNow() is string few && few.Contains("MB are free") && few.Contains("Close other programs"), "a game that needs more than the memory free is refused before the click, with the reason and what reopens it", tight.WhyNotNow() ?? "");

        running.Add(Path.Combine("E:", "Games", "SomeGame"));
        Program.Check(guard.WhyNotNow() is string why && why.Contains("SomeGame") && why.Contains("Close it first"), "a game running says which, and what to do, before the click", guard.WhyNotNow() ?? "");
        PassStopped? stopped = null;
        try { guard.Check("reading the files"); } catch (PassStopped ex) { stopped = ex; }
        Program.Check(stopped is { Stage: "reading the files" } && stopped.Reason.Contains("SomeGame") && stopped.Reason.Contains("takes up where"), "a game that starts stops the pass at its next piece of work, says where, and that what was answered is kept", stopped?.Message ?? "no stop");
        running.Clear();

        held = estimate * 19 / 10;   // nearly twice what was announced: a heavy game, not a defect
        guard.Check("a heavy but announced step");
        held = estimate * 3;   // three times: a defect
        stopped = null;
        try { guard.Check("the keys"); } catch (PassStopped ex) { stopped = ex; }
        Program.Check(stopped is { Stage: "the keys" } && stopped.Reason.Contains("defect"), "a pass far over what it announced is stopped as a defect of the estimate, not as a routine", stopped?.Message ?? "no stop");

        // the chain stops at its first step when the guard says no — before it reads the record or the game
        running.Add(Path.Combine("E:", "Games", "SomeGame"));
        held = 0;
        bool refused = false;
        try { ColdChain.Run(new ColdChainInput("nowhere", new PrototypeRecord("nowhere"), "G", null, "English", "French", "u", 32768, guard)); }
        catch (PassStopped) { refused = true; }
        Program.Check(refused, "the chain does not start while a game runs", "");
        running.Clear();

        var before = Process.GetCurrentProcess().PriorityClass;
        using (PassGuard.Lowered(out var why2))
        {
            var during = Process.GetCurrentProcess().PriorityClass;
            Program.Check(why2 is not null || during == ProcessPriorityClass.BelowNormal, "the pass works at low priority, or says the system would not let it", $"{during} / {why2}");
        }
        Program.Check(Process.GetCurrentProcess().PriorityClass == before, "and the priority is put back when it is done", Process.GetCurrentProcess().PriorityClass.ToString());
    }

    public static void Announcing()
    {
        Program.Section("Pass estimate: what a pass announces, from the sizes of the files");

        // the measured games: sizes of the data folder and of the assemblies, and the peak of the chain's steps run on them (suivi, 2026-11-14)
        var measured = new (string Game, long DataMb, long AssembliesMb, long PeakMb)[]
        {
            ("small game", 179, 29, 879), ("wild-at-heart", 2602, 21, 859), ("timberborn", 2016, 45, 1615), ("lonestar", 795, 32, 781),
        };
        foreach (var m in measured)
        {
            long announced = PassEstimate.Of(m.DataMb << 20, m.AssembliesMb << 20) >> 20;
            Program.Check(announced >= m.PeakMb, $"{m.Game}: the announcement is not under what the pass took", $"announced {announced} MB, measured {m.PeakMb} MB");
        }
        // the heaviest measured (inventory and units only: 3 527 MB; the code facts come on top: about 25 times 39 MB)
        long heaviest = PassEstimate.Of(7709L << 20, 39L << 20) >> 20;
        Program.Check(heaviest >= 3527 + 39 * 22, "the heaviest game announces at least its measured inventory and the lowest measured share of its code facts", heaviest + " MB");
        Program.Check(PassEstimate.Of(0, 0) == PassEstimate.FloorBytes, "a pass with nothing to read still announces its floor", "");
    }
}
