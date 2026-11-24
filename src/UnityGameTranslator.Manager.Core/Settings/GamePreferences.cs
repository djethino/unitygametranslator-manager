using System.Text.Json.Serialization;
using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Model;
using UnityGameTranslator.Manager.Core.Platform;

namespace UnityGameTranslator.Manager.Core.Settings;

/// <summary>
/// What the user decided for ONE game, as opposed to what they decided in general.
///
/// ⚠ Deliberately not stored in game-overrides.json, which means something else entirely: what
/// somebody told us because we could not read it ourselves — a runtime, an architecture, a
/// refusal overruled. Those are corrections to our own detection and they are reported back as
/// assumptions on every screen. These are preferences, and reporting a preference as "what you
/// told us, not what we read" would be nonsense. Two meanings, two files.
///
/// ⚠ Null is a real value here and is not the same as false: it means "nothing decided for this
/// game", so the defaults still apply and keep applying when they change. Writing the resolved
/// value at creation time would freeze today's default into every game, and changing it later
/// would then change nothing.
/// </summary>
public sealed class GamePreference
{
    /// <summary>
    /// Which generation of this record an entry was written by. Absent means the first, from before
    /// <see cref="ApplyModDefaults"/> could say "nobody has decided" — see
    /// <see cref="GamePreferences.AfterLoad"/>, which is the only thing that reads it.
    ///
    /// 🔴 **It defaults to 1, not to <see cref="Current"/>, and that is the whole mechanism.** An
    /// entry written before this field existed has no "schema" in the file, so deserialising it
    /// leaves whatever the initialiser put there — set it to Current and every old entry would
    /// announce itself as already migrated, which is exactly the silence the migration exists to
    /// break. Saving is what stamps the current number.
    /// </summary>
    [JsonPropertyName("schema")] public int Schema { get; set; } = 1;

    /// <summary>
    /// The generation this code writes. Bumped when a stored value changes MEANING rather than
    /// shape — a new field needs nothing, a field whose old default was a claim needs this.
    /// </summary>
    public const int Current = 2;

    /// <summary>
    /// Whether the DEFAULTS are what gets written into this game, or this game has answers of its
    /// own (<see cref="Mod"/>).
    ///
    /// ⚠ **Nullable, and it was a plain bool defaulting to true.** That default was a claim about
    /// every game nobody had decided about — including a game discovered with a configuration
    /// somebody had already set up inside it, which the very first one-click therefore offered to
    /// overwrite without anyone choosing that. Null means "nobody has decided", and the answer is
    /// then read from the game itself; see <see cref="UsesModDefaults"/>.
    ///
    /// ⚠ It cannot be inferred from "this game has no entry in game-preferences.json": an entry is
    /// created the moment anything else here is touched — a translation picked, a context written,
    /// the box beside the one-click. Undecided has to be storable, hence the null.
    /// </summary>
    [JsonPropertyName("apply_mod_defaults")] public bool? ApplyModDefaults { get; set; }

    /// <summary>
    /// What this game answers for itself, where it answers anything. Null until it answers
    /// something — see <see cref="GameModOverrides"/>, which never freezes a value merely shown.
    /// </summary>
    [JsonPropertyName("mod")] public GameModOverrides? Mod { get; set; }

    /// <summary>
    /// Whether the defaults are what this game gets, resolving "nobody decided" from the game.
    ///
    /// 🔴 The rule, in one line: **a game that is already configured keeps its own configuration.**
    /// Somebody who set a game up from inside the mod has answered; discovering that game here must
    /// not turn their answer into something the next click overwrites. A game that has never been
    /// configured has nothing to lose and everything to gain from the defaults, so it follows them.
    /// </summary>
    /// <param name="snapshot">
    /// What the game holds, or null when it could not be read. ⚠ Null resolves to "follow the
    /// defaults", not to "leave it alone": with nothing readable there is nothing to protect, and
    /// refusing to configure a game because we failed to read it would be a refusal nobody asked
    /// for and nothing on screen could explain.
    /// </param>
    public bool UsesModDefaults(GameConfigSnapshot? snapshot) =>
        ApplyModDefaults ?? !(snapshot?.IsConfigured ?? false);

