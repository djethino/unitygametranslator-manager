using UnityGameTranslator.Manager.Core.Install;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>What a translation file holds, counted from the file, and the words of the three ways to start a Smart pass on it (decided by the user, 2026-11-15). A synthetic file: never a game's text.</summary>
internal static class SmartStartChecks
{
    private const string File = """
    {
      "_engine_version": 1, "_uuid": "u-1", "_forked_from": { "site_id": 12 },
      "_fonts": { "a": {}, "b": {}, "c": {} },
      "_font_overrides": [ {}, {} ],
      "_exclusions": [ {} ],
      "_variables": [ {}, {} ],
      "_settings": { "TypewritingDetection": true },
      "_underscored text": { "v": "kept as a line", "t": "V" },
      "_unknown_section": { "x": 1 },
      "one": { "v": "1", "t": "H" }, "two": { "v": "2", "t": "V" }, "three": { "v": "3", "t": "V" }, "four": { "v": "4", "t": "S" },
      "five": { "v": "5", "t": "A" }, "six": { "v": "6", "t": "A" }, "seven": { "v": "7" }, "eight": "bare",
      "nine": { "v": "9", "t": "M" }
    }
    """;

    public static void Words()
    {
        Program.Section("What a translation holds, and the three ways to start on it");
        var held = TranslationHeld.Of(File);
        Program.Check(held is { Validated: 5, Unvalidated: 4, Interface: 1, Fonts: 3, FontRules: 2, ImageReplacements: 0, Exclusions: 1, Variables: 2, HasSettings: true, HasLink: true },
            "lines are counted by who stands behind them (H, V, S validated; A, untagged and bare unvalidated; M the mod's own), sections by what they hold; an underscored name that holds a line is a line, a section nobody knows is not",
            held is null ? "null" : held.ToString());
        Program.Check(TranslationHeld.Of("not json") is null && TranslationHeld.Of("[1,2]") is null, "a file that is not a translation is not counted as an empty one", "");
        Program.Check(held!.Sections().SequenceEqual(new[] { "fonts (3)", "font rules (2)", "exclusions (1)", "variables (2)", "settings" }), "only the sections the file holds are listed, in a fixed order", string.Join(" | ", held.Sections()));

        Program.Check(SmartStarts.Replaces(SmartStart.FromTranslation, held) is null && SmartStarts.Keeps(SmartStart.FromTranslation, held)!.StartsWith("Keeps all 9 lines.", StringComparison.Ordinal),
            "starting from the translation replaces nothing and says that the validated lines are never changed", SmartStarts.Keeps(SmartStart.FromTranslation, held) ?? "");
        Program.Check(SmartStarts.Replaces(SmartStart.ZeroLinesOnly, held) == "Replaces the 9 lines in this game (5 validated, 4 unvalidated)."
                      && SmartStarts.Keeps(SmartStart.ZeroLinesOnly, held) == "Keeps fonts (3), font rules (2), exclusions (1), variables (2) and settings. It stays linked to the published translation.",
            "zero, lines only: the lines are named with their two counts, and what stays is listed", SmartStarts.Replaces(SmartStart.ZeroLinesOnly, held) + " " + SmartStarts.Keeps(SmartStart.ZeroLinesOnly, held));
        Program.Check(SmartStarts.Replaces(SmartStart.ZeroEverything, held) == "Replaces the 9 lines in this game (5 validated, 4 unvalidated), fonts (3), font rules (2), exclusions (1), variables (2) and settings. It becomes a new translation, no longer linked to the published one."
                      && SmartStarts.Keeps(SmartStart.ZeroEverything, held) is null,
            "zero, everything: every section that goes is named, and nothing else is promised to stay", SmartStarts.Replaces(SmartStart.ZeroEverything, held) ?? "");

        var captured = TranslationHeld.Of("""{ "a": { "v": "", "t": "H" }, "b": { "v": "x", "t": "H" } }""")!;
        Program.Check(captured is { Validated: 1, Unvalidated: 1 }, "an H with nothing in it is a text met in the game and not written: nobody stands behind it (the socle's Merge.IsByHand)", captured.ToString());
        var given = SmartStarts.Given("""{ "A": { "v": "a", "t": "V" }, "B": { "v": "b", "t": "H" }, "C": { "v": "c", "t": "S" }, "D": { "v": "d", "t": "A" }, "E": { "v": "", "t": "H" }, "F": { "v": "f", "t": "M" }, "G": "g" }""");
        Program.Check(given is { Count: 3 } && given["A"] == "a" && given["B"] == "b" && given["C"] == "c", "what a pass is given is what a person stands behind (V, H with words, S): not an A, a capture nobody wrote, the mod's interface or a bare line", given is null ? "null" : string.Join(",", given.Keys));
        string folder = Path.Combine(Path.GetTempPath(), "ugt-check-start-" + Guid.NewGuid().ToString("N"));
        try
        {
            Program.Check(SmartStarts.Recorded(folder) == SmartStart.FromTranslation, "a pass that recorded nothing was started from the translation", "");
            SmartStarts.Remember(folder, SmartStart.ZeroLinesOnly);
            Program.Check(SmartStarts.Recorded(folder) == SmartStart.ZeroLinesOnly, "the way a pass was started is kept with it", "");
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }

        // a pass started one way and started again another way: the step that read the person's lines is made again, the answers stay
        string started = Path.Combine(Path.GetTempPath(), "ugt-check-begin-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(started);
            UnityGameTranslator.Manager.Core.Extraction.PhaseStore.Write(started, UnityGameTranslator.Manager.Core.Extraction.SmartOperations.Extraction, new[]
            {
                new UnityGameTranslator.Manager.Core.Extraction.PhaseRecord("placeholders", DateTimeOffset.Now, "a", "b", 1, "x", Array.Empty<string>()),
                new UnityGameTranslator.Manager.Core.Extraction.PhaseRecord("translation", DateTimeOffset.Now, "b", "c", 1, "x", Array.Empty<string>()),
            });
            System.IO.File.WriteAllText(Path.Combine(started, "translation.json"), "{}");
            System.IO.File.WriteAllText(Path.Combine(started, "routing.ledger.jsonl"), "kept");
            Program.Check(!SmartStarts.Begin(started, SmartStart.FromTranslation) && System.IO.File.Exists(Path.Combine(started, "translation.json")), "started the same way again: nothing is undone", "");
            Program.Check(SmartStarts.Begin(started, SmartStart.ZeroLinesOnly), "started another way: the translation step is made again", "");
            var left = UnityGameTranslator.Manager.Core.Extraction.PhaseStore.Read(started);
            Program.Check(!left.ContainsKey("translation") && left.ContainsKey("placeholders") && !System.IO.File.Exists(Path.Combine(started, "translation.json")) && System.IO.File.ReadAllText(Path.Combine(started, "routing.ledger.jsonl")) == "kept",
                "its record and its file go, the steps before it and every answer kept stay", string.Join(",", left.Keys));
            Program.Check(SmartStarts.Recorded(started) == SmartStart.ZeroLinesOnly, "and the new way is the one kept", "");
        }
        finally { if (Directory.Exists(started)) Directory.Delete(started, true); }

        Program.Check(SmartStarts.WhatApplyDoes(SmartStart.FromTranslation, true).StartsWith("Apply completes", StringComparison.Ordinal) && SmartStarts.WhatApplyDoes(SmartStart.ZeroEverything, true).Contains("new translation", StringComparison.Ordinal)
                      && SmartStarts.WhatApplyDoes(SmartStart.FromTranslation, false).Contains("not linked", StringComparison.Ordinal) && !SmartStarts.WhatApplyDoes(SmartStart.FromTranslation, true).Contains("not linked", StringComparison.Ordinal),
            "what Apply will do is said by the way the pass started: completing keeps the link, a new translation is said to be one", SmartStarts.WhatApplyDoes(SmartStart.ZeroLinesOnly, true));
        // the state of the translation step against the start chosen now
        string phased = Path.Combine(Path.GetTempPath(), "ugt-check-phased-" + Guid.NewGuid().ToString("N"));
        try
        {
            var chain = new List<UnityGameTranslator.Manager.Core.Extraction.PhaseRecord>();
            string passed = "start";
            foreach (var phase in UnityGameTranslator.Manager.Core.Extraction.SmartOperations.Extraction.Phases)
            {
                chain.Add(new UnityGameTranslator.Manager.Core.Extraction.PhaseRecord(phase.Id, DateTimeOffset.Now, passed, phase.Id + "!", 1, "x", Array.Empty<string>()));
                passed = phase.Id + "!";
            }

            UnityGameTranslator.Manager.Core.Extraction.PhaseStore.Write(phased, UnityGameTranslator.Manager.Core.Extraction.SmartOperations.Extraction, chain);
            SmartStarts.Remember(phased, SmartStart.FromTranslation);
            Program.Check(UnityGameTranslator.Manager.Core.Extraction.PhaseStates.Of(UnityGameTranslator.Manager.Core.Extraction.SmartOperations.Extraction, phased, SmartStart.FromTranslation)[^1].State == UnityGameTranslator.Manager.Core.Extraction.PhaseState.Done
                          && UnityGameTranslator.Manager.Core.Extraction.PhaseStates.Of(UnityGameTranslator.Manager.Core.Extraction.SmartOperations.Extraction, phased)[^1].State == UnityGameTranslator.Manager.Core.Extraction.PhaseState.Done,
                "the same start as the pass's, or none chosen (a game with no translation): the last step is finished", "");
            var changed = UnityGameTranslator.Manager.Core.Extraction.PhaseStates.Of(UnityGameTranslator.Manager.Core.Extraction.SmartOperations.Extraction, phased, SmartStart.ZeroEverything);
            Program.Check(changed[^1].State == UnityGameTranslator.Manager.Core.Extraction.PhaseState.OtherStart && changed[^2].State == UnityGameTranslator.Manager.Core.Extraction.PhaseState.OtherStart && changed.Take(changed.Count - 2).All(p => p.State == UnityGameTranslator.Manager.Core.Extraction.PhaseState.Done),
                "another start chosen: only the translation and its check are no longer finished", changed[^1].State.ToString());
        }
        finally { if (Directory.Exists(phased)) Directory.Delete(phased, true); }

        // where a person DECIDES, the act that deletes says by what the lines are replaced and that none of the new ones is validated
        Program.Check(SmartStarts.Replaces(SmartStart.ZeroLinesOnly, held, 1021) == "Replaces the 9 lines in this game (5 validated, 4 unvalidated) with the pass's 1,021 lines, none validated."
                      && SmartStarts.Replaces(SmartStart.ZeroEverything, held, 1)!.Contains("with the pass's 1 line, none validated. It becomes a new translation", StringComparison.Ordinal),
            "the confirmation of a start from zero names what replaces the lines, and that none of it is validated", SmartStarts.Replaces(SmartStart.ZeroEverything, held, 1021) ?? "");
        var bare = TranslationHeld.Of("""{ "a": { "v": "x", "t": "V" } }""")!;
        Program.Check(SmartStarts.Keeps(SmartStart.ZeroLinesOnly, bare) is null && SmartStarts.Replaces(SmartStart.ZeroEverything, bare) == "Replaces the 1 line in this game (1 validated, 0 unvalidated). It becomes a new translation.",
            "a file with no section and no identity lists none: nothing is invented, one line is said in the singular", SmartStarts.Replaces(SmartStart.ZeroEverything, bare) ?? "");
        Program.Check(new[] { SmartStart.FromTranslation, SmartStart.ZeroLinesOnly, SmartStart.ZeroEverything }.Select(SmartStarts.Label).Distinct().Count() == 3
                      && SmartStarts.Label(SmartStart.FromTranslation) == "Start from this game's translation",
            "the three starts have three different names", "");
    }
}
