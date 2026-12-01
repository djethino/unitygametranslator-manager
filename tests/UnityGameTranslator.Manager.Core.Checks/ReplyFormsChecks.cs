using System.Net;
using System.Text;
using UnityGameTranslator.Manager.Core.Api;
using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.Extraction.Questions;
using UnityGameTranslator.Manager.Core.GameFiles;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>
/// THE REPLY OF A REAL MODEL, step by step: the object its schema asks for, written however a server writes it (compact, indented, with Windows line ends), read for its VALUE; and a reply that
/// is cut off, or lacks the field the step reads, is no answer — it enters no ledger. The forms of `routing` and `hypotheses-code` are the ones a real server gave on a real pass; the other
/// steps' are written by their schema. Every text here is invented.
/// </summary>
internal static class ReplyFormsChecks
{
    /// <summary>The spacings a server writes the same object in.</summary>
    private static IEnumerable<string> Spaced(string compact)
    {
        // every spacing a real server was seen to write (ReplyShapes), then one more that none was seen to: « { » alone on its line, the rest as it came
        for (int shape = 0; shape < ReplyShapes.Count; shape++) yield return ReplyShapes.Of(compact, shape);
        yield return "{\n" + compact.Substring(1);
    }

    public static void RealShapes()
    {
        Program.Section("Real replies: the spacings a real server wrote, and that a reader takes them all for the same value");

        // 🔴 these are the forms found on a real pass (a 27B model behind a local server), with invented words: the one-word answers had their braces alone on their lines and the key at no,
        // one or two spaces from the margin (three quarters of all of them at none); the selections came compact, on one line with spaces, and indented at the top with a unit per line
        Program.Check(ReplyShapes.Of("{\"answer\":\"some\"}", 3) == "{\n\"answer\": \"some\"\n}" && ReplyShapes.Of("{\"answer\":\"some\"}", 4) == "{\n \"answer\": \"some\"\n}" && ReplyShapes.Of("{\"answer\":\"some\"}", 5) == "{\n  \"answer\": \"some\"\n}",
            "the one-word answers are written with the key at no, one and two spaces from the margin, as the real ones were", ReplyShapes.Of("{\"answer\":\"some\"}", 3));
        Program.Check(ReplyShapes.Of("{\"answer\":\"no\"}", 6) == "{\"answer\": \"no\"}", "and on one line with a space after the colon, as the real yes/no answers were", ReplyShapes.Of("{\"answer\":\"no\"}", 6));

        // a reply the record holds cut off is not repaired by the stand-in: whatever the spacing, it is the bytes the prototype met
        Program.Check(Enumerable.Range(0, ReplyShapes.Count).All(v => ReplyShapes.Of("{\"answer\":\"cut", v) == "{\"answer\":\"cut"),
            "a recorded reply that is not whole JSON is sent as it was recorded", ReplyShapes.Of("{\"answer\":\"cut", 3));

        string selection = "{\"selections\":[{\"unit\":\"U1\",\"keep\":\"all\",\"why\":\"Titles — player-readable (e.g. 'A', 'B')\"},{\"unit\":\"U2\",\"keep\":\"none\",\"why\":\"Identifiers\"}]}";
        Program.Check(ReplyShapes.Of(selection, 7) == "{\n  \"selections\": [\n    {\"unit\": \"U1\", \"keep\": \"all\", \"why\": \"Titles — player-readable (e.g. 'A', 'B')\"},\n    {\"unit\": \"U2\", \"keep\": \"none\", \"why\": \"Identifiers\"}\n  ]\n}"
                      && ReplyShapes.Of(selection, 6) == "{\"selections\": [{\"unit\": \"U1\", \"keep\": \"all\", \"why\": \"Titles — player-readable (e.g. 'A', 'B')\"}, {\"unit\": \"U2\", \"keep\": \"none\", \"why\": \"Identifiers\"}]}",
            "a selection is written as the real ones were: one line with spaces, and indented at the top with a unit on each line (a dash and quotes in the words, written as they are)", ReplyShapes.Of(selection, 7));

        bool allSame = true;
        using var first = System.Text.Json.JsonDocument.Parse(selection);
        for (int shape = 0; shape < ReplyShapes.Count; shape++)
        {
            using var other = System.Text.Json.JsonDocument.Parse(ReplyShapes.Of(selection, shape));
            allSame &= System.Text.Json.JsonSerializer.Serialize(other.RootElement) == System.Text.Json.JsonSerializer.Serialize(first.RootElement);
        }

        Program.Check(allSame && Enumerable.Range(0, ReplyShapes.Count).All(s => PassReplies.Why("selection", ReplyShapes.Of(selection, s)) is null),
            "every spacing says the same thing, and every one is read by the step that reads selections (the field `why` the real replies carry is ignored, not refused)", "");
    }

