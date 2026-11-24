using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using UnityGameTranslator.Manager.Core.Ai;
using UnityGameTranslator.Manager.Core.Api;
using UnityGameTranslator.Manager.Core.Install;
using UnityGameTranslator.Manager.Core.Model;
using UnityGameTranslator.Manager.Core.Platform;
using UnityGameTranslator.Manager.Core.Settings;
using UnityGameTranslator.Common;
using static UnityGameTranslator.Manager.Gui.Ui;

namespace UnityGameTranslator.Manager.Gui;

/// <summary>
/// The mod settings of ONE game: the same questions the defaults screen asks, answered for this
/// game alone.
///
/// 🔴 **Three sources, and the reader must be able to tell them apart at a glance.** Every field
/// shows one value and NAMES where it came from — set for this game, read from this game, or from
/// Mod defaults. Without that mark the form is a lie by omission: "Japanese" would mean three
/// different things and there would be no way to know which.
///
/// 🔴 **Filling a field from the game does NOT decide anything.** A value merely displayed is not
/// an override; only an edit becomes one, and an edit that lands back on what the game already
/// holds clears it again. Freezing what was shown would turn opening a card into twenty-five
/// decisions nobody took — and every one of them would stop following the defaults for good.
///
/// ⚠ **Apply writes into the game, and the game keeps them.** This is a brick like the loader
/// and the mod: its verb acts. Storing alone was the hole — answers left in a preference file
/// would never have arrived anywhere.
///
/// 🔴 **And they are not kept a second time.** The config.json IS the storage; a copy beside it
/// goes stale, and the resolver reads that copy FIRST. Change the language inside the mod and the
/// card went on showing the one the Manager remembered, with Apply lit and offering to write it
/// back over the player's choice. What the Manager remembers is only what has nowhere else to
/// live — answers given before there is a file — and it forgets them the moment they land in one.
///
/// ⚠ **No server sweep and no test bench.** Those set a translator up, once, for this machine;
/// they live in the defaults window and this form links to it. What it does offer is a Refresh on
/// the model list — one request to an address somebody typed, on their click, which is the only
/// thing that makes the model field usable at all.
/// </summary>
public sealed class GameModSettingsForm
{
    private readonly InstallerSettings _defaults;
    private readonly GameModOverrides _inGame;

    /// <summary>
    /// The key this game already carries, shown and never edited — see the note in the "in the
    /// game" block, and GameConfigSnapshot.InGameHotkey for why it is not a setting.
    /// </summary>
    private readonly string? _inGameHotkey;

    private readonly IPlatform _platform;

    /// <summary>
    /// The answers being edited: a COPY, so leaving the card without applying changes nothing.
    ///
    /// ⚠ GamePreferences.Read hands back the stored object itself, not a copy — every other screen
    /// changes one field and saves it in the same breath, which is what makes that safe. This one
    /// cannot: it edits twenty-five fields and offers a button. Copying is that button's condition.
    /// </summary>
    private readonly GameModOverrides _draft;

    private readonly AiServerProbe _probe = new();

    private SearchPicker _backend = null!;
    private TextBox _aiUrl = null!;
    private TextBox _aiKey = null!;
    private SearchPicker _aiModel = null!;
    /// <summary>The tuning fields of the AI block, made anew each time the block is (a control has one parent).</summary>
    private AiTuningFields _tuning = new();
    private SearchPicker _provider = null!;
    private TextBox _providerKey = null!;
    private CheckBox _deeplFree = null!;
    private SearchPicker _channel = null!;
    private CheckBox _modOnline = null!;
    private CheckBox _checkModUpdates = null!;
    private CheckBox _notifyUpdates = null!;
    private CheckBox _autoDownload = null!;
    private SearchPicker _mergeStrategy = null!;
    private CheckBox _notificationsEnabled = null!;
    private SearchPicker _noticePosition = null!;

    private Control _aiCard = null!;
    private Control _apiCard = null!;
    private Button _apply = null!;
    private TextBlock _modelStatus = null!;

    /// <summary>
    /// Turning while the server in the field is being asked what it holds.
    ///
    /// 🔴 **A sentence is not an indicator.** "Asking http://localhost:11434..." sits in the same
    /// grey, in the same place, as everything else this line says — so a screen waiting on a server
    /// is indistinguishable from one that has answered. Same gear as the game scan, not a second
    /// kind of waiting mark.
    /// </summary>
    private SpinningGear _modelGear = null!;

    /// <summary>
    /// True while the form fills itself in, so what it does to itself is not counted as an edit.
    ///
    /// Selecting the saved value in a freshly built list raises the same event a person clicking it
    /// does; counting those would greet everybody with "Apply (17)" on a form nobody had touched.
    /// The defaults window guards its own counter the same way, for the same reason.
    /// </summary>
    private bool _populating = true;

    /// <summary>Raised once the answers have been stored, so the card can redraw what depends on them.</summary>
    public event Action? Applied;

    /// <summary>
    /// Raised when an answer changes on a game with nothing installed: store it, do not redraw.
    ///
    /// ⚠ Storing only, and that distinction is the whole design. <see cref="Applied"/> means "write
    /// it into the game and rebuild me from what is now on disk"; this one means "remember it", and
    /// rebuilding on it would destroy the control the person is still typing in.
    ///
    /// ⚠ Not raised per keystroke: a text field answers when focus leaves it, a list or a tick when
    /// it changes. The store writes its file on every call, and one write per character typed into
    /// a game description is not a thing to do to somebody's disk.
    /// </summary>
    public event Action? Recorded;

    /// <summary>Asked to open the defaults window — the place a translator is actually set up.</summary>
    public event Action? OpenDefaults;

    /// <summary>
    /// Whether this game has a configuration to write into.
    ///
    /// 🔴 **It decides whether there is an Apply at all**, and there is no third option. Apply means
    /// "write this into the game"; before the mod is installed there is no file, the verb has no
    /// object, and pressing it did nothing visible while quietly being the ONLY thing that recorded
    /// the answers. Somebody who set a language here and pressed the one-click instead lost both:
    /// the answers were never stored, and the install wrote nothing.
    ///
    /// So the block changes nature rather than greying a button. With no file it is a form of
    /// INTENTIONS — answered as they are typed, exactly like the box beside the one-click and the
    /// translation choice, which the one-click already reads. With a file it is a form of settings,
    /// and settings are written by Apply. That is the rule this project holds; what it never meant
    /// was an Apply pointing at nothing.
    /// </summary>
    private readonly bool _installed;

