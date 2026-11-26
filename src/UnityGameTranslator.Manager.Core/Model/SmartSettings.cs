using System.Text.Json.Serialization;

namespace UnityGameTranslator.Manager.Core.Model;

/// <summary>One kind of action of the smart's chain: what it is called on the screens, and the one line that says what it does (read without knowing the chain).</summary>
/// <param name="Id">The name of the step in the record of answers (<see cref="Extraction.QuestionLedger"/>): one name for the same thing.</param>
/// <param name="Asks">What the question asks of the model, in a sentence: what it is given and what it must give back. Lifted from the question itself, never from a ranking of models.</param>
/// <param name="Skills">One to three words for what that takes, the same word for the same thing from one kind to the next (one word per thing).</param>
public sealed record SmartKind(string Id, string Label, string Does, string Asks = "", IReadOnlyList<string>? Skills = null)
{
    public IReadOnlyList<string> Needs => Skills ?? Array.Empty<string>();
}

/// <summary>
/// THE KINDS OF ACTION a model is asked, in the order the chain asks them. The one list: the screens, the settings and the record of
/// answers all speak of the same eight things by the same names.
/// </summary>
public static class SmartKinds
{
    public static readonly IReadOnlyList<SmartKind> All = new SmartKind[]
    {
        new("hypotheses", "Text files", "Finds which files of a game hold text in the game's language.",
            "Gets the names of the game's classes, files and fields, and says which hold text the player reads.", new[] { "Understanding code", "Recognising a language", "Strict format" }),
        new("routing", "Language detection", "Checks which texts are in the game's language.",
            "Gets a place of the game with a few of its texts, and says how many are in the game's language.", new[] { "Recognising a language", "Strict format" }),
        new("selection", "Text filter", "In a file with several languages, keeps the texts in the game's language.",
            "Picks, from a fixed list, which texts of a file to keep, naming fields and components exactly.", new[] { "Understanding code", "Following instructions", "Strict format" }),
        new("shaping", "Text formatting", "Finds what the game changes in a text before showing it.",
            "Says whether the player sees a text differently from how it is stored, and whether a sentence goes on across lines.", new[] { "Reading text as shown", "Strict format" }),
        new("holes", "Placeholders", "Finds the numbers and names a game puts into its texts.",
            "Copies, exactly as written, the pieces of a text that the game replaces with a number.", new[] { "Copying exactly", "Following instructions" }),
        new("translation", "Translation", "Translates the texts.",
            "Translates a sentence of the game, keeping its markers as they are.", new[] { "Translation", "Keeping markers", "Following instructions" }),
        new("glossary", "Glossary", "Chooses the word for each term of the game. Checks whether two words name the same thing.",
            "Chooses the word for a term of the game, and says whether two translations of a word name the same thing.", new[] { "Translation", "Judging meaning" }),
        // 🔴 No « Templates » action (user, 2026-11-24): a name glued from pieces is WRITTEN in the target, so it is asked of the Translation model, as the prototype did; an action no question
        // uses offered a choice with no effect and no test. It comes back with a question of its own, measured to need another model.
    };

    public static SmartKind? Of(string id) => All.FirstOrDefault(k => k.Id == id);

    /// <summary>
    /// Whether a kind asks at least one CLOSED question (<see cref="Extraction.PassStep.Closed"/>): a choice among fixed answers or a yes/no, the questions a decision model may answer.
    /// Only these kinds offer a decision model (user, 2026-11-26: « passes fermées les 2 choix »).
    /// </summary>
    public static bool AsksClosed(string id) => Extraction.PassSteps.All.Any(s => s.Kind == id && s.Closed);
}

/// <summary>
/// THE REASONING LEVELS a person may choose for an action, four, the first being where everything starts:
/// <c>Recommended</c> (null) — the level this action was MEASURED with: a line or a term of the translation as UGT Mod asks it (first rung of the socle's ladder, « none »), a structured
/// question as the prototype sent it (« none » when it did not let the model reason, no field when it did); <c>Off</c> (« none »); <c>Low</c> (« low »); <c>Model default</c> (« model »):
/// no field is sent. Nothing is applied behind a person's back: the screens say what Recommended is for each action.
/// </summary>
public static class SmartEfforts
{
    public const string Off = "none", Low = "low", ModelDefault = "model";

