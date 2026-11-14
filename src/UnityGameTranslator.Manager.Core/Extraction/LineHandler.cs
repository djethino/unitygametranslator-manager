using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// THE ANSWER TO ONE QUESTION OF THE TRANSLATION STEP, asked of a real model the way the mod asks (<see cref="LineAsker"/> over the socle's
/// <see cref="LineTranslation.AskModel"/>): a text and its note, or a term and its note.
///
/// A TEXT that holds terms between the game's asterisks must still hold as many in its translation — one that lost them is no longer one the game dresses
/// (« La première Peinture ») — so a translation short of them is asked once more at the repair temperature, and one still short is kept only when nothing
/// better was ever given. A TERM is asked alone and is no such text: no repair.
/// </summary>
public static class LineHandler
{
    /// <summary>How a line is asked: the instructions the mod would send for a game's text, with the warmth, seed and attempts the person set.</summary>
    public static ModelJob JobOf(PassContext context)
    {
        var s = context.LineSettings;
        return new ModelJob
        {
            Instructions = (markers, type) => Prompts.ForGameText(context.TargetLanguage, context.SourceLanguage, context.Game, s.GameContext, s.StrictSourceLanguage, type, markers),
            Temperature = LineTranslation.ClampTemperature(s.Temperature),
            Seed = s.Seed,
            RepairTemperature = LineTranslation.ClampTemperature(s.RepairTemperature),
            RepairSeed = s.RepairSeed,
            Attempts = LineTranslation.ClampAttempts(s.Attempts),
        };
    }

    /// <param name="question">A text and its note (<see cref="LineQuestion.Key"/>).</param>
    /// <param name="isTerm">The question is a term of the glossary, asked alone.</param>
    /// <param name="earlier">What an earlier pass answered for a text (by the bare text), or null.</param>
    /// <exception cref="QuestionNotRecorded">Nobody could translate it: the outcome and the requests it cost are in the message.</exception>
    /// <param name="repairs">What a text the socle refused may lean on (<see cref="RefusedLine"/>): the other texts' answers and the wrap question; a term is never repaired.</param>
    public static string Answer(string question, bool isTerm, IReadOnlyList<string> tokens, ModelJob job, ChatSend send, Func<string, string?> earlier, Func<string, bool?>? sentenceGoesOn = null, TermSyntax? syntax = null)
    {
        // a repass asks its text once more as it is given, with its own note when it has one, and no repair of the terms: the final mark asks the text bare;
        // the capitals ask it already in small letters, its tokens protected
        if (LineQuestion.IsRepass(question, out var repass, out var payload))
        {
            var (again, againNote) = repass == FinalMark.Name ? (payload, null) : LineQuestion.Split(payload);
            var retry = LineAsker.Ask(again, againNote, tokens, MixedWordsRepass.IsAttempt(repass, out int attempt) ? MixedWordsRepass.AttemptJob(job, attempt) : job, send);
            return retry.Text ?? throw new QuestionNotRecorded(question, $"{retry.Outcome} after {retry.Requests} requests");
        }

        var (line, note) = LineQuestion.Split(question);
        var first = LineAsker.Ask(line, note, isTerm ? Array.Empty<string>() : tokens, job, send, isTerm || sentenceGoesOn is null ? null : new LineRepairs(earlier, sentenceGoesOn));
        string? said = first.Text;

        var terms = syntax ?? TermSyntax.None;
        int termsHere = isTerm ? 0 : terms.TermsOf(line).Count;
        if (said is not null && termsHere > 0 && terms.TermsOf(said).Count != termsHere)
        {
            var repairJob = new ModelJob
            {
                Instructions = job.Instructions, Temperature = job.RepairTemperature, Seed = job.RepairSeed,
                RepairTemperature = job.RepairTemperature, RepairSeed = job.RepairSeed, Attempts = job.Attempts, OnAttempt = job.OnAttempt,
            };
            string? second = LineAsker.Ask(line, note, tokens, repairJob, send).Text;
            if (second is not null && terms.TermsOf(second).Count == termsHere) said = second;
            else if (earlier(line) is { } before && terms.TermsOf(before).Count == termsHere) said = before;
        }

        return said ?? throw new QuestionNotRecorded(question, $"{first.Outcome} after {first.Requests} requests");
    }
}
