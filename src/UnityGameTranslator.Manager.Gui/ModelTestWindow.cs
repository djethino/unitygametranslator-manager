using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Api;
using UnityGameTranslator.Manager.Core.Catalog;
using UnityGameTranslator.Manager.Core.Platform;
using UnityGameTranslator.Manager.Core.Settings;
using static UnityGameTranslator.Manager.Gui.Ui;

namespace UnityGameTranslator.Manager.Gui;

/// <summary>
/// Putting any model on any server through what UGT Mod asks of it — a window of its own.
///
/// 🔴 **It sets nothing, so it does not live among the settings** (user's decision, 2026-11-13). It
/// used to be a card at the bottom of "Mod defaults", fed by that screen's own server and model
/// fields: to try a model somebody had to put it in the settings first, and a model they decided
/// against was left there. The question this window answers comes BEFORE the decision to set
/// anything — *what would this model do for me* — so it has its own server, key and model, and
/// closing it writes nothing anywhere.
///
/// ⚠ The server it opens on is PROPOSED, never imposed, and the screen says where it came from:
/// the address saved in Mod defaults, or one found on this machine. A key proposed with an address
/// stays with that address — it is taken away the moment the address changes, since a key for a
/// paid provider must never be sent to whatever else somebody types next.
///
/// ⚠ The way the run is measured is the same code as before the move (AiServerProbe.MeasureAsync /
/// RunSuiteAsync): this window changes where the bench is shown, not what it measures.
/// </summary>
public sealed partial class ModelTestWindow : Window
{
    private readonly IPlatform _platform;
    private readonly SettingsStore _store;
    private readonly AiServerMemory _aiServers;
    private readonly AiServerProbe _probe = new();
    private ModelNotesDocument? _modelNotes;

    private TextBox _url = null!;
    private TextBox _apiKey = null!;
    private SearchPicker _model = null!;
    private SearchPicker _into = null!;
    private SearchPicker _from = null!;

    /// <summary>Where the proposed server came from, or empty once somebody has typed their own.</summary>
    private TextBlock _origin = null!;
    private TextBlock _status = null!;
    private TextBlock _locality = null!;

    /// <summary>What the run will cost, said before the button rather than after it.</summary>
    private TextBlock _testCost = null!;
    private TextBlock _modelNote = null!;
    private TextBlock _metrics = null!;
    private StackPanel _testOutput = null!;
    private SpinningGear _gear = null!;
    private Button _testButton = null!;

    /// <summary>
    /// Set while a run is going, so the same button can stop it.
    ///
    /// 🔴 The counterpart of the cost line: a screen that says "this will be forty requests on a
    /// paid service" and then offers no way out has told the reader about a decision they cannot
    /// take back. Null when nothing is running.
    /// </summary>
    private CancellationTokenSource? _suiteStop;

    /// <summary>The address and key Mod defaults proposed, so the key can be kept with its address.</summary>
    private string? _proposedUrl;
    private string? _proposedKey;

    /// <summary>True while the window writes into its own fields, as opposed to somebody typing.</summary>
    private bool _filling;

    public ModelTestWindow(IPlatform platform, SettingsStore store, AiServerMemory aiServers)
    {
        _platform = platform;
        _store = store;
        _aiServers = aiServers;

        Title = "Model test";
        Width = 840;
        Height = 760;
        MinWidth = 780;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = this.FindResource("SurfaceBase") as IBrush;

        Content = Build();

        Opened += async (_, _) => await StartAsync();

        // A run left going behind a closed window would keep asking a server nobody is watching.
        Closing += (_, _) => { _suiteStop?.Cancel(); _smartStop?.Cancel(); };
    }

    private Control Build()
    {
        var layout = new StackPanel { Spacing = 16, Margin = new Thickness(24) };

        layout.Children.Add(Intro(
            "Try AI models on what UGT Mod and UGT Manager ask of them. "
            + "Nothing here changes Mod defaults, Smart defaults or any game."));

        // 🔴 said first and always (user, 2026-11-23): a test sends dozens of requests, a pass thousands, and an online service bills each one
        layout.Children.Add(Callout(
            "Online AI services bill every request. A test sends dozens, a Smart pass thousands: the cost can be very high. "
            + "A model on your own computer is free and keeps the game's texts private.", Tone.Warning));

        // the two kinds of model, each in its section (user, 2026-11-23): the one UGT Mod asks while the game runs, the ones UGT Manager asks before
        layout.Children.Add(SectionTitle("Runtime model"));
        layout.Children.Add(Intro(
            "What UGT Mod asks while you play: one line at a time, as the text appears. "
            + "The game runs at the same time and shares the computer with the model. It must answer fast and keep markers like {0} or <b> as they are."));
        layout.Children.Add(ServerCard());
        layout.Children.Add(TestCard());
        layout.Children.Add(SmartSection());

        var close = new Button { Content = "Close", IsCancel = true, IsDefault = true, Classes = { "primary" } };
        close.Click += (_, _) => Close();

        // Fixed at the bottom, out of the scroll, like the bar of Mod defaults.
        var bar = new Border
        {
            Background = Brush("SurfaceBar"),
            BorderBrush = Brush("BorderSubtle"),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(24, 12),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Children = { close },
            },
        };

