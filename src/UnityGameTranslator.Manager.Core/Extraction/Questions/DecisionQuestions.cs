using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Extraction.Questions;

/// <summary>A closed question as a DECISION model is asked it: the text it decides on (<c>state</c>) and the typed question (<c>type</c>, <c>instructions</c>, <c>criteria</c>).</summary>
public sealed record DecisionQuestion(string State, JsonObject Question);

/// <summary>
/// THE CLOSED QUESTIONS AS A DECISION MODEL READS THEM — the one place their words are written. A decision model (Ollama's and llama.cpp's <c>POST /v1/systemone</c>, the « Jev »
/// format) writes no text: it is given a state and a typed question, and returns the probability of each answer. It reads no long instruction, so what the chain's system turn says
/// is said here in the answers' own descriptions (<c>criteria</c>).
///
/// Measured on the routing corpus (21 games), on the code of each game, on the questions two real passes recorded and on the cases of Smart defaults (analyse/smart-poc-pistes.md
/// §8 bis): each wording here is the one that held, the others are named there with why they were dropped. The answer handed back to the chain is the JSON the chain already reads
/// (<see cref="RoutingQuestion.AnswerSchema"/>, <see cref="ShapingQuestion.YesNoSchema"/>), so nothing after the question changes.
/// </summary>
public static class DecisionQuestions
{
    /// <summary>What a closed question's last line ends with when a writing model is told how to answer; a decision model writes nothing, so it is not sent.</summary>
    private const string AnswerYesOrNo = " Answer yes or no.";

    /// <summary>
    /// The decision question for one question of a closed step, or null when the step is not closed or the question does not end with the question itself (then the general
    /// model answers it). <paramref name="sent"/> is the question as the chain sends it (the number of a draw already taken off: <see cref="AskedRoutes.Sent"/>).
    /// </summary>
    public static DecisionQuestion? For(string step, string sent, PassContext context)
    {
        if (PassSteps.Of(step) is not { Closed: true }) return null;
        string q = Spaces.TrimSpacesEnd(sent.Replace("\r", ""));
        if (step == "routing") return new DecisionQuestion(q, Routing(context.SourceLanguage));

        int cut = q.LastIndexOf('\n');
        string last = cut < 0 ? q : q[(cut + 1)..], state = cut < 0 ? "" : Spaces.TrimSpacesEnd(q[..cut]);
        if (last.EndsWith(AnswerYesOrNo, StringComparison.Ordinal)) last = last[..^AnswerYesOrNo.Length];
        if (!last.EndsWith('?')) return null;
        return new DecisionQuestion(state, step == "shaping" ? Shaping() : new JsonObject { ["type"] = "noul", ["instructions"] = last });
    }

    /// <summary>
    /// Language detection: how many of the place's texts are written for a person to read in the source language. « Written in the language » alone had every decision model keep
    /// a bag of the engine's names made of English words (wording n° 0 in the bench); « written for a person to read » set it aside on the largest model.
    /// </summary>
    public static JsonObject Routing(string source) => new()
    {
        ["type"] = "choice",
        ["instructions"] = $"These texts are stored in one place of a video game's files. How many of them are {source} text written for a person to read: sentences, names, titles, single words?",
        ["criteria"] = new JsonObject
        {
            ["all"] = $"All of the texts, or nearly all, are {source} text written for a person to read.",
            ["some"] = $"Some of the texts are {source} text written for a person to read, mixed with texts that are not: other languages, identifiers, file names, code.",
            ["none"] = $"None of the texts is {source} text written for a person to read: they are another language, or identifiers, file names, code.",
        },
    };

    /// <summary>
    /// Text formatting: the chain's own question, and what « no » covers said in the answers. Asked as written, a text that is an identifier and nothing else was answered yes (true to
    /// the letter: a player never sees it), which opened the question of the transformations for nothing; a question reworded around « hide or remove » had the small models miss
    /// speaker tags. This one held on both (bench wording n° 2).
    /// </summary>
    public static JsonObject Shaping() => new()
    {
        ["type"] = "noul",
        ["instructions"] = "Do these stored texts contain anything a player would NOT see on screen (ids, commands, speaker tags, escape codes written out, technical markers)?",
        ["criteria"] = new JsonObject
        {
            ["true"] = "Inside the words a player reads, some texts hold a part the player does not see: a speaker tag, a command, a marker, an id, an escape code written out.",
            ["false"] = "The texts are shown exactly as stored, or they are names and messages of the code that a player never reads.",
        },
    };

    /// <summary>
    /// The answer the chain reads, from the decision model's: <c>{"answer": …}</c>. Language detection sets a place aside only when the model is at least <paramref name="threshold"/> sure
    /// it holds none; otherwise the likelier of « all » and « some ». A yes/no is yes from 0.5. Null when the reply holds no probability (the server answered something else).
    /// </summary>
    public static string? Reply(string step, JsonElement answer, double threshold)
    {
        if (step == "routing")
        {
            if (!answer.TryGetProperty("probabilities", out var p) || p.ValueKind != JsonValueKind.Object) return null;
            double P(string k) => p.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
            string said = P("none") >= threshold ? "none" : P("all") >= P("some") ? "all" : "some";
            return JsonSerializer.Serialize(new { answer = said });
        }
        if (!answer.TryGetProperty("noul", out var noul) || noul.ValueKind != JsonValueKind.Number) return null;
        return JsonSerializer.Serialize(new { answer = noul.GetDouble() >= 0.5 ? "yes" : "no" });
    }

    /// <summary>
    /// What a decision model's answers to a step depend on, for the ledger's fingerprint (<see cref="PassSteps.RuleOf"/> does it for a writing model): the typed question's words and,
    /// for Language detection, the threshold. Another wording, or another threshold, is another question; an answer recorded by a writing model is never read as a decision model's.
    /// </summary>
    public static string Rule(string step, PassContext context)
    {
        string words = step switch
        {
            "routing" => Routing(context.SourceLanguage).ToJsonString() + "\u001Fthreshold=" + context.LineSettings.DecisionThreshold.ToString("0.###", CultureInfo.InvariantCulture),
            "shaping" => Shaping().ToJsonString(),
            _ => "noul: the question's last line, « Answer yes or no. » taken off",
        };
        return QuestionLedger.RuleOf("decision model\u001F" + step + "\u001F" + words);
    }

    /// <summary>
    /// Whether a refusal is the question being longer than what the model reads at once: Ollama says « the prompt is longer than the context length … » when it does not fit its batch,
    /// « input (N tokens) is larger than the max context size » when it does not fit its context. Such a question is asked of the general model of the same kind (user, 2026-11-26).
    /// Compared as written: these servers write their messages in lower case.
    /// </summary>
    public static bool TooLong(string? said) =>
        said is not null && (said.Contains("longer than the context", StringComparison.Ordinal) || said.Contains("larger than the max context", StringComparison.Ordinal)
                             || said.Contains("max_length_exceeded", StringComparison.Ordinal) || said.Contains("exceeds the maximum context", StringComparison.Ordinal));
}
