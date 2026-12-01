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

    /// <summary>
    /// The context window the server gave the model, when it said (Ollama's <c>/api/ps</c>, LM Studio's loaded context): the questions are cut for THIS window, never for one assumed. Null when
    /// nothing was observed — the plan then keeps the size it was given.
    /// </summary>
    int? ContextTokens => null;

    /// <summary>Told the context window the server gave the model; kept only if nothing was observed before, so a resumed pass cuts the same questions.</summary>
    void ObserveContext(int tokens) { }
}

/// <summary>A calibration written beside the pass's answers (`prompt-calibration.json`), for one model: another model's ratio is none.</summary>
public sealed class StoredCalibration : ITokenCalibration
{
    private readonly string _path;
    private readonly string _model;
    private double? _ratio;
    private int? _context;

    public StoredCalibration(string path, string model)
    {
        _path = path;
        _model = model;
        if (!File.Exists(path)) return;
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        var root = document.RootElement;
        if (!root.TryGetProperty("model", out var m) || m.GetString() != model) return;
        if (root.TryGetProperty("tokens_per_byte", out var r) && r.TryGetDouble(out double v) && v > 0) _ratio = v;
        if (root.TryGetProperty("context_tokens", out var c) && c.TryGetInt32(out int n) && n > 0) _context = n;
    }

    public double? TokensPerByte => _ratio;

    /// <summary>
    /// How the window is read when it is first needed (the pass's model, loaded and asked what the server gave it): called once, at the first question cut, so a pass that stops or fails before
    /// its first question asks the server nothing.
    /// </summary>
    public Func<int?>? ReadContext { get; set; }

    private bool _read;

    public int? ContextTokens
    {
        get
        {
            if (_context is null && !_read && ReadContext is { } read)
            {
                _read = true;
                if (read() is { } tokens) ObserveContext(tokens);
            }
            return _context;
        }
    }

    public void Observe(double tokensPerByte)
    {
        if (_ratio is not null || !(tokensPerByte > 0)) return;
        _ratio = Math.Min(1.0, tokensPerByte);
        Write();
    }

    public void ObserveContext(int tokens)
    {
        if (_context is not null || tokens <= 0) return;
        _context = tokens;
        Write();
    }

    private void Write()
    {
        var facts = new Dictionary<string, object> { ["model"] = _model };
        if (_ratio is { } ratio) facts["tokens_per_byte"] = ratio;
        if (_context is { } context) facts["context_tokens"] = context;
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllText(_path, JsonSerializer.Serialize(facts));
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

    /// <summary>
    /// The context window the questions are cut for: the one the server said it gave the model (<see cref="ITokenCalibration.ContextTokens"/>), else the size the plan was given. The prototype asked
    /// Ollama for 32 768 with every question; the product asks nothing of the server (a person's card decides what it can hold), so it reads what the server gave.
    /// </summary>
    public int ContextTokens => _calibration?.ContextTokens ?? _context;

    /// <summary>How the first question is cut.</summary>
    public PromptBudget First => _calibration is null ? PromptBudget.Prototype(_context) : PromptBudget.Bound(ContextTokens);

    /// <summary>How every question after the first is cut: by what was observed so far.</summary>
    public PromptBudget Later => _calibration is null ? PromptBudget.Prototype(_context)
        : _calibration.TokensPerByte is { } ratio ? PromptBudget.Observed(ContextTokens, ratio) : PromptBudget.Bound(ContextTokens);
}
