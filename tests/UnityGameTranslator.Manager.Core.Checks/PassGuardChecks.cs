using System.Diagnostics;
using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>What a heavy pass owes the machine: no start while a game runs, a stop when one starts, a stop over its share of the memory, a lowered priority.</summary>
internal static class PassGuardChecks
{
    public static void Owing()
    {
        Program.Section("Pass guard: what a heavy pass owes the machine");

        var running = new List<string>();
        long held = 100L << 20;
        var guard = new PassGuard(() => running, 4L << 30, () => held);

        Program.Check(guard.WhyNotNow() is null, "with no game running a pass may start", guard.WhyNotNow() ?? "");
        guard.Check("a step");
        Program.Check(guard.Ceiling == (long)((4L << 30) * PassGuard.MemoryShare), "its share of the memory is taken from what was free when it started, not from a fixed number", guard.Ceiling.ToString());

        running.Add(Path.Combine("E:", "Games", "SomeGame"));
        Program.Check(guard.WhyNotNow() is string why && why.Contains("SomeGame") && why.Contains("Close it first"), "a game running says which, and what to do, before the click", guard.WhyNotNow() ?? "");
        PassStopped? stopped = null;
        try { guard.Check("reading the files"); } catch (PassStopped ex) { stopped = ex; }
        Program.Check(stopped is { Stage: "reading the files" } && stopped.Reason.Contains("SomeGame"), "a game that starts stops the pass at its next piece of work, and says where", stopped?.Message ?? "no stop");
        running.Clear();

        held = guard.Ceiling + 1;
        stopped = null;
        try { guard.Check("the keys"); } catch (PassStopped ex) { stopped = ex; }
        Program.Check(stopped is { Stage: "the keys" } && stopped.Reason.Contains("MB"), "a pass over its share of the memory stops and says how much it holds against how much it may", stopped?.Message ?? "no stop");

        // the chain stops at its first step when the guard says no — before it reads the record or the game
        running.Add(Path.Combine("E:", "Games", "SomeGame"));
        held = 0;
        bool refused = false;
        try { ColdChain.Run(new ColdChainInput("nowhere", new PrototypeRecord("nowhere"), "G", null, "English", "French", "u", 32768, guard)); }
        catch (PassStopped) { refused = true; }
        Program.Check(refused, "the chain does not start while a game runs", "");

        var before = Process.GetCurrentProcess().PriorityClass;
        using (PassGuard.Lowered(out var why2))
        {
            var during = Process.GetCurrentProcess().PriorityClass;
            Program.Check(why2 is not null || during == ProcessPriorityClass.BelowNormal, "the pass works at low priority, or says the system would not let it", $"{during} / {why2}");
        }
        Program.Check(Process.GetCurrentProcess().PriorityClass == before, "and the priority is put back when it is done", Process.GetCurrentProcess().PriorityClass.ToString());
    }
}
