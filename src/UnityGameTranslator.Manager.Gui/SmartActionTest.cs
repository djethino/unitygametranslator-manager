using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Api;
using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.Model;
using static UnityGameTranslator.Manager.Gui.Ui;

namespace UnityGameTranslator.Manager.Gui;

/// <summary>
/// THE TEST OF ONE SMART ACTION, on its row of <see cref="SmartChoicesBlock"/> — where its model is chosen (user, 2026-11-23: Model test is gone, each screen tests
/// what it decides). It asks what a pass would ask, with what is ON SCREEN and not applied yet: the row's model and level (its own, else All actions), the
/// screen's server, every case through the pass's own door (<see cref="SmartActionRunner"/> over <see cref="PassModel.Ask"/>). Nothing is written.
///
/// ⚠ One test at a time in a block (<see cref="Busy"/>): two would ask one server at once, and each would load its model over the other's.
/// </summary>
public sealed class SmartActionTest
{
    private readonly SmartKind _kind;
    private readonly SmartActionTests _owner;
    private readonly Func<SmartServer> _server;
    private readonly Func<string, SmartChoice> _choices;
    private readonly AiServerProbe _probe;
    private readonly Func<SmartActionTest?> _busy;
    private readonly Action<SmartActionTest?> _setBusy;
    private readonly Func<string?>? _notNow;
    private CancellationTokenSource? _stop;

    private readonly Button _button = new() { Content = "Test", FontSize = 12 };
    private readonly TextBlock _cost = CenteredNote();

    private static TextBlock CenteredNote() { var note = Note(""); note.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center; return note; }
    private readonly StackPanel _output = new() { Spacing = 6 };

    /// <summary>The controls the row shows: the button with its cost, then what the last run came to.</summary>
    public Control View { get; }

    /// <summary>The answers of this test's last run, read by the summary of « Test all »; empty until it ran, or when it was stopped.</summary>
    internal IReadOnlyList<SmartCaseResult> LastCases { get; private set; } = Array.Empty<SmartCaseResult>();

    /// <summary>What « Test all » brings into view when this test ends: its last result, or the test itself.</summary>
    internal Control Latest => _output.Children.Count > 0 ? _output.Children[^1] : View;