    /// <summary>
    /// Whether the mod starts translating as soon as the game launches, or waits.
    ///
    /// Null follows the defaults — a backend chosen there means translating. Set, it wins, and
    /// that is the point: somebody may have a model to pull, a context to write or a glossary to
    /// prepare before a single line is spent, and that is true of one game rather than of them
    /// all. Written into the game as enable_ai, which since 2026-08-12 is the mod's real switch
    /// for every backend rather than a synonym for "the backend is an AI".
    /// </summary>
    [JsonPropertyName("start_translation")] public bool? StartTranslation { get; set; }

    /// <summary>
    /// Whether the Manager's own AI is asked what Smart defaults say in this game, or what this game says (<see cref="SmartOwn"/>). Null:
    /// nobody decided here, Smart defaults apply (<see cref="SmartResolver"/>).
    /// </summary>
    [JsonPropertyName("use_smart_defaults")] public bool? UseSmartDefaults { get; set; }

    /// <summary>The model and level this game asks for a kind of action, by <see cref="SmartKind.Id"/>; read only when <see cref="UseSmartDefaults"/> is false.</summary>
    [JsonPropertyName("smart_own")] public Dictionary<string, SmartKindChoice>? SmartOwn { get; set; }

    /// <summary>The model and level this game asks for every kind that has no choice of its own here (« All actions » of this game); never Smart defaults's.</summary>
    [JsonPropertyName("smart_own_all")] public SmartKindChoice? SmartOwnAll { get; set; }

    /// <summary>How a line is asked in this game's passes (<see cref="SmartTuning"/>); read only when <see cref="UseSmartDefaults"/> is false. Null: as measured.</summary>
    [JsonPropertyName("smart_own_tuning")] public SmartTuning? SmartOwnTuning { get; set; }

    /// <summary>
    /// What this game is about, in the words sent to the AI — the mod's game_context.
    ///
    /// Per game by nature, which is why it is here and not in the defaults: it is the one wizard
    /// question whose answer cannot be shared between two games.
    /// </summary>
    [JsonPropertyName("game_context")] public string? GameContext { get; set; }

    /// <summary>
    /// Whether the hotkey from the defaults replaces the one this game already carries.
    ///
    /// Not nullable, and no default to fall back on: unlike the settings above, this is not a
    /// preference the defaults can express. A hotkey is the one setting a game may legitimately
    /// know better than we do — inside it, the mod captured the key against the real keyboard,
    /// which is the only measurement that exists — so the question is never "do I replace hotkeys"
    /// but "do I replace THIS one", and false is the only safe answer to give on its behalf.
    ///
    /// ⚠ False does NOT mean the hotkey is never written: a game that has none yet gets ours
    /// regardless, because leaving it out would let first_run_completed claim the question was
    /// answered while the mod sat on its own default. See GameConfigWriter.Intended.
    /// </summary>
    [JsonPropertyName("replace_hotkey")] public bool ReplaceHotkey { get; set; }

    /// <summary>
    /// The key this game's config.json held right after UGT Manager last wrote it. A FACT, past
    /// tense, and never an answer: nothing is ever written from it.
    ///
    /// 🔴 **It exists so the per-game key decisions can tell who moved the key** (user, 2026-10-03:
    /// the key was changed inside the game, the box stayed ticked, and the one-click offered to put
    /// the old one back). A game whose key differs from Mod defaults' is in one of two situations
    /// that look identical from the file alone — Mod defaults changed since (the box should offer
    /// the new key) or somebody changed the key in the game (the game's newer act wins). This is
    /// what tells them apart; see <see cref="SettleHotkey"/>.
    /// </summary>
    [JsonPropertyName("hotkey_at_last_write")] public string? HotkeyAtLastWrite { get; set; }

    /// <summary>
    /// Drops this game's key decisions when the game's key was changed inside the game since UGT
    /// Manager last wrote it. True when anything changed, so the caller saves.
    ///
    /// 🔴 **Read from the game, never from an event** — the rule of <see cref="SettleAfterSetup"/>:
    /// the key may have been changed while this program was not running at all.
    ///
    /// ⚠ Three readings of a key that is not the one last written, and only the last is a change
    /// made in the game:
    /// — the same key as last written: nobody touched it, the decisions stand (and a key Mod
    ///   defaults has changed since is still offered — that is what the box is for);
    /// — the key the decisions themselves call for: written by a path that does not record (the
    ///   command line), so the record catches up and nothing is dropped;
    /// — anything else: the key was set inside the game, which is the newer act. The box and a key
    ///   chosen for this game are given back to the file, like <see cref="SettleAfterSetup"/> does.
    ///
    /// ⚠ An unreadable or absent key decides nothing: "we could not read it" is not "it changed".
    /// </summary>
    /// <param name="inGameKey">The key the game's config.json holds now.</param>
    /// <param name="defaultsKey">Mod defaults' key — what the box writes when ticked.</param>
    public bool SettleHotkey(string? inGameKey, string? defaultsKey)
    {
        if (HotkeyAtLastWrite is null || inGameKey is null) return false;
        if (string.Equals(inGameKey, HotkeyAtLastWrite, StringComparison.Ordinal)) return false;

        var decided = ReplaceHotkey ? defaultsKey : Mod?.SettingsHotkey;
        if (string.Equals(inGameKey, decided, StringComparison.Ordinal))
        {
            HotkeyAtLastWrite = inGameKey;
            return true;
        }

        ReplaceHotkey = false;
        HotkeyAtLastWrite = null;

        if (Mod is not null)
        {
            Mod.SettingsHotkey = null;
            if (Mod.IsEmpty) Mod = null;
        }

        return true;
    }

