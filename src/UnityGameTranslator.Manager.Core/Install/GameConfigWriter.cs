using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using UnityGameTranslator.Manager.Core.Ai;
using UnityGameTranslator.Manager.Core.Detection;
using UnityGameTranslator.Manager.Core.Model;
using UnityGameTranslator.Manager.Core.Platform;
using UnityGameTranslator.Manager.Core.Settings;
using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Install;

/// <summary>What was written into a game, in the words used on screen.</summary>
public sealed record ConfigWriteResult(
    bool Written,
    IReadOnlyList<string> Applied,
    bool WizardSkipped,
    string? Failure);

/// <summary>
/// One setting where the game disagrees with what we would put there.
///
/// Both sides are already rendered for reading: a difference is shown to somebody deciding
/// whether to overwrite their own choice, and "true / false" answers nothing.
/// </summary>
/// <param name="Key">
/// The config.json key this line is about — a stable identifier, unlike the label.
///
/// ⚠ Exists so a screen can attach something to ONE line (the hotkey carries a checkbox) without
/// recognising it by its wording. The <paramref name="Label"/> is written for a reader and will be
/// reworded; anything hanging off it silently stops working the day it is. Nested keys are spelled
/// "parent.key", as the file has them.
/// </param>
/// <param name="Label">The setting in the words the screens use.</param>
/// <param name="InGame">What the game says now.</param>
/// <param name="Ours">What applying the defaults would put there.</param>
/// <param name="Note">
/// What is worth knowing before overwriting this one, or null when the value speaks for itself.
/// Carried here rather than reconstructed on the screen: the reason a setting deserves a caveat is
/// known where the setting is declared, and a screen matching on labels would lose it at the first
/// rewording.
/// </param>
/// <param name="Writes">
/// Whether applying would actually change this one, or merely shows where the two stand.
///
/// 🔴 **False is not a lesser difference, it is a different sentence**: "this game keeps its own
/// key, and here is yours for comparison". Only the hotkey produces it today — the one setting a
/// game may legitimately know better than we do — and it is the reason the line exists at all,
/// since deciding whether to replace a key is impossible without seeing both.
///
/// ⚠ Anything counting "what would one click do" must count only the lines that write. A list that
/// mixes the two makes the button offer to apply something it will deliberately leave alone.
/// </param>
public sealed record ConfigDifference(string Key, string Label, string InGame, string Ours,
                                      string? Note = null, bool Writes = true);

/// <summary>
/// How an act treats the UGT Mod interface file kept in Mod defaults (user's decision, 2026-09-25).
/// </summary>
public enum ModUiWrite
{
    /// <summary>
    /// A game's own settings, or an install that does not apply Mod defaults: the file goes only
    /// into a game that has none, and only while that game translates UGT Mod's interface.
    /// </summary>
    Fill,

    /// <summary>
    /// Applying Mod defaults to a game — its own button, or the one-click on a game that follows
    /// them: the file and its switch replace what the game holds, listed among the differences first.
    /// </summary>
    Replace,
}

/// <summary>
/// Puts the installer's settings into a game's config.json, and nothing else.
///
/// ⚠ **Merge, never rewrite.** The file belongs to the mod, not to us. It holds an api_token we
/// must never touch, secrets encrypted for this machine, and keys this tool has never heard of —
/// the mod itself preserves those through its _extraData mechanism precisely because it expects
/// them to survive. Serialising a C# model over the file would silently delete every one of them,
/// and the user would discover it as "the mod logged me out and lost my settings".
///
/// So the file is loaded as a JSON tree, the handful of keys we own are set, and everything else
/// is written back untouched — including keys we cannot interpret.
///
/// ⚠ **api_token is never read and never written.** Site authentication belongs to the mod, and
/// the installer's own token is deliberately separate: revoking one must not disconnect the other.
/// Copying a token between them would quietly break that.
///
/// ⚠ **The keys we own are declared ONCE, in <see cref="Intended"/>.** Writing and comparing both
/// read that list, because they are the same question asked in two directions — and a second
/// hand-written inventory would answer it differently within a release or two. A key missing from
/// the comparison shows up as "your game matches your settings" about a setting nobody checked,
/// which is the kind of wrong that never gets reported.
/// </summary>
public sealed class GameConfigWriter
{
    /// <summary>
    /// The interface file kept by UGT Manager, placed in a game when its settings are applied — or
    /// null for a caller that places none (reading, comparing a single key).
    ///
    /// ⚠ Here, in the one place every path that applies settings goes through (install, Mod
    /// defaults, a game's own Apply), so none of them can forget it.
    /// </summary>
    private readonly ModUiLibrary? _modUi;

    /// <summary>
    /// What makes a write refuse while the game runs (<see cref="GameWrites"/>). Asked for rather
    /// than optional, as <see cref="TranslationInstaller"/> does: a caller that forgets it gets a
    /// compile error, not a silently unguarded writer. Null only for a caller that writes nothing.
    /// </summary>
    private readonly IPlatform? _platform;

    public GameConfigWriter(IPlatform? platform, ModUiLibrary? modUi = null)
    {
        _platform = platform;
        _modUi = modUi;
    }

    /// <summary>The mod's key for translating its own interface (three states; null = let the file decide).</summary>
    public const string TranslateModUiKey = "translate_mod_ui";

    private const string TranslateModUiLabel = "UGT Mod interface translated";
    private const string ModUiFileLabel = "UGT Mod interface translation";

    /// <summary>What becomes of the interface file in one game.</summary>
    private enum ModUiPlacement { None, Place, Replace }

    /// <summary>
    /// The interface file's fate in one game, decided once and read by the writing and the
    /// comparing alike — so a difference listed is exactly a file written.
    /// </summary>
    private readonly record struct ModUiPlan(ModUiWrite Mode, bool FileFits, ModUiPlacement Placement);

    /// <summary>
    /// Whether the kept file goes into this game, and how. Nothing without a kept file in the game's
    /// language, and nothing while the game is not to translate UGT Mod's interface
    /// (<paramref name="settings"/> is what the act writes: Mod defaults, or this game's resolved
    /// answers). A game with a file of its own is replaced only by <see cref="ModUiWrite.Replace"/>,
    /// and only when the two differ.
    /// </summary>
    private ModUiPlan PlanModUi(string folder, JsonObject root, InstallerSettings settings,
                                GamePreference? perGame, string targetLanguage, ModUiWrite mode)
    {
        var fits = _modUi?.Current is not null && _modUi.Fits(targetLanguage);

        // In a game's own act: its own answer, then what the game holds, then the act's settings —
        // the resolver's order, read here too so no caller can hand in values that skip the game's
        // own no. Mod defaults applied answer with their own switch.
        var translates = mode == ModUiWrite.Fill
            ? perGame?.Mod?.TranslateModUi ?? Flag(root, null, TranslateModUiKey) ?? settings.TranslateModUi
            : settings.TranslateModUi;

        if (!fits || !translates) return new ModUiPlan(mode, fits, ModUiPlacement.None);
        if (!ModUiLibrary.GameHasOne(folder)) return new ModUiPlan(mode, fits, ModUiPlacement.Place);

        return new ModUiPlan(mode, fits,
            mode == ModUiWrite.Replace && !_modUi!.SameAs(folder) ? ModUiPlacement.Replace : ModUiPlacement.None);
    }

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>The mod's key for the panel shortcut.</summary>
    /// <remarks>
    /// Named here, like <see cref="GameContextKey"/>, because these are the keys read back from
    /// outside <see cref="Intended"/> by <see cref="InGameValue"/>. A second literal spelling of
    /// one of them would be a second declaration, which this class exists to avoid.
    /// </remarks>
    public const string HotkeyKey = "settings_hotkey";

    /// <summary>The mod's key for what a game is about, in the words sent to the AI.</summary>
    public const string GameContextKey = "game_context";

    /// <summary>
    /// The mod's key for translating new text while the game runs ("Translate while I play").
    /// Written from <see cref="GamePreference.StartTranslation"/>, read back as an observation
    /// (<see cref="GameConfigSnapshot.AutoTranslate"/>).
    /// </summary>
    public const string AutoTranslateKey = "enable_ai";

    /// <summary>
    /// The mod's key for the language it works towards. ⚠ A language NAME, never an ISO code —
    /// see the intent below.
    /// </summary>
    public const string TargetLanguageKey = "target_language";