    /// <param name="busy">The test of the block that runs now, or null; <paramref name="setBusy"/> says this one starts or ends.</param>
    public SmartActionTest(SmartKind kind, SmartActionTests owner, Func<SmartServer> server, Func<string, SmartChoice> choices, AiServerProbe probe,
                           Func<SmartActionTest?> busy, Action<SmartActionTest?> setBusy, Func<string?>? notNow = null)
    {
        _notNow = notNow;
        _kind = kind;
        _owner = owner;
        _server = server;
        _choices = choices;
        _probe = probe;
        _busy = busy;
        _setBusy = setBusy;
        _button.Click += async (_, _) =>
        {
            if (_stop is { } running) { running.Cancel(); return; }
            await RunAsync();
        };
        View = new StackPanel
        {
            Spacing = 4,
            // the count of questions and tokens on the button's line, centred on it in height, and the line set apart from the action's explanation above (user, 2026-11-24)
            Children = { new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 10, Margin = new Avalonia.Thickness(0, 6, 0, 0), Children = { _button, _cost } }, _output },
        };
        Refresh();
    }

    /// <summary>This action's cases for the languages chosen now (<see cref="SmartActionTests"/>): none for an action that writes in a target nobody wrote facts for.</summary>
    private IReadOnlyList<SmartActionCase> Cases => SmartActionCases.Build(_owner.Source, _owner.Target).Where(c => c.Action == _kind.Id).ToList();

    private IReadOnlyList<string> Steps => Cases.Select(c => c.Step).Distinct().ToList();

    /// <summary>
    /// What the row says before its button: what the questions cost (amber where a service bills them), and whether the button can act — greyed with the
    /// reason when it cannot, by the guard a pass itself uses (<see cref="PassModel.WhyNotNow"/>: no server, no model for this action).
    /// </summary>
    public void Refresh()
    {
        var cases = Cases;
        if (cases.Count == 0)
        {
            Ui.Say(_cost, $"Not tested into {_owner.Target}: no right answers are written for it.", Tone.Warning);
            _button.IsEnabled = false;
            ToolTip.SetTip(_button, $"This action writes in the target language, and its test is written for the languages of the website only.");
            return;
        }
        var asked = cases.First().Context.SourceLanguage;
        var cost = SmartActionRunner.Cost(cases);
        var url = _server().Url ?? "";
        bool paid = url.Length > 0 && !Endpoints.IsOnYourOwnNetwork(url);
        int runs = Math.Max(1, _owner.Runs);
        Ui.Say(_cost, $"{Composition.Amount(cost.Cases * runs, "question", "questions")} from {asked}, about {cost.AboutTokens * runs:N0} tokens." + (runs > 1 ? $" ({runs} runs)" : "") + (paid ? " An online service bills each one." : ""),
            paid ? Tone.Warning : Tone.Neutral);

        if (_stop is not null) return;
        string? why = _busy() is { } other && other != this ? "Another test is running." : _notNow?.Invoke() ?? PassModel.WhyNotNow(Steps, _server(), _choices);
        _button.IsEnabled = why is null;
        ToolTip.SetTip(_button, why ?? $"Asks the model {cases.Count} questions of this action, with the model and level shown on this row. Nothing is saved.");
    }

    /// <param name="loaded">The model the server holds now, when « Test all » knows it: this test asks its questions first.</param>
    private async Task RunAsync(string? loaded = null)
    {
        var cases = Cases;
        if (cases.Count == 0) return;
        var server = _server();
        if ((_notNow?.Invoke() ?? PassModel.WhyNotNow(Steps, server, _choices)) is not null) return;

        _stop = new CancellationTokenSource();
        _setBusy(this);
        _button.Content = "Stop test";
        _output.Children.Clear();

        var asked = _choices(_kind.Id);
        var choice = asked.Choice!;
        // asked several times when the screen says so (user, 2026-11-26): a model right once by chance is told from one right each time
        int runs = Math.Max(1, _owner.Runs);
        int total = cases.Count * runs;
        var waiting = new SpinningGear($"Question 1 of {total}...");
        _output.Children.Add(waiting);
        int done = 0;
        IReadOnlyList<SmartActionResult>? results = null;
        var stop = _stop.Token;
        // the choices as they are NOW, read here on the window's thread: the questions are asked from a worker, which may not read a control
        var resolved = SmartKinds.All.ToDictionary(k => k.Id, k => _choices(k.Id), StringComparer.Ordinal);
        PassModel DoorFor(PassContext context) => new(_probe, server, k => resolved.TryGetValue(k, out var c) ? c : new SmartChoice(null, SmartChoiceSource.NotSet), context, stop)
        {
            // the loading of a model and the characters coming are said as a pass says them
            Heard = text => Dispatcher.UIThread.Post(() => waiting.Message = $"Question {Math.Min(done + 1, total)} of {total}: {text}"),
        };

        // try/finally, not a defensive catch: the buttons come back whatever happens, and a stop is a path the person asked for
        try
        {
            var all = new List<SmartActionResult>();
            for (int run = 0; run < runs; run++)
            {
                var once = await SmartActionRunner.RunAsync(DoorFor, _probe, cases, _stop.Token, loaded: loaded,
                    progress: _ => Dispatcher.UIThread.Post(() =>
                    {
                        done++;
                        waiting.Message = done < total ? $"Question {done + 1} of {total}..." : "Finishing...";
                    }));
                all.AddRange(once);
                // the next run starts with the model this one ended with
                loaded = once.SelectMany(r => r.Cases).LastOrDefault(c => c.AnsweredBy is not null)?.AnsweredBy ?? loaded;
            }
            // one result per action, its cases of every run together: the verdict and the summary read them all
            results = all.GroupBy(r => r.Action).Select(g => new SmartActionResult(g.Key, g.SelectMany(r => r.Cases).ToList(), g.Sum(r => r.Asked))).ToList();
        }
        catch (OperationCanceledException) when (_stop?.IsCancellationRequested == true)
        {
            _output.Children.Add(Note("Stopped. Nothing is kept of this run.", Tone.Info));
        }
        finally
        {
            _output.Children.Remove(waiting);
            _stop?.Dispose();
            _stop = null;
            _button.Content = "Test";
            _setBusy(null);
        }

        LastCases = results?.SelectMany(r => r.Cases).ToList() ?? (IReadOnlyList<SmartCaseResult>)Array.Empty<SmartCaseResult>();
        if (results is null) return;
        _output.Children.Add(SummaryOf(LastCases, null, runs));
        _output.Children.Add(Note(AskedSaid(asked.Decision, choice)));
        foreach (var action in results) _output.Children.Add(Result(action, runs));
    }

    /// <summary>
    /// The tests of every action the chain asks, sharing one « busy » (one test at a time) and the languages chosen — kept by the SCREEN, never by a block: the Smart
    /// tab of a game draws its block again at every change, and a test that runs, and the languages chosen, must survive that (<see cref="SmartChoicesBlock.ShowTests"/>).
    /// </summary>
    /// <param name="choices">What each action is asked of NOW, as the screen shows it (read at the click).</param>
    /// <param name="notNow">Why no test may start now that the screen knows of (a pass or a game running would share the server), or null.</param>
    /// <param name="target">The language a translation is prepared in, the catalogue's name: the target first proposed.</param>
    public static SmartActionTests ForEachKind(Func<SmartServer> server, Func<string, SmartChoice> choices, AiServerProbe probe, string target, Func<string?>? notNow = null)
    {
        var tests = new SmartActionTests(target);
        SmartActionTest? running = null;
        foreach (var kind in SmartKinds.All.Where(k => PassSteps.All.Any(s => s.Kind == k.Id && s.IsAskable)))
            tests.Add(kind.Id, new SmartActionTest(kind, tests, server, choices, probe, () => running, t =>
            {
                running = t;
                tests.Running = t;
                tests.RefreshAll();
            }, notNow));
        return tests;
    }

    /// <summary>Stops a test that runs (the screen holding it is closing).</summary>
    public void Stop() => _stop?.Cancel();

    /// <summary>Whether its button could start it now: cases for the languages chosen, and nothing the screen or a pass's guard says against it (<see cref="Refresh"/>).</summary>
    internal bool Runnable => Cases.Count > 0 && _stop is null && _busy() is null && (_notNow?.Invoke() ?? PassModel.WhyNotNow(Steps, _server(), _choices)) is null;

    /// <summary>Runs it as its own button does (<see cref="SmartActionTests.RunAllAsync"/>).</summary>
    internal Task RunNowAsync(string? loaded = null) => RunAsync(loaded);

    /// <summary>
    /// Which models answered this test, as the pass asks them: the decision model for the questions with a fixed answer when one is chosen, the general model for the others
    /// (user, 2026-11-26: the line named the general model alone while the decision model had answered).
    /// </summary>
    private string AskedSaid(string? decision, SmartKindChoice general)
    {
        string generalSaid = $"{general.Model}, reasoning {LevelWords(general.Effort)}";
        if (decision is null) return $"Asked {generalSaid}.";
        bool allClosed = PassSteps.All.Where(s => s.Kind == _kind.Id && s.IsAskable).All(s => s.Closed);
        return allClosed
            ? $"Asked the decision model {decision}. A question too long for it goes to {generalSaid}."
            : $"Asked the decision model {decision} for the questions with a fixed answer, and {generalSaid} for the others.";
    }

    /// <summary>
    /// The summary of a run: its time, then each model that answered — loading, answering, right of asked, retried. Under one test and after « Test all » alike.
    /// </summary>
    internal static Control SummaryOf(IReadOnlyList<SmartCaseResult> cases, TimeSpan? total, int runs = 1)
    {
        var models = ModelRunSummary.Of(cases);
        var body = new StackPanel { Spacing = 2 };
        string Time(TimeSpan t) => t.TotalMinutes >= 1 ? $"{(int)t.TotalMinutes} min {t.Seconds} s" : $"{t.TotalSeconds:F1} s";
        int right = cases.Count(c => c.Right), loses = cases.Count(c => c.Loses), costs = cases.Count(c => c.Failure is not null && c.CostsOnly);
        // the configuration's score: right of asked, then what the errors do — red only when text is lost (user, 2026-11-26: « un score global de la configuration »)
        body.Children.Add(new TextBlock
        {
            Text = $"Score {(cases.Count == 0 ? 0 : 100 * right / cases.Count)} % · {right} of {cases.Count} right"
                   + (costs > 0 ? $" · {costs} cost time" : "") + (loses > 0 ? $" · {loses} lose text" : "")
                   + (runs > 1 ? $" · {runs} runs, {cases.GroupBy(c => (c.Case.Name, c.Case.Step)).Count(g => g.All(c => c.Right) || g.All(c => !c.Right))} of {cases.GroupBy(c => (c.Case.Name, c.Case.Step)).Count()} cases the same each run" : "")
                   + (total is { } all ? $" · total {Time(all)}" : ""),
            FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = Brush(loses > 0 ? "StatusError" : costs > 0 ? "StatusWarning" : "StatusSuccess"),
        });
        foreach (var m in models)
            body.Children.Add(new TextBlock
            {
                Text = $"{m.Model}: loading {Time(m.Loading)} · answering {Time(m.Answering)} · {m.Right} of {m.Asked} right"
                       + (m.CostTime > 0 ? $" · {m.CostTime} cost time" : "") + (m.LoseText > 0 ? $" · {m.LoseText} lose text" : "")
                       + (m.Retried > 0 ? $" · {Composition.Amount(m.Retried, "answer asked again", "answers asked again")}" : ""),
                FontSize = 11, TextWrapping = TextWrapping.Wrap, Foreground = Brush(m.LoseText > 0 ? "StatusError" : m.CostTime > 0 ? "StatusWarning" : "TextMuted"),
            });
        return Card(body);
    }

    private string LevelWords(string? effort) => effort is { } chosen ? SmartEfforts.Label(chosen)
        : $"{SmartEfforts.Label(null)} ({SmartEfforts.RecommendedSaid(PassSteps.All.Where(s => s.Kind == _kind.Id).Select(s => s.Reasons))})";

    /// <summary>What the action came to: its verdict, then each question with its time or what was wrong.</summary>
    private static Control Result(SmartActionResult action, int runs = 1)
    {
        var (mark, colour) = action.Verdict switch
        {
            ActionVerdict.Holds => ("holds", "StatusSuccess"),
            ActionVerdict.Almost => ("almost", "StatusWarning"),
            ActionVerdict.DoesNotHold => ("does not hold", "StatusError"),
            ActionVerdict.CostsTime => ("costs time", "StatusWarning"),
            ActionVerdict.ServerRefused => ("not asked", "StatusWarning"),
            _ => ("not asked", "TextMuted"),
        };
        var body = new StackPanel { Spacing = 2 };
        int right = action.Cases.Count(c => c.Right);
        body.Children.Add(new TextBlock
        {
            Text = $"[{mark}]" + (action.Verdict is ActionVerdict.ServerRefused or ActionVerdict.NotAsked ? "" : $"  {right} of {action.Asked} right"),
            FontWeight = FontWeight.SemiBold,
            FontSize = 12,
            Foreground = Brush(colour),
        });
        // asked several times: one line per case, how many runs it was right in — its errors said once each (user, 2026-11-26)
        if (runs > 1)
        {
            foreach (var g in action.Cases.GroupBy(c => c.Case.Name))
            {
                var list = g.ToList();
                int ok = list.Count(c => c.Right);
                var worst = list.FirstOrDefault(c => c.Loses) ?? list.FirstOrDefault(c => !c.Right);
                string line = $"{g.Key}: right in {ok} of {list.Count} runs ({list.Average(c => c.Elapsed.TotalSeconds):F1}s each)";
                if (worst is not null) line += " · " + (worst.Refusal ?? worst.Failure) + (worst.Refusal is not null ? "" : worst.CostsOnly ? " · costs time" : " · loses text");
                if (list.Select(c => c.AnsweredBy).Distinct().ToList() is { Count: 1 } by && by[0] is { } model) line += $" · {model}";
                body.Children.Add(new TextBlock
                {
                    Text = line, FontSize = 11, TextWrapping = TextWrapping.Wrap,
                    Foreground = Brush(worst is null ? "TextMuted" : worst.Loses ? "StatusError" : "StatusWarning"),
                });
            }
            return Card(body);
        }
        foreach (var c in action.Cases)
        {
            // a case judged on its shape only says so, shows the answer to read, and the model's own mark beside it — never in place of a verdict (as the translation test)
            string line = c.Refusal is not null ? $"{c.Case.Name}: {c.Refusal}"
                : c.Failure is not null ? $"{c.Case.Name}: {c.Failure}"
                : c.Case.Rating is { } rating ? $"{c.Case.Name}: {rating.Source} → {rating.TextOf(c.Reply ?? "")}, right shape ({c.Elapsed.TotalSeconds:F1}s)"
                    + (c.SelfAssessment is { } own ? $" · self-assessment: {own}/10" : "")
                : $"{c.Case.Name}: right ({c.Elapsed.TotalSeconds:F1}s)";
            // a right answer that needed the pass to ask again says so, beside the verdict (as the translation test does): two models with the same score are not equal when one needs a second draw
            if (c.Refusal is null && c.Requests > 1)
                line += c.Redrawn is { } why ? $" · after {c.Requests} requests: {why}" : $" · after {c.Requests} requests: the answer was fixed and asked again";
            // which model answered, on every line: a decision model answers only some questions of an action, and the person checks it here (user, 2026-11-26)
            if (c.AnsweredBy is { } by) line += $" · {by}";
            // amber for an error the chain catches at the price of time, red for one that loses or spoils text (user, 2026-11-26)
            if (c.Failure is not null) line += c.CostsOnly ? " · costs time" : " · loses text";
            body.Children.Add(new TextBlock { Text = line, FontSize = 11, TextWrapping = TextWrapping.Wrap, Foreground = Brush(c.Right ? "TextMuted" : c.CostsOnly ? "StatusWarning" : "StatusError") });
        }
        if (action.Cases.Count(c => c.Right && c.Requests > 1) is > 0 and var helped)
            body.Children.Add(Note($"{Composition.Amount(helped, "answer", "answers")} right only after the pass asked again. A pass does the same, at the cost of more time and requests."));
        if (action.Cases.Any(c => c.Case.Rating is not null && c.Refusal is null))
            body.Children.Add(Note($"No one wrote the expected words in {action.Cases.First(c => c.Case.Rating is not null).Case.Context.TargetLanguage}: these answers are checked on their shape only. Read them. The self-assessment is the model's own opinion, not a test result."));
        if (action.Verdict == ActionVerdict.ServerRefused)
            body.Children.Add(Note("This says nothing of the model: the server did not take the request. A pass would leave these questions unanswered.", Tone.Warning));
        return Card(body);
    }
}

