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

            // the window the server gave the model: read once, at the first question cut, kept with the figure, and what the plan cuts for
            string windowFile = Path.Combine(folder, "window.json");
            int reads = 0;
            var window = new StoredCalibration(windowFile, "m") { ReadContext = () => { reads++; return 8192; } };
            window.Observe(0.4);
            Program.Check(reads == 0, "nothing is asked of the server before a question is cut", reads.ToString());
            var plan = PromptPlan.Measured(32768, window);
            Program.Check(plan.ContextTokens == 8192 && plan.Later.ContextTokens == 8192 && reads == 1 && plan.First.ContextTokens == 8192 && reads == 1,
                "the questions are cut for the window the server gave the model, never for the size assumed, and it is asked once", $"{plan.ContextTokens} read {reads}");
            var again = new StoredCalibration(windowFile, "m") { ReadContext = () => { reads++; return 4096; } };
            Program.Check(again.ContextTokens == 8192 && again.TokensPerByte == 0.4 && reads == 1, "a resumed pass keeps the window and the figure it was cut for", $"{again.ContextTokens}");
            var unknown = new StoredCalibration(Path.Combine(folder, "none.json"), "m") { ReadContext = () => null };
            Program.Check(PromptPlan.Measured(32768, unknown).ContextTokens == 32768, "a server that does not say its window leaves the size the plan was given", "");
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    public static void Fitting()
    {
        Program.Section("Prompt budget: a question and its answer fit in the server's window — anticipated, and asked in parts when they did not");

        var units = Enumerable.Range(1, 12).Select(i => Unit($"textasset:file{i}.json|items[*].name", $"Sword number {i} of the long road home", $"Shield number {i} of the old kings", "Plain")).ToList();
        int[] ids(string q) => Enumerable.Range(1, 12).Where(i => q.Contains($"file{i}.json", StringComparison.Ordinal)).ToArray();
        string Answer(string q) => "{\"families\":[" + string.Join(",", ids(q).Select(i => "{\"name\":\"Items C" + i + "\",\"members\":[\"C" + i + "\"],\"how_it_stores_texts\":\"a json\",\"holds_source_language_player_text\":\"yes\",\"where\":\"\",\"what_tells_it\":\"\",\"what_would_confirm\":\"\"}")) + "]}";
        string Merge(string q) => "{\"groups\":[]}";

        // the answer of a window grows with its containers: once one is measured, the windows leave its room in the server's window
        var free = new Said<string>(Answer);
        var roomy = Families.Of(units, "English", PromptPlan.Measured(100000, new Memory { Ratio = 0.3 }), null, free, new Said<string>(Merge), new Said<bool>(_ => true));
        var tight = new Said<string>(Answer);
        var fitted = Families.Of(units, "English", PromptPlan.Measured(1300, new Memory { Ratio = 0.3 }), null, tight, new Said<string>(Merge), new Said<bool>(_ => true));
        double per = tight.Questions.Skip(1).Select(q => PromptBudget.Observed(1300, 0.3).Tokens(Answer(q)) / ids(q).Length).DefaultIfEmpty(0).Max();
        bool everyFits = tight.Questions.Skip(1).All(q => PromptBudget.Observed(1300, 0.3).Tokens(HypothesesQuestion.Instruction("English")) + PromptBudget.Observed(1300, 0.3).Tokens(q) + ids(q).Length * per <= 1300 + 1);
        Program.Check(roomy.Windows < fitted.Windows && everyFits && fitted.Families.Count == 12,
            "a small window leaves room for the answer: more, smaller questions, every container still in one", $"{roomy.Windows} roomy, {fitted.Windows} fitted");

        // a window whose answer was cut at the server's window is asked again in two halves, until it fits: no container is left out
        var cutting = new Said<string>(q => ids(q).Length > 3
            ? throw new QuestionNotRecorded(q, UnityGameTranslator.Manager.Core.Api.AiFailure.DidNotFit, true) { DidNotFit = true }
            : Answer(q));
        var halved = Families.Of(units, "English", PromptPlan.Measured(100000, new Memory { Ratio = 0.3 }), null, cutting, new Said<string>(Merge), new Said<bool>(_ => true));
        Program.Check(halved.Families.Count == 12 && halved.Missing.Count == 0 && cutting.Questions.Any(q => ids(q).Length > 3) && cutting.Questions.Where(q => ids(q).Length <= 3).Sum(q => ids(q).Length) == 12,
            "a window that did not fit is asked in halves: every container answered, nothing missing", $"{halved.Families.Count} families, {cutting.Questions.Count} questions");

        // any other question without an answer is still a gap, said as one
        var refusing = new Said<string>(q => throw new QuestionNotRecorded(q, "the model refused", true));
        var gap = Families.Of(units.Take(3).ToList(), "English", PromptPlan.Measured(100000, new Memory { Ratio = 0.3 }), null, refusing, new Said<string>(Merge), new Said<bool>(_ => true));
        Program.Check(gap.Missing.Count == 1 && refusing.Questions.Count == 1, "a question that was not cut by the window is not split: it is a gap", $"{gap.Missing.Count}");
    }

    public static void Grouping()
    {
        Program.Section("Families: a game's files of a few kinds, one family per kind, judged as such");

        var src = SmartActionPhrases.Sources[0];
        var texts = new CaseTexts("Lantern Keep", src, SmartActionPhrases.Sources[1], SmartActionPhrases.Third, EngineNames.Test);
        var big = SmartActionCases.GameFiles(texts, "French", new[] { 12, 9, 0, 7, 11, 5 }, PromptBudget.Observed(8192, 0.48));
        Program.Check(big.Count > 1 && big.All(c => c.Judge(c.RightReply) is null) && big.All(c => c.Judge(c.WrongReply) is not null),
            "a game too large for one window comes as several, each right answer judged right and each wrong one wrong", $"{big.Count} windows");

        // every container alone: nothing lost, but each kind cut apart — said, and counted as time
        var one = big[0];
        var ids = System.Text.RegularExpressions.Regex.Matches(one.Question, @"^(C\d+) \|", System.Text.RegularExpressions.RegexOptions.Multiline).Select(m => m.Groups[1].Value).ToList();
        using var right = System.Text.Json.JsonDocument.Parse(one.RightReply);
        var holdsOf = right.RootElement.GetProperty("families").EnumerateArray()
            .SelectMany(f => f.GetProperty("members").EnumerateArray().Select(m => (Id: m.GetString()!, Holds: f.GetProperty("holds_source_language_player_text").GetString()!))).ToDictionary(p => p.Id, p => p.Holds);
        string alone = "{\"families\":[" + string.Join(",", ids.Select(id => "{\"name\":\"" + id + "\",\"members\":[\"" + id + "\"],\"how_it_stores_texts\":\"\",\"holds_source_language_player_text\":\"" + holdsOf[id] + "\",\"where\":\"\",\"what_tells_it\":\"\",\"what_would_confirm\":\"\"}")) + "]}";
        Program.Check(one.Judge(alone) is { } why && why.Contains("containers of one kind", StringComparison.Ordinal) && one.OnlyCosts!(alone),
            "every container alone is judged wrong — a kind cut apart — and as time, never as text lost", one.Judge(alone) ?? "");
    }

    public static void Merging()
    {
        Program.Section("Prompt budget: the merge of families in questions that fit, merged again until nothing more joins");

        static RecordedFamily Family(string name, string how, string holds = "yes") => new(name, new[] { name + ".json" }, holds, how, "", "", null, "");
        // forty families: twenty store their texts « a json list », twenty « a csv table »
        var families = Enumerable.Range(1, 40).Select(i => Family($"F{i:00}", i % 2 == 0 ? "a json list of names" : "a csv table of lines")).ToList();
        string Join(string q)
        {
            // the model joins the families of one way of storing that it sees in its question
            var lines = q.Split('\n').Select(l => l.Split(" | ")).Where(p => p.Length == 3).ToList();
            var groups = lines.GroupBy(p => p[2]).Where(g => g.Count() > 1).Select(g => "{\"name\":\"" + g.Key + "\",\"ids\":[" + string.Join(",", g.Select(p => "\"" + p[0] + "\"")) + "]}");
            return "{\"groups\":[" + string.Join(",", groups) + "]}";
        }

        int unitsTotal = 40;
        var mergeAsked = new Said<string>(Join);
        var units = families.Select(f => Unit($"textasset:{f.Name}.json|items[*].name", "Alpha", "Beta")).ToList();
        // the windows answer each container as its own family; the merge then has forty to join
        string Windows(string q) => "{\"families\":[" + string.Join(",", Enumerable.Range(1, unitsTotal).Where(i => q.Contains($"F{i:00}.json", StringComparison.Ordinal)).Select(i =>
            "{\"name\":\"F" + i.ToString("00") + "\",\"members\":[\"C" + i + "\"],\"how_it_stores_texts\":\"" + (i % 2 == 0 ? "a json list of names" : "a csv table of lines") + "\",\"holds_source_language_player_text\":\"yes\",\"where\":\"\",\"what_tells_it\":\"\",\"what_would_confirm\":\"\"}")) + "]}";
        var small = Families.Of(units, "English", PromptPlan.Measured(600, new Memory { Ratio = 0.3 }), null, new Said<string>(Windows), mergeAsked, new Said<bool>(_ => true));
        Program.Check(mergeAsked.Questions.Count > 1 && small.Families.Count == 2 && small.Families.Sum(f => f.Members.Count) == 40,
            "a merge too large for the window is asked in parts, then merged again: the two ways of storing come out as two families, every container in one", $"{mergeAsked.Questions.Count} merges, {small.Families.Count} families");

        var oneAsked = new Said<string>(Join);
        var proto = Families.Of(units, "English", 2500, null, new Said<string>(Windows), oneAsked, new Said<bool>(_ => true));
        Program.Check(oneAsked.Questions.Count <= 1, "the prototype's plan asks the merge once, as the bench recorded it", oneAsked.Questions.Count.ToString());

        // a part of the merge that did not fit is asked in halves, and is no gap
        var cutMerge = new Said<string>(q => q.Split('\n').Length > 6 ? throw new QuestionNotRecorded(q, UnityGameTranslator.Manager.Core.Api.AiFailure.DidNotFit, true) { DidNotFit = true } : Join(q));
        var halved = Families.Of(units, "English", PromptPlan.Measured(100000, new Memory { Ratio = 0.3 }), null, new Said<string>(Windows), cutMerge, new Said<bool>(_ => true));
        Program.Check(halved.Missing.Count == 0 && halved.Families.Sum(f => f.Members.Count) == 40 && halved.Families.Count <= 40,
            "a merge that did not fit is asked in halves: nothing missing, every container still in one family", $"{halved.Families.Count} families, {cutMerge.Questions.Count} merges");
    }
}
