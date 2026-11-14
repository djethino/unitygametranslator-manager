using System.Text.Json;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// WHAT A SERVER SAID A PROMPT COST, kept with the pass's answers: tokens per UTF-8 byte, measured on THIS model by the first family question (<c>usage.prompt_tokens</c> over the bytes sent, instruction
/// included). Frozen at the first observation: a question is cut by it, and a resumed pass must cut the same questions, or the ledger's answers would not be found.
/// </summary>
public interface ITokenCalibration
{
    /// <summary>The ratio observed for the model asked now, or null when none was observed.</summary>
    double? TokensPerByte { get; }

    /// <summary>Told what a prompt cost; kept only if nothing was observed before.</summary>
    void Observe(double tokensPerByte);
}

/// <summary>A calibration written beside the pass's answers (`prompt-calibration.json`), for one model: another model's ratio is none.</summary>
public sealed class StoredCalibration : ITokenCalibration
{
    private readonly string _path;
    private readonly string _model;
    private double? _ratio;

    public StoredCalibration(string path, string model)
    {
        _path = path;
        _model = model;
        if (!File.Exists(path)) return;
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        var root = document.RootElement;
        if (root.TryGetProperty("model", out var m) && m.GetString() == model && root.TryGetProperty("tokens_per_byte", out var r) && r.TryGetDouble(out double v) && v > 0) _ratio = v;
    }

    public double? TokensPerByte => _ratio;

    public void Observe(double tokensPerByte)
    {
        if (_ratio is not null || !(tokensPerByte > 0)) return;
        _ratio = Math.Min(1.0, tokensPerByte);
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllText(_path, JsonSerializer.Serialize(new Dictionary<string, object> { ["model"] = _model, ["tokens_per_byte"] = _ratio.Value }));
    }

    public static string PathIn(string folder) => Path.Combine(folder, "prompt-calibration.json");
}

/// <summary>
/// HOW THE QUESTIONS OF ONE PASS ARE CUT. The prototype's way (<see cref="Prototype"/>) is fixed and only replays what it recorded. The product's way (<see cref="Measured"/>) cuts the FIRST question at the
/// bound (one token per byte: never below the truth) and every other at what the server said that first prompt cost; with nothing said, at the bound. The first question is cut the same
/// on a resumed pass, whose later questions are cut by the stored ratio: the same windows, so the answers already given are found again.
/// </summary>
public sealed class PromptPlan
{
    private readonly int _context;
    private readonly ITokenCalibration? _calibration;

    private PromptPlan(int context, ITokenCalibration? calibration)
    {
        _context = context;
        _calibration = calibration;
    }

    public static PromptPlan Prototype(int contextTokens) => new(contextTokens, null);

    public static PromptPlan Measured(int contextTokens, ITokenCalibration calibration) => new(contextTokens, calibration);

    public static implicit operator PromptPlan(int contextTokens) => Prototype(contextTokens);

    public bool IsMeasured => _calibration is not null;

    /// <summary>How the first question is cut.</summary>
    public PromptBudget First => _calibration is null ? PromptBudget.Prototype(_context) : PromptBudget.Bound(_context);

    /// <summary>How every question after the first is cut: by what was observed so far.</summary>
    public PromptBudget Later => _calibration is null ? PromptBudget.Prototype(_context)
        : _calibration.TokensPerByte is { } ratio ? PromptBudget.Observed(_context, ratio) : PromptBudget.Bound(_context);
}
