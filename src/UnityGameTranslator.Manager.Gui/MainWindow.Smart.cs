using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Api;
using UnityGameTranslator.Manager.Core.Detection;
using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.Install;
using UnityGameTranslator.Manager.Core.Model;
using UnityGameTranslator.Manager.Core.Settings;
using static UnityGameTranslator.Manager.Gui.Ui;

namespace UnityGameTranslator.Manager.Gui;

/// <summary>
/// The Smart tab: a translation prepared for a game WITHOUT playing it — its files read, an AI asked, a file left. One tab, a suite of steps whose only
/// point of departure that changes is where it starts from; every question is kept, so a pass stopped anywhere is taken up again where it stopped.
///
/// 🔴 It says, where the eye lands before the click, what the pass does, what it does not do yet, what it needs and what it asks of the machine —
/// and the Start button that cannot start is greyed with the reason beside it, never found out by clicking (ux-rules, « jamais d'impasse »).
/// 🔴 Nothing a person chooses here is written until `Apply (N)` (manager-ui.md §1): the checkbox, the models, the two languages are held for the session.
/// 🔴 A pass asks a REAL model. Only this screen builds the probe it asks through; no check and no bench may (SmartPassChecks refuses it).
/// Plan and decisions: analyse/smart-suivi-manager.md.
/// </summary>
public partial class MainWindow
{
    /// <summary>What a person chose on a game's Smart tab and has not applied: held for the session, dropped when it equals what is decided.</summary>
    private sealed class SmartHeld
    {
        public bool? UseDefaults;
        public SmartKindChoice? OwnAll;
        public Dictionary<string, SmartKindChoice>? Own;
        /// <summary>This game's tuning as changed on screen and not applied; <see cref="OwnTuningHeld"/> says whether one is held (null is a value: as measured).</summary>
        public SmartTuning? OwnTuning;
        public bool OwnTuningHeld;
        public IReadOnlyList<string> Models = Array.Empty<string>();
        /// <summary>Which of <see cref="Models"/> are decision models; null until the server was read.</summary>
        public DecisionModels? Decision;
        public string ModelsSaid = "";

        /// <summary>The option of the optimization (translate the keys captured with no translation) as ticked and not yet made real by a start: held for the session, dropped when it equals what the pass was started with.</summary>
        public bool? TranslateCaptured;
    }

    /// <summary>Which operation of the Smart tab is shown: where the person is, a place in this card and no choice to validate (it is not kept past the game).</summary>
    private enum SmartPart { Extraction, Optimization }

    private SmartPart _smartPart = SmartPart.Extraction;

    /// <summary>A pass of one game: running, or finished with what it said.</summary>
    private sealed class SmartRun
    {
        /// <summary>The operation this run belongs to, and the game: a window with an extraction and an optimization to take up again must know which is which.</summary>
        public SmartOperation Operation = SmartOperations.Extraction;
        public string GamePath = "";

        public CancellationTokenSource Stop = new();

        /// <summary>Cancelled the moment a game is seen starting while this pass runs: the question in flight is cut, the model let go (<see cref="SmartPassRequest.GameStop"/>). Another act than the person's Pause: it says which.</summary>
        public CancellationTokenSource GameStop = new();

        /// <summary>The step in hand the page was last drawn for (null: the files are being read): what <see cref="SmartCard.StepMoved"/> compares the progress with.</summary>
        public string? DrawnPhase;

        /// <summary>What the head of the card does with each change of the pass's progress (null when it shows none), and the step the page was last brought into view for: once per step, never at every fragment.</summary>
        public Action<ProgressSnapshot>? ShowHead;
        public string? BroughtPhase;
        public bool Running;
        public SmartPassOutcome? Outcome;

        /// <summary>The step this run was started for (a step's own Start): null for the whole chain.</summary>
        public string? Through;

        /// <summary>Said under the head while this run goes: it is the pass that took itself up again because the game it was paused for was closed. Null for a run a person started.</summary>
        public string? ResumedNote;

        /// <summary>Set the moment the window decides this paused pass goes on by itself: a second look at the same closed game must not start it twice.</summary>
        public bool Resuming;

        /// <summary>Where the pass is inside a phase, the task in hand and what has no answer so far, and what the page showing it does with each change; coalesced.</summary>
        public PassProgress Pass = new();
        public ProgressSnapshot? Snap;
        public Action<ProgressSnapshot>? ShowSnap;
        public bool SnapPosted;

        /// <summary>What the pass waits with when its server is not there, and what it is waiting for now (null: nothing); the page showing it writes it in the place of the task.</summary>
        public PassWait Wait = new();
        public PassAttention? Attention;
        public Action<PassAttention?>? ShowAttention;
    }

    private readonly Dictionary<string, SmartHeld> _smartHeld = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, SmartRun> _smartRuns = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Each game's action tests (<see cref="SmartActionTest.ForEachKind"/>), kept across the drawings of its Smart tab so a test that runs survives a redraw; and
    /// the block drawn last for it, which the tests read their choices from. Their own probe: the passes' one reports their failures.
    /// </summary>
    private readonly Dictionary<string, SmartActionTests> _smartTests = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, SmartChoicesBlock> _smartBlocks = new(StringComparer.OrdinalIgnoreCase);
    private readonly AiServerProbe _smartTestProbe = new();

    /// <summary>Why no Smart test may start now: the server is shared with a pass of any game, and a game running (which pauses a pass) gets it to itself.</summary>
    private string? SmartTestsNotNow() =>
        _smartRuns.Values.Any(r => r.Running) ? "A Smart pass is running." : RunningGameNameNow() is { } game ? SmartCard.GameRunningReason(game) : null;

    private SmartActionTests SmartTestsFor(string path)
    {
        if (_smartTests.TryGetValue(path, out var tests)) return tests;
        tests = SmartActionTest.ForEachKind(
            () => SmartServers.For(_settings.Current.Smart, _settings.Current.AiUrl, _settings.Current.AiApiKey),
            kind => _smartBlocks.TryGetValue(path, out var shown) ? shown.Resolve(kind) : new SmartChoice(null, SmartChoiceSource.NotSet),
            _smartTestProbe,
            UnityGameTranslator.Common.Languages.NameOf(_settings.ResolveTargetLanguage()) ?? _settings.ResolveTargetLanguage(),
            // the server is shared: a pass of any game, or a game running (which pauses a pass), keeps a test from loading its model over theirs
            SmartTestsNotNow);
        _smartTests[path] = tests;
        return tests;
    }
    private readonly Dictionary<string, long> _smartEstimates = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The probe a pass asks through: this screen is the only place that gives it a network of its own.</summary>
    private readonly AiServerProbe _smartProbe = new();

    private SmartHeld HeldSmart(string gamePath) =>
        _smartHeld.TryGetValue(gamePath, out var held) ? held : _smartHeld[gamePath] = new SmartHeld();

    // ── What is decided, and what is held on top of it ───────────────────────────────────────

    private bool SmartUsesDefaults(string path, GamePreference decided) => HeldSmart(path).UseDefaults ?? decided.UseSmartDefaults ?? true;

    private SmartKindChoice? SmartOwnAll(string path, GamePreference decided) => HeldSmart(path).OwnAll ?? decided.SmartOwnAll;

    private IReadOnlyDictionary<string, SmartKindChoice> SmartOwn(string path, GamePreference decided) =>
        HeldSmart(path).Own ?? decided.SmartOwn ?? new Dictionary<string, SmartKindChoice>(StringComparer.Ordinal);

