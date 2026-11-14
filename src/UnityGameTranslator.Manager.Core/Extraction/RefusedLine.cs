using System.Text;
using System.Text.RegularExpressions;
using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>What a line asked again may lean on: the answers already given to other texts, and the decision whether a text's sentences go on across its line breaks.</summary>
/// <param name="Answered">The translation already given to a text (by the bare text), or null.</param>
/// <param name="SentenceGoesOn">Whether a sentence of the text goes on from one line to the next: null when nobody could say (the text is then left as it is).</param>
public sealed record LineRepairs(Func<string, string?> Answered, Func<string, bool?> SentenceGoesOn);

/// <summary>
/// THE THREE REPAIRS OF A LINE THE SOCLE REFUSED, in the order the prototype tries them when a line has no answer. None of them loosens a check of the socle: each builds an answer that
/// passes every one, from what the model gave.
///
/// — NAMES BETWEEN BRACKETS the model would not keep (`[One Hit Wonder]`, refused for its brackets): asked again with each bracketed name as a slot the game fills, each name translated on
///   its own (or taken from the answer it already has), put back between its brackets.
/// — A TEXT IN A COLUMN the model broke again: refused only for its single line breaks, its paragraphs kept — also when a later attempt carried the skip marker (the earlier one, refused for its
///   breaks alone, is still an answer). The attempt kept is the first that passes every check of the socle once its single breaks and the source's are read as spaces, and whose paragraph breaks
///   (two or more in a row) are the source's, in the same order and length; and only when the model says a sentence goes on across the breaks (a menu, a form, credits, a poem keep theirs).
/// — A TEXT OF PARAGRAPHS the model will not answer with the source's breaks (a long letter: it invents a paragraph on a double space): each paragraph asked alone, joined with the source's own
///   breaks. A paragraph holding no break of its own takes none: one the model invents there is read as a space, and the attempt kept only if it then passes every check of the socle.
/// </summary>
public static class RefusedLine
{
    private static readonly Regex StrSlot = new(@"\[!STR\*([0-9]+)\]", RegexOptions.CultureInvariant);
    private static readonly Regex LineBreaks = new(@"(?:\[!nl\])+", RegexOptions.CultureInvariant);
    private static readonly Regex ParagraphBreak = new(@"(\n[ \t]*){2,}", RegexOptions.CultureInvariant);

    /// <summary>
    /// The line with each label of the game (<see cref="Placeholders.LabelsOf"/>: `[…]` or `{…}` holding a letter, not a placeholder — the socle's own list, no copy of its pattern here) as a slot
    /// the game fills, numbered after the slots it already holds, and the names in order with the brackets each stood in; null when it holds none.
    /// </summary>
    public static (string Slotted, IReadOnlyList<string> Names, int FirstSlot, IReadOnlyList<(char Open, char Close)> Brackets)? Slot(string sent)
    {
        var labels = Placeholders.LabelsOf(sent);
        if (labels.Count == 0) return null;
        int firstSlot = StrSlot.Matches(sent).Select(m => int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) + 1).DefaultIfEmpty(0).Max();
        var sb = new StringBuilder();
        int at = 0;
        for (int i = 0; i < labels.Count; i++)
        {
            sb.Append(sent, at, labels[i].Start - at).Append($"[!STR*{firstSlot + i}]");
            at = labels[i].Start + labels[i].Length;
        }

