using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Api;
using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.Model;
using static UnityGameTranslator.Manager.Gui.Ui;

namespace UnityGameTranslator.Manager.Gui;

/// <summary>
/// THE SMART MODELS section of Model test: what UGT Manager asks of a game's files before the game is played, ONE CARD PER ACTION, each with its own test
/// (user, 2026-11-23: « chaque étape doit être indépendante pour les tests pour expliquer ce qu'est le test et ce qu'on cherche comme type de modèle »).
///
/// 🔴 It tests what a pass would ask: the server and the choices are proposed from Smart defaults (one model for every action, or one per action, in the
/// same block as Smart defaults and a game's Smart tab), and each case goes through the pass's own door (<see cref="PassModel.Ask"/>) — the model and
/// the level chosen for its action, Recommended where nothing else is. Nothing here is written anywhere: closing the window keeps nothing.
///
/// ⚠ What a kind needs is said as its skills (<see cref="SmartKind.Needs"/>), never as a size of model: a size says nothing of what a model can do, and it
/// ages (memory `feedback_models_not_by_size`). The one fact about size is the section's: the game is not running, so a bigger model has room.
/// </summary>
public sealed partial class ModelTestWindow
{
    private TextBox _smartUrl = null!;
    private TextBox _smartKey = null!;
    private TextBlock _smartOrigin = null!;
    private TextBlock _smartStatus = null!;
    private SpinningGear _smartGear = null!;
    private SmartChoicesBlock _choices = null!;
    private string? _smartProposedUrl;
    private string? _smartProposedKey;
    private bool _smartFilling;

    /// <summary>Each action's card: what is redrawn when the server, the choices or a run change.</summary>
    private readonly List<ActionCard> _actionCards = new();

    /// <summary>Set while an action's test runs, so its own button can stop it; one test at a time in the whole window.</summary>
    private CancellationTokenSource? _smartStop;
    private string? _smartRunning;

    private sealed class ActionCard
    {
        public required SmartKind Kind;
        public required IReadOnlyList<SmartActionCase> Cases;
        public required Button Test;
        public required TextBlock AskedWith;
        public required TextBlock Cost;
        public required StackPanel Output;
    }

    private Control SmartSection()
    {
        var section = new StackPanel { Spacing = 16 };
        section.Children.Add(SectionTitle("Smart models"));
        section.Children.Add(Intro(
            "What UGT Manager asks of a game's files before you play, to prepare a translation. "
            + "The game is not running: a bigger, slower model has room here. Use one model for every action, or one per action."));
        section.Children.Add(SmartServerCard());

        var cases = SmartActionCases.Build();
        foreach (var kind in SmartKinds.All)
        {
            var own = cases.Where(c => c.Action == kind.Id).ToList();
            if (own.Count > 0) section.Children.Add(ActionCardOf(kind, own));
        }

        return section;
    }

    /// <summary>A section's title: the two kinds of model this window tests, named where the eye lands.</summary>
    private static TextBlock SectionTitle(string text) => new()
    {
        Text = text,
        FontSize = 17,
        FontWeight = FontWeight.SemiBold,
        Margin = new Thickness(0, 8, 0, 0),
        Foreground = Brush("TextPrimary"),
    };

    // ---------------------------------------------------------------- server and choices