        var root = new DockPanel();
        DockPanel.SetDock(bar, Dock.Bottom);
        root.Children.Add(bar);
        root.Children.Add(new ScrollViewer { Content = layout });

        UpdateTestButton();
        return root;
    }

    // ---------------------------------------------------------------- server

    /// <summary>
    /// The server, its key and the model — the same three rows, in the same order and words, as the
    /// "AI translation" card of Mod defaults. Read there before written here (rule: read the
    /// neighbour): a person who has set one up must find the other identical.
    /// </summary>
    private Control ServerCard()
    {
        _url = new TextBox { Width = 300, Watermark = Endpoints.OllamaDefault };

        _apiKey = new TextBox
        {
            Width = 300,
            Watermark = "Not needed for a local server",
            PasswordChar = '*',
        };

        _model = new SearchPicker { Width = 300, TextOf = model => model as string ?? "" };

        _origin = Note("");
        _status = new TextBlock
        {
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush("TextMuted"),
            VerticalAlignment = VerticalAlignment.Center,
        };

        // ⚠ The gear this project already uses for waiting, left and tight against the line it
        // belongs to — the same shape as the AI card of Mod defaults.
        _gear = new SpinningGear(string.Empty, size: 18)
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0),
            IsVisible = false,
        };

        var find = new Button { Content = "Find local AI", FontSize = 12 };
        Busy.OnClick(find, () => FindLocalAsync(asked: true));

        // Beside the list, because that is what it acts on. One button, not a second "Test
        // connection" that sent the same request: it also tells a wrong address from a rejected key.
        var refresh = new Button { Content = "Refresh", FontSize = 12 };
        Busy.OnClick(refresh, () => ReadModelsAsync(preferred: Tag(_model), asked: true));

        _locality = Note("", Tone.Warning);
        _locality.IsVisible = false;

        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(_origin);
        panel.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { _gear, _status },
        });
        panel.Children.Add(Row("Server", _url, find));
        panel.Children.Add(Row("API key", _apiKey));
        panel.Children.Add(_locality);
        panel.Children.Add(Row("Model", _model, refresh));
        panel.Children.Add(Note("The address and key are used for this test only. They are not saved."));

        _url.TextChanged += (_, _) => OnAddressChanged();
        _model.SelectionChanged += (_, _) => { ShowModelNote(); UpdateTestButton(); };

        return Card("AI server", null, panel);
    }

    private Control TestCard()
    {
        _testButton = new Button
        {
            Content = "Test translation",
            FontSize = 12,

            // Sits on the pickers' own line rather than centred on their labels: the two beside it
            // carry a word above them, and a button floating half a line up reads as belonging to
            // neither.
            VerticalAlignment = VerticalAlignment.Bottom,
        };
        _testButton.Click += async (_, _) =>
        {
            // One button, two verbs — never a second control that is greyed out half the time.
            if (_suiteStop is { } running)
            {
                running.Cancel();
                return;
            }

            await RunSuiteAsync();
        };

        _testOutput = new StackPanel { Spacing = 6 };

        _modelNote = Note("");
        _modelNote.IsVisible = false;

        _metrics = new TextBlock
        {
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            IsVisible = false,
            Foreground = Brush("TextSecondary"),
        };

        // ⚠ Searchable, like every other language list in this product: about a hundred and eighty
        // entries is past what anybody scans, and a dropdown that could not be scrolled with the
        // wheel left no way through at all. See SearchPicker.
        //
        // Both default when the window opens and are never written anywhere — exactly like the
        // language pickers on the translations screen. Into starts on the language being set up,
        // From on the language most games are written in, or the next one when that IS the target:
        // asking a model for English from English is a job the mod never gives it.
        _into = new SearchPicker { Width = 190 };
        _from = new SearchPicker { Width = 190 };

        LanguageMark.Fill(_into, Languages.All());

        _into.SelectionChanged += (_, _) => { RefreshTestSources(); ShowTestCost(); };
        _from.SelectionChanged += (_, _) => { _testOutput.Children.Clear(); ShowTestCost(); };

        var panel = new StackPanel { Spacing = 10 };

        // Each picker carries its own word. They were laid out bare under a single "Test" label
        // with a caption naming them in order, which asked the reader to work out which was which
        // — and the two are not interchangeable.
        panel.Children.Add(Row("Languages",
            Labelled("Into", _into),
            Labelled("From", _from),
            _testButton));

        // Why the Into language is missing from From: the mod never asks a model for English from
        // English, so neither does its test.
        panel.Children.Add(Note("From never offers the Into language."));

        // ⚠ Same shape as the line above on purpose — a second caption under the same row, not a
        // control of its own. It says what the run costs BEFORE it is started: free on a local
        // server, billed per request and per token on a paid one, and this run is not small.
        _testCost = Note("");
        panel.Children.Add(_testCost);

        // Defaulted once, when the window is built, and never written anywhere: this pair aims the
        // test, it does not change a setting.
        Select(_into, _store.ResolveTargetLanguage());
        ShowTestCost();
        RefreshTestSources();

        panel.Children.Add(_modelNote);
        panel.Children.Add(_metrics);
        panel.Children.Add(_testOutput);

        // The intro says what the card is for; that the checks can be wrong belongs there, before
        // anyone reads a verdict — they are heuristics over free text (see RunSuiteAsync).
        return Card("Translation test",
            "Sends the model the same requests UGT Mod makes in a game, from easy to hard, and shows each "
            + "answer. The checks can be wrong: read the answers too.",
            panel);
    }

    /// <summary>
    /// Opens on a server somebody can test at once, and says where it came from.
    ///
    /// 1. The address saved in Mod defaults, with its key and model — one request to that address
    ///    to list what it holds, since the model may be gone.
    /// 2. Otherwise a local server: the one already found this session, or a search.
    /// 3. Otherwise nothing, and the line says what to do.
    ///
    /// ⚠ Nothing is written back in any case. Mod defaults is read, never changed.
    /// </summary>
    private async Task StartAsync()
    {
        var saved = _store.Current;

        if (!string.IsNullOrWhiteSpace(saved.AiUrl))
        {
            _proposedUrl = saved.AiUrl;
            _proposedKey = string.IsNullOrWhiteSpace(saved.AiApiKey) ? null : saved.AiApiKey;

            Fill(saved.AiUrl, saved.AiApiKey);
            Ui.Say(_origin, "Server, key and model are taken from Mod defaults. Changing them here changes nothing there.");

            await ReadModelsAsync(preferred: saved.AiModel, asked: false);
        }
        else
        {
            await FindLocalAsync(asked: false);
        }

        _modelNotes ??= await new ModelNotesProvider(_platform)
            .GetAsync(offline: !saved.OnlineMode);
        ShowModelNote();

        await StartSmartAsync();
    }

    /// <summary>Writes the window's own fields; never reads as somebody typing.</summary>
    private void Fill(string url, string? key)
    {
        _filling = true;
        try
        {
            _url.Text = url;
            _apiKey.Text = key ?? "";
        }
        finally
        {
            _filling = false;
        }
    }

    /// <summary>
    /// The address was typed over, so what was listed for the old one no longer applies, the
    /// origin line stops being true, and a key proposed for the old address does not follow.
    /// </summary>
    private void OnAddressChanged()
    {
        ShowLocality();
        ShowTestCost();

        if (_filling)
        {
            UpdateTestButton();
            return;
        }

        var url = _url.Text?.Trim() ?? "";
        var keyStays = _proposedKey is not null
                       && _apiKey.Text == _proposedKey
                       && SameServer(url, _proposedUrl);

        if (_proposedKey is not null && _apiKey.Text == _proposedKey && !keyStays)
        {
            _apiKey.Text = "";
            Ui.Say(_origin, "The key from Mod defaults is only used with its own server, so it was removed.", Tone.Warning);
        }
        else if (!keyStays)
        {
            Ui.Say(_origin, "");
        }

        if (_model.Items.Count > 0)
        {
            _model.Items.Clear();
            Ui.Say(_status, "Press Refresh to read the models of this address.");
        }

        UpdateTestButton();
    }

    private static bool SameServer(string typed, string? proposed) =>
        proposed is not null
        && string.Equals(typed.TrimEnd('/'), proposed.Trim().TrimEnd('/'), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Greyed until a run can start, and the tooltip says what is missing: a control that cannot
    /// act and does not say why is a dead end.
    /// </summary>
    private void UpdateTestButton()
    {
        // While a run is going the same button is "Stop tests", and it must stay pressable.
        if (_suiteStop is not null) return;

        // one test at a time in the window: while a Smart test runs, this one waits for it and says so
        var why = _smartStop is not null ? "A Smart test is running."
                  : string.IsNullOrWhiteSpace(_url.Text) ? "Enter a server address first."
                  : _model.SelectedItem is null ? "Choose a model first."
                  : null;

        _testButton.IsEnabled = why is null;
        ToolTip.SetTip(_testButton, why);
    }

    /// <summary>
    /// Looks for a local server and proposes the first one found.
    ///
    /// Remembered for the session (AiServerMemory, shared with Mod defaults): sweeping six ports
    /// again on every visit answers a question that has not changed. Pressing the button is the
    /// explicit ask, and sweeps again.
    /// </summary>
    private async Task FindLocalAsync(bool asked)
    {
        Ui.Say(_status, "Looking for a local AI server...");
        _model.Items.Clear();
        UpdateTestButton();

        // ⚠ Turning for the whole search, and stopped in a finally: an indicator left spinning
        // after a failure says the program is still working when it has given up.
        _gear.IsVisible = true;

        IReadOnlyList<AiServer> servers;
        try
        {
            if (!asked && _aiServers.Remembered is { } known)
            {
                servers = known;
            }
            else
            {
                if (asked) _aiServers.Forget();
                servers = await _probe.DiscoverAsync();
                _aiServers.Remember(servers);
            }
        }
        finally
        {
            _gear.IsVisible = false;
        }

        _proposedUrl = null;
        _proposedKey = null;

        if (servers.Count == 0)
        {
            Ui.Say(_origin, "");
            Ui.Say(_status, "No local AI server found. Enter the address of a server, then press Refresh.",
                   Tone.Warning);
            return;
        }

        var server = servers[0];

        // A local server needs no key, and the key of another address does not follow to this one.
        Fill(server.Url, null);
        Ui.Say(_origin, $"{server.Product} found on this computer.");
        ShowModels(server.Models, preferred: null);
    }

    /// <summary>
    /// Reads what the address in the field holds.
    ///
    /// Also what tells a wrong address from a rejected key — the two look the same from here, so the
    /// message says both.
    /// </summary>
    /// <param name="asked">
    /// True when somebody pressed Refresh: a server that does not answer is then an error. At
    /// opening it is an ordinary situation — a laptop away from its server — and only amber.
    /// </param>
    private async Task ReadModelsAsync(string? preferred, bool asked)
    {
        var url = _url.Text?.Trim();
        if (string.IsNullOrWhiteSpace(url))
        {
            Ui.Say(_status, "Enter an address first.", Tone.Error);
            return;
        }

        _model.Items.Clear();
        UpdateTestButton();

        // The asking and the way a refusal is said are shared with Smart defaults (ModelListing).
        var models = await new ModelListing(_probe, _status, _gear).ReadAsync(url, _apiKey.Text?.Trim(), asked);
        if (models is null) return;

        ShowModels(models, preferred);
    }

    /// <summary>
    /// Lists the models, and picks one only when the choice is already made: the one Mod defaults
    /// holds, or the only one there is. Never the first of several — that would be choosing what
    /// to test for somebody.
    /// </summary>
    private void ShowModels(IReadOnlyList<string> models, string? preferred)
    {
        _model.Items.Clear();
        foreach (var name in models) _model.Items.Add(name);

        var amount = Composition.Amount(models.Count, "model", "models");

        if (models.Count == 0)
        {
            Ui.Say(_status, "This server holds no model yet.", Tone.Warning);
        }
        else if (!string.IsNullOrWhiteSpace(preferred)
                 && models.Any(name => string.Equals(name, preferred, StringComparison.Ordinal)))
        {
            Select(_model, preferred);
            Ui.Say(_status, $"{amount} on this server. {preferred} is selected.", Tone.Success);
        }
        else if (!string.IsNullOrWhiteSpace(preferred))
        {
            // Said, and the saved name is NOT quietly replaced by another: the choice stays theirs.
            Ui.Say(_status, $"{amount} on this server, but {preferred} is not one of them. Choose a model.",
                   Tone.Warning);
        }
        else if (models.Count == 1)
        {
            Select(_model, models[0]);
            Ui.Say(_status, $"{amount} on this server.", Tone.Success);
        }
        else
        {
            Ui.Say(_status, $"{amount} on this server. Choose one.", Tone.Success);
        }

        ShowModelNote();
        UpdateTestButton();
    }

    /// <summary>
    /// Puts the caution in step with the address, or takes it away when there is nothing to say.
    ///
    /// ⚠ An empty field says nothing either: somebody who has not typed an address yet has not
    /// made a decision to be cautioned about.
    /// </summary>
    private void ShowLocality()
    {
        var typed = _url.Text?.Trim();

        var caution = string.IsNullOrWhiteSpace(typed) ? null : Endpoints.CautionFor(typed);

        _locality.Text = caution ?? "";
        _locality.IsVisible = caution is not null;
    }

    /// <summary>
    /// A control with its word above it, for the places where several sit side by side on one row
    /// and the row's own label cannot name them all.
    /// </summary>
    private static Control Labelled(string label, Control control)
    {
        var stack = new StackPanel { Spacing = 2 };

        stack.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 10,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brush("TextMuted"),
        });

        stack.Children.Add(control);
        return stack;
    }

    // `new`: Control has a Tag property of its own, and what a picker's row stands for is not it.
    private new static string? Tag(SearchPicker box) => ModSettingControls.Tag(box);

    private static void Select(SearchPicker box, string? value) =>
        ModSettingControls.Select(box, value);

    // ---------------------------------------------------------------- the bench (moved from Mod defaults)

    /// <summary>
    /// Says what pressing the button will spend, and updates as the pair of languages changes.
    ///
    /// 🔴 **Because this run is not free for everyone.** On a local server it costs a wait; on a
    /// paid endpoint it is billed per request and per token, and a bench that quietly fires
    /// several dozen requests is a bill nobody agreed to. So the figures come BEFORE the button,
    /// not in a summary afterwards.
    ///
    /// ⚠ Counted from the cases themselves (ModelTestSuite.Cost), never written down here: add a
    /// case and this follows on its own. A number typed into this screen would be right the day it
    /// was typed and quietly wrong at the next commit.
    ///
    /// ⚠ The token figure is announced as approximate and has to stay that way — four characters
    /// to a token holds for Latin scripts and not at all for Chinese, where it is closer to one.
    /// </summary>
    private void ShowTestCost()
    {
        var language = Tag(_into) ?? _store.ResolveTargetLanguage();
        var cost = ModelTestSuite.Cost(language, sourceCode: Tag(_from), rate: true);

        var retries = cost.MostRequests > cost.Requests
            ? $" (up to {cost.MostRequests} with retries)"
            : "";

        // Amber only where it costs money: the same address test the AI card's caution uses. On a
        // server this person runs, the figures are a wait, not a bill.
        var url = _url.Text?.Trim() ?? "";
        var paid = url.Length > 0 && !Endpoints.IsOnYourOwnNetwork(url);

        Ui.Say(_testCost,
            $"{cost.Cases} tests: {cost.Requests} requests{retries}, about {cost.AboutTokens:N0} tokens."
            + (paid ? " An online service bills each one." : ""),
            paid ? Tone.Warning : Tone.Neutral);
    }

    /// <summary>
    /// Fills "From" with the sources we hold, minus the one being translated into.
    ///
    /// Offering it would let somebody ask a model to translate a language into itself, which the
    /// mod never does and which answers nothing — measured, some models reply in a third language
    /// entirely. So the list is rebuilt whenever "Into" moves, and any earlier result is cleared:
    /// marks gathered for another pair are marks under the wrong heading.
    /// </summary>
    private void RefreshTestSources()
    {
        _testOutput.Children.Clear();

        var into = Tag(_into) ?? _store.ResolveTargetLanguage();
        var wanted = ModelTestSuite.SourceFor(into).Code;

        // 🔴 **The NAME comes from the shared catalogue, never from the fixture's own label.** A
        // fixture calls its language whatever its author wrote — "Chinese" where the catalogue says
        // "Simplified Chinese" — and a name that is not the catalogue's is a name nothing can match:
        // the flag is looked up by it, so the row lost its flag and read differently from every
        // other language list in the product. The fixture decides WHICH languages can be tested;
        // what each one is called is not its to say.
        LanguageMark.Fill(_from, Fixtures.All
            .Where(set => !string.Equals(set.Code, into, StringComparison.OrdinalIgnoreCase))
            .Select(set => (set.Code, Languages.NameOf(set.Code) ?? set.Language)));

        Select(_from, wanted);
    }

    /// <summary>
    /// Says what we have run ourselves against the selected model, and nothing more.
    ///
    /// Never a recommendation, and never a ranking: the suite is a heuristic on free text, and
    /// the machine matters as much as the model. Silence when we have never run it — an absent
    /// line is honest, an invented one is not.
    /// </summary>
    private void ShowModelNote()
    {
        var model = Tag(_model);
        var text = model is null ? null : ModelNotesProvider.Describe(_modelNotes, model);

        _modelNote.Text = text ?? "";
        _modelNote.IsVisible = text is not null;
    }

    /// <summary>
    /// Runs the instruction suite and shows every answer beside its verdict.
    ///
    /// Showing the answer is the point, not decoration: the checks are heuristics over free
    /// text and produce both false positives and false negatives — a model that repeats the
    /// rules before answering makes a placeholder look duplicated and a technical term look
    /// preserved, on the very same reply. Whoever reads this has to be able to see that.
    /// </summary>
    private async Task RunSuiteAsync()
    {
        var model = Tag(_model);
        var url = _url.Text?.Trim();
        if (model is null || string.IsNullOrWhiteSpace(url)) return;

        // The key as typed at the start of the run, sent on every request of it exactly as a game
        // sends `ai_api_key` — and shown nowhere.
        var key = string.IsNullOrWhiteSpace(_apiKey.Text) ? null : _apiKey.Text.Trim();

        _suiteStop = new CancellationTokenSource();
        _testButton.Content = "Stop tests";
        RefreshActionCards();
        _testOutput.Children.Clear();

        // Sits at the bottom of the list, which is where the next result will appear. A model
        // slow enough to spill out of video memory takes long enough between answers that a
        // finished-looking screen is the honest reading — this is what says otherwise.
        var waiting = new SpinningGear("Measuring how long a line takes...");
        _testOutput.Children.Add(waiting);

        // Measured first, and shown on its own line: what a model costs to run is a different
        // question from whether it obeys, and both decide whether someone keeps it.
        Ui.Say(_metrics, "Measuring...");

        // Declared out here: the summary below the try reads them, and a cancellation must
        // still leave them in a state that can be reported.
        var passed = 0;
        var required = 0;
        var echoed = 0;
        var done = 0;
        var experimentalStarted = false;
        var outcomes = new List<ModelTestResult>();

        // ⚠ try/finally, not a defensive catch: the button has to come back whatever
        // happens, and a cancellation is a path the reader ASKED for rather than a fault
        // to swallow — it is reported on screen just below.
        try
        {
            // The token reaches the measurement too, or "Stop" would sit unanswered through the four
            // requests this makes before the suite even starts.
            var trial = await _probe.MeasureAsync(url, model, _suiteStop.Token, apiKey: key);
            // ⚠ The wording lives on AiTrial, not here: the CLI prints the same fact and the two
            // must not phrase it differently. It also states a SHARE — a model 83% on the card was
            // being announced as running on the processor.
            var gpu = trial.GpuText;

            if (trial.Succeeded)
            {
                // Amber when part of the model runs on the processor: that is the reading which
                // explains slow lines, and in grey it sat unread among the timings.
                _metrics.Foreground = Brush(trial.SplitWithProcessor ? "StatusWarning" : "TextSecondary");
                _metrics.Text =
                    $"First line: {trial.Elapsed.TotalSeconds:F1}s "
                    + (trial.FirstRunWasCold ? "(model loading)" : "(model already loaded)")
                    + $" · then {(trial.WarmElapsed ?? trial.Elapsed).TotalSeconds:F1}s per line"
                    + $" · {trial.VramText} of video memory · GPU {gpu}."
                    + Environment.NewLine
                    + "Measured with no game running. Expect slower while playing.";
            }
            else
            {
                Ui.Say(_metrics, $"Could not measure ({trial.Detail}).", Tone.Error);
            }

            // The pair the reader chose on this screen, not the setting being edited: this test asks
            // "what would this model do", and that question is theirs to aim.
            var language = Tag(_into) ?? _store.ResolveTargetLanguage();
            var sourceCode = Tag(_from);


            // Known before the first request, which is the point: "3 of 9" tells someone there is
            // more coming. A bare spinner would not.
            var total = ModelTestSuite.Build(language, sourceCode: sourceCode).Count;
            waiting.Message = $"Running test 1 of {total}...";

            var from = ModelTestSuite.SourceFor(language, sourceCode);

            // The ceiling is the mod's own (Placeholders.MaxAttempts), never a number typed here.
            _testOutput.Children.Add(Note(
                $"From {from.Language} into {Languages.NameOf(language)}, like UGT Mod: up to "
                + $"{Placeholders.MaxAttempts} attempts per line, then the line is left untranslated. "
                + "The times are what you would wait in the game."));

            await _probe.RunSuiteAsync(url, model, language, ct: _suiteStop.Token,
                                      sourceCode: sourceCode, rate: true, apiKey: key,
                                      onResult: result =>
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (result.Test.UnlocksOption is null && !result.Test.ForReading)
                    {
                        required++;
                        if (result.Passed) passed++;
                    }
                    if (result.EchoedInstructions) echoed++;

                    outcomes.Add(result);
                    done++;

                    // The experimental cases are a different subject and had nothing to say so: they
                    // sat in the same list, in the same shape, as though a "cannot" there counted
                    // against the model. It does not — the mod ships that option off — and the score
                    // above does not include them. A heading is the cheapest way to stop the reader
                    // adding them up with the rest.
                    if (result.Test.UnlocksOption is not null && !experimentalStarted)
                    {
                        experimentalStarted = true;

                        _testOutput.Children.Insert(_testOutput.Children.Count - 1, new TextBlock
                        {
                            Text = "EXPERIMENTAL — not counted above",
                            FontSize = 10,
                            FontWeight = FontWeight.SemiBold,
                            Foreground = Brush("TextMuted"),
                            Margin = new Thickness(0, 10, 0, 0),
                        });

                        // Both must pass: refusing invented words while still translating other
                        // real languages is not what the option promises.
                        var aside = Note("These two only decide whether UGT Mod's 'strict_source' "
                                         + "option works with this model. It is off by default, so "
                                         + "\"cannot\" is not a failure. Both must pass.");
                        aside.Margin = new Thickness(0, 0, 0, 4);
                        _testOutput.Children.Insert(_testOutput.Children.Count - 1, aside);
                    }

                    // Inserted above the gear so the gear stays last: results accumulate, and the
                    // thing that says "more is coming" keeps sitting where the next one will land.
                    _testOutput.Children.Insert(_testOutput.Children.Count - 1, TestRow(result));

                    waiting.Message = done < total
                        ? $"Running test {done + 1} of {total}..."
                        : "Finishing...";
                    waiting.IsVisible = done < total;
                });
            });
        }
        // Only the stop the person asked for: any other cancellation is not "you stopped".
        catch (OperationCanceledException) when (_suiteStop?.IsCancellationRequested == true)
        {
            _testOutput.Children.Add(Note("Stopped. The results above are from before you stopped.",
                                          Tone.Info));
            return;
        }
        finally
        {
            // The spinner is normally taken down by the summary below; on a cancellation there is
            // no summary, and a gear left turning says the run is still going.
            _testOutput.Children.Remove(waiting);

            _suiteStop?.Dispose();
            _suiteStop = null;
            _testButton.Content = "Test translation";
            UpdateTestButton();
            RefreshActionCards();
        }

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            _testOutput.Children.Remove(waiting);

            _testOutput.Children.Add(new TextBlock
            {
                Text = $"Passed {passed} of {required} required tests.",
                FontWeight = FontWeight.SemiBold,
                Margin = new Thickness(0, 8, 0, 0),
                Foreground = Brush(passed == required ? "StatusSuccess" : "StatusWarning"),
            });

            // ⚠ Its own line, below the score and in the muted colour the marks themselves use —
            // never folded into the figure above. That one counts instructions a machine verified;
            // this one is the model grading its own work, in a language it may not even have. Two
            // different kinds of claim, and merging them would give the weaker one the authority
            // of the stronger. See ModelTestResult.SelfAssessment.
            var marks = outcomes.Where(r => r.SelfAssessment is not null)
                                .Select(r => r.SelfAssessment!.Value)
                                .ToList();

            if (marks.Count > 0)
            {
                _testOutput.Children.Add(Note(
                    $"Self-assessment: {marks.Average():F1}/10 on average ({marks.Count} answers). "
                    + "The model's own opinion, not a test result."));
            }

            // Said next to the mark, never inside it: a line that passed after the mod corrected
            // something does work in a game, and the model still got it wrong first. Two models
            // can share a score and not share that.
            var helped = outcomes.Count(r => r.Test.UnlocksOption is null && r.PassedWithHelp);
            if (helped > 0)
            {
                _testOutput.Children.Add(Note(
                    $"{Composition.Amount(helped, "test", "tests")} passed only after UGT Mod fixed "
                    + "the answer."));
            }

            // The figures a player actually needs, and only those — what a line costs them in
            // waiting, how often it had to be asked twice, and what stayed untranslated.
            if (ModelTestSuite.Summarise(outcomes) is { Length: > 0 } summary)
            {
                _testOutput.Children.Add(new TextBlock
                {
                    Text = summary,
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 2, 0, 0),
                    // Amber when lines were given up on: that sentence is the warning of the run.
                    Foreground = Brush(ModelTestSuite.AnyGaveUp(outcomes) ? "StatusWarning" : "TextSecondary"),
                });
            }

            // Said with the times, because it usually explains them: a model split with the
            // processor is not slow, it is too big for this card, and the answer is a smaller one.
            if (_probe.LastPlacement is { } placement)
            {
                var where = Note($"This model holds {placement}",
                                 _probe.LastPlacementSplit ? Tone.Warning : Tone.Neutral);
                where.FontSize = 12;
                _testOutput.Children.Add(where);
            }

            if (echoed > 0)
            {
                // Reason enough on its own: the mod puts what comes back into the game, word for word.
                _testOutput.Children.Add(Note(
                    $"{Composition.Amount(echoed, "answer", "answers")} repeated the instructions. "
                    + "Avoid this model: UGT Mod shows its answers in the game as they are.",
                    Tone.Warning));
            }

            _testButton.IsEnabled = true;
        });
    }

    private Control TestRow(ModelTestResult result)
    {
        var experimental = result.Test.UnlocksOption is not null;

        // A case with no verdict is a third outcome: nobody judged it. Neither mark would be
        // true, and either would move a score that is meant to say something precise.
        var mark = result.Test.ForReading
            ? "read"
            : experimental
                ? (result.Passed ? "can" : "cannot")
                : (result.Passed ? "pass" : "fail");

        // An experimental test never fails a model, so "cannot" must not be red — that would read
        // as a defect where there is none. But it was grey on both sides, and grey buried the one
        // outcome worth seeing: "can" means an option the mod keeps off can be switched on for
        // this model, and almost no model manages it. Green for the gain, amber for the closed
        // door — visible, and unmistakably not an error.
        // Blue, the colour this program already uses for something worth knowing that is not a
        // judgement — never the grey of a disabled thing, which would read as "skipped".
        var colour = result.Test.ForReading
            ? "StatusInfo"
            : experimental
                ? (result.Passed ? "StatusSuccess" : "StatusWarning")
                : (result.Passed ? "StatusSuccess" : "StatusError");

        var body = new StackPanel { Spacing = 2 };

        // Verdict on the left, what it cost on the right. A model that gets there on the third
        // attempt is not the model that gets there on the first, and the difference is a wait the
        // player sits through with the original text still on screen.
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };

        var title = new TextBlock
        {
            Text = $"[{mark}]  {result.Test.Name}",
            FontWeight = FontWeight.SemiBold,
            FontSize = 12,
            Foreground = Brush(colour),
        };

        Grid.SetColumn(title, 0);
        header.Children.Add(title);

        // Always written, and always over the ceiling. The count alone hid two things: that a line
        // asked once is a line that went well, and that a line asked three times came within one
        // attempt of being left in its original language. Nothing here is worth hiding — the way
        // the mod works is the thing being measured.
        var cost = $"{result.Elapsed.TotalSeconds:F1}s · "
                 + (result.Test.CanBeAskedAgain
                    ? $"{result.Attempts} of {Placeholders.MaxAttempts} requests"
                    // Nothing to check in the answer, so nothing to ask again.
                    : $"{result.Attempts} request (no retry)");

        if (!result.Accepted) cost += " · failed, left untranslated";
        else if (result.Repaired) cost += " · fixed by UGT Mod";
        // A test can fail on an answer the mod took at the first request: every placeholder is there,
        // so nothing asked for a second one — a word left as it was, a colour around the wrong words.
        // The count alone read as an error nobody retried.
        if (result.Accepted && !result.Passed && !result.Test.ForReading) cost += " · accepted by UGT Mod";

        // Not a failure: the mod takes this off before a player sees it. Said because it is a
        // habit rather than an accident — a model that wraps one answer wraps them all, and that
        // separates two models that both pass.
        if (result.NeededCleaning) cost += " · extra text removed by UGT Mod";

        var costText = new TextBlock
        {
            Text = cost,
            FontSize = 11,
            Foreground = Brush(result.Accepted ? "TextMuted" : "StatusError"),
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
        };

        Grid.SetColumn(costText, 1);
        header.Children.Add(costText);

        body.Children.Add(header);

        body.Children.Add(new TextBlock
        {
            Text = $"asked: {result.Test.Source.ReplaceLineEndings(" / ")}",
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush("TextMuted"),
        });

        // 🔴 **What was being asked FOR, before what came back.** The command line has always
        // printed this and this window never did, so a failed case showed a question and an answer
        // and no reason — and on the two refusal cases the answer is a perfectly good translation,
        // marked wrong, with nothing on screen saying the model was supposed to decline instead.
        // Somebody reading that concludes the tester is broken, and they are right to.
        //
        // ⚠ Before the answer, not after: the expectation is the question the answer is judged
        // against, and read afterwards it arrives as an excuse for a verdict already given.
        //
        // ⚠ Not only on failures. A case that passed still says what it was asked to do — that is
        // what makes the twenty-two of them readable as a list rather than as a score.
        if (result.Test.Expectation is { Length: > 0 } expectation)
        {
            body.Children.Add(new TextBlock
            {
                Text = $"expected: {expectation}",
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("TextMuted"),
            });
        }

        body.Children.Add(new TextBlock
        {
            Text = $"answer: {result.Answer?.ReplaceLineEndings(" / ") ?? "(empty)"}",
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush("TextSecondary"),
        });

        // What the reader is being asked to look at. Only these cases carry it, and it is the
        // whole of their content: there is no verdict to read instead.
        if (result.Test.ReadThisFor is { } question)
        {
            body.Children.Add(new TextBlock
            {
                Text = question,
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("TextMuted"),
            });
        }

        // ⚠ Called a self-assessment wherever it appears, and never placed where a verdict goes:
        // the model marked its own work, in a language it may not have. See
        // ModelTestResult.SelfAssessment — the number is worth something as a gap between two
        // runs, very little on its own, and it never overrules the reader.
        if (result.SelfAssessment is { } assessment)
        {
            body.Children.Add(new TextBlock
            {
                Text = $"self-assessment: {assessment}/10",
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("TextMuted"),
            });
        }

        if (experimental)
        {
            body.Children.Add(Note(result.Passed
                ? $"Passed: UGT Mod's '{result.Test.UnlocksOption}' option can be turned on for this model."
                : $"Failed: keep UGT Mod's '{result.Test.UnlocksOption}' option off."));

            // Shown on success too, and in amber so it is not read as small print under a green
            // mark. Passing means the model is capable, not that the option is safe: the mod
            // ships it disabled because its failure mode is silent, and a green line saying
            // "you may switch it on" with nothing beside it would quietly recommend it.
            if (result.Test.Caveat is not null)
                body.Children.Add(Note(result.Test.Caveat, Tone.Warning));
        }

        if (result.Untranslated)
            body.Children.Add(Note("Came back untranslated. Counted as a failure.", Tone.Warning));

        if (result.EchoedInstructions)
        {
            body.Children.Add(Note("The model repeated the instructions. Only its last line was checked.",
                                   Tone.Warning));
        }

        // Set apart by its frame, not only by its wording: these two answer a different question
        // from the rest, and a row that looks identical to a required one gets counted with them.
        // Indented and marked down the left edge — enough to read as an aside, not so much as to
        // look like a warning.
        return new Border
        {
            Background = Brush("SurfaceBase"),
            BorderBrush = Brush(experimental ? "StatusWarning" : "BorderSubtle"),
            BorderThickness = experimental
                ? new Thickness(3, 1, 1, 1)
                : new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 8),
            Margin = experimental ? new Thickness(14, 0, 0, 0) : default,
            Child = body,
        };
    }
}
