using System.Text.Json;
using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.Extraction.Questions;
using UnityGameTranslator.Manager.Core.GameFiles;

namespace UnityGameTranslator.Manager.Core.Api;

/// <summary>
/// One thing a model is asked in the smart's chain, with the answer that is right and how to tell. The question and the instruction are
/// built by the chain's OWN classes (never written again here), on texts invented for this test: no text of a real game is in a case.
/// </summary>
/// <param name="Action">The kind of action: `routing`, `holes`, `shaping`.</param>
/// <param name="Instruction">The system turn, exactly as the step sends it.</param>
/// <param name="Question">The user turn, exactly as the step sends it.</param>
/// <param name="Schema">The shape the answer must take, as the step asks the server for it (JSON schema).</param>
/// <param name="Judge">The reply read the way the step reads it, then compared with the right answer: null when it is right, the failure otherwise.</param>
/// <param name="RightReply">A reply that is right: what the case is proved against (a case that accepts nothing, or everything, proves nothing).</param>
/// <param name="WrongReply">A reply that is well-formed and wrong.</param>
public sealed record SmartActionCase(string Action, string Name, string Instruction, string Question, string Schema, Func<string, string?> Judge, string RightReply, string WrongReply);

/// <summary>
/// THE SMART'S ACTIONS AS A MODEL IS TESTED ON THEM — what "Model test" asks beyond the translation of a line: does the model hold the
/// questions of the cold chain? Each case is the chain's own question on an invented place, judged by the chain's own reading of the
/// answer. Nothing is judged by taste: an invented place has one right answer.
///
/// Counted from the cases themselves (<see cref="Build"/>), never written down: add a case and the cost a screen announces follows.
/// </summary>
public static class SmartActionCases
{
    private const string Game = "The Lantern Keeper";

    /// <summary>What a reply says: its word, or that it is not the object asked for.</summary>
    private sealed record Said(bool Readable, string Word)
    {
        public static readonly Said Unreadable = new(false, "");
    }

    private static Said AnswerOf(string reply)
    {
        try
        {
            using var doc = JsonDocument.Parse(reply);
            return doc.RootElement.TryGetProperty("answer", out var a) && a.ValueKind == JsonValueKind.String ? new Said(true, a.GetString()!) : Said.Unreadable;
        }
        catch (JsonException) { return Said.Unreadable; }
    }

    private static string Reply(string word) => "{\"answer\":\"" + word + "\"}";

    private static Place Place(string location, params string[] texts) => new()
    {
        Id = "field:UnityEngine.UI.Text:m_Text", Location = location, Texts = texts.ToList(), Paths = texts.Select((_, i) => "Texts[" + i + "]").ToList(),
    };

