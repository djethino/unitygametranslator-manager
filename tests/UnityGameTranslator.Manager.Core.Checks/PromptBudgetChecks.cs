using UnityGameTranslator.Manager.Core.Api;
using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.GameFiles;
using UnityGameTranslator.Manager.Core.Extraction.Questions;
using UnityGameTranslator.Manager.Core.Model;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>What a prompt may cost and how the families' questions are cut by it: the bound, what the server said, a resumed pass. Every text here is invented.</summary>
internal static class PromptBudgetChecks
{
    private sealed class Memory : ITokenCalibration
    {
        public double? Ratio { get; set; }
        public double? TokensPerByte => Ratio;
        public void Observe(double tokensPerByte) { Ratio ??= Math.Min(1.0, tokensPerByte); }
    }

    private sealed class Said<T> : IAnswers<T>
    {
        private readonly Func<string, T> _answer;
        private readonly Action<string>? _asked;
        public Said(Func<string, T> answer, Action<string>? asked = null) { _answer = answer; _asked = asked; }
        public List<string> Questions { get; } = new();
        public T Get(string question) { Questions.Add(question); _asked?.Invoke(question); return _answer(question); }
    }

    private static GameUnit Unit(string id, params string[] texts) => new()
    {
        Id = id, Texts = texts.ToList(), Path = texts.Select((_, i) => "p" + i).ToList(), Last = texts.Select(_ => "").ToList(), Asset = texts.Select(_ => -1).ToList(),
    };

    public static void Counting()
    {
        Program.Section("Prompt budget: the bound, what the server said, and the prototype's estimate");

        var bound = PromptBudget.Bound(1000);
        Program.Check(bound.Tokens("héllo") == 6 && bound.Tokens("你好") == 6 && bound.Length("你好") == 6 && bound.Length("abc") == 3 && bound.Room == 350 && bound.Limit == 350,
            "the bound counts a token per UTF-8 byte whatever the script, and a prompt may take 35 % of the context", $"{bound.Tokens("héllo")} {bound.Room}");
        var observed = PromptBudget.Observed(1000, 0.25);
        Program.Check(observed.Tokens("abcd") == 1 && observed.Room == 1400 && PromptBudget.Observed(1000, 7).Tokens("ab") == 2 && !observed.IsSameAs(bound) && PromptBudget.Observed(1000, 0.25).IsSameAs(observed),
            "what the server said scales the bound down, never above it", $"{observed.Tokens("abcd")} {observed.Room}");
        var prototype = PromptBudget.Prototype(1000);
        PromptBudget fromContext = 1000;
        Program.Check(prototype.Room == 972 && fromContext.IsSameAs(prototype) && !prototype.IsMeasured && bound.IsMeasured && Math.Abs(prototype.Tokens("abc") - 1.08) < 1e-9,
            "the prototype's estimate stays what it was (0.36 token per character), and a bare context size means it: the bench replays the questions it recorded", prototype.Room.ToString());
    }