    /// <summary>
    /// The mod's key for the language a game's own text is in.
    ///
    /// 🔴 **Named here, and still absent from <see cref="Intended"/> on purpose.** It is written by
    /// exactly one path — taking a published translation, whose pair is fixed and stated by whoever
    /// uploaded it — and by nothing that composes settings. Nothing can read what language a game's
    /// text is in, so a source derived from preferences is a guess; and this key is not a label but
    /// an instruction, carried into every prompt the mod sends.
    /// </summary>
    public const string SourceLanguageKey = "source_language";

    /// <summary>
    /// The mod's own switch: whether this game shows its translation at all.
    ///
    /// ⚠ Written from the game's page only (its quick switch, and the Set up card's Apply), never
    /// from Mod defaults: it is a decision about one game at one moment — "play this one in the
    /// original tonight" — not a preference about a person. Read back as an observation
    /// (<see cref="GameConfigSnapshot.TranslationsShown"/>), because the mod's own hotkey flips it.
    /// </summary>
    public const string TranslationsShownKey = "enable_translations";

    /// <summary>The mod's key for skipping lines that are not in the source language.</summary>
    public const string StrictSourceKey = "strict_source_language";

    /// <summary>
    /// Who the MOD is signed in as, in this game.
    ///
    /// ⚠ Read only, and never written — like api_token, which this class does not touch at all.
    /// It is read for one reason: telling "this translation is mine" from "somebody else's"
    /// needs the account the GAME uses, and one machine can carry several. A household where one
    /// game is signed in as one person and the next as another is ordinary, and judging with this
    /// tool's own account would award somebody a Main they do not own — the very mistake
    /// AccountLineages was written to avoid.
    /// </summary>
    public const string ApiUserKey = "api_user";

    /// <summary>
    /// Where this game's config.json lives, or null when the catalogue would put it outside the
    /// game (<see cref="UserDataInventory.DataFolder"/>). One composition, because three callers
    /// needing the same path is exactly how two of them end up disagreeing about it.
    /// </summary>
    private static string? ConfigPath(string gamePath, LoaderDescriptor descriptor) =>
        UserDataInventory.DataFolder(gamePath, descriptor) is { } folder
            ? Path.Combine(folder, LocalTranslationProbe.ConfigFileName)
            : null;

    /// <summary>
    /// What this game carries right now under one of our own keys, or null when there is nothing
    /// to speak of — no config yet, one we cannot read, or one that never learned that key.
    ///
    /// ⚠ Exists because <see cref="Compare"/> deliberately cannot answer this, and for two
    /// different reasons. A key written only on demand is skipped there the moment the game has
    /// one of its own; and a key the game answered on its own is exactly what a screen needs to
    /// show BEFORE offering to replace it. Both cases are a question asked next to the game's own
    /// value, and a list of differences is the wrong shape for that.
    ///
    /// ⚠ Strings only, by design: the two keys read this way are both text a person wrote. A
    /// value stored as anything else comes back null rather than guessed at.
    /// </summary>
    public static string? InGameValue(string gamePath, LoaderDescriptor? descriptor, string key)
    {
        if (descriptor is null) return null;

        var path = ConfigPath(gamePath, descriptor);
        if (path is null || !File.Exists(path)) return null;

        try
        {
            var node = Load(path)[key];
            if (node is null) return null;

            var text = node.GetValue<JsonElement>().ValueKind == JsonValueKind.String
                ? node.GetValue<string>()
                : null;

            return string.IsNullOrWhiteSpace(text) ? null : text;
        }
        catch (Exception ex) when (Reading.Failed(ex))
        {
            // Same silence ON SCREEN as Compare: a config we cannot read is reported by the install
            // path, which refuses to touch it. Saying it twice, less accurately, helps nobody — so
            // the journal hears it under one name for every reader of this file (ConfigReadFailed).
            ConfigReadFailed(ex, path);
            return null;
        }
    }

    /// <summary>
    /// A game's config.json that one of this class's readers could not read. One place for all of
    /// them: the same damaged file met by five readers is one fault, said once and counted.
    /// </summary>
    private static void ConfigReadFailed(Exception ex, string path) =>
        Faults.Say("GameConfigWriter config read", ex, Sanitize.Path(path));

    /// <summary>
    /// Everything this game holds under a key we own, read back into the terms this tool reasons in.
    ///
    /// ⚠ **The mirror of <see cref="Intended"/>, and it has to stay one.** A key written there and
    /// not read here comes back as "this game says nothing about it", so a screen offering to
    /// override it starts from the defaults instead of from what the player set inside the game —
    /// which is the exact opposite of what pre-filling is for. The two lists are checked against
    /// each other by the checks project.
    ///
    /// ⚠ Never throws. A config.json somebody hand-edited and broke comes back as
    /// <see cref="GameConfigSnapshot.Unknown"/>; the install path is what reports it, and refuses
    /// to touch it. Saying it twice, less accurately, helps nobody — the same silence
    /// <see cref="Compare"/> keeps.
    /// </summary>
    public static GameConfigSnapshot Read(string gamePath, LoaderDescriptor? descriptor)
    {
        if (descriptor is null) return GameConfigSnapshot.Unknown;

        var path = ConfigPath(gamePath, descriptor);
        if (path is null || !File.Exists(path)) return GameConfigSnapshot.Unknown;

        try
        {
            var root = Load(path);
            var values = new GameModOverrides
            {
                TargetLanguage = Text(root, null, TargetLanguageKey),
                // 🔴 Read back the way it is written: "captures only" is no backend PLUS the capture
                // flag (see the writer below). Reading the backend alone turned a game set to
                // captures only back into "Community translations only" on the next Apply
                // (2026-09-28).
                TranslationBackend = BackendOf(root),
                // Read as the mod will read it — respelled (Endpoints.Canonical, spec/config) — so a
                // game still carrying "localhost" is not shown as disagreeing with 127.0.0.1.
                AiUrl = Endpoints.Canonical(Text(root, null, "ai_url")),
                AiModel = Text(root, null, "ai_model"),

                // "auto" is the mod's word for "nobody said": read as no answer, never as a language.
                SourceLanguage = Text(root, null, SourceLanguageKey) is { } source
                                 && !source.Equals("auto", StringComparison.OrdinalIgnoreCase)
                    ? source
                    : null,
                StrictSourceLanguage = Flag(root, null, StrictSourceKey),

                // Only the shortcuts the game HAS: the mod writes "" for each one it leaves empty,
                // and "none" is not a value to show as this game's own.
                Shortcuts = ShortcutsIn(root),

                // Read into the CLEAR fields, then handed straight back to ProtectSecrets when
                // something is stored. The stored halves stay empty on purpose: what a game holds
                // is encrypted for this machine already, and copying one ciphertext into another
                // file would be a second copy of a secret nobody asked us to keep.
                AiApiKey = Secret(root, "ai_api_key"),
                GoogleApiKey = Secret(root, "google_api_key"),
                DeeplApiKey = Secret(root, "deepl_api_key"),
                DeeplUseFree = Flag(root, null, "deepl_use_free"),
                // in their written form (ModAiTuning): « 0.0 » in the file and « 0 » in an answer are one value
                AiTemperature = Number(root, ModAiTuning.TemperatureKey) is { } t ? ModAiTuning.Warmth(t) : null,
                AiTemperatureRepair = Number(root, ModAiTuning.RepairTemperatureKey) is { } tr ? ModAiTuning.Warmth(tr) : null,
                AiTemperatureRetranslate = Number(root, ModAiTuning.RetranslateTemperatureKey) is { } tt ? ModAiTuning.Warmth(tt) : null,
                AiSeed = SeedIn(root, ModAiTuning.SeedKey),
                AiSeedRepair = SeedIn(root, ModAiTuning.RepairSeedKey),
                AiSeedRetranslate = SeedIn(root, ModAiTuning.RetranslateSeedKey),
                AiMaxAttempts = Whole(root, ModAiTuning.AttemptsKey) is { } n ? ModAiTuning.Count(n) : null,
                ModOnlineMode = Flag(root, null, "online_mode"),
                TranslateModUi = Flag(root, null, TranslateModUiKey),
                AutoDownload = Flag(root, "sync", "auto_download"),
                NotifyUpdates = Flag(root, "sync", "notify_updates"),
                CheckModUpdates = Flag(root, "sync", "check_mod_updates"),
                MergeStrategy = Text(root, "sync", "merge_strategy"),
                NotificationsEnabled = Flag(root, "sync", "notifications_enabled"),
                NotificationPosition = Text(root, "sync", "notification_position"),

                // ⚠ The channel is not stored in a game; what IS stored is what the mod announces
                // from inside it, which Intended derives from the channel. Read back the same way
                // round, and absent stays absent: reading "no pre-release notices" as "stable"
                // would invent an answer for every game written before this key existed.
                Channel = Flag(root, "sync", "notify_prereleases") switch
                {
                    true => "beta",
                    false => "stable",
                    null => null,
                },
            };

            // ⚠ The hotkey and enable_ai are carried BESIDE the settings, never among them — see
            // GameConfigSnapshot.InGameHotkey. They are measurements taken inside the game, not
            // values this tool may be told to write.
            //
            // ⚠ enable_ai is WRITTEN from GamePreference.StartTranslation and, until now, never
            // read back. That is fine for writing and wrong for describing: somebody who switches
            // translation off inside the mod leaves our stored preference saying it is on, and
            // anything reporting from that preference states the opposite of what the game does.
            return new GameConfigSnapshot(
                true,
                Flag(root, null, "first_run_completed") == true,
                Text(root, null, HotkeyKey),
                values,
                Flag(root, null, AutoTranslateKey),
                Flag(root, null, TranslationsShownKey));
        }
        catch (Exception ex) when (Reading.Failed(ex))
        {
            ConfigReadFailed(ex, path);
            return GameConfigSnapshot.Unknown;
        }
    }