    private SmartTuning? SmartOwnTuning(string path, GamePreference decided) => HeldSmart(path) is { OwnTuningHeld: true } h ? h.OwnTuning : decided.SmartOwnTuning;

    /// <summary>How a line is asked in this game's passes: the tuning on screen (Smart defaults's, or this game's), with what the game's own config says it is about and whether it skips lines in another language.</summary>
    private LineSettings SmartLinesOf(GameReport report, GamePreference decided)
    {
        string path = report.Game.Path;
        var ai = GameConfigWriter.ReadAi(path, InstalledDescriptor(report));
        return SmartResolver.TuningFor(_settings.Current.Smart, SmartUsesDefaults(path, decided), SmartOwnTuning(path, decided)).Lines(ai.GameContext, ai.StrictSourceLanguage);
    }

    /// <summary>The model chosen for a kind in this game, from what is on screen: the defaults, or this game's own choices.</summary>
    private SmartChoice SmartChoiceOf(string path, GamePreference decided, string kind) =>
        SmartResolver.For(kind, _settings.Current.Smart, SmartUsesDefaults(path, decided), SmartOwn(path, decided), SmartOwnAll(path, decided));

    /// <summary>How many things differ from what is decided: the checkbox, this game's All actions, each kind of its own — the number `Apply (N)` shows.</summary>
    private int SmartPending(string path, GamePreference decided)
    {
        int n = 0;
        if (SmartUsesDefaults(path, decided) != (decided.UseSmartDefaults ?? true)) n++;
        n += SmartKindChoice.AllChanges(SmartOwnAll(path, decided), decided.SmartOwnAll);
        if (!SmartTuning.Same(SmartOwnTuning(path, decided), decided.SmartOwnTuning)) n++;
        var shown = SmartOwn(path, decided);
        var saved = decided.SmartOwn ?? new Dictionary<string, SmartKindChoice>(StringComparer.Ordinal);
        foreach (var kind in SmartKinds.All)
            if (!SmartKindChoice.Same(shown.GetValueOrDefault(kind.Id), saved.GetValueOrDefault(kind.Id))) n++;
        return n;
    }

    // ── The page ─────────────────────────────────────────────────────────────────────────────

    /// <summary>The key a run is kept under: the game's path for the extraction (as it always was), the path and the operation for another.</summary>
    private static string RunKey(string gamePath, SmartOperation operation) => operation == SmartOperations.Extraction ? gamePath : gamePath + "|" + operation.Id;

    private SmartRun? RunOf(string gamePath, SmartOperation operation) => _smartRuns.TryGetValue(RunKey(gamePath, operation), out var run) ? run : null;

    /// <summary>
    /// The Smart tab: what is set ONCE for a game (its two languages, the AI) and then an operation, chosen on a rail: the extraction (a translation made from the game's files) or the optimization (the one the game already
    /// has, made better). The top is shared: it is the same AI, the same languages, whichever operation is shown.
    /// </summary>
    private IEnumerable<Control> GameSmartPage(GameReport report)
    {
        string path = report.Game.Path;
        var held = HeldSmart(path);
        var decided = _preferences.Read(path);

        // what is set once: both operations read it
        yield return Card("Languages", null, LanguagesBlock(report));
        yield return Card("AI", null, SmartAiBlock(report, decided, held));
        yield return SmartPartRail(report);

        var controls = _smartPart == SmartPart.Optimization ? OptimizationPart(report, decided, held) : ExtractionPart(report, decided, held);
        foreach (var control in controls) yield return control;
    }

    /// <summary>The rail of the operations: the same tabs as the card's own, one level down (<see cref="TabRail"/>). A click shows the other operation where the reader is, and nothing is written.</summary>
    private Control SmartPartRail(GameReport report) =>
        TabRail(new (string Label, bool Selected, Action Click)[]
        {
            ("Extraction", _smartPart == SmartPart.Extraction, () => ShowSmartPart(report, SmartPart.Extraction)),
            ("Optimization", _smartPart == SmartPart.Optimization, () => ShowSmartPart(report, SmartPart.Optimization)),
        }, margin: new Avalonia.Thickness(0, 4, 0, 0));

    private void ShowSmartPart(GameReport report, SmartPart part)
    {
        if (_smartPart == part) return;
        _smartPart = part;
        RedrawSmart(report);
    }

    /// <summary>The extraction: a translation prepared for a game WITHOUT playing it, from its files.</summary>
    private IEnumerable<Control> ExtractionPart(GameReport report, GamePreference decided, SmartHeld held)
    {
        string path = report.Game.Path;
        var operation = SmartOperations.Extraction;
        string folder = SmartGameState.Folder(_platform, path, operation);
        var state = SmartGameState.Read(folder, operation);
        var run = RunOf(path, operation);
        bool running = run is { Running: true };
        string? unreadable = SmartPassPlan.WhyUnreadable(report.Game.Runtime, path);

        var what = new StackPanel { Spacing = 6 };
        what.Children.Add(Intro("Prepares a translation of this game without playing it. It reads the game's files, asks an AI, and leaves a translation file."));
        what.Children.Add(Note("Nothing is written in the game until you apply the file."));
        yield return Card("Extraction", null, what);

        if (unreadable is not null)
        {
            yield return Callout(unreadable, Tone.Warning);
            if (state.Answers > 0) yield return Card(AnswersBlock(report, state, folder, running, withDelete: true));
            yield break;
        }

        // what a pass leaves out, said here, where the eye is before the click
        var notYet = new StackPanel { Spacing = 4 };
        foreach (var line in SmartPassPlan.NotDoneYet) notYet.Children.Add(Note(line));
        yield return Card("Limits", "The file is a first draft. Read it before you publish it.", notYet);

        // how the pass starts, said before the act, on a game that already has a translation
        if (StartChoiceBlock(report, running) is { } startChoice) yield return Card("Start", null, startChoice);

        yield return Card("Smart pass", null, PassCard(report, decided, held, state, run, folder, operation));

        if (SmartGameState.TranslationLines(folder) > 0 && !running) yield return Card("Translation", null, ResultBlock(report, state, folder, operation));
    }

    /// <summary>The optimization: the translation the game already has, made better — its terms, its checks, the sentences that repeat, its links. Nothing is asked of a model for a line that is translated.</summary>
    private IEnumerable<Control> OptimizationPart(GameReport report, GamePreference decided, SmartHeld held)
    {
        string path = report.Game.Path;
        var operation = SmartOperations.Optimization;
        string folder = SmartGameState.Folder(_platform, path, operation);
        var state = SmartGameState.Read(folder, operation);
        var run = RunOf(path, operation);
        bool running = run is { Running: true };

        var what = new StackPanel { Spacing = 6 };
        what.Children.Add(Intro("Makes this game's translation better. It finds the terms and the sentences that repeat, checks the lines and links them to the terms."));
        what.Children.Add(Note("Validated lines are the reference. When they translate the same thing in two ways, the way most of them use is kept, the others are changed to match, and they stay validated. Anything else a check finds in a validated line is listed under To review. Nothing is written in the game until you apply the file."));
        yield return Card("Optimization", null, what);

        if (CapturedKeysBlock(report, folder, running) is { } captured) yield return Card("Captured texts", null, captured);

        yield return Card("Optimization pass", null, PassCard(report, decided, held, state, run, folder, operation));

        if (SmartGameState.TranslationLines(folder, OptimizationFiles.PassFile) > 0 && !running) yield return Card("Translation", null, ResultBlock(report, state, folder, operation));
    }