    public static void Cutting()
    {
        Program.Section("Prompt budget: the families' windows cut by the bound, then by what the server said");

        var units = Enumerable.Range(1, 8).Select(i => Unit($"textasset:file{i}.json|items[*].name", $"Sword number {i} of the long road home", $"Shield number {i} of the old kings", "Plain")).ToList();
        string Answer(string q)
        {
            var seen = Enumerable.Range(1, 8).Where(i => q.Contains($"file{i}.json", StringComparison.Ordinal)).Select(i => "C" + i).ToList();
            return "{\"families\":[" + string.Join(",", seen.Select(c => "{\"name\":\"Items " + c + "\",\"members\":[\"" + c + "\"],\"how_it_stores_texts\":\"a json\",\"holds_source_language_player_text\":\"yes\",\"where\":\"\",\"what_tells_it\":\"\",\"what_would_confirm\":\"\"}")) + "]}";
        }

        string Merge(string q) => "{\"groups\":[]}";
        int context = 1000;

        // nothing observed: every window at the bound
        var plain = new Memory();
        var allAtBound = new Said<string>(Answer);
        int announced = -1;
        var bounded = Families.Of(units, "English", PromptPlan.Measured(context, plain), null, allAtBound, new Said<string>(Merge), new Said<bool>(_ => true), most => announced = most);
        Program.Check(announced == bounded.Windows && bounded.Windows >= 3 && allAtBound.Questions.Count == bounded.Windows,
            "with no figure from the server every window is cut at the bound, and the most the step may ask is told before the first", $"{announced} announced, {bounded.Windows} asked");

        // the first answer brings a figure: the windows after it are cut by it, so fewer are asked, never more than announced
        var measured = new Memory();
        var first = true;
        var calibrated = new Said<string>(Answer, _ => { if (first) { first = false; measured.Observe(0.3); } });
        int most2 = -1;
        var fewer = Families.Of(units, "English", PromptPlan.Measured(context, measured), null, calibrated, new Said<string>(Merge), new Said<bool>(_ => true), m => most2 = m);
        Program.Check(most2 == bounded.Windows && fewer.Windows < most2 && fewer.Windows >= 1 && calibrated.Questions[0] == allAtBound.Questions[0] && fewer.Families.Count == 8,
            "the first question is cut at the bound, the others by what the server said the first cost: fewer windows, every container still in one", $"{fewer.Windows} of at most {most2}");

        // a pass resumed with the stored figure cuts the very same windows, so the ledger finds the answers it holds
        var stored = new Memory { Ratio = 0.3 };
        var resumed = new Said<string>(Answer);
        Families.Of(units, "English", PromptPlan.Measured(context, stored), null, resumed, new Said<string>(Merge), new Said<bool>(_ => true));
        Program.Check(resumed.Questions.SequenceEqual(calibrated.Questions), "resumed with the stored figure, the same questions are asked, window for window", $"{resumed.Questions.Count} / {calibrated.Questions.Count}");

        // another figure (another model, another game) cuts other windows: that is why the figure is stored with the answers, for the model asked
        var other = new Said<string>(Answer);
        Families.Of(units, "English", PromptPlan.Measured(context, new Memory { Ratio = 0.6 }), null, other, new Said<string>(Merge), new Said<bool>(_ => true));
        Program.Check(!other.Questions.SequenceEqual(calibrated.Questions), "another figure cuts other windows", $"{other.Questions.Count} / {calibrated.Questions.Count}");

        // the prototype's plan cuts as it always did, and announces nothing
        int none = -1;
        var proto = new Said<string>(Answer);
        var protoRead = Families.Of(units, "English", context, null, proto, new Said<string>(Merge), new Said<bool>(_ => true), m => none = m);
        Program.Check(none == -1 && protoRead.Windows == proto.Questions.Count && HypothesesQuestion.Windows(Enumerable.Range(1, 8).Select(i => ($"textasset:file{i}.json", new List<GameUnit> { units[i - 1] })).ToList(), context, null).Count == protoRead.Windows,
            "the prototype's plan is the windows the bench has always cut", protoRead.Windows.ToString());
    }

    public static void Reading()
    {
        Program.Section("Prompt budget: what the server said, read and kept");

        Program.Check(AiServerProbe.ReadPromptTokens("{\"usage\":{\"prompt_tokens\":42,\"completion_tokens\":3}}") == 42 && AiServerProbe.ReadPromptTokens("{\"usage\":{\"prompt_tokens\":0}}") is null
                      && AiServerProbe.ReadPromptTokens("{\"choices\":[]}") is null && AiServerProbe.ReadPromptTokens("{\"usage\":{\"prompt_tokens\":\"many\"}}") is null,
            "prompt_tokens is read when the server gives a number above zero, and is none otherwise", "");

        string folder = Path.Combine(Path.GetTempPath(), "ugt-calib-" + Guid.NewGuid().ToString("N"));
        try
        {
            string file = StoredCalibration.PathIn(folder);
            var one = new StoredCalibration(file, "model-a");
            Program.Check(one.TokensPerByte is null, "nothing is stored at first", "");
            one.Observe(0.31); one.Observe(0.9);
            Program.Check(one.TokensPerByte == 0.31 && new StoredCalibration(file, "model-a").TokensPerByte == 0.31, "the first figure is kept and written, the next ones are not", "");
            Program.Check(new StoredCalibration(file, "model-b").TokensPerByte is null, "a figure belongs to the model that was asked: another model has none", "");
            var big = new StoredCalibration(Path.Combine(folder, "other.json"), "m");
            big.Observe(4.0);
            Program.Check(big.TokensPerByte == 1.0, "a figure above the bound is the bound", "");
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }
}