    public static void Values()
    {
        Program.Section("Real replies, step by step: the value is read, whatever the spacing");

        string[] forms;

        forms = Spaced("{\"answer\":\"all\"}").ToArray();
        Program.Check(forms.All(f => PassReplies.Why("routing", f) is null && RoutingAnswer.WordOf(f) == "all"), "routing: all, some, none read from the object, in every spacing", "");
        Program.Check(PassReplies.Why("routing", "{\n\"answer\": \"ALL\"\n}") is not null && PassReplies.Why("routing", "all") is not null && PassReplies.Why("routing", "{\"answer\":\"maybe\"}") is not null,
            "…and a word that is not one of the three, or no object, is no answer", "");

        foreach (var step in new[] { "hypotheses-code", "shaping", "wrap", "lexicon" })
        {
            Program.Check(Spaced("{\"answer\":\"yes\"}").All(f => PassReplies.Why(step, f) is null && YesNo.Of(f) == ShapingAnswer.Yes) && Spaced("{\"answer\":\"no\"}").All(f => YesNo.Of(f) == ShapingAnswer.No),
                $"{step}: yes and no read from the object, in every spacing", "");
        }

        Program.Check(YesNo.Of("{\"answer\":\"Yes\"}") == ShapingAnswer.Yes && YesNo.Of("{\"answer\":\" no \"}") == ShapingAnswer.No && YesNo.Of("{\"answer\":\"maybe\"}") == ShapingAnswer.Unreadable && YesNo.Of("{\"answer\":\"\"}") == ShapingAnswer.Unreadable,
            "a yes or a no in capitals or with spaces is still one; any other word is NO answer, never a no", YesNo.Of("{\"answer\":\"maybe\"}").ToString());

        // hypotheses: a window's families, the way a real server writes them
        string window = "{\"families\":[{\"name\":\"Rooms\",\"members\":[\"C1\",\"C2\"],\"how_it_stores_texts\":\"a table\",\"holds_source_language_player_text\":\"yes\",\"where\":\"column 2\",\"what_tells_it\":\"names\",\"what_would_confirm\":\"x\"}]}";
        var nameOf = new Dictionary<string, string> { ["C1"] = "first", ["C2"] = "second" };
        Program.Check(Spaced(window).All(f => PassReplies.Why("hypotheses", f) is null && Families.ReadWindow(f, nameOf) is { Unreadable: null } r && r.Families.Count == 1 && r.Families[0].Members.SequenceEqual(new[] { "first", "second" }) && r.Families[0].Holds == "yes"),
            "hypotheses: the families of a window read in every spacing, members mapped to the containers", "");
        string merge = "{\"groups\":[{\"name\":\"All\",\"ids\":[\"F1\",\"F2\"]}]}";
        var two = new[] { new RecordedFamily("a", new[] { "x" }, "yes"), new RecordedFamily("b", new[] { "y" }, "yes") };   // (two that say the same: a group of disagreeing parts is refused, FamiliesChecks)
        Program.Check(Spaced(merge).All(f => PassReplies.Why("hypotheses-merge", f) is null && Families.Merge(two, f, out var bad) is { Count: 1 } && bad is null),
            "hypotheses-merge: the groups read in every spacing", "");

        // selection, transforms, holes: the field each reads
        Program.Check(Spaced("{\"selections\":[{\"unit\":\"U1\",\"keep\":\"all\"}]}").All(f => PassReplies.Why("selection", f) is null), "selection: the list of selections is there in every spacing", "");
        string transforms = "{\"transforms\":[{\"op\":\"regex_replace\",\"pattern\":\"^npc_\",\"with\":\"\"}]}";
        Program.Check(Spaced(transforms).All(f => PassReplies.Why("shaping-transforms", f) is null && TextTransforms.Read(f, out _) is { Count: 1 }), "shaping-transforms: the transforms read in every spacing", "");
        var unit = new GameUnit { Id = "u", Texts = new List<string> { "Deal [value1] damage" }, Path = new List<string> { "p" }, Last = new List<string> { "" }, Asset = new List<int> { -1 } };
        Program.Check(Spaced("{\"pieces\":[\"[value1]\"]}").All(f => PassReplies.Why("holes", f) is null && HolesQuestion.Fill(unit, f, Array.Empty<string>()) is { Numbers: 1 }), "holes: the pieces copied read in every spacing", "");
        Program.Check(PassReplies.Why("translation", "Bonjour \"monde\"\nsalut") is null && PassReplies.Why("glossary", "*Cœur*") is null, "translation and glossary are free text: nothing to read in them", "");
    }

