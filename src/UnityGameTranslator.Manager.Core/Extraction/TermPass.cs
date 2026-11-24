using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// THE TERMS OF A SET OF TEXTS, found and given their word — the one piece the extraction's main pass (<see cref="MainPass"/>) and the optimization of a translation file share: which terms there are
/// (<see cref="GlossaryQuestions.Holders"/>), the word a person's own lines hold for each, read BEFORE any question is put (<see cref="TermEvidence"/>: a contradiction in their lines is said, never rewritten),
/// then the word of each term the game writes between its own delimiters and, after the texts, the word that ends several of its names.
///
/// 🔴 What a person's own lines say about how a term is written decides it with no question; a term nobody wrote (no line, too thin, a block shared with another term, a tie) is asked as it always was,
/// ONCE, through the door the caller gives (the ledger, the guard, a model). Behaviour moved out of <see cref="MainPass.Run"/> unchanged, so that nothing about the terms is written twice.
/// </summary>
public sealed class TermPass
{
    private readonly TermSyntax _syntax;
    private readonly Dictionary<string, TermEvidenceResult> _evidence;

    /// <param name="keys">The texts.</param>
    /// <param name="syntax">How the game writes its terms (<see cref="TermDelimiters"/>).</param>
    /// <param name="evidenceOf">What the lines a person stands behind say of each term (every term asked at once, <see cref="TermEvidence.OfAll"/>), or null when there are none.</param>
    public TermPass(IReadOnlyList<string> keys, TermSyntax syntax, Func<IReadOnlyList<string>, IReadOnlyList<TermEvidenceResult>>? evidenceOf)
    {
        _syntax = syntax;
        Holders = GlossaryQuestions.Holders(keys, syntax);
        _evidence = evidenceOf?.Invoke(Holders.Select(h => h.Term).ToList()).ToDictionary(r => r.Term, StringComparer.Ordinal) ?? new Dictionary<string, TermEvidenceResult>(StringComparer.Ordinal);
    }

    /// <summary>Every term of the texts, in the order they are asked (by their lower-case form).</summary>
    public IReadOnlyList<GlossaryHolder> Holders { get; }

    /// <summary>The word of each term the pass keeps, by the term in lower case.</summary>
    public Dictionary<string, string> Terms { get; } = new(StringComparer.Ordinal);

    /// <summary>How many terms were written by their lines, with no question.</summary>
    public int FromEvidence { get; private set; }

    /// <summary>What their lines said of each term, the contradictions included.</summary>
    public IReadOnlyList<TermEvidenceResult> Evidence => _evidence.Values.ToList();

    private string? Decided(GlossaryHolder holder)
    {
        if (!_evidence.TryGetValue(holder.Term, out var said) || said is not { Verdict: TermEvidenceVerdict.Word, Word: { } written }) return null;
        FromEvidence++;
        return written;
    }

    /// <summary>The terms the game writes between its own delimiters first: a text that holds one is asked with its word.</summary>
    /// <param name="earlier">What an earlier pass answered for a text.</param>
    public void AskBetweenDelimiters(string targetLanguage, Func<string, string?> earlier, Func<string, string?, string?> askTerm)
    {
        foreach (var holder in Holders.Where(h => h.Kind == TermKind.BetweenDelimiters))
        {
            var word = Decided(holder) ?? GlossaryQuestions.Ask(holder, targetLanguage, earlier, askTerm, _syntax);
            if (word is not null) Terms[holder.Id] = word;
        }
    }

    /// <summary>
    /// The words of names AFTER the texts, so that one Start goes to the end: they are asked shown what their names were just given, and kept only where most of the names hold them.
    /// </summary>
    /// <param name="answered">What the texts were answered so far (this pass's, else an earlier one's).</param>
    /// <returns>How many words were dropped for not being held by most of their names, and the ids of the words kept.</returns>
    public (int Dropped, HashSet<string> KeptIds) AskWordsOfNames(string targetLanguage, Func<string, string?> answered, Func<string, string?, string?> askTerm)
    {
        int dropped = 0;
        var nameWordIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var holder in Holders.Where(h => h.Kind == TermKind.WordOfNames))
        {
            if (Decided(holder) is { } fromLines) { Terms[holder.Id] = fromLines; nameWordIds.Add(holder.Id); continue; }
            if (GlossaryQuestions.Ask(holder, targetLanguage, answered, askTerm, _syntax) is not { } word) continue;
            int holding = holder.Texts.Count(n => answered(n) is { } was && TextHolds.Holds(was, word));
            if (holding * 2 <= holder.Texts.Count) dropped++;
            else { Terms[holder.Id] = word; nameWordIds.Add(holder.Id); }
        }

        return (dropped, nameWordIds);
    }
}
