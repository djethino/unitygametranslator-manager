namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// THE DOOR FOR WHAT A PERSON STANDS BEHIND: a text whose translation a person wrote or validated (an `H`, a `V`, an `S` of the game's file) is never asked again, by the
/// first asking or by any repass: its question is answered by their own line before the ledger and the model are reached. What follows from a text (its derived forms, the
/// names that cite it) then follows from their line (decided by the user, 2026-11-15: « ce qui est déjà validé reste, ce qui n'a jamais été validé peut sauter »).
/// A line that was never validated (`A`) is NOT given: the pass answers it again, and the answer replaces it where it differs.
/// </summary>
public static class GivenLines
{
    /// <summary>The question of a text and its note, answered by the person's line when there is one.</summary>
    public static Func<string, string?, string?> Line(IReadOnlyDictionary<string, string>? given, Func<string, string?, string?> ask) =>
        (key, note) => given is not null && given.TryGetValue(key, out var his) ? his : ask(key, note);

    /// <summary>A repass's question (its name, the text), answered the same way.</summary>
    public static Func<string, string, string?> Again(IReadOnlyDictionary<string, string>? given, Func<string, string, string?> ask) =>
        (name, key) => given is not null && given.TryGetValue(key, out var his) ? his : ask(name, key);
}