    /// <summary>The server of Smart, its key, and the choice of models: the rows of Smart defaults, in its order and words.</summary>
    private Control SmartServerCard()
    {
        _smartUrl = new TextBox { Width = 300, Watermark = Endpoints.OllamaDefault };
        _smartKey = new TextBox { Width = 300, Watermark = "Not needed for a local server", PasswordChar = '*' };
        _smartOrigin = Note("");
        _smartStatus = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = Brush("TextMuted"), VerticalAlignment = VerticalAlignment.Center };
        _smartGear = new SpinningGear(string.Empty, size: 18) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0), IsVisible = false };

        var refresh = new Button { Content = "Refresh", FontSize = 12 };
        Busy.OnClick(refresh, () => ReadSmartModelsAsync(asked: true));
        _choices = new SmartChoicesBlock("All actions", refresh);
        _choices.Changed += (_, _) => RefreshActionCards();

        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(_smartOrigin);
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _smartGear, _smartStatus } });
        panel.Children.Add(Row("Server", _smartUrl));
        panel.Children.Add(Row("API key", _smartKey));
        panel.Children.Add(_choices);
        panel.Children.Add(Note("The address, the key and the models are used for this test only. They are not saved."));

        _smartUrl.TextChanged += (_, _) => OnSmartAddressChanged();
        _smartKey.TextChanged += (_, _) => RefreshActionCards();

        return Card("AI server and models", null, panel);
    }

    /// <summary>
    /// Proposes what a pass would use: the server Smart asks (its own, or the one of Mod defaults) and the choices of Smart defaults, then lists what the
    /// server holds. Said where it came from; nothing is written back.
    /// </summary>
    private async Task StartSmartAsync()
    {
        var saved = _store.Current;
        var server = SmartServers.For(saved.Smart, saved.AiUrl, saved.AiApiKey);
        _choices.Load(saved.Smart.All, id => saved.Smart.OwnChoiceFor(id));

        if (server.Source == SmartServerSource.NotSet || string.IsNullOrWhiteSpace(server.Url))
        {
            Ui.Say(_smartOrigin, "Smart defaults has no AI server yet. Enter one, then press Refresh.", Tone.Warning);
            RefreshActionCards();
            return;
        }

        _smartProposedUrl = server.Url;
        _smartProposedKey = string.IsNullOrWhiteSpace(server.Key) ? null : server.Key;
        _smartFilling = true;
        try
        {
            _smartUrl.Text = server.Url;
            _smartKey.Text = server.Key ?? "";
        }
        finally
        {
            _smartFilling = false;
        }

        Ui.Say(_smartOrigin, server.Source == SmartServerSource.Own
            ? "Server and models are taken from Smart defaults. Changing them here changes nothing there."
            : "Smart defaults uses the server of Mod defaults. Models are taken from Smart defaults. Changing them here changes nothing there.");
        await ReadSmartModelsAsync(asked: false);
    }

    /// <summary>The address was typed over: the models listed no longer apply, and a key proposed for the old address does not follow (the rule of the runtime server above).</summary>
    private void OnSmartAddressChanged()
    {
        if (_smartFilling) { RefreshActionCards(); return; }

        var url = _smartUrl.Text?.Trim() ?? "";
        bool keyStays = _smartProposedKey is not null && _smartKey.Text == _smartProposedKey && SameServer(url, _smartProposedUrl);
        if (_smartProposedKey is not null && _smartKey.Text == _smartProposedKey && !keyStays)
        {
            _smartKey.Text = "";
            Ui.Say(_smartOrigin, "The key from Smart defaults is only used with its own server, so it was removed.", Tone.Warning);
        }
        else if (!keyStays)
        {
            Ui.Say(_smartOrigin, "");
        }

        _choices.SetModels(Array.Empty<string>());
        Ui.Say(_smartStatus, url.Length == 0 ? "" : "Press Refresh to read the models of this address.");
        RefreshActionCards();
    }

    /// <summary>Lists what the server holds, through the same reading as Smart defaults (<see cref="ModelListing"/>); what is chosen stays chosen.</summary>
    private async Task ReadSmartModelsAsync(bool asked)
    {
        var url = _smartUrl.Text?.Trim();
        if (string.IsNullOrWhiteSpace(url))
        {
            if (asked) Ui.Say(_smartStatus, "Enter an address first.", Tone.Error);
            return;
        }

        var models = await new ModelListing(_probe, _smartStatus, _smartGear).ReadAsync(url, _smartKey.Text?.Trim(), asked);
        if (models is not null) _choices.SetModels(models);
        RefreshActionCards();
    }

    /// <summary>The server as the section has it now.</summary>
    private SmartServer SmartServerNow()
    {
        var url = _smartUrl.Text?.Trim();
        return string.IsNullOrWhiteSpace(url)
            ? new SmartServer(null, null, SmartServerSource.NotSet)
            : new SmartServer(url, string.IsNullOrWhiteSpace(_smartKey.Text) ? null : _smartKey.Text.Trim(), SmartServerSource.Own);
    }

    /// <summary>What each kind is asked of, as the block shows it now (<see cref="SmartResolver.For"/>: its own choice, else All actions).</summary>
    private Func<string, SmartChoice> ChoicesNow()
    {
        var shown = _choices.Read();
        return kind => SmartResolver.For(kind, shown, null, null);
    }

    // ---------------------------------------------------------------- one card per action

    private Control ActionCardOf(SmartKind kind, IReadOnlyList<SmartActionCase> cases)
    {
        var card = new ActionCard
        {
            Kind = kind,
            Cases = cases,
            Test = new Button { Content = "Test", FontSize = 12 },
            AskedWith = Note(""),
            Cost = Note(""),
            Output = new StackPanel { Spacing = 6 },
        };
        card.Test.Click += async (_, _) =>
        {
            if (_smartStop is { } running && _smartRunning == kind.Id) { running.Cancel(); return; }
            await RunActionAsync(card);
        };
        _actionCards.Add(card);

        var panel = new StackPanel { Spacing = 8 };
        if (kind.Needs.Count > 0) panel.Children.Add(Note("The model needs: " + string.Join(" · ", kind.Needs)));
        panel.Children.Add(card.AskedWith);
        panel.Children.Add(Row("Test", card.Test));
        panel.Children.Add(card.Cost);
        panel.Children.Add(card.Output);
        RefreshActionCard(card);

        string asks = kind.Asks.Length > 0 ? " In this test, the model " + char.ToLowerInvariant(kind.Asks[0]) + kind.Asks[1..] : "";
        return Card(kind.Label, kind.Does + asks + " The places are invented: no game is read.", panel);
    }

    private void RefreshActionCards()
    {
        foreach (var card in _actionCards) RefreshActionCard(card);
    }

    /// <summary>
    /// What the card says before its button: the model and level its questions will go with, what they cost (amber where a service bills them), and
    /// whether the button can act — greyed with the reason when it cannot, by the guard a pass itself uses (<see cref="PassModel.WhyNotNow"/>).
    /// </summary>
    private void RefreshActionCard(ActionCard card)
    {
        var choice = ChoicesNow()(card.Kind.Id).Choice;
        var steps = card.Cases.Select(c => c.Step).Distinct().ToList();
        string level = choice?.Effort is { } chosen ? SmartEfforts.Label(chosen)
            : $"{SmartEfforts.Label(null)} ({SmartEfforts.RecommendedSaid(PassSteps.All.Where(s => s.Kind == card.Kind.Id).Select(s => s.Reasons))})";
        Ui.Say(card.AskedWith, choice is null ? $"No model is chosen for {card.Kind.Label}." : $"Asked with: {choice.Model}, reasoning {level}.",
            choice is null ? Tone.Warning : Tone.Neutral);

        var cost = SmartActionRunner.Cost(card.Cases);
        var url = _smartUrl.Text?.Trim() ?? "";
        bool paid = url.Length > 0 && !Endpoints.IsOnYourOwnNetwork(url);
        Ui.Say(card.Cost, $"{Composition.Amount(cost.Cases, "question", "questions")}: about {cost.AboutTokens:N0} tokens." + (paid ? " An online service bills each one." : ""),
            paid ? Tone.Warning : Tone.Neutral);

        if (_smartStop is not null && _smartRunning == card.Kind.Id) return;
        string? why = _suiteStop is not null ? "The translation test is running."
            : _smartStop is not null ? "Another test is running."
            : PassModel.WhyNotNow(steps, SmartServerNow(), ChoicesNow());
        card.Test.IsEnabled = why is null;
        ToolTip.SetTip(card.Test, why);
    }

    private async Task RunActionAsync(ActionCard card)
    {
        var server = SmartServerNow();
        var choices = ChoicesNow();
        var steps = card.Cases.Select(c => c.Step).Distinct().ToList();
        if (PassModel.WhyNotNow(steps, server, choices) is not null) return;

        _smartStop = new CancellationTokenSource();
        _smartRunning = card.Kind.Id;
        card.Test.Content = "Stop test";
        UpdateTestButton();
        RefreshActionCards();
        card.Output.Children.Clear();

        var waiting = new SpinningGear($"Question 1 of {card.Cases.Count}...");
        card.Output.Children.Add(waiting);
        int done = 0;
        IReadOnlyList<SmartActionResult>? results = null;
        var model = new PassModel(_probe, server, choices, SmartActionCases.Context, _smartStop.Token)
        {
            // the loading of a model and the characters coming are said as the pass says them
            Heard = text => Dispatcher.UIThread.Post(() => waiting.Message = $"Question {Math.Min(done + 1, card.Cases.Count)} of {card.Cases.Count}: {text}"),
        };

        // try/finally, not a defensive catch: the buttons come back whatever happens, and a stop is a path the reader asked for
        try
        {
            results = await SmartActionRunner.RunAsync(model, _probe, card.Cases, _smartStop.Token,
                progress: _ => Dispatcher.UIThread.Post(() =>
                {
                    done++;
                    waiting.Message = done < card.Cases.Count ? $"Question {done + 1} of {card.Cases.Count}..." : "Finishing...";
                }));
        }
        catch (OperationCanceledException) when (_smartStop?.IsCancellationRequested == true)
        {
            card.Output.Children.Add(Note("Stopped. Nothing is kept of this run.", Tone.Info));
        }
        finally
        {
            card.Output.Children.Remove(waiting);
            _smartStop?.Dispose();
            _smartStop = null;
            _smartRunning = null;
            card.Test.Content = "Test";
            UpdateTestButton();
            RefreshActionCards();
        }

        if (results is null) return;
        foreach (var action in results) card.Output.Children.Add(ActionResult(action));
    }

    /// <summary>What the action came to: its verdict, then each question with its time or what was wrong.</summary>
    private Control ActionResult(SmartActionResult action)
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
