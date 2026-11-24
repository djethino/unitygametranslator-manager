using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Detection;
using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.Install;
using UnityGameTranslator.Manager.Core.Model;
using UnityGameTranslator.Manager.Core.Settings;
using static UnityGameTranslator.Manager.Gui.Ui;

namespace UnityGameTranslator.Manager.Gui;

/// <summary>
/// THE SMART CARD — the start of a pass and its steps in ONE card, always open (the person's own sketch, 2026-11-15). At its head the gestures of the whole chain (Start all / Resume / Pause, Reset);
/// below it one block per step, each with its title, its state, its gestures and, while it runs, the task in hand and how far it is. What each gesture is, and why one is not offered, is decided
/// in <see cref="SmartCard"/> (pure, checked); this file only draws it.
///
/// Two SCOPES, never mixed up: the head runs the chain, a step's block acts on that step alone and stops. Both go through the same engine (<c>StartSmartAsync</c>, `through` absent or the step).
/// A step that is finished, waiting, or neither the one in hand nor the next to run is folded to one line; what moves (the task, the count, the bar) is updated in place, never by drawing the page again.
/// </summary>
public partial class MainWindow
{
    /// <summary>What a pass of an operation is asked to do, as the card reads it: the two languages and the model of each kind; and, for the extraction, what it asks of the machine.</summary>
    private sealed record PassNeeds(string? From, string? Into, Func<string, SmartChoice> ChoiceOf, SmartPassInputs? Extraction);

    private Control PassCard(GameReport report, GamePreference decided, SmartHeld held, SmartGameState state, SmartRun? run, string folder, SmartOperation operation)
    {
        string path = report.Game.Path;
        PassNeeds needs;
        IReadOnlyList<SmartRefusal> refusals;
        if (operation == SmartOperations.Optimization)
        {
            var wanted = OptimizationInputs(report, decided);
            needs = new PassNeeds(wanted.From, wanted.Into, wanted.ChoiceOf, null);
            refusals = OptimizationPlan.Refusals(wanted);
        }
        else
        {
            var inputs = SmartInputs(report, decided, held);
            needs = new PassNeeds(inputs.From, inputs.Into, inputs.ChoiceOf, inputs);
            refusals = SmartPassPlan.Refusals(inputs);
        }

        string? refusal = refusals.Count > 0 ? refusals[0].Text : null;
        var phases = PhaseStates.Of(operation, folder, operation == SmartOperations.Extraction && HeldTranslation(report) is not null ? SmartStartOf(path) : null);
        bool known = !Spaces.IsBlank(needs.From) && !Spaces.IsBlank(needs.Into);
        // the same context the pass is started with, line settings included: answers made with another warmth or another context are another question's
        var context = known ? new PassContext(report.Game.Name, needs.From!, needs.Into!, SmartLinesOf(report, decided)) : null;
        var kept = new Dictionary<string, SmartReuse?>();
        foreach (var status in phases) kept[status.Phase.Id] = context is null ? null : SmartGameState.ReuseFor(folder, operation, context, needs.ChoiceOf, status.Phase.Steps);
        var withAnswers = phases.Where(p => kept[p.Phase.Id] is { Usable: > 0 }).ToDictionary(p => p.Phase.Id, p => kept[p.Phase.Id]!.Usable, StringComparer.Ordinal);

        bool running = run is { Running: true };
        var scope = !running ? RunScope.None : run!.Through is null ? RunScope.Whole : RunScope.Step;
        string? hereNow = !running ? null : run!.Snap?.Phase ?? run.Through;
        if (run is not null) run.DrawnPhase = hereNow;
        // a game running greys every gesture that starts a pass, with the reason; the window draws the page again, in place, when the game closes
        string? gameNow = RunningGameNameNow();
        var head = SmartCard.Head(operation, phases, state.Answers, scope, hereNow, refusal, gameNow);
        var steps = SmartCard.Steps(operation, phases, withAnswers, scope, hereNow, refusal, gameNow);

        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(HeadBlock(report, state, folder, run, head, needs, operation));
        if (running && run!.ResumedNote is { } resumed) panel.Children.Add(Note(resumed));

        // each reason a run cannot start, with the way out: a control that cannot act says why, and where to go
        foreach (var why in refusals)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            line.Children.Add(new TextBlock { Text = why.Text, FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxWidth = 460, Foreground = Brush("StatusWarning"), VerticalAlignment = VerticalAlignment.Center });
            if (why.WayOut != SmartWayOut.None)
            {
                var way = new Button { Content = why.WayOut == SmartWayOut.OpenSmartDefaults ? "Open Smart defaults" : "Open Mod defaults", FontSize = 12 };
                way.Click += async (_, _) =>
                {
                    if (why.WayOut == SmartWayOut.OpenSmartDefaults) await OpenSmartDefaultsAsync(); else await OpenSettingsAsync();
                    RedrawSmart(report);
                };
                line.Children.Add(way);
            }

            panel.Children.Add(line);
        }

