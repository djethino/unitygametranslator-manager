using UnityGameTranslator.Manager.Core.Api;
using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>The smart's actions as a model is tested on them: every case accepts its right answer, refuses a wrong one and an unreadable one, so none is decoration.</summary>
internal static class SmartActionCasesChecks
{
    public static void Cases()
    {
        Program.Section("Smart action cases: what a model is asked beyond a translation");

        var cases = SmartActionCases.Build("English", "French");
        Program.Check(cases.Select(c => c.Action).Distinct().OrderBy(a => a, StringComparer.Ordinal).SequenceEqual(new[] { "glossary", "holes", "hypotheses", "routing", "selection", "shaping", "translation" }),
            "the actions covered are counted from the cases", string.Join(", ", cases.Select(c => c.Action).Distinct()));
        foreach (var c in cases)
        {
            string right = c.Judge(c.RightReply) ?? "accepted", wrong = c.Judge(c.WrongReply) ?? "accepted", unreadable = c.Judge("I think it is yes.") ?? "accepted";
            Program.Check(right == "accepted" && wrong != "accepted" && unreadable != "accepted",
                $"{c.Action} / {c.Name}: the right reply is accepted, a wrong one and an unreadable one are refused", $"right: {right} | wrong: {wrong} | unreadable: {unreadable}");
        }
        Program.Check(cases.All(c => c.Instruction.Length > 40 && c.Question.Length > 20 && (c.Schema.StartsWith("{\"type\":\"object\"", StringComparison.Ordinal) || c.Schema.Length == 0 && PassSteps.Of(c.Step)!.Free)),
            "each case carries the instruction, the question and the schema exactly as its step sends them (a line of the translation has none: it is answered in free text)", "");
        var steps = cases.Select(c => c.Step).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
        Program.Check(steps.SequenceEqual(new[] { "glossary", "holes", "hypotheses", "hypotheses-code", "hypotheses-merge", "lexicon", "routing", "selection", "shaping", "shaping-transforms", "translation", "wholes", "wrap" }),
            "every step of the pass that can be asked has a case, so each can be tried alone", string.Join(", ", steps));
        Program.Check(cases.GroupBy(c => c.Step).All(g => g.Count() >= 2), "a step is tried on at least two cases", string.Join(", ", cases.GroupBy(c => c.Step).Select(g => g.Key + " " + g.Count())));
        Program.Check(cases.GroupBy(c => c.Action).All(g => g.Count() >= 2), "an action is tried on at least two cases, so one lucky answer does not say a model holds it", string.Join(", ", cases.GroupBy(c => c.Action).Select(g => g.Key + " " + g.Count())));

        // 🔴 EVERY LANGUAGE WRITTEN is held the same way (2026-11-23): each source with each target, and a target nobody wrote facts for
        var pairs = SmartActionPhrases.Sources.SelectMany(s => SmartActionPhrases.Targets.Select(f => f.Language).Append("Swedish").Select(target => (s.Language, target))).ToList();
        var faults = new List<string>();
        foreach (var (source, target) in pairs)
        {
            var all = SmartActionCases.Build(source, target);
            foreach (var c in all)
                if (c.Judge(c.RightReply) is { } refused || c.Judge(c.WrongReply) is null || c.Judge("I think it is yes.") is null)
                    faults.Add($"{source}>{target} {c.Step}/{c.Name}: right {c.Judge(c.RightReply) ?? "accepted"}, wrong {(c.Judge(c.WrongReply) is null ? "accepted" : "refused")}");
            bool written = SmartActionPhrases.TargetOf(target) is not null;
            // a target with facts: judged on them, no mark; one with none: terms and names asked all the same, on their shape, marked by the model; the lexicon only where lines are written
            var writing = all.Where(c => c.Step is "glossary" or "wholes" or "lexicon").ToList();
            if (written && (writing.Count == 0 || writing.Any(c => c.Rating is not null))) faults.Add($"{source}>{target}: a target with facts is not judged on them");
            var shaped = writing.Where(c => c.Step != "lexicon").ToList();
            var lexicon = writing.Where(c => c.Step == "lexicon").ToList();
            if (!written && (!shaped.Any(c => c.Step == "glossary") || !shaped.Any(c => c.Step == "wholes") || shaped.Any(c => c.Rating is null || c.Context.TargetLanguage != target)))
                faults.Add($"{source}>{target}: a target with no facts does not get its terms and names asked in it, checked on their shape and marked");
            if (!written && shaped.Any(c => c.Rating!.TextOf(c.RightReply) is null || c.Rating.TextOf(c.WrongReply) is not null)) faults.Add($"{source}>{target}: what is marked is not the answer of the right shape");
            // …and its lexicon in a target whose lines are written, never the source of the question, the language named in the case
            if (!written && (lexicon.Count != 2 || lexicon.Any(c => c.Context.TargetLanguage == target || c.Context.TargetLanguage == c.Context.SourceLanguage || SmartActionPhrases.TargetOf(c.Context.TargetLanguage) is null
                                                                    || !c.Name.Contains("asked in " + c.Context.TargetLanguage, StringComparison.Ordinal))))
                faults.Add($"{source}>{target}: a target with no facts does not get its lexicon asked in a written target, named");
            if (all.Where(c => c.Step is "glossary" or "wholes" or "lexicon").Any(c => c.Context.SourceLanguage != (target == "English" ? "French" : "English"))) faults.Add($"{source}>{target}: a case that writes in the target is not asked from English (from French into English)");
            if (all.Where(c => c.Step is not ("glossary" or "wholes" or "lexicon")).Any(c => c.Context.SourceLanguage != source)) faults.Add($"{source}>{target}: a case that reads the game is not asked in its language");
        }
        Program.Check(faults.Count == 0, $"every case of every source and target written ({pairs.Count} pairs) accepts its right reply and refuses a wrong one; the cases that write are asked from English, only where facts are written", string.Join(" | ", faults.Take(6)));
        Program.Check(SmartActionPhrases.Sources.All(s => new[] { "en", "fr", "es", "ru", "zh", "ja", "ko", "ar" }.Contains(s.Code)),
            "the sources written are among the eight decided (en fr es ru zh ja ko ar)", string.Join(", ", SmartActionPhrases.Sources.Select(s => s.Code)));
        foreach (var s in SmartActionPhrases.Sources)
            Program.Check(s.Sentences.Length == 8 && s.Names.Length == 8 && s.Short.Length == 3 && s.Holes.Length == 3 && s.Holes.All(h => h.Contains("[value1]")) && s.Holes.Any(h => h.Contains("[value2]"))
                          && s.Actions.Length == 3 && s.Items.Length == 4 && s.Menu.Length == 4 && s.Terms.Length == 4 && s.Broken.Length == 4 && s.Broken.Count(b => b.Contains('\n')) == 3
                          && s.Letter.Count(c => c == '\n') >= 2 && s.SentenceCut.Count(c => c == '\n') == 2 && s.SlotLine.Contains("{0}") && s.TagLine.Contains("<b>") && s.TagLine.Contains("</b>") && s.BreakLine.Contains('\n')
                          && s.Holes.Any(h => h.Contains(s.HolesWord)) && s.Actions.Any(a => a.Contains(s.ActionsWord)),
                $"the phrasebook of {s.Language} holds every text the cases need, in its shape", s.Code);
    }
}
