using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using UnityGameTranslator.Manager.Core.Api;
using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.Model;
using static UnityGameTranslator.Manager.Gui.Ui;

namespace UnityGameTranslator.Manager.Gui;

/// <summary>
/// WHICH MODEL, AND HOW HARD IT REASONS, for the Manager's own AI: one row for « All actions » and a folded « Per action » with a row
/// for each of the eight kinds (<see cref="SmartKinds"/>), then a folded « Advanced »: how a line is asked, common to every action (<see cref="SmartTuning"/>).
///
/// 🔴 **One block, two screens** (2026-11-14): the window of Smart defaults and the Smart tab of a game both hold their choices in this
/// shape — two blocks that do the same thing are read in the same order. The block keeps nothing on disk: it shows what it is given
/// and hands back what is on screen (<see cref="WriteTo"/>); the screen decides when anything is written (<c>Apply (N)</c>).
///
/// ⚠ A kind whose model is « Same as All actions » holds nothing of its own, and its level is greyed with the reason. A choice of its
/// own replaces All actions WHOLE — model and level — it does not borrow one half.
/// </summary>
public sealed class SmartChoicesBlock : StackPanel
{
    /// <summary>
    /// The four levels, in the order they are offered. « Recommended » is the first and where everything starts: it says what it is for the action it sits on (« Recommended (Off) »),
    /// and plainly « Recommended » on the row of All actions, where it means each action's own.
    /// </summary>
    private static Choice[] LevelsFor(string? kind)
    {
        string recommended = kind is null ? SmartEfforts.Label(null)
            : $"{SmartEfforts.Label(null)} ({SmartEfforts.RecommendedSaid(PassSteps.All.Where(s => s.Kind == kind).Select(s => s.Reasons))})";
        return new Choice[]
        {
            new("", recommended),
            new(SmartEfforts.Off, SmartEfforts.Label(SmartEfforts.Off)),
            new(SmartEfforts.Low, SmartEfforts.Label(SmartEfforts.Low)),
            new(SmartEfforts.ModelDefault, SmartEfforts.Label(SmartEfforts.ModelDefault)),
        };
    }

    private const string NotSet = "Not set";
    private const string SameAsAll = "Same as All actions";

    private readonly SearchPicker _allModel = Picker();
    private readonly SearchPicker _allEffort = Picker();
    private readonly Dictionary<string, (SearchPicker Model, SearchPicker Effort)> _own = new(StringComparer.Ordinal);

    /// <summary>Where each action's test sits on its row (<see cref="ShowTests"/>), under what the action asks.</summary>
    private readonly Dictionary<string, StackPanel> _testSlots = new(StringComparer.Ordinal);
    private Control? _costWarning;
    private readonly Expander _perAction;
    private readonly TextBlock _perActionHeader;
    private IReadOnlyList<string> _models = Array.Empty<string>();
    private bool _filling;

    // ── decision models (user, 2026-11-26): closed questions only, offered where a kind asks one ──────────────────────
    private readonly CheckBox _useDecision = new() { Content = "Use a decision model for closed questions", FontSize = 12 };
    private readonly SearchPicker _allDecision = Picker();
    private readonly Dictionary<string, SearchPicker> _ownDecision = new(StringComparer.Ordinal);

    /// <summary>
    /// The switch of a kind that asks a closed question: which model answers them — the general one (its list and its level shown) or a decision model (its list only, no level:
    /// a decision model does not reason). One field at a time (user, 2026-11-26: « un switch … et 1 seul champ »).
    /// </summary>
    private readonly Dictionary<string, (RadioButton General, RadioButton Decision, Control GeneralFields, Control DecisionField, Control Others)> _switch = new(StringComparer.Ordinal);

    /// <summary>All actions's decision model as it was before the last change of it: a kind that followed it keeps following the new one.</summary>
    private string? _shownAllDecision;
    private IReadOnlyList<string> _decisionModels = Array.Empty<string>();
    private string _whyNoDecision = "Press Refresh to read the models of the server.";

    /// <summary>Raised when somebody changes a row — never when the block is filled.</summary>
    public event EventHandler? Changed;