/// <summary>
/// The tests of one screen (<see cref="SmartActionTest.ForEachKind"/>) and the two languages they are asked in: chosen on the block (<see cref="SmartChoicesBlock.ShowTests"/>),
/// proposed from the language a translation is prepared in, never written anywhere.
/// </summary>
public sealed class SmartActionTests
{
    private readonly Dictionary<string, SmartActionTest> _byKind = new(StringComparer.Ordinal);

    public SmartActionTests(string target)
    {
        Target = target;
        // a game in the target's own language is never translated: the first source written that is not the target
        Source = SmartActionPhrases.Sources.First(s => !string.Equals(s.Language, target, StringComparison.OrdinalIgnoreCase)).Language;
    }

    public IReadOnlyDictionary<string, SmartActionTest> ByKind => _byKind;

    /// <summary>The language the invented game is written in, the catalogue's name (one with a phrasebook).</summary>
    public string Source { get; set; }

    /// <summary>The language it is translated into, the catalogue's name.</summary>
    public string Target { get; set; }

    /// <summary>How many times each test asks its questions (1 to 3): an option of the screen, never written (user, 2026-11-26: « il faudrait que ce soit une option »).</summary>
    public int Runs { get; set; } = 1;

    internal void Add(string kind, SmartActionTest test) { _byKind[kind] = test; _order.Add(test); }