    /// <summary>
    /// Why this form may not write, when it may not — and null in the ordinary case.
    ///
    /// 🔴 **A game's configuration is one file for the whole computer**, while each Windows account
    /// keeps its own Manager answers in its own folder. So a game set up under another account is
    /// read here and not written, exactly as its translation is. The form still shows everything:
    /// seeing how somebody else's game is configured costs nothing and answers the question people
    /// actually come here with.
    ///
    /// ⚠ Carried in rather than worked out here. This component knows about forms and files; who
    /// somebody is signed in as is the window's business, and it is already answered there once.
    /// </summary>
    private readonly string? _refusal;

    /// <summary>
    /// ⚠ **No language pin any more** (2026-09-04): the language left this form for a brick of its
    /// own on the card, and the two facts that governed it — what settles the language and how to
    /// say so — travelled with the control. A form that still took them would be asking for
    /// something it has nothing to do with.
    /// </summary>
    public GameModSettingsForm(IPlatform platform, InstallerSettings defaults,
                               GameConfigSnapshot snapshot, GameModOverrides? stored,
                               bool installed = true,
                               string? refusal = null,
                               ModUiView? modUi = null)
    {
        _platform = platform;
        _defaults = defaults;
        _inGame = snapshot.Values;
        _inGameHotkey = snapshot.InGameHotkey;
        _draft = stored?.Copy() ?? new GameModOverrides();
        _installed = installed;
        _refusal = refusal;
        _modUi = modUi;
    }

    /// <summary>
    /// The UGT Mod interface file in this game and in Mod defaults, or null when the game has no
    /// data folder to read it from yet.
    /// </summary>
    private readonly ModUiView? _modUi;

    /// <summary>The line saying whether Apply places the interface file — null where it cannot.</summary>
    private TextBlock? _modUiPlacement;

    /// <summary>
    /// Asked to replace this game's own interface file with the one kept in Mod defaults — an act on
    /// a file, confirmed and done at once by the window, like Import in Mod defaults.
    /// </summary>
    public event Action? ReplaceModUi;

    /// <summary>What the person has answered for this game, ready to be stored.</summary>
    public GameModOverrides Draft => _draft;

    // ---------------------------------------------------------------- the three sources

    private string? EffectiveText(Func<GameModOverrides, string?> pick, string? fallback) =>
        pick(_draft) ?? pick(_inGame) ?? fallback;

    private bool EffectiveFlag(Func<GameModOverrides, bool?> pick, bool fallback) =>
        pick(_draft) ?? pick(_inGame) ?? fallback;

    /// <summary>
    /// The mark beside a field: where its value came from, and the way back when it is ours.
    ///
    /// ⚠ The way back is offered ONLY where there is something to go back to — an override. A reset
    /// beside a value that is merely being displayed would suggest a decision had been taken.
    /// </summary>
    private Control Origin(object? own, object? inGame, Action clear)
    {
        var origin = ModSettingsResolver.OriginOf(own, inGame);

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
        };

        row.Children.Add(new TextBlock
        {
            Text = ModSettingsResolver.Describe(origin),
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,

            // Ours is the only one worth catching the eye: the other two say "nobody decided this
            // here", which is the quiet, ordinary state of most fields on most games.
            Foreground = Palette.Of(origin == ModValueOrigin.ThisGame ? "StatusInfo" : "TextMuted"),
        });

        if (origin == ModValueOrigin.ThisGame)
        {
            // ⚠ Named by where it lands, not by "reset". Falling back to what the game holds and
            // falling back to the defaults are two different outcomes, and somebody clicking has
            // the right to know which one they are about to get.
            var back = new Button
            {
                Content = inGame is not null
                    ? "back to this game's value"
                    : "back to Mod defaults",
                FontSize = 10,
                Padding = new Avalonia.Thickness(6, 1),
                VerticalAlignment = VerticalAlignment.Center,
            };

            // ⚠ Posted, never called straight. Rebuilding empties the panel this button lives in,
            // so calling it from inside its own Click destroys the control while its event is
            // still running — and takes the keyboard focus with it. The card above learned this
            // the same way; see MainWindow.ModSettings.
            back.Click += (_, _) =>
            {
                clear();
                Dispatcher.UIThread.Post(Rebuild);
            };
            row.Children.Add(back);
        }