    /// <summary>What is stored, in the order the screens offer them; null (Recommended) is the first.</summary>
    public static readonly IReadOnlyList<string?> All = new string?[] { null, Off, Low, ModelDefault };

    /// <summary>What a level is called on the screens.</summary>
    public static string Label(string? effort) => effort switch { Low => "Low", Off => "Off", ModelDefault => "Model default", _ => "Recommended" };

    /// <summary>
    /// The field a request carries for a level, for one question of the chain: null is « send no field ». <c>Recommended</c> is the step's own: « none » unless the prototype let the model
    /// reason for it (a line or a term of the translation never was: as the mod asks it, it starts at « none » and the socle's ladder walks down from there when a server refuses).
    /// </summary>
    public static string? Field(bool reasonsByDefault, string? effort) => effort switch
    {
        Off => "none",
        Low => "low",
        ModelDefault => null,
        _ => reasonsByDefault ? null : "none",
    };

    /// <summary>What Recommended is, said for one or several questions: « Off » when none reasons, « On » when every one does, else it varies.</summary>
    public static string RecommendedSaid(IEnumerable<bool> reasons)
    {
        var list = reasons.ToList();
        if (list.All(r => !r)) return "Off";
        return list.All(r => r) ? "On" : "varies by question";
    }
}

/// <summary>The model, and how hard it reasons, for one kind of action; and the decision model its closed questions are asked of.</summary>
public sealed class SmartKindChoice
{
    [JsonPropertyName("model")] public string Model { get; set; } = "";

    /// <summary>
    /// The DECISION model the closed questions are asked of (<see cref="Extraction.PassStep.Closed"/>, POST /v1/systemone: probabilities, no text — analyse/smart-poc-pistes.md §8 bis).
    /// On « All actions »: the model, or null for none. On a kind: null follows All actions, <see cref="NoDecision"/> is « none here, the general model answers », else the model.
    /// It never replaces <see cref="Model"/>: a decision model writes nothing, so the open questions of the same kind, and a closed one too long for it, go to the general model.
    /// </summary>
    [JsonPropertyName("decision")] public string? Decision { get; set; }

    /// <summary>What a kind holds when its closed questions go to the general model although All actions has a decision model.</summary>
    public const string NoDecision = "";

    /// <summary>Whether this choice holds anything at all: a model, a level or a decision of its own (a kind may change only its level, or only its decision model).</summary>
    [JsonIgnore] public bool HoldsAnything => IsSet || Effort is not null || Decision is not null;

    /// <summary>One of <see cref="SmartEfforts.All"/>, or null for the model's own level.</summary>
    [JsonPropertyName("effort")] public string? Effort { get; set; }

    /// <summary>A choice with no model is nothing chosen.</summary>
    [JsonIgnore] public bool IsSet => !string.IsNullOrWhiteSpace(Model);

    public SmartKindChoice Copy() => new() { Model = Model, Effort = Effort, Decision = Decision };

    /// <summary>
    /// Whether two choices ask the same thing: the same model, the same level and the same decision model. A level is a choice even without a model of its own: the kind keeps
    /// All actions's model at its own level (user, 2026-11-26: « reasoning … devrait être actif »).
    /// </summary>
    public static bool Same(SmartKindChoice? a, SmartKindChoice? b) => SameGeneral(a, b) && a?.Decision == b?.Decision;

    /// <summary>Whether two choices ask the same GENERAL model at the same level, whatever their decision model.</summary>
    public static bool SameGeneral(SmartKindChoice? a, SmartKindChoice? b) =>
        (a?.IsSet == true ? a.Model : "") == (b?.IsSet == true ? b.Model : "") && a?.Effort == b?.Effort;

    /// <summary>
    /// What a change of All actions counts in <c>Apply (N)</c>: its general model and level are one setting, its decision model another (user, 2026-11-26: two settings changed
    /// read « Apply (1) »).
    /// </summary>
    public static int AllChanges(SmartKindChoice? shown, SmartKindChoice? decided) =>
        (SameGeneral(shown, decided) ? 0 : 1) + (string.IsNullOrWhiteSpace(shown?.Decision) == string.IsNullOrWhiteSpace(decided?.Decision)
                                                 && (string.IsNullOrWhiteSpace(shown?.Decision) || shown!.Decision == decided!.Decision) ? 0 : 1);
}