    /// <summary>
    /// How this game's mod asks a backend for a line — what the browser editor's Retranslate is
    /// answered with while the game is closed.
    ///
    /// ⚠ Read here rather than beside the editor because this class is the ONE reader of a game's
    /// config.json; a second parser would be a second opinion about what the file says.
    ///
    /// ⚠ Never throws, like <see cref="Read"/>: a config that cannot be read comes back as
    /// <see cref="GameAiSettings.Unknown"/> — translation off, so the button is simply not offered.
    /// </summary>
    public static GameAiSettings ReadAi(string gamePath, LoaderDescriptor? descriptor)
    {
        if (descriptor is null) return GameAiSettings.Unknown;

        var path = ConfigPath(gamePath, descriptor);
        if (path is null || !File.Exists(path)) return GameAiSettings.Unknown;

        try
        {
            var root = Load(path);
            var fallback = GameAiSettings.Unknown;

            return new GameAiSettings(
                EnableAi: Flag(root, null, "enable_ai") ?? fallback.EnableAi,
                Backend: Text(root, null, "translation_backend") ?? fallback.Backend,
                // Respelled as the mod respells it: one spelling of local (Endpoints.Canonical).
                AiUrl: Endpoints.Canonical(Text(root, null, "ai_url") ?? fallback.AiUrl),
                AiModel: Text(root, null, "ai_model") ?? fallback.AiModel,
                AiApiKey: Secret(root, "ai_api_key"),
                GoogleApiKey: Secret(root, "google_api_key"),
                DeeplApiKey: Secret(root, "deepl_api_key"),
                DeeplUseFree: Flag(root, null, "deepl_use_free") ?? fallback.DeeplUseFree,
                AttemptsAllowed: LineTranslation.ClampAttempts(Whole(root, "ai_max_attempts") ?? fallback.AttemptsAllowed),
                TemperatureNormal: LineTranslation.ClampTemperature(Number(root, "ai_temperature") ?? fallback.TemperatureNormal),
                TemperatureRepair: LineTranslation.ClampTemperature(Number(root, "ai_temperature_repair") ?? fallback.TemperatureRepair),
                TemperatureRetranslate: LineTranslation.ClampTemperature(Number(root, "ai_temperature_retranslate") ?? fallback.TemperatureRetranslate),
                SeedRetranslate: Whole(root, "ai_seed_retranslate"),
                GameContext: Text(root, null, GameContextKey),
                StrictSourceLanguage: Flag(root, null, StrictSourceKey) ?? fallback.StrictSourceLanguage);
        }
        catch (Exception ex) when (Reading.Failed(ex))
        {
            ConfigReadFailed(ex, path);
            return GameAiSettings.Unknown;
        }
    }

    /// <summary>The mod's optional shortcuts this game has set, or null when it has none.</summary>
    private static Dictionary<string, string>? ShortcutsIn(JsonObject root)
    {
        Dictionary<string, string>? found = null;

        foreach (var shortcut in ModShortcuts.All)
        {
            if (Text(root, null, shortcut.Key) is not { } key) continue;
            (found ??= new Dictionary<string, string>(StringComparer.Ordinal))[shortcut.Key] = key;
        }

        return found;
    }

    /// <summary>A number under a top-level key, or null when it is absent or is something else.</summary>
    private static double? Number(JsonObject root, string key) =>
        At(root, null, key) is { } node && node.GetValueKind() == JsonValueKind.Number
            ? node.GetValue<JsonElement>().GetDouble()
            : null;

    /// <summary>A seed as an answer: its number, "" when the key says null (the mod's « no seed »), null when the key is absent or holds something else.</summary>
    private static string? SeedIn(JsonObject root, string key) =>
        !root.ContainsKey(key) ? null : root[key] is null ? "" : Whole(root, key) is { } seed ? ModAiTuning.SeedText(seed) : null;

    /// <summary>A whole number under a top-level key, or null when it is absent, fractional or out of range.</summary>
    private static int? Whole(JsonObject root, string key) =>
        At(root, null, key) is { } node && node.GetValueKind() == JsonValueKind.Number
            && node.GetValue<JsonElement>().TryGetInt32(out var value)
            ? value
            : null;

    /// <summary>A string under a key, or null when the game says nothing usable there.</summary>
    private static string? Text(JsonObject root, string? parent, string key)
    {
        var node = At(root, parent, key);
        if (node is null || node.GetValueKind() != JsonValueKind.String) return null;

        var text = node.GetValue<string>();
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    /// <summary>A true/false under a key, or null when it is absent or is something else.</summary>
    private static bool? Flag(JsonObject root, string? parent, string key) =>
        At(root, parent, key)?.GetValueKind() switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null,
        };

    /// <summary>
    /// A secret in clear, or null when there is none — or when it was sealed for another machine.
    ///
    /// That last case is deliberate and it is why this cannot simply carry the stored form across:
    /// a key that cannot be read here must come back as "no key", not as ciphertext we would then
    /// hand to a provider.
    /// </summary>
    private static string? Secret(JsonObject root, string key)
    {
        var stored = Text(root, null, key);
        return stored is null ? null : Secrets.Unprotect(stored);
    }

    /// <summary>
    /// A secret as the game's mod will read it.
    ///
    /// 🔴 **Off Windows, a Windows build runs through Wine** (Proton, Lutris, Heroic), and the mod
    /// inside it seals and reads secrets with the identity Wine gives it — steamuser, C:\users\…,
    /// Windows — never this machine's. Sealed here, a key was unreadable there, and the mod clears a
    /// key it cannot read: every key set from this tool for a Proton game was erased at the game's
    /// first start (audit of 2026-09-28, analyse/audit-os-2026-09-28.md). So such a game gets it
    /// in the clear, which the mod accepts — as it accepts the clear values older versions left —
    /// and seals with its own identity at its next start. Clear for that moment only: the at-rest
    /// sealing is obfuscation, not a boundary (Secrets' own threat model).
    /// </summary>
    public static string SealForTheGame(string gamePath, string secret) =>
        SharesThisMachinesIdentity(gamePath, OperatingSystem.IsWindows()) ? Secrets.Protect(secret)! : secret;

    /// <summary>Whether the mod in this game shares this machine's identity: always on a Windows
    /// host, and elsewhere only for a native build.</summary>
    public static bool SharesThisMachinesIdentity(string gamePath, bool windowsHost) =>
        windowsHost || !UnityGameProbe.IsWindowsBuild(gamePath);

    private static JsonNode? At(JsonObject root, string? parent, string key) =>
        parent is null ? root[key] : (root[parent] as JsonObject)?[key];