        return row;
    }

    /// <summary>
    /// Stores a text answer, and clears it when it lands back on what would be there anyway.
    ///
    /// ⚠ That second half is what keeps the form honest. Typing a value, thinking better of it and
    /// typing the original back would otherwise leave an override behind — one that looks identical
    /// today and silently stops following the defaults for ever after.
    /// </summary>
    /// <param name="record">
    /// False on a field wired to every keystroke — the three text boxes. They record when focus
    /// leaves them instead, which is both what forms have always done and what keeps this from
    /// writing a file per character.
    /// </param>
    private void Answer(Action<string?> set, string? value, string? wouldBeAnyway,
                        bool record = true)
    {
        if (_populating) return;

        set(string.Equals(value, wouldBeAnyway, StringComparison.Ordinal) ? null : value);
        RefreshApply();

        if (record) Record();
    }

    /// <summary>The tuning on screen, kept as this game's answers: each value that is not what the game would have anyway (its file's, else Mod defaults's) — as <see cref="Answer(Action{string?}, string?, string?, bool)"/> does for one field.</summary>
    private void AnswerTuning()
    {
        if (_populating) return;
        var anyway = ModSettingsResolver.TuningOf(_defaults.AiTuning, null, _inGame);
        foreach (var (key, _, written) in _tuning.Written())
            SetTuningAnswer(key, written == AiTuningFields.WrittenOf(anyway, key) ? null : written);
        RefreshApply();
        Record();
    }

    private static string? TuningAnswer(GameModOverrides o, string key) => key switch
    {
        ModAiTuning.TemperatureKey => o.AiTemperature,
        ModAiTuning.RepairTemperatureKey => o.AiTemperatureRepair,
        ModAiTuning.RetranslateTemperatureKey => o.AiTemperatureRetranslate,
        ModAiTuning.SeedKey => o.AiSeed,
        ModAiTuning.RepairSeedKey => o.AiSeedRepair,
        ModAiTuning.RetranslateSeedKey => o.AiSeedRetranslate,
        _ => o.AiMaxAttempts,
    };

    private void SetTuningAnswer(string key, string? value)
    {
        switch (key)
        {
            case ModAiTuning.TemperatureKey: _draft.AiTemperature = value; break;
            case ModAiTuning.RepairTemperatureKey: _draft.AiTemperatureRepair = value; break;
            case ModAiTuning.RetranslateTemperatureKey: _draft.AiTemperatureRetranslate = value; break;
            case ModAiTuning.SeedKey: _draft.AiSeed = value; break;
            case ModAiTuning.RepairSeedKey: _draft.AiSeedRepair = value; break;
            case ModAiTuning.RetranslateSeedKey: _draft.AiSeedRetranslate = value; break;
            default: _draft.AiMaxAttempts = value; break;
        }
    }

    private void Answer(Action<bool?> set, bool value, bool wouldBeAnyway)
    {
        if (_populating) return;

        set(value == wouldBeAnyway ? null : value);
        RefreshApply();
        Record();
    }

    /// <summary>
    /// Hands the answers up to be HELD, so the rest of the card can see them.
    ///
    /// 🔴 **It used to stay silent on an installed game, and that is what left the one-click
    /// blind.** The reasoning was that Apply stores the answers there, together with the write, as
    /// one decision at one moment — true of STORING, and the event does not store: the window keeps
    /// what it hears in memory (`_pendingMod`) and writes nothing to disk. So the only thing the
    /// silence achieved was that nothing outside this form could know an answer was waiting. The
    /// block's own Apply lit up, the one-click a screen below said the game was fully set up, and
    /// the person had to scroll to find the one control that had noticed.
    ///
    /// ⚠ Still nothing is applied by this: half a form answered is half a form answered, and it
    /// reaches a game only through Apply or through the one-click, both of which ask first.
    ///
    /// ⚠ Not raised per keystroke: a text field answers when focus leaves it, a list or a tick when
    /// it changes.
    /// </summary>
    private void Record()
    {
        if (_populating) return;

        Recorded?.Invoke();
    }

    // ---------------------------------------------------------------- building

    private StackPanel _host = null!;

    /// <summary>The whole form, ready to be dropped into a card.</summary>
    public Control Build()
    {
        _host = new StackPanel { Spacing = 10 };
        Rebuild();
        return _host;
    }

    /// <summary>
    /// Redrawn whole when an origin changes, because the marks beside every field are what that
    /// change is about.
    ///
    /// 🔴 **Never call this from inside one of its own controls' events.** It empties the panel
    /// those controls live in, so the one raising the event is destroyed mid-handler and the
    /// keyboard focus goes with it — the control is left looking pressed and the next keystroke
    /// goes nowhere. Every caller posts it.
    /// </summary>
    private void Rebuild()
    {
        _populating = true;
        _host.Children.Clear();

        _host.Children.Add(Intro(
            "Settings for this game only. Each shows what the game uses, or Mod defaults when the "
            + "game has nothing set."));

        // 🔴 **The whole form is read-only on somebody else's game, and it SAYS so.** Greying the
        // Apply alone would let somebody pick a language, type a key and a model, and only then
        // meet a refusal — the dead end this program refuses everywhere. Said here rather than only
        // in the button's tooltip: this is a different card from the one that carries the account
        // message, and each card answers for what it offers.
        //
        // ⚠ A callout, not a line: it governs every field below, and it is read before them.
        if (_refusal is { } refusal) _host.Children.Add(Callout(refusal, Tone.Warning));

        // Everything below shows what the game holds and, where it may not be changed, shows it
        // greyed. Reading somebody else's setup costs nothing; writing it is what is refused.
        void AddField(Control control)
        {
            if (_refusal is not null) control.IsEnabled = false;
            _host.Children.Add(control);
        }

        // 🔴 **The language is NOT here, and its absence is the point** (2026-09-04). It has a brick
        // of its own on the card, immediately above the hotkey's — see MainWindow.LanguageDecision.
        // Kept in both places, the two pickers would have been live at once on a game with no
        // translation yet: two doors onto one act, three inches apart, which is the shape
        // .claude/rules/implement-with-existing.md exists to refuse. The sentence explaining a
        // settled language travelled with the control rather than staying behind without it.

        AddField(BackendRow());

        _aiCard = AiBlock();
        _apiCard = ApiBlock();
        AddField(_aiCard);
        AddField(_apiCard);

        _host.Children.Add(Separator());
        foreach (var control in InGameBlock()) AddField(control);

        _host.Children.Add(Separator());
        foreach (var control in ModUiBlock()) AddField(control);

        _host.Children.Add(Separator());
        foreach (var control in UpdatesBlock()) AddField(control);

        _host.Children.Add(ApplyBar());

        // ⚠ Nothing at all, rather than a greyed Apply — the one place this program departs from
        // "no greyed control without words", and only because the control would be pointing at a
        // file that does not exist. What replaces it is the line above, which says where these
        // answers go instead.
        if (!_installed)
        {
            var later = Note("Written into the game when UGT Mod is installed.");
            later.Margin = new Avalonia.Thickness(0, 6, 0, 0);
            later.HorizontalAlignment = HorizontalAlignment.Right;
            _host.Children.Add(later);
        }

        ShowBackendBlocks();

        _populating = false;
        RefreshApply();
    }

    private Control Separator() => new Border
    {
        Height = 1,
        Background = Palette.Of("BorderSubtle"),
        Margin = new Avalonia.Thickness(0, 4),
    };

    private Control BackendRow()
    {
        _backend = ModSettingControls.BackendPicker(220);

        var effective = EffectiveText(o => o.TranslationBackend, _defaults.TranslationBackend);
        ModSettingControls.Select(_backend, effective == "deepl" ? "google" : effective);

        _backend.SelectionChanged += (_, _) =>
        {
            ShowBackendBlocks();
            StoreBackend();
        };

        return Row("Translate with", _backend,
                   Origin(_draft.TranslationBackend, _inGame.TranslationBackend,
                          () => _draft.TranslationBackend = null));
    }

    /// <summary>
    /// "Google / DeepL" is one row on screen and two values in the file, exactly as the mod stores
    /// it — so the backend cannot be settled without looking at the provider beside it.
    /// </summary>
    private void StoreBackend()
    {
        var chosen = ModSettingControls.Tag(_backend);

        if (chosen == "google") chosen = ModSettingControls.Tag(_provider) ?? "google";

        Answer(v => _draft.TranslationBackend = v, chosen,
               _inGame.TranslationBackend ?? _defaults.TranslationBackend);
    }

    private void ShowBackendBlocks()
    {
        var backend = ModSettingControls.Tag(_backend);
        _aiCard.IsVisible = backend == "llm";
        _apiCard.IsVisible = backend == "google";
    }

    private Control AiBlock()
    {
        var panel = new StackPanel { Spacing = 8, Margin = new Avalonia.Thickness(0, 4, 0, 0) };

        _aiUrl = new TextBox
        {
            Width = 220,
            Text = EffectiveText(o => o.AiUrl, _defaults.AiUrl) ?? "",
            Watermark = Endpoints.OllamaDefault,
            FontSize = 12,
        };

        _aiUrl.TextChanged += (_, _) => Answer(
            v => _draft.AiUrl = string.IsNullOrWhiteSpace(v) ? null : v,
            _aiUrl.Text?.Trim(), _inGame.AiUrl ?? _defaults.AiUrl, record: false);

        // ⚠ The counter follows every keystroke; the store follows the focus. Pressing any
        // button - the one-click included - takes focus away from here first, so what was typed is
        // recorded before the act that reads it runs.
        _aiUrl.LostFocus += (_, _) => Record();

        panel.Children.Add(Row("AI server", _aiUrl,
                               Origin(_draft.AiUrl, _inGame.AiUrl, () => _draft.AiUrl = null)));

        // ⚠ What is said depends on WHERE the address points, and it is settled in the shared
        // library because it is a statement about somebody's money and somebody's data — the mod
        // and the defaults screen have to make it identically.
        //
        // ⚠ An empty field says nothing either: somebody who has not typed an address has not made
        // a decision to be cautioned about, and a bill notice would answer a question nobody asked.
        var typed = _aiUrl.Text?.Trim();

        if (!string.IsNullOrWhiteSpace(typed) && Endpoints.CautionFor(typed) is { } caution)
            panel.Children.Add(Note(caution, Tone.Warning));

        _aiKey = new TextBox
        {
            Width = 220,
            PasswordChar = '*',
            Text = EffectiveText(o => o.AiApiKey, _defaults.AiApiKey) ?? "",
            Watermark = "Not needed for a local server",
            FontSize = 12,
        };

        _aiKey.TextChanged += (_, _) => Answer(
            v => _draft.AiApiKey = string.IsNullOrWhiteSpace(v) ? null : v,
            _aiKey.Text?.Trim(), _inGame.AiApiKey ?? _defaults.AiApiKey, record: false);

        _aiKey.LostFocus += (_, _) => Record();

        panel.Children.Add(Row("API key", _aiKey,
                               Origin(_draft.AiApiKey, _inGame.AiApiKey, () => _draft.AiApiKey = null)));

        // ⚠ Never empty. The list is filled with whatever this game is set to before anything is
        // fetched, so the field says what it is rather than nothing while a request is in flight —
        // or for ever, on a machine that is offline.
        // ⚠ The same control and the same shape as the model list in Mod defaults. It was a plain
        // ComboBox here and a SearchPicker there — the same question asked twice, answered by two
        // different controls, one of which did not respond to the wheel.
        _aiModel = new SearchPicker { Width = 220, FontSize = 12, TextOf = name => name as string ?? "" };

        var model = EffectiveText(o => o.AiModel, _defaults.AiModel);
        if (!string.IsNullOrWhiteSpace(model))
        {
            _aiModel.Items.Add(model);
            _aiModel.Reselect(model);
        }

        _aiModel.SelectionChanged += (_, _) => Answer(
            v => _draft.AiModel = v, ModSettingControls.Tag(_aiModel),
            _inGame.AiModel ?? _defaults.AiModel);

        // ⚠ Held busy for the length of the request. There was already a gear beside the field and
        // a line saying "Asking …", and it was still pressed four times in a row: sixteen pixels
        // away from where the eye is at the moment of pressing is away. The button that was pressed
        // is the thing that has to answer.
        var refresh = new Button { Content = "Refresh", FontSize = 11 };
        Busy.OnClick(refresh, ListModelsAsync);

        panel.Children.Add(Row("Model", _aiModel, refresh,
                               Origin(_draft.AiModel, _inGame.AiModel, () => _draft.AiModel = null)));

        // how the mod asks its server for a line: the fields of Mod defaults (AiTuningFields), each with where its value comes from
        _tuning = new AiTuningFields();
        _populating = true;
        _tuning.Load(ModSettingsResolver.TuningOf(_defaults.AiTuning, _draft, _inGame));
        _populating = false;
        _tuning.Changed += AnswerTuning;
        panel.Children.Add(_tuning.Rows(key => Origin(TuningAnswer(_draft, key), TuningAnswer(_inGame, key), () => SetTuningAnswer(key, null))));

        _modelStatus = Note("");
        _modelStatus.IsVisible = false;
        _modelStatus.VerticalAlignment = VerticalAlignment.Center;

        // ⚠ Left and tight against the line it belongs to. The gear centres itself and keeps its
        // own air, which is right in an empty panel and wrong beside a sentence.
        _modelGear = new SpinningGear(string.Empty, size: 16)
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Avalonia.Thickness(0),
            IsVisible = false,
        };

        panel.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { _modelGear, _modelStatus },
        });
        panel.Children.Add(DefaultsLink("To find a local server or test a model, use Mod defaults."));

        return panel;
    }

    /// <summary>
    /// Asks the address in the field what it holds. One request, on a click, to a server somebody
    /// named — not the six-port sweep, which belongs to the screen where a machine gets set up.
    /// </summary>
    private async Task ListModelsAsync()
    {
        var url = _aiUrl.Text?.Trim();

        if (string.IsNullOrWhiteSpace(url))
        {
            Say("Enter a server address first.", Tone.Warning);
            return;
        }

        Say($"Connecting to {url}...", Tone.Neutral);

        // ⚠ Stopped in a finally: an indicator left spinning after a failure says the program is
        // still working when it has given up, which is worse than never having shown one.
        _modelGear.IsVisible = true;

        IReadOnlyList<string>? models;
        try
        {
            models = await _probe.ListModelsAsync(url, _aiKey.Text?.Trim());
        }
        finally
        {
            _modelGear.IsVisible = false;
        }

        if (models is null)
        {
            // Not dressed up as a failure: a laptop away from its server, or a server not started
            // yet, is an ordinary situation and nothing here is broken.
            Say($"{url} did not answer. It may not be running. Nothing was changed.", Tone.Warning);
            return;
        }

        var chosen = ModSettingControls.Tag(_aiModel);

        _populating = true;
        _aiModel.Items.Clear();
        foreach (var name in models) _aiModel.Items.Add(name);

        // ⚠ The saved value is never quietly replaced by another model. Left unselected, the choice
        // is visibly theirs to make — swapping one in would leave somebody believing they are
        // running the model they picked.
        ModSettingControls.Select(_aiModel, chosen);
        _populating = false;

        Say($"Connected to {url}: {Composition.Amount(models.Count, "model", "models")}.", Tone.Success);
    }

    private void Say(string text, Tone tone) => Ui.Say(_modelStatus, text, tone);

    private Control ApiBlock()
    {
        var panel = new StackPanel { Spacing = 8, Margin = new Avalonia.Thickness(0, 4, 0, 0) };

        _provider = ModSettingControls.ProviderPicker(220);

        var backend = EffectiveText(o => o.TranslationBackend, _defaults.TranslationBackend);
        ModSettingControls.Select(_provider, backend == "deepl" ? "deepl" : "google");

        _providerKey = new TextBox { Width = 220, PasswordChar = '*', FontSize = 12 };
        _deeplFree = new CheckBox { Content = "Free tier (api-free.deepl.com)", FontSize = 12 };

        void ShowProvider()
        {
            var isDeepl = ModSettingControls.Tag(_provider) == "deepl";

            // Each provider keeps its own key. Sharing one field would overwrite the key you were
            // using the moment you looked at the other one.
            _providerKey.Text = (isDeepl
                ? EffectiveText(o => o.DeeplApiKey, _defaults.DeeplApiKey)
                : EffectiveText(o => o.GoogleApiKey, _defaults.GoogleApiKey)) ?? "";

            _deeplFree.IsVisible = isDeepl;
            _deeplFree.IsChecked = EffectiveFlag(o => o.DeeplUseFree, _defaults.DeeplUseFree);
        }

        _provider.SelectionChanged += (_, _) => { ShowProvider(); StoreBackend(); };

        _providerKey.TextChanged += (_, _) =>
        {
            var typed = string.IsNullOrWhiteSpace(_providerKey.Text) ? null : _providerKey.Text.Trim();

            if (ModSettingControls.Tag(_provider) == "deepl")
                Answer(v => _draft.DeeplApiKey = v, typed,
                       _inGame.DeeplApiKey ?? _defaults.DeeplApiKey, record: false);
            else
                Answer(v => _draft.GoogleApiKey = v, typed,
                       _inGame.GoogleApiKey ?? _defaults.GoogleApiKey, record: false);
        };

        _providerKey.LostFocus += (_, _) => Record();

        _deeplFree.IsCheckedChanged += (_, _) => Answer(
            v => _draft.DeeplUseFree = v, _deeplFree.IsChecked == true,
            _inGame.DeeplUseFree ?? _defaults.DeeplUseFree);

        ShowProvider();

        // 🔴 **A way to find out, here too.** A key was typed, encrypted, written into the game, and
        // the first thing that ever tested it was the mod failing to translate mid-game with no
        // screen saying why. The same probe as Mod defaults, so both screens answer alike.
        var test = new Button { Content = "Test key", FontSize = 11 };

        var keyStatus = Note("");
        keyStatus.IsVisible = false;

        var keyGear = new SpinningGear(string.Empty, size: 16)
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Avalonia.Thickness(0),
            IsVisible = false,
        };

        test.Click += async (_, _) =>
        {
            var deepl = ModSettingControls.Tag(_provider) == "deepl";
            var key = _providerKey.Text?.Trim();

            test.IsEnabled = false;
            keyGear.IsVisible = true;
            Ui.Say(keyStatus, "Testing with " + (deepl ? "DeepL" : "Google") + "...");

            try
            {
                var probe = new TranslatorKeyProbe();
                var result = deepl
                    ? await probe.CheckDeeplAsync(key, _deeplFree.IsChecked == true)
                    : await probe.CheckGoogleAsync(key);

                // Same colours as Mod defaults: a key that does not work translates nothing.
                Ui.Say(keyStatus, result.Message, result.Works ? Tone.Success : Tone.Error);
            }
            finally
            {
                keyGear.IsVisible = false;
                test.IsEnabled = true;
            }
        };

        // ⚠ On the row, beside the field it acts on — the shape the Model row above uses for its
        // own Refresh. A button on a line of its own underneath is a second grammar on one screen,
        // and both cards are on that one screen.
        panel.Children.Add(Row("Provider", _provider));
        panel.Children.Add(Row("API key", _providerKey, test));
        panel.Children.Add(_deeplFree);

        panel.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { keyGear, keyStatus },
        });

        // 🔴 A key of your own comes first, and the allowance second. "Both bill you on your own
        // account" said the bill and not the requirement — and beside a tickbox reading "Free
        // tier", it left the impression that anybody could use these without a key. Nobody can.
        //
        // ⚠ The same two lines as Mod defaults, word for word: one fact, one wording.
        panel.Children.Add(Note("Needs your own account and API key. Free up to a monthly limit.", Tone.Warning));
        panel.Children.Add(Callout(UnityGameTranslator.Common.Endpoints.OnlineCost, Tone.Warning));
        panel.Children.Add(Note("The key is stored encrypted on this machine."));

        return panel;
    }

    private IEnumerable<Control> InGameBlock()
    {
        // 🔴 **No hotkey field here, and this gap is the design.** Every other row on this form is a
        // value this tool may write; the hotkey is not. The key a game carries was captured INSIDE
        // it, against the real keyboard — the only measurement of it that exists — so the question
        // is never "what key does this game use" but "do I replace the one it measured", and it can
        // only be answered with both keys in front of you. That is the line in the differences
        // block just above, with its own box. See analyse/hotkey-keycode-divergence.md.
        //
        // ⚠ Said rather than simply left out. A form that mirrors the defaults screen and silently
        // drops one of its rows reads as an oversight, and somebody would put it back.
        // The block is named by its own label ("Key for this game", MainWindow.HotkeyDecision),
        // never by a position that moves with the layout.
        yield return Note("The in-game hotkey has its own setting: \"Key for this game\".");

        yield return AdditionalHotkeys();
    }

    /// <summary>
    /// The mod's optional shortcuts for THIS game — the block Mod defaults carries, in the same words
    /// (user's decision, 2026-09-25), with each field's origin like every other row here.
    ///
    /// ⚠ **Here an answer REPLACES what the game holds.** Mod defaults only fill an empty shortcut;
    /// this is the one place a game's own shortcut is changed from UGT Manager, in front of it, and
    /// written by this form's Apply (N) — counted by GameModOverrides.PendingAgainst.
    /// </summary>
    private Control AdditionalHotkeys()
    {
        var body = new StackPanel { Spacing = 8, Margin = new Avalonia.Thickness(0, 6, 0, 0) };
        body.Children.Add(Note(ModSettingControls.HotkeyAdvice));

        var set = 0;

        foreach (var shortcut in ModShortcuts.All)
        {
            string? own = null;
            var decided = _draft.Shortcuts is { } answered && answered.TryGetValue(shortcut.Key, out own);

            string? inGame = null;
            _inGame.Shortcuts?.TryGetValue(shortcut.Key, out inGame);

            _defaults.Shortcuts.TryGetValue(shortcut.Key, out var fallback);

            // What this game will use: its own answer, else what it holds, else what Mod defaults fills.
            var wouldBeAnyway = inGame ?? fallback ?? "";
            var shown = decided ? own ?? "" : wouldBeAnyway;
            if (shown.Length > 0) set++;

            // warnOnArrival off, like the key for this game: a shortcut the game holds was captured
            // there, and it works where it lives.
            var editor = new HotkeyEditor(shown, Palette.Of("TextMuted"), Palette.Of("StatusWarning"),
                                          warnOnArrival: false, optional: true);

            editor.Changed += () =>
            {
                if (_populating) return;

                var value = editor.Value;

                // Landing back on what the game would use anyway clears the answer — the form's rule.
                if (ModShortcuts.Norm(value) == ModShortcuts.Norm(wouldBeAnyway))
                {
                    _draft.Shortcuts?.Remove(shortcut.Key);
                    if (_draft.Shortcuts is { Count: 0 }) _draft.Shortcuts = null;
                }
                else
                {
                    (_draft.Shortcuts ??= new Dictionary<string, string>(StringComparer.Ordinal))[shortcut.Key] = value;
                }

                RefreshApply();
                Record();
            };

            var origin = Origin(decided ? own ?? "" : null, inGame, () =>
            {
                _draft.Shortcuts?.Remove(shortcut.Key);
                if (_draft.Shortcuts is { Count: 0 }) _draft.Shortcuts = null;
            });

            body.Children.Add(SettingsWindow.ShortcutBlock(shortcut, editor.Row, editor.Problem, origin));
        }

        return new Expander
        {
            Header = new TextBlock
            {
                Text = set == 0 ? "Additional hotkeys" : $"Additional hotkeys ({set} set)",
                FontSize = 12,
                Foreground = Palette.Of("TextSecondary"),
            },
            Content = body,
            IsExpanded = false,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
    }

    /// <summary>
    /// UGT Mod's own interface in this game — Mod defaults' card, overridable here like the rest
    /// (user's decision, 2026-09-25). The import stays in Mod defaults; what is decided here is
    /// whether this game translates the interface, and which file it uses.
    ///
    /// 🔴 **Nothing replaces a game's own file without somebody asking.** Ticked on a game with no
    /// file, this form's Apply places the one from Mod defaults — counted in its Apply (N). A game
    /// that has its own keeps it, and only the Replace button below changes it.
    /// </summary>
    private IEnumerable<Control> ModUiBlock()
    {
        var translate = Toggle("Translate UGT Mod's interface",
            o => o.TranslateModUi, _defaults.TranslateModUi, v => _draft.TranslateModUi = v);

        yield return WithOrigin(translate, _draft.TranslateModUi, _inGame.TranslateModUi,
                                () => _draft.TranslateModUi = null);

        if (_modUi is not { } view) yield break;

        var lines = (ModUiFile file) => Composition.Amount(file.Lines, "line", "lines");

        yield return Note(view.InGame is { } own
            ? $"Interface file in this game: {(own.Language.Length > 0 ? own.Language + ", " : "")}{lines(own)}."
            : "No interface file in this game.");

        if (view.Kept is not { } kept)
        {
            yield return DefaultsLink("Mod defaults has no interface file. Import one there to use it in games.");
            yield break;
        }

        if (!view.KeptFits)
        {
            yield return Note($"The file in Mod defaults is in {kept.Language}. This game translates into "
                              + $"{Languages.NameOf(view.TargetLanguage) ?? view.TargetLanguage}.");
            yield break;
        }

        if (view.InGame is null)
        {
            // Follows the box (RefreshApply): what Apply will do is said where the box is, the moment
            // it changes — the count on the button alone does not name the file.
            _modUiPlacement = Note("");
            yield return _modUiPlacement;
            yield break;
        }

        if (view.Same)
        {
            yield return Note("Same file as in Mod defaults.");
            yield break;
        }

        // ⚠ An act on a file, like Import in Mod defaults: confirmed, then done at once — never held
        // for Apply, which writes settings. Posted, because the window redraws this form after it.
        var replace = ScopeMark.Marked(EditSide.Local, "Replace file", enabled: _installed && _refusal is null);
        replace.FontSize = 12;
        ToolTip.SetTip(replace, _refusal ?? $"Replaces this game's interface file with the one in Mod defaults "
                                              + $"({kept.Language}, {lines(kept)}).");
        replace.Click += (_, _) => Dispatcher.UIThread.Post(() => ReplaceModUi?.Invoke());

        yield return Row($"Mod defaults: {kept.Language}, {lines(kept)}", replace, new Panel());
    }

    /// <summary>
    /// Whether this form's Apply also places the interface file: the game has none, the one kept in
    /// Mod defaults fits it, and the game is to translate the interface. The writer's own rule
    /// (GameConfigWriter.PlanModUi, fill) read from what the form shows.
    /// </summary>
    private void ShowModUiPlacement()
    {
        if (_modUiPlacement is null || _modUi?.Kept is not { } kept) return;

        var file = $"the UGT Mod interface file from Mod defaults ({kept.Language}, "
                   + $"{Composition.Amount(kept.Lines, "line", "lines")})";

        if (!PlacesModUiFile())
            Ui.Say(_modUiPlacement, $"Tick the box to place {file} in this game.");
        else if (_installed)
            Ui.Say(_modUiPlacement, $"Apply also places {file}.", Tone.Info);
        else
            Ui.Say(_modUiPlacement, $"{char.ToUpperInvariant(file[0])}{file[1..]} is placed when UGT Mod is installed.", Tone.Info);
    }

    private bool PlacesModUiFile() =>
        _modUi is { InGame: null, KeptFits: true }
        && EffectiveFlag(o => o.TranslateModUi, _defaults.TranslateModUi);

    private IEnumerable<Control> UpdatesBlock()
    {
        // First, as in Mod defaults' "Updates and notifications": off, the mod gets no update
        // notices and no community translations, so it governs the rows below it.
        _modOnline = new CheckBox
        {
            Content = "Allow UGT Mod to go online",
            IsChecked = EffectiveFlag(o => o.ModOnlineMode, _defaults.ModOnlineMode),
            FontSize = 12,
        };

        _modOnline.IsCheckedChanged += (_, _) => Answer(
            v => _draft.ModOnlineMode = v, _modOnline.IsChecked == true,
            _inGame.ModOnlineMode ?? _defaults.ModOnlineMode);

        yield return WithOrigin(_modOnline, _draft.ModOnlineMode, _inGame.ModOnlineMode,
                                () => _draft.ModOnlineMode = null);

        _channel = ModSettingControls.ChannelPicker(200);
        ModSettingControls.Select(_channel, EffectiveText(o => o.Channel, _defaults.Channel));

        _channel.SelectionChanged += (_, _) => Answer(
            v => _draft.Channel = v, ModSettingControls.Tag(_channel),
            _inGame.Channel ?? _defaults.Channel);

        // ⚠ Every label below is Mod defaults' own, word for word: the same question asked on two
        // screens reads the same on both (it said "Plugin builds" here and "Updates" there).
        yield return Row("Update channel", _channel,
                         Origin(_draft.Channel, _inGame.Channel, () => _draft.Channel = null));

        _checkModUpdates = Toggle("Notify me about mod updates",
            o => o.CheckModUpdates, _defaults.CheckModUpdates, v => _draft.CheckModUpdates = v);

        yield return WithOrigin(_checkModUpdates, _draft.CheckModUpdates, _inGame.CheckModUpdates,
                                () => _draft.CheckModUpdates = null);

        _notifyUpdates = Toggle("Notify me about translation updates",
            o => o.NotifyUpdates, _defaults.NotifyUpdates, v => _draft.NotifyUpdates = v);

        yield return WithOrigin(_notifyUpdates, _draft.NotifyUpdates, _inGame.NotifyUpdates,
                                () => _draft.NotifyUpdates = null);

        _autoDownload = Toggle("Download translation updates automatically",
            o => o.AutoDownload, _defaults.AutoDownload, v => _draft.AutoDownload = v);
        _autoDownload.Margin = new Avalonia.Thickness(20, 0, 0, 0);

        yield return WithOrigin(_autoDownload, _draft.AutoDownload, _inGame.AutoDownload,
                                () => _draft.AutoDownload = null);

        _mergeStrategy = ModSettingControls.MergeStrategyPicker(200);
        ModSettingControls.Select(_mergeStrategy, EffectiveText(o => o.MergeStrategy, _defaults.MergeStrategy));

        _mergeStrategy.SelectionChanged += (_, _) => Answer(
            v => _draft.MergeStrategy = v, ModSettingControls.Tag(_mergeStrategy),
            _inGame.MergeStrategy ?? _defaults.MergeStrategy);

        yield return Row("When both changed", _mergeStrategy,
                         Origin(_draft.MergeStrategy, _inGame.MergeStrategy,
                                () => _draft.MergeStrategy = null));

        _notificationsEnabled = Toggle("Show notifications in the game",
            o => o.NotificationsEnabled, _defaults.NotificationsEnabled,
            v => _draft.NotificationsEnabled = v);

        yield return WithOrigin(_notificationsEnabled, _draft.NotificationsEnabled,
                                _inGame.NotificationsEnabled, () => _draft.NotificationsEnabled = null);

        _noticePosition = ModSettingControls.NoticePositionPicker(200);
        ModSettingControls.Select(_noticePosition,
            EffectiveText(o => o.NotificationPosition, _defaults.NotificationPosition));

        _noticePosition.SelectionChanged += (_, _) => Answer(
            v => _draft.NotificationPosition = v, ModSettingControls.Tag(_noticePosition),
            _inGame.NotificationPosition ?? _defaults.NotificationPosition);

        yield return Row("Position", _noticePosition,
                         Origin(_draft.NotificationPosition, _inGame.NotificationPosition,
                                () => _draft.NotificationPosition = null));
    }

    private CheckBox Toggle(string label, Func<GameModOverrides, bool?> pick, bool fallback,
                            Action<bool?> set)
    {
        var box = new CheckBox
        {
            Content = label,
            IsChecked = EffectiveFlag(pick, fallback),
            FontSize = 12,
        };

        box.IsCheckedChanged += (_, _) => Answer(set, box.IsChecked == true, pick(_inGame) ?? fallback);
        return box;
    }

    // ---------------------------------------------------------------- applying

    private Control ApplyBar()
    {
        // 🔴 **No Apply where there is nothing to apply to.** See the note on _installed: the verb
        // has no object before the mod is installed, and the button's real effect there — recording
        // the answers — is now what typing them does.
        if (!_installed) return new Panel();

        // ⚠ Marked like every action that writes. This one puts settings into THIS game's
        // config.json and sends nothing anywhere, so Local — and saying so on the button is worth
        // more here than almost anywhere else, since the values come from Mod defaults and a
        // reader could reasonably wonder whether applying pushes something back to them.
        _apply = ScopeMark.Marked(EditSide.Local, "Apply", enabled: false);
        _apply.Classes.Add("primary");
        _apply.FontSize = 12;

        // ⚠ Posted, and it does NOT rebuild afterwards. Whoever listens stores the answers and
        // redraws the whole block from them — with a fresh form, so every origin is recomputed from
        // what is now on disk rather than from what this instance remembers. Rebuilding here as
        // well would redraw a form that is already being thrown away, from inside the click of a
        // button that redraw destroys.
        _apply.Click += (_, _) => Dispatcher.UIThread.Post(() => Applied?.Invoke());

        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Avalonia.Thickness(0, 6, 0, 0),
            Children = { _apply },
        };
    }

    /// <summary>
    /// "Apply (3)" while something is pending, greyed and plain otherwise.
    ///
    /// ⚠ Never hidden and never renamed to "Close": this is a block inside a card, not a window, so
    /// there is nothing to close — and a button that vanishes sends somebody looking for it. The
    /// reason it is unavailable is one hover away, which is the rule this program holds everywhere:
    /// no greyed control without words.
    /// </summary>
    private void RefreshApply()
    {
        if (_populating) return;

        ShowModUiPlacement();

        if (!_installed || _apply is null) return;

        // 🔴 **What is not in the file yet, not what this game answers.** The block header counts
        // the answers — that is what "3 set for this game" means, and it stays 3 after they are
        // written. The button counts what writing would CHANGE, so it goes out once the file holds
        // them. Using the first for the second left "Apply (2)" lit on a freshly installed game
        // offering to write the two values it had just been installed with.
        //
        // ⚠ Against this game's config.json. Applying Mod defaults is a different act, with its own
        // button in the block that lists the differences with them.
        var count = _draft.PendingAgainst(_inGame);

        // The interface file going into a game that has none is something Apply writes too.
        if (PlacesModUiFile()) count++;

        // ⚠ SetLabel, never Content: the button holds the scope marks beside its text, and
        // assigning Content would throw them away on the first change.
        ScopeMark.SetLabel(_apply, count > 0 ? $"Apply ({count})" : "Apply");
        _apply.IsEnabled = count > 0;

        var settings = PlacesModUiFile() ? count - 1 : count;
        ToolTip.SetTip(_apply, count == 0
            ? "This game already holds every setting answered here."
            : settings == 0
                ? "Places the UGT Mod interface file in the game."
                : $"Writes {(settings == 1 ? "this" : "these")} {Composition.Amount(settings, "setting", "settings")} into the game"
                  + (PlacesModUiFile() ? ", and places the UGT Mod interface file." : "."));

        // Last, and it overrules both: a count of pending answers says nothing about whether they
        // may be written here. Greyed with its reason, never hidden — see the note above.
        if (_refusal is not { } why) return;

        _apply.IsEnabled = false;
        ToolTip.SetTip(_apply, why);
    }

    // ---------------------------------------------------------------- layout

    private Control DefaultsLink(string text)
    {
        var panel = new StackPanel { Spacing = 2 };

        panel.Children.Add(Note(text));

        var open = new Button
        {
            Content = "Open Mod defaults",
            FontSize = 11,
            HorizontalAlignment = HorizontalAlignment.Left,
        };

        open.Click += (_, _) => OpenDefaults?.Invoke();
        panel.Children.Add(open);

        return panel;
    }

    /// <summary>A checkbox and its origin on one line — the shape a labelled row has, without a label.</summary>
    private Control WithOrigin(Control box, object? own, object? inGame, Action clear)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        row.Children.Add(box);
        row.Children.Add(Origin(own, inGame, clear));
        return row;
    }

    /// <summary>
    /// Selects a language whether it is spelled as a code or as a name.
    ///
    /// ⚠ The game stores a NAME ("French"), this picker works in codes ("fr") — the mod's own
    /// contract, and the reason GameConfigWriter converts on the way out. Comparing the two as
    /// plain text would leave every configured game looking as though it had no language set, and
    /// the form would then offer to "set" one it already has.
    /// </summary>
    private static void Select(SearchPicker box, string? value) =>
        ModSettingControls.Select(box, Code(value));

    /// <summary>
    /// One language written one way, whichever way it arrived: a name from a game's config.json, a
    /// code from the defaults or from this picker.
    ///
    /// ⚠ "auto" is not a language and must survive as itself — canonicalising it would turn "follow
    /// the system" into whatever "auto" happens not to match, and the picker would land on the
    /// first row of the list instead.
    /// </summary>
    private static string? Code(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;

        return value.Equals("auto", StringComparison.OrdinalIgnoreCase)
            ? "auto"
            : Languages.Canonical(value) ?? value;
    }
}
