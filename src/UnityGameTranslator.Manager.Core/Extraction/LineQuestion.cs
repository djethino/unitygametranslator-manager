using System.Text.RegularExpressions;
using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// THE QUESTION OF ONE LINE of the cold translation: what is sent for a text of the game, and the key its answer is kept under.
///
/// A text is asked with the game's own tokens (`#PlayerName#`…) sent as the mod's slots `[!STR*N]`, which the socle's instructions keep and its
/// check verifies — sent as text, a token came back changed, translated, lost or doubled (measured, LongYin: 267 of 4 916 lines). A NOTE may follow the
/// instructions (what a token stands for, what a text is an entry of): it is part of the question, so the answer is kept under `line` +
/// <see cref="NoteMark"/> + `note`, never under the bare line (a bare line's answer is another question's).
///
/// Port of the prototype's `ColdTranslate` (`Protect`, `TokenNote`, `ReadNote`, the cache key). The line's OTHER notes (an entry of a list, a term,
/// a name) need the lists and the glossary and come with them.
/// </summary>
public static class LineQuestion
{
    /// <summary>What separates a line from its note in the key an answer is kept under.</summary>
    public const char NoteMark = '\u0001';

    private static readonly Regex Slot = new(@"\[!STR\*([0-9]+)\]", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>The key an answer is kept under: the line, and its note when it has one.</summary>
    public static string Key(string line, string? note) => note is null ? line : line + NoteMark + note;

    /// <summary>What marks the key of a REPASS: a text asked once more by a pass that checks the answer, kept apart from the text's own answer.</summary>
    public const char RepassMark = '\u0002';

    /// <summary>The key a repass's answer is kept under: its name and the text, after a mark no text of a game starts with.</summary>
    public static string RepassKey(string name, string line) => RepassMark + name + NoteMark + line;

    /// <summary>The name and the text of a repass key, or false when the key is no repass's.</summary>
    public static bool IsRepass(string key, out string name, out string line)
    {
        name = line = "";
        if (key.Length < 3 || key[0] != RepassMark) return false;
        int at = key.IndexOf(NoteMark, 1);
        if (at < 0) return false;
        name = key.Substring(1, at - 1);
        line = key.Substring(at + 1);
        return true;
    }

    /// <summary>The line and the note of a key (the note null when there is none).</summary>
    public static (string Line, string? Note) Split(string key)
    {
        int at = key.IndexOf(NoteMark);
        return at < 0 ? (key, null) : (key.Substring(0, at), key.Substring(at + 1));
    }

    /// <summary>The game's tokens, longest first: a token that holds another is protected whole.</summary>
    public static IReadOnlyList<string> Ordered(IEnumerable<string> tokens) => tokens.OrderByDescending(t => t.Length).ToList();

    /// <summary>
    /// A token's occurrences become `[!STR*i]`, one slot per distinct token of the line, numbered after the slots the text already holds (a template's
    /// line sends its list slots as `[!STR*k]`, whose places in <paramref name="map"/> stay null).
    /// </summary>
    /// <param name="tokens">Longest first (<see cref="Ordered"/>).</param>
    public static string Protect(string text, IReadOnlyList<string> tokens, out List<string?> map)
    {
        int first = Slot.Matches(text).Select(m => int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) + 1).DefaultIfEmpty(0).Max();
        map = Enumerable.Repeat<string?>(null, first).ToList();
        foreach (var t in tokens)
            if (text.Contains(t, StringComparison.Ordinal)) { text = text.Replace(t, $"[!STR*{map.Count}]"); map.Add(t); }
        return text;
    }

    /// <summary>The tokens back where their slots are.</summary>
    public static string Unprotect(string text, IReadOnlyList<string?> map)
    {
        for (int i = 0; i < map.Count; i++)
            if (map[i] is { } token) text = text.Replace($"[!STR*{i}]", token);
        return text;
    }