/// <summary>
/// HOW A LINE IS ASKED in a Smart pass: the warmth and seed of the first request and of the repairs, and how many requests a line may cost — common to every action
/// (user, 2026-11-24: « communs », one set rather than one per action). Null fields are « as measured »: the values every pass used until they could be set
/// (<see cref="Defaults"/>, the mod's own defaults). These are the MANAGER's: a pass runs with the game closed, and what suits a game while playing is the mod's
/// (`ai_temperature` and the rest, Mod defaults).
/// </summary>
public sealed class SmartTuning
{
    /// <summary>What a pass uses when nothing is set: the deterministic first request, a little warmth to leave a failed one, the socle's attempts.</summary>
    public static readonly SmartTuning Defaults = new() { Temperature = 0, RepairTemperature = 0.3, Seed = null, RepairSeed = null, Attempts = UnityGameTranslator.Common.Placeholders.MaxAttempts, DecisionThreshold = 0.5 };

    [JsonPropertyName("temperature")] public double Temperature { get; set; }
    [JsonPropertyName("repair_temperature")] public double RepairTemperature { get; set; } = 0.3;
    [JsonPropertyName("seed")] public int? Seed { get; set; }
    [JsonPropertyName("repair_seed")] public int? RepairSeed { get; set; }
    [JsonPropertyName("attempts")] public int Attempts { get; set; } = UnityGameTranslator.Common.Placeholders.MaxAttempts;

    /// <summary>
    /// How sure a DECISION model must be that a place of the game holds no text in its language before Language detection sets it aside (P(none) at least this). 0.5 is the
    /// model's own most likely answer. Measured on the routing corpus (analyse/smart-poc-pistes.md §8 bis): higher keeps more lines seen in play and more texts for nothing.
    /// The yes/no questions take the model's most likely answer (0.5) until they are measured (user, 2026-11-26: one threshold, in Advanced, for the routing).
    /// </summary>
    [JsonPropertyName("decision_threshold")] public double DecisionThreshold { get; set; } = 0.5;

    public SmartTuning Copy() => new() { Temperature = Temperature, RepairTemperature = RepairTemperature, Seed = Seed, RepairSeed = RepairSeed, Attempts = Attempts, DecisionThreshold = DecisionThreshold };

    /// <summary>Whether two tunings ask the same way: null is <see cref="Defaults"/>, values compared as the socle clamps them.</summary>
    public static bool Same(SmartTuning? a, SmartTuning? b)
    {
        a ??= Defaults; b ??= Defaults;
        return UnityGameTranslator.Common.LineTranslation.ClampTemperature(a.Temperature) == UnityGameTranslator.Common.LineTranslation.ClampTemperature(b.Temperature)
               && UnityGameTranslator.Common.LineTranslation.ClampTemperature(a.RepairTemperature) == UnityGameTranslator.Common.LineTranslation.ClampTemperature(b.RepairTemperature)
               && a.Seed == b.Seed && a.RepairSeed == b.RepairSeed
               && UnityGameTranslator.Common.LineTranslation.ClampAttempts(a.Attempts) == UnityGameTranslator.Common.LineTranslation.ClampAttempts(b.Attempts)
               && ClampThreshold(a.DecisionThreshold) == ClampThreshold(b.DecisionThreshold);
    }

    /// <summary>A threshold as it is used: between the model's most likely answer (0.5) and almost sure (0.99).</summary>
    public static double ClampThreshold(double t) => double.IsNaN(t) ? 0.5 : Math.Min(0.99, Math.Max(0.5, t));

    /// <summary>How a line of the game is asked with this tuning, told what the game is about and whether lines in another language are skipped (the game's own config).</summary>
    public Extraction.LineSettings Lines(string? gameContext, bool strictSourceLanguage) =>
        new(string.IsNullOrWhiteSpace(gameContext) ? null : gameContext, strictSourceLanguage, Temperature, Seed, RepairTemperature, RepairSeed, Attempts) { DecisionThreshold = ClampThreshold(DecisionThreshold) };
}

/// <summary>
/// WHAT THE MANAGER'S OWN AI USES, global — its server, and per kind of action a model and a level. Not what the MOD uses in a game
/// (<see cref="InstallerSettings.AiUrl"/> and the rest are Mod defaults's): the two are different questions and different models.
///
/// Nothing is chosen until a person chooses it: nothing was measured for any model but one, so a kind with no entry is « not set », never a
/// value invented here.
/// </summary>
public sealed class SmartSettings
{
    /// <summary>
    /// The server every kind is asked of, when it is not the one of Mod defaults. Null means « the one of Mod defaults »
    /// (<see cref="SmartServers.For"/>): the Manager asks nothing twice of a person who has one server.
    /// </summary>
    [JsonPropertyName("ai_url")] public string? AiUrl { get; set; }

