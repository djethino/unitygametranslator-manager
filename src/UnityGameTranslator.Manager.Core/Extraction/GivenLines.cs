namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// THE DOOR FOR WHAT A PERSON STANDS BEHIND: a text whose translation a person wrote or validated (an `H`, a `V`, an `S` of the game's file) is never asked again, by the
/// first asking or by any repass: its question is answered by their own line before the ledger and the model are reached. What follows from a text (its derived forms, the
/// names that cite it) then follows from their line (decided by the user, 2026-11-15: « ce qui est déjà validé reste, ce qui n'a jamais été validé peut sauter »).
/// A line that was never validated (`A`) is NOT given: the pass answers it again, and the answer replaces it where it differs.
///
/// A caller that wants to KNOW when the door spared a question (the optimization says « to read » of a person's line a check would have asked again, and never writes it) gives
/// <c>touched</c>: told the text and what asked it (the repass's name, null for a text asked as it is), before the person's line is returned.
/// </summary>
public static class GivenLines
{
    /// <summary>The question of a text and its note, answered by the person's line when there is one.</summary>
    public static Func<string, string?, string?> Line(IReadOnlyDictionary<string, string>? given, Func<string, string?, string?> ask, Action<string, string?>? touched = null) =>
        (key, note) =>
        {
            if (given is null || !given.TryGetValue(key, out var his)) return ask(key, note);
            touched?.Invoke(key, null);
            return his;
        };

    /// <summary>A repass's question (its name, the text), answered the same way.</summary>
    public static Func<string, string, string?> Again(IReadOnlyDictionary<string, string>? given, Func<string, string, string?> ask, Action<string, string?>? touched = null) =>
        (name, key) =>
        {
            if (given is null || !given.TryGetValue(key, out var his)) return ask(name, key);
            touched?.Invoke(key, name);
            return his;
        };
}
