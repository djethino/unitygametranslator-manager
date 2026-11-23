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
    private readonly IReadOnlyList<SmartActionCase> _cases;
    private readonly Func<SmartServer> _server;
    private readonly Func<string, SmartChoice> _choices;
    private readonly AiServerProbe _probe;
    private readonly Func<SmartActionTest?> _busy;
    private readonly Action<SmartActionTest?> _setBusy;
    private readonly Func<string?>? _notNow;
    private CancellationTokenSource? _stop;

    private readonly Button _button = new() { Content = "Test", FontSize = 12 };
    private readonly TextBlock _cost = Note("");
    private readonly StackPanel _output = new() { Spacing = 6 };

    /// <summary>The controls the row shows: the button with its cost, then what the last run came to.</summary>
    public Control View { get; }

    /// <param name="busy">The test of the block that runs now, or null; <paramref name="setBusy"/> says this one starts or ends.</param>
    public SmartActionTest(SmartKind kind, IReadOnlyList<SmartActionCase> cases, Func<SmartServer> server, Func<string, SmartChoice> choices, AiServerProbe probe,
                           Func<SmartActionTest?> busy, Action<SmartActionTest?> setBusy, Func<string?>? notNow = null)
    {
        _notNow = notNow;
        _kind = kind;
        _cases = cases;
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
            Children = { new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 10, Children = { _button, _cost } }, _output },
        };
        Refresh();
    }

    private IReadOnlyList<string> Steps => _cases.Select(c => c.Step).Distinct().ToList();

    /// <summary>
    /// What the row says before its button: what the questions cost (amber where a service bills them), and whether the button can act — greyed with the
    /// reason when it cannot, by the guard a pass itself uses (<see cref="PassModel.WhyNotNow"/>: no server, no model for this action).
    /// </summary>
    public void Refresh()
    {
        var cost = SmartActionRunner.Cost(_cases);
        var url = _server().Url ?? "";
        bool paid = url.Length > 0 && !Endpoints.IsOnYourOwnNetwork(url);
        Ui.Say(_cost, $"{Composition.Amount(cost.Cases, "question", "questions")}, about {cost.AboutTokens:N0} tokens." + (paid ? " An online service bills each one." : ""),
            paid ? Tone.Warning : Tone.Neutral);

        if (_stop is not null) return;
        string? why = _busy() is { } other && other != this ? "Another test is running." : _notNow?.Invoke() ?? PassModel.WhyNotNow(Steps, _server(), _choices);
        _button.IsEnabled = why is null;
        ToolTip.SetTip(_button, why ?? $"Asks the model {_cases.Count} questions of this action, with the model and level shown on this row. Nothing is saved.");
    }

    private async Task RunAsync()
    {
        var server = _server();
        if ((_notNow?.Invoke() ?? PassModel.WhyNotNow(Steps, server, _choices)) is not null) return;

        _stop = new CancellationTokenSource();
        _setBusy(this);
        _button.Content = "Stop test";
        _output.Children.Clear();

        var choice = _choices(_kind.Id).Choice!;
        var waiting = new SpinningGear($"Question 1 of {_cases.Count}...");
        _output.Children.Add(waiting);
        int done = 0;
        IReadOnlyList<SmartActionResult>? results = null;
        var model = new PassModel(_probe, server, _choices, SmartActionCases.Context, _stop.Token)
        {
            // the loading of a model and the characters coming are said as a pass says them
            Heard = text => Dispatcher.UIThread.Post(() => waiting.Message = $"Question {Math.Min(done + 1, _cases.Count)} of {_cases.Count}: {text}"),
        };

        // try/finally, not a defensive catch: the buttons come back whatever happens, and a stop is a path the person asked for
        try
        {
            results = await SmartActionRunner.RunAsync(model, _probe, _cases, _stop.Token,
                progress: _ => Dispatcher.UIThread.Post(() =>
                {
                    done++;
                    waiting.Message = done < _cases.Count ? $"Question {done + 1} of {_cases.Count}..." : "Finishing...";
                }));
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

        if (results is null) return;
        _output.Children.Add(Note($"Asked {choice.Model}, reasoning {LevelWords(choice.Effort)}."));
        foreach (var action in results) _output.Children.Add(Result(action));
    }

    /// <summary>
    /// The tests of every action that has cases, sharing one « busy » (one test at a time) — kept by the SCREEN, never by a block: the Smart tab of a game draws
    /// its block again at every change, and a test that runs must survive that (its view is placed on the new block's row, <see cref="SmartChoicesBlock.ShowTests"/>).
    /// </summary>
    /// <param name="choices">What each action is asked of NOW, as the screen shows it (read at the click).</param>
    /// <param name="notNow">Why no test may start now that the screen knows of (a pass or a game running would share the server), or null.</param>
    public static IReadOnlyDictionary<string, SmartActionTest> ForEachKind(Func<SmartServer> server, Func<string, SmartChoice> choices, AiServerProbe probe, Func<string?>? notNow = null)
    {
        var tests = new Dictionary<string, SmartActionTest>(StringComparer.Ordinal);
        SmartActionTest? running = null;
        var cases = SmartActionCases.Build();
        foreach (var kind in SmartKinds.All)
        {
            var own = cases.Where(c => c.Action == kind.Id).ToList();
            if (own.Count == 0) continue;
            tests[kind.Id] = new SmartActionTest(kind, own, server, choices, probe, () => running, t =>
            {
                running = t;
                foreach (var test in tests.Values) test.Refresh();
            }, notNow);
        }
        return tests;
    }

    /// <summary>Stops a test that runs (the screen holding it is closing).</summary>
    public void Stop() => _stop?.Cancel();

    private string LevelWords(string? effort) => effort is { } chosen ? SmartEfforts.Label(chosen)
        : $"{SmartEfforts.Label(null)} ({SmartEfforts.RecommendedSaid(PassSteps.All.Where(s => s.Kind == _kind.Id).Select(s => s.Reasons))})";

    /// <summary>What the action came to: its verdict, then each question with its time or what was wrong.</summary>
    private static Control Result(SmartActionResult action)
    {
        var (mark, colour) = action.Verdict switch
        {
            ActionVerdict.Holds => ("holds", "StatusSuccess"),
            ActionVerdict.Almost => ("almost", "StatusWarning"),
            ActionVerdict.DoesNotHold => ("does not hold", "StatusError"),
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
        foreach (var c in action.Cases)
        {
            string line = c.Refusal is not null ? $"{c.Case.Name}: {c.Refusal}"
                : c.Failure is not null ? $"{c.Case.Name}: {c.Failure}"
                : $"{c.Case.Name}: right ({c.Elapsed.TotalSeconds:F1}s)";
            body.Children.Add(new TextBlock { Text = line, FontSize = 11, TextWrapping = TextWrapping.Wrap, Foreground = Brush(c.Right ? "TextMuted" : "StatusError") });
        }
        if (action.Verdict == ActionVerdict.ServerRefused)
            body.Children.Add(Note("This says nothing of the model: the server did not take the request. A pass would leave these questions unanswered.", Tone.Warning));
        return Card(body);
    }
}
