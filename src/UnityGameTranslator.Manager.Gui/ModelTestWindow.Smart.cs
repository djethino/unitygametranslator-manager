using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Api;
using static UnityGameTranslator.Manager.Gui.Ui;

namespace UnityGameTranslator.Manager.Gui;

/// <summary>
/// The second card of Model test: does the model hold the questions UGT Manager asks of a game's files before the game is played?
/// Beside the translation test, never instead of it: the two ask a model different things, and a model may pass one and not the other.
///
/// ⚠ Built like the card above it (a button that starts and stops, the cost said before it, one result per line, the server and the model
/// of the card at the top), and it reads nothing of any game: every question is asked on a place invented for this test.
/// </summary>
public sealed partial class ModelTestWindow
{
    private Button _smartButton = null!;
    private TextBlock _smartCost = null!;
    private StackPanel _smartOutput = null!;

    /// <summary>Set while the run goes, so the same button can stop it (the same rule as the translation test).</summary>
    private CancellationTokenSource? _smartStop;

    private Control SmartCard()
    {
        _smartButton = new Button { Content = "Test smart actions", FontSize = 12, VerticalAlignment = VerticalAlignment.Bottom };
        _smartButton.Click += async (_, _) =>
        {
            if (_smartStop is { } running) { running.Cancel(); return; }
            await RunSmartAsync();
        };

        _smartCost = Note("");
        _smartOutput = new StackPanel { Spacing = 6 };

        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(Row("Actions", _smartButton));
        panel.Children.Add(_smartCost);
        panel.Children.Add(_smartOutput);
        ShowSmartCost();
        RefreshSmartButton();

        return Card("Smart actions",
            "Asks the model what UGT Manager asks of a game's files before the game is played: which texts are in the language, "
            + "which numbers a game fills, what the player does not see. The places are invented: no game is read.",
            panel);
    }

    /// <summary>What the run costs, counted from the cases, said before the button — and amber only where it is billed.</summary>
    private void ShowSmartCost()
    {
        var cost = SmartActionRunner.Cost(SmartActionCases.Build());
        var url = _url.Text?.Trim() ?? "";
        var paid = url.Length > 0 && !Endpoints.IsOnYourOwnNetwork(url);
        Ui.Say(_smartCost,
            $"{cost.Cases} questions: {cost.Requests} requests, about {cost.AboutTokens:N0} tokens."
            + (paid ? " An online service bills each one." : ""),
            paid ? Tone.Warning : Tone.Neutral);
    }

    /// <summary>
    /// Greyed until a run can start, with the reason on the tooltip: no server, no model, or the other test is running.
    /// While this run goes the same button is « Stop », and stays pressable.
    /// </summary>
    private void RefreshSmartButton()
    {
        if (_smartStop is not null) return;

        var why = _suiteStop is not null ? "The translation test is running."
                  : string.IsNullOrWhiteSpace(_url.Text) ? "Enter a server address first."
                  : _model.SelectedItem is null ? "Choose a model first."
                  : null;

        _smartButton.IsEnabled = why is null;
        ToolTip.SetTip(_smartButton, why);
    }

    private static string ActionName(string action) => action switch
    {
        "routing" => "Which texts are in the language",
        "holes" => "Which numbers a game fills",
        "shaping" => "What the player does not see",
        _ => action,
    };

    private async Task RunSmartAsync()
    {
        var model = Tag(_model);
        var url = _url.Text?.Trim();
        if (model is null || string.IsNullOrWhiteSpace(url)) return;
        var key = string.IsNullOrWhiteSpace(_apiKey.Text) ? null : _apiKey.Text.Trim();

        _smartStop = new CancellationTokenSource();
        _smartButton.Content = "Stop test";
        _testButton.IsEnabled = false;
        ToolTip.SetTip(_testButton, "The smart actions test is running.");
        _smartOutput.Children.Clear();

        var cases = SmartActionCases.Build();
        var waiting = new SpinningGear($"Question 1 of {cases.Count}...");
        _smartOutput.Children.Add(waiting);
        int done = 0;
        IReadOnlyList<SmartActionResult>? results = null;

        // try/finally, not a defensive catch: both buttons come back whatever happens, and a stop is a path the reader asked for.
        try
        {
            results = await SmartActionRunner.RunAsync(_probe, url, model, cases, _ => null, _smartStop.Token, key,
                progress: r => Dispatcher.UIThread.Post(() =>
                {
                    done++;
                    waiting.Message = done < cases.Count ? $"Question {done + 1} of {cases.Count}..." : "Finishing...";
                }));
        }
        catch (OperationCanceledException) when (_smartStop?.IsCancellationRequested == true)
        {
            _smartOutput.Children.Add(Note("Stopped. Nothing is kept of this run.", Tone.Info));
        }
        finally
        {
            _smartOutput.Children.Remove(waiting);
            _smartStop?.Dispose();
            _smartStop = null;
            _smartButton.Content = "Test smart actions";
            UpdateTestButton();
            RefreshSmartButton();
        }

        if (results is null) return;

        // The model's own level is what was asked: said, because a level per action is a setting the person has not been given yet.
        _smartOutput.Children.Add(Note("Asked at the model's own reasoning level, one question at a time."));
        foreach (var action in results) _smartOutput.Children.Add(ActionRow(action));
        var held = results.Count(a => a.Verdict == ActionVerdict.Holds);
        if (results.All(a => a.Verdict != ActionVerdict.ServerRefused))
            _smartOutput.Children.Add(new TextBlock
            {
                Text = $"Holds {held} of {results.Count} actions.",
                FontWeight = FontWeight.SemiBold,
                Margin = new Thickness(0, 8, 0, 0),
                Foreground = Brush(held == results.Count ? "StatusSuccess" : "StatusWarning"),
            });
    }

    private Control ActionRow(SmartActionResult action)
    {
        var (mark, colour) = action.Verdict switch
        {
            ActionVerdict.Holds => ("holds", "StatusSuccess"),
            ActionVerdict.Almost => ("almost", "StatusWarning"),
            ActionVerdict.DoesNotHold => ("does not hold", "StatusError"),
            ActionVerdict.ServerRefused => ("refused by the server", "StatusWarning"),
            _ => ("not asked", "TextMuted"),
        };
        var body = new StackPanel { Spacing = 2 };
        int right = action.Cases.Count(c => c.Right);
        body.Children.Add(new TextBlock
        {
            Text = $"[{mark}]  {ActionName(action.Action)}" + (action.Cases.Count > 0 && action.Verdict != ActionVerdict.ServerRefused ? $" — {right} of {action.Asked} right" : ""),
            FontWeight = FontWeight.SemiBold,
            FontSize = 12,
            Foreground = Brush(colour),
        });
        foreach (var c in action.Cases)
        {
            string line = c.Refusal is not null ? $"{c.Case.Name}: {c.Refusal}"
                : c.Failure is not null ? $"{c.Case.Name}: {c.Failure}"
                : $"{c.Case.Name}: right ({c.Elapsed.TotalSeconds:F1}s)";
            body.Children.Add(new TextBlock
            {
                Text = line,
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush(c.Right ? "TextMuted" : "StatusError"),
            });
        }
        if (action.Verdict == ActionVerdict.ServerRefused)
            body.Children.Add(Note("This says nothing of the model: the server does not take the shape of answer UGT Manager asks for. Try another server or another model.", Tone.Warning));
        return Card(body);
    }
}
