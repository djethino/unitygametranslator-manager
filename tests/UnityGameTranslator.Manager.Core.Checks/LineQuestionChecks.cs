using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>One line of the cold translation: the tokens protected as slots, the note, the key, and what comes of asking the socle. Every text here is invented.</summary>
internal static class LineQuestionChecks
{
    private static ModelJob Job() => new()
    {
        Instructions = (markers, type) => "Translate to French.",
        Temperature = 0,
        RepairTemperature = 0.3,
        Attempts = 2,
    };

    public static void Asking()
    {
        Program.Section("Line question: tokens protected as slots, a note, the key, and the socle's way of asking");

        var tokens = LineQuestion.Ordered(new[] { "#Name#", "#NameLong#", "[value]" });
        Program.Check(tokens[0] == "#NameLong#", "the game's tokens are protected longest first, so a token that holds another is protected whole", string.Join(", ", tokens));

        string sent = LineQuestion.Protect("#NameLong# meets #Name# at [value] and #Name# again", tokens, out var map);
        Program.Check(sent == "[!STR*0] meets [!STR*2] at [!STR*1] and [!STR*2] again" && map.SequenceEqual(new[] { "#NameLong#", "[value]", "#Name#" }),
            "each distinct token becomes one slot, numbered in the order of the token list (longest first), the same token the same slot", sent);
        Program.Check(LineQuestion.Unprotect("[!STR*0] voit [!STR*2] à [!STR*1]", map) == "#NameLong# voit #Name# à [value]", "and the answer has its tokens back", "");

        string already = LineQuestion.Protect("[!STR*1] gives #Name#", tokens, out var shifted);
        Program.Check(already == "[!STR*1] gives [!STR*2]" && shifted[0] is null && shifted[1] is null && shifted[2] == "#Name#",
            "a slot the text already holds keeps its number and the tokens are numbered after it, its place in the map left empty", already);
        Program.Check(LineQuestion.TokenNote("#Name# hi", tokens) == "In this text, [!STR*0] stands for the game's #Name#." && LineQuestion.TokenNote("no token", tokens) is null
                      && LineQuestion.TokenNote("#Name# and [value]", tokens) == "In this text, [!STR*0] stands for the game's [value], [!STR*1] stands for the game's #Name#.",
            "a slot is said what it stands for, in the token's own name; a text with no token has no note", LineQuestion.TokenNote("#Name# and [value]", tokens) ?? "");

        string key = LineQuestion.Key("Hello", "A note.");
        Program.Check(LineQuestion.Key("Hello", null) == "Hello" && LineQuestion.Split(key) == ("Hello", "A note.") && LineQuestion.Split("Hello") == ("Hello", null) && key.Contains(LineQuestion.NoteMark)
                      && LineQuestion.Join(null, "a", null, "b") == "a\nb" && LineQuestion.Join(null, null) is null,
            "a note is part of the question: the key holds both, and a line with none keeps its bare key", key.Replace(LineQuestion.NoteMark, '|'));

        // the socle's way, through a stand-in server
        var seen = new List<IReadOnlyList<ChatMessage>>();
        ChatSend echo = (messages, t, max, seed) => { seen.Add(messages); return messages[1].Content.Replace("Hello", "Bonjour"); };
        var ok = LineAsker.Ask("#Name# says Hello", "In this text, [!STR*0] stands for the game's #Name#.", tokens, Job(), echo);
        Program.Check(ok.Text == "#Name# says Bonjour" && ok.Outcome == LineOutcome.Translated && seen[0][0].Content.EndsWith("\nIn this text, [!STR*0] stands for the game's #Name#.", StringComparison.Ordinal)
                      && seen[0][1].Content == "[!STR*0] says Hello",
            "the tokens go as slots, the note follows the instructions, the answer comes back with its tokens", ok.Text ?? ok.Outcome.ToString());

        var declined = LineAsker.Ask("data/path.asset", null, tokens, Job(), (m, t, max, seed) => Prompts.SkipMarker);
        Program.Check(declined.Text == "data/path.asset" && declined.Outcome == LineOutcome.Declined, "a line the model declines is the source as it is: nothing to translate", declined.Outcome.ToString());
        var silent = LineAsker.Ask("Hello", null, tokens, Job(), (m, t, max, seed) => null);
        Program.Check(silent.Text is null && silent.Outcome == LineOutcome.NoAnswer, "a server that gives nothing is no answer: no text, and the outcome says why", silent.Outcome.ToString());
        var broken = LineAsker.Ask("#Name# says Hello", null, tokens, Job(), (m, t, max, seed) => "Il dit bonjour");
        Program.Check(broken.Text is null && broken.Outcome == LineOutcome.Refused && broken.Requests >= 2, "an answer that loses a slot is refused after its attempts, never taken", $"{broken.Outcome} after {broken.Requests}");
    }
}
