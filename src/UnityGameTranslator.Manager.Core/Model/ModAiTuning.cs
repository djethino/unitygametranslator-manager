using System.Globalization;
using System.Text.Json.Serialization;
using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Model;

/// <summary>
/// HOW UGT MOD ASKS AN AI SERVER FOR A LINE in a game: the warmth of the first request, of a repair and of a retranslation, the seed of each, and how many requests a line
/// may cost — the config.json keys `ai_temperature`, `ai_temperature_repair`, `ai_temperature_retranslate`, `ai_seed`, `ai_seed_repair`, `ai_seed_retranslate`,
/// `ai_max_attempts` (common/spec/config/schema.json). Until 2026-11-24 only the mod's own Options could set them; Mod defaults and a game's Set up set them too now
/// (user: « on empêche de configurer convenablement le manager ? »). Defaults are the mod's (ModConfig), clamped as the socle clamps them.
///
/// ⚠ These are the MOD's, used while a game is played. A Smart pass has its own (<see cref="SmartTuning"/>): the game is closed then, and what suits it may differ.
/// </summary>
public sealed class ModAiTuning
{
    public const string TemperatureKey = "ai_temperature", RepairTemperatureKey = "ai_temperature_repair", RetranslateTemperatureKey = "ai_temperature_retranslate";
    public const string SeedKey = "ai_seed", RepairSeedKey = "ai_seed_repair", RetranslateSeedKey = "ai_seed_retranslate", AttemptsKey = "ai_max_attempts";

    [JsonPropertyName("temperature")] public double Temperature { get; set; }
    [JsonPropertyName("repair_temperature")] public double RepairTemperature { get; set; } = 0.3;
    [JsonPropertyName("retranslate_temperature")] public double RetranslateTemperature { get; set; } = 0.8;
    [JsonPropertyName("seed")] public int? Seed { get; set; }
    [JsonPropertyName("repair_seed")] public int? RepairSeed { get; set; }
    [JsonPropertyName("retranslate_seed")] public int? RetranslateSeed { get; set; }
    [JsonPropertyName("attempts")] public int Attempts { get; set; } = Placeholders.MaxAttempts;

    public ModAiTuning Copy() => (ModAiTuning)MemberwiseClone();

    // ── The written form: how a value is held as an answer of a game (GameModOverrides) and compared with what its config.json says ──

    /// <summary>A warmth as an answer is written: clamped as the mod reads it, invariant, no trailing zero (the mod writes 0.0, this writes 0 — the same value).</summary>
    public static string Warmth(double value) => LineTranslation.ClampTemperature(value).ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>A number of requests as an answer is written: clamped as the mod reads it.</summary>
    public static string Count(int value) => LineTranslation.ClampAttempts(value).ToString(CultureInfo.InvariantCulture);

    /// <summary>A seed as an answer is written: its number, or "" for « no seed » — an answer too, never « not answered » (null).</summary>
    public static string SeedText(int? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "";

    public static double? ParseWarmth(string? text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? LineTranslation.ClampTemperature(v) : null;

    public static int? ParseCount(string? text) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? LineTranslation.ClampAttempts(v) : null;

    /// <summary>A seed answer read back: null when nothing was answered, else the seed or « none ».</summary>
    public static (bool Answered, int? Seed) ParseSeed(string? text) =>
        text is null ? (false, null)
        : int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? (true, v) : (true, null);
}
