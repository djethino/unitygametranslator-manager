using Avalonia.Controls;
using Avalonia.Layout;
using UnityGameTranslator.Manager.Core.Model;
using static UnityGameTranslator.Manager.Gui.Ui;

namespace UnityGameTranslator.Manager.Gui;

/// <summary>
/// HOW UGT MOD ASKS ITS AI SERVER FOR A LINE (<see cref="ModAiTuning"/>), as fields: three warmths, three seeds, the requests a line may cost.
///
/// 🔴 **One set of fields, two screens** — Mod defaults and a game's Set up hold them in this shape, so the two read the same. The fields keep nothing: a screen fills
/// them (<see cref="Load"/>), reads them (<see cref="Read"/>) and decides when anything is written. The values the mod measured are said in each list (« 0 (default) »);
/// a seed left empty is « no seed ».
/// </summary>
public sealed class AiTuningFields
{
    /// <summary>The warmths offered: the range the socle clamps to (0 to 2), finely where answers change most.</summary>
    internal static readonly double[] Warmths = { 0, 0.1, 0.2, 0.3, 0.4, 0.5, 0.6, 0.7, 0.8, 0.9, 1, 1.2, 1.5, 2 };

    private static readonly ModAiTuning Measured = new();

    public readonly SearchPicker Temperature = Picker(), RepairTemperature = Picker(), RetranslateTemperature = Picker(), Attempts = Picker();
    public readonly TextBox Seed = SeedBox(), RepairSeed = SeedBox(), RetranslateSeed = SeedBox();

    private bool _filling;

    /// <summary>Raised when somebody changes a field — never when the fields are filled.</summary>
    public event Action? Changed;

    public AiTuningFields()
    {
        FillWarmths(Temperature, Measured.Temperature);
        FillWarmths(RepairTemperature, Measured.RepairTemperature);
        FillWarmths(RetranslateTemperature, Measured.RetranslateTemperature);
        foreach (int n in Enumerable.Range(1, 10))
            Attempts.Items.Add(new Choice(ModAiTuning.Count(n), ModAiTuning.Count(n) + (n == Measured.Attempts ? " (default)" : "")));
        foreach (var picker in new[] { Temperature, RepairTemperature, RetranslateTemperature, Attempts }) picker.SelectionChanged += (_, _) => Raise();
        foreach (var box in new[] { Seed, RepairSeed, RetranslateSeed }) box.TextChanged += (_, _) => Raise();
        Load(Measured);
    }