    // ── The optimization's one option ────────────────────────────────────────────────────────

    private OptimizationRead? _optimizationRead;
    private string? _optimizationReadOf;
    private long _optimizationStamp;

    /// <summary>
    /// The game's translation file, read as the optimization's entry. Remembered against the file's stamp: the card is redrawn at every gesture, and a file of a big game is not read for each. Null when the game has none.
    /// </summary>
    private OptimizationRead? OptimizationReadOf(GameReport report)
    {
        string? file = report.LocalTranslation?.Path;
        if (file is null || !File.Exists(file)) return null;
        long stamp = File.GetLastWriteTimeUtc(file).Ticks ^ new FileInfo(file).Length;
        if (_optimizationRead is not null && string.Equals(_optimizationReadOf, file, StringComparison.OrdinalIgnoreCase) && _optimizationStamp == stamp) return _optimizationRead;
        _optimizationRead = OptimizationFile.ReadPath(file);
        _optimizationReadOf = file;
        _optimizationStamp = stamp;
        return _optimizationRead;
    }

    /// <summary>Whether the keys captured with no translation are translated: what is ticked now (held for the session), else what the pass was started with.</summary>
    private bool TranslateCapturedNow(string path, string folder) => HeldSmart(path).TranslateCaptured ?? OptimizationFiles.RecordedOptions(folder).TranslateCaptured;

    /// <summary>
    /// The one option of the optimization, shown ONLY when the file has keys captured with no translation. 🔴 Not written until the pass starts (manager-ui.md §1): it is held for the session, dropped when it equals what the pass was
    /// started with, and the start records it beside the pass (<see cref="OptimizationFiles.Begin"/>).
    /// </summary>
    private Control? CapturedKeysBlock(GameReport report, string folder, bool running)
    {
        if (OptimizationReadOf(report)?.Input is not { } input) return null;
        // the box only when there is something to tick (user, 2026-11-23); with none, the card says so and where the texts come from, so the option is never a mystery
        if (input.WithoutValue.Count == 0)
            return Note("This game's translation has no text without a translation. UGT Mod collects them when \"Collect texts without translating them\" is on (Manual Mode). When there are some, this card offers to translate them.");
        string path = report.Game.Path;
        var recorded = OptimizationFiles.RecordedOptions(folder);
        var panel = new StackPanel { Spacing = 6 };
        var tick = new CheckBox
        {
            Content = $"Translate the {Composition.Amount(input.WithoutValue.Count, "text", "texts")} with no translation", FontSize = 12, IsChecked = TranslateCapturedNow(path, folder), IsEnabled = !running,
        };
        if (running) ToolTip.SetTip(tick, "A pass is running. Pause it first.");
        tick.IsCheckedChanged += (_, _) =>
        {
            bool now = tick.IsChecked == true;
            // held only while it differs from what the pass was started with: going back to it is no change
            HeldSmart(path).TranslateCaptured = now == recorded.TranslateCaptured ? null : now;
            RedrawSmart(report);
        };
        panel.Children.Add(tick);
        panel.Children.Add(Note("These are texts the game showed that were never translated. Off, they are left as they are."));
        if (CapturedReached(folder) && TranslateCapturedNow(path, folder) != recorded.TranslateCaptured)
            panel.Children.Add(Note("This pass was started the other way. Changing it runs Captured texts again. The answers kept stay.", Tone.Warning));
        return panel;
    }

    /// <summary>Whether the optimization of this folder has gone as far as the captured keys: another choice of the option then asks for that step again.</summary>
    private static bool CapturedReached(string folder) => PhaseStore.Read(folder).ContainsKey(OptimizationPhases.Captured);

    // ── Languages ────────────────────────────────────────────────────────────────────────────

    /// <summary>The two languages the pass will use: what Set up shows for this game, pending choices included (<see cref="LanguagesOfGame"/>) — never a value of the pass's own.</summary>
    private (string? From, string? Into) SmartLanguagesOf(GameReport report)
    {
        var standing = LanguagesOfGame(report, _preferences.Read(report.Game.Path));
        return (standing.Source, standing.Target);
    }

    /// <summary>
    /// The two languages, as Set up shows and changes them: the SAME answer (<see cref="LanguagesOfGame"/>), the same grey with the same sentence when a translation fixes one, and a change made
    /// here is held where Set up holds it, so Set up shows it and its `Apply (N)` writes it. There is no language of the pass's own.
    /// </summary>
    private Control LanguagesBlock(GameReport report)
    {
        var standing = LanguagesOfGame(report, _preferences.Read(report.Game.Path));
        var from = new SearchPicker { Width = 240 };
        var into = new SearchPicker { Width = 240 };
        LanguageMark.Fill(from, Languages.All());
        LanguageMark.Fill(into, Languages.All());

        // Select falls back to the FIRST language when it finds none, which would be a guess: only a language that is known is selected
        if (Languages.Knows(standing.Source)) ModSettingControls.Select(from, standing.Source);
        if (Languages.Knows(standing.Target)) ModSettingControls.Select(into, standing.Target);

        // ⚠ The same rule as Set up's pickers: greyed when a translation fixes the language, with the reason on the control (an account that may not set the game up says why too)
        from.IsEnabled = standing.SourcePinned is null && MaySetUp(report, from);
        into.IsEnabled = standing.TargetPinned is null && MaySetUp(report, into);

        from.SelectionChanged += (_, _) =>
        {
            var tag = ModSettingControls.Tag(from);
            HoldSourceLanguage(report, string.Equals(tag, "auto", StringComparison.OrdinalIgnoreCase) ? null : Languages.Canonical(tag), standing.Strict, standing);
            RedrawSmart(report);
        };
        into.SelectionChanged += (_, _) =>
        {
            HoldTargetLanguage(report, Languages.Canonical(ModSettingControls.Tag(into)), standing);
            RedrawSmart(report);
        };

        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(Row("Game is in", from));
        panel.Children.Add(standing.SourceWhy is { } sourceWhy ? Note(sourceWhy, Tone.Warning)
            : standing.Source is null ? Note("Nothing says which language this game is written in: choose it.")
            : Note(Pending(standing.SourceConfigured, standing.Source, standing.SourceInGame)));
        panel.Children.Add(Row("Translate into", into));
        panel.Children.Add(standing.TargetWhy is { } targetWhy ? Note(targetWhy, Tone.Warning) : Note(Pending(standing.TargetConfigured, standing.Target, standing.TargetInGame)));
        return panel;
    }

    /// <summary>What a language says of itself while it is free: set in this game, or chosen and not written yet — and where it is written (Set up's Apply).</summary>
    private static string Pending(bool configured, string? shown, string? inGame) =>
        !configured ? "Written into the game when UGT Mod is installed."
        : string.Equals(shown, inGame, StringComparison.OrdinalIgnoreCase) ? "Set in this game. A change on this tab is the change of Set up."
        : "Not written yet: Set up shows it, and Apply (N) there writes it into the game.";

    // ── Steps ────────────────────────────────────────────────────────────────────────────────

