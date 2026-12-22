using System.Net;
using System.Runtime.CompilerServices;
using UnityGameTranslator.Manager.Core.Api;
using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.Model;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>What a pass needs before it starts, how it ends when it cannot go on, and that no check or bench can reach a real server.</summary>
internal static class SmartPassChecks
{
    private sealed class Silent : HttpMessageHandler
    {
        public int Requests;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
        }
    }

    private static SmartPassInputs Ready(string gamePath, long free = 8L << 30, SmartServer? server = null, Func<string, SmartChoice>? choice = null) =>
        new(UnityRuntime.Mono, gamePath, 1L << 30, free, server ?? new SmartServer("http://127.0.0.1:1", null, SmartServerSource.Own),
            choice ?? (k => new SmartChoice(new SmartKindChoice { Model = "m" }, SmartChoiceSource.SmartDefaults)), "English", "French");

    private static string Here([CallerFilePath] string path = "") => path;

    /// <summary>`new AiServerProbe()` however it is written: with its namespace, with spaces, with the type left to the target (`new()` is caught by the field it fills only when it names the type).</summary>
    private static readonly System.Text.RegularExpressions.Regex BareProbe = new(@"new\s+(?:[A-Za-z_][\w]*\.)*AiServerProbe\s*\(\s*\)", System.Text.RegularExpressions.RegexOptions.Compiled);

    public static void Planning()
    {
        Program.Section("Smart pass: what it needs before it starts");

        string game = Path.Combine(Path.GetTempPath(), "ugt-check-smartpass-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(game, "Some_Data"));
            File.WriteAllText(Path.Combine(game, "Some_Data", "globalgamemanagers"), "");

            Program.Check(SmartPassPlan.WhyUnreadable(UnityRuntime.Il2Cpp, game) is null && SmartPassPlan.WhyUnreadable(UnityRuntime.Mono, game) is null
                          && SmartPassPlan.WhyUnreadable(UnityRuntime.Il2Cpp, Path.Combine(game, "nowhere")) is not null
                          && SmartPassPlan.WhyUnreadable(UnityRuntime.Mono, Path.Combine(game, "nowhere")) is not null && SmartPassPlan.WhyUnreadable(UnityRuntime.Unknown, game) is not null,
                "a game built with Mono or IL2CPP is read; one nobody knows how it is built, one with no data folder UGT Manager can read: each is said, in a sentence", "");
            // a game that keeps everything in one `data.unity3d` (no `globalgamemanagers`) is found, as the prototype finds it; a data folder with neither is not
            string packed = Path.Combine(game, "packed");
            Directory.CreateDirectory(Path.Combine(packed, "Pack_Data"));
            File.WriteAllText(Path.Combine(packed, "Pack_Data", "data.unity3d"), "");
            string empty = Path.Combine(game, "empty");
            Directory.CreateDirectory(Path.Combine(empty, "Nothing_Data"));
            Program.Check(SmartPassPlan.DataFolder(packed) == Path.Combine(packed, "Pack_Data") && SmartPassPlan.DataFolder(game) == Path.Combine(game, "Some_Data") && SmartPassPlan.DataFolder(empty) is null,
                "a data folder with a `data.unity3d` and no `globalgamemanagers` is the game's, one holding neither is not", SmartPassPlan.DataFolder(packed) ?? "(none)");
            // a macOS game keeps its data in its bundle; its IL2CPP code, like a Linux game's, is a binary no reader reads: refused before the pass, not in the middle of it
            string mac = Path.Combine(game, "mac"), bundle = Path.Combine(mac, "Some Game.app"), macData = Path.Combine(bundle, "Contents", "Resources", "Data");
            Directory.CreateDirectory(macData);
            File.WriteAllText(Path.Combine(macData, "globalgamemanagers"), "");
            Program.Check(SmartPassPlan.DataFolder(mac) == macData && SmartPassPlan.WhyUnreadable(UnityRuntime.Mono, mac) is null, "a macOS Mono game is read from its bundle", SmartPassPlan.DataFolder(mac) ?? "(none)");
            Directory.CreateDirectory(Path.Combine(bundle, "Contents", "Frameworks"));
            File.WriteAllText(Path.Combine(bundle, "Contents", "Frameworks", "GameAssembly.dylib"), "");
            string linux = Path.Combine(game, "linux");
            Directory.CreateDirectory(Path.Combine(linux, "Some_Data"));
            File.WriteAllText(Path.Combine(linux, "Some_Data", "globalgamemanagers"), "");
            File.WriteAllText(Path.Combine(linux, "GameAssembly.so"), "");
            Program.Check(SmartPassPlan.WhyUnreadable(UnityRuntime.Il2Cpp, mac) is { } macWhy && macWhy.Contains("macOS", StringComparison.Ordinal) && SmartPassPlan.WhyUnreadable(UnityRuntime.Il2Cpp, linux) == macWhy,
                "a macOS or Linux IL2CPP game is refused before anything starts", SmartPassPlan.WhyUnreadable(UnityRuntime.Il2Cpp, linux) ?? "(read)");
            Program.Check(Refusals(Ready(game)).Count == 0, "a game that can be read, a server, a model for every kind and two languages that differ: nothing refuses", "");

            // 🔴 neither a game that runs nor little memory free keeps a pass from starting (none of it was in the prototype, nobody asked for it): the memory is told, never a reason to grey the button
            long left = UnityGameTranslator.Manager.Core.GameFiles.GameInventory.MemoryFree();
            var gc = GC.GetGCMemoryInfo();
            Program.Check(left > 0 && Math.Abs(left - (gc.TotalAvailableMemoryBytes - gc.MemoryLoadBytes)) < gc.TotalAvailableMemoryBytes / 20,
                "the memory said free is what the machine holds less what EVERYTHING running holds (the runtime's own load figure), never the machine's total less this program's heap", $"{left >> 20} MB free of {gc.TotalAvailableMemoryBytes >> 20}, load {gc.MemoryLoadBytes >> 20}");
            long budget = UnityGameTranslator.Manager.Core.GameFiles.GameInventory.MemoryLeft();
            Program.Check(Math.Abs(budget - (gc.TotalAvailableMemoryBytes - GC.GetTotalMemory(false))) < gc.TotalAvailableMemoryBytes / 100,
                "the budget the game's files are read within is still what it was: the machine's allowance less this program's heap (not the free figure said to a person)", $"{budget >> 20} MB");
            Program.Check(Refusals(Ready(game, free: 100L << 20)).Count == 0 && SmartPassPlan.MemoryLine(3500L << 20, 6000L << 20).StartsWith("It needs about 3", StringComparison.Ordinal) && SmartPassPlan.MemoryLine(3500L << 20, 6000L << 20).Contains("MB are free", StringComparison.Ordinal) && SmartPassPlan.MemoryLine(1L << 30, 2L << 30).Contains("estimated", StringComparison.Ordinal),
                "little memory free refuses nothing; the pass says what it announces and what is free", "");

            var noServer = SmartPassPlan.Refusals(Ready(game, server: new SmartServer(null, null, SmartServerSource.NotSet)));
            Program.Check(noServer.Count == 1 && noServer[0].WayOut == SmartWayOut.OpenModDefaults, "no server refuses, and the way out is Mod defaults", noServer.FirstOrDefault()?.Text ?? "");
            var unset = SmartPassPlan.Refusals(Ready(game, choice: k => k is "routing" or "holes" ? new SmartChoice(null, SmartChoiceSource.NotSet) : new SmartChoice(new SmartKindChoice { Model = "m" }, SmartChoiceSource.AllActions)));
            Program.Check(unset.Count == 1 && unset[0].WayOut == SmartWayOut.OpenSmartDefaults && unset[0].Text == "No model is chosen for Language detection, Placeholders.",
                "the kinds with no model are named by the words a person reads, and the way out is Smart defaults", unset.FirstOrDefault()?.Text ?? "");

            var languages = SmartPassPlan.Refusals(Ready(game) with { From = null }).Concat(SmartPassPlan.Refusals(Ready(game) with { Into = "english" })).ToList();
            Program.Check(languages.Count == 2 && languages[0].Text.Contains("written in", StringComparison.Ordinal) && languages[1].Text.Contains("same", StringComparison.Ordinal), "a language not chosen, or both the same, refuses", string.Join(" | ", languages.Select(r => r.Text)));
            Program.Check(SmartPassPlan.NotDoneYet.All(l => l.EndsWith('.') && !l.Contains("below", StringComparison.OrdinalIgnoreCase)) && SmartPassPlan.NotDoneYet.Count > 0, "what a pass does not do is said in sentences, none pointing at a place on the screen", "");
        }
        finally { if (Directory.Exists(game)) Directory.Delete(game, true); }
    }

    private static IReadOnlyList<SmartRefusal> Refusals(SmartPassInputs inputs) => SmartPassPlan.Refusals(inputs);

    public static void Running()
    {
        Program.Section("Smart pass: how it ends when it cannot go on");

        string game = Path.Combine(Path.GetTempPath(), "ugt-check-smartrun-" + Guid.NewGuid().ToString("N"));
        string folder = Path.Combine(Path.GetTempPath(), "ugt-check-smartfolder-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(game, "Some_Data"));
            File.WriteAllText(Path.Combine(game, "Some_Data", "globalgamemanagers"), "");
            var silent = new Silent();
            var probe = new AiServerProbe(new HttpClient(silent, false), () => new HttpClient(silent, false));
            SmartPassRequest Request(string? gamePath = null) =>
                new(gamePath ?? game, "Some", null, "English", "French", folder, probe, new SmartServer("http://127.0.0.1:1", null, SmartServerSource.Own),
                    k => new SmartChoice(new SmartKindChoice { Model = "m" }, SmartChoiceSource.AllActions));

            int journaled = StoppedPassJournalChecks.Text().Length;
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            var stopped = SmartPassRunner.Run(Request(), null, cancelled.Token);
            Program.Check(stopped.Result is null && stopped.Stopped && stopped.Said!.StartsWith("Paused.", StringComparison.Ordinal) && silent.Requests == 0,
                "a stop is a stop, said as one: nothing is asked and the answers kept stay for the next pass", stopped.Said ?? "");

            var unreadable = SmartPassRunner.Run(Request(Path.Combine(game, "nowhere")), null, default);
            Program.Check(unreadable.Result is null && !unreadable.Stopped && unreadable.Said!.Contains("data folder", StringComparison.Ordinal), "a game with no data folder is said, not crashed on", unreadable.Said ?? "");

            // a step is run alone only when the one before it is done: the runner says so before it asks or reads anything
            var tooEarly = SmartPassRunner.Run(Request() with { Through = "formatting" }, null, default);
            Program.Check(tooEarly.Result is null && tooEarly.Said == "Run Text filter first." && silent.Requests == 0,
                "a step whose previous step is not done is not run: the runner says which to run first, and asks nothing", tooEarly.Said ?? "");

            // 🔴 none of those stops is silent: each one is a line of the journal, with the fact the person read
            string written = StoppedPassJournalChecks.Text().Substring(journaled);
            Program.Check(written.Contains("stopped by the person", StringComparison.Ordinal)
                          && written.Contains("did not start | no data folder", StringComparison.Ordinal) && written.Contains("is not ready | Run Text filter first.", StringComparison.Ordinal),
                "each stop of a pass that is not a question (the person's stop, no data folder, a step not ready) is written to the journal, with its fact", written);
        }
        finally { foreach (var f in new[] { game, folder }) if (Directory.Exists(f)) Directory.Delete(f, true); }
    }

    /// <summary>
    /// 🔴 THE GUARANTEE that nothing a check or a bench runs reaches a real server: the screen is the only place that builds an AiServerProbe with its own network. Every source file of the
    /// checks, and of the bench tools beside them, is read for the parameterless constructor; the tools do not use the probe at all.
    /// </summary>
    public static void NoRealServer()
    {
        Program.Section("Smart pass: nothing a check or a bench runs can reach a real server");

        string checks = Path.GetDirectoryName(Here())!;
        var roots = new List<string> { checks };
        string bench = Path.GetFullPath(Path.Combine(checks, "..", "..", "..", "banc-unity", "tools"));
        if (Directory.Exists(bench)) roots.Add(bench);

        var offenders = roots.SelectMany(r => Directory.EnumerateFiles(r, "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
            .Where(f => !string.Equals(Path.GetFileName(f), "SmartPassChecks.cs", StringComparison.Ordinal))
            .Where(f => BareProbe.IsMatch(File.ReadAllText(f)))
            .Select(Path.GetFileName).ToList();
        Program.Check(offenders.Count == 0, "no check and no bench builds an AI server probe with a network of its own", string.Join(", ", offenders));
        Program.Check(Directory.Exists(bench) ? Directory.EnumerateFiles(bench, "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar))
                          .All(f => !File.ReadAllText(f).Contains("SmartPassRunner", StringComparison.Ordinal) && !File.ReadAllText(f).Contains("PassModel", StringComparison.Ordinal)) : true,
            "and no bench tool calls the pass runner or the model's door", "");
    }
}