    /// <summary>
    /// The rows, folded under « Advanced » (they are rarely changed): the first request, a repair, a retranslation, each with its warmth and seed, then the requests per line.
    /// <paramref name="mark"/> gives what sits at the end of a row, by its config.json key (a game's form says there where a value comes from).
    /// </summary>
    public Control Rows(Func<string, Control?>? mark = null)
    {
        Control RowOf(string label, string temperatureKey, SearchPicker temperature, string seedKey, TextBox seed)
        {
            var parts = new List<Control> { Labelled("Temperature", temperature), Labelled("Seed", seed) };
            if (mark?.Invoke(temperatureKey) is { } t) parts.Add(t);
            if (mark?.Invoke(seedKey) is { } s) parts.Add(s);
            return Row(label, parts.ToArray());
        }

        var attempts = mark?.Invoke(ModAiTuning.AttemptsKey) is { } a ? Row("Requests per line", Attempts, a) : Row("Requests per line", Attempts);
        var body = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                RowOf("First request", ModAiTuning.TemperatureKey, Temperature, ModAiTuning.SeedKey, Seed),
                RowOf("Repair", ModAiTuning.RepairTemperatureKey, RepairTemperature, ModAiTuning.RepairSeedKey, RepairSeed),
                RowOf("Retranslate", ModAiTuning.RetranslateTemperatureKey, RetranslateTemperature, ModAiTuning.RetranslateSeedKey, RetranslateSeed),
                attempts,
                Note("A repair asks again a line whose answer was refused. Retranslate is the button that asks for another translation of a line. Higher temperature gives more varied answers. The same seed gives the same answer again, on the servers that support it."),
            },
        };
        return new Expander { Header = new TextBlock { Text = "Advanced", FontSize = 12 }, Content = body, HorizontalAlignment = HorizontalAlignment.Stretch };
    }

    /// <summary>Puts a tuning on screen. Nothing is raised.</summary>
    public void Load(ModAiTuning tuning)
    {
        _filling = true;
        try
        {
            ModSettingControls.Select(Temperature, ModAiTuning.Warmth(tuning.Temperature));
            ModSettingControls.Select(RepairTemperature, ModAiTuning.Warmth(tuning.RepairTemperature));
            ModSettingControls.Select(RetranslateTemperature, ModAiTuning.Warmth(tuning.RetranslateTemperature));
            ModSettingControls.Select(Attempts, ModAiTuning.Count(tuning.Attempts));
            Seed.Text = ModAiTuning.SeedText(tuning.Seed);
            RepairSeed.Text = ModAiTuning.SeedText(tuning.RepairSeed);
            RetranslateSeed.Text = ModAiTuning.SeedText(tuning.RetranslateSeed);
        }
        finally { _filling = false; }
    }

    /// <summary>What is on screen. A seed that is not a whole number is « no seed », as the mod reads one.</summary>
    public ModAiTuning Read() => new()
    {
        Temperature = ModAiTuning.ParseWarmth(ModSettingControls.Tag(Temperature)) ?? Measured.Temperature,
        RepairTemperature = ModAiTuning.ParseWarmth(ModSettingControls.Tag(RepairTemperature)) ?? Measured.RepairTemperature,
        RetranslateTemperature = ModAiTuning.ParseWarmth(ModSettingControls.Tag(RetranslateTemperature)) ?? Measured.RetranslateTemperature,
        Attempts = ModAiTuning.ParseCount(ModSettingControls.Tag(Attempts)) ?? Measured.Attempts,
        Seed = ModAiTuning.ParseSeed(Seed.Text).Seed,
        RepairSeed = ModAiTuning.ParseSeed(RepairSeed.Text).Seed,
        RetranslateSeed = ModAiTuning.ParseSeed(RetranslateSeed.Text).Seed,
    };

    /// <summary>Each value in its written form, by config.json key: what a game's answers hold and what the file is compared with.</summary>
    public IReadOnlyList<(string Key, string Label, string Written)> Written()
    {
        var t = Read();
        return new[]
        {
            (ModAiTuning.TemperatureKey, "AI temperature", ModAiTuning.Warmth(t.Temperature)),
            (ModAiTuning.RepairTemperatureKey, "AI repair temperature", ModAiTuning.Warmth(t.RepairTemperature)),
            (ModAiTuning.RetranslateTemperatureKey, "AI retranslate temperature", ModAiTuning.Warmth(t.RetranslateTemperature)),
            (ModAiTuning.SeedKey, "AI seed", ModAiTuning.SeedText(t.Seed)),
            (ModAiTuning.RepairSeedKey, "AI repair seed", ModAiTuning.SeedText(t.RepairSeed)),
            (ModAiTuning.RetranslateSeedKey, "AI retranslate seed", ModAiTuning.SeedText(t.RetranslateSeed)),
            (ModAiTuning.AttemptsKey, "AI requests per line", ModAiTuning.Count(t.Attempts)),
        };
    }

    /// <summary>The same values of a tuning, in their written form, by key.</summary>
    public static string WrittenOf(ModAiTuning t, string key) => key switch
    {
        ModAiTuning.TemperatureKey => ModAiTuning.Warmth(t.Temperature),
        ModAiTuning.RepairTemperatureKey => ModAiTuning.Warmth(t.RepairTemperature),
        ModAiTuning.RetranslateTemperatureKey => ModAiTuning.Warmth(t.RetranslateTemperature),
        ModAiTuning.SeedKey => ModAiTuning.SeedText(t.Seed),
        ModAiTuning.RepairSeedKey => ModAiTuning.SeedText(t.RepairSeed),
        ModAiTuning.RetranslateSeedKey => ModAiTuning.SeedText(t.RetranslateSeed),
        _ => ModAiTuning.Count(t.Attempts),
    };

    private void Raise() { if (!_filling) Changed?.Invoke(); }

    private static void FillWarmths(SearchPicker box, double measured)
    {
        foreach (double w in Warmths)
            box.Items.Add(new Choice(ModAiTuning.Warmth(w), ModAiTuning.Warmth(w) + (w == measured ? " (default)" : "")));
    }

    private static SearchPicker Picker() => new() { Width = 120, TextOf = item => item.ToString() ?? "" };

    private static TextBox SeedBox() => new() { Width = 120, Watermark = "None" };

    private static Control Labelled(string label, Control control) => new StackPanel
    {
        Spacing = 2,
        Children =
        {
            new TextBlock { Text = label, FontSize = 10, FontWeight = Avalonia.Media.FontWeight.SemiBold, Foreground = Brush("TextMuted") },
            control,
        },
    };
}