    /// <param name="title">The title of the first row: « All actions ».</param>
    /// <param name="modelRowExtra">What sits beside the model of All actions and acts on its list (the Refresh that reads the server).</param>
    /// <param name="perActionOpen">Whether « Per action » starts unfolded: in Smart defaults, where each action is set and tested; folded on a game's Smart tab (user, 2026-11-23).</param>
    public SmartChoicesBlock(string title, Control? modelRowExtra, bool perActionOpen = false)
    {
        Spacing = 10;

        Children.Add(Card(title, null, AllRows(modelRowExtra)));
        // how a line is asked, for every action: right under what every action uses, folded (user, 2026-11-25: it sat at the very bottom, after the tests)
        Children.Add(AdvancedRows());

        var body = new StackPanel { Spacing = 10 };
        foreach (var kind in SmartKinds.All)
        {
            // a little narrower than All actions's: inside the action's card, two boxes side by side ran past its edge
            var model = Picker(CardPicker);
            var effort = Picker(CardPicker);
            _own[kind.Id] = (model, effort);

            model.SelectionChanged += (_, _) => OnPicked();
            effort.SelectionChanged += (_, _) => OnPicked();

            var slot = new StackPanel();
            _testSlots[kind.Id] = slot;
            var rows = new StackPanel { Spacing = 6 };
            if (SmartKinds.AsksClosed(kind.Id))
            {
                string group = $"{kind.Id}-{GetHashCode()}";
                var general = new RadioButton { Content = "General model", GroupName = group, FontSize = 12, IsChecked = true };
                var decide = new RadioButton { Content = "Decision model", GroupName = group, FontSize = 12 };
                var decision = Picker(CardPicker);
                _ownDecision[kind.Id] = decision;
                decision.SelectionChanged += (_, _) => OnPicked();
                // both fields labelled above, so the two boxes sit on one line (user, 2026-11-24: one labelled and not the other set them at two heights)
                var decisionField = Row("", Labelled("Decision model", decision));
                Control generalFields, others;
                if (OnlyClosed(kind.Id))
                {
                    // every question has a fixed answer: one model or the other answers the whole action (user, 2026-11-26), one field at a time
                    generalFields = Row("", Labelled("General model", model), Labelled("Reasoning", effort));
                    others = Note("A question too long for the decision model goes to the model of All actions.");
                    rows.Children.Add(Row("Answered by", general, decide));
                    rows.Children.Add(generalFields);
                    rows.Children.Add(decisionField);
                    rows.Children.Add(others);
                }
                else
                {
                    // 🔴 the action ALSO asks questions a decision model cannot answer (it writes nothing): its general model is always there, and the switch is only for its
                    // yes/no questions, named (user, 2026-11-26: a switch for the whole action read as « this action uses the decision model » while most of it did not)
                    generalFields = Row("", Labelled("General model", model), Labelled("Reasoning", effort));
                    others = Note(YesNoOf(kind.Id));
                    rows.Children.Add(generalFields);
                    rows.Children.Add(Row("Yes/no questions", general, decide));
                    rows.Children.Add(others);
                    rows.Children.Add(decisionField);
                }
                _switch[kind.Id] = (general, decide, generalFields, decisionField, others);
                general.IsCheckedChanged += (_, _) => { ShowSwitch(kind.Id); OnPicked(); };
                decide.IsCheckedChanged += (_, _) => { ShowSwitch(kind.Id); OnPicked(); };
            }
            else
                // both fields labelled above, so the two boxes sit on one line (user, 2026-11-24: one labelled and not the other set them at two heights)
                rows.Children.Add(Row("", Labelled("Model", model), Labelled("Reasoning", effort)));
            // 🔴 each action in a card of its own, named in its title, what it does under it, then its models, then its test and results (user, 2026-11-26: « pas de
            // démarcation entre les tests, on ne sait pas quoi correspond à quoi »)
            body.Children.Add(Card(kind.Label, kind.Does, new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    NeedsLine(kind),
                    rows,
                    slot,
                },
            }));
        }

        _perActionHeader = new TextBlock { Text = "Per action", FontSize = 12, Foreground = Palette.Of("TextSecondary") };
        _perAction = new Expander
        {
            Header = _perActionHeader,
            Content = body,
            IsExpanded = perActionOpen,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        Children.Add(_perAction);

        _allModel.SelectionChanged += (_, _) => OnPicked();
        _allEffort.SelectionChanged += (_, _) => OnPicked();
        _allDecision.SelectionChanged += (_, _) => OnPicked();
        _useDecision.IsCheckedChanged += (_, _) => OnPicked();

        FillLevels(_allEffort, null, null);
        foreach (var (id, pair) in _own) FillLevels(pair.Effort, id, null);
        Fill(_allModel, NotSet, null);
        foreach (var pair in _own.Values) Fill(pair.Model, SameAsAll, null);
        FillDecision(_allDecision, null, null);
        foreach (var picker in _ownDecision.Values) FillDecision(picker, null, null);
        foreach (var id in _switch.Keys) ShowSwitch(id);
        ShowEnabled();
    }

    /// <summary>Whether every question a kind asks has a fixed answer: a decision model can then answer the whole action.</summary>
    private static bool OnlyClosed(string kind) => PassSteps.All.Where(s => s.Kind == kind && s.IsAskable).All(s => s.Closed);

    /// <summary>The yes/no questions of a kind that also asks others: what its switch is for, named.</summary>
    private static string YesNoOf(string kind) => kind switch
    {
        "hypotheses" => "Does a code library hold text a player reads?",
        "shaping" => "Does a text hold parts a player does not see? (Whether a sentence goes on across lines is asked during the translation, of the general model.)",
        "glossary" => "Are two words two names for the same thing?",
        _ => "The questions of this action with a yes or no answer.",
    };

    /// <summary>
    /// An action asked only with fixed answers: one field at a time, the general model and its level or the decision model. An action that also writes: its general model always,
    /// and the decision model of its yes/no questions when the switch says so.
    /// </summary>
    private void ShowSwitch(string kind)
    {
        var (_, decide, generalFields, decisionField, others) = _switch[kind];
        bool decides = decide.IsChecked == true;
        decisionField.IsVisible = decides;
        if (OnlyClosed(kind))
        {
            generalFields.IsVisible = !decides;
            others.IsVisible = decides;
        }
    }

    private Control AllRows(Control? modelRowExtra)
    {
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(modelRowExtra is null ? Row("General model", _allModel) : Row("General model", _allModel, modelRowExtra));
        panel.Children.Add(Row("Reasoning", _allEffort));
        panel.Children.Add(Note("Used by every action that has no choice of its own. Recommended is the level each action was measured with."));
        // the decision model: an option on what All actions asks, after the model it adds to (name-things-in-ui.md: an option goes after what it governs)
        panel.Children.Add(_useDecision);
        panel.Children.Add(Row("Decision model", _allDecision));
        panel.Children.Add(Note("A decision model only picks an answer from a fixed list, fast and with its confidence. It answers the questions with a fixed answer (yes or no, all, some or none). The general model answers the others."));
        return panel;
    }

    // ── Advanced: how a line is asked, common to every action (SmartTuning) ──────────────────────

    private readonly SearchPicker _temperature = new() { Width = 120, TextOf = item => item.ToString() ?? "" };
    private readonly SearchPicker _repairTemperature = new() { Width = 120, TextOf = item => item.ToString() ?? "" };
    private readonly SearchPicker _attempts = new() { Width = 120, TextOf = item => item.ToString() ?? "" };
    private readonly TextBox _seed = new() { Width = 120, Watermark = "None" };
    private readonly SearchPicker _threshold = new() { Width = 120, TextOf = item => item.ToString() ?? "" };

    /// <summary>The thresholds offered: from the model's most likely answer to almost sure.</summary>
    private static readonly double[] Thresholds = { 0.5, 0.6, 0.7, 0.8, 0.9, 0.95 };
    private readonly TextBox _repairSeed = new() { Width = 120, Watermark = "None" };
    private readonly TextBlock _advancedHeader = new() { Text = "Advanced", FontSize = 12, Foreground = Palette.Of("TextSecondary") };

    /// <summary>
    /// « Advanced », folded: the warmth and seed of a line's first request and of its repairs, and how many requests a line may cost — the same for every action
    /// (user, 2026-11-24). Each list says which value is the measured one; « None » for a seed is no seed sent.
    /// </summary>
    private Control AdvancedRows()
    {
        FillNumbers(_temperature, AiTuningFields.Warmths.Select(w => (w, w)), SmartTuning.Defaults.Temperature, null);
        FillNumbers(_repairTemperature, AiTuningFields.Warmths.Select(w => (w, w)), SmartTuning.Defaults.RepairTemperature, null);
        FillNumbers(_attempts, Enumerable.Range(1, 10).Select(n => ((double)n, (double)n)), SmartTuning.Defaults.Attempts, null);
        FillNumbers(_threshold, Thresholds.Select(t => (t, t)), SmartTuning.Defaults.DecisionThreshold, null);
        _threshold.SelectionChanged += (_, _) => OnPicked();
        _temperature.SelectionChanged += (_, _) => OnPicked();
        _repairTemperature.SelectionChanged += (_, _) => OnPicked();
        _attempts.SelectionChanged += (_, _) => OnPicked();
        _seed.TextChanged += (_, _) => OnPicked();
        _repairSeed.TextChanged += (_, _) => OnPicked();

        var body = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                Row("First request", Labelled("Temperature", _temperature), Labelled("Seed", _seed)),
                Row("Repair", Labelled("Temperature", _repairTemperature), Labelled("Seed", _repairSeed)),
                Row("Requests per line", _attempts),
                Note("For the lines the model translates, in every action. A repair asks again a line whose answer was refused. Higher temperature gives more varied answers. The same seed gives the same answer again, on the servers that support it. The other questions are always asked at temperature 0.2, with no seed."),
                Row("Decision confidence", _threshold),
                Note("Language detection with a decision model: a place is set aside only when the model is at least this sure it holds no text in the game's language. Higher keeps more text, and more text to translate."),
            },
        };
        return new Expander { Header = _advancedHeader, Content = body, HorizontalAlignment = HorizontalAlignment.Stretch };
    }

    /// <summary>A list of numbers, the measured one said beside its value (« 0 (default) »), the given one selected.</summary>
    private static void FillNumbers(SearchPicker box, IEnumerable<(double Value, double Shown)> values, double measured, double? chosen)
    {
        box.Items.Clear();
        foreach (var (value, shown) in values)
            box.Items.Add(new Choice(value.ToString(System.Globalization.CultureInfo.InvariantCulture),
                shown.ToString(System.Globalization.CultureInfo.InvariantCulture) + (value == measured ? " (default)" : "")));
        ModSettingControls.Select(box, (chosen ?? measured).ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    private static int? SeedOf(TextBox box) => int.TryParse(box.Text?.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int n) ? n : null;

    private static double NumberOf(SearchPicker box, double measured) =>
        double.TryParse(Tag(box), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v) ? v : measured;

    /// <summary>The tuning on screen; null when it is the measured one (nothing of its own to keep).</summary>
    private SmartTuning? ReadTuning()
    {
        var d = SmartTuning.Defaults;
        var shown = new SmartTuning
        {
            Temperature = NumberOf(_temperature, d.Temperature), RepairTemperature = NumberOf(_repairTemperature, d.RepairTemperature),
            Seed = SeedOf(_seed), RepairSeed = SeedOf(_repairSeed), Attempts = (int)NumberOf(_attempts, d.Attempts),
            DecisionThreshold = NumberOf(_threshold, d.DecisionThreshold),
        };
        return SmartTuning.Same(shown, null) ? null : shown;
    }

    private void LoadTuning(SmartTuning? tuning)
    {
        var d = SmartTuning.Defaults;
        var t = tuning ?? d;
        ModSettingControls.Select(_temperature, t.Temperature.ToString(System.Globalization.CultureInfo.InvariantCulture));
        ModSettingControls.Select(_repairTemperature, t.RepairTemperature.ToString(System.Globalization.CultureInfo.InvariantCulture));
        ModSettingControls.Select(_attempts, ((double)t.Attempts).ToString(System.Globalization.CultureInfo.InvariantCulture));
        ModSettingControls.Select(_threshold, SmartTuning.ClampThreshold(t.DecisionThreshold).ToString(System.Globalization.CultureInfo.InvariantCulture));
        _seed.Text = t.Seed?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
        _repairSeed.Text = t.RepairSeed?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
        _advancedHeader.Text = SmartTuning.Same(tuning, null) ? "Advanced" : "Advanced (changed)";
    }

    /// <summary>
    /// The models the server holds, offered by every list. What is already chosen stays chosen even when the server no longer lists it. The decision models go to the lists of
    /// decision models only: they write no text, so a general list never offers one (<paramref name="decision"/>; null: not known yet).
    /// </summary>
    public void SetModels(IReadOnlyList<string> models, DecisionModels? decision = null)
    {
        _decisionModels = decision?.Models ?? Array.Empty<string>();
        _whyNoDecision = decision is null ? "Press Refresh to read the models of the server." : decision.WhyNone ?? "";
        _models = models.Where(m => !_decisionModels.Contains(m, StringComparer.Ordinal)).ToList();
        var current = Read();
        Load(current.All, id => current.Kinds.GetValueOrDefault(id), current.Tuning);
    }

    /// <summary>Puts a stored choice on screen. Nothing is raised: this is the screen being filled, not somebody choosing.</summary>
    public void Load(SmartKindChoice? all, Func<string, SmartKindChoice?> own, SmartTuning? tuning)
    {
        _filling = true;
        try
        {
            Fill(_allModel, NotSet, all is { IsSet: true } ? all.Model : null);
            FillLevels(_allEffort, null, all is { IsSet: true } ? all.Effort : null);
            string? allDecision = string.IsNullOrWhiteSpace(all?.Decision) ? null : all!.Decision;
            _useDecision.IsChecked = allDecision is not null;
            FillDecision(_allDecision, null, allDecision);
            _shownAllDecision = allDecision;

            foreach (var kind in SmartKinds.All)
            {
                var choice = own(kind.Id);
                var (model, effort) = _own[kind.Id];
                Fill(model, SameAsAll, choice is { IsSet: true } ? choice.Model : null);
                FillLevels(effort, kind.Id, choice?.Effort);
                if (_switch.TryGetValue(kind.Id, out var sw))
                {
                    // the switch shows what answers the closed questions: the kind's own, else what All actions says (a decision model ticked there turns every following row)
                    bool decides = SmartResolver.DecisionOf(kind.Id, choice, all) is not null;
                    sw.Decision.IsChecked = decides;
                    sw.General.IsChecked = !decides;
                    FillDecision(_ownDecision[kind.Id], allDecision is null ? null : SameAsAll,
                                 string.IsNullOrWhiteSpace(choice?.Decision) ? null : choice!.Decision);
                    ShowSwitch(kind.Id);
                }
            }
            LoadTuning(tuning);
        }
        finally
        {
            _filling = false;
        }

        ShowEnabled();
    }

    /// <summary>What an action is asked of as the block shows it now: its own choice, else All actions — what a test on its row uses (nothing applied).</summary>
    /// ⚠ Asked by a test from a worker thread (SmartActionRunner): it reads the choices alone, never the tuning's text boxes, which only the window's thread may read.
    public SmartChoice Resolve(string kind)
    {
        var shown = ReadChoices();
        return new SmartChoice(shown.ChoiceFor(kind), shown.Kinds.GetValueOrDefault(kind) is { IsSet: true } or { Effort: not null } ? SmartChoiceSource.SmartDefaults : SmartChoiceSource.AllActions, shown.DecisionFor(kind));
    }

    /// <summary>
    /// Puts each action's test on its row (user, 2026-11-23: each screen tests what it decides, where the model is chosen), and the warning about the cost of an
    /// online service above them. The tests are the screen's (<see cref="SmartActionTest.ForEachKind"/>): a view still held by an earlier drawing of the block
    /// is taken from it first, so a test that runs survives the block being drawn again.
    /// </summary>
    public void ShowTests(SmartActionTests tests)
    {
        _costWarning ??= Callout(UnityGameTranslator.Common.Endpoints.OnlineCost, Tone.Warning);
        if (!Children.Contains(_costWarning)) Children.Insert(0, _costWarning);
        if (_testLanguages is not null) Children.Remove(_testLanguages);
        _testLanguages = LanguagesRow(tests);
        Children.Insert(Children.IndexOf(_perAction), _testLanguages);
        foreach (var (kind, test) in tests.ByKind)
        {
            if (!_testSlots.TryGetValue(kind, out var slot)) continue;
            if (test.View.Parent is Panel held) held.Children.Remove(test.View);
            slot.Children.Clear();
            slot.Children.Add(test.View);
            test.Refresh();
        }
    }

    private Control? _testLanguages;

    /// <summary>
    /// The two languages the tests are asked in, held by the tests (they survive the block being drawn again): Into proposed from the language a translation is
    /// prepared in, From among the languages a game's texts are written for. Choosing them aims the tests; nothing is written.
    /// </summary>
    private static Control LanguagesRow(SmartActionTests tests)
    {
        var into = new SearchPicker { Width = 190 };
        var from = new SearchPicker { Width = 190 };
        var all = UnityGameTranslator.Common.Languages.All().ToList();
        LanguageMark.Fill(into, all);
        LanguageMark.Fill(from, SmartActionPhrases.Sources.Select(s => (s.Code, UnityGameTranslator.Common.Languages.NameOf(s.Code) ?? s.Language)));
        ModSettingControls.Select(into, all.FirstOrDefault(l => string.Equals(l.Name, tests.Target, StringComparison.OrdinalIgnoreCase)).Code);
        ModSettingControls.Select(from, SmartActionPhrases.SourceOf(tests.Source)?.Code);
        // a target nobody wrote the writing tests for is SAID, never skipped in silence: its actions that write the translation would show no test of the target at all
        var unwritten = Note("", Tone.Warning);
        void SayUnwritten()
        {
            unwritten.Text = SmartActionPhrases.TargetOf(tests.Target) is null
                ? $"No one wrote the expected words in {tests.Target}: terms and names are checked on their shape, with the model's self-assessment. Read the answers. Two words for one thing is tested in {SmartActionCases.LexiconStandIn.Language} instead. To check this answer, the right one must be known, and it is written only for some languages."
                : "";
            unwritten.IsVisible = unwritten.Text.Length > 0;
        }
        SayUnwritten();
        into.SelectionChanged += (_, _) => { if (Tag(into) is { } code) { tests.Target = UnityGameTranslator.Common.Languages.NameOf(code) ?? code; SayUnwritten(); tests.RefreshAll(); } };
        from.SelectionChanged += (_, _) => { if (Tag(from) is { } code && SmartActionPhrases.SourceOf(code) is { } source) { tests.Source = source.Language; tests.RefreshAll(); } };
        return new StackPanel
        {
            Spacing = 4,
            Children =
            {
                // from one language to the other, as every screen of the Manager reads them; « Test all » runs each action's test after the other (user, 2026-11-24)
                Row("Tests", Labelled("From", from), Labelled("Into", into), Labelled("Runs", RunsPicker(tests)), TestAllButton(tests)),
                Note("The tests of each action, under Per action, are asked in these languages. Actions that write the translation are asked from English, or from French into English."),
                unwritten,
                Held(tests.Summary),
            },
        };
    }

    /// <summary>
    /// « Test all »: every action's test, one after the other, each with its results on its own row; « Stop » while it runs, which stops the test in hand and every one after it.
    /// It follows the tests' state, so a block drawn again during a run shows « Stop ».
    /// </summary>
    /// <summary>
    /// How many times each test asks its questions: once by default; two or three tell a model right each time from one right by chance (the same case passed 3 of 8 times on one
    /// model, 2026-11-25). Held by the tests, never written.
    /// </summary>
    private static SearchPicker RunsPicker(SmartActionTests tests)
    {
        var picker = new SearchPicker { Width = 70, TextOf = item => item.ToString() ?? "" };
        foreach (int n in new[] { 1, 2, 3 }) picker.Items.Add(new Choice(n.ToString(System.Globalization.CultureInfo.InvariantCulture), n.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        ModSettingControls.Select(picker, tests.Runs.ToString(System.Globalization.CultureInfo.InvariantCulture));
        picker.SelectionChanged += (_, _) => { if (int.TryParse(ModSettingControls.Tag(picker), out int n)) { tests.Runs = n; tests.RefreshAll(); } };
        ToolTip.SetTip(picker, "How many times each test asks its questions. More runs show whether a model is right each time or only by chance.");
        return picker;
    }

    /// <summary>A view the tests hold across drawings of the block: taken from the drawing that held it before.</summary>
    private static Control Held(Control view)
    {
        if (view.Parent is Panel held) held.Children.Remove(view);
        return view;
    }

    private static Button TestAllButton(SmartActionTests tests)
    {
        var button = new Button { FontSize = 12, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Bottom };
        void Show()
        {
            button.Content = tests.RunningAll ? "Stop" : "Test all";
            // one test at a time: while an action's own test runs, « Test all » waits for it to end
            button.IsEnabled = tests.RunningAll || tests.Running is null;
            ToolTip.SetTip(button, tests.RunningAll ? "Stops the test in hand and the ones after it. Nothing is saved."
                : "Runs the test of each action under Per action, one after the other, with the model and level on its row. Nothing is saved.");
        }
        Show();
        void Changed() => Dispatcher.UIThread.Post(Show);
        tests.AllChanged += Changed;
        button.DetachedFromVisualTree += (_, _) => tests.AllChanged -= Changed;
        button.Click += async (_, _) =>
        {
            if (tests.RunningAll) { tests.StopRunningAll(); return; }
            await tests.RunAllAsync();
        };
        return button;
    }

    /// <summary>What is on screen, as the settings hold it.</summary>
    public SmartSettings Read()
    {
        var shown = ReadChoices();
        shown.Tuning = ReadTuning();
        return shown;
    }

    /// <summary>The models and levels on screen, without the tuning.</summary>
    private SmartSettings ReadChoices() => ReadChoices(ShownAllDecision());

    /// <summary>All actions's decision model as the screen shows it: the box ticked and a model chosen, else none.</summary>
    private string? ShownAllDecision() => _useDecision.IsChecked == true && Tag(_allDecision) is { Length: > 0 } d ? d : null;

    /// <summary>
    /// The models and levels on screen, each kind's switch read against <paramref name="allDecision"/>: a switch that says what All actions says follows it (nothing kept),
    /// one that says otherwise is kept — « General model » under a decision model of All actions as None, « Decision model » with no own model as All actions's.
    /// </summary>
    private SmartSettings ReadChoices(string? allDecision)
    {
        var shown = new SmartSettings();
        shown.All = ChoiceOf(_allModel, _allEffort);
        if (allDecision is not null) shown.All.Decision = allDecision;
        foreach (var kind in SmartKinds.All)
        {
            var choice = ChoiceOf(_own[kind.Id].Model, _own[kind.Id].Effort);
            if (_switch.TryGetValue(kind.Id, out var sw))
            {
                if (sw.Decision.IsChecked == true)
                {
                    string? own = Tag(_ownDecision[kind.Id]) is { Length: > 0 } t ? t : null;
                    // an action asked only with fixed answers: its general field is hidden, so nothing of it is kept; one that also writes keeps its general model
                    if (OnlyClosed(kind.Id)) choice = new SmartKindChoice();
                    choice.Decision = own is not null && own != allDecision ? own : null;
                    if (allDecision is null && own is null) choice.Decision = _decisionModels.FirstOrDefault();
                }
                else if (allDecision is not null) choice.Decision = SmartKindChoice.NoDecision;
            }
            if (choice.HoldsAnything) shown.Kinds[kind.Id] = choice;
        }
        return shown;
    }

    /// <summary>Puts what is on screen onto <paramref name="target"/>'s choices (never its server).</summary>
    public void WriteTo(SmartSettings target)
    {
        var shown = Read();
        target.All = shown.All is { HoldsAnything: true } ? shown.All : null;
        target.Kinds = shown.Kinds;
        target.Tuning = shown.Tuning;
    }

    private void OnPicked()
    {
        if (_filling) return;
        string? allDecision = ShownAllDecision();
        if (allDecision != _shownAllDecision)
        {
            // the kinds are read against what All actions said BEFORE: a row that followed it follows the new one (user, 2026-11-26: « on change … le default pour les lignes concernées »)
            var kept = ReadChoices(_shownAllDecision);
            kept.All!.Decision = allDecision;
            Load(kept.All, id => kept.Kinds.GetValueOrDefault(id), ReadTuning());
        }
        ShowEnabled();
        _advancedHeader.Text = ReadTuning() is null ? "Advanced" : "Advanced (changed)";
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>A level is offered only for a model that is chosen; the tooltip says what is missing.</summary>
    private void ShowEnabled()
    {
        SetLevel(_allEffort, _allModel, "Choose a model first.");

        // 🔴 a control that cannot act is greyed and says why, before the click (ux-rules.md): no decision model on this server, or the box not ticked
        bool deciders = _decisionModels.Count > 0;
        _useDecision.IsEnabled = deciders || _useDecision.IsChecked == true;
        ToolTip.SetTip(_useDecision, deciders ? "The questions with a fixed answer go to the Decision model. Its confidence decides Language detection (Advanced)." : _whyNoDecision);
        _allDecision.IsEnabled = _useDecision.IsChecked == true;
        ToolTip.SetTip(_allDecision, _useDecision.IsChecked == true ? null : deciders ? "Tick Use a decision model for closed questions first." : _whyNoDecision);

        // 🔴 a kind's level is always open (user, 2026-11-26): with All actions's model it is that model at this action's level
        var choices = ReadChoices();
        int differ = choices.Kinds.Count;
        foreach (var (id, (_, effort)) in _own) RelabelFirstLevel(effort, id, choices);
        foreach (var (id, sw) in _switch)
        {
            sw.Decision.IsEnabled = deciders || sw.Decision.IsChecked == true;
            ToolTip.SetTip(sw.Decision, deciders ? "A decision model answers the questions with a fixed answer of this action." : _whyNoDecision);
        }

        _perActionHeader.Text = differ == 0 ? "Per action" : $"Per action ({differ} differ)";
    }

    private static void SetLevel(SearchPicker level, SearchPicker model, string why)
    {
        var chosen = !string.IsNullOrEmpty(Tag(model));
        level.IsEnabled = chosen;
        ToolTip.SetTip(level, chosen ? null : why);
    }

    private static SmartKindChoice ChoiceOf(SearchPicker model, SearchPicker effort) =>
        new() { Model = Tag(model) ?? "", Effort = string.IsNullOrEmpty(Tag(effort)) ? null : Tag(effort) };

    private static string? Tag(SearchPicker box) => ModSettingControls.Tag(box);

    private static SearchPicker Picker(double width = 260) => new() { Width = width, TextOf = item => item.ToString() ?? "" };

    /// <summary>The width of a list inside an action's card.</summary>
    private const double CardPicker = 225;

    /// <summary>The list of a model: its first row says what « nothing » means there, then the models; a chosen model the server does not list stays.</summary>
    /// <summary>What the question asks of the model, and the one to three words that take: where the model is chosen (its test follows, <see cref="ShowTests"/>).</summary>
    private static Control NeedsLine(SmartKind kind)
    {
        var line = new StackPanel { Spacing = 1 };
        if (kind.Asks.Length > 0) line.Children.Add(Note(kind.Asks));
        if (kind.Needs.Count > 0)
            line.Children.Add(new TextBlock { Text = "Needs: " + string.Join(" · ", kind.Needs), FontSize = 11, Foreground = Palette.Of("TextSecondary") });
        return line;
    }

    private void Fill(SearchPicker box, string firstLabel, string? chosen)
    {
        box.Items.Clear();
        box.Items.Add(new Choice("", firstLabel));
        foreach (var model in _models) box.Items.Add(new Choice(model, model));
        if (!string.IsNullOrEmpty(chosen) && !_models.Contains(chosen, StringComparer.Ordinal)) box.Items.Add(new Choice(chosen, chosen));
        ModSettingControls.Select(box, chosen ?? "");
    }

    /// <summary>
    /// A list of decision models: « Same as All actions » first when <paramref name="firstLabel"/> is given (a kind, while All actions has one), then the models. A chosen model the
    /// server does not list stays. « None » is never a line: the switch of the kind says it.
    /// </summary>
    private void FillDecision(SearchPicker box, string? firstLabel, string? chosen)
    {
        box.Items.Clear();
        if (firstLabel is not null) box.Items.Add(new Choice("", firstLabel));
        foreach (var model in _decisionModels) box.Items.Add(new Choice(model, model));
        if (!string.IsNullOrEmpty(chosen) && !_decisionModels.Contains(chosen, StringComparer.Ordinal)) box.Items.Add(new Choice(chosen, chosen));
        ModSettingControls.Select(box, chosen ?? (firstLabel is null ? _decisionModels.FirstOrDefault() ?? "" : ""));
    }

    /// <summary>
    /// The first level of a kind says what « nothing of its own » is NOW: Recommended for this action, or All actions's level when the kind takes All actions's model and
    /// All actions set one. Said again when All actions changes; the selection does not move.
    /// </summary>
    private void RelabelFirstLevel(SearchPicker box, string kind, SmartSettings shown)
    {
        string recommended = LevelsFor(kind)[0].Label;
        bool followsModel = shown.Kinds.GetValueOrDefault(kind) is not { IsSet: true };
        string label = followsModel && shown.All is { IsSet: true, Effort: { } level } ? $"{SmartEfforts.Label(level)} (All actions)" : recommended;
        if (box.Items.Count == 0 || box.Items[0] is not Choice first || first.Label == label) return;
        string? tag = Tag(box);
        _filling = true;
        try
        {
            box.Items[0] = new Choice("", label);
            ModSettingControls.Select(box, tag ?? "");
        }
        finally { _filling = false; }
    }

    private static void FillLevels(SearchPicker box, string? kind, string? chosen)
    {
        box.Items.Clear();
        foreach (var level in LevelsFor(kind)) box.Items.Add(level);
        ModSettingControls.Select(box, chosen ?? "");
    }

    private static Control Labelled(string label, Control control) => new StackPanel
    {
        Spacing = 2,
        Children =
        {
            new TextBlock { Text = label, FontSize = 10, FontWeight = FontWeight.SemiBold, Foreground = Brush("TextMuted") },
            control,
        },
    };
}