    /// <summary>The model and level a phase's last run asked, as a person reads them: « qwen3:8b », « qwen3:8b (Low) ».</summary>
    private static string ModelWords(PhaseRecord record) =>
        string.Join(" + ", record.Models.Select(m => m.Substring(m.IndexOf('=') + 1)).Distinct().Select(v =>
        {
            int at = v.LastIndexOf('/');
            string level = at < 0 ? "recommended" : v.Substring(at + 1);
            string model = at < 0 ? v : v.Substring(0, at);
            return level == "recommended" ? model : $"{model} ({SmartEfforts.Label(level == "model" ? SmartEfforts.ModelDefault : level)})";
        }));

    private static string WhenWords(DateTimeOffset at) =>
        at.LocalDateTime.Date == DateTime.Today ? "today " + at.LocalDateTime.ToString("HH:mm") : at.LocalDateTime.ToString("yyyy-MM-dd HH:mm");

    // ── The AI: Smart defaults, or this game's own choices ───────────────────────────────────

    private Control SmartAiBlock(GameReport report, GamePreference decided, SmartHeld held)
    {
        string path = report.Game.Path;
        var panel = new StackPanel { Spacing = 10 };

        var use = new CheckBox { Content = "Use Smart defaults in this game", FontSize = 12, IsChecked = SmartUsesDefaults(path, decided) };
        use.IsCheckedChanged += (_, _) =>
        {
            bool now = use.IsChecked == true;
            // held only while it differs from what is decided: going back to it is no change
            held.UseDefaults = now == (decided.UseSmartDefaults ?? true) ? null : now;
            RedrawSmart(report);
        };
        panel.Children.Add(use);

        var smart = _settings.Current.Smart;
        var server = SmartServers.For(smart, _settings.Current.AiUrl, _settings.Current.AiApiKey);
        panel.Children.Add(Note(server.Source switch
        {
            SmartServerSource.Own => $"Server: {server.Url}",
            SmartServerSource.ModDefaults => $"Server: Same as Mod defaults ({server.Url})",
            _ => "Server: none. Mod defaults has no AI server yet.",
        }, server.Source == SmartServerSource.NotSet ? Tone.Warning : Tone.Neutral));

        if (SmartUsesDefaults(path, decided))
        {
            var all = (smart.All is { IsSet: true } a ? $"{a.Model} (Reasoning {SmartEfforts.Label(a.Effort)})" : "Not set")
                      + (string.IsNullOrWhiteSpace(smart.All?.Decision) ? "" : $", decision model {smart.All!.Decision}");
            int differ = smart.Kinds.Values.Count(k => k.HoldsAnything);
            panel.Children.Add(Note($"All actions: {all}" + (differ > 0 ? $". {differ} {(differ == 1 ? "action differs" : "actions differ")}." : "")
                                    + (SmartTuning.Same(smart.Tuning, null) ? "" : " Advanced settings changed.")));
            var open = new Button { Content = "Open Smart defaults", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Left };
            open.Click += async (_, _) => { await OpenSmartDefaultsAsync(); RedrawSmart(report); };
            panel.Children.Add(open);
            panel.Children.Add(ApplyBar(report, decided, held));
            return panel;
        }

        // this game's own choices, in the same shape as the window's: All actions, then Per action folded
        var refresh = new Button { Content = "Refresh", FontSize = 12 };
        var said = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = Brush("TextMuted"), Text = held.ModelsSaid, IsVisible = held.ModelsSaid.Length > 0 };
        var gear = new SpinningGear(string.Empty, size: 18) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0), IsVisible = false };
        var block = new SmartChoicesBlock("All actions of this game", refresh);
        block.Load(SmartOwnAll(path, decided), id => SmartOwn(path, decided).GetValueOrDefault(id), SmartOwnTuning(path, decided));
        block.SetModels(held.Models, held.Decision);
        // each action's test on its row, with this game's choices as they are on screen (user, 2026-11-23)
        _smartBlocks[path] = block;
        block.ShowTests(SmartTestsFor(path));

        block.Changed += (_, _) =>
        {
            var shown = block.Read();
            held.OwnAll = SmartKindChoice.Same(shown.All, decided.SmartOwnAll) ? null : shown.All ?? new SmartKindChoice();
            held.Own = SameOwn(shown.Kinds, decided.SmartOwn) ? null : shown.Kinds;
            // a tuning is kept only when it differs from the applied one (manager-ui.md §1: a block fills its controls, a fill is no change)
            held.OwnTuningHeld = !SmartTuning.Same(shown.Tuning, decided.SmartOwnTuning);
            held.OwnTuning = held.OwnTuningHeld ? shown.Tuning : null;
            RedrawSmart(report);
        };
        UnityGameTranslator.Manager.Gui.Busy.OnClick(refresh, async () =>
        {
            if (server.Url is null) { Ui.Say(said, "There is no AI server to ask.", Tone.Warning); return; }
            var listing = new ModelListing(_smartProbe, said, gear);
            var models = await listing.ReadAsync(server.Url, server.Key, asked: true);
            if (models is null) return;
            held.Models = models;
            held.Decision = await listing.ReadDecisionAsync(server.Url, server.Key, models);
            held.ModelsSaid = ModelListing.Said(models, held.Decision);
            RedrawSmart(report);
        });

        panel.Children.Add(block);
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { gear, said } });
        panel.Children.Add(ApplyBar(report, decided, held));
        return panel;
    }

    private static bool SameOwn(IReadOnlyDictionary<string, SmartKindChoice> shown, IReadOnlyDictionary<string, SmartKindChoice>? saved)
    {
        saved ??= new Dictionary<string, SmartKindChoice>(StringComparer.Ordinal);
        return SmartKinds.All.All(k => SmartKindChoice.Same(shown.GetValueOrDefault(k.Id), saved.GetValueOrDefault(k.Id)));
    }

    /// <summary>`Apply (N)`: greyed and with no number when nothing waits; the only thing that writes what was chosen here.</summary>
    private Control ApplyBar(GameReport report, GamePreference decided, SmartHeld held)
    {
        string path = report.Game.Path;
        int pending = SmartPending(path, decided);
        var apply = new Button { Content = pending > 0 ? $"Apply ({pending})" : "Apply", IsEnabled = pending > 0, Classes = { "primary" }, HorizontalAlignment = HorizontalAlignment.Left };
        ToolTip.SetTip(apply, pending > 0 ? "Keeps these choices for this game." : "Nothing to apply.");
        apply.Click += (_, _) =>
        {
            var preference = _preferences.Read(path);
            preference.UseSmartDefaults = SmartUsesDefaults(path, decided);
            preference.SmartOwnAll = SmartOwnAll(path, decided) is { HoldsAnything: true } all ? all.Copy() : null;
            var own = SmartOwn(path, decided).Where(p => p.Value.HoldsAnything).ToDictionary(p => p.Key, p => p.Value.Copy(), StringComparer.Ordinal);
            preference.SmartOwn = own.Count == 0 ? null : own;
            preference.SmartOwnTuning = SmartOwnTuning(path, decided)?.Copy();
            _preferences.Set(path, preference);
            held.UseDefaults = null; held.OwnAll = null; held.Own = null; held.OwnTuning = null; held.OwnTuningHeld = false;
            RedrawSmart(report);
        };
        return apply;
    }

    // ── Start ────────────────────────────────────────────────────────────────────────────────

    private SmartPassInputs SmartInputs(GameReport report, GamePreference decided, SmartHeld held)
    {
        string path = report.Game.Path;
        if (!_smartEstimates.TryGetValue(path, out long estimate))
        {
            string? data = SmartPassPlan.DataFolder(path);
            _smartEstimates[path] = estimate = data is null ? 0 : PassEstimate.Peak(data);
        }

        return new SmartPassInputs(report.Game.Runtime, path, estimate, UnityGameTranslator.Manager.Core.GameFiles.GameInventory.MemoryFree(),
            SmartServers.For(_settings.Current.Smart, _settings.Current.AiUrl, _settings.Current.AiApiKey), kind => SmartChoiceOf(path, decided, kind),
            Languages.NameOf(SmartLanguagesOf(report).From), Languages.NameOf(SmartLanguagesOf(report).Into), SmartCannotApply(report));
    }

    /// <summary>Why a pass's file could never be applied to this game now: the account's refusal (the same reading as Apply's), with what it means for a pass; null when it could.</summary>
    private string? SmartCannotApply(GameReport report) =>
        ServerIdentity.For(_settings.Current, report.SiteAccount, BuildInfo.ApiBaseUrl) is { CanWriteLocally: false } standing
            ? (standing.Reason ?? standing.SetupRefusal) + " UGT Manager could not apply a Smart translation to it."
            : null;

    /// <summary>
    /// The name of a game running now, or null: what a pass looks at before every request it sends (<see cref="PassModel.GameRunning"/>). The window's own answer (the sweep and the games being started, the one every guard on
    /// a running game reads), asked on the interface thread because the pass runs off it. A game that runs gives the server back: the pass pauses and lets its model go.
    /// </summary>
    private string? RunningGameName() =>
        Dispatcher.UIThread.CheckAccess() ? RunningGameNameNow() : Dispatcher.UIThread.Invoke(RunningGameNameNow);

    /// <summary>
    /// The EVENT « a game has started », read where the window learns it (the sweep, the launch from here): every pass that runs is told at once, so the question it is waiting on is cut and its model let go. The check before
    /// each request only looks at the next one; a server that must free memory for the game would otherwise wait for the answer of a pass that waits for the server. Nothing waits on a timer: the sweep is the window's own.
    /// </summary>
    private void GiveTheServerBack()
    {
        if (RunningGameNameNow() is not { } game) return;
        foreach (var run in _smartRuns.Values)
            if (run.Running && !run.GameStop.IsCancellationRequested) run.GameStop.Cancel();
        // a test that runs stops too, and every model this Manager loaded and still holds (a pass that ended, a test that ended) is let go: the game gets the video memory
        foreach (var tests in _smartTests.Values) tests.StopAll();
        if (ManagerLoadedModels.Now().Count > 0) _ = LetGoForGameAsync(game);
    }

    /// <summary>Lets go of the models this Manager loaded, a game having started; what went is written in the journal. Off the interface thread: unloading a large model takes the time it takes.</summary>
    private async Task LetGoForGameAsync(string game)
    {
        var gone = await Task.Run(() => ManagerLoadedModels.LetGoAsync(_smartTestProbe));
        if (gone.Count > 0) Journal.Event("Smart.ModelsLetGo", $"{game} started | let go: {string.Join(", ", gone)}");
    }

    private string? RunningGameNameNow() => _games.FirstOrDefault(g => _running.IsRunning(g)) is { } running ? ShownName(running) : null;

    /// <summary>
    /// The EVENT « a game was closed », seen by the window's own sweep (nothing waits on a clock): a pass that was paused FOR a game goes on by itself, when no game runs any more
    /// (<see cref="SmartCard.ResumesAfterGame"/>). Never one the person paused (no game is on its outcome), never while another game still runs. The page says it (« Resumed: … ») and the journal too.
    /// </summary>
    private async Task ResumePassesPausedByGameAsync()
    {
        foreach (var run in _smartRuns.Values.ToList())
        {
            if (run.Resuming || !SmartCard.ResumesAfterGame(run.Running, run.Outcome?.PausedForGame, RunningGameNameNow())) continue;
            if (_games.FirstOrDefault(g => string.Equals(g.Path, run.GamePath, StringComparison.OrdinalIgnoreCase)) is not { } game) continue;
            run.Resuming = true;
            string closed = run.Outcome!.PausedForGame!;
            // the game's row as the disk says it now: the session that has just ended may have written its translation, and the pass takes that file as its start
            var report = await Task.Run(() => _inventory.BuildReport(game));
            PassJournal.Resumed(game.Name, closed);
            _ = StartPassAsync(report, run.Operation, run.Through, $"Resumed: {closed} was closed.");
        }
    }

    /// <summary>The extraction's gestures: the same act as ever, for the operation that reads the game's files.</summary>
    private Task StartSmartAsync(GameReport report, string? through = null, string? resumedNote = null) => StartPassAsync(report, SmartOperations.Extraction, through, resumedNote);

    /// <summary>
    /// Starts a pass of an operation, or goes on with it: the ONE act both the head's and a step's gestures go through, whichever operation. What is shared — the run, its progress, its wait for a server, its end — is here;
    /// what is the operation's own (what it needs before it starts, the request it runs) is <see cref="ExtractionPass"/> and <see cref="OptimizationPass"/>.
    /// </summary>
    private async Task StartPassAsync(GameReport report, SmartOperation operation, string? through = null, string? resumedNote = null)
    {
        string path = report.Game.Path;
        // a pass would pause at its first question and give the server back: the gestures are grey while a game runs, and this is the same answer where the act is made
        if (RunningGameNameNow() is not null) return;
        var decided = _preferences.Read(path);
        var held = HeldSmart(path);
        var kinds = through is null ? null : operation.Of(through)!.Kinds.ToList();
        if (RefusalsOf(report, decided, held, operation, kinds).Count > 0) return;

        var run = new SmartRun { Running = true, Through = through, ResumedNote = resumedNote, Operation = operation, GamePath = path };
        _smartRuns[RunKey(path, operation)] = run;
        RedrawSmart(report);

        var work = operation == SmartOperations.Optimization ? OptimizationPass(report, decided, held, run, through) : ExtractionPass(report, decided, held, run, through);
        run.Wait.Changed = attention =>
        {
            run.Attention = attention;
            Dispatcher.UIThread.Post(() => run.ShowAttention?.Invoke(run.Attention), DispatcherPriority.Background);
        };
        run.Pass.Changed = snap =>
        {
            run.Snap = snap;
            if (run.SnapPosted) return;
            run.SnapPosted = true;
            Dispatcher.UIThread.Post(() =>
            {
                run.SnapPosted = false;
                if (run.Snap is not { } latest) return;
                // the pass moved to another step (or left the reading of the files): the page is drawn again, with the steps as the register says and the details of the step in hand; else the details are told
                if (SmartCard.StepMoved(run.DrawnPhase, latest.Phase, run.Through)) RedrawSmart(report);
                else run.ShowSnap?.Invoke(latest);
            }, DispatcherPriority.Background);
        };

        SmartPassOutcome outcome;
        try
        {
            outcome = await Task.Run(work);
        }
        catch (Exception ex)
        {
            // the boundary of a pass run off this thread: whatever broke is said to the person and kept in the journal; what was answered stays
            Faults.Say("MainWindow.StartPassAsync", ex, report.Game.Name);
            outcome = new SmartPassOutcome(null, "The pass failed: " + ex.Message + " " + Journal.DetailsIn, false, Array.Empty<(string, int, int, int)>(), null);
        }
        finally
        {
            run.Running = false;
            run.Pass.Changed = null;
            run.Wait.Changed = null;
            run.Attention = null;
        }

        run.Outcome = outcome;
        RedrawSmart(report);
    }

    /// <summary>What an operation needs before it starts, said in sentences: the extraction's (<see cref="SmartPassPlan"/>) or the optimization's (<see cref="OptimizationPlan"/>).</summary>
    private IReadOnlyList<SmartRefusal> RefusalsOf(GameReport report, GamePreference decided, SmartHeld held, SmartOperation operation, IReadOnlyCollection<string>? kinds = null) =>
        operation == SmartOperations.Optimization
            ? OptimizationPlan.Refusals(OptimizationInputs(report, decided), kinds)
            : SmartPassPlan.Refusals(SmartInputs(report, decided, held), kinds);

    private OptimizationPassInputs OptimizationInputs(GameReport report, GamePreference decided)
    {
        string path = report.Game.Path;
        var languages = SmartLanguagesOf(report);
        return new OptimizationPassInputs(OptimizationReadOf(report), Languages.NameOf(languages.From), Languages.NameOf(languages.Into),
            SmartServers.For(_settings.Current.Smart, _settings.Current.AiUrl, _settings.Current.AiApiKey), kind => SmartChoiceOf(path, decided, kind), report.ModReadsFormat, SmartCannotApply(report));
    }

    /// <summary>The extraction's pass, as a function to run off this thread: how it starts is decided here, once, and kept beside it.</summary>
    private Func<SmartPassOutcome> ExtractionPass(GameReport report, GamePreference decided, SmartHeld held, SmartRun run, string? through)
    {
        string path = report.Game.Path;
        var inputs = SmartInputs(report, decided, held);
        // 🔴 How this pass starts is decided here, once, and kept beside it: starting from the game's translation GIVES the pass the lines a person stands behind (it never asks them again);
        // starting from zero gives it nothing. A game with no translation has no choice and is given nothing.
        var start = HeldTranslation(report) is null ? SmartStart.FromTranslation : SmartStartOf(path);
        var mineLines = start == SmartStart.FromTranslation && report.LocalTranslation is { Path: { } mineFile } && File.Exists(mineFile) ? SmartStarts.Lines(File.ReadAllText(mineFile)) : null;
        string smartFolder = SmartGameState.Folder(_platform, path, SmartOperations.Extraction);
        SmartStarts.Begin(smartFolder, start);

        var request = new SmartPassRequest(path, SmartPassRequest.NameOf(report.Game), report.Game.SteamAppId, inputs.From!, inputs.Into!, smartFolder, _smartProbe,
            inputs.Server, inputs.ChoiceOf, Through: through, Progress: run.Pass,
            Wait: run.Wait, ServerNow: () => SmartServers.For(_settings.Current.Smart, _settings.Current.AiUrl, _settings.Current.AiApiKey), Mine: mineLines, GameRunning: RunningGameName, GameStop: run.GameStop.Token, Lines: SmartLinesOf(report, decided));
        return () => SmartPassRunner.Run(request, null, run.Stop.Token);
    }

    /// <summary>The optimization's pass, as a function to run off this thread. Its option is read here, where it is held, and recorded by the runner at the start.</summary>
    private Func<SmartPassOutcome> OptimizationPass(GameReport report, GamePreference decided, SmartHeld held, SmartRun run, string? through)
    {
        string path = report.Game.Path;
        string folder = SmartGameState.Folder(_platform, path, SmartOperations.Optimization);
        var languages = SmartLanguagesOf(report);
        var request = new OptimizationRequest(SmartPassRequest.NameOf(report.Game), report.Game.SteamAppId, Languages.NameOf(languages.From)!, Languages.NameOf(languages.Into)!, folder, report.LocalTranslation!.Path!,
            TranslateCapturedNow(path, folder), _smartProbe, SmartServers.For(_settings.Current.Smart, _settings.Current.AiUrl, _settings.Current.AiApiKey), kind => SmartChoiceOf(path, decided, kind), Through: through, Progress: run.Pass,
            Wait: run.Wait, ServerNow: () => SmartServers.For(_settings.Current.Smart, _settings.Current.AiUrl, _settings.Current.AiApiKey), GameRunning: RunningGameName, GameStop: run.GameStop.Token, Lines: SmartLinesOf(report, decided));
        // what was ticked is the pass's now: recorded with it HERE, where it is held (the runner records it again, the same), so what is held is no longer a difference
        OptimizationFiles.Begin(folder, new OptimizationFiles.Options(TranslateCapturedNow(path, folder)));
        held.TranslateCaptured = null;
        return () => OptimizationRunner.Run(request, null, run.Stop.Token);
    }

    /// <summary>The page again where the person is, when it is the one on screen: an act on the card replaces it in place.</summary>
    private void RedrawSmart(GameReport report)
    {
        if (_shownReport is { } shown && shown.Game.Path == report.Game.Path && _gameTab == GameTab.Smart) ShowTabBody(shown, inPlace: true);
    }

    // ── The file a pass leaves, and the only act that puts it in the game ────────────────────

    private Control ResultBlock(GameReport report, SmartGameState state, string folder, SmartOperation operation)
    {
        bool optimization = operation == SmartOperations.Optimization;
        string file = Path.Combine(folder, "translation.json");
        var panel = new StackPanel { Spacing = 10 };
        string? fileLine = state.LastReading?.Lines.FirstOrDefault(l => l.StartsWith("file:", StringComparison.Ordinal));
        panel.Children.Add(Note(fileLine is null ? "A translation file is ready." : "A translation file is ready (" + fileLine.Substring("file: ".Length) + ")."));
        // what Apply will do, by the way this pass was started: said before the click — unless the start chosen now is another one: then this file is not what Apply will pose, and the note below says so
        var startedAs = optimization || HeldTranslation(report) is null ? SmartStart.FromTranslation : SmartStarts.Recorded(folder);
        bool sameStart = optimization || HeldTranslation(report) is null || SmartStartOf(report.Game.Path) == startedAs;
        if (optimization) panel.Children.Add(Note(OptimizationApplyWords(folder)));
        else if (sameStart) panel.Children.Add(Note(SmartStarts.WhatApplyDoes(startedAs, HeldTranslation(report) is not null)));

        var descriptor = InstalledDescriptor(report);
        var standing = ServerIdentity.For(_settings.Current, report.SiteAccount, BuildInfo.ApiBaseUrl);
        bool running = _running.IsRunning(report.Game);
        // 🔴 a file of a format the installed mod does not read is not offered (FormatGuard, the same guard as every door that lays a file in a game): the reason is written, and Export stays
        string? tooNew = File.Exists(file) ? FormatGuard.Refusal(report.ModReadsFormat, File.ReadAllText(file)) : null;
        // 🔴 a file is applied the way its pass was started: another choice asks for another pass, said, never a quiet difference
        // (the optimization has no start to choose: it always completes the translation the game has)
        var recorded = optimization ? SmartStart.FromTranslation : SmartStarts.Recorded(folder);
        var chosenStart = optimization || HeldTranslation(report) is null ? SmartStart.FromTranslation : SmartStartOf(report.Game.Path);
        string? otherStart = recorded == chosenStart ? null : $"This file was made for \"{SmartStarts.Label(recorded)}\". \"{SmartStarts.Label(chosenStart)}\" needs the translation step again.";
        // 🔴 nothing waits when the game's file already holds this pass: Apply is grey, has no number, and the fact is said (a second click would only write the same lines again)
        bool waits = SmartApplyWaits(report, file, recorded, operation);
        bool ready = report.InstalledPluginVersion is not null && descriptor is not null && !running && standing.CanWriteLocally && tooNew is null && otherStart is null && waits;

        // what Apply would change, to read before it: the lines whose text changes, beside the counts of the lines taken out and added (user, 2026-11-24)
        if (optimization && waits && report.LocalTranslation?.Path is { } mineFile && File.Exists(mineFile) && File.Exists(file))
            panel.Children.Add(ChangesButton(report, mineFile, file, folder));

        var apply = ScopeMark.Marked(EditSide.Local, waits ? "Apply (1)" : "Apply", ready);
        apply.Classes.Add("primary");
        ToolTip.SetTip(apply, report.InstalledPluginVersion is null ? "Install UGT Mod in this game first."
            : running ? GameWrites.RunningRefusal
            : tooNew ?? otherStart ?? standing.Reason ?? (waits ? "Puts this translation in this game. What is there now is backed up first." : "This game's translation already holds this pass."));
        apply.Click += async (_, _) => await ApplySmartFileAsync(report, file, operation);
        panel.Children.Add(apply);
        // 🔴 a grey Apply says WHY under it, not only in its tip (user, 2026-11-22: « je ne peux pas apply » with nothing said — a disabled button shows no tip on every system)
        if (report.InstalledPluginVersion is null) panel.Children.Add(Note("Install UGT Mod in this game first.", Tone.Warning));
        else if (running) panel.Children.Add(Note(GameWrites.RunningRefusal, Tone.Warning));
        else if (!standing.CanWriteLocally && standing.Reason is { } why) panel.Children.Add(Note(why, Tone.Warning));
        if (tooNew is not null && report.InstalledPluginVersion is not null) panel.Children.Add(Note(tooNew, Tone.Warning));
        if (otherStart is not null) panel.Children.Add(Note(otherStart, Tone.Warning));
        else if (!waits && report.InstalledPluginVersion is not null) panel.Children.Add(Note("This game's translation already holds this pass.", Tone.Success));

        var export = new Button { Content = "Export...", HorizontalAlignment = HorizontalAlignment.Left };
        export.Click += async (_, _) =>
        {
            var target = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export translation",
                SuggestedFileName = "translations.json",
                DefaultExtension = "json",
                FileTypeChoices = [new FilePickerFileType("Translation") { Patterns = ["*.json"] }],
            });
            if (target?.TryGetLocalPath() is not { } destination) return;
            File.Copy(file, destination, overwrite: true);
        };
        panel.Children.Add(export);
        return panel;
    }

    /// <summary>
    /// `Changes`: what Apply would write, compared line by line with the game's file as it is now (<see cref="OptimizationChanges"/>) — the lines whose text the player reads
    /// changes, listed with their text before and after, and the counts of the lines taken out and added. One window per game, like a step's result.
    /// </summary>
    private Button ChangesButton(GameReport report, string mineFile, string passFile, string folder)
    {
        var button = new Button { Content = "Changes", HorizontalAlignment = HorizontalAlignment.Left };
        ToolTip.SetTip(button, "Shows the lines Apply would change, with their text before and after.");
        button.Click += async (_, _) =>
        {
            string key = folder + "\u0001changes";
            if (_stepResults.TryGetValue(key, out var open)) { open.Activate(); return; }
            button.IsEnabled = false;
            var retire = OptimizationFiles.ReadRetired(folder);
            var changes = await Task.Run(() =>
            {
                string mine = File.ReadAllText(mineFile);
                var completed = SmartCompletion.Of(mine, File.ReadAllText(passFile), false, retire, OptimizationFiles.ReadHarmonized(folder));
                return completed.Json is { } applied ? (OptimizationChanges.Of(mine, applied), (string?)null) : (null, completed.Failure);
            });
            button.IsEnabled = true;
            if (changes.Item1 is not { } c) { await MessageAsync("Changes", "The two files could not be compared. " + (changes.Item2 ?? "")); return; }
            // the validated lines first, and said apart: a person's work is what they read before anything else (§18)
            string said = $"Lines taken out: {c.TakenOut:N0}. A template shows each one.\nLines added: {c.Added:N0}.\nLines that change: {c.Changed.Count:N0}, {c.ValidatedChanged:N0} of them validated (listed first).";
            var window = new StepResultWindow($"{report.Game.Name} — changes", said, Tone.Neutral, c.Table(), wrap: true);
            _stepResults[key] = window;
            window.Closed += (_, _) => _stepResults.Remove(key);
            window.Show(this);
        };
        return button;
    }

    /// <summary>What Apply does with an optimization, said before the click: from the pass's own list of lines it takes out.</summary>
    private static string OptimizationApplyWords(string folder)
    {
        int taken = OptimizationFiles.ReadRetired(folder).Count;
        // the validated lines the pass changes to match the majority of the others, or that a template now reproduces (§18): said before the click
        int aligned = OptimizationFiles.ReadHarmonized(folder).Count;
        return "Apply completes this game's translation with it. "
               + (aligned > 0 ? $"{Composition.Amount(aligned, "validated line", "validated lines")} {(aligned == 1 ? "is" : "are")} changed or taken out, listed first in Changes." : "Its validated lines are not changed.") + (taken > 0 ? $" {Composition.Amount(taken, "line", "lines")} a template now reproduces are taken out." : "");
    }

    private readonly Dictionary<string, (long Mine, long Pass, SmartStart Start, bool Waits)> _applyWaits = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether applying this pass the way it was started would change the game's file. Remembered against the two files' stamps: the card is redrawn at every gesture, and a file of a big game is not read for each.</summary>
    private bool SmartApplyWaits(GameReport report, string passFile, SmartStart start, SmartOperation operation)
    {
        string key = RunKey(report.Game.Path, operation);
        var retire = operation == SmartOperations.Optimization ? OptimizationFiles.ReadRetired(Path.GetDirectoryName(passFile)!) : null;
        string? mineFile = report.LocalTranslation?.Path;
        bool hasMine = mineFile is not null && File.Exists(mineFile);
        long Stamp(string f) => File.GetLastWriteTimeUtc(f).Ticks ^ new FileInfo(f).Length;
        if (!hasMine) return true;
        long mine = Stamp(mineFile!), pass = Stamp(passFile);
        if (_applyWaits.TryGetValue(key, out var known) && known.Mine == mine && known.Pass == pass && known.Start == start) return known.Waits;
        var validated = operation == SmartOperations.Optimization ? OptimizationFiles.ReadHarmonized(Path.GetDirectoryName(passFile)!) : null;
        bool waits = SmartCompletion.WouldChange(File.ReadAllText(mineFile!), File.ReadAllText(passFile), start, retire, validated);
        _applyWaits[key] = (mine, pass, start, waits);
        return waits;
    }

    private async Task ApplySmartFileAsync(GameReport report, string file, SmartOperation operation)
    {
        bool optimization = operation == SmartOperations.Optimization;
        var descriptor = InstalledDescriptor(report);
        if (descriptor is null) return;

        string json = await File.ReadAllTextAsync(file);
        string folder = Path.GetDirectoryName(file)!;
        // 🔴 One door, three ways in, the way the pass was STARTED (SmartStarts.Recorded): a pass started with a person's lines given is applied by completing their file, never by replacing it
        var start = !optimization && report.LocalTranslation is { Path: { } mineFile } && File.Exists(mineFile) ? SmartStarts.Recorded(folder) : SmartStart.FromTranslation;
        // 🔴 the lines the optimization takes out are the ones its pass says, and the completion checks each against the game's file as it is NOW
        var retire = optimization ? OptimizationFiles.ReadRetired(folder) : null;
        string? mine = report.LocalTranslation is { Path: { } mineAt } && File.Exists(mineAt) ? await File.ReadAllTextAsync(mineAt) : null;
        var held = mine is null ? null : TranslationHeld.Of(mine);
        bool hasLines = held is { GameLines: > 0 };

        SmartCompleted? completed = null;
        var body = new StackPanel { Spacing = 6 };
        if (hasLines && start != SmartStart.ZeroEverything)
        {
            completed = SmartCompletion.Of(mine!, json, fromZero: start == SmartStart.ZeroLinesOnly, retire: retire, validated: optimization ? OptimizationFiles.ReadHarmonized(folder) : null);
            if (completed.Json is null)
            {
                await MessageAsync("Translation", "Nothing was changed. " + completed.Failure);
                return;
            }

            // what will be written, said as counts before anything is: the file's and the pass's, never a sentence made up
            if (start == SmartStart.FromTranslation)
                body.Children.Add(new TextBlock { Text = completed.Announcement + ". A backup is made first.", TextWrapping = TextWrapping.Wrap, Foreground = Brush("TextSecondary") });
            else
                // the act that deletes the most says, where it is decided, what goes, by what, and what stays (the Start card said it before the pass; it is said again here)
                body.Children.Add(new TextBlock { Text = SmartStarts.Replaces(start, held!, completed.Result?.NewLines) + " " + SmartStarts.Keeps(start, held!) + " A backup is made first.", TextWrapping = TextWrapping.Wrap, Foreground = Brush("TextSecondary") });
        }
        else if (hasLines)
        {
            // « zero, everything »: the pass's file takes the place of the file, a translation line of its own
            body.Children.Add(new TextBlock { Text = SmartStarts.Replaces(start, held!, TranslationHeld.Of(json)?.GameLines) + " A backup is made first.", TextWrapping = TextWrapping.Wrap, Foreground = Brush("TextSecondary") });
        }

        // 🔴 what the two starts from zero destroy that nothing else holds: the lines of this translation that were never published (the backup keeps them, the game stops using them)
        if (hasLines && start != SmartStart.FromTranslation && report.LinesAtStake is > 0 and var atStake)
            body.Children.Add(new TextBlock { Text = $"{Composition.Amount(atStake, "line", "lines")} of this game's translation were never published.", TextWrapping = TextWrapping.Wrap, Foreground = Brush("StatusWarning") });

        // where their own lines disagree about a term: said, never rewritten to agree (a validated line is not touched; the word the pass wrote is a line nobody validated yet)
        var disagreements = (SmartGameState.Read(folder, operation).LastReading?.Lines ?? Array.Empty<string>()).Where(l => l.StartsWith("term-contradiction: ", StringComparison.Ordinal)).Select(l => l.Substring("term-contradiction: ".Length)).ToList();
        if (hasLines && start == SmartStart.FromTranslation && disagreements.Count > 0)
        {
            body.Children.Add(new TextBlock { Text = "The validated lines of this translation write these terms in more than one way. They are kept as they are.", TextWrapping = TextWrapping.Wrap, Foreground = Brush("StatusWarning"), FontSize = 12 });
            foreach (var line in disagreements) body.Children.Add(new TextBlock { Text = line, TextWrapping = TextWrapping.Wrap, Foreground = Brush("TextSecondary"), FontSize = 12 });
        }

        if (!hasLines)
            body.Children.Add(new TextBlock { Text = "It is not linked to a published translation.", TextWrapping = TextWrapping.Wrap, Foreground = Brush("TextSecondary"), FontSize = 12 });

        var configured = LocalTranslationProbe.ReadTargetLanguage(report.Game.Path, descriptor);
        if (!string.IsNullOrWhiteSpace(configured) && SmartLanguagesOf(report).Into is { } into && !string.Equals(Languages.CodeOf(configured), into, StringComparison.OrdinalIgnoreCase))
            body.Children.Add(new TextBlock { Text = $"This game is set to {configured}, and this translation is in {Languages.NameOf(into)}. Change the game's language in Set up.", TextWrapping = TextWrapping.Wrap, Foreground = Brush("StatusWarning"), FontSize = 12 });

        string verb = optimization || !hasLines ? "Apply" : start == SmartStart.FromTranslation ? "Complete" : "Replace";
        string title = optimization ? $"Apply the optimization to {report.Game.Name}?" : !hasLines ? $"Put this translation in {report.Game.Name}?" : start == SmartStart.FromTranslation ? $"Complete the translation in {report.Game.Name}?" : $"Replace the translation in {report.Game.Name}?";
        if (!await ConfirmAsync(title, body, verb)) return;

        var installer = new TranslationInstaller(_platform);
        TranslationWriteResult written;
        if (completed?.Json is { } completedJson)
            written = installer.WriteCompleted(report.Game, descriptor, completedJson, start == SmartStart.FromTranslation ? BackupReason.SmartCompleted : BackupReason.SmartReplaced);
        else
            written = installer.Install(report.Game, descriptor, json, serverHash: null, installedFrom: "UGT Manager (Smart)",
                                        languages: (SmartLanguagesOf(report).From, SmartLanguagesOf(report).Into), reason: hasLines ? BackupReason.SmartReplaced : BackupReason.Installed);
        // 🔴 The game's row is read again from the disk AT THE ACT, before the message and before the card's own, longer reading (which asks the site and GitHub): the file changed, so what the
        // list says of it changes at that moment, not when the card has finished (seen 2026-11-15: the row of the game just written still said 353 lines).
        if (written.Written) await RereadAsync(report.Game);

        await MessageAsync("Translation", written.Written
            ? (written.KeptPrevious ? "Done. The previous translation is under Backups." : "Done.")
            : "Nothing was changed. " + (written.Failure ?? ""));
        await ShowSelectedAsync();
    }

    // ── What is kept, and the one act that deletes it ────────────────────────────────────────

    private Control AnswersBlock(GameReport report, SmartGameState state, string folder, bool running, bool withDelete = false)
    {
        string size = state.Bytes < 1024 * 1024 ? $"{Math.Max(1, state.Bytes / 1024):N0} KB" : $"{state.Bytes / 1048576.0:N1} MB";
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(Note(state.Answers == 0 ? "No answer is kept for this game." : $"{Composition.Amount(state.Answers, "answer", "answers")} kept ({size}). They stay on this computer and are never sent."));

        // with no Start card (a game this tool cannot read) the act stays with the facts
        if (withDelete && state.Answers > 0)
        {
            var reset = new Button { Content = "Reset", HorizontalAlignment = HorizontalAlignment.Left };
            ToolTip.SetTip(reset, "Deletes the answers kept for this game, whichever model gave them.");
            reset.Click += async (_, _) => await ResetAllAsync(report, state, folder, SmartOperations.Extraction);
            panel.Children.Add(reset);
        }
        return panel;
    }
}
