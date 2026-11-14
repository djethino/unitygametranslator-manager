using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>A word begun in one script and ended in another, and the lines asked again for it. Every text here is invented.</summary>
internal static class MixedWordsChecks
{
    public static void Asking()
    {
        Program.Section("Mixed words: a word half in one script, half in another");

        var hindi = Writing.ScriptsOf(Languages.ScriptOf("Hindi"));
        Program.Check(hindi.Contains("Deva"), "the target's scripts come from the catalogue, not from the code", string.Join(",", hindi));

        // « म » is Devanagari: « मarrow » for `Marrow` is begun in the target's script and ended in the source's, and « arrow » is no word of the line
        string mixed = "मarrow";
        Program.Check(MixedWordsRepass.Of("Marrow", mixed, hindi).SequenceEqual(new[] { mixed }), "a word begun in the target's script and ended in the source's is mixed", string.Join("|", MixedWordsRepass.Of("Marrow", mixed, hindi)));
        Program.Check(!MixedWordsRepass.Of("Marrow", "मैरो", hindi).Any() && !MixedWordsRepass.Of("Marrow", "Marrow", hindi).Any(), "a word whole in one script is not", "");
        Program.Check(!MixedWordsRepass.Of("Discord", "डिसDiscord", hindi).Any(), "a word of the source kept whole beside the target's letters is none: a name left as written", "");
        Program.Check(!MixedWordsRepass.Of("Marrow <b>now</b> [!v*0]", "<b>म</b> now", hindi).Any(), "tags and slots are no words", "");

        // a part in a THIRD script glued to the target's letters is such a word too
        string third = "पिलгрим";
        Program.Check(MixedWordsRepass.Of("pilgrim", third, hindi).Any() && !MixedWordsRepass.Of("pilgrim", third, Array.Empty<string>()).Any(),
            "a part in a third script inside the target's letters is mixed, when the target's scripts are known", "");

        Program.Check(MixedWordsRepass.Settled("Marrow", "मैरो", hindi) && !MixedWordsRepass.Settled("Marrow", mixed, hindi) && !MixedWordsRepass.Settled("Marrow", "Marrow", hindi) && !MixedWordsRepass.Settled("Marrow", null, hindi),
            "an answer settles the line when it is a translation with no mixed word, never the text itself", "");
        Program.Check(MixedWordsRepass.Note(new[] { mixed, "x\"y" }) == "Write every word whole, in one script: an earlier answer wrote \"" + mixed + "\", \"x\\\"y\", a word begun in one script and ended in another.",
            "the note names the words and never quotes the earlier answer", MixedWordsRepass.Note(new[] { mixed }));

        // the attempts: the first as the job says, the next ones at the repair temperature with a seed of their own
        var job = new ModelJob { Temperature = 0, Seed = 7, RepairTemperature = 0.3, RepairSeed = null, Attempts = 3 };
        var second = MixedWordsRepass.AttemptJob(job, 1);
        var third2 = MixedWordsRepass.AttemptJob(job, 2);
        var seeded = MixedWordsRepass.AttemptJob(new ModelJob { Temperature = 0, Seed = 7, RepairTemperature = 0.3, RepairSeed = 100, Attempts = 3 }, 2);
        Program.Check(MixedWordsRepass.AttemptJob(job, 0) == job && second.Temperature == 0.3 && second.Seed == 8 && third2.Seed == 9 && seeded.Seed == 102
                      && MixedWordsRepass.IsAttempt("mix2", out int a0) && a0 == 0 && MixedWordsRepass.IsAttempt("mix2:2", out int a2) && a2 == 2 && !MixedWordsRepass.IsAttempt("mix2:3", out _) && !MixedWordsRepass.IsAttempt("small", out _),
            "the first attempt is the job's, the next at the repair temperature with seeds of their own, and no fourth", $"{second.Temperature} {second.Seed} {third2.Seed} {seeded.Seed}");
        Program.Check(MixedWordsRepass.AttemptName(0) == "mix2" && MixedWordsRepass.AttemptName(2) == "mix2:2", "each attempt is a question of its own for the ledger", "");

        // in the pass
        var keys = new[] { "Marrow", "Nectar", "Plain text", "Same", "Marrow again" };
        var lines = new Dictionary<string, string>
        {
            ["Marrow"] = mixed, ["Nectar"] = "नectar", ["Plain text"] = "सादा", ["Same"] = "Same", ["Marrow again"] = "मarrow again",
        };
        var calls = new List<(string Attempt, string Payload)>();
        string? Ask(string attempt, string payload)
        {
            calls.Add((attempt, payload));
            var (key, _) = LineQuestion.Split(payload);
            return (key, attempt) switch
            {
                ("Marrow", "mix2") => "मैरो",                           // whole at once
                ("Nectar", "mix2") => "नectar",                                         // given back mixed
                ("Nectar", "mix2:1") => null,                                                 // nobody
                ("Nectar", "mix2:2") => "नेक्टार",       // whole at the third
                ("Marrow again", _) => "Marrow again",                                       // the text itself
                _ => null,
            };
        }

        var played = new Dictionary<string, string>(lines);
        var counts = MixedWordsRepass.Run(keys, k => k == "Same", k => k == "Nectar", played, hindi, Ask);
        Program.Check(counts.Lines == 3 && counts.Kept == 2 && counts.HadNote == 1 && counts.Asked == 1 + 3 + 3,
            "each mixed line is asked until its answer has none, three times at most: two kept, the one given back as written is not", counts.ToString());
        Program.Check(played["Marrow"] == "मैरो" && played["Nectar"] == "नेक्टार" && played["Marrow again"] == "मarrow again" && played["Same"] == "Same",
            "a kept answer replaces the line, a refused one leaves it, a line given back as the text is left alone", "");
        Program.Check(calls.Select(c => c.Attempt).SequenceEqual(new[] { "mix2", "mix2", "mix2:1", "mix2:2", "mix2", "mix2:1", "mix2:2" }),
            "the texts go in the order of their text, a text's attempts stopping at the first that settles it", string.Join(",", calls.Select(c => c.Attempt)));
        Program.Check(calls[0].Payload == LineQuestion.Key("Marrow", MixedWordsRepass.Note(new[] { mixed })), "each question is the text and a note naming its mixed word", calls[0].Payload.Replace(LineQuestion.NoteMark, '|'));
    }
}