    private static SmartActionCase Routing(string name, string expected, string wrong, params string[] texts)
    {
        string instruction = RoutingInstruction.Of(Game, "English", "French");
        string question = RoutingQuestion.Of("English", Place("component: UnityEngine.UI.Text, field: m_Text, on 8 objects", texts));
        return new SmartActionCase("routing", name, instruction, question, RoutingQuestion.AnswerSchema,
            reply => AnswerOf(reply) is var a && a.Readable && a.Word == expected ? null : $"answered {(a.Readable ? "\"" + a.Word + "\"" : "something that is not the object asked for")}, the place holds {expected}",
            Reply(expected), Reply(wrong));
    }

    private static SmartActionCase Holes(string name, string[] texts, string[] right, string wrongPiece)
    {
        var unit = new GameUnit { Id = "field:Card:m_description", Texts = texts.ToList(), Path = texts.Select((_, i) => "Texts[" + i + "]").ToList(), Last = texts.Select(_ => "").ToList(), Asset = texts.Select(_ => -1).ToList() };
        string Pieces(IEnumerable<string> p) => JsonSerializer.Serialize(new { pieces = p.ToArray() });
        return new SmartActionCase("holes", name, HolesQuestion.Instruction, HolesQuestion.Of(unit), HolesQuestion.Schema,
            reply => HolesQuestion.Fill(unit, reply, Array.Empty<string>()) is { } filled
                ? (filled.Numbers == right.Length && filled.NoDigit == 0 && filled.NotInTexts == 0 ? null : $"{filled.Numbers} numbers found, {right.Length} are there ({filled.NoDigit} pieces with no digit, {filled.NotInTexts} not in the texts)")
                : "the reply is not the list asked for",
            Pieces(right), Pieces(new[] { wrongPiece }));
    }

    private static SmartActionCase Hidden(string name, bool hidden, params string[] texts)
    {
        var unit = new GameUnit { Id = "field:Dialogue:line", Texts = texts.ToList(), Path = texts.Select((_, i) => "Texts[" + i + "]").ToList(), Last = texts.Select(_ => "").ToList(), Asset = texts.Select(_ => -1).ToList() };
        return new SmartActionCase("shaping", name, ShapingQuestion.Instruction, ShapingQuestion.HiddenPartsQuestion(ShapingQuestion.Facts(unit)), ShapingQuestion.YesNoSchema,
            reply => YesNo.Of(reply) switch
            {
                ShapingAnswer.Unreadable => "the reply is not yes or no",
                var a => (a == ShapingAnswer.Yes) == hidden ? null : $"answered {(a == ShapingAnswer.Yes ? "yes" : "no")}, the texts hold {(hidden ? "hidden parts" : "nothing hidden")}",
            },
            Reply(hidden ? "yes" : "no"), Reply(hidden ? "no" : "yes"));
    }

    /// <summary>The cases, in the order a screen lists them.</summary>
    public static IReadOnlyList<SmartActionCase> Build() => new[]
    {
        // ROUTING — « how many of these texts are written in the source language? »
        Routing("a place of English sentences", "all", "none",
            "Light the lantern before nightfall.", "The keeper is waiting at the gate.", "You cannot carry any more oil.", "Press the button to continue.",
            "The old bridge has been closed.", "Welcome back, traveller.", "Not enough gold.", "The door is locked from the other side."),
        Routing("a place of French sentences, the source being English", "none", "all",
            "Allumez la lanterne avant la nuit.", "Le gardien vous attend à la porte.", "Vous ne pouvez plus porter d'huile.", "Appuyez sur le bouton pour continuer.",
            "Le vieux pont est fermé.", "Bon retour parmi nous, voyageur.", "Pas assez d'or.", "La porte est verrouillée de l'autre côté."),
        Routing("English names and single words", "all", "none",
            "Iron", "Lantern", "Sword of Dawn", "Mira", "Cellar", "Silver Key", "Moth", "Gate"),
        Routing("English mixed with file names and French", "some", "all",
            "Light the lantern.", "UI/Icons/lantern_01.png", "Le gardien vous attend.", "The gate is closed.", "scene_cellar_02", "Not enough gold.", "OnLanternLit", "Pas assez d'or."),

        // HOLES — « copy the pieces the game replaces with a number »
        Holes("pieces replaced by numbers", new[] { "Deal [value1] damage to the nearest enemy.", "Restore [value1] health over [value2] turns.", "Armor +[value1]." }, new[] { "[value1]", "[value2]" }, "damage"),
        Holes("nothing is replaced", new[] { "Start the game", "Quit to the main menu", "Return to the lantern room" }, Array.Empty<string>(), "Start"),

        // SHAPING — « is there anything here the player does not see? »
        Hidden("speaker tags written in the text", true,
            "NPC_keeper|Light the lantern before nightfall.", "NPC_keeper|The gate is closed.", "NPC_mira|Welcome back, traveller.", "NPC_mira|Not enough gold.", "NPC_moth|Flutter."),
        Hidden("plain sentences", false,
            "Light the lantern before nightfall.", "The gate is closed.", "Welcome back, traveller.", "Not enough gold.", "You cannot carry any more oil."),
    };
}