    /// <summary>
    /// What each token slot of a line stands for, by the token's own name in the game: sent as `[!STR*0]`, a slot « the game inserts », `#PlayerName#你来得正好`
    /// came back « [!STR*0]Tu arrives » — no vocative. Measured by the prototype's notes bench (LongYin, Frog Detective in Swedish, Back to the Dawn): vocatives mended
    /// almost everywhere; known costs 1 refusal, 2 wrong senses in about 100 lines. Null when the line holds no token.
    /// </summary>
    public static string? TokenNote(string line, IReadOnlyList<string> tokens)
    {
        Protect(line, tokens, out var map);
        var named = Enumerable.Range(0, map.Count).Where(i => map[i] is not null).Select(i => $"[!STR*{i}] stands for the game's {map[i]}").ToList();
        return named.Count == 0 ? null : "In this text, " + string.Join(", ", named) + ".";
    }

    /// <summary>The note of a sentence the model gave back as it is: it is a line the player reads, to be translated.</summary>
    public static string ReadNote(string targetLanguage) => $"This text is a line of the game the player reads: give its translation into {targetLanguage}.";

    /// <summary>Notes joined, one per line, in the order the prototype adds them (an entry's, then the tokens', then the terms').</summary>
    public static string? Join(params string?[] notes)
    {
        var held = notes.Where(n => n is not null).ToList();
        return held.Count == 0 ? null : string.Join("\n", held);
    }
}

/// <summary>What asking one line came to: the translation, or why there is none.</summary>
/// <param name="Text">The translation (the line itself when the model declined to translate it: nothing to translate), or null.</param>
public sealed record LineResult(string? Text, LineOutcome Outcome, int Requests);

/// <summary>
/// ASKING ONE LINE of a model, through the socle's own way (<see cref="LineTranslation.AskModel"/>: the attempts, the repairs, the checks of the
/// placeholders) — the path the mod takes, called as it is, never copied.
/// </summary>
public static class LineAsker
{
    /// <summary>One line with its note: the tokens protected, the note added to the instructions, the answer restored.</summary>
    /// <param name="job">How a line is asked (instructions, temperatures, attempts): the game's own settings.</param>
    /// <param name="repairs">What a line the socle refused may lean on (<see cref="RefusedLine"/>); null: no repair is tried, the line has no answer.</param>
    public static LineResult Ask(string line, string? note, IReadOnlyList<string> tokens, ModelJob job, ChatSend send, LineRepairs? repairs = null)
    {
        var asking = note is null ? job : new ModelJob
        {
            Instructions = (markers, type) => job.Instructions(markers, type).TrimSpacesEnd() + "\n" + note,
            Temperature = job.Temperature, Seed = job.Seed, RepairTemperature = job.RepairTemperature, RepairSeed = job.RepairSeed, Attempts = job.Attempts,
            OnAttempt = job.OnAttempt,
        };

        string sent = LineQuestion.Protect(line, tokens, out var map);
        var answer = LineTranslation.AskModel(sent, asking, send);

        // a declined line is the source as it is (known, nothing to translate); a failure is no answer
        string? said = answer.Outcome == LineOutcome.Translated ? LineQuestion.Unprotect(answer.Text ?? "", map)
            : answer.Outcome == LineOutcome.Declined ? line
            : null;
        int requests = answer.Requests;

        // a line the socle refused is tried again in the three ways of RefusedLine, none of which loosens a check
        if (said is null && repairs is not null)
        {
            var (bracketed, bracketRequests) = RefusedLine.Brackets(sent, asking, job, send, repairs.Answered);
            requests += bracketRequests;
            if (bracketed is not null) said = LineQuestion.Unprotect(bracketed, map);
            if (said is null && answer.Outcome is LineOutcome.Refused or LineOutcome.Unusable)
            {
                if (RefusedLine.Rewrapped(line, sent, answer, repairs.SentenceGoesOn) is { } rewrapped) said = LineQuestion.Unprotect(rewrapped, map);
                else
                {
                    var (paragraphed, paragraphRequests) = RefusedLine.Paragraphed(sent, job, send);
                    requests += paragraphRequests;
                    if (paragraphed is not null) said = LineQuestion.Unprotect(paragraphed, map);
                }
            }
        }

        return new LineResult(said, answer.Outcome, requests);
    }
}