    /// <summary>
    /// One key this tool owns, and the value it would give it.
    ///
    /// <paramref name="Value"/> holds a bool, a string, or null to mean "remove this key".
    /// Secrets are held here in CLEAR and protected on the way to disk — one place where the
    /// plaintext can reach a file, and it does not.
    /// </summary>
    /// <param name="OnlyIfAbsent">
    /// Write this key when the game has none, and leave it alone otherwise — for the settings a
    /// game may legitimately know better than we do. Such a key is also never reported as a
    /// difference: we are not offering to change it, so listing it would be an offer we do not make.
    /// </param>
    /// <param name="AskedSeparately">
    /// This key carries its OWN answer, rendered on its own line — a checkbox beside the values,
    /// rather than being accepted with the block.
    ///
    /// ⚠ **This used to mean "keep it out of <see cref="Compare"/> entirely", and that was wrong
    /// twice over.** It hid the hotkey from the list whatever the box said — so a screen claiming
    /// to list what differs never mentioned the one setting somebody was being asked to decide —
    /// and it forced that screen to render the same fact in a shape of its own, which looked
    /// nothing like the differences it sat next to. The line is now in the list like any other; it
    /// simply carries its own answer, and says so through <see cref="ConfigDifference.Writes"/>.
    ///
    /// ⚠ Still not the same statement as OnlyIfAbsent. That one means "we are not offering to
    /// change this"; this one means "the offer is attached to this very line".
    /// </param>
    /// <param name="AnsweredOnTheCard">
    /// This key already has a control of its own on the game's card, with its own Apply.
    ///
    /// 🔴 **Written as always, and never LISTED as a difference.** "Use Mod defaults in this game"
    /// answers exactly one question — what would applying Mod defaults change here — and these two
    /// do not come from Mod defaults at all: they are per-game answers with their own switch a few
    /// lines above. Listing them counted the same decision twice, and offered to settle with one
    /// button something the reader had just settled with another.
    ///
    /// ⚠ The opposite of <see cref="AskedSeparately"/>, which means "the offer IS this line".
    /// Here the offer is elsewhere, so the line has nothing to add.
    /// </param>
    /// <param name="FillsEmpty">
    /// Write this key only when the game has no value for it — absent OR empty — and leave a value
    /// alone otherwise. OnlyIfAbsent's rule for the keys the mod serialises as "" when unset (the
    /// optional shortcuts): for those, a present key says nothing, only a non-empty one does.
    /// </param>
    private readonly record struct Intent(
        string? Parent,
        string Key,
        object? Value,
        string? Label,
        bool Secret = false,
        string? Note = null,
        bool OnlyIfAbsent = false,
        bool AskedSeparately = false,
        bool AnsweredOnTheCard = false,
        bool FillsEmpty = false);

    /// <summary>Whether the game already holds a non-empty text under this intent's key.</summary>
    private static bool HoldsText(JsonObject root, Intent intent) =>
        Existing(root, intent) is { } node
        && node.GetValueKind() == JsonValueKind.String
        && !string.IsNullOrEmpty(node.GetValue<string>());