        sb.Append(sent, at, sent.Length - at);
        return (sb.ToString(), labels.Select(l => l.Inside).ToList(), firstSlot, labels.Select(l => (l.Text[0], l.Text[^1])).ToList());
    }

    /// <summary>The paragraph breaks of a prepared text, as the number of line breaks each holds (two or more).</summary>
    public static List<int> Paragraphs(string s) => LineBreaks.Matches(s).Select(m => m.Length / 5).Where(n => n >= 2).ToList();

    /// <summary>
    /// What a line break stands for when two lines are read as one: a space, unless a letter of a script that writes no space between its words stands beside it (<see cref="WordGlue"/>: the letters
    /// that are stuck into words are the ones of the scripts that space them) — joining two lines of ideographs puts none.
    /// </summary>
    private static string Join(string text, Match m)
    {
        static int At(string s, int i) => char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]) ? char.ConvertToUtf32(s[i], s[i + 1]) : s[i];
        static int Before(string s, int i) => char.IsLowSurrogate(s[i - 1]) && i >= 2 && char.IsHighSurrogate(s[i - 2]) ? char.ConvertToUtf32(s[i - 2], s[i - 1]) : s[i - 1];
        static bool UnspacedLetter(int cp) => UnicodeCategories.Of(cp)[0] == 'L' && !WordGlue.IsGlued(cp);
        int end = m.Index + m.Length;
        if (m.Index == 0 || end >= text.Length) return " ";
        return UnspacedLetter(Before(text, m.Index)) || UnspacedLetter(At(text, end)) ? "" : " ";
    }

    /// <summary>The prepared text with each single line break read as a space (none between letters of a script that writes none); a paragraph break stays.</summary>
    public static string Unwrapped(string s) => LineBreaks.Replace(s, m => m.Length == 5 ? Join(s, m) : m.Value);

    /// <summary>Whether an answer to a text passes every check of the socle: its slots, its markup in order, none emptied, none invented.</summary>
    private static bool Passes(string source, string answer, IList<string> tags)
    {
        var frozen = Placeholders.FrozenSequences(source);
        Placeholders.Accepts(source, answer, frozen, out var errors);
        errors.AddRange(Markup.OutOfOrder(answer, tags));
        errors.AddRange(Markup.Emptied(source, answer, tags));
        errors.AddRange(Markup.Invented(answer));
        return errors.Count == 0;
    }

    /// <summary>The answer to a line whose names between brackets the model would not keep, still protected (<see cref="LineQuestion.Protect"/>), or null; with the requests it cost.</summary>
    public static (string? Text, int Requests) Brackets(string sent, ModelJob asking, ModelJob job, ChatSend send, Func<string, string?> answered)
    {
        if (Slot(sent) is not { } slot) return (null, 0);
        var line = LineTranslation.AskModel(slot.Slotted, asking, send);
        int requests = line.Requests;
        if (line.Outcome != LineOutcome.Translated) return (null, requests);
        string? filled = line.Text;
        for (int i = 0; i < slot.Names.Count && filled is not null; i++)
        {
            string name = slot.Names[i];
            string? nameAnswer = answered(name) ?? (answered(slot.Brackets[i].Open + name + slot.Brackets[i].Close) is { } bracketed ? bracketed.TrimSpaces().TrimStart(slot.Brackets[i].Open).TrimEnd(slot.Brackets[i].Close) : null);
            if (nameAnswer is null)
            {
                var asked = LineTranslation.AskModel(name, job, send);
                requests += asked.Requests;
                nameAnswer = asked.Outcome == LineOutcome.Translated ? asked.Text : asked.Outcome == LineOutcome.Declined ? name : null;
            }

            filled = nameAnswer is null ? null : filled.Replace($"[!STR*{slot.FirstSlot + i}]", slot.Brackets[i].Open + nameAnswer.TrimSpaces() + slot.Brackets[i].Close);
        }

        return (filled, requests);
    }

    /// <summary>The answer to a text in a column the model broke again, restored, or null: <paramref name="key"/> is the text, <paramref name="sent"/> its protected form.</summary>
    public static string? Rewrapped(string key, string sent, LineAnswer refused, Func<string, bool?> sentenceGoesOn)
    {
        var prepared = Backends.Prepare(sent);
        string src = prepared.ToSend;
        if (!LineBreaks.Matches(src).Any(m => m.Length == 5)) return null;
        var paragraphs = Paragraphs(src);
        string flatSource = Unwrapped(src);
        string? kept = refused.Attempts.Select(t => t.Value).FirstOrDefault(v =>
            !string.IsNullOrEmpty(v) && !v.Contains(Answers.SkipMarker) && Paragraphs(v).SequenceEqual(paragraphs) && Passes(flatSource, Unwrapped(v), prepared.Tags));
        if (kept is null) return null;
        return sentenceGoesOn(key) == true ? Backends.Restore(prepared, kept) : null;
    }

    /// <summary>The answer to a text of paragraphs asked paragraph by paragraph, joined with the source's own breaks, or null when a paragraph has no answer; with the requests it cost.</summary>
    public static (string? Text, int Requests) Paragraphed(string sent, ModelJob job, ChatSend send)
    {
        var seps = ParagraphBreak.Matches(sent);
        if (seps.Count == 0) return (null, 0);
        var sb = new StringBuilder();
        int at = 0, requests = 0;
        for (int i = 0; i <= seps.Count; i++)
        {
            int end = i < seps.Count ? seps[i].Index : sent.Length;
            string part = sent.Substring(at, end - at);
            if (part.TrimSpaces().Length > 0)
            {
                var a = LineTranslation.AskModel(part, job, send);
                requests += a.Requests;
                string? done = a.Outcome == LineOutcome.Translated ? a.Text : a.Outcome == LineOutcome.Declined ? part : null;
                if (done is null && part.IndexOf('\n') < 0 && (a.Outcome == LineOutcome.Refused || a.Outcome == LineOutcome.Unusable))
                {
                    var prepared = Backends.Prepare(part);
                    string? flat = a.Attempts.Select(t => t.Value)
                        .Where(v => !string.IsNullOrEmpty(v) && !v.Contains(Answers.SkipMarker))
                        .Select(v => LineBreaks.Replace(v, m => Join(v, m)).Replace("  ", " "))
                        .FirstOrDefault(v => Passes(prepared.ToSend, v, prepared.Tags));
                    if (flat is not null) done = Backends.Restore(prepared, flat);
                }

                if (done is null) return (null, requests);
                sb.Append(done);
            }
            else sb.Append(part);

            if (i < seps.Count) sb.Append(seps[i].Value);
            at = i < seps.Count ? seps[i].Index + seps[i].Length : sent.Length;
        }

        return (sb.ToString(), requests);
    }
}