    /// <summary>
    /// The community translation this game **was set up with**, by site id. A FACT, past tense.
    ///
    /// 🔴 **It used to mean two things, and that shipped a defect.** One field answered both "which
    /// one is in this game" — written by a successful install — and "which one somebody picked and
    /// has not applied yet" — written the instant a card was clicked in the translations window, to
    /// disk, with no Apply and no way to see it afterwards. Every reader assumed the second, so a
    /// choice made in one session went on offering itself for ever, and a game whose local file had
    /// since diverged was told to install the translation it already had.
    ///
    /// ⚠ **Only a successful install writes this** (TakeTranslationAsync). The intention lives in
    /// MainWindow._pendingTranslation, is held for the session, and is promoted by the act — like
    /// every other answer given before something is done.
    ///
    /// ⚠ The id, never the file: what was published may have moved on by the time it is fetched,
    /// and fetching is what tells us.
    ///
    /// ⚠ The JSON name stays `translation_id`: the meaning kept is the one the field already had on
    /// disk after an install, so nothing needs migrating and older entries stay true.
    /// </summary>
    [JsonPropertyName("translation_id")] public int? InstalledTranslationId { get; set; }

    /// <summary>
    /// Whether the one-click also brings a translation down.
    ///
    /// True by default — it is what makes one click enough — and unchecking it is the explicit
    /// "I want a blank sheet": someone starting a translation for a game does not want somebody
    /// else's work landing in it first.
    /// </summary>
    [JsonPropertyName("install_translation")] public bool InstallTranslation { get; set; } = true;

    /// <summary>
    /// Whether UnityGameTranslator Manager may update a loader it did not install, in THIS game.
    ///
    /// 🔴 **False unless somebody says otherwise, and never remembered across games.** A loader
    /// somebody else put there very likely belongs to another mod that needs that exact version,
    /// so replacing it is not ours to propose — that refusal is the rule the whole loader card
    /// rests on, and it stays the default.
    ///
    /// What this adds is a way to say "this one is mine to manage now", per game, deliberately.
    /// ⚠ It changes who may act, never what is done: an update writes the loader's own files over
    /// themselves and touches no other mod, exactly as it does on a loader we installed.
    /// </summary>
    [JsonPropertyName("adopt_loader")] public bool AdoptLoader { get; set; }

    /// <summary>
    /// Whether the mod still runs its own first-run wizard in this game.
    ///
    /// 🔴 **A latch, and until now only this tool ever closed it.** Writing a complete set of
    /// settings also writes first_run_completed — the mod then never asks anything, which is right
    /// when the settings really do answer its questions and wrong the moment somebody wants to
    /// finish setting the game up from inside it. There was no way to say so.
    ///
    /// ⚠ Ticked, the values are still written: they become what the wizard opens on, rather than
    /// what replaces it. The two are not alternatives.
    ///
    /// ⚠ Per game, because it is about how ONE game is finished, not about this machine.
    /// </summary>
    [JsonPropertyName("let_wizard_ask")] public bool LetWizardAsk { get; set; }

    /// <summary>
    /// Where this game's missing engine modules are taken from, when somebody chose — the id of a
    /// <see cref="Install.EngineModuleSource"/>. Null follows the default order (the same Unity
    /// release installed on this machine, then Unity's download, then an older release).
    ///
    /// 🔴 **A choice the person makes, per game, and never one this tool makes silently** (user's
    /// requirement, 2026-09-21): a copy can come from another game on this computer, and whether
    /// that game is one they trust is theirs to judge. A choice whose source has since gone falls
    /// back to the default, and the card says so.
    /// </summary>
    [JsonPropertyName("module_source")] public string? ModuleSource { get; set; }