    /// <summary>
    /// Everything we would write, and nothing else.
    ///
    /// Conditional by design: a key absent from this list is a key we do not own in that
    /// situation, so it is neither written nor compared. An AI server address means nothing to a
    /// game set to DeepL, and comparing it would report a difference about a setting that has no
    /// effect there.
    /// </summary>
    private static List<Intent> Intended(InstallerSettings settings, GamePreference? perGame,
                                         string targetLanguage, bool skipWizard,
                                         out bool wizardSkipped, ModUiPlan modUi = default)
    {
        var intents = new List<Intent>();

        // Whether this game translates UGT Mod's interface — overridable per game like the rest.
        //
        // · Applying Mod defaults writes Mod defaults' switch, replacing the game's, when Mod
        //   defaults holds a file for this game's language: the switch travels with the file and
        //   says nothing without it.
        // · Otherwise an answer given for this game is written as given, file or not.
        // · Otherwise it is filled beside a file placed in a game that had none, and only where the
        //   game has no answer — the mod's null ("let the file decide") reads as absent.
        if (modUi.Mode == ModUiWrite.Replace)
        {
            if (modUi.FileFits)
                intents.Add(new Intent(null, TranslateModUiKey, settings.TranslateModUi, TranslateModUiLabel));
        }
        else if (perGame?.Mod?.TranslateModUi is { } own)
        {
            intents.Add(new Intent(null, TranslateModUiKey, own, TranslateModUiLabel));
        }
        else if (modUi.Placement != ModUiPlacement.None)
        {
            intents.Add(new Intent(null, TranslateModUiKey, settings.TranslateModUi, TranslateModUiLabel,
                OnlyIfAbsent: true));
        }

        // ⚠ The mod stores a language NAME here, never an ISO code: GetSystemLanguageName
        // returns "French", its dropdown lists names, and GetTargetLanguage hands the value
        // straight to the API as ?lang= and to the AI prompt as "translate to ...".
        //
        // Writing "fr" produced a game that searched the catalogue for a language nobody
        // publishes under and asked a model to "translate to fr". The tool keeps ISO codes
        // internally — they are what a system reports and what makes a picker sane — and
        // converts on the way out.
        //
        // ⚠ And it is NEVER "auto" — see GameLanguages, which decides this pair. The tool knows
        // the answer at the moment it writes; leaving the mod to resolve it at launch made the
        // same install mean different things on different machines.
        // 🔴 **Answered on the card, and never overwritten** (2026-09-05). The language has a
        // control of its own with its own Apply — MainWindow.LanguageDecision — so it is not one of
        // the things "Use Mod defaults in this game" settles, exactly as enable_ai and the hotkey
        // are not.
        //
        // Listing it counted a decision the reader had just taken with another button, and writing
        // it put somebody's default back over the language they had chosen for THIS game: apply a
        // Swedish target from the card, and the one-click beside it offered to undo it, reporting
        // "1 change" that no screen could name.
        //
        // ⚠ Still written on a game that names none — a fresh configuration has to be given a
        // language, and the value is GameLanguages.TargetFor's, which already knows to follow a
        // translation in place rather than a preference.
        intents.Add(new Intent(null, TargetLanguageKey, targetLanguage, "language",
            OnlyIfAbsent: true,
            AnsweredOnTheCard: true));

        // ⚠ source_language is NEVER composed from settings — see GameLanguages. We cannot read
        // what language a game's own text is in, and writing a guess is an instruction to the
        // model, not a label: with strict_source_language it makes the model skip every line it
        // judges to be in another language, and a skipped line is cached "S", which the merge
        // treats as immutable. One wrong guess retires those lines for good.
        //
        // ⚠ **This refusal is about GUESSES, not about the key** (2026-09-05, widened 2026-09-25).
        // Two writers state it instead of guessing: taking a published translation (the pair its
        // author stated, MainWindow.AlignGameLanguage), and a person DECLARING it for this one game
        // on its own brick (GameModOverrides.SourceLanguage). The second is written here, from
        // perGame only — never from `settings`, which is Mod defaults — so that a game set up by the
        // one-click can start with strict source armed instead of learning it after the first
        // lines in another language were translated. AnsweredOnTheCard: it is not a difference
        // with Mod defaults, which has no such setting.
        if (perGame?.Mod?.SourceLanguage is { Length: > 0 } declared)
        {
            intents.Add(new Intent(null, SourceLanguageKey, Languages.NameOf(declared) ?? declared,
                "source language", AnsweredOnTheCard: true));
        }

        if (perGame?.Mod?.StrictSourceLanguage is { } strict)
        {
            intents.Add(new Intent(null, StrictSourceKey, strict,
                strict ? "strict source language on" : "strict source language off",
                AnsweredOnTheCard: true));
        }

        // 🔴 **"capture" is OURS, and the mod must never see it.** The mod knows llm, google, deepl
        // and none; an unknown value falls through every branch it has, including the migration
        // that repairs `enable_ai` on a backend of "none". What "captures only" means in the game
        // is written on the two lines below: no backend, and the capture worker kept running.
        var capturesOnly = settings.TranslationBackend == "capture";

        intents.Add(new Intent(null, "translation_backend",
                               capturesOnly ? "none" : settings.TranslationBackend,
                               "translation backend"));

        // ⚠ Written either way, exactly like enable_ai beneath it: leaving it set from a previous
        // answer would have a game keep collecting under a setup that no longer asks it to, and
        // clearing it by omission would silently drop the one thing "captures only" is.
        intents.Add(new Intent(null, "capture_keys_only", capturesOnly,
            capturesOnly ? "capturing the text without translating it"
                         : "no capture-only mode",
            AnsweredOnTheCard: true));

        // ⚠ Written for EVERY backend, not just the AI one.
        //
        // In the mod, translation_backend says which service and enable_ai says whether it runs —
        // two questions the mod itself used to fold into one, which is why this only ever wrote
        // the flag alongside an AI setup. A Google or DeepL setup written without it left the game
        // with a backend and no answer about whether to use it.
        //
        // Named in the report either way: "we switched auto-translation off in your game" is
        // precisely the sentence somebody needs to have read before they wonder why nothing is
        // being translated.
        // 🔴 **"Captures only" settles this on its own, whatever else was answered.** The whole
        // point of that choice is a game that collects its text and translates none of it, so
        // leaving enable_ai to a flag set while another backend was selected would write a setup
        // contradicting the one thing somebody asked for. It is the only backend that decides this
        // rather than merely being told about it.
        //
        // 🔴 **And so does "none" (Community translations only), for a reason of the mod's own.**
        // The mod reads `enable_ai: true` beside `translation_backend: none` as a file older than
        // the backend choice and rewrites it to `llm` at load (spec/config, x-migrations). Writing
        // the per-game "none" beside Mod defaults' `enable_ai: true` therefore produced a game that
        // started its AI — and loaded a model on the server — right after being told not to.
        var startsTranslating = settings.TranslationBackend is "capture" or "none"
            ? false
            : perGame?.StartTranslation ?? settings.EnableAi;
        intents.Add(new Intent(null, AutoTranslateKey, startsTranslating,
            startsTranslating ? "auto-translation on" : "auto-translation off",
            AnsweredOnTheCard: true));

        // Only when this game has one, and never cleared by omission: a description written inside
        // the game, in the mod's own options, must survive an install from here.
        if (perGame?.GameContext is { } context)
            intents.Add(new Intent(null, GameContextKey, context, "what this game is about",
                                   AnsweredOnTheCard: true));

        // ⚠ Three conditions, and each one closed a real way of locking somebody out of the panel.
        //
        // 1. ASKED PER GAME (GamePreference.ReplaceHotkey), never globally. A hotkey belongs to one
        //    GAME: the mod captures it against the real keyboard there, which is the only
        //    measurement that exists. This tool only ever holds a global preference, and it cannot
        //    know what a given game already uses — so the question can only be answered on that
        //    game's card, next to both values. It used to be a single box on the defaults screen,
        //    which asked somebody to decide for every game at once, out of sight of every one of
        //    them, and showed nothing afterwards.
        // 2. UNIVERSAL ONLY. What a KeyCode designates depends on a per-project Unity setting
        //    ("Use Physical Keys") that no runtime API reports — so a key that prints a character
        //    means different things in different games. Six of the thirteen test games disagreed
        //    with the other five about the very same physical key.
        // 3. PARSEABLE at all, as before.
        //
        // Get it wrong and the mod says nothing: the panel simply stops opening, in a game where it
        // used to, and the settings screen that could fix it is the one behind that key.
        // See analyse/hotkey-keycode-divergence.md.
        // 🔴 **WHICH key reaches a game is decided HERE, once, and nowhere else.** Three things can
        // answer it and they have a strict order — a fallback chain spread over a resolver and a
        // screen is how the question ends up answered twice, differently.
        //
        //   1. the box ticked  → the key from Mod defaults, replacing what the game has;
        //   2. a key set for THIS game → that one (it is an explicit act about this very game);
        //   3. otherwise → the game keeps its own, and gets Mod defaults' key only if it has none.
        //
        // ⚠ Only universal keys ever travel from here, whichever of the three it is. What a Unity
        // KeyCode designates depends on a per-project setting no runtime API reports, so a key that
        // prints a character means different things in different games — six of thirteen test games
        // disagreed with the other five about the same physical key. Get it wrong and the mod says
        // nothing: its panel simply stops opening, in a game where it used to, and the screen that
        // could fix it is the one behind that key. See analyse/hotkey-keycode-divergence.md.
        var chosenKey = (perGame?.ReplaceHotkey ?? false)
            ? settings.SettingsHotkey
            : perGame?.Mod?.SettingsHotkey ?? settings.SettingsHotkey;

        if (BindableKeys.IsUniversal(chosenKey) && BindableKeys.IsValid(chosenKey))
        {
            // Whether it overwrites a key the game already carries, or only fills an empty slot.
            var replaces = (perGame?.ReplaceHotkey ?? false)
                           || perGame?.Mod?.SettingsHotkey is not null;

            // ⚠ Unticked does NOT mean "never write it": a game that has no hotkey yet has nothing
            // to overwrite, and skipping it there would leave the mod on its own default while
            // first_run_completed claims the question was answered — AnswersTheWizard counts this
            // setting among the answers. So: always on a fresh config, only on demand afterwards.
            intents.Add(new Intent(null, HotkeyKey, chosenKey, "in-game hotkey",
                Note: "set in the game. Applying replaces it",
                OnlyIfAbsent: !replaces,
                AskedSeparately: true));
        }

        // The mod's optional shortcuts (user's decision, 2026-09-25): one decided for THIS game wins
        // and replaces what the game holds; otherwise Mod defaults FILL an empty one and never
        // replace a shortcut the game already has. Only keys that travel (ModShortcuts.MayTravel,
        // the panel key's limit) ever leave from here.
        foreach (var shortcut in ModShortcuts.All)
        {
            var label = $"shortcut: {shortcut.Label}";

            if (perGame?.Mod?.Shortcuts is { } own && own.TryGetValue(shortcut.Key, out var mine))
            {
                // Answered by the game's own settings form, with its own Apply — not a difference
                // with Mod defaults.
                if (ModShortcuts.MayTravel(mine))
                    intents.Add(new Intent(null, shortcut.Key, mine ?? "", label, AnsweredOnTheCard: true));
                continue;
            }

            if (settings.Shortcuts.TryGetValue(shortcut.Key, out var fallback)
                && !string.IsNullOrEmpty(fallback) && ModShortcuts.MayTravel(fallback))
            {
                intents.Add(new Intent(null, shortcut.Key, fallback, label, FillsEmpty: true));
            }
        }

        // The mod's own setting, not this tool's. Someone who installed everything from here,
        // translation included, has what they need before the game starts and may not want the mod
        // reaching the network while they play.
        intents.Add(new Intent(null, "online_mode", settings.ModOnlineMode, "community features in game"));

        if (settings.TranslationBackend == "llm")
        {
            // Written in the one spelling whatever was typed — the host only; the port and the
            // path somebody chose are theirs (Endpoints.Canonical).
            intents.Add(new Intent(null, "ai_url", Endpoints.Canonical(settings.AiUrl), "AI server"));
            intents.Add(new Intent(null, "ai_model", settings.AiModel, "AI model"));

            // how a line is asked (ModAiTuning): numbers written as numbers, a seed of none as no key — the mod reads both as its default
            var tuning = settings.AiTuning;
            intents.Add(new Intent(null, ModAiTuning.TemperatureKey, LineTranslation.ClampTemperature(tuning.Temperature), "AI temperature"));
            intents.Add(new Intent(null, ModAiTuning.RepairTemperatureKey, LineTranslation.ClampTemperature(tuning.RepairTemperature), "AI repair temperature"));
            intents.Add(new Intent(null, ModAiTuning.RetranslateTemperatureKey, LineTranslation.ClampTemperature(tuning.RetranslateTemperature), "AI retranslate temperature"));
            intents.Add(new Intent(null, ModAiTuning.SeedKey, tuning.Seed, "AI seed"));
            intents.Add(new Intent(null, ModAiTuning.RepairSeedKey, tuning.RepairSeed, "AI repair seed"));
            intents.Add(new Intent(null, ModAiTuning.RetranslateSeedKey, tuning.RetranslateSeed, "AI retranslate seed"));
            intents.Add(new Intent(null, ModAiTuning.AttemptsKey, LineTranslation.ClampAttempts(tuning.Attempts), "AI requests per line"));

            // Encrypted with the same scheme, the same constants and the same machine identity as
            // the mod's own TokenProtection — that mirror exists exactly so this line can work.
            if (!string.IsNullOrWhiteSpace(settings.AiApiKey))
                intents.Add(new Intent(null, "ai_api_key", settings.AiApiKey, "API key", Secret: true));
        }
        else if (settings.TranslationBackend == "google")
        {
            // Without the key the backend is written but cannot translate a line, and the failure
            // appears in the game with nothing to explain it.
            if (!string.IsNullOrWhiteSpace(settings.GoogleApiKey))
                intents.Add(new Intent(null, "google_api_key", settings.GoogleApiKey, "Google key", Secret: true));
        }
        else if (settings.TranslationBackend == "deepl")
        {
            if (!string.IsNullOrWhiteSpace(settings.DeeplApiKey))
                intents.Add(new Intent(null, "deepl_api_key", settings.DeeplApiKey, "DeepL key", Secret: true));

            // Free and paid DeepL are different hosts; guessing wrong fails every request.
            intents.Add(new Intent(null, "deepl_use_free", settings.DeeplUseFree, "DeepL plan"));
        }

        // Carried across only when asked to. It usually IS the same network on both sides, which is
        // why the box is ticked by default — but it is a decision, and a game that never needed a
        // proxy should not inherit one because the installer did.
        if (settings.ProxyInGames && settings.ProxyMode != "default")
        {
            intents.Add(new Intent(null, "proxy_mode", settings.ProxyMode, "proxy"));
            intents.Add(new Intent(null, "proxy_url", settings.ProxyUrl, null));
            intents.Add(new Intent(null, "proxy_username", settings.ProxyUsername, null));
            intents.Add(new Intent(null, "proxy_bypass_local", settings.ProxyBypassLocal, null));

            if (!string.IsNullOrWhiteSpace(settings.ProxyPassword))
                intents.Add(new Intent(null, "proxy_password", settings.ProxyPassword, null, Secret: true));
        }

        // The channel picked here decides which plugin build is installed; the mod has its own
        // switch for which releases it announces. Leaving them apart meant choosing beta and still
        // being told only about stable ones.
        if (settings.Channel == "beta")
            intents.Add(new Intent("sync", "notify_prereleases", true, "beta update notices"));

        // All inside the mod's own "sync" block, set one key at a time so everything else it holds
        // — ignored_uuids, last_seen_mod_version, per-game state — survives untouched.
        intents.Add(new Intent("sync", "auto_download", settings.AutoDownload, null));
        intents.Add(new Intent("sync", "notify_updates", settings.NotifyUpdates, null));
        intents.Add(new Intent("sync", "check_mod_updates", settings.CheckModUpdates, null));
        intents.Add(new Intent("sync", "merge_strategy", settings.MergeStrategy, "update preferences"));
        intents.Add(new Intent("sync", "notifications_enabled", settings.NotificationsEnabled, null));
        intents.Add(new Intent("sync", "notification_position", settings.NotificationPosition, "notifications"));

        // 🔴 **The latch opens as well as it shuts** (2026-09-05). Until now it was only ever set to
        // true, so "let the mod ask" could be chosen on a fresh game and never again: the only way
        // back was a button of its own, acting the moment it was pressed. That made one idea — the
        // game asks its own questions — a radio before the first setup and an immediate act after
        // it, which is two shapes for one answer.
        //
        // ⚠ Removing the key, not writing false: that is how the mod reads "never answered", and
        // false would be a claim of its own.
        if (perGame?.LetWizardAsk == true)
        {
            intents.Add(new Intent(null, "first_run_completed", null, "first-run setup"));
            wizardSkipped = false;
            return intents;
        }

        wizardSkipped = skipWizard && settings.AnswersTheWizard;
        if (wizardSkipped)
            intents.Add(new Intent(null, "first_run_completed", true, "first-run wizard skipped"));

        return intents;
    }