    private readonly List<SmartActionTest> _order = new();
    private CancellationTokenSource? _all;

    /// <summary>Whether « Test all » runs now.</summary>
    public bool RunningAll => _all is not null;

    /// <summary>Said when « Test all » starts or ends: the button that shows it follows (a block drawn again gets the state it is in).</summary>
    public event Action? AllChanged;

    /// <summary>
    /// Every action's test, one after the other, in the order of the actions (user, 2026-11-24): each as its own button runs it, its results on its own row. An action that
    /// cannot be tested now (no cases for the target, no model) is passed over, said on its row. Stopped by <see cref="StopRunningAll"/> between two tests or inside one.
    /// </summary>
    public async Task RunAllAsync()
    {
        if (_all is not null) return;
        _all = new CancellationTokenSource();
        AllChanged?.Invoke();
        // the window follows the run while the person leaves the scroll alone (ScrollFollow)
        var follow = new ScrollFollow();
        if (_order.FirstOrDefault() is { } first) follow.Start(first.View);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var ran = new List<SmartActionTest>();
        Summary.Children.Clear();
        try
        {
            foreach (var test in _order)
            {
                if (_all.IsCancellationRequested) break;
                if (!test.Runnable) continue;
                // the test puts its turning gear at its bottom as it starts: that is what is brought into view, the step in hand
                // the model the test before ended with is still loaded: this test starts with its questions
                var running = test.RunNowAsync(ran.LastOrDefault()?.LastCases.LastOrDefault(c => c.AnsweredBy is not null)?.AnsweredBy);
                follow.Show(test.Latest);
                await running;
                ran.Add(test);
                follow.Show(test.Latest);
            }
        }
        finally
        {
            _all.Dispose();
            _all = null;
            AllChanged?.Invoke();
        }
        // the summary of the whole run, under « Test all » and brought into view: every model the actions were given, each with its time and its errors
        var cases = ran.SelectMany(t => t.LastCases).ToList();
        if (cases.Count > 0)
        {
            Summary.Children.Add(SmartActionTest.SummaryOf(cases, clock.Elapsed, Math.Max(1, Runs)));
            follow.Show(Summary);
        }
    }

    /// <summary>Where the summary of « Test all » is shown, under its button (<see cref="SmartChoicesBlock"/> places it).</summary>
    public StackPanel Summary { get; } = new() { Spacing = 4 };

    /// <summary>Stops « Test all »: the test that runs now, and every one after it.</summary>
    public void StopRunningAll()
    {
        _all?.Cancel();
        StopAll();
    }

    /// <summary>The test that runs now, alone or within « Test all », or null.</summary>
    internal SmartActionTest? Running { get; set; }

    public void RefreshAll()
    {
        foreach (var test in _byKind.Values) test.Refresh();
        AllChanged?.Invoke();
    }

    public void StopAll()
    {
        foreach (var test in _byKind.Values) test.Stop();
    }
}