        // what the last pass said, once it is over: paused, a gap, a failure, or done
        // 🔴 a pass that ended well is announced done only for the start it was made for: once another start is ticked, the line below says what is to be redone, and a green « Done » would say the opposite
        bool forThisStart = operation == SmartOperations.Optimization || HeldTranslation(report) is null || SmartStarts.Recorded(folder) == SmartStartOf(path);
        if (!running && run?.Outcome is { } outcome)
        {
            if (outcome.Said is { } said) panel.Children.Add(Callout(said, outcome.Stopped ? Tone.Warning : Tone.Error));
            else if (!forThisStart) { }
            else if (outcome.PhaseDone is { } doneId && PhaseStore.Read(folder).TryGetValue(doneId, out var doneRecord))
                panel.Children.Add(Callout($"{operation.TitleOf(doneId)}: finished. {operation.CountWords(doneId, doneRecord.Count)}.", Tone.Success));
            else if (outcome.Result is { } result) panel.Children.Add(Callout($"Done: {result.File.Lines.Count} lines, {result.File.Skipped.Count} left out.", Tone.Success));
            else if (outcome.Done is { } finished) panel.Children.Add(Callout(finished, Tone.Success));
        }

        foreach (var step in steps) panel.Children.Add(StepBlock(report, held, folder, run, step, phases[step.Number - 1], kept[step.Phase.Id], needs, context, phases, operation));
        return panel;
    }

    // ── The head: the chain ──────────────────────────────────────────────────────────────────

    private Control HeadBlock(GameReport report, SmartGameState state, string folder, SmartRun? run, CardHead head, PassNeeds needs, SmartOperation operation)
    {
        var block = new StackPanel { Spacing = 6 };
        var row = new DockPanel();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        DockPanel.SetDock(buttons, Dock.Right);
        foreach (var gesture in head.Gestures)
        {
            var button = new Button { Content = gesture.Verb, Classes = { gesture.Verb is "Reset" ? "secondary" : "primary" }, IsEnabled = gesture.WhyNot is null };
            ToolTip.SetTip(button, gesture.WhyNot ?? gesture.Scope);
            button.Click += async (_, _) =>
            {
                switch (gesture.Verb)
                {
                    case "Pause": button.IsEnabled = false; button.Content = "Pausing…"; run?.Stop.Cancel(); break;
                    case "Reset": await ResetAllAsync(report, state, folder, operation); break;
                    default: await StartPassAsync(report, operation); break;
                }
            };
            buttons.Children.Add(button);
        }

        row.Children.Add(buttons);
        row.Children.Add(new TextBlock { Text = head.State, FontWeight = Avalonia.Media.FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Foreground = Brush("TextPrimary") });
        block.Children.Add(row);

        // the clock of the pass, under its state: started, resumed, ended, how long this run and the pass in all (PassTimes.Line); read again every second while it runs
        var clockLine = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = Brush("TextSecondary") };
        void ShowClock()
        {
            var time = run is { Running: true } ? (run.Snap ?? run.Pass.Snapshot()).Time : PassTimes.Read(folder);
            clockLine.Text = time is null ? "" : PassTimes.Line(time, DateTimeOffset.Now, run is { Running: true });
            clockLine.IsVisible = clockLine.Text.Length > 0;
        }

        ShowClock();
        block.Children.Add(clockLine);
        if (run is { Running: true })
        {
            var ticking = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            ticking.Tick += (_, _) => { if (!run.Running) ticking.Stop(); else ShowClock(); };
            clockLine.AttachedToVisualTree += (_, _) => ticking.Start();
            clockLine.DetachedFromVisualTree += (_, _) => ticking.Stop();
        }

        // 🔴 where the eye lands says how far the pass is, as the step says it (the same words, SmartCard.CountLine) and the silence of the question in hand; kept as the pass goes
        if (run is { Running: true })
        {
            var headCount = new TextBlock { FontSize = 12, Foreground = Brush("TextPrimary") };
            var headBar = new ProgressBar { Minimum = 0, Maximum = 1, Height = 6, IsIndeterminate = true };
            var headSilent = new TextBlock { FontSize = 12, Foreground = Brush("StatusWarning") };
            var live = new StackPanel { Spacing = 4, IsVisible = false, Children = { headCount, headBar, headSilent } };
            void ShowHead(ProgressSnapshot snap)
            {
                live.IsVisible = snap.Phase is not null;
                headCount.Text = SmartCard.CountLine(snap);
                headBar.IsIndeterminate = SmartCard.StepFraction(snap) is null;
                headBar.Value = SmartCard.StepFraction(snap) ?? 0;
                headSilent.Text = SmartCard.SilentLine(snap);
                headSilent.IsVisible = headSilent.Text.Length > 0;
            }

            run.ShowHead = ShowHead;
            ShowHead(run.Snap ?? run.Pass.Snapshot());
            block.Children.Add(live);
        }
        if (head.Why is { } why) block.Children.Add(Note(why, Tone.Neutral));

        string size = state.Bytes < 1024 * 1024 ? $"{Math.Max(1, state.Bytes / 1024):N0} KB" : $"{state.Bytes / 1048576.0:N1} MB";
        var facts = new List<string> { state.Answers == 0 ? "No answer is kept for this game." : $"{Composition.Amount(state.Answers, "answer", "answers")} kept ({size}), on this computer, never sent." };
        if (needs.Extraction is { } machine) facts.Add(SmartPassPlan.MemoryLine(machine.Estimate, machine.FreeMemory));
        block.Children.Add(Note(string.Join(" · ", facts)));

        // the reading of the game's files comes before every step of the extraction: said here, with what it could not read (the optimization reads one file, which is its first step)
        if (operation != SmartOperations.Extraction) { }
        else if (PhaseStore.ReadFacts(folder) is { } reading)
        {
            string unread = reading.NotRead.Count == 0 ? "" : $" · {Composition.Amount(reading.NotRead.Count, "thing", "things")} not read: {string.Join("; ", reading.NotReadReasons)}";
            block.Children.Add(Note($"Read the game's files: {Composition.Amount(reading.Sources, "source", "sources")}, {PassProgress.Duration(TimeSpan.FromSeconds(reading.Seconds))} last time{unread}. Every Start reads them again."));
        }
        else if (operation == SmartOperations.Extraction) block.Children.Add(Note("The game's files are read at the start of every run."));

        return block;
    }

    /// <summary>The act that deletes every answer kept for a game, with its confirmation: the one place that does it.</summary>
    private async Task ResetAllAsync(GameReport report, SmartGameState state, string folder, SmartOperation operation)
    {
        string size = state.Bytes < 1024 * 1024 ? $"{Math.Max(1, state.Bytes / 1024):N0} KB" : $"{state.Bytes / 1048576.0:N1} MB";
        var body = $"{Composition.Amount(state.Answers, "answer", "answers")} ({size}) will be deleted, whichever model gave them. The game and its translation are not touched. The next run asks every question again.";
        if (!await ConfirmAsync("Reset every step?", body, "Reset")) return;
        SmartGameState.DeleteAnswers(folder, operation);
        _smartRuns.Remove(RunKey(report.Game.Path, operation));
        RedrawSmart(report);
    }

    // ── A step ───────────────────────────────────────────────────────────────────────────────

    private Control StepBlock(GameReport report, SmartHeld held, string folder, SmartRun? run, CardStep step, PhaseStatus status, SmartReuse? kept, PassNeeds needs, PassContext? context, IReadOnlyList<PhaseStatus> phases, SmartOperation operation)
    {
        var phase = step.Phase;
        var record = status.Record;
        bool hereNow = step.Gestures.Any(g => g.Verb == "Pause");
        var block = new StackPanel { Spacing = 6 };

        // the line that is always there: number and title, state, gestures
        var head = new DockPanel();
        var gestures = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        DockPanel.SetDock(gestures, Dock.Right);
        foreach (var gesture in step.Gestures)
        {
            var button = new Button { Content = gesture.Verb, FontSize = 12, IsEnabled = gesture.WhyNot is null };
            ToolTip.SetTip(button, gesture.WhyNot ?? gesture.Scope);
            button.Click += async (_, _) =>
            {
                if (gesture.Verb == "Pause") { button.IsEnabled = false; button.Content = "Pausing…"; run?.Stop.Cancel(); }
                else
                {
                    // « Ask again (N) »: the questions the model could not answer are forgotten for this step, so its run asks them, and nothing else (every answer is kept)
                    if (gesture.Verb.StartsWith("Ask again", StringComparison.Ordinal)) SmartGameState.ForgetLeft(folder, phase, operation.Phases);
                    await StartPassAsync(report, operation, phase.Id);
                }
            };
            gestures.Children.Add(button);
        }

        // View shows a RESULT: one the step's own record gave, with something in it (a file with no line is not a result), never one a file left from a pass that did not record its steps
        PhaseResult? result = record is { Given.Length: > 0 } ? operation == SmartOperations.Extraction && phase.Id == operation.Last.Id ? SmartGameState.TranslationRows(folder) : PhaseStore.ReadResult(folder, phase.Id) : null;
        if (result is { Rows.Count: 0 }) result = null;
        if (result is not null && !hereNow) gestures.Children.Add(ViewButton(phase, status, phases, record, result, operation, folder));
        head.Children.Add(gestures);

        var title = new TextBlock { Text = $"{step.Number}  {step.Title}", FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, Foreground = Brush(step.Tone == CardTone.Muted ? "TextMuted" : "TextPrimary") };
        head.Children.Add(title);
        var header = new StackPanel { Spacing = 2, HorizontalAlignment = HorizontalAlignment.Stretch };
        header.Children.Add(head);

        string tone = step.Tone switch { CardTone.Good => "TextPrimary", CardTone.Warning => "StatusWarning", CardTone.Muted => "TextMuted", _ => "TextSecondary" };
        string said = step.State + (status.State == PhaseState.Done && record is not null ? $" · {operation.CountWords(phase.Id, record.Count)}" : "");
        header.Children.Add(new TextBlock { Text = said, FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = Brush(tone) });
        if (step.Why is { } why) header.Children.Add(Note(why, Tone.Warning));

        // the body of the fold: what moves while the step runs, then what is only wanted when the step is open
        if (hereNow && run is not null) block.Children.Add(RunningDetails(report, run, phase));

        // 🔴 WHAT the step left without an answer, by name, and what it changes in the game (user, 2026-11-22: « on ne sait pas de quoi tu parles ni si c'est grave »)
        if (!hereNow && step.Left is { Count: > 0 } left && step.LeftEffect is { } effect)
        {
            var leftBox = new StackPanel { Spacing = 2 };
            leftBox.Children.Add(new TextBlock { Text = effect, FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = Brush("TextSecondary") });
            foreach (var item in left)
                leftBox.Children.Add(new TextBlock
                {
                    Text = $"• {(item.About.Length == 0 ? "(an empty text)" : UnityGameTranslator.Manager.Core.GameFiles.GameUnits.Clip(item.About.Replace("\r", "").Replace("\n", " ⏎ "), 140))}" + (item.Final ? "" : " — the AI server gave no answer"),
                    FontSize = 11, TextWrapping = TextWrapping.Wrap, Foreground = Brush("TextMuted"),
                });
            block.Children.Add(leftBox);
        }

        // 🔴 WHAT the step would have changed in a line a person stands behind: listed, with the line, and never written (user, 2026-11-24)
        if (!hereNow && operation == SmartOperations.Optimization && status.State == PhaseState.Done && ReviewBox(folder, phase.Id) is { } review) block.Children.Add(review);

        // what is shown only when the step is open: the model (and where to change it), what it needs of a model, what is kept, Reset
        var details = new StackPanel { Spacing = 4 };
        var models = string.Join(", ", phase.Kinds.Select(k => needs.ChoiceOf(k).Choice?.Model).Where(m => m is not null).Distinct());
        if (!phase.AsksAModel)
            details.Children.Add(new TextBlock { Text = "Asks nothing of the AI.", FontSize = 12, Foreground = Brush("TextSecondary") });
        else
        {
            var modelLine = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            modelLine.Children.Add(new TextBlock { Text = "Model: " + (models.Length > 0 ? models : "none chosen"), FontSize = 12, Foreground = Brush("TextSecondary"), VerticalAlignment = VerticalAlignment.Center });
            var change = new Button { Content = "Change", FontSize = 11 };
            ToolTip.SetTip(change, "Opens Smart defaults, where the model of each kind of action is chosen.");
            change.Click += async (_, _) => { await OpenSmartDefaultsAsync(); RedrawSmart(report); };
            modelLine.Children.Add(change);
            details.Children.Add(modelLine);
            var asks = phase.Kinds.SelectMany(k => SmartKinds.Of(k)?.Needs ?? Array.Empty<string>()).Distinct().ToList();
            if (asks.Count > 0) details.Children.Add(new TextBlock { Text = "Needs: " + string.Join(" · ", asks), FontSize = 11, Foreground = Brush("TextMuted") });
        }
        if (status.State == PhaseState.Done && record is not null) details.Children.Add(Note($"Made by {ModelWords(record)}, {WhenWords(record.At)}."));
        if (status.State == PhaseState.Failed && record is { Given.Length: > 0 }) details.Children.Add(Note($"Last good result: {ModelWords(record)}, {WhenWords(record.At)}, {operation.CountWords(phase.Id, record.Count)}."));
        if (kept is { } reuse && (reuse.Usable > 0 || reuse.Other > 0)) details.Children.Add(Note(reuse.Line));

        if (step.CanReset && kept is { Usable: > 0 } erasable && context is not null)
        {
            var reset = new Button { Content = "Reset", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Left };
            ToolTip.SetTip(reset, "Deletes the answers kept for this step and these models. The steps after it stay, out of date.");
            reset.Click += async (_, _) =>
            {
                string body = $"{Composition.Amount(erasable.Usable, "answer", "answers")} of step {step.Number} ({step.Title}) for {models} will be deleted. {SmartCard.ResetWarning(operation, phases, phase.Id)} The game and its translation are not touched.";
                if (!await ConfirmAsync($"Reset step {step.Number}?", body.Replace("  ", " "), "Reset")) return;
                SmartGameState.DeletePhaseAnswers(folder, phase, context, needs.ChoiceOf);
                RedrawSmart(report);
            };
            details.Children.Add(reset);
        }
        else if (step.WhyNotReset is { } whyNot && status.State != PhaseState.NotRun) details.Children.Add(Note(whyNot));

        block.Children.Add(details);

        // 🔴 the ordinary Expander, with the theme's colours and its motion: no second way to fold. A step that the PASS opens (the one that starts, the one that fails) is built already open; what the
        // person opens or folds is kept for the session, and never makes the page be drawn again.
        // inside the card it has no frame of its own (a local style, not a second theme): the card is the surface, the line of the step is the header
        // 🔴 while a pass runs only the step in hand is open: the finished ones say what they are on their own line, and their detail is no reason for the one that runs to fall under the window
        // (user, 2026-11-15). Outside a pass: a step the PASS puts the person at (that failed, that is next) is open, what they opened is where they left it. What the pass decides is never kept as theirs.
        bool passRuns = run is { Running: true };
        var fold = Remembering(new Expander
        {
            Header = header, Content = block, HorizontalAlignment = HorizontalAlignment.Stretch,
            Background = Brushes.Transparent, BorderThickness = new Avalonia.Thickness(0), Padding = new Avalonia.Thickness(0, 4, 0, 8),
        }, $"smart-step-{phase.Id}", SmartCard.FoldSetByPass(passRuns, hereNow, step.Open));

        // brought into view ONCE, when the step in hand changes: not at every fragment, which would take the scroll from the person
        if (hereNow && run is not null && run.BroughtPhase != phase.Id)
        {
            run.BroughtPhase = phase.Id;
            fold.AttachedToVisualTree += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() => fold.BringIntoView(), Avalonia.Threading.DispatcherPriority.Background);
        }

        return fold;
    }

    /// <summary>Which step of the optimization a line « to review » belongs to: the one that found it.</summary>
    private static string ReviewPhaseOf(string kind) => kind switch { "template" => "templates", "link" or "line" => "links", _ => "controls" };

    /// <summary>
    /// « To review »: what the step would have changed in a line a person stands behind, or in a line of the machine's they linked — the line and what, said, the way a step's questions with no answer are (<see cref="StepBlock"/>).
    /// A scroll holds a long list; nothing is cut. Null when the step has nothing to say.
    /// </summary>
    private Control? ReviewBox(string folder, string phaseId)
    {
        var items = OptimizationFiles.ReadToReview(folder).Where(t => ReviewPhaseOf(t.Kind) == phaseId).ToList();
        if (items.Count == 0) return null;
        var list = new StackPanel { Spacing = 2 };
        foreach (var item in items)
            list.Children.Add(new TextBlock
            {
                Text = $"• {(item.Key.Length == 0 ? "(an empty text)" : UnityGameTranslator.Manager.Core.GameFiles.GameUnits.Clip(item.Key.Replace("\r", "").Replace("\n", " ⏎ "), 140))} — {item.Why}",
                FontSize = 11, TextWrapping = TextWrapping.Wrap, Foreground = Brush("TextMuted"),
            });
        var box = new StackPanel { Spacing = 2 };
        box.Children.Add(new TextBlock { Text = $"To review: {Composition.Amount(items.Count, "line", "lines")}", FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = Brush("StatusWarning") });
        box.Children.Add(new TextBlock { Text = "These lines are not changed.", FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = Brush("TextSecondary") });
        box.Children.Add(new ScrollViewer { MaxHeight = 240, Content = list, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
        return box;
    }

    /// <summary>What a person looks at while a step runs: the task in hand (the state of the model, or the wait for the server with its gesture), how far it is, and what has no answer so far. Updated in place.</summary>
    private Control RunningDetails(GameReport report, SmartRun run, PassPhase phase)
    {
        var panel = new StackPanel { Spacing = 4 };
        var task = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = Brush("TextPrimary") };
        var count = new TextBlock { FontSize = 12, Foreground = Brush("TextPrimary") };
        var bar = new ProgressBar { Minimum = 0, Maximum = 1, Height = 6, IsIndeterminate = true };
        var left = new TextBlock { FontSize = 12, Foreground = Brush("TextMuted") };
        var gaps = new TextBlock { FontSize = 12, Foreground = Brush("StatusWarning") };
        // the question in hand has said nothing for this long: the fact, read again every second (a display clock, nothing is done by it)
        var silent = new TextBlock { FontSize = 12, Foreground = Brush("StatusWarning") };

        // the wait for the server: the fact, when it tries again, and the one gesture that goes on at once (the server was started, the key corrected in Smart defaults, which the pass reads again)
        var fact = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = Brush("StatusWarning") };
        var again = new TextBlock { FontSize = 12, Foreground = Brush("TextMuted") };
        var retry = new Button { Content = "Retry now", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Left };
        retry.Click += (_, _) => run.Wait.RetryNow();
        var attention = new StackPanel { Spacing = 4, IsVisible = false, Children = { fact, again, retry } };

        void ShowAttention(PassAttention? now)
        {
            attention.IsVisible = now is not null;
            task.IsVisible = now is null;
            silent.IsVisible = now is null && silent.Text is { Length: > 0 };
            if (now is null) return;
            fact.Text = now.Fact;
            again.Text = now.SecondsLeft is { } seconds ? $"Trying again in {seconds} s" : "";
            again.IsVisible = now.SecondsLeft is not null;
        }

        void Show(ProgressSnapshot snap)
        {
            string kind = snap.Stage is null ? "" : SmartKinds.Of(PassSteps.Of(snap.Stage)?.Kind ?? snap.Stage)?.Label ?? snap.Stage;
            run.ShowHead?.Invoke(snap);
            task.Text = SmartCard.Rereading(snap) ? SmartCard.RereadingTask
                : "Current task: " + (kind.Length == 0 ? "starting" : kind) + (snap.Task is { } doing ? " — " + doing : "");
            bar.IsIndeterminate = SmartCard.StepFraction(snap) is null;
            bar.Value = SmartCard.StepFraction(snap) ?? 0;

            count.Text = SmartCard.CountLine(snap);

            silent.Text = SmartCard.SilentLine(snap);
            silent.IsVisible = silent.Text.Length > 0 && !attention.IsVisible;
            left.Text = snap.LeftWords ?? "";
            left.IsVisible = snap.LeftWords is not null;
            gaps.Text = snap.Unanswered > 0 ? $"{Composition.Amount(snap.Unanswered, "question has", "questions have")} no answer so far" : "";
            gaps.IsVisible = snap.Unanswered > 0;
            // the step in hand changed (a whole pass goes on to the next): the page is drawn again, in place, with the next one open
            if (snap.Phase is { } now && now != phase.Id) RedrawSmart(report);
        }

        run.ShowSnap = Show;
        run.ShowAttention = ShowAttention;
        Show(run.Snap ?? new ProgressSnapshot(phase.Id, "question", 0, null, null));
        ShowAttention(run.Attention);
        panel.Children.Add(task);
        panel.Children.Add(attention);
        panel.Children.Add(count);
        panel.Children.Add(bar);
        panel.Children.Add(left);
        panel.Children.Add(silent);
        panel.Children.Add(gaps);

        // 🔴 « about 2 s left » stood for four minutes over a question that received nothing: the picture is read again every second WHILE the pass runs, so what it says about time is never older than a second
        var clock = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        clock.Tick += (_, _) => { if (!run.Running) clock.Stop(); else Show(run.Pass.Snapshot()); };
        panel.AttachedToVisualTree += (_, _) => clock.Start();
        panel.DetachedFromVisualTree += (_, _) => clock.Stop();
        return panel;
    }

    /// <summary>The result windows open now, by the game's pass folder, the operation and the step: one each.</summary>
    private readonly Dictionary<string, Window> _stepResults = new(StringComparer.Ordinal);

    private Button ViewButton(PassPhase phase, PhaseStatus status, IReadOnlyList<PhaseStatus> phases, PhaseRecord? record, PhaseResult result, SmartOperation operation, string folder)
    {
        var view = new Button { Content = "View", FontSize = 12 };
        ToolTip.SetTip(view, "Shows what this step left, beside this window.");
        view.Click += (_, _) =>
        {
            string made = record is null ? "" : $"{ModelWords(record)}, {WhenWords(record.At)}";
            string? said = status.State switch
            {
                PhaseState.OutOfDate => $"Out of date: {phases[operation.IndexOf(phase.Id) - 1].Phase.Label} was run again after this result was made ({made}).",
                PhaseState.Failed => $"The last run failed: {record!.Failure} This is the last good result ({made}).",
                _ => record is null ? null : $"Made by {made}.",
            };
            // one window per step's result: a second click brings the open one to the front (user, 2026-11-24, panels opened twice)
            string title = $"{phase.Label} — result";
            string key = folder + "\u0001" + operation.Id + "\u0001" + phase.Id;
            if (_stepResults.TryGetValue(key, out var shown)) { shown.Activate(); return; }
            var window = new StepResultWindow(title, said, status.State is PhaseState.OutOfDate or PhaseState.Failed ? Tone.Warning : Tone.Neutral, result,
                phase.Id == "filter" ? PassPhases.LeftOut : null, wrap: operation == SmartOperations.Extraction && phase.Id == operation.Last.Id);
            _stepResults[key] = window;
            window.Closed += (_, _) => _stepResults.Remove(key);
            window.Show(this);
        };
        return view;
    }
}