    /// <summary>Whether Smart has a server of its own; otherwise it uses the one of Mod defaults.</summary>
    [JsonIgnore] public bool HasOwnServer => !string.IsNullOrWhiteSpace(AiUrl);

    /// <summary>The key as it sits on disk: encrypted, never readable text (the same two properties and the same rule as <see cref="InstallerSettings.AiApiKeyStored"/>).</summary>
    [JsonPropertyName("ai_api_key")] public string? AiApiKeyStored { get; set; }

    /// <summary>The key in clear, in memory only. Never serialised.</summary>
    [JsonIgnore] public string? AiApiKey { get; set; }

    /// <summary>The model and level every kind uses unless it has its own (« All actions »). Null: not set.</summary>
    [JsonPropertyName("all")] public SmartKindChoice? All { get; set; }

    /// <summary>The kinds that differ from <see cref="All"/>, by <see cref="SmartKind.Id"/>. A kind that is not in it is « same as All actions ».</summary>
    [JsonPropertyName("kinds")] public Dictionary<string, SmartKindChoice> Kinds { get; set; } = new(StringComparer.Ordinal);

    /// <summary>What a kind's own choice is, or null when it follows All actions.</summary>
    public SmartKindChoice? OwnChoiceFor(string kind) => Kinds.TryGetValue(kind, out var c) && c.IsSet ? c : null;

    /// <summary>What is chosen for a kind: its own model (at its own level), else All actions's model at the kind's own level when it has one, else null (<see cref="SmartResolver.Merge"/>).</summary>
    public SmartKindChoice? ChoiceFor(string kind) => SmartResolver.Merge(Kinds.GetValueOrDefault(kind), All);

    /// <summary>The decision model a kind's closed questions are asked of: its own, else All actions's; null when none (<see cref="SmartResolver.DecisionOf"/>).</summary>
    public string? DecisionFor(string kind) => SmartResolver.DecisionOf(kind, Kinds.GetValueOrDefault(kind), All);

    /// <summary>How a line is asked in every pass (<see cref="SmartTuning"/>); null: as measured (<see cref="SmartTuning.Defaults"/>).</summary>
    [JsonPropertyName("tuning")] public SmartTuning? Tuning { get; set; }

    public SmartSettings Copy() => new()
    {
        AiUrl = AiUrl, AiApiKey = AiApiKey, All = All?.Copy(),
        Kinds = Kinds.ToDictionary(p => p.Key, p => p.Value.Copy(), StringComparer.Ordinal),
        Tuning = Tuning?.Copy(),
    };

    /// <summary>How many things differ from what is decided: the server (its address or key), All actions, and each kind — the number <c>Apply (N)</c> shows.</summary>
    public int ChangesFrom(SmartSettings decided)
    {
        int n = 0;
        if (HasOwnServer != decided.HasOwnServer
            || (HasOwnServer && (!string.Equals(AiUrl?.Trim(), decided.AiUrl?.Trim(), StringComparison.Ordinal) || (AiApiKey ?? "") != (decided.AiApiKey ?? "")))) n++;
        n += SmartKindChoice.AllChanges(All, decided.All);
        foreach (var kind in SmartKinds.All)
            if (!SmartKindChoice.Same(Kinds.GetValueOrDefault(kind.Id) is { HoldsAnything: true } a ? a : null, decided.Kinds.GetValueOrDefault(kind.Id) is { HoldsAnything: true } b ? b : null)) n++;
        if (!SmartTuning.Same(Tuning, decided.Tuning)) n++;
        return n;
    }

    /// <summary>Whether anything is chosen at all: a server, All actions, a kind or a tuning of its own.</summary>
    [JsonIgnore] public bool IsEmpty => !HasOwnServer && All is not { HoldsAnything: true } && !Kinds.Values.Any(k => k.HoldsAnything) && SmartTuning.Same(Tuning, null);
}

/// <summary>Where a kind's choice comes from: this game's own, Smart defaults, or nowhere.</summary>
public enum SmartChoiceSource { NotSet, Game, SmartDefaults, AllActions }