    public static void NotAnAnswer()
    {
        Program.Section("A reply that cannot be read enters no ledger");

        var cases = new (string Step, string Reply)[]
        {
            ("routing", "{\"answer\": \"al"), ("hypotheses-code", "{\"answer\":"), ("hypotheses", "{\"families\":[{\"name\":\"Ro"), ("hypotheses", "{\"names\":[]}"), ("hypotheses-merge", "{\"groups\":"),
            ("selection", "{\"selections\":[{\"unit\":\"U1\""), ("shaping-transforms", "{\"transforms\":{}}"), ("holes", "{\"pieces\":\"[value1]\"}"), ("wrap", "yes"), ("lexicon", "{\"answer\":\"perhaps\"}"),
        };
        foreach (var (step, reply) in cases)
            Program.Check(PassReplies.Why(step, reply) is { } why && why.Length > 0, $"{step}: a reply cut off or with no field to read is no answer", reply);

        string folder = Path.Combine(Path.GetTempPath(), "ugt-check-replyforms-" + Guid.NewGuid().ToString("N"));
        try
        {
            var ledger = new QuestionLedger(folder);
            var asker = new PassAsker(ledger, "routing", "m", "none", "r", 1, null, _ => "{\"answer\": \"al") { Reads = r => PassReplies.Why("routing", r) };
            Exception? thrown = null;
            try { asker.Ask("a question"); } catch (QuestionNotRecorded ex) { thrown = ex; }
            Program.Check(thrown is not null && ledger.Read("routing", out _).Count == 0 && asker.Asked == 0, "the unreadable reply is no answer: nothing is kept, and the question stays to be asked again", thrown?.Message ?? "no exception");
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    public static void Truncated()
    {
        Program.Section("A reply cut at the length limit is a fact, never read half");

        static HttpResponseMessage Sse(params string[] lines) => new(HttpStatusCode.OK) { Content = new StringContent(string.Join("\n\n", lines) + "\n\n", Encoding.UTF8, "text/event-stream") };
        static string Words(string text) => "data: {\"choices\":[{\"delta\":{\"content\":" + System.Text.Json.JsonSerializer.Serialize(text) + "}}]}";
        var streaming = new CutByLength { Respond = _ => Sse(Words("{\"answer\": \"al"), "data: {\"choices\":[{\"delta\":{},\"finish_reason\":\"length\"}]}", "data: [DONE]") };
        var probe = new AiServerProbe(new HttpClient(streaming, false), () => new HttpClient(streaming, false));
        var reply = probe.AskStructuredAsync("http://127.0.0.1:1", "m", "i", "q", "{\"type\":\"object\"}", "none").GetAwaiter().GetResult();
        Program.Check(reply.Reply is null && reply.Failure?.Kind == AiFailureKind.Truncated && reply.Refusal == "The question and its answer did not fit in the model's context window on the AI server.",
            "a streamed answer that stopped at the length limit is a failure, not half an answer — and with nothing reasoned, the context window is named", reply.Refusal ?? reply.Reply ?? "");

        var whole = new CutByLength { Respond = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"choices\":[{\"message\":{\"content\":\"{\\\"answer\\\": \\\"al\"},\"finish_reason\":\"length\"}]}", Encoding.UTF8, "application/json") } };
        var other = new AiServerProbe(new HttpClient(whole, false), () => new HttpClient(whole, false));
        var again = other.AskStructuredAsync("http://127.0.0.1:1", "m", "i", "q", "{\"type\":\"object\"}", "none").GetAwaiter().GetResult();
        Program.Check(again.Reply is null && again.Failure?.Kind == AiFailureKind.Truncated, "…and so is one sent whole", again.Refusal ?? "");
        Program.Check((again.Failure! with { Screen = "Smart defaults" }).Sentence == "The question and its answer did not fit in the model's context window on the AI server. Give the model a larger context on the server, or choose another model for this step in Smart defaults.",
            "in a pass the sentence says what to change — not the reasoning level when nothing was reasoned", (again.Failure! with { Screen = "Smart defaults" }).Sentence);
        var reasoned = again.Failure! with { Screen = "Smart defaults", Characters = 40, ReasoningCharacters = 9000 };
        Program.Check(reasoned.Sentence == "The answer was cut at its length limit. Lower the reasoning level or choose another model for this step in Smart defaults.",
            "a model that reasoned before it was cut is told to reason less", reasoned.Sentence);
    }

