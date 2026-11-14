using System.Text.Json.Serialization;

namespace UnityGameTranslator.Manager.Core.Model;

/// <summary>One kind of action of the smart's chain: what it is called on the screens, and what it asks of a model.</summary>
/// <param name="Id">The name of the step in the record of answers (<see cref="Extraction.QuestionLedger"/>): one name for the same thing.</param>
public sealed record SmartKind(string Id, string Label, string Asks);

/// <summary>
/// THE KINDS OF ACTION a model is asked, in the order the chain asks them. The one list: the screens, the settings and the record of
/// answers all speak of the same eight things by the same names.
/// </summary>
public static class SmartKinds
{
    public static readonly IReadOnlyList<SmartKind> All = new SmartKind[]
    {
        new("hypotheses", "Families of files", "which files of a game hold text in the language"),
        new("routing", "Which texts are in the language", "how many of a place's texts are written in the language"),
        new("selection", "Cutting a mixed place", "which of a place's texts are the language's"),
        new("shaping", "What the player sees", "what the game does to a stored text before showing it"),
        new("holes", "Which numbers a game fills", "the pieces a game replaces with a number"),
        new("translation", "Translating a line", "the translation of a text"),
        new("glossary", "The game's terms", "the word a term of the game is given"),
        new("templates", "Names a game glues", "the names a game makes from its lists"),
    };

    public static SmartKind? Of(string id) => All.FirstOrDefault(k => k.Id == id);
}

/// <summary>The reasoning levels a person may choose for a kind: the ladder the Manager already walks. Absent is the model's own.</summary>
public static class SmartEfforts
{
    public static readonly IReadOnlyList<string> All = new[] { "none", "low" };
}

/// <summary>The model, and how hard it reasons, for one kind of action.</summary>
public sealed class SmartKindChoice
{
    [JsonPropertyName("model")] public string Model { get; set; } = "";

    /// <summary>One of <see cref="SmartEfforts.All"/>, or null for the model's own level.</summary>
    [JsonPropertyName("effort")] public string? Effort { get; set; }

    /// <summary>A choice with no model is nothing chosen.</summary>
    [JsonIgnore] public bool IsSet => !string.IsNullOrWhiteSpace(Model);

    public SmartKindChoice Copy() => new() { Model = Model, Effort = Effort };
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
    /// <summary>The server every kind is asked of. Empty means not set.</summary>
    [JsonPropertyName("ai_url")] public string AiUrl { get; set; } = "";

    /// <summary>The key as it sits on disk: encrypted, never readable text (the same two properties and the same rule as <see cref="InstallerSettings.AiApiKeyStored"/>).</summary>
    [JsonPropertyName("ai_api_key")] public string? AiApiKeyStored { get; set; }

    /// <summary>The key in clear, in memory only. Never serialised.</summary>
    [JsonIgnore] public string? AiApiKey { get; set; }

    /// <summary>The choice per kind, by <see cref="SmartKind.Id"/>. A kind that is not in it is not set.</summary>
    [JsonPropertyName("kinds")] public Dictionary<string, SmartKindChoice> Kinds { get; set; } = new(StringComparer.Ordinal);

    /// <summary>What is chosen for a kind, or null.</summary>
    public SmartKindChoice? ChoiceFor(string kind) => Kinds.TryGetValue(kind, out var c) && c.IsSet ? c : null;

    /// <summary>Whether anything is chosen at all: a server or a kind.</summary>
    [JsonIgnore] public bool IsEmpty => string.IsNullOrWhiteSpace(AiUrl) && !Kinds.Values.Any(k => k.IsSet);
}

/// <summary>Where a kind's choice comes from: this game's own, Smart defaults, or nowhere.</summary>
public enum SmartChoiceSource { NotSet, Game, SmartDefaults }

/// <summary>What a kind of action is asked of, in a game, and where that came from.</summary>
public sealed record SmartChoice(SmartKindChoice? Choice, SmartChoiceSource Source);

/// <summary>THE ANSWER TO « which model for this kind, in this game? » — the game's own when it has one and says so, else Smart defaults.</summary>
public static class SmartResolver
{
    /// <param name="useDefaults">Null: nobody decided for this game, so Smart defaults apply (<see cref="Settings.GamePreference.UseSmartDefaults"/>).</param>
    /// <param name="gameOwn">The choices this game holds of its own, by kind; read only when the game does not use Smart defaults.</param>
    public static SmartChoice For(string kind, SmartSettings defaults, bool? useDefaults, IReadOnlyDictionary<string, SmartKindChoice>? gameOwn)
    {
        if (useDefaults == false)
            return gameOwn is not null && gameOwn.TryGetValue(kind, out var own) && own.IsSet ? new SmartChoice(own, SmartChoiceSource.Game) : new SmartChoice(null, SmartChoiceSource.NotSet);
        return defaults.ChoiceFor(kind) is { } c ? new SmartChoice(c, SmartChoiceSource.SmartDefaults) : new SmartChoice(null, SmartChoiceSource.NotSet);
    }
}
