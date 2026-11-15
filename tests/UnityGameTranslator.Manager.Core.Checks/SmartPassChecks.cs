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

    private static SmartPassInputs Ready(string gamePath, IReadOnlyCollection<string>? running = null, long free = 8L << 30, SmartServer? server = null, Func<string, SmartChoice>? choice = null) =>
        new(UnityRuntime.Mono, gamePath, running ?? Array.Empty<string>(), 1L << 30, free, server ?? new SmartServer("http://127.0.0.1:1", null, SmartServerSource.Own),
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

            Program.Check(SmartPassPlan.WhyUnreadable(UnityRuntime.Il2Cpp, game) == "UGT Manager cannot read the texts of IL2CPP games yet." && SmartPassPlan.WhyUnreadable(UnityRuntime.Mono, game) is null
                          && SmartPassPlan.WhyUnreadable(UnityRuntime.Mono, Path.Combine(game, "nowhere")) is not null && SmartPassPlan.WhyUnreadable(UnityRuntime.Unknown, game) is not null,
                "a game built with IL2CPP, one nobody knows how it is built, one with no data folder UGT Manager can read: each is said, in a sentence", "");
            Program.Check(Refusals(Ready(game)).Count == 0, "a game that can be read, a server, a model for every kind and two languages that differ: nothing refuses", "");

            var running = SmartPassPlan.Refusals(Ready(game, new[] { Path.Combine("E:", "Games", "Some") }));
            Program.Check(running.Count == 1 && running[0].Text.StartsWith("A game is running", StringComparison.Ordinal), "a game that is running refuses, and names it", running.FirstOrDefault()?.Text ?? "");
            var memory = SmartPassPlan.Refusals(Ready(game, free: 100L << 20));
            Program.Check(memory.Count == 1 && memory[0].Text.Contains("MB are free", StringComparison.Ordinal) && SmartPassPlan.MemoryLine(3500L << 20, 6000L << 20).StartsWith("About 3", StringComparison.Ordinal) && SmartPassPlan.MemoryLine(3500L << 20, 6000L << 20).Contains("MB free", StringComparison.Ordinal),
                "less memory free than the pass announces refuses, with both figures", memory.FirstOrDefault()?.Text ?? "");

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

    public static void Languages()
    {
        Program.Section("Smart pass: the languages the Manager already knows");

        var game = SmartLanguages.Target("French", "German", "Spanish");
        Program.Check(game is { Code: "fr" } && game.Origin.Contains("Set up", StringComparison.Ordinal), "the game's own translation language comes first, and says it is the one of Set up", game?.Origin ?? "");
        var declared = SmartLanguages.Target(null, "German", "Spanish");
        var defaults = SmartLanguages.Target(null, "auto", "es");
        Program.Check(declared is { Code: "de" } && defaults is { Code: "es" } && defaults.Origin.Contains("Mod defaults", StringComparison.Ordinal) && SmartLanguages.Target(null, null, null) is null,
            "else what was declared for the game, else Mod defaults' (named), and nothing when nobody said", defaults?.Origin ?? "");
        var source = SmartLanguages.Source("English", "Korean", "Japanese");
        var fromFile = SmartLanguages.Source(null, "auto", "Japanese");
        Program.Check(source is { Code: "en" } && fromFile is { Code: "ja" } && fromFile.Origin.Contains("translation file", StringComparison.Ordinal) && SmartLanguages.Source("auto", null, null) is null && SmartLanguages.Source(null, null, null) is null,
            "the language a game is written in comes from its configuration, a declaration, or the translation file it holds; « auto » says nothing and nothing is guessed", fromFile?.Origin ?? "");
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
            SmartPassRequest Request(Func<IReadOnlyCollection<string>> running, string? gamePath = null) =>
                new(gamePath ?? game, "Some", null, "English", "French", folder, probe, new SmartServer("http://127.0.0.1:1", null, SmartServerSource.Own),
                    k => new SmartChoice(new SmartKindChoice { Model = "m" }, SmartChoiceSource.AllActions), running);

            int journaled = StoppedPassJournalChecks.Text().Length;
            var started = SmartPassRunner.Run(Request(() => new[] { Path.Combine("E:", "Games", "Some") }), null, default);
            Program.Check(started.Result is null && started.Said!.StartsWith("A game is running", StringComparison.Ordinal) && silent.Requests == 0 && !Directory.Exists(folder),
                "a game running: the pass does not start, says why, and nothing is written or asked", started.Said ?? "");

            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            var stopped = SmartPassRunner.Run(Request(() => Array.Empty<string>()), null, cancelled.Token);
            Program.Check(stopped.Result is null && stopped.Stopped && stopped.Said!.Contains("You stopped", StringComparison.Ordinal) && silent.Requests == 0,
                "a stop is a stop, said as one: nothing is asked and the answers kept stay for the next pass", stopped.Said ?? "");

            var unreadable = SmartPassRunner.Run(Request(() => Array.Empty<string>(), Path.Combine(game, "nowhere")), null, default);
            Program.Check(unreadable.Result is null && !unreadable.Stopped && unreadable.Said!.Contains("data folder", StringComparison.Ordinal), "a game with no data folder is said, not crashed on", unreadable.Said ?? "");

            // a step is run alone only when the one before it is done: the runner says so before it asks or reads anything
            var tooEarly = SmartPassRunner.Run(Request(() => Array.Empty<string>()) with { Through = "formatting" }, null, default);
            Program.Check(tooEarly.Result is null && tooEarly.Said == "Run Text filter first." && silent.Requests == 0,
                "a step whose previous step is not done is not run: the runner says which to run first, and asks nothing", tooEarly.Said ?? "");

            // 🔴 none of those stops is silent: each one is a line of the journal, with the fact the person read
            string written = StoppedPassJournalChecks.Text().Substring(journaled);
            Program.Check(written.Contains("did not start | A game is running", StringComparison.Ordinal) && written.Contains("stopped by the person", StringComparison.Ordinal)
                          && written.Contains("did not start | no data folder", StringComparison.Ordinal) && written.Contains("is not ready | Run Text filter first.", StringComparison.Ordinal),
                "each stop of a pass that is not a question (a game running, the person's stop, no data folder, a step not ready) is written to the journal, with its fact", written);
        }
        finally { foreach (var f in new[] { game, folder }) if (Directory.Exists(f)) Directory.Delete(f, true); }
    }

    /// <summary>
    /// 🔴 A start that is greyed for a game that runs is drawn again when that game closes: the Smart page answers to EVERY running game (the guard refuses while any plays), but the sweep only
    /// redrew the card of the selected one, so « A game is running (Other) » stayed on screen after Other had closed and Continue stayed greyed for a reason that was gone. The window is not built
    /// here: the check reads the sweep's source for the one call that closes the gap.
    /// </summary>
    public static void StartFollowsRunningGames()
    {
        Program.Section("Smart pass: its Start follows the games that run");

        string window = Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", "src", "UnityGameTranslator.Manager.Gui", "MainWindow.axaml.cs");
        string source = File.Exists(window) ? File.ReadAllText(window) : "";
        int at = source.IndexOf("Task LookForRunningGamesAsync", StringComparison.Ordinal);
        int end = at < 0 ? -1 : source.IndexOf("private async Task", at + 10, StringComparison.Ordinal);
        string sweep = at < 0 ? "" : source.Substring(at, (end < 0 ? source.Length : end) - at);
        Program.Check(at >= 0 && sweep.Contains("_gameTab == GameTab.Smart", StringComparison.Ordinal) && sweep.Contains("RedrawSmart(", StringComparison.Ordinal),
            "when the games that run change, the sweep draws the Smart page again, whichever game it shows", at < 0 ? "the sweep was not found" : "");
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