/// <summary>What a kind of action is asked of, in a game, and where that came from; and the decision model its closed questions are asked of (null: none, the general model answers them).</summary>
public sealed record SmartChoice(SmartKindChoice? Choice, SmartChoiceSource Source, string? Decision = null);

/// <summary>THE ANSWER TO « which model for this kind, in this game? » — the game's own when it has one and says so, else Smart defaults.</summary>
public static class SmartResolver
{
    /// <param name="useDefaults">Null: nobody decided for this game, so Smart defaults apply (<see cref="Settings.GamePreference.UseSmartDefaults"/>).</param>
    /// <param name="gameOwn">The choices this game holds of its own, by kind; read only when the game does not use Smart defaults.</param>
    /// <param name="gameOwnAll">This game's own « All actions »: what a kind it has no choice for uses. Never Smart defaults's.</param>
    public static SmartChoice For(string kind, SmartSettings defaults, bool? useDefaults, IReadOnlyDictionary<string, SmartKindChoice>? gameOwn, SmartKindChoice? gameOwnAll = null)
    {
        if (useDefaults == false)
        {
            var ownKind = gameOwn is not null && gameOwn.TryGetValue(kind, out var k) ? k : null;
            string? gameDecision = DecisionOf(kind, ownKind, gameOwnAll);
            return Merge(ownKind, gameOwnAll) is { } mine ? new SmartChoice(mine, SmartChoiceSource.Game, gameDecision) : new SmartChoice(null, SmartChoiceSource.NotSet, gameDecision);
        }
        string? decision = defaults.DecisionFor(kind);
        var own = defaults.Kinds.GetValueOrDefault(kind);
        var merged = Merge(own, defaults.All);
        if (merged is null) return new SmartChoice(null, SmartChoiceSource.NotSet, decision);
        return new SmartChoice(merged, own is { IsSet: true } or { Effort: not null } ? SmartChoiceSource.SmartDefaults : SmartChoiceSource.AllActions, decision);
    }

    /// <summary>
    /// A kind's own choice laid over All actions: its own model at its own level; else All actions's model at the kind's own level when it has one (a level chosen without a
    /// model of its own), else All actions's; null when neither has a model.
    /// </summary>
    public static SmartKindChoice? Merge(SmartKindChoice? own, SmartKindChoice? all)
    {
        if (own is { IsSet: true }) return own;
        if (all is not { IsSet: true }) return null;
        return own?.Effort is { } level ? new SmartKindChoice { Model = all.Model, Effort = level, Decision = all.Decision } : all;
    }

    /// <summary>
    /// The decision model a kind's closed questions are asked of: the kind's own (<see cref="SmartKindChoice.NoDecision"/>: none), else All actions's; null when none, and always null for a kind
    /// that asks no closed question (<see cref="SmartKinds.AsksClosed"/>).
    /// </summary>
    public static string? DecisionOf(string kind, SmartKindChoice? own, SmartKindChoice? all)
    {
        if (!SmartKinds.AsksClosed(kind)) return null;
        string? chosen = own?.Decision ?? all?.Decision;
        return string.IsNullOrWhiteSpace(chosen) ? null : chosen;
    }

    /// <summary>How a line is asked in this game: its own tuning when it does not use Smart defaults (none of its own: as measured), else Smart defaults's (none: as measured).</summary>
    public static SmartTuning TuningFor(SmartSettings defaults, bool? useDefaults, SmartTuning? gameOwn) =>
        (useDefaults == false ? gameOwn : defaults.Tuning) ?? SmartTuning.Defaults;
}

/// <summary>Where the server a kind is asked of comes from.</summary>
public enum SmartServerSource { NotSet, ModDefaults, Own }

/// <summary>The server and key the Manager asks, and which of the two settings said so.</summary>
public sealed record SmartServer(string? Url, string? Key, SmartServerSource Source);

/// <summary>THE ANSWER TO « which server does the smart ask? » — Smart's own when it has one, else the one of Mod defaults, else none.</summary>
public static class SmartServers
{
    public static SmartServer For(SmartSettings smart, string? modUrl, string? modKey)
    {
        if (smart.HasOwnServer) return new SmartServer(smart.AiUrl, smart.AiApiKey, SmartServerSource.Own);
        return string.IsNullOrWhiteSpace(modUrl) ? new SmartServer(null, null, SmartServerSource.NotSet) : new SmartServer(modUrl, modKey, SmartServerSource.ModDefaults);
    }
}
