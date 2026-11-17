using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// THE QUESTION THAT WRITES ONE GLUED NAME (<see cref="TemplateWitnesses.Question"/>) as the ledger keeps it: its two messages in one text, the system's then the user's. The system turn says what the
/// game's code builds (its method, each list with every entry), so it differs from one template to the next and is part of the question. Written as the prototype asked it: two messages, the reply cut
/// at 200 tokens, the line's own warmth and seed.
/// </summary>
public static class WholeQuestion
{
    /// <summary>What separates the system turn from the user turn: a line end, a control character no turn holds, a line end.</summary>
    public const string Mark = "\n\u001F\n";

    /// <summary>The reply is a name: it ends where a name does.</summary>
    public const int MaxTokens = 200;

    private static readonly char[] Around = { '"', '«', '»', ' ' };

    public static string Key(string system, string user) => system + Mark + user;

    /// <summary>The two messages of a question as the ledger holds it.</summary>
    public static (string System, string User) Split(string question)
    {
        int at = question.IndexOf(Mark, StringComparison.Ordinal);
        if (at < 0) throw new ArgumentException("a whole name's question holds a system turn and a user turn: " + question, nameof(question));
        return (question.Substring(0, at), question.Substring(at + Mark.Length));
    }

    /// <summary>
    /// What a reply says as a name: without the spaces and the quotation marks around it, and none when it is empty or is the name the game shows (a model that gave the source back wrote nothing).
    /// </summary>
    /// <param name="cacheKey">What the answer is kept under: the name as the game writes it, with what keeps this question apart from another about the same name.</param>
    public static string? Name(string? reply, string cacheKey)
    {
        string? name = reply?.TrimSpaces().Trim(Around);
        return !string.IsNullOrEmpty(name) && name != cacheKey ? name : null;
    }
}