    /// <summary>
    /// Where this game's missing .NET libraries are taken from, when somebody chose — the id of an
    /// <see cref="Install.ClassLibrarySource"/>. Null follows the default order (an editor on this
    /// computer, then Unity's editor package). Same rules as <see cref="ModuleSource"/>.
    /// </summary>
    [JsonPropertyName("class_library_source")] public string? ClassLibrarySource { get; set; }

    /// <summary>
    /// The answers that end up in the game's config.json — by name, so a check can hold every rule
    /// that has to know them to this list (<c>PreferenceFieldsChecks</c>).
    ///
    /// 🔴 **Written because the list lived in the Manager's window, by hand, and was short four
    /// times** (2026-09-19): the one-click stayed grey over a change the card showed, once per
    /// field somebody added and forgot there — `GameContext`, `StartTranslation`, `ReplaceHotkey`,
    /// then `LetWizardAsk`. A field added to this class now fails the check until it is placed in
    /// this list or in <see cref="NotForTheConfig"/>, which is the moment to decide.
    /// </summary>
    public static readonly IReadOnlyList<string> ForTheConfig = new[]
    {
        nameof(Mod), nameof(StartTranslation), nameof(GameContext), nameof(ReplaceHotkey),
        nameof(LetWizardAsk),
    };

    /// <summary>
    /// Everything else this class holds — what the config.json knows nothing about, or (for
    /// <see cref="ApplyModDefaults"/>) what decides WHICH values go in rather than being one.
    /// </summary>
    public static readonly IReadOnlyList<string> NotForTheConfig = new[]
    {
        nameof(Schema), nameof(ApplyModDefaults), nameof(HotkeyAtLastWrite), nameof(InstalledTranslationId),
        nameof(InstallTranslation), nameof(AdoptLoader), nameof(ModuleSource), nameof(ClassLibrarySource),
        nameof(UseSmartDefaults), nameof(SmartOwn), nameof(SmartOwnAll), nameof(SmartOwnTuning),
    };

    /// <summary>
    /// Whether this game holds any answer of its own for its config.json — material for a write,
    /// which is not yet work: whether the file already says it is the writer's comparison.
    /// Every field of <see cref="ForTheConfig"/>, and the check holds that to be so.
    /// </summary>
    public bool HasAnswersForTheConfig =>
        Mod is { IsEmpty: false }
        || StartTranslation is not null
        || !string.IsNullOrWhiteSpace(GameContext)
        || ReplaceHotkey
        || LetWizardAsk;

    /// <summary>
    /// Settles "Set it up in the game" once the game has been set up in it: this game then keeps
    /// its own settings, and what the Setup answered is what they are. True when anything changed.
    ///
    /// 🔴 **A one-off act, not a standing setting** — the user's decision, 2026-09-19: *"on lance
    /// le jeu, répond aux questions et quand on revient au Manager on doit être passé à 'set it up
    /// here' avec tout déjà ok."* Kept as it was, the answer went on asking for the latch to open,
    /// so once the mod closed it the card offered to reopen the Setup every time.
    ///
    /// ⚠ **Read from the game, never from an event.** The latch closed while this preference still
    /// asks for it open can mean only one thing: the Setup ran after it was opened. The Manager may
    /// have been closed throughout, which is why nothing here waits for the game to stop.
    ///
    /// ⚠ **And what the config.json carries belongs to the config.json** — the rule of
    /// ForgetWrittenAnswers. The Setup has just answered the translator, the key and what the game
    /// is about; an answer remembered here from before would be offered back over them as a change
    /// to write. What the file knows nothing of — the loader, the installed translation — stays.
    ///
    /// ⚠ Stored answers only: a way somebody has just picked and not applied is held elsewhere, and
    /// the caller must not settle over it.
    /// </summary>
    public bool SettleAfterSetup(GameConfigSnapshot config)
    {
        if (!LetWizardAsk || !config.FirstRunCompleted) return false;

        LetWizardAsk = false;
        ApplyModDefaults = false;

        Mod = null;
        StartTranslation = null;
        GameContext = null;
        ReplaceHotkey = false;

        // The key the Setup answered is the game's own now; a record of what we wrote before it
        // would only make that answer look like a change to settle.
        HotkeyAtLastWrite = null;

        return true;
    }