    private sealed class CutByLength : HttpMessageHandler
    {
        public Func<int, HttpResponseMessage> Respond { get; set; } = _ => throw new InvalidOperationException();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(Respond(0));
    }

    public static void Incomplete()
    {
        Program.Section("A phase with a question that has no answer is not done");

        string folder = Path.Combine(Path.GetTempPath(), "ugt-check-incomplete-" + Guid.NewGuid().ToString("N"));
        try
        {
            var writer = new PhaseWriter(folder, SmartOperations.Extraction, _ => "m/recommended");
            var result = new PhaseResult(new[] { "A" }, new[] { (IReadOnlyList<string>)new[] { "x" } });
            writer.Reached(new PhaseReport("families", "g0", "g1", 3, "families: 3", result));
            // 🔴 the pass goes on over a phase with questions unanswered (the prototype did), and says so: the phase is not done and the end of the pass names it
            writer.Reached(new PhaseReport("filter", "g1", "g2", 5, "routing: 5", result, Unanswered: 2));
            var states = PhaseStates.Of(SmartOperations.Extraction, folder);
            Program.Check(writer.Incomplete.SequenceEqual(new[] { ("filter", 2) }) && states[1].State == PhaseState.Failed && states[1].Record!.Failure == "The AI server did not answer 2 questions." && states[0].State == PhaseState.Done,
                "a phase reached with two questions the server did not answer does not stop the pass: it is not done, it says so, and the writer names it", states[1].Record?.Failure ?? "");

            // 🔴 a phase whose only gaps are the MODEL's is done, and keeps what it left for the person to read (user, 2026-11-22)
            var modelLeft = new[] { new LeftQuestion("translation", "", true, "Unusable after 1 requests"), new LeftQuestion("translation", "ID: '", true, "Unusable after 1 requests") };
            writer.Reached(new PhaseReport("formatting", "g2", "g3", 4, "shaping: 4", result));
            writer.Reached(new PhaseReport("placeholders", "g3", "g4", 0, "holes", result));
            writer.Reached(new PhaseReport("translation", "g4", "g5", 7, "file", null, Unanswered: 0, Left: modelLeft));
            var after = PhaseStates.Of(SmartOperations.Extraction, folder);
            Program.Check(after[4].State == PhaseState.Done && after[4].Record!.Left!.Count == 2 && after[4].Record!.Failure is null,
                "a phase the model left two texts in is FINISHED, and its record keeps the two texts", $"{after[4].State} {after[4].Record?.Left?.Count}");
            var card = SmartCard.Steps(SmartOperations.Extraction, after, new Dictionary<string, int> { ["translation"] = 9 }, RunScope.None, null, null);
            Program.Check(card[4].State == "Finished · 2 texts not translated" && card[4].LeftEffect == "They stay untranslated in the game." && card[4].Gestures.Any(g => g.Verb == "Ask again (2)" && g.Scope == "Asks only these 2 questions again. Nothing else is redone."),
                "its line says how many texts are not translated and what it changes, and offers to ask only those again", $"{card[4].State} | {string.Join(",", card[4].Gestures.Select(g => g.Verb))}");
            Program.Check(card[1].Gestures.Any(g => g.Verb == "Ask again (2)") || card[1].Gestures.Any(g => g.Verb == "Continue"),
                "a phase the server left questions in offers to ask them again", string.Join(",", card[1].Gestures.Select(g => g.Verb)));
            Program.Check(states[2].WhyNotNow == "Run Text filter first." && PhaseStore.ReadResult(folder, "filter") is null,
                "a phase is not run ALONE on top of one that is not done, and no result is written for what is not finished", states[2].WhyNotNow ?? "");

            writer.Reached(new PhaseReport("filter", "g1", "g2", 5, "routing: 5", result));
            Program.Check(PhaseStates.Of(SmartOperations.Extraction, folder)[1].State == PhaseState.Done, "run again with every question answered, the phase is done", "");
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }
}
