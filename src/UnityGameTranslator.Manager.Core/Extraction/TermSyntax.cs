using System.Text.RegularExpressions;
using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// HOW A GAME WRITES ITS TERMS: the pair of signs it puts around a text it also writes alone (LONESTAR: `*Overclock*`), or none. Never written in the code: a game's own fact, measured on its own texts
/// (<see cref="TermDelimiters"/>). With none, the game has no term between delimiters and the others of the chain (the words of its names, a term written bare) go on without them.
/// </summary>
public sealed class TermSyntax
{
    private readonly Regex? _pattern;

    private TermSyntax(char open, char close)
    {
        Open = open;
        Close = close;
        IsNone = false;
        _pattern = new Regex(Regex.Escape(open.ToString()) + "([^" + ClassChars + @"{}\[\]<>\n]+)" + Regex.Escape(close.ToString()), RegexOptions.CultureInvariant);
    }

    private TermSyntax() { IsNone = true; }

    /// <summary>The game writes no term between signs.</summary>
    public static readonly TermSyntax None = new();

    public static TermSyntax Between(char open, char close) => new(open, close);

    public bool IsNone { get; }
    public char Open { get; }
    public char Close { get; }

    /// <summary>The signs of the pair, escaped to stand inside a character class of a regular expression (a sign may be a hyphen, a caret, a bracket); nothing for a game with none.</summary>
    public string ClassChars => IsNone ? "" : "\\" + Open + (Close == Open ? "" : "\\" + Close);

    /// <summary>Whether this sign is one of the pair.</summary>
    public bool IsDelimiter(char c) => !IsNone && (c == Open || c == Close);

    /// <summary>The term as the game writes it: its signs around it.</summary>
    public string Wrap(string term) => IsNone ? term : Open + term + Close;

    /// <summary>The terms a text writes between the game's signs, in order: words, never a tag or a slot; none when the game has none.</summary>
    public List<string> TermsOf(string text) =>
        _pattern is null ? new List<string>()
            : _pattern.Matches(text).Select(m => m.Groups[1].Value).Where(t => t == t.TrimSpaces() && TextChars.HasWordCharacter(t)).ToList();

    /// <summary>The text with each term, signs included, replaced by <paramref name="by"/>.</summary>
    public string Replace(string text, string by) => _pattern is null ? text : _pattern.Replace(text, by);

    /// <summary>What the model is told the signs are called.</summary>
    public string Name => IsNone ? "none" : $"delimiters {Open}…{Close}";

    /// <summary>The pair as the page writes it.</summary>
    public string Pair => IsNone ? "none" : $"{Open}…{Close}";
}