    /// <summary>
    /// Applies the settings to one game.
    ///
    /// <paramref name="skipWizard"/> only takes effect when the settings answer every question the
    /// mod's first-run wizard asks. Writing first_run_completed on a partial configuration would
    /// leave someone with a mod set to the wrong language and no screen on which to notice it —
    /// the wizard is the safety net, and we only remove it once we have genuinely replaced it.
    /// </summary>
    /// <param name="perGame">
    /// What was decided for this game in particular, which wins over the defaults wherever it
    /// says anything. Null means nothing was decided here and the defaults stand alone.
    /// </param>
    /// <param name="targetLanguage">
    /// The language this game is to be set to, decided by <see cref="GameLanguages.TargetFor"/>.
    /// Passed in rather than derived here, because deciding it needs what is published for this
    /// game — which this class has no business knowing about — and because the same decision has
    /// to be made identically by the screen that only shows it.
    /// </param>
    /// <param name="modUi">
    /// Whether this act applies Mod defaults (<see cref="ModUiWrite.Replace"/>) or this game's own
    /// settings — see <see cref="ModUiWrite"/>. Fill unless the caller says it applies Mod defaults.
    /// </param>
    public ConfigWriteResult Apply(string gamePath, LoaderDescriptor descriptor,
                                   InstallerSettings settings, string targetLanguage,
                                   bool skipWizard = true, GamePreference? perGame = null,
                                   ModUiWrite modUi = ModUiWrite.Fill)
    {
        if (GameWrites.WhyNotNow(_platform, gamePath) is { } running)
            return new ConfigWriteResult(false, Array.Empty<string>(), false, running);

        var folder = UserDataInventory.DataFolder(gamePath, descriptor);
        if (folder is null)
            return new ConfigWriteResult(false, Array.Empty<string>(), false,
                UserDataInventory.OutsideGameRefusal);

        var path = Path.Combine(folder, LocalTranslationProbe.ConfigFileName);

        try
        {
            var root = Load(path);
            var applied = new List<string>();

            var plan = PlanModUi(folder, root, settings, perGame, targetLanguage, modUi);

            var intents = Intended(settings, perGame, targetLanguage, skipWizard, out var wizardSkipped, plan);

            foreach (var intent in intents)
            {
                // Left exactly as the game has it — see Intent.OnlyIfAbsent and FillsEmpty.
                if (intent.OnlyIfAbsent && Existing(root, intent) is not null) continue;
                if (intent.FillsEmpty && HoldsText(root, intent)) continue;

                var value = intent.Secret && intent.Value is string secret
                    ? SealForTheGame(gamePath, secret)
                    : intent.Value;

                if (intent.Parent is null) Set(root, applied, intent.Key, value, intent.Label);
                else SetNested(root, applied, intent.Parent, intent.Key, value, intent.Label);
            }

            Directory.CreateDirectory(folder);

            // Written beside the target then moved into place. A config half-written by a crash or
            // a full disk is worse than no config at all: the mod would fall back to defaults and
            // the player would lose settings they had spent time on.
            var temp = path + ".tmp";
            File.WriteAllText(temp, root.ToJsonString(WriteOptions), new UTF8Encoding(false));
            File.Move(temp, path, overwrite: true);

            // After the config, so a failure here never leaves the settings half written.
            if (plan.Placement != ModUiPlacement.None
                && _modUi!.PlaceInto(folder, targetLanguage, replace: plan.Placement == ModUiPlacement.Replace))
                applied.Add(ModUiFileLabel);

            return new ConfigWriteResult(true, applied, wizardSkipped, null);
        }
        catch (Exception ex)
        {
            return new ConfigWriteResult(false, Array.Empty<string>(), false,
                $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>
    /// Points the game's languages at the ones its translation file states, when they disagree —
    /// after an act that put a different file in place without choosing a language (a backup
    /// restored).
    ///
    /// 🔴 **The mod's own rule, applied at the moment this tool writes the file.** The mod settles
    /// it at load — "the translation decides: the setting follows it" (LanguageState.SettleFromFile)
    /// — so the game would have come right at its next launch. This window reads the config in
    /// between, and restoring a French backup over a game taken to English left every Play mark on
    /// English (2026-09-25).
    ///
    /// ⚠ Only where the file STATES a language. A file that states none says nothing to follow,
    /// and inventing one is the mod's call too, not this tool's.
    /// </summary>
    /// <returns>The labels of what was written; empty when nothing had to move.</returns>
    public IReadOnlyList<string> FollowTheTranslation(string gamePath, LoaderDescriptor descriptor)
    {
        if (LocalTranslationProbe.Read(gamePath, descriptor) is not { EntryCount: > 0 } file)
            return Array.Empty<string>();

        var configured = LocalTranslationProbe.ReadLanguages(gamePath, descriptor);
        var written = new List<string>();

        if (Languages.IsSettled(file.TargetLanguage) && Languages.Disagree(file.TargetLanguage, configured.Target)
            && ApplyOne(gamePath, descriptor, TargetLanguageKey, file.TargetLanguage, "language").Written)
        {
            written.Add("language");
        }

        if (Languages.IsSettled(file.SourceLanguage) && Languages.Disagree(file.SourceLanguage, configured.Source)
            && ApplyOne(gamePath, descriptor, SourceLanguageKey, file.SourceLanguage, "source language").Written)
        {
            written.Add("source language");
        }

        return written;
    }

    /// <summary>
    /// Writes ONE key we own, leaving every other setting in the file exactly as the game has it.
    ///
    /// ⚠ Exists for the settings that belong to the GAME rather than to the defaults — what a game
    /// is about, first of all. Sending those through <see cref="Apply"/> would write the language,
    /// the backend and the update preferences in the same breath, which is not what a button that
    /// saves one sentence may do. It also has to work while "use my mod defaults here" is off:
    /// that switch governs the defaults, and this value was never one of them.
    ///
    /// Null removes the key — that is how "I emptied the box" reaches the file. A string or a
    /// bool, as the key holds (the translation switch is a bool).
    /// </summary>
    public ConfigWriteResult ApplyOne(string gamePath, LoaderDescriptor descriptor,
                                      string key, object? value, string label)
    {
        if (GameWrites.WhyNotNow(_platform, gamePath) is { } running)
            return new ConfigWriteResult(false, Array.Empty<string>(), false, running);

        var folder = UserDataInventory.DataFolder(gamePath, descriptor);
        if (folder is null)
            return new ConfigWriteResult(false, Array.Empty<string>(), false,
                UserDataInventory.OutsideGameRefusal);

        var path = Path.Combine(folder, LocalTranslationProbe.ConfigFileName);

        try
        {
            var root = Load(path);
            var applied = new List<string>();

            Set(root, applied, key, value, label);

            Directory.CreateDirectory(folder);

            // Same write-beside-then-move as Apply: a config half-written by a crash is worse than
            // no config at all.
            var temp = path + ".tmp";
            File.WriteAllText(temp, root.ToJsonString(WriteOptions), new UTF8Encoding(false));
            File.Move(temp, path, overwrite: true);

            return new ConfigWriteResult(true, applied, false, null);
        }
        catch (Exception ex)
        {
            return new ConfigWriteResult(false, Array.Empty<string>(), false,
                $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>The game the player confirmed for this installation (common GameChoices, spec/config).</summary>
    public const string GameChoiceKey = "game_choice";

    /// <summary>
    /// The game the player confirmed for this installation, or null when none was yet — or when the
    /// value is not one a publication could send (`game_pick`): an unknown source, an id that is
    /// not a number. Never throws, like <see cref="Read"/>.
    ///
    /// ⚠ Never what the mod DETECTED: that is read again at each launch and kept apart, so a
    /// detection never writes over a choice made by hand.
    /// </summary>
    public static GameChoice? ReadGameChoice(string gamePath, LoaderDescriptor? descriptor)
    {
        if (descriptor is null) return null;

        var path = ConfigPath(gamePath, descriptor);
        if (path is null || !File.Exists(path)) return null;
        // Remembered against config.json's stamp (Detection.FileMemo) — read for every game on
        // every redraw; a write here moves the stamp, so what was just chosen is read back.
        return GameChoices.Get(path, GameChoiceIn);
    }

    private static readonly Detection.FileMemo<GameChoice?> GameChoices = new();

    private static GameChoice? GameChoiceIn(string path)
    {
        try
        {
            if (Load(path)[GameChoiceKey] is not JsonObject choice) return null;

            var source = choice["source"]?.GetValue<string>();
            var id = choice["id"]?.GetValue<string>();
            var name = choice["name"]?.GetValue<string>();
            // Display only, absent from a file written before 2026-10-06.
            var otherNames = choice["other_names"] is JsonArray names
                ? names.Select(n => n?.GetValueKind() == System.Text.Json.JsonValueKind.String ? n.GetValue<string>() : null)
                       .Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!).ToList()
                : null;

            return source is "local" or "steam" or "igdb" or "rawg"
                   && !string.IsNullOrEmpty(id) && id.All(char.IsAsciiDigit)
                   && !string.IsNullOrWhiteSpace(name)
                ? new GameChoice(source, id, name, otherNames)
                : null;
        }
        catch (Exception ex) when (Reading.Failed(ex))
        {
            ConfigReadFailed(ex, path);
            return null;
        }
    }

    /// <summary>
    /// Writes the game the player confirmed — and nothing else. Called on the acts that confirm
    /// one: Change, Switch game, a publication (the game picked), taking a translation from the
    /// site when nothing was confirmed yet (GameChoices.Adopt). Never on a move made on the site.
    /// </summary>
    public ConfigWriteResult WriteGameChoice(string gamePath, LoaderDescriptor descriptor, GameChoice choice)
    {
        var written = new JsonObject { ["source"] = choice.Source, ["id"] = choice.Id, ["name"] = choice.Name };

        // The game's names in the other stores — display only, written when known (spec/config).
        if (choice.OtherNames.Count > 0)
            written["other_names"] = new JsonArray(choice.OtherNames.Select(n => (JsonNode?)JsonValue.Create(n)).ToArray());

        return ApplyOne(gamePath, descriptor, GameChoiceKey, written, "game");
    }

    /// <summary>
    /// The key a difference is filed under, spelled as the file has it: "sync.merge_strategy" for
    /// a nested one, the bare name otherwise. One composition, so a screen and this class cannot
    /// disagree about how a nested key is written.
    /// </summary>
    private static string KeyOf(Intent intent) =>
        intent.Parent is null ? intent.Key : $"{intent.Parent}.{intent.Key}";

    /// <summary>What the game holds for this key today, or null when it holds nothing.</summary>
    private static JsonNode? Existing(JsonObject root, Intent intent) =>
        intent.Parent is null
            ? root[intent.Key]
            : (root[intent.Parent] as JsonObject)?[intent.Key];

    /// <summary>
    /// Where this game's configuration differs from what applying the defaults would put there.
    ///
    /// Empty means they agree — or that there is no config at all yet, which is the same silence:
    /// a game the mod has never run in has nothing to disagree about, and announcing every setting
    /// as "different" before the first launch would turn a fresh install into a wall of warnings.
    ///
    /// ⚠ A difference is NOT a fault, and nothing here should be worded as one. Somebody may have
    /// set one game to another language on purpose, or turned its AI off for the evening. This
    /// exists so the screen can offer, not so it can insist.
    /// </summary>
    public IReadOnlyList<ConfigDifference> Compare(string gamePath, LoaderDescriptor descriptor,
                                                   InstallerSettings settings, string targetLanguage,
                                                   GamePreference? perGame = null,
                                                   ModUiWrite modUi = ModUiWrite.Fill)
    {
        var path = ConfigPath(gamePath, descriptor);

        if (path is null || !File.Exists(path)) return Array.Empty<ConfigDifference>();

        JsonObject root;
        try
        {
            root = Load(path);
        }
        catch (Exception ex) when (Reading.Failed(ex))
        {
            // A config we cannot read is reported by the install path, which refuses to touch it.
            // Repeating it here as a list of differences would be a second, less accurate way of
            // saying the same thing — on screen. The journal hears it under the one shared name.
            ConfigReadFailed(ex, path);
            return Array.Empty<ConfigDifference>();
        }

        var differences = new List<ConfigDifference>();

        // The kept interface file, when it would be placed or replace the game's own — a difference
        // like any setting, so the act that writes it counts it, and says so before writing.
        var folder = Path.GetDirectoryName(path)!;
        var plan = PlanModUi(folder, root, settings, perGame, targetLanguage, modUi);

        if (plan.Placement != ModUiPlacement.None)
        {
            var file = _modUi!.Current!;
            var own = plan.Placement == ModUiPlacement.Replace ? ModUiLibrary.InGame(folder) : null;

            differences.Add(new ConfigDifference(ModUi.FileName, ModUiFileLabel,
                own is null ? "none" : $"this game's own file, {Composition.Amount(own.Lines, "line", "lines")}",
                $"{file.Language}, {Composition.Amount(file.Lines, "line", "lines")}",
                own is null ? null : "replaces this game's own file"));
        }

        // ⚠ skipWizard: false. first_run_completed is not a preference, it is a latch — a game
        // that has been through the wizard carries true, and comparing it would report "the
        // first-run wizard differs" on every game somebody has actually played.
        foreach (var intent in Intended(settings, perGame, targetLanguage, skipWizard: false, out _, plan))
        {
            // A key we would only remove has nothing to compare WHEN THE GAME DOES NOT CARRY IT —
            // its absence is already our intent, and reporting it would announce a change to
            // nothing.
            //
            // ⚠ It is a difference when the game does carry it: removing a key somebody's game
            // holds is a change like any other, and the one that reopens the mod's Setup is
            // precisely the one a reader has to see before pressing Apply.
            if (intent.Value is null && Existing(root, intent) is null) continue;

            // Answered by its own control, with its own Apply — see Intent.AnsweredOnTheCard.
            if (intent.AnsweredOnTheCard) continue;

            // Unnamed keys travel with a named one — proxy_url with proxy_mode, auto_download with
            // the update preferences. Reporting them separately would list six differences for one
            // decision, and none of the six in words anybody chose.
            if (intent.Label is null) continue;

            var node = Existing(root, intent);

            // Nothing is being offered about this one while the game already answers it, so there
            // is nothing to report either.
            //
            // ⚠ Except when the line carries its own answer. Then the whole point is to show both
            // values — "replace this game's key?" cannot be answered without them — so it is
            // reported as a difference that does NOT write, rather than not reported at all. That
            // silence is what left the hotkey rendered in a shape of its own, beside a list it
            // belonged in.
            if (intent.OnlyIfAbsent && node is not null && !intent.AskedSeparately) continue;

            // A shortcut the game already has is kept — nothing offered, nothing to report.
            if (intent.FillsEmpty && HoldsText(root, intent)) continue;

            // Absent in the game means the mod is on its default there. That IS a difference worth
            // offering — it is how "your game never learned your hotkey" shows up — but it is
            // worded as absence rather than as a wrong value.
            var inGame = node is null ? null : Read(node, intent.Secret);

            // A number compared as a number, in the written form of an answer: the mod writes « 0.0 », this writes « 0 », one value
            if (node is not null && node.GetValueKind() == JsonValueKind.Number)
            {
                var held = node.GetValue<JsonElement>();
                if (intent.Value is double) inGame = ModAiTuning.Warmth(held.GetDouble());
                else if (intent.Value is int && held.TryGetInt32(out var whole)) inGame = whole.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }

            // An empty shortcut is how the mod writes "none" — shown as not set, like an absent key.
            if (intent.FillsEmpty && string.IsNullOrEmpty(inGame)) inGame = null;

            // Read as the mod reads it: an older "localhost" is respelled at the mod's next load
            // anyway, and offering to "fix" it here would be asking somebody to approve a spelling.
            if (intent.Parent is null && intent.Key == "ai_url") inGame = Endpoints.Canonical(inGame);

            // 🔴 The backend as it is READ, on both sides: "captures only" is written as "none" plus
            // the capture flag, so comparing the raw key saw no difference between community and
            // captures only — and the one-click had nothing to do while the form counted a change
            // (2026-09-28). The flag's own line is answered with the backend, never listed apart.
            var backendLine = intent.Parent is null && intent.Key == "translation_backend";
            if (backendLine) inGame = BackendOf(root);

            // ⚠ "not set" on our side too when the intent is to remove the key — the same words the
            // left-hand side uses for an absent value, so a line reads the same way whichever end
            // of it is empty.
            var ours = backendLine ? settings.TranslationBackend
                     : intent.Value is null ? "not set" : Render(intent.Value, intent.Secret);

            if (inGame is not null && string.Equals(inGame, ours, StringComparison.Ordinal)) continue;

            differences.Add(new ConfigDifference(
                KeyOf(intent), intent.Label, inGame ?? "not set", ours, intent.Note,

                // The one case where a difference is shown and deliberately left alone: this line
                // asks its own question, and the answer today is no.
                Writes: !(intent.OnlyIfAbsent && node is not null)));
        }

        return differences;
    }

    /// <summary>
    /// The translation backend a game holds, in this tool's words: "capture" for no backend with
    /// the capture flag on — the pair GameConfigWriter writes for "captures only", which the mod
    /// has no single word for. One reading for Read and Compare, so the two cannot disagree.
    /// </summary>
    private static string? BackendOf(JsonObject root) =>
        Text(root, null, "translation_backend") is var backend
        && backend == "none" && Flag(root, null, "capture_keys_only") == true
            ? "capture"
            : backend;

    /// <summary>
    /// A stored value as it should be compared: secrets decrypted, everything else as written.
    ///
    /// ⚠ Decrypting is not optional. Every Protect() of the same secret produces a different
    /// ciphertext, so comparing the stored forms would report the key as different every single
    /// time — and offer to rewrite a key that already matches.
    /// </summary>
    private static string Read(JsonNode node, bool secret)
    {
        var raw = node.GetValueKind() switch
        {
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => node.ToString(),
        };

        // A key sealed by the game's own mod under Wine cannot be read from here, and it IS a key:
        // "set", like any other — never "not set", which would offer to overwrite it.
        if (secret && Secrets.IsProtected(raw) && Secrets.Unprotect(raw) is null) return "set";

        return secret ? Render(Secrets.Unprotect(raw), secret: true) : raw;
    }

    /// <summary>
    /// A value in the form the comparison uses — and, for a secret, a form fit to be shown.
    ///
    /// ⚠ A secret never renders as itself. This string can reach a screen, and an API key on a
    /// screen is an API key in a screenshot. "set" against "set" also means two different keys
    /// compare equal, which is deliberate: the alternative is offering to overwrite a working key
    /// on the strength of something nobody can be shown to verify.
    /// </summary>
    private static string Render(object? value, bool secret)
    {
        if (secret) return string.IsNullOrEmpty(value as string) ? "not set" : "set";

        return value switch
        {
            null => "not set",
            bool flag => flag ? "true" : "false",
            string text => text,
            // a number as the file's JSON writes it, whatever this machine's language (« 0,3 » is not a value the file holds)
            double number => ModAiTuning.Warmth(number),
            int whole => whole.ToString(System.Globalization.CultureInfo.InvariantCulture),
            _ => value.ToString() ?? "",
        };
    }

    /// <summary>
    /// The existing file as a tree, or a new one.
    ///
    /// A file we cannot parse is NOT overwritten: it is left exactly where it is and reported.
    /// It may be a config someone hand-edited and broke, and replacing it would destroy the only
    /// copy of settings they still want — including an api_token they would then have to redo.
    ///
    /// 🔴 **A new one carries the current config_version** (<see cref="ConfigVersion"/>). Without it
    /// the mod reads our file as one written before its migrations and runs them over values we
    /// wrote with today's meaning: Mod defaults' « don't translate UGT Mod's interface » became
    /// « let the file decide » at the first launch, and the game then differed from Mod defaults.
    /// An existing file keeps its number — an older one is still the mod's to migrate.
    /// </summary>
    private static JsonObject Load(string path)
    {
        if (!File.Exists(path)) return Fresh();

        var text = File.ReadAllText(path);
        if (string.IsNullOrWhiteSpace(text)) return Fresh();

        var node = JsonNode.Parse(text, documentOptions: new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        });

        return node as JsonObject
            ?? throw new InvalidOperationException(
                "This game's config.json is not a JSON object. It was not changed: open it and "
                + "fix it by hand.");
    }

    /// <summary>A configuration this tool creates — see <see cref="Load"/>.</summary>
    private static JsonObject Fresh() => new() { [ConfigVersion.Key] = ConfigVersion.Current };

    /// <summary>
    /// Sets one key inside a nested object, keeping everything else that object holds.
    ///
    /// The mod's "sync" block carries auto_download, notify_updates, merge_strategy and more. We
    /// only own one of them, so the object is edited in place rather than replaced — assigning a
    /// fresh object would wipe the player's merge strategy to change an update preference, which
    /// is exactly the kind of collateral damage the merge rule exists to prevent.
    /// </summary>
    private static void SetNested(JsonObject root, List<string> applied, string parent, string key,
                                  object? value, string? label)
    {
        if (root[parent] is not JsonObject nested)
        {
            nested = new JsonObject();
            root[parent] = nested;
        }

        nested[key] = value switch
        {
            null => null,
            bool flag => JsonValue.Create(flag),
            string text => JsonValue.Create(text),
            // a number stays a number: the mod reads `ai_temperature` as one, and a string there is no value to it
            double number => JsonValue.Create(number),
            int whole => JsonValue.Create(whole),
            _ => JsonValue.Create(value.ToString()),
        };

        if (label is not null) applied.Add(label);
    }

    /// <summary>
    /// Sets one key, and records it for the report when it carries a name.
    ///
    /// A null value clears the key rather than writing "null" as a string, so unsetting a proxy
    /// username actually unsets it.
    /// </summary>
    private static void Set(JsonObject root, List<string> applied, string key, object? value,
                            string? label)
    {
        if (value is null)
        {
            root.Remove(key);
            return;
        }

        root[key] = value switch
        {
            // A structured value written whole (game_choice).
            JsonNode node => node,
            bool flag => JsonValue.Create(flag),
            string text => JsonValue.Create(text),
            // a number stays a number: the mod reads `ai_temperature` as one, and a string there is no value to it
            double number => JsonValue.Create(number),
            int whole => JsonValue.Create(whole),
            _ => JsonValue.Create(value.ToString()),
        };

        if (label is not null) applied.Add(label);
    }
}
