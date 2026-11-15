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
        public string? From;
        public string? Into;
        public IReadOnlyList<string> Models = Array.Empty<string>();
        public string ModelsSaid = "";
    }

    /// <summary>A pass of one game: running, or finished with what it said.</summary>
    private sealed class SmartRun
    {
        public CancellationTokenSource Stop = new();
        public bool Running;
        public string Progress = "";
        public SmartPassOutcome? Outcome;

        /// <summary>Where the pass is inside a phase (question N of M), and what the page showing it does with each change; coalesced like <see cref="Show"/>.</summary>
        public PassProgress Pass = new();
        public ProgressSnapshot? Snap;
        public Action<ProgressSnapshot>? ShowSnap;
        public bool SnapPosted;

        /// <summary>Writes the progress on the line of the page showing it; coalesced, so a thousand questions are not a thousand redraws.</summary>
        public Action<string>? Show;
        public bool Posted;

        /// <summary>What the pass waits with when its server is not there, and what it is waiting for now (null: nothing); the page showing it writes it in the place of the wait for the model.</summary>
        public PassWait Wait = new();
        public PassAttention? Attention;
        public Action<PassAttention?>? ShowAttention;
    }

    private readonly Dictionary<string, SmartHeld> _smartHeld = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, SmartRun> _smartRuns = new(StringComparer.OrdinalIgnoreCase);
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

    /// <summary>The model chosen for a kind in this game, from what is on screen: the defaults, or this game's own choices.</summary>
    private SmartChoice SmartChoiceOf(string path, GamePreference decided, string kind) =>
        SmartResolver.For(kind, _settings.Current.Smart, SmartUsesDefaults(path, decided), SmartOwn(path, decided), SmartOwnAll(path, decided));

    /// <summary>How many things differ from what is decided: the checkbox, this game's All actions, each kind of its own — the number `Apply (N)` shows.</summary>
    private int SmartPending(string path, GamePreference decided)
    {
        int n = 0;
        if (SmartUsesDefaults(path, decided) != (decided.UseSmartDefaults ?? true)) n++;
        if (!SmartKindChoice.Same(SmartOwnAll(path, decided), decided.SmartOwnAll)) n++;
        var shown = SmartOwn(path, decided);
        var saved = decided.SmartOwn ?? new Dictionary<string, SmartKindChoice>(StringComparer.Ordinal);
        foreach (var kind in SmartKinds.All)
            if (!SmartKindChoice.Same(shown.GetValueOrDefault(kind.Id), saved.GetValueOrDefault(kind.Id))) n++;
        return n;
    }

    // ── The page ─────────────────────────────────────────────────────────────────────────────

    private IEnumerable<Control> GameSmartPage(GameReport report)
    {
        string path = report.Game.Path;
        var held = HeldSmart(path);
        var decided = _preferences.Read(path);
        string folder = SmartGameState.Folder(_platform, path);
        var state = SmartGameState.Read(folder);
        _smartRuns.TryGetValue(path, out var run);
        bool running = run is { Running: true };
        string? unreadable = SmartPassPlan.WhyUnreadable(report.Game.Runtime, path);

        var what = new StackPanel { Spacing = 6 };
        what.Children.Add(Intro("Prepares a translation of this game without playing it. It reads the game's files, asks an AI, and leaves a translation file."));
        what.Children.Add(Note("Nothing is written in the game until you apply the file."));
        yield return Card("Smart", null, what);

        if (unreadable is not null)
        {
            yield return Callout(unreadable, Tone.Warning);
            if (state.Answers > 0) yield return Card(AnswersBlock(report, state, folder, running, withDelete: true));
            yield break;
        }

        // what a pass leaves out, said here, where the eye is before the click
        var notYet = new StackPanel { Spacing = 4 };
        foreach (var line in SmartPassPlan.NotDoneYet) notYet.Children.Add(Note(line));
        yield return Card("Not done yet", "A pass today gives a first translation, not a finished one.", notYet);

        // what is set once, then the act, then its result, then the detail: the order it is done in
        yield return Card("Languages", null, LanguagesBlock(report, held));
        yield return Card("AI", null, SmartAiBlock(report, decided, held));

        yield return Card("Start", null, StartBlock(report, decided, held, state, run, folder));

        if (SmartGameState.TranslationLines(folder) > 0 && !running) yield return Card("Translation", null, ResultBlock(report, state, folder));

        yield return StepsExpander(report, decided, held, state, folder, running);
    }

    /// <summary>
    /// The detail by step, folded at the bottom like the other tabs fold theirs: whoever wants Start does not read it, whoever wants to look at a step opens it. Its title says where the steps
    /// stand, and it opens by itself when one failed: a failure is not left in a folded block.
    /// </summary>
    private Control StepsExpander(GameReport report, GamePreference decided, SmartHeld held, SmartGameState state, string folder, bool running)
    {
        var phases = PhaseStates.Of(folder);
        int done = phases.Count(p => p.State == PhaseState.Done);
        var failed = phases.FirstOrDefault(p => p.State == PhaseState.Failed);
        string summary = failed is not null ? $"Steps — {failed.Phase.Label} failed"
            : done == phases.Count ? "Steps — all done"
            : $"Steps — {done} of {phases.Count} done · next: {phases.First(p => p.State != PhaseState.Done).Phase.Label}";

        var content = new StackPanel { Spacing = 12 };
        content.Children.Add(StepsRows(report, decided, held, state, folder, running));
        content.Children.Add(AnswersBlock(report, state, folder, running));
        var expander = Remembering(new Expander
        {
            Header = new TextBlock { Text = summary, FontSize = 12, Foreground = Brush("TextSecondary") },
            Content = content,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Avalonia.Thickness(0, 8, 0, 0),
        }, "smart-steps");
        if (failed is not null) expander.IsExpanded = true;
        return expander;
    }

    /// <summary>
    /// The steps in the order they run, on one line, each as it stands: done, the one in hand in bold, not run yet muted, out of date or failed in the warning colour with the word. The short form of
    /// the detail below, and the only one in view while a pass runs.
    /// </summary>
    private void FillTrail(TextBlock trail, IReadOnlyList<PhaseStatus> phases, string? current)
    {
        trail.Inlines?.Clear();
        int at = current is null ? -1 : PassPhases.IndexOf(current);
        for (int i = 0; i < phases.Count; i++)
        {
            var p = phases[i];
            bool now = i == at;
            PhaseState state = at >= 0 && i < at ? PhaseState.Done : p.State;
            string text = p.Phase.Label + (!now && state == PhaseState.OutOfDate ? " (out of date)" : !now && state == PhaseState.Failed ? " (failed)" : "");
            var run = new Avalonia.Controls.Documents.Run(text)
            {
                FontWeight = now ? Avalonia.Media.FontWeight.Bold : Avalonia.Media.FontWeight.Normal,
                Foreground = Brush(now ? "TextPrimary" : state switch { PhaseState.Done => "TextPrimary", PhaseState.NotRun => "TextMuted", _ => "StatusWarning" }),
            };
            if (i > 0) trail.Inlines?.Add(new Avalonia.Controls.Documents.Run("  ›  ") { Foreground = Brush("TextMuted") });
            trail.Inlines?.Add(run);
        }
    }

    // ── Languages ────────────────────────────────────────────────────────────────────────────

    /// <summary>What the Manager already knows of a game's two languages, and where from: its configuration (when UGT Mod is in it), what was declared for it, its translation file, Mod defaults.</summary>
    private (KnownLanguage? From, KnownLanguage? Into) KnownSmartLanguages(GameReport report)
    {
        var descriptor = InstalledDescriptor(report);
        var configured = descriptor is null ? (Source: (string?)null, Target: (string?)null) : LocalTranslationProbe.ReadLanguages(report.Game.Path, descriptor);
        var declared = _preferences.Read(report.Game.Path).Mod;
        return (SmartLanguages.Source(configured.Source, declared?.SourceLanguage, report.LocalTranslation?.SourceLanguage),
                SmartLanguages.Target(configured.Target, declared?.TargetLanguage, _settings.ResolveTargetLanguage()));
    }

    /// <summary>The two languages the pass will use: what a person chose for this pass, else what is known.</summary>
    private (string? From, string? Into) SmartLanguagesOf(GameReport report, SmartHeld held)
    {
        var known = KnownSmartLanguages(report);
        return (held.From ?? known.From?.Code, held.Into ?? known.Into?.Code);
    }

    private Control LanguagesBlock(GameReport report, SmartHeld held)
    {
        var known = KnownSmartLanguages(report);
        var from = new SearchPicker { Width = 240 };
        var into = new SearchPicker { Width = 240 };
        LanguageMark.Fill(from, Languages.All());
        LanguageMark.Fill(into, Languages.All());

        // Select falls back to the FIRST language when it finds none, which would be a guess: only a language that is known is selected
        var (shownFrom, shownInto) = SmartLanguagesOf(report, held);
        if (Languages.Knows(shownFrom)) ModSettingControls.Select(from, shownFrom);
        if (Languages.Knows(shownInto)) ModSettingControls.Select(into, shownInto);

        // a choice that is the known language is no choice: only a different one is held, and said
        from.SelectionChanged += (_, _) => { var tag = ModSettingControls.Tag(from); held.From = tag == known.From?.Code ? null : tag; RedrawSmart(report); };
        into.SelectionChanged += (_, _) => { var tag = ModSettingControls.Tag(into); held.Into = tag == known.Into?.Code ? null : tag; RedrawSmart(report); };

        string Said(KnownLanguage? knownOne, string? held, string unknown) =>
            held is not null ? "Chosen for this pass only." : knownOne is not null ? $"From {knownOne.Origin}." : unknown;

        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(Row("Game is in", from));
        panel.Children.Add(Note(Said(known.From, held.From, "Nothing says which language this game is written in: choose it.")));
        panel.Children.Add(Row("Translate into", into));
        panel.Children.Add(Note(Said(known.Into, held.Into, "No translation language is set: choose it.")));
        panel.Children.Add(Note("A language chosen for this pass is not saved."));
        return panel;
    }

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

    /// <summary>
    /// One row per step: where it stands (done with which model and when, out of date, failed with the fact, not run), what is kept for the models chosen now, and the acts: `Run` (or `Run again`)
    /// and `Start over`. A control that cannot act says why, in words under the row, and where to go; none is left grey without a reason.
    /// </summary>
    private Control StepsRows(GameReport report, GamePreference decided, SmartHeld held, SmartGameState state, string folder, bool running)
    {
        var inputs = SmartInputs(report, decided, held);
        var phases = PhaseStates.Of(folder);
        var panel = new StackPanel { Spacing = 12 };
        bool known = !Spaces.IsBlank(inputs.From) && !Spaces.IsBlank(inputs.Into);
        var context = known ? new PassContext(report.Game.Name, inputs.From!, inputs.Into!) : null;

        foreach (var status in phases)
        {
            var phase = status.Phase;
            var record = status.Record;
            var row = new StackPanel { Spacing = 3 };
            string said = status.State switch
            {
                PhaseState.Done => $"Done · {ModelWords(record!)} · {WhenWords(record!.At)} · {PassPhases.CountWords(phase.Id, record.Count)}",
                PhaseState.OutOfDate => "Out of date",
                PhaseState.Failed => "Failed",
                _ => "Not run",
            };
            row.Children.Add(Row(phase.Label, new TextBlock { Text = said, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Foreground = Brush(status.State is PhaseState.Done ? "TextPrimary" : status.State is PhaseState.NotRun ? "TextMuted" : "StatusWarning") }));
            // what the step asks of the model, in the same words as where the model is chosen: it helps to read a failure
            var needs = phase.Kinds.SelectMany(k => SmartKinds.Of(k)?.Needs ?? Array.Empty<string>()).Distinct().ToList();
            if (needs.Count > 0) row.Children.Add(new TextBlock { Text = "Needs: " + string.Join(" · ", needs), FontSize = 11, Foreground = Brush("TextMuted") });
            if (status.State == PhaseState.OutOfDate)
                row.Children.Add(Note($"{phases[PassPhases.IndexOf(phase.Id) - 1].Phase.Label} was run again after this step. Last result: {ModelWords(record!)}, {WhenWords(record!.At)}, {PassPhases.CountWords(phase.Id, record.Count)}.", Tone.Warning));
            if (status.State == PhaseState.Failed)
                row.Children.Add(Note(record!.Failure + (record.Given.Length > 0 ? $" Last good result: {ModelWords(record)}, {WhenWords(record.At)}, {PassPhases.CountWords(phase.Id, record.Count)}." : ""), Tone.Warning));

            // what is kept for the models chosen now: the same fact the start button gives for the whole game
            SmartReuse? reuse = context is null ? null : SmartGameState.ReuseFor(folder, context, inputs.ChoiceOf, phase.Steps);
            if (reuse is { } kept && (kept.Usable > 0 || kept.Other > 0)) row.Children.Add(Note(kept.Line));

            var refusals = SmartPassPlan.Refusals(inputs, phase.Kinds.ToList());
            string? why = running ? null : refusals.Count > 0 ? refusals[0].Text : status.WhyNotNow;
            bool canAct = !running && why is null;
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };

            // what the step left, to be read beside this window: the last good result, said for what it is
            PhaseResult? result = phase.Id == PassPhases.All[^1].Id ? SmartGameState.TranslationRows(folder) : record is { Given.Length: > 0 } ? PhaseStore.ReadResult(folder, phase.Id) : null;
            var view = new Button { Content = "View", FontSize = 12, IsEnabled = result is not null };
            ToolTip.SetTip(view, result is null ? "Nothing to show yet." : "Shows what this step left, beside this window.");
            view.Click += (_, _) =>
            {
                if (result is null) return;
                string made = record is null ? "" : $"{ModelWords(record)}, {WhenWords(record.At)}";
                string? said = status.State switch
                {
                    PhaseState.OutOfDate => $"Out of date: {phases[PassPhases.IndexOf(phase.Id) - 1].Phase.Label} was run again after this result was made ({made}).",
                    PhaseState.Failed => $"The last run failed: {record!.Failure} This is the last good result ({made}).",
                    _ => record is null ? null : $"Made by {made}.",
                };
                var window = new StepResultWindow($"{phase.Label} — result", said, status.State is PhaseState.OutOfDate or PhaseState.Failed ? Tone.Warning : Tone.Neutral, result,
                    phase.Id == "filter" ? PassPhases.LeftOut : null, wrap: phase.Id == PassPhases.All[^1].Id);
                window.Show(this);
            };
            buttons.Children.Add(view);
            var run = new Button { Content = status.State == PhaseState.Done ? "Run again" : "Run", FontSize = 12, IsEnabled = canAct };
            ToolTip.SetTip(run, running ? "A pass is running." : why ?? "Asks what is not kept for these models, and reads the rest from the answers kept.");
            run.Click += async (_, _) => await StartSmartAsync(report, phase.Id);
            buttons.Children.Add(run);
            if (reuse is { Usable: > 0 } erasable)
            {
                var over = new Button { Content = "Start over", FontSize = 12, IsEnabled = canAct };
                ToolTip.SetTip(over, running ? "A pass is running." : why ?? "Deletes the answers kept for these models in this step, then asks them again.");
                over.Click += async (_, _) =>
                {
                    string models = string.Join(", ", phase.Kinds.Select(k => inputs.ChoiceOf(k).Choice?.Model).Where(m => m is not null).Distinct());
                    string body = $"{Composition.Amount(erasable.Usable, "answer", "answers")} of {phase.Label} for {models} will be deleted, then the step asks them again. "
                        + (phase.Id == PassPhases.All[^1].Id ? "" : "Steps after it become out of date. ") + "The game and its translation are not touched.";
                    if (!await ConfirmAsync($"Start {phase.Label} over?", body, "Start over")) return;
                    SmartGameState.DeletePhaseAnswers(folder, phase, context!, inputs.ChoiceOf);
                    await StartSmartAsync(report, phase.Id);
                };
                buttons.Children.Add(over);
            }

            row.Children.Add(buttons);
            if (!running && why is not null) row.Children.Add(Note(why, Tone.Warning));
            panel.Children.Add(row);
        }

        // what the last reading of the game's files was: measured, and what it could not read
        if (PhaseStore.ReadFacts(folder) is { } facts)
        {
            string unread = facts.NotRead.Count == 0 ? "" : $" {Composition.Amount(facts.NotRead.Count, "thing", "things")} not read: {string.Join("; ", facts.NotReadReasons)}.";
            panel.Children.Add(Note($"Reading the game's files took {PassProgress.Duration(TimeSpan.FromSeconds(facts.Seconds))} last time: {Composition.Amount(facts.Sources, "source", "sources")}.{unread}"));
        }

        return panel;
    }

    private static Control StepsBlock(SmartGameState state)
    {
        var panel = new StackPanel { Spacing = 8 };
        foreach (var kind in SmartKinds.All.Where(k => PassSteps.All.Any(s => s.Kind == k.Id)))
        {
            var steps = state.Steps.Where(s => s.Kind == kind.Id).ToList();
            int answers = steps.Sum(s => s.Answers);
            string said = answers == 0 ? "Not started" : $"{Composition.Amount(answers, "answer", "answers")} kept";
            var row = new StackPanel { Spacing = 2 };
            row.Children.Add(Row(kind.Label, new TextBlock { Text = said, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Foreground = Brush(answers == 0 ? "TextMuted" : "TextPrimary") }));
            if (steps.Select(s => s.Found).FirstOrDefault(f => f is not null) is { } found) row.Children.Add(Note(found));
            foreach (var bad in steps.SelectMany(s => s.Unreadable).Take(1)) row.Children.Add(Note("Unreadable line: " + bad, Tone.Warning));
            panel.Children.Add(row);
        }

        panel.Children.Add(state.LastReading is { } reading
            ? Note($"Last pass finished on {reading.At.LocalDateTime:yyyy-MM-dd HH:mm}.")
            : Note("The number of questions is known once the game's files are read."));
        return panel;
    }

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
            var all = smart.All is { IsSet: true } a ? $"{a.Model} (Reasoning {SmartEfforts.Label(a.Effort)})" : "Not set";
            int differ = smart.Kinds.Values.Count(k => k.IsSet);
            panel.Children.Add(Note($"All actions: {all}" + (differ > 0 ? $". {differ} {(differ == 1 ? "action differs" : "actions differ")}." : "")));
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
        block.Load(SmartOwnAll(path, decided), id => SmartOwn(path, decided).GetValueOrDefault(id));
        block.SetModels(held.Models);

        block.Changed += (_, _) =>
        {
            var shown = block.Read();
            held.OwnAll = SmartKindChoice.Same(shown.All, decided.SmartOwnAll) ? null : shown.All ?? new SmartKindChoice();
            held.Own = SameOwn(shown.Kinds, decided.SmartOwn) ? null : shown.Kinds;
            RedrawSmart(report);
        };
        UnityGameTranslator.Manager.Gui.Busy.OnClick(refresh, async () =>
        {
            if (server.Url is null) { Ui.Say(said, "There is no AI server to ask.", Tone.Warning); return; }
            var models = await new ModelListing(_smartProbe, said, gear).ReadAsync(server.Url, server.Key, asked: true);
            if (models is null) return;
            held.Models = models;
            held.ModelsSaid = $"{Composition.Amount(models.Count, "model", "models")} on this server.";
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
            preference.SmartOwnAll = SmartOwnAll(path, decided) is { IsSet: true } all ? all.Copy() : null;
            var own = SmartOwn(path, decided).Where(p => p.Value.IsSet).ToDictionary(p => p.Key, p => p.Value.Copy(), StringComparer.Ordinal);
            preference.SmartOwn = own.Count == 0 ? null : own;
            _preferences.Set(path, preference);
            held.UseDefaults = null; held.OwnAll = null; held.Own = null;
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

        return new SmartPassInputs(report.Game.Runtime, path, estimate, UnityGameTranslator.Manager.Core.GameFiles.GameInventory.MemoryLeft(),
            SmartServers.For(_settings.Current.Smart, _settings.Current.AiUrl, _settings.Current.AiApiKey), kind => SmartChoiceOf(path, decided, kind),
            Languages.NameOf(SmartLanguagesOf(report, held).From), Languages.NameOf(SmartLanguagesOf(report, held).Into));
    }

    private Control StartBlock(GameReport report, GamePreference decided, SmartHeld held, SmartGameState state, SmartRun? run, string folder)
    {
        string path = report.Game.Path;
        var inputs = SmartInputs(report, decided, held);
        var refusals = SmartPassPlan.Refusals(inputs);
        bool running = run is { Running: true };
        var panel = new StackPanel { Spacing = 10 };
        var phases = PhaseStates.Of(folder);

        panel.Children.Add(Note("Memory: " + SmartPassPlan.MemoryLine(inputs.Estimate, inputs.FreeMemory)));

        // what a pass with the models chosen NOW can take up: « Continue » only when some kept answer is for them, and the line says how many (the others stay kept, unused)
        SmartReuse? reuse = Spaces.IsBlank(inputs.From) || Spaces.IsBlank(inputs.Into) ? null
            : SmartGameState.ReuseFor(folder, new PassContext(report.Game.Name, inputs.From!, inputs.Into!), inputs.ChoiceOf);
        bool continues = reuse is null ? state.Started : reuse.Usable > 0;
        var start = new Button { Content = continues ? "Continue" : "Start", Classes = { "primary" }, HorizontalAlignment = HorizontalAlignment.Left, IsVisible = !running };
        start.IsEnabled = refusals.Count == 0;
        ToolTip.SetTip(start, refusals.Count == 0 ? "Reads the game's files and asks the AI. What is answered is kept." : refusals[0].Text);
        start.Click += async (_, _) => await StartSmartAsync(report);

        // the way to begin again from nothing, where the choice is made: the same act as the one that deletes the answers (one confirmation, one place that does it)
        var begin = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { start } };
        if (state.Answers > 0 && !running) begin.Children.Add(DeleteAnswersButton(report, state, folder));
        panel.Children.Add(begin);
        if (!running && reuse is { } now && (now.Usable > 0 || now.Other > 0))
            panel.Children.Add(Note(now.Line));

        // each reason, with the way out: a control that cannot act says why, and where to go
        foreach (var refusal in refusals)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            line.Children.Add(new TextBlock { Text = refusal.Text, FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxWidth = 460, Foreground = Brush("StatusWarning"), VerticalAlignment = VerticalAlignment.Center });
            if (refusal.WayOut != SmartWayOut.None)
            {
                var way = new Button { Content = refusal.WayOut == SmartWayOut.OpenSmartDefaults ? "Open Smart defaults" : "Open Mod defaults", FontSize = 12 };
                way.Click += async (_, _) =>
                {
                    if (refusal.WayOut == SmartWayOut.OpenSmartDefaults) await OpenSmartDefaultsAsync(); else await OpenSettingsAsync();
                    RedrawSmart(report);
                };
                line.Children.Add(way);
            }
            panel.Children.Add(line);
        }

        if (running)
        {
            // the step in hand, question N of M, a bar, and at most how long is left at the pace measured in this run (nothing when nothing has been measured, or the total is not known)
            var trail = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap };
            var where = new TextBlock { FontSize = 12, Foreground = Brush("TextPrimary") };
            var bar = new ProgressBar { Minimum = 0, Maximum = 1, Height = 6, IsIndeterminate = true };
            var left = new TextBlock { FontSize = 12, Foreground = Brush("TextMuted") };
            void Show(ProgressSnapshot snap)
            {
                FillTrail(trail, phases, snap.Phase);
                var label = snap.Phase is null ? null : PassPhases.Of(snap.Phase)?.Label;
                where.Text = label is null ? "" : $"{label}: {snap.Words}";
                bar.IsIndeterminate = snap.Total is null;
                if (snap.Total is { } total && total > 0) bar.Value = Math.Min(1.0, (double)snap.Done / total);
                left.Text = snap.LeftWords ?? "";
                left.IsVisible = snap.LeftWords is not null;
            }

            run!.ShowSnap = Show;
            Show(run.Snap ?? new ProgressSnapshot(null, "", 0, null, null));
            var progress = new TextBlock { Text = run.Progress.Length > 0 ? run.Progress : "Starting…", FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = Brush("TextMuted") };
            run.Show = text => progress.Text = text;
            var stop = new Button { Content = "Stop", HorizontalAlignment = HorizontalAlignment.Left };
            stop.Click += (_, _) => { stop.IsEnabled = false; progress.Text = "Stopping…"; run.Stop.Cancel(); };

            // 🔴 When the server is not there the pass WAITS, and says so here, in the place of the wait for the model: the fact with its way out, when it tries again, and the one gesture that goes on at
            // once (the server was started, the key corrected in Smart defaults, which the pass reads again). Only Stop ends it.
            var fact = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = Brush("StatusWarning") };
            var again = new TextBlock { FontSize = 12, Foreground = Brush("TextMuted") };
            var retry = new Button { Content = "Retry now", HorizontalAlignment = HorizontalAlignment.Left };
            retry.Click += (_, _) => run.Wait.RetryNow();
            var attention = new StackPanel { Spacing = 6, IsVisible = false, Children = { fact, again, retry } };
            void ShowAttention(PassAttention? now)
            {
                attention.IsVisible = now is not null;
                progress.IsVisible = now is null;
                if (now is null) return;
                fact.Text = now.Fact;
                again.Text = now.SecondsLeft is { } seconds ? $"Trying again in {seconds} s" : "";
                again.IsVisible = now.SecondsLeft is not null;
            }

            run.ShowAttention = ShowAttention;
            ShowAttention(run.Attention);
            panel.Children.Add(trail);
            panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { new SpinningGear(string.Empty, size: 18), where } });
            panel.Children.Add(bar);
            panel.Children.Add(left);
            panel.Children.Add(attention);
            panel.Children.Add(progress);
            panel.Children.Add(stop);
        }
        else if (run?.Outcome is null && phases.Any(p => p.State != PhaseState.NotRun))
        {
            // a pass that is not running and has left something: where the steps stand, in order
            var idle = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap };
            FillTrail(idle, phases, null);
            panel.Children.Add(idle);
        }
        else if (run?.Outcome is { } outcome)
        {
            var finished = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap };
            FillTrail(finished, PhaseStates.Of(folder), null);
            panel.Children.Add(finished);
            if (outcome.Said is { } said) panel.Children.Add(Callout(said, outcome.Stopped ? Tone.Warning : Tone.Error));
            else if (outcome.PhaseDone is { } doneId && PhaseStore.Read(folder).TryGetValue(doneId, out var doneRecord))
                panel.Children.Add(Callout($"{PassPhases.Of(doneId)!.Label}: done. {PassPhases.CountWords(doneId, doneRecord.Count)}.", Tone.Success));
            else if (outcome.Result is { } result) panel.Children.Add(Callout($"Done: {result.File.Lines.Count} lines, {result.File.Skipped.Count} left out.", Tone.Success));
            foreach (var (step, asked, reused, unanswered) in outcome.Asked)
                panel.Children.Add(Note($"{SmartKinds.Of(PassSteps.Of(step)?.Kind ?? step)?.Label ?? step}: {asked} asked, {reused} already answered" + (unanswered > 0 ? $", {unanswered} nobody could answer" : "")));
        }

        return panel;
    }

    private async Task StartSmartAsync(GameReport report, string? through = null)
    {
        string path = report.Game.Path;
        var decided = _preferences.Read(path);
        var held = HeldSmart(path);
        var inputs = SmartInputs(report, decided, held);
        if (SmartPassPlan.Refusals(inputs, through is null ? null : PassPhases.Of(through)!.Kinds.ToList()).Count > 0) return;

        var run = new SmartRun { Running = true };
        _smartRuns[path] = run;
        RedrawSmart(report);

        var request = new SmartPassRequest(path, report.Game.Name, report.Game.SteamAppId, inputs.From!, inputs.Into!, SmartGameState.Folder(_platform, path), _smartProbe,
            inputs.Server, inputs.ChoiceOf, Through: through, Progress: run.Pass,
            Wait: run.Wait, ServerNow: () => SmartServers.For(_settings.Current.Smart, _settings.Current.AiUrl, _settings.Current.AiApiKey));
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
            Dispatcher.UIThread.Post(() => { run.SnapPosted = false; if (run.Snap is { } latest) run.ShowSnap?.Invoke(latest); }, DispatcherPriority.Background);
        };

        SmartPassOutcome outcome;
        try
        {
            outcome = await Task.Run(() => SmartPassRunner.Run(request, line =>
            {
                run.Progress = line;
                if (run.Posted) return;
                run.Posted = true;
                Dispatcher.UIThread.Post(() => { run.Posted = false; run.Show?.Invoke(run.Progress); }, DispatcherPriority.Background);
            }, run.Stop.Token));
        }
        catch (Exception ex)
        {
            // the boundary of a pass run off this thread: whatever broke is said to the person and kept in the journal; what was answered stays
            Faults.Say("MainWindow.StartSmartAsync", ex, report.Game.Name);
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

    /// <summary>The page again where the person is, when it is the one on screen: an act on the card replaces it in place.</summary>
    private void RedrawSmart(GameReport report)
    {
        if (_shownReport is { } shown && shown.Game.Path == report.Game.Path && _gameTab == GameTab.Smart) ShowTabBody(shown, inPlace: true);
    }

    // ── The file a pass leaves, and the only act that puts it in the game ────────────────────

    private Control ResultBlock(GameReport report, SmartGameState state, string folder)
    {
        string file = Path.Combine(folder, "translation.json");
        var panel = new StackPanel { Spacing = 10 };
        string? fileLine = state.LastReading?.Lines.FirstOrDefault(l => l.StartsWith("file:", StringComparison.Ordinal));
        panel.Children.Add(Note(fileLine is null ? "A translation file is ready." : "A translation file is ready (" + fileLine.Substring("file: ".Length) + ")."));
        panel.Children.Add(Note("It starts a translation line of its own: it is not linked to a published one."));

        var descriptor = InstalledDescriptor(report);
        var standing = ServerIdentity.For(_settings.Current, report.SiteAccount, BuildInfo.ApiBaseUrl);
        bool running = _running.IsRunning(report.Game);
        bool ready = report.InstalledPluginVersion is not null && descriptor is not null && !running && standing.CanWriteLocally;

        var apply = ScopeMark.Marked(EditSide.Local, "Apply (1)", ready);
        apply.Classes.Add("primary");
        ToolTip.SetTip(apply, report.InstalledPluginVersion is null ? "Install UGT Mod in this game first."
            : running ? GameWrites.RunningRefusal
            : standing.Reason ?? "Puts this translation in this game. What is there now is backed up first.");
        apply.Click += async (_, _) => await ApplySmartFileAsync(report, file);
        panel.Children.Add(apply);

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

    private async Task ApplySmartFileAsync(GameReport report, string file)
    {
        var descriptor = InstalledDescriptor(report);
        if (descriptor is null) return;

        string json = await File.ReadAllTextAsync(file);
        var body = new StackPanel { Spacing = 6 };
        if (report.LocalTranslation is { } local)
        {
            if (report.LinesAtStake is > 0 and var atStake)
                body.Children.Add(new TextBlock
                {
                    Text = $"This game has {Composition.Amount(atStake, "unpublished line", "unpublished lines")}. They are backed up, but this game will stop using them.",
                    TextWrapping = TextWrapping.Wrap, Foreground = Brush("StatusWarning"),
                });
            else if (local.EntryCount > 0)
                body.Children.Add(new TextBlock
                {
                    Text = $"The {Composition.Amount(local.EntryCount, "line", "lines")} in this game will be replaced. The current file is backed up.",
                    TextWrapping = TextWrapping.Wrap, Foreground = Brush("TextSecondary"),
                });
        }

        body.Children.Add(new TextBlock { Text = "This translation starts a line of its own: it is not linked to a published one.", TextWrapping = TextWrapping.Wrap, Foreground = Brush("TextSecondary"), FontSize = 12 });
        var configured = LocalTranslationProbe.ReadTargetLanguage(report.Game.Path, descriptor);
        var held = HeldSmart(report.Game.Path);
        if (!string.IsNullOrWhiteSpace(configured) && SmartLanguagesOf(report, held).Into is { } into && !string.Equals(Languages.CodeOf(configured), into, StringComparison.OrdinalIgnoreCase))
            body.Children.Add(new TextBlock { Text = $"This game is set to {configured}, and this translation is in {Languages.NameOf(into)}. Change the game's language in Set up.", TextWrapping = TextWrapping.Wrap, Foreground = Brush("StatusWarning"), FontSize = 12 });

        string verb = report.LocalTranslation is not null ? "Replace" : "Apply";
        string title = report.LocalTranslation is not null ? $"Replace the translation in {report.Game.Name}?" : $"Put this translation in {report.Game.Name}?";
        if (!await ConfirmAsync(title, body, verb)) return;

        var installer = new TranslationInstaller(_platform);
        var written = installer.Install(report.Game, descriptor, json, serverHash: null, installedFrom: "UGT Manager (Smart)",
                                        languages: (SmartLanguagesOf(report, held).From, SmartLanguagesOf(report, held).Into));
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
        if (withDelete && state.Answers > 0) panel.Children.Add(DeleteAnswersButton(report, state, folder));
        return panel;
    }

    /// <summary>The act that deletes every answer kept for a game, with its confirmation: the one place that does it, shown beside the button that starts a pass.</summary>
    private Button DeleteAnswersButton(GameReport report, SmartGameState state, string folder)
    {
        string size = state.Bytes < 1024 * 1024 ? $"{Math.Max(1, state.Bytes / 1024):N0} KB" : $"{state.Bytes / 1048576.0:N1} MB";
        var delete = new Button { Content = "Delete recorded answers" };
        ToolTip.SetTip(delete, "Deletes the answers kept for this game, whichever model gave them. The next pass asks every question again.");
        delete.Click += async (_, _) =>
        {
            var body = $"{Composition.Amount(state.Answers, "answer", "answers")} ({size}) will be deleted. The game and its translation are not touched. The next pass asks every question again.";
            if (!await ConfirmAsync("Delete recorded answers?", body, "Delete")) return;
            SmartGameState.DeleteAnswers(folder);
            _smartRuns.Remove(report.Game.Path);
            RedrawSmart(report);
        };
        return delete;
    }
}
