using System.Diagnostics;
using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>What a pass does before each piece of work (the person's stop, the stage it tells) and the priority it works at; and what a pass announces of the memory it takes.</summary>
internal static class PassGuardChecks
{
    public static void Owing()
    {
        Program.Section("Pass guard: the stop, the stage, the low priority");

        // 🔴 No game running, no memory and no estimate stops a pass or keeps it from starting (none of it was in the prototype, nobody asked for it): the guard knows the person's stop and the stage
        var seen = new List<string>();
        using var stop = new CancellationTokenSource();
        var guard = new PassGuard(stop.Token, seen.Add);
        guard.Check("reading the files");
        Program.Check(seen.SequenceEqual(new[] { "reading the files" }), "each look tells the stage, so a screen can show where the pass is", string.Join(",", seen));

        stop.Cancel();
        bool stopped = false;
        try { guard.Check("a question"); } catch (OperationCanceledException) { stopped = true; }
        Program.Check(stopped && seen.Count == 1, "the person's stop ends the pass at the next piece of work, and the stage is not told for the work that does not happen", seen.Count.ToString());

        var before = Process.GetCurrentProcess().PriorityClass;
        var lowered = PassGuard.Lowered(out var why2);
        using (lowered)
        {
            var during = Process.GetCurrentProcess().PriorityClass;
            Program.Check(why2 is not null || during == ProcessPriorityClass.BelowNormal, "the pass works at low priority, or says the system would not let it", $"{during} / {why2}");
        }
        // macOS and Linux refuse an unprivileged process raising its priority again: then it stays low, and says so — never a throw at the end of a pass
        var after = Process.GetCurrentProcess().PriorityClass;
        Program.Check(after == before || (lowered.StaysLow is not null && after == ProcessPriorityClass.BelowNormal),
            "and the priority is put back when it is done, or the pass says why it stays low", $"{after} / {lowered.StaysLow}");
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

        // the native code of twelve IL2CPP games, read alone (parity-codepeak.ps1, 2026-11-16): bytes of the `GameAssembly` and metadata, and the peak of the heavier reading (the facts)
        var native = new (long Mb, long PeakMb)[] { (77, 812), (45, 616), (62, 631), (52, 561), (39, 558), (112, 1142), (35, 276), (65, 732), (96, 1054), (80, 791), (81, 895), (37, 430) };
        var under = native.Where(n => (PassEstimate.Of(0, 0, n.Mb << 20) >> 20) < n.PeakMb).ToList();
        Program.Check(under.Count == 0, "the announcement for the native code of an IL2CPP game is not under what its reading took, on the twelve games measured", string.Join(", ", under.Select(n => $"{n.Mb} MB")));
    }
}