    /// <summary>
    /// A detached copy, for asking a question about answers that are not decided yet.
    ///
    /// ⚠ Exists because <see cref="GamePreferences.Read"/> hands back the STORED object: a
    /// confirmation that has to name what is pending would otherwise write it onto the live
    /// preference, and somebody pressing Cancel would find it kept. The copy is shown, the original
    /// is only touched once the answer comes back.
    /// </summary>
    public GamePreference Copy() => new()
    {
        Schema = Schema,
        ApplyModDefaults = ApplyModDefaults,
        Mod = Mod?.Copy(),
        StartTranslation = StartTranslation,
        GameContext = GameContext,
        ReplaceHotkey = ReplaceHotkey,
        HotkeyAtLastWrite = HotkeyAtLastWrite,
        InstalledTranslationId = InstalledTranslationId,
        InstallTranslation = InstallTranslation,
        AdoptLoader = AdoptLoader,
        LetWizardAsk = LetWizardAsk,
        ModuleSource = ModuleSource,
        ClassLibrarySource = ClassLibrarySource,
        UseSmartDefaults = UseSmartDefaults,
        SmartOwn = SmartOwn?.ToDictionary(p => p.Key, p => p.Value.Copy(), StringComparer.Ordinal),
        SmartOwnAll = SmartOwnAll?.Copy(),
        SmartOwnTuning = SmartOwnTuning?.Copy(),
    };
}

/// <summary>
/// The per-game preferences, remembered between runs.
/// </summary>
public sealed class GamePreferences : PerGameStore<GamePreference>
{
    public GamePreferences(IPlatform platform) : base(platform, "game-preferences.json") { }

    /// <summary>
    /// What is remembered for this game, or a fresh set of defaults. Never null, so callers read
    /// preferences the same way whether or not this game has ever been touched.
    ///
    /// ⚠ NOT a copy: for a game that has one, this is the stored object itself, so changing a
    /// field changes what the next reader sees — it simply is not on disk until
    /// <see cref="PerGameStore{T}.Set"/> is called. Every screen here changes one field and saves
    /// it in the same breath, which is what makes that safe. A screen that wanted to offer Cancel
    /// would have to copy first, and would be wrong to assume this does it for them.
    /// </summary>
    public GamePreference Read(string gamePath) => For(gamePath) ?? new GamePreference();

    /// <summary>
    /// Whether translation should run in this game: what was decided here, or the default when
    /// nothing was.
    /// </summary>
    public bool StartsTranslation(string gamePath, InstallerSettings defaults) =>
        Read(gamePath).StartTranslation ?? defaults.EnableAi;

    /// <summary>
    /// Encrypted on the way out, decrypted on the way in — the same two-property split, the same
    /// scheme and the same one-way-to-disk rule the defaults follow in SettingsStore.
    ///
    /// ⚠ Here rather than in <see cref="PerGameStore{T}"/>: that class is shared with a store that
    /// holds no secret at all, and giving it a notion of secrecy it does not need is how the rule
    /// stops being read.
    /// </summary>
    protected override void BeforeSave(GamePreference value)
    {
        value.Mod?.ProtectSecrets();

        // Whatever generation it was read as, it is written as this one — the migration below has
        // already run, so re-running it on the next load would reopen a question now answered.
        value.Schema = GamePreference.Current;
    }

    protected override void AfterLoad(GamePreference value)
    {
        value.Mod?.UnprotectSecrets();

        // 🔴 **`true` in an old entry was never a decision.** ApplyModDefaults used to be a plain
        // bool defaulting to true, and it was serialised on every write — so every game anybody had
        // ever touched, for any reason at all (picking a translation, writing a description), came
        // back claiming somebody had chosen to have the defaults written into it. Left alone, the
        // rule that a game discovered already configured keeps its own configuration would never
        // fire for a single existing game, which is the whole of what it is for.
        //
        // ⚠ Only `true` is undone. `false` was never a default: nobody gets it without unticking
        // the box, so it IS a decision and it survives untouched. Undoing both would throw away the
        // one answer in the file that was genuinely given.
        if (value.Schema < 2 && value.ApplyModDefaults == true) value.ApplyModDefaults = null;

        // One spelling of this machine for an address answered for this game — see
        // Endpoints.Canonical. At every load, like the mod: it can be typed again.
        if (value.Mod is { } own) own.AiUrl = Endpoints.Canonical(own.AiUrl);

        value.Schema = GamePreference.Current;
    }
}
